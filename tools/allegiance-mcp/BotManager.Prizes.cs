using System.Text.Json;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.Tools.McpSpawner;

/// <summary>
/// PZ1 — pilots pick up prizes (port addition, <c>bot_prizes</c>). A prize on the way is taken as a lifepod is, in one approach. A ship short of
/// ammunition or fuel leaves its way for a pack that is close and safe; one that cannot shoot any more takes a pack or goes home, whichever is
/// nearer. What a prize is worth and who takes it is <see cref="PrizePolicy"/>. The server's rules are untouched: it flies into the thing and
/// answers the offer, as a player's client does.
/// </summary>
internal sealed partial class BotManager
{
    /// <summary>A pilot looks around for prizes four times a second.</summary>
    internal const double PrizeLook = 0.25;
    internal const float PackRange = 2000f, DryPackRange = 5000f;
    private const double PrizeGiveUp = 40, DrySeconds = 1.5, SwapPause = 5;

    private sealed partial class ActiveBot
    {
        public short? Prize;   // an object number may be negative: they wrap in a long match
        public bool PrizeOffTheWay, DryGoesHome;
        public double PrizeSince, PrizeSteeredAt, PrizeUntil, PrizeLookAt, DrySince = double.NaN, FuelOutSince = double.NaN, PrizeInventoryAt;
        public ExpandedPartData[]? PrizeParts;
        public readonly HashSet<short> TriedPrizes = [];
    }

    private volatile bool _prizes;
    /// <summary>One switch for every program: <c>ALLEGIANCE_BOT_PRIZES</c> = off or on. Unset: as the scenario or the kind of game says.</summary>
    private readonly bool? _prizesForced = PrizesForced(DriverEnvironment.Get("ALLEGIANCE_BOT_PRIZES"));

    internal static bool? PrizesForced(string? value) => value?.Trim().ToLowerInvariant() switch { "off" or "0" => false, "on" or "1" => true, _ => null };

    /// <summary>On in Humans vs AI and backfill and for a person's AI pilot; a scenario says it with <c>bot_prizes</c>.</summary>
    internal bool Prizes => _prizesForced ?? (_prizes || _backfill || _adopting);

    internal static bool ReadPrizes(IDictionary<string, JsonElement> args) => args.TryGetValue("bot_prizes", out var flag)
        && (flag.ValueKind is JsonValueKind.True or JsonValueKind.False ? flag.GetBoolean() : throw new ArgumentException("spawn_scenario: bot_prizes must be true or false"));

    internal void SetPrizes(bool on)
    {
        _prizes = on;
        if (Prizes) Console.WriteLine("[prize] pilots pick up prizes");
    }

    /// <summary>What a bot's session needs to answer an offered part and to know its own inventory. Without it every part is declined.</summary>
    private void WirePrizes(ConnectionSession cs)
    {
        cs.TreasureMountSource = new PrizeSource(cs, () => Prizes);
        cs.World.PartTypeResolver = id => Prizes && TryPrizePart(id, out var part) ? part : null;
    }

    private static bool TryPrizePart(short id, out DataPartTypeIGC part)
    {
        var core = Catalog.RepresentativeCore();
        return core.PartTypes.TryGetValue(id, out part) || core.TryBuildExpendableLauncher(id, out part);
    }

    /// <summary>Lets the session's own search answer an offer only when the ship can use the part. The session asks with its gate held.</summary>
    internal sealed class PrizeSource(ConnectionSession cs, Func<bool> on) : ITreasureMountSource
    {
        public StaticCore? Core => Catalog.RepresentativeCore();
        public bool TryGetHull(short hullId, out DataHullTypeIGC hull) => Catalog.RepresentativeCore().HullTypes.TryGetValue(hullId, out hull);
        public bool TryGetPart(short partTypeId, out DataPartTypeIGC part) => TryPrizePart(partTypeId, out part) && on()
            && cs.World.MyShipId is { } me && cs.World.Ships.TryGetValue(me, out var own) && own is { StationId: < 0, ParentId: < 0, Loadout: not null }
            && TryPilot(own, out var pilot) && PrizePolicy.Place(Catalog.RepresentativeCore(), pilot, part) != TreasureMountPicker.MountNA;
    }

