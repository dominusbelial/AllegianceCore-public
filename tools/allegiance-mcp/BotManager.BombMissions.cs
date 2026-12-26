using System.Collections.Concurrent;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Identity;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.Tools.McpSpawner;

/// <summary>
/// BM1 — bomb missions (port addition, <c>bomb_missions</c>, off by default, on in the skirmish). The bot commander orders one pilot to lead a bomb
/// run on one enemy base; when a person commands, that person orders it from the game. Every bot program reads the mission from what the whole side
/// is told (<see cref="BombMissionBook"/>), so all agree who leads. The leader buys a bomber, waits for gunners and wing as the AI pilot does
/// (<see cref="WaitForTeamMates"/>) and flies to that base. Its team is the team a person's bomber gets (BotManager.HeroBomber.cs).
/// </summary>
internal sealed partial class BotManager
{
    /// <summary>No bot could lead for so long: the commander may ask a person.</summary>
    internal const double PersonAfterSeconds = 60;
    /// <summary>How long the leader waits in the hangar for the money of whoever gave the order.</summary>
    private const double MissionMoneySeconds = 10;

    /// <summary>So long another connection of the side may be behind the leader's own.</summary>
    private const double NewsSeconds = 3;

    /// <summary>The team of a mission when the match gives no team to any other bomber; all programs together.</summary>
    internal readonly record struct MissionTeam(int Escorts, int Nanites, int Wing);

    private sealed class MissionSide
    {
        public readonly BombMissionBook Book = new();
        public readonly Dictionary<ConnectionSession, long> Heard = [];
        public readonly HashSet<short> Failed = [];
        public BombMission? Told;          // the last one whose end was written down
        public long Generation = -1;
        public double NobodySince = double.NaN;
    }

    private volatile bool _bombMissions;
    private MissionTeam _missionTeam;
    private double _missionCheckAt = double.NegativeInfinity;
    private readonly Dictionary<short, MissionSide> _missionSides = [];   // decision thread
    private readonly ConcurrentDictionary<short, short> _missionLeaders = [];

    private sealed partial class ActiveBot
    {
        /// <summary>The base this bot leads a mission against, or -1.</summary>
        public short MissionBase = -1;
        public double MissionSince, MissionGathersSince = double.NaN;
        public string? RoleBeforeMission;
        public short StationOrder = -1;
        public double StationOrderAt = double.NegativeInfinity;
        public QueuedCommandState? RefusedForMission;
        public long MissionLinesRead;
    }

    internal static (bool On, MissionTeam Team) ReadBombMissions(IDictionary<string, System.Text.Json.JsonElement> args)
    {
        int Read(string name, int standard, int most) => !args.TryGetValue(name, out var value) ? standard
            : value.ValueKind == System.Text.Json.JsonValueKind.Number && value.TryGetInt32(out int n) && n >= 0 && n <= most ? n
            : throw new ArgumentException($"spawn_scenario: {name} must be a whole number from 0 to {most}");
        bool on = args.TryGetValue("bomb_missions", out var flag) && (flag.ValueKind is System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False
            ? flag.GetBoolean() : throw new ArgumentException("spawn_scenario: bomb_missions must be true or false"));
        return (on, new(Read("mission_escorts", 4, 20), Read("mission_nanites", 2, 20), Read("mission_wing", 3, 40)));
    }

    internal void SetBombMissions(bool on, MissionTeam team)
    {
        _missionTeam = team;
        _bombMissions = on;
        if (on) Console.WriteLine($"[bomb-run] missions are on: {team.Escorts} escort(s), {team.Nanites} nanite pilot(s), {team.Wing} bombers together");
    }

    /// <summary>The leader of the side's open mission, or -1.</summary>
    private short MissionLeader(short side) => _bombMissions && _missionLeaders.TryGetValue(side, out short leader) ? leader : (short)-1;
    private static bool LeadsMission(ActiveBot bot) => bot.MissionBase >= 0;

    /// <summary>Once a second, every program for its own sides.</summary>
    private void BombMissionTick(ActiveBot[] bots, double now)
    {
        if (!_bombMissions || now - _missionCheckAt < 1) return;
        _missionCheckAt = now;
        foreach (var group in bots.Where(b => b.Cs is not null && IsParticipating(b)).GroupBy(b => b.Side)) ReadMission(group.Key, [.. group], now);
        if (Partition is not { Index: > 0 } && !_adopting) foreach (short side in _missionSides.Keys) OrderBombMission(side, bots, now);
    }

