using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Identity;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.Tools.McpSpawner;

public enum BombMissionPhase { Ordered, Gathering, Flying, Over }

/// <summary>Why a mission is over.</summary>
public enum BombMissionEnd { None, Refused, NoBomber, BomberLost, BaseGone, GivenUp, LeaderGone, TimeUp, Replaced }

/// <summary>BM1 — a bomb run that somebody ordered: one leader, one enemy base.</summary>
public sealed class BombMission(short leader, short enemyBase, double at)
{
    public short Leader { get; } = leader;
    /// <summary>-1 until the leader accepts, when the name in the order fits no base or two.</summary>
    public short Base { get; internal set; } = enemyBase;
    public double OrderedAt { get; } = at;
    /// <summary>When the present phase began; of a mission that is over, when it ended.</summary>
    public double Since { get; internal set; } = at;
    public BombMissionPhase Phase { get; internal set; }
    public BombMissionEnd End { get; internal set; }
    public bool Launched { get; internal set; }
    public bool Open => Phase != BombMissionPhase.Over;
    internal bool SawBase;
    /// <summary>How often the leader had been shot down when it was asked. A docked pilot has its next bomber within a second, so a look at the ship alone can miss a loss.</summary>
    internal int Falls;
}

/// <summary>
/// BM1 — the bomb mission of one side, as every client of the side can read it from what the server tells all of them: the line in the team
/// chat that names leader and base, the order the leader accepted (FedSrv/FedSrv.CPP:13695-13732 sends it to the whole side), and the ships.
/// So the bot programs and the game agree without a message of their own. The caller holds the session's gate.
/// </summary>
public sealed class BombMissionBook
{
    /// <summary>The server takes an order back after 15 seconds (WinTrek.cpp:10583); three more for the way.</summary>
    public const double AcceptSeconds = 18;
    /// <summary>From the acceptance to the launch: home and into the hangar, the purchase, a minute for the team, and some patience with a person.</summary>
    public const double GatherSeconds = 180;
    /// <summary>From the launch to the end. A bomber needs about two minutes across a small map and five across a large one.</summary>
    public const double FlightSeconds = 480;
    /// <summary>Between two missions of a side: as long as a team waits for its bomber, so the next team is new pilots and not the rest of the last.
    /// Together with gathering and flight a side sets off about every four or five minutes, whatever its size.</summary>
    public const double PauseSeconds = 60;
    /// <summary>"Not now" of the commander: long enough to do something else first.</summary>
    public const double NotNowSeconds = 120;

    private const string Before = "Bomb run on ", Between = ": ", After = " leads.";

    /// <summary>The last mission, open or over.</summary>
    public BombMission? Mission { get; private set; }
    public BombMission? Open => Mission is { Open: true } open ? open : null;

    public static string Line(string enemyBase, string leader) => Before + enemyBase + Between + leader + After;

    /// <summary>The order itself: first the line for everybody, then native's order to the one ship, as the command menu sends it.</summary>
    public static void Order(ConnectionSession by, short side, short leader, string leaderName, short enemyBase, string baseName)
    {
        by.SendChat(Line(baseName, leaderName), ChatTarget.Team, side, oidTarget: leader, otTarget: (short)IgcObjectType.Ship);
        if (leader == by.World.MyShipId) by.SendOrderChange(leader, OrderChange.CidAttack, OrderChange.CmdAccepted, IgcObjectType.Station, enemyBase);
        else by.SendChat("", ChatTarget.Individual, leader, commandId: OrderChange.CidAttack, objectModel: true, oidTarget: enemyBase, otTarget: (short)IgcObjectType.Station);
    }

    /// <summary>The line of a mate that names a leader, or null for every other chat.</summary>
    internal static (short Leader, string Base)? Read(ChatMessage chat, ClientWorld world, short side)
    {
        if (chat.ChatTarget != (int)ChatTarget.Team || chat.OtTarget != (short)IgcObjectType.Ship || chat.OidTarget < 0 || chat.Message is not { } text
            || !text.StartsWith(Before, StringComparison.Ordinal) || !text.EndsWith(After, StringComparison.Ordinal)
            || text.IndexOf(Between, Before.Length, StringComparison.Ordinal) is not (> 0 and var end)
            || !world.Ships.TryGetValue(chat.SidSender, out var sender) || sender.SideId != side
            || !world.Ships.TryGetValue(chat.OidTarget, out var leader) || leader.SideId != side) return null;
        return (chat.OidTarget, text[Before.Length..end]);
    }