    private static bool TryPilot(ShipEntity own, out PrizePolicy.Pilot pilot)
    {
        pilot = default;
        if (own.Loadout is not { } parts || !Catalog.RepresentativeCore().HullTypes.TryGetValue(own.HullId, out var hull)) return false;
        pilot = own.Latest is { } l ? new(hull, parts, own.Cargo ?? [], l.HullFraction, l.ShieldFraction, l.EnergyFraction, l.AmmoFraction, l.FuelFraction)
            : new(hull, parts, own.Cargo ?? []);
        return true;
    }

    /// <summary>A duty that comes before any prize, also for a ship that cannot shoot: a bomb run and its team, an escort, a flag, a player's order.</summary>
    private bool PrizeDuty(ActiveBot bot) => bot.FinaleBomberActive || bot.FinaleBomberReserved || bot.FinaleEscort || LeadsMission(bot) || bot.HeroShip is not null
        || bot.SupportRefitting || bot.FlagTask is not (FlagDuty.None or FlagDuty.Hunt) || ObeysPlayer(bot);

    /// <summary>A bomber on a run keeps pushing. It takes what lies on its way, spare bombs for example, and never turns off for more.</summary>
    private bool PrizeInPassing(ActiveBot bot) => PrizeDuty(bot) && !ObeysPlayer(bot) && !bot.SupportRefitting && bot.FlagTask == FlagDuty.None && FliesBomber(ActualHullId(bot));

    /// <summary>At the enemy's base the bombs come first. The caller holds the gate.</summary>
    private static bool EnemyBaseIn(ConnectionSession cs, short side, short sector) =>
        cs.World.Stations.Values.Any(s => s.ClusterId == sector && s.SideId >= 0 && s.SideId != side && !cs.World.AreAllied(side, s.SideId));

    /// <summary>Prizes that a pilot of this program is flying to: the others leave them alone.</summary>
    private System.Collections.Concurrent.ConcurrentDictionary<(short Side, short Prize), (short Ship, double Seen)>? _prizeTakers;

    private bool TakenByMate(ActiveBot bot, short prize, double now) =>
        _prizeTakers is { } takers && takers.TryGetValue((bot.Side, prize), out var taker) && taker.Ship != bot.ShipId && now >= taker.Seen && now - taker.Seen < 1;

    private static bool Ordered(ActiveBot bot) => bot.OrderedCommand is not null || bot.OrderedTargetId is not null;

    /// <summary>True when the pilot flies to a prize, or home for ammunition, this tick.</summary>
    private bool TryTakePrize(ActiveBot bot, ConnectionSession cs, short sector, double now)
    {
        if (!Prizes || sector < 0 && !bot.DryGoesHome || bot.IsPod || bot.Prize is null && !bot.DryGoesHome && now < bot.PrizeLookAt) return false;
        bool look = now >= bot.PrizeLookAt;
        if (look) bot.PrizeLookAt = now + PrizeLook * (0.9 + 0.2 * ((bot.ShipId * 7 & 15) / 15.0));   // not all in the same pass
        if (bot.Prize is not null && now - bot.PrizeSteeredAt > 1) DropPrize(bot, "was interrupted");   // a jump, a pod, another duty: that was the one approach
        bot.PrizeSteeredAt = now;
        bool passing = PrizeInPassing(bot);
        if (!passing && PrizeDuty(bot)) { DropPrize(bot, "has a duty"); bot.DryGoesHome = false; return false; }
        var core = Catalog.RepresentativeCore();
        Vector3 goal = default;
        ShipState mine = default, it = default;
        bool dry, off = bot.PrizeOffTheWay;
        lock (cs.Gate)
        {
            if (!cs.World.Ships.TryGetValue(bot.ShipId, out var me)) return false;
            if (me.StationId >= 0)
            {
                if (!bot.DryGoesHome) return false;
                (bot.DryGoesHome, bot.MissionLaunchPending) = (false, true);   // home: buy and launch again
                Tell(bot, $"is home for ammunition, station={me.StationId}");
                return true;
            }
            if (me.ParentId >= 0 || me.Latest is not { } pose || !TryPilot(me, out var pilot)) return false;
            if (look) KeepPrizeInventory(bot, cs, me, pilot, now);
            dry = !passing && PrizePolicy.GunsEmpty(core, pilot);
            if (!dry) (bot.DrySince, bot.DryGoesHome) = (double.NaN, false);
            else if (double.IsNaN(bot.DrySince)) bot.DrySince = now;
            if (bot.Prize is not null && LetsGo(bot, cs, pose, pilot, sector, dry, passing, now, look) is { } why)
                DropPrize(bot, why);
            if (bot.Prize is null && look && FindPrize(bot, cs, pose, pilot, sector, dry, passing, now) is { } found)
            {
                var t = cs.World.Treasures[found.Id];
                // Twice the time a straight flight takes, but no less than for a lifepod.
                double time = Math.Clamp(2 * (t.Position - pose.Position).Length() / Math.Max(40f, pose.Velocity.Length()), PickupGiveUp, PrizeGiveUp);
                (bot.Prize, bot.PrizeOffTheWay, bot.PrizeSince, bot.PrizeUntil) = (found.Id, found.Off, now, now + time);
                off = found.Off;
                bot.TriedPrizes.Add(found.Id);
                Tell(bot, $"goes for {t.Code} {t.PayloadId} treasure={found.Id} sector={sector} {(off ? dry ? "empty" : "low" : passing ? "bomber-in-passing" : "on-the-way")}");
            }
            if (bot.Prize is not null)
            {
                var t = cs.World.Treasures[bot.Prize.Value];
                (goal, it, mine) = (t.Position, new(t.Position, Orientation.Identity, t.Velocity), new(pose.Position, pose.Orientation, pose.Velocity));
            }
        }
        if (bot.Prize is not null)
        {
            LazyInitializer.EnsureInitialized(ref _prizeTakers)[(bot.Side, bot.Prize.Value)] = (bot.ShipId, now);
            if (!passing) bot.TargetId = null;
            // The last stretch as to a lifepod: one pass that touches. Before that the way round rocks and stations.
            if ((goal - mine.Position).Length() < PickupAhead) cs.CommandControls(FlyToMeet(ActualHullId(bot), mine, it), 0);
            else CombatFlyTo(bot, goal, off ? 5f : 0f, off ? 150f : 0f, 0);
            bot.LastCluster = sector;
            return true;
        }
        return dry && now - bot.DrySince >= DrySeconds && GoHomeForAmmo(bot, cs, now);
    }

