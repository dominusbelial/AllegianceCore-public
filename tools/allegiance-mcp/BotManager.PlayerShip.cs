using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Wire;

namespace Allegiance.Tools.McpSpawner;

/// <summary>AP1E — the AI pilot keeps the ship the player chose: every purchase asks for that hull and those parts again. It has a ship of
/// its own choice only while the shop does not sell the player's, or the money is not there. With a turret bomber it stays in the hangar
/// for a while, so that gunners come aboard and the wing gathers outside.</summary>
internal sealed partial class BotManager
{
    /// <summary>The longest wait for team mates, how many beside the base are a wing, how near they must be, and how long the server may
    /// take for an answer.</summary>
    private const double TeamWaitSeconds = 60, HangarAnswerSeconds = 5, LeavingShownSeconds = 5;
    private const int TeamWing = 3;
    private const float TeamNear = 3000f;

    /// <summary>The player's own ship. Outlives a hand-over, as the player's voice does.</summary>
    internal sealed class ChosenShip
    {
        private ConnectionSession? _session;
        private (short Hull, bool Sent) _pilotAsked;

        public short HullId { get; private set; } = -1;
        public IReadOnlyList<ExpandedPartData> Parts { get; private set; } = [];

        /// <summary>At a hand-over: what the player bought last, unless the answer in the list is to the AI pilot's own purchase (it
        /// empties the list before it asks, so that answer is alone). Without a purchase it is the ship as it flies.</summary>
        public void Learn(ConnectionSession session, ShipEntity ship)
        {
            if (!ReferenceEquals(session, _session)) (_session, HullId, Parts, _pilotAsked) = (session, -1, [], default);
            var answers = session.BuyLoadoutAcks;
            if (answers.Count > 0 && !(_pilotAsked.Sent && answers.Count == 1)
                && answers[^1] is var bought && Take(bought.HullId, bought.Parts)) { _pilotAsked = default; return; }
            if (HullId >= 0) return;
            if (session.World.OwnSavedLoadout is { } saved && saved.HullId != ship.HullId && Catalog.IsLifepodHull(ship.HullId))
                Take(saved.HullId, [.. saved.Parts, .. saved.Cargo]);
            else Take(ship.HullId, [.. ship.Loadout ?? [], .. ship.Cargo ?? []]);
        }

        public void PilotAsks(short hull) => _pilotAsked = (hull, true);

        internal bool Take(short hull, IReadOnlyList<ExpandedPartData> parts)
        {
            if (hull < 0 || parts.Count == 0 || Catalog.IsLifepodHull(hull)) return false;
            (HullId, Parts) = (hull, [.. parts]);
            return true;
        }
    }

    private readonly ChosenShip _playerShip = new();

    private sealed partial class ActiveBot
    {
        public ChosenShip? Chosen;
        public HangarWait Wait;
        public double WaitSince;
        public string WaitText = "";
        public double LeavingShownUntil = double.NegativeInfinity;
    }

    internal enum HangarWait { None, Asked, Waiting, Leaving, Over }

    /// <summary>The player's ship as this shop sells it now: the newer models of its hull and parts, without the parts it does not sell.
    /// Null when the hull is not for sale or too dear. A hull the pilot already sits in is paid for.</summary>
    internal static TechLoadoutSelector.Selection? ChosenLoadout(ChosenShip? chosen, LoadoutShop shop, short sitsIn = -1)
    {
        var core = Catalog.RepresentativeCore();
        if (chosen is not { HullId: >= 0 } || !core.HullTypes.TryGetValue(chosen.HullId, out var hull)) return null;
        var local = core.StationTypes[shop.DockType].TtbmLocal;
        hull = SuccessorUpgrade.HullSuccessor(core, hull, local, shop.Techs);
        bool Sold(params ExpandedPartData[] parts) =>
            TechLoadoutSelector.Legal(core, shop.Civ, shop.Techs, shop.DockType, hull.HullId, parts);
        if (!Sold()) return null;
        var parts = new List<ExpandedPartData>();
        long price = Math.Max(0, hull.Price);
        foreach (var had in chosen.Parts)
        {
            if (!core.PartTypes.TryGetValue(had.PartId, out var type) && !core.TryBuildExpendableLauncher(had.PartId, out type)) continue;
            type = SuccessorUpgrade.PartSuccessor(core, type, local, shop.Techs);
            short amount = Allegiance.Core.Sim.Ship.ClampPartAmount(hull, core, type, Math.Max((short)1, had.Amount));
            var part = had with { PartId = type.PartId, Amount = amount };
            if (!Sold([.. parts, part])) continue;
            parts.Add(part);
            price += TechLoadoutSelector.PartPrice(type, amount);
        }
        if (price > shop.Budget && sitsIn != hull.HullId) return null;
        return new(hull.HullId, hull.Name, parts, price, $"the player's own ship '{hull.Name}'; cost={price}");
    }