    /// <summary>What happened since the last look.</summary>
    /// <param name="own">The accepted order when the looking ship is the leader: the server does not send that back to it.</param>
    public void Step(ClientWorld world, StaticCore core, short side, double now, IEnumerable<ChatMessage> news, QueuedCommandState? own = null)
    {
        foreach (var chat in news)
        {
            if (Read(chat, world, side) is not { } said) continue;
            if (Open is { } old) Finish(old, BombMissionEnd.Replaced, now);
            var named = world.Stations.Values.Where(s => s.Name == said.Base && Enemy(world, side, s)).Take(2).ToArray();
            Mission = new(said.Leader, named.Length == 1 ? named[0].StationId : (short)-1, now) { Falls = Falls(world.Ships[said.Leader]) };
        }
        if (Open is not { } open) return;
        if (!world.Ships.TryGetValue(open.Leader, out var leader) || leader.SideId != side) { Finish(open, BombMissionEnd.LeaderGone, now); return; }
        var (command, type, target) = leader.ShipId == world.MyShipId
            ? (own ?? world.MyAcceptedCommand) is { } mine ? (mine.CommandId, mine.TargetType, mine.TargetId) : (OrderChange.CidNone, default, (short)-1)
            : (leader.AcceptedCommandId, (IgcObjectType)(leader.AcceptedTargetType ?? -1), leader.AcceptedTargetId);
        bool holds = command == OrderChange.CidAttack && type == IgcObjectType.Station && target != BotManager.NoObject && (open.Base == BotManager.NoObject || target == open.Base);
        if (holds && open.Base == BotManager.NoObject) open.Base = target;
        bool there = open.Base >= 0 && world.Stations.TryGetValue(open.Base, out var enemy) && Enemy(world, side, enemy);
        if (open.SawBase && !there) { Finish(open, BombMissionEnd.BaseGone, now); return; }
        open.SawBase |= there;

        bool pod = core.HullTypes.TryGetValue(leader.HullId, out var hull) && hull.HasCapability(DataHullTypeIGC.HabmLifepod);
        bool fell = Falls(leader) != open.Falls;
        bool flies = leader.StationId < 0 && leader.ParentId < 0;
        bool bomber = Bomber(core, leader.HullId);
        double lasted = now - open.Since;
        switch (open.Phase)
        {
            case BombMissionPhase.Ordered when holds: Enter(open, BombMissionPhase.Gathering, now); break;
            case BombMissionPhase.Ordered when lasted > AcceptSeconds: Finish(open, BombMissionEnd.Refused, now); break;
            case BombMissionPhase.Gathering when !holds: Finish(open, BombMissionEnd.GivenUp, now); break;
            case BombMissionPhase.Gathering when fell || flies && (pod || leader.IsDead) || lasted > GatherSeconds: Finish(open, BombMissionEnd.NoBomber, now); break;
            case BombMissionPhase.Gathering when flies && bomber: open.Launched = true; Enter(open, BombMissionPhase.Flying, now); break;
            case BombMissionPhase.Flying when fell || !bomber || leader.IsDead: Finish(open, BombMissionEnd.BomberLost, now); break;
            case BombMissionPhase.Flying when !holds: Finish(open, BombMissionEnd.GivenUp, now); break;
            case BombMissionPhase.Flying when lasted > FlightSeconds: Finish(open, BombMissionEnd.TimeUp, now); break;
        }
    }

    /// <summary>The leader said no: the game that asked hears it before the time is up.</summary>
    public void Refused(double now) { if (Open is { Phase: BombMissionPhase.Ordered } asked) Finish(asked, BombMissionEnd.Refused, now); }

    /// <summary>Another battle or another side.</summary>
    public void Forget() => Mission = null;

    /// <summary>A side may begin the next one.</summary>
    public bool MayBegin(double now) => Mission is not { } last || !last.Open && now - last.Since >= PauseSeconds;

    private static void Enter(BombMission mission, BombMissionPhase phase, double now) => (mission.Phase, mission.Since) = (phase, now);
    private static void Finish(BombMission mission, BombMissionEnd why, double now) => (mission.Phase, mission.End, mission.Since) = (BombMissionPhase.Over, why, now);