    private static void DropPrize(ActiveBot bot, string why)
    {
        if (bot.Prize is not null) Tell(bot, $"treasure={bot.Prize} {why}");
        (bot.Prize, bot.PrizeOffTheWay) = (null, false);
    }

    /// <summary>A line for the log, with the time of day: the proof tool lays the logs of all bot programs side by side.</summary>
    private static void Tell(ActiveBot bot, string what) => Console.WriteLine($"[prize] {DateTime.UtcNow:HH:mm:ss.fff} side={bot.Side} ship={bot.ShipId} {what}");

    /// <summary>Why the pilot flies on without the prize, or null while it goes for it. No second try. The caller holds the gate.</summary>
    private static string? LetsGo(ActiveBot bot, ConnectionSession cs, ServerShipUpdate pose, PrizePolicy.Pilot pilot, short sector, bool dry, bool passing, double now, bool look)
    {
        if (bot.Prize is not { } id || !cs.World.Treasures.TryGetValue(id, out var t) || t.ClusterId != sector) return "is gone";
        if (now > bot.PrizeUntil) return "takes too long";
        if (!bot.PrizeOffTheWay && (t.Position - pose.Position) * pose.Velocity < 0f) return "missed";
        if (!look) return null;
        if (!dry && !passing && Ordered(bot)) return "has an order";
        if (passing && EnemyBaseIn(cs, bot.Side, sector)) return "comes after the bombs";
        var core = Catalog.RepresentativeCore();
        if (!(bot.PrizeOffTheWay ? PrizePolicy.Refills(core, pilot, t.Code, t.PayloadId, true, true) : PrizePolicy.Wants(core, pilot, t.Code, t.PayloadId, t.Amount))) return "no longer wanted";
        if (!dry && PrizeFight(bot, cs, pose.Position, sector, now) || bot.PrizeOffTheWay && EnemyNear(cs, bot.Side, sector, t.Position)) return "waits for a fight";
        return PrizeIsMine(cs.World, bot.Side, bot.ShipId, sector, t.Position, pose) ? null : "goes to a nearer mate";
    }

    private static bool PrizeFight(ActiveBot bot, ConnectionSession cs, Vector3 at, short sector, double now)
    {
        foreach (var hit in bot.RecentAttackers) if (now - hit.Value < ThreatWindowSeconds) return true;
        return EnemyNear(cs, bot.Side, sector, at);
    }