    private void ReadMission(short side, ActiveBot[] bots, double now)
    {
        if (!_missionSides.TryGetValue(side, out var state)) _missionSides[side] = state = new();
        var eyes = bots.FirstOrDefault(b => b.Cs!.World.WorldReady);
        if (eyes?.Cs is not { } cs) return;
        lock (cs.Gate)
        {
            var world = cs.World;
            if (world.MissionGeneration != state.Generation || world.GameOverResult is not null || world.Mission?.Stage != MissionStageMessage.StageStarted)
            {
                state.Generation = world.MissionGeneration;
                state.Book.Forget();
                state.Failed.Clear();
                state.NobodySince = double.NaN;
                state.Heard[cs] = world.Events.ChatSequence;
            }
            else state.Book.Step(world, Catalog.RepresentativeCore(), side, now, world.Events.ChatsAfter(state.Heard.GetValueOrDefault(cs, world.Events.ChatSequence)).ToArray(),
                LeadsMission(eyes) ? new(OrderChange.CidAttack, IgcObjectType.Station, eyes.MissionBase) : null);
        }
        // Any other bot may be the one that looks next time; it goes on where this one stopped.
        state.Heard.Clear();
        foreach (var bot in bots) state.Heard[bot.Cs!] = bot.Cs!.World.Events.ChatSequence;

        var open = state.Book.Open;
        if (open is not null) _missionLeaders[side] = open.Leader; else _missionLeaders.TryRemove(side, out _);
        if (state.Book.Mission is { Open: false } over && over != state.Told)
        {
            state.Told = over;
            if (over.Launched) state.Failed.Clear(); else state.Failed.Add(over.Leader);   // the next one is somebody else
            if (Partition is not { Index: > 0 })
                Console.WriteLine($"[bomb-run] side={side} leader={over.Leader} base={over.Base} ends: {over.End} after {now - over.OrderedAt:F0} s");
        }
        foreach (var bot in bots) FollowMission(bot, open, now);
    }

    /// <summary>The leader's own part: it begins with the order it accepted and ends with the mission.</summary>
    private void FollowMission(ActiveBot bot, BombMission? open, double now)
    {
        if (open?.Leader == bot.ShipId)
        {
            if (!LeadsMission(bot) && open.Phase == BombMissionPhase.Ordered && bot.StationOrder >= 0 && bot.StationOrderAt >= open.OrderedAt - 5) BeginMission(bot, now);
            return;
        }
        if (LeadsMission(bot) && now - bot.MissionSince > NewsSeconds) LeaveMission(bot);
        // What it is by trade it is again when it buys the next ship: until then it flies the bomber as a bomber.
        if (bot.RoleBeforeMission is { } before && (bot.IsPod || Docked(bot))) { bot.Role = before; bot.RoleBeforeMission = null; }
    }

    private static void BeginMission(ActiveBot bot, double now)
    {
        bot.MissionBase = bot.StationOrder;
        bot.MissionSince = now;
        bot.MissionGathersSince = double.NaN;
        bot.Wait = HangarWait.None;
        bot.RoleBeforeMission ??= bot.Role;
        bot.Role = "bomber";
        (bot.HeroShip, bot.HeroWing, bot.HeroWingBase, bot.CrewCall, bot.TargetId) = (null, false, null, null, null);
        (bot.VoiceAnswer, bot.VoiceReplyAt) = (VoiceEvent.Reply, now + 0.5);   // always, where other answers take turns
        Console.WriteLine($"[bomb-run] side={bot.Side} {bot.Name} (ship {bot.ShipId}) leads against base {bot.MissionBase}");
    }

    private static bool Docked(ActiveBot bot)
    {
        lock (bot.Cs!.Gate) return bot.Cs.World.Ships.TryGetValue(bot.ShipId, out var me) && me.StationId >= 0;
    }