    private static int Falls(ShipEntity ship) => ship.Player is { } player ? player.NDeaths + player.NEjections : 0;
    internal static bool Bomber(StaticCore core, short hull) =>
        core.HullTypes.TryGetValue(hull, out var type) && Showcase.ClassifyHull(type) == Showcase.HullRole.Bomber;
    internal static bool Enemy(ClientWorld world, short side, DataStationIGC s) => s.SideId >= 0 && s.SideId != side && !world.AreAllied(side, s.SideId);
}

/// <summary>What a pilot who could lead is doing.</summary>
public enum BombPilotState { Docked, DockedInBomber, FlyingBomber, Flying, Fighting, Pod, Turret }

/// <param name="Price">What the bomber costs that this pilot would buy; 0 for one who sits in a bomber.</param>
/// <param name="Lacks">What is missing in the pilot's own purse for it.</param>
public readonly record struct BombPilot(short Ship, bool Person, BombPilotState State, bool CanLead, long Price, long Lacks);

/// <summary>BM1 — who can lead a bomb run, and against which base. The bot commander and the player's game ask the same questions here.
/// The caller holds the session's gate.</summary>
public static class BombMissions
{
    /// <summary>So near a visible enemy a pilot is in a fight.</summary>
    private const float FightRange = 2500f;
    /// <summary>A bomber in flight that is more damaged than this does not begin a run.</summary>
    private const float FitHull = .6f;

    /// <summary>Seats that never fly: the bots' commander and the first connection of each bot program.</summary>
    public static bool IsDesk(string? technicalName) => technicalName is not null && (technicalName.StartsWith("research-cmd", StringComparison.OrdinalIgnoreCase)
        || technicalName.StartsWith("mcp-cmd", StringComparison.OrdinalIgnoreCase) || technicalName.StartsWith("mcp-probe", StringComparison.OrdinalIgnoreCase));

    /// <summary>The nearest enemy base the side knows and can reach; of two at the same distance the one with the lower number.</summary>
    public static DataStationIGC? Target(ClientWorld world, StaticCore core, short side)
    {
        short[] homes = [.. world.Stations.Values.Where(s => s.SideId == side).Select(s => s.ClusterId).Distinct()];
        DataStationIGC? best = null;
        int nearest = int.MaxValue;
        foreach (var s in world.Stations.Values.Where(s => BombMissionBook.Enemy(world, side, s)).OrderBy(s => s.StationId))
        {
            if (core.StationTypes.TryGetValue(s.StationTypeId, out var type) && type.HasCapability(DataStationTypeIGC.SabmPedestal)) continue;   // indestructible (Igc/stationIGC.cpp:127)
            foreach (short home in homes)
                if ((home == s.ClusterId ? 1 : world.Graph?.FindShortestPath(home, s.ClusterId)?.Count) is > 0 and var way && way < nearest) (best, nearest) = (s, way);
        }
        return best;
    }

    /// <summary>The bomber that base sells against that target, a turret bomber if it has one; null when it sells none that harms a base.</summary>
    internal static TechLoadoutSelector.Selection? Sold(ClientWorld world, StaticCore core, short side, short station, DataStationIGC target)
    {
        if (world.DevelopmentTechsFor(side) is not { } techs || !world.Stations.TryGetValue(station, out var dock) || dock.SideId != side
            || !core.StationTypes.ContainsKey(dock.StationTypeId) || !core.StationTypes.TryGetValue(target.StationTypeId, out var enemy)) return null;
        foreach (var own in world.Stations.Values.Where(s => s.SideId == side))
            if (core.StationTypes.TryGetValue(own.StationTypeId, out var type)) techs = techs.Or(TechTreeBitMask.FromBytes(type.TtbmEffects));
        short civ = world.SideRoster?.Sides.Where(s => s.SideId == side).Select(s => (short?)s.CivId).FirstOrDefault() ?? -1;
        if (!core.Civilizations.ContainsKey(civ)) return null;
        return TechLoadoutSelector.Select(core, civ, Showcase.HullRole.Bomber, techs, dock.StationTypeId, enemy, strikePref: TechLoadoutSelector.StrikeHullPref.TurretCarrier)
            is { Strike: not null } bomber ? bomber : null;
    }