    private static bool EnemyNear(ConnectionSession cs, short side, short sector, Vector3 at)
    {
        foreach (var ship in cs.World.Ships.Values)
            if (ship.SideId >= 0 && ship.SideId != side && ship.SectorId == sector && ship.Latest is { } l && (l.Position - at).Length() < PickupEnemyRange
                && FlagVisible(cs.World, ship) && !cs.World.AreAllied(side, ship.SideId) && !HullCan(ship.HullId, DataHullTypeIGC.HabmLifepod)
                && CombatTargetSelector.ClassifyTargetId(ship.HullId) != BotTargetClass.MinerDrone) return true;
        return false;
    }

    /// <summary>No team mate who can pick up has the better claim. From the world alone, so that every program says the same.</summary>
    internal static bool PrizeIsMine(ClientWorld world, short side, short self, short sector, Vector3 prize, ServerShipUpdate pose)
    {
        var offset = prize - pose.Position;
        var me = new PrizePolicy.Rival(self, PrizePolicy.Comes(offset, pose.Velocity), offset.Length());
        foreach (var ship in world.Ships.Values)
        {
            if (ship.ShipId == self || ship.SideId != side || ship.SectorId != sector || ship.StationId >= 0 || ship.ParentId >= 0 || ship.IsDead
                || ship.Latest is not { HullFraction: > 0f } l) continue;
            var theirs = prize - l.Position;
            if (PrizePolicy.Yields(me, new(ship.ShipId, PrizePolicy.Comes(theirs, l.Velocity), theirs.Length()))
                && HullCan(ship.HullId, DataHullTypeIGC.HabmRescue) && CombatTargetSelector.ClassifyTargetId(ship.HullId) != BotTargetClass.MinerDrone) return false;
        }
        return true;
    }

    /// <summary>The best prize this ship sees now. The caller holds the gate.</summary>
    private (short Id, bool Off)? FindPrize(ActiveBot bot, ConnectionSession cs, ServerShipUpdate pose, PrizePolicy.Pilot pilot, short sector, bool dry, bool passing, double now)
    {
        if (!pilot.Hull.HasCapability(DataHullTypeIGC.HabmRescue)) return null;   // only such a hull picks anything up (treasureIGC.h:86-87)
        var core = Catalog.RepresentativeCore();
        if (passing && EnemyBaseIn(cs, bot.Side, sector)) return null;
        bool ammo = dry || !passing && PrizePolicy.NeedsAmmo(core, pilot), fuel = !dry && !passing && PrizePolicy.NeedsFuel(core, pilot);
        if (dry && PrizePolicy.Packs(core, pilot.Cargo, false) > 0) return null;   // it has a pack and opens it
        if (!dry && !passing && Ordered(bot)) return null;
        // Cheap questions first: in most looks nothing lies on the way. The three nearest are asked about the team mates.
        List<(float Distance, TreasureEntity Prize, bool Off)>? found = null;
        foreach (var t in cs.World.Treasures.Values)
        {
            if (t.ClusterId != sector || bot.TriedPrizes.Contains(t.TreasureId) || TakenByMate(bot, t.TreasureId, now)) continue;
            var offset = t.Position - pose.Position;
            float d = offset.Length();
            if (d > (dry ? DryPackRange : ammo || fuel ? PackRange : PickupAhead)) continue;
            bool off = (ammo || fuel) && PrizePolicy.Refills(core, pilot, t.Code, t.PayloadId, ammo, fuel);
            if (off || !dry && (passing ? PrizePolicy.InPassing(offset, pose.Velocity) && PrizePolicy.WantsInPassing(core, pilot, t.Code, t.PayloadId, t.Amount)
                    : PodOnTheWay(offset, pose.Velocity) && PrizePolicy.Wants(core, pilot, t.Code, t.PayloadId, t.Amount))) (found ??= []).Add((d, t, off));
        }
        if (found is null || !dry && PrizeFight(bot, cs, pose.Position, sector, now)) return null;
        foreach (var (d, t, off) in found.OrderBy(f => f.Distance).Take(3))
        {
            if (off && EnemyNear(cs, bot.Side, sector, t.Position) || !PrizeIsMine(cs.World, bot.Side, bot.ShipId, sector, t.Position, pose)) continue;
            if (dry && bot.Lease is null && DockableHomes(bot, cs).Any(h => h.ClusterId == sector && (Vec3(h.Position) - pose.Position).Length() < d)) return null;   // home is nearer
            return (t.TreasureId, off);
        }
        return null;
    }