    /// <summary>The whole side sees that the run is over, and sees the next one against the same base as a new order.</summary>
    private static void LeaveMission(ActiveBot bot)
    {
        bot.MissionBase = bot.StationOrder = -1;
        bot.Wait = HangarWait.None;
        bot.TargetId = null;
        bot.OrderedCommand = null;
        bot.Cs!.SendOrderChange(bot.ShipId, OrderChange.CidNone, OrderChange.CmdAccepted);
    }

    /// <summary>In <see cref="HandleOrders"/>, before an order is accepted. A leader takes another order only from a person; that ends the run.</summary>
    private static bool RefusesForMission(ActiveBot bot, ConnectionSession cs)
    {
        if (!LeadsMission(bot)) return false;
        QueuedCommandState? asked;
        lock (cs.Gate)
        {
            asked = cs.World.MyQueuedCommand;
            if (asked is not { } order) { bot.RefusedForMission = null; return false; }
            if (order.CommandId == OrderChange.CidAttack && order.TargetType == IgcObjectType.Station && order.TargetId == bot.MissionBase) return false;
            if (cs.World.Ships.TryGetValue(order.SenderId, out var sender) && HeroPerson(cs.World, sender))
            {
                bot.MissionBase = -1;   // the accepted order on the wire changes with this one, so all see the end
                bot.Wait = HangarWait.None;
                return false;
            }
        }
        if (asked != bot.RefusedForMission) cs.SendOrderChange(bot.ShipId, OrderChange.CidNone, OrderChange.CmdQueued);
        bot.RefusedForMission = asked;
        return true;
    }

    /// <summary>Of <see cref="HandleOrders"/>: an order against a base was accepted. The leader's own chat has the line that came just before it; it
    /// begins at once, so that it does not first launch in the ship it was about to buy.</summary>
    private void NoteStationOrder(ActiveBot bot, QueuedCommandState order, double now)
    {
        if (!_bombMissions || bot.Cs is not { } cs || order is not { CommandId: OrderChange.CidAttack, TargetType: IgcObjectType.Station }) return;
        (bot.StationOrder, bot.StationOrderAt) = (order.TargetId, now);
        bool mine;
        lock (cs.Gate)
        {
            mine = cs.World.Events.ChatsAfter(bot.MissionLinesRead).LastOrDefault(c => BombMissionBook.Read(c, cs.World, bot.Side) is not null) is { } line
                && line.OidTarget == bot.ShipId && line.SidSender == order.SenderId;
            bot.MissionLinesRead = cs.World.Events.ChatSequence;
        }
        if (mine) BeginMission(bot, now);
    }

    // ---- the commander ----

    private void OrderBombMission(short side, ActiveBot[] bots, double now)
    {
        var state = _missionSides[side];
        if (!state.Book.MayBegin(now) || !HasBotCommander(side) || HumanCommands(side) || HumanSideCommanded && _humansVsAi!.HumanSide == side) return;
        if (bots.FirstOrDefault(b => b.Side == side && b.Cs is not null && IsParticipating(b)) is not { } one || one.EconomyFree || BaseTruce(one, now)) return;
        ConnectionSession? commander;
        lock (_commanders) _commanders.TryGetValue(side, out commander);
        if (commander is null or { IsDisposed: true } or { Lost: true } or { Reconnecting: true }) commander = one.Cs!;
        lock (commander.Gate)
        {
            var world = commander.World;
            if (world.MySideId != side || world.GameOverResult is not null || world.Mission?.Stage != MissionStageMessage.StageStarted || HumanTookCommand(world, side)) return;
            var core = Catalog.RepresentativeCore();
            if (BombMissions.Target(world, core, side) is not { } target) return;
            long purse = world.MyMoney ?? 0;
            var pilots = BombMissions.Pilots(world, core, side, target, purse, s => BombMissions.IsDesk(s.Player?.CharacterName ?? s.CharacterName));
            // A person only when for a while no bot could: the next one may come home any second.
            var leader = BombMissions.Choose(pilots, state.Failed, persons: now - state.NobodySince >= PersonAfterSeconds);
            if (leader is not { } chosen)
            {
                if (double.IsNaN(state.NobodySince)) state.NobodySince = now;
                else if (now - state.NobodySince >= PersonAfterSeconds) state.Failed.Clear();   // all have had their turn: they are asked again
                return;
            }
            lock (_researchGate)
            {
                if (HumanCommands(side)) return;   // taken while this pass was under way
                state.NobodySince = double.NaN;
                if (chosen.Lacks > 0) commander.SendPlayerDonation(new() { ShipID = chosen.Ship, MoneyGiven = (int)chosen.Lacks });
                var ship = world.Ships[chosen.Ship];
                BombMissionBook.Order(commander, side, chosen.Ship,
                    BotPilotNames.Shown(ship.Player?.CharacterName ?? ship.CharacterName ?? $"ship {chosen.Ship}"), target.StationId, target.Name);
            }
            Console.WriteLine($"[bomb-run] side={side} ordered: leader={chosen.Ship} ({chosen.State}{(chosen.Person ? ", a person" : "")}) base={target.StationId} '{target.Name}'"
                + (chosen.Lacks > 0 ? $", the commander adds {chosen.Lacks}" : ""));
        }
    }