    /// <summary>Every pilot of the side (miners, builders and other drones are none) with what it is doing and whether it can lead now.</summary>
    /// <param name="purse">What the one who gives the order can add when the pilot lacks the money.</param>
    /// <param name="desk">Is this ship a seat that never flies?</param>
    public static List<BombPilot> Pilots(ClientWorld world, StaticCore core, short side, DataStationIGC target, long purse, Func<ShipEntity, bool> desk)
    {
        var enemies = world.Ships.Values.Where(s => s.SideId >= 0 && s.SideId != side && !world.AreAllied(side, s.SideId) && s.Visible && !s.IsDead && !s.IsGone
            && s.StationId < 0 && s.Latest is not null).ToArray();
        var sold = new Dictionary<short, TechLoadoutSelector.Selection?>();   // by kind of base: the shop is the same for all who stand in it
        var pilots = new List<BombPilot>();
        foreach (var ship in world.Ships.Values.Where(s => s.SideId == side && s.Player is { PilotType: PlayerInfo.PilotTypePlayer } && !s.IsDead).OrderBy(s => s.ShipId))
        {
            if (desk(ship)) continue;
            bool person = Person(world, ship), bomber = BombMissionBook.Bomber(core, ship.HullId);
            if (ship.ParentId >= 0) { pilots.Add(new(ship.ShipId, person, BombPilotState.Turret, false, 0, 0)); continue; }
            if (ship.StationId >= 0)
            {
                if (bomber) { pilots.Add(new(ship.ShipId, person, BombPilotState.DockedInBomber, true, 0, 0)); continue; }
                TechLoadoutSelector.Selection? shop = null;
                if (world.Stations.TryGetValue(ship.StationId, out var dock) && !sold.TryGetValue(dock.StationTypeId, out shop))
                    sold[dock.StationTypeId] = shop = Sold(world, core, side, ship.StationId, target);
                long price = shop?.Price ?? 0, lacks = Math.Max(0, price - world.WalletByShipId.GetValueOrDefault(ship.ShipId));
                pilots.Add(new(ship.ShipId, person, BombPilotState.Docked, shop is not null && lacks <= Math.Max(0, purse), price, lacks));
                continue;
            }
            bool pod = core.HullTypes.TryGetValue(ship.HullId, out var hull) && hull.HasCapability(DataHullTypeIGC.HabmLifepod);
            bool fights = ship.Latest is { } at && enemies.Any(e => e.SectorId == ship.SectorId && (e.Latest!.Position - at.Position).Length() < FightRange);
            var state = pod ? BombPilotState.Pod : fights ? BombPilotState.Fighting : bomber ? BombPilotState.FlyingBomber : BombPilotState.Flying;
            // A person decides alone whether to come home for a bomber; a bot is never called home for one.
            pilots.Add(new(ship.ShipId, person, state, state == BombPilotState.FlyingBomber && (ship.Latest?.HullFraction ?? 0f) >= FitHull || person && !pod, 0, 0));
        }
        return pilots;
    }

    /// <summary>Bots join as ordinary players; their names, or the server's list of them, tell them from persons.</summary>
    internal static bool Person(ClientWorld world, ShipEntity ship) => ship.Player is { IsHuman: true }
        && !(world.BotLoginShips?.Contains(ship.ShipId) ?? BotPilotNames.IsBot(ship.Player.CharacterName ?? ship.CharacterName ?? "") && !world.AiPilotShips.Contains(ship.ShipId));

    /// <summary>The order in which leaders are chosen when nobody chooses: a bot that sits in a bomber in the hangar, any docked bot, a bot in a bomber
    /// in flight that is not in a fight, and only then a person, docked before flying. Null: this pilot cannot lead now.</summary>
    public static int? Rank(BombPilot pilot) => !pilot.CanLead ? null : pilot switch
    {
        { Person: false, State: BombPilotState.DockedInBomber } => 0,
        { Person: false, State: BombPilotState.Docked } => 1,
        { Person: false, State: BombPilotState.FlyingBomber } => 2,
        { Person: true, State: BombPilotState.DockedInBomber or BombPilotState.FlyingBomber } => 3,
        { Person: true, State: BombPilotState.Docked } => 4,
        { Person: true } => 5,
        _ => null,
    };

    /// <summary>The leader for a run nobody chose one for; the lower number first, so that every program names the same one.</summary>
    /// <param name="persons">No bot can lead for so long that a person may be asked.</param>
    public static BombPilot? Choose(IEnumerable<BombPilot> pilots, IReadOnlySet<short> failed, bool persons) =>
        pilots.Where(p => Rank(p) is not null && !failed.Contains(p.Ship) && (persons || !p.Person)).OrderBy(p => Rank(p)).ThenBy(p => p.Ship)
            .Select(p => (BombPilot?)p).FirstOrDefault();
}