    /// <summary>Guns empty and no pack nearer: dock, buy and launch again. A person's AI pilot does not leave the field with the person's ship.</summary>
    private bool GoHomeForAmmo(ActiveBot bot, ConnectionSession cs, double now)
    {
        if (bot.Lease is not null) return false;
        DataStationIGC[] homes;
        lock (cs.Gate)
        {
            if (cs.World.Ships.TryGetValue(bot.ShipId, out var me) && TryPilot(me, out var pilot) && PrizePolicy.Packs(Catalog.RepresentativeCore(), pilot.Cargo, false) > 0) return false;
            homes = DockableHomes(bot, cs);
        }
        var home = homes.OrderBy(s => FlagDistance(bot, s.ClusterId, Vec3(s.Position))).FirstOrDefault();
        if (home.Position is null) return false;
        if (!bot.DryGoesHome) Tell(bot, $"guns empty, goes home to station={home.StationId}");
        bot.DryGoesHome = true;
        bot.TargetId = null;
        FlyHomeToDock(bot, cs, home, now);
        return true;
    }

    /// <summary>Opens a pack when the server's own reload could not (it acts only on the shot that empties the ship, shipIGC.h:597-650), and puts
    /// a better gun or shield from the hold into its mount while no enemy is near. The caller holds the gate.</summary>
    private void KeepPrizeInventory(ActiveBot bot, ConnectionSession cs, ShipEntity me, PrizePolicy.Pilot pilot, double now)
    {
        var core = Catalog.RepresentativeCore();
        // Empty for a while: the server's own reload has had its turn, so a pack that is still listed is really there.
        if (pilot.Fuel > 0f) bot.FuelOutSince = double.NaN; else if (double.IsNaN(bot.FuelOutSince)) bot.FuelOutSince = now;
        if (now < bot.PrizeInventoryAt) return;
        if (!double.IsNaN(bot.DrySince) && now - bot.DrySince >= DrySeconds && PrizePolicy.Reload(core, pilot, fuel: false) is { } ammo) { Open(ammo); return; }
        if (now - bot.FuelOutSince >= DrySeconds && PrizePolicy.UsesFuel(core, pilot) && PrizePolicy.Reload(core, pilot, fuel: true) is { } fuel) { Open(fuel); return; }
        if (bot.Lease is not null || !bot.TechLoadouts || IsSupport(bot) || FliesBomber(me.HullId)) return;   // a bomber keeps the load it was bought with
        if (!me.Loadout!.SequenceEqual(bot.PrizeParts ?? []))
        {
            // The guns and missiles the pilot aims with follow what is mounted now.
            bot.PrizeParts = [.. me.Loadout!];
            if (!me.Loadout!.Any(p => p.PartId == bot.WeaponPartId)) bot.WeaponPartId = Catalog.FirstWeaponPartId(bot.PrizeParts);
            if (!me.Loadout!.Any(p => p.PartId == bot.LauncherPartId))
            {
                bot.LauncherPartId = bot.PrizeParts.Where(p => core.Launchers.TryGetValue(p.PartId, out var l) && core.MissileTypes.ContainsKey(l.ExpendabletypeId))
                    .Select(p => (short?)p.PartId).FirstOrDefault();
                bot.MissileReadyTime = bot.LauncherPartId is { } id ? Catalog.LauncherReadyTime(id) : 0;
            }
            bot.MineDispenserPartId = FindMineDispenser(bot.PrizeParts);
        }
        if (pilot.Cargo.Count == 0 || PrizePolicy.Swap(core, pilot) is not { } swap || PrizeFight(bot, cs, me.Latest!.Position, me.SectorId, now)) return;
        cs.SendSwapPart(swap.Type, swap.From, swap.To);
        bot.PrizeInventoryAt = now + SwapPause;
        Tell(bot, $"mounts the better {swap.Type} from {swap.From} at {swap.To}");

        void Open(ReloadData pack)
        {
            cs.SendReload([pack]);
            bot.PrizeInventoryAt = now + SwapPause;
            Tell(bot, $"opens the pack at {pack.Mount}");
        }
    }
}