    // ---- the leader ----

    /// <summary>In the hangar: the bomber, the gunners and the wing. True while the leader stands there for the mission.</summary>
    private bool PrepareBombMission(ActiveBot bot, ConnectionSession cs, double now)
    {
        if (!LeadsMission(bot)) return false;
        bool docked, boarded;
        lock (cs.Gate)
        {
            if (!cs.World.Ships.TryGetValue(bot.ShipId, out var me)) return false;
            (docked, boarded) = (me.StationId >= 0, me.ParentId >= 0);
        }
        if (!docked || boarded) return false;
        if (bot.RelaunchAttempts > 0)
        {
            if (now - bot.RelaunchAt < HangarAnswerSeconds) return true;   // it had asked for its next ship already; if it is out, it comes back
            bot.RelaunchAttempts = 0;
        }
        if (WaitForTeamMates(bot, cs, now)) return true;
        if (now - bot.MissionSince < MissionMoneySeconds && bot.Wait == HangarWait.None) return true;   // the money is on its way
        Console.WriteLine($"[bomb-run] side={bot.Side} {bot.Name} gets no bomber and gives up");
        LeaveMission(bot);
        return false;
    }

    /// <summary>What a leader buys: the bomber it sits in, or the best one its base sells.</summary>
    private static TechLoadoutSelector.Selection? MissionLoadout(ActiveBot bot, ClientWorld world, ShipEntity me, long money)
    {
        var core = Catalog.RepresentativeCore();
        if (FliesBomber(me.HullId) && me.Loadout is { Count: > 0 } parts)
            return new(me.HullId, core.HullTypes[me.HullId].Name, [.. parts, .. me.Cargo ?? []], 0, "the bomber it sits in");
        return world.Stations.TryGetValue(bot.MissionBase, out var target) && BombMissions.Sold(world, core, bot.Side, me.StationId, target) is { } sold && sold.Price <= money
            ? sold with { Reason = $"'{sold.HullName}' for a bomb run; cost={sold.Price}" } : null;
    }

    /// <summary>In flight: to the base, or home first for the bomber.</summary>
    private bool TryLeadBombMission(ActiveBot bot, ConnectionSession cs, double now)
    {
        if (!LeadsMission(bot)) return false;
        short sector = CsSector(cs);
        if (sector < 0 || !TryCsPose(cs, bot.ShipId, out var at, out _)) return false;
        bot.LastCluster = sector;
        if (!FliesBomber(ActualHullId(bot)))
        {
            DataStationIGC home;
            lock (cs.Gate) home = DockableHomes(bot, cs).OrderBy(s => FlagDistance(bot, s.ClusterId, Vec3(s.Position))).ThenBy(s => s.StationId).FirstOrDefault();
            if (home.Position is null) return false;
            bot.TargetId = null;
            FlyHomeToDock(bot, cs, home, now);
            return true;
        }
        int wing;
        lock (cs.Gate) wing = cs.World.Ships.Values.Count(s => s.ShipId != bot.ShipId && s.SideId == bot.Side && !s.IsDead && !s.IsGone && s.StationId < 0 && s.ParentId < 0
            && s.SectorId == sector && s.Latest is { } pose && !Catalog.IsLifepodHull(s.HullId) && (pose.Position - at).Length() < KeyMoments.WingRange);
        return LeadTheBombRun(bot, cs, bot.MissionBase, sector, now, wing, HeroWingPatience);
    }
}