    /// <summary>True while a turret bomber the player chose is bought, waits for the others, or is on its way out. Afterwards, and for
    /// every other ship, the ordinary purchase goes on.</summary>
    private static bool WaitForTeamMates(ActiveBot bot, ConnectionSession cs, double now)
    {
        if (bot.Wait == HangarWait.Over || bot.RelaunchAttempts > 0) return false;
        lock (cs.Gate)
        {
            var world = cs.World;
            if (world.Mission?.Stage != MissionStageMessage.StageStarted || !world.Ships.TryGetValue(bot.ShipId, out var me)) return false;
            if (me.StationId < 0 || me.ParentId >= 0) { if (me.StationId < 0) bot.Wait = HangarWait.None; return false; }
            var core = Catalog.RepresentativeCore();
            switch (bot.Wait)
            {
                case HangarWait.None:
                    if (CurrentLoadoutShop(cs, bot.Side, bot.ShipId) is not { } shop
                        || (LeadsMission(bot) ? MissionLoadout(bot, world, me, shop.Budget) : ChosenLoadout(bot.Chosen, shop, me.HullId)) is not { } own || !FliesBomber(own.HullId)
                        || !LeadsMission(bot) && GunnerPolicy.OpenArmedSeats(core, core.HullTypes[own.HullId], own.Parts, new HashSet<short>()) == 0) return false;
                    ApplyTechLoadout(bot, own);
                    bot.RoleChosen = true;
                    (bot.WaitSince, bot.WaitText) = (now, "");
                    // Gunners may be aboard already: a ship that has everything is not bought again.
                    if (me.HullId == own.HullId && me.Loadout is { } has && own.Parts.All(p => has.Concat(me.Cargo ?? []).Any(h => h.PartId == p.PartId && h.MountId == p.MountId && h.Amount >= p.Amount)))
                        bot.Wait = HangarWait.Waiting;
                    else
                    {
                        bot.Wait = HangarWait.Asked;
                        cs.ResetBuyLoadoutAcks();
                        bot.Chosen?.PilotAsks(own.HullId);
                        cs.SendBuyLoadout(own.HullId, fLaunch: false, own.Parts);
                    }
                    Console.WriteLine($"{WaitTag(bot)} {own.Reason}: waits for team mates up to {TeamWaitSeconds:F0} s");
                    return true;
                case HangarWait.Asked:
                    if (cs.BuyLoadoutAcks.LastOrDefault() is { } answer && answer.HullId == bot.HullId) (bot.Wait, bot.WaitSince) = (HangarWait.Waiting, now);
                    else if (now - bot.WaitSince > HangarAnswerSeconds) { bot.Wait = HangarWait.Over; return false; }
                    return true;
                case HangarWait.Waiting:
                    if (me.HullId != bot.HullId) { bot.Wait = HangarWait.Over; return false; }   // somebody else bought: the player, just before
                    int seats = GunnerPolicy.OpenArmedSeats(core, core.HullTypes[me.HullId], me.Loadout ?? [], new HashSet<short>());
                    int gunners = CountCarrierGunners(cs, bot.ShipId), wing = WingOutside(world, me);
                    double waited = now - bot.WaitSince;
                    bot.WaitText = WaitingText(gunners, seats, wing, waited);
                    bool ready = TeamReady(gunners, seats, wing, waited);
                    if (!ready && !CarrierUrgentLaunch(bot, cs, now)) return true;
                    bot.WaitText = LeavingText(gunners, seats, wing, ready);
                    bot.LeavingShownUntil = now + LeavingShownSeconds;   // the ship is out at once
                    (bot.Wait, bot.WaitSince) = (HangarWait.Leaving, now);
                    cs.SendDocked();
                    if (LeadsMission(bot))   // BM1 — as a carrier that leaves (ManageCarrierGather)
                    {
                        (bot.CarrierHullBought, bot.CarrierGatherUntil, bot.GunnerCarrierId) = (false, null, null);
                        (bot.MissionLaunchPending, bot.Launched) = (false, true);
                    }
                    Console.WriteLine($"{WaitTag(bot)} leaves the hangar with {gunners}/{seats} gunner(s) and {wing} beside the base after {waited:F0} s");
                    return true;
                default:
                    if (now - bot.WaitSince <= HangarAnswerSeconds) return true;
                    bot.Wait = HangarWait.Over;
                    return false;
            }
        }
    }

    /// <summary>For the player's screen, while the ship stands in the hangar and when it goes.</summary>
    internal static string WaitingText(int gunners, int seats, int wing, double waited) =>
        $"waiting for gunners {Math.Min(gunners, seats)}/{seats}, wing {Math.Min(wing, TeamWing)}/{TeamWing}, {Math.Max(0, Math.Ceiling(TeamWaitSeconds - waited)):F0} s";

    internal static string LeavingText(int gunners, int seats, int wing, bool ready) =>
        !ready ? "the base is under attack, launching"
        : gunners >= seats && wing >= TeamWing ? "all aboard, launching"
        : $"launching with gunners {Math.Min(gunners, seats)}/{seats}, wing {Math.Min(wing, TeamWing)}/{TeamWing}";

    private static string WaitTag(ActiveBot bot) => LeadsMission(bot) ? $"[bomb-run] side={bot.Side} {bot.Name}" : "[ai-pilot]";

    internal static bool TeamReady(int gunners, int seats, int wing, double waited) =>
        waited >= TeamWaitSeconds || gunners >= seats && wing >= TeamWing;

    /// <summary>Friends in armed ships near the base the pilot stands in, without the bombers.</summary>
    private static int WingOutside(ClientWorld world, ShipEntity me)
    {
        if (!world.Stations.TryGetValue(me.StationId, out var home) || home.Position is not { Length: 3 } p) return 0;
        var at = Vec3(p);
        return world.Ships.Values.Count(s => s.ShipId != me.ShipId && s.SideId == me.SideId && !s.IsDead && !s.IsGone && s.StationId < 0 && s.ParentId < 0
            && s.SectorId == home.ClusterId && s.Latest is { } pose && !Catalog.IsLifepodHull(s.HullId) && !FliesBomber(s.HullId)
            && CombatTargetSelector.ClassifyTargetId(s.HullId) != BotTargetClass.MinerDrone && (pose.Position - at).Length() < TeamNear);
    }
}
