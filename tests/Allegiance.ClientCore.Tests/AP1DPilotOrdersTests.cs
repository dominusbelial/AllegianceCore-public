using System.Collections.Concurrent;
using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Tools.McpSpawner;
using Order = Allegiance.Tools.McpSpawner.PilotOrders.Order;

namespace Allegiance.ClientCore.Tests;

/// <summary>AP1D — which order the AI pilot carries out, and when.</summary>
public sealed class AP1DPilotOrdersTests
{
    private static Order Go(short to, short from = 2) => new(new(OrderChange.CidGoto, IgcObjectType.Station, to, from), "Ann");

    [Fact]
    public void The_next_sector_on_the_way_is_told_and_none_at_its_end()   // DH1
    {
        Assert.Equal((short)5, BotManager.NextOnTheWay([3, 4, 5], 4));
        Assert.Equal((short)-1, BotManager.NextOnTheWay([3, 4, 5], 5));
        Assert.Equal((short)-1, BotManager.NextOnTheWay([3, 4, 5], 9));
        Assert.Equal((short)-1, BotManager.NextOnTheWay([], 3));
    }

    [Fact]
    public void The_first_order_counts_at_once_and_the_newest_wins()
    {
        var orders = new PilotOrders();
        orders.Take(Go(1), 100);
        Assert.Equal(Go(1), orders.Open);
        orders.Take(Go(2, from: 3), 101);                       // somebody else, a second later
        Assert.Equal((Go(1), Go(2, 3)), (orders.Open!.Value, orders.Next!.Value));
        orders.Take(Go(3), 102);                                // of those that wait only the newest is kept
        Assert.False(orders.Step(102.9));
        Assert.True(orders.Step(103));
        Assert.Equal(Go(3), orders.Open);
        Assert.Null(orders.Next);
        orders.Take(Go(4), 500);                                // long after: at once again
        Assert.Equal(Go(4), orders.Open);
    }

    [Fact]
    public void The_same_order_again_changes_nothing()
    {
        var orders = new PilotOrders();
        orders.Take(Go(1), 100);
        for (double t = 100; t < 160; t += 0.5) { orders.Take(Go(1, from: 3), t); Assert.False(orders.Step(t)); }
        Assert.Equal(100, orders.Since);
        orders.Take(Go(2), 160); orders.Take(Go(2), 160.1);
        Assert.Equal(160, orders.Since);
        orders.Take(Go(3), 160.2); orders.Take(Go(2), 160.3);   // "go on": the one in between is forgotten
        Assert.Null(orders.Next);
    }

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public void A_flood_of_orders_does_not_turn_it_in_circles(int seed)
    {
        var random = new Random(seed);
        var orders = new PilotOrders();
        var begun = new List<double>();
        for (double t = 0; t < 600; t += 0.1)
        {
            var before = orders.Open;
            orders.Take(Go((short)random.Next(1, 9), (short)random.Next(2, 6)), t);
            orders.Step(t);
            if (orders.Open?.Command.TargetId != before?.Command.TargetId) begun.Add(t);
        }
        // Six thousand orders in ten minutes. After changes at 0, 3, 9, 21 and 45 s the next one waits past the minute: five in any 60 s.
        Assert.All(begun, from => Assert.InRange(begun.Count(t => t >= from && t < from + PilotOrders.Window - 0.2), 1, 5));
        Assert.True(begun.Count >= 10);                         // and it still obeys
        Assert.All(begun.Zip(begun.Skip(1)), p => Assert.True(p.Second - p.First >= PilotOrders.Pause - 0.11));
        // The count outlives a hand-over, so quick presses of the key do not start it again.
        orders.Begin();
        Assert.Null(orders.Open);
        Assert.True(orders.PauseNow(600) > PilotOrders.Pause);
        int answers = 0;
        for (double t = 700; t < 760; t += 0.1) if (orders.MayAnswer(2, t)) answers++;
        Assert.InRange(answers, 15, 21);
    }

    [Fact]
    public void The_clock_of_the_bomb_run_is_the_servers()
    {
        using var session = new ConnectionSession();
        double computer = (DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds;
        Assert.Equal(computer, BotManager.SharedClock(session), 0);   // before the first echo
        var clock = session.World.ServerClock;
        typeof(OwnShipServerClock).GetField("_ready", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(clock, true);
        typeof(OwnShipServerClock).GetField("_measured", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(clock, true);
        Assert.Equal(clock.ServerTimeMs(Environment.TickCount64) / 1000.0, BotManager.SharedClock(session), 1);
        Assert.True(BotManager.SharedClock(session) < computer / 2);
    }
}

/// <summary>AP1D — the brain in a world made of messages, with a wire that keeps what it sends.</summary>
public sealed partial class BotFixRegressionTests
{
    private const short Mate = 2, Second = 3, Enemy = 4, BotMate = 5;

    private sealed class Ap1dWire : ITransport
    {
        public readonly ConcurrentQueue<byte[]> Sent = new();
        public bool IsConnected => true;
        public ConnectionId LocalId => default;
        public ushort BoundPort => 0;
        public void Host(ushort port = 0) { }
        public void Join(string address, ushort port, string playerName) { }
        public void Shutdown() { }
        public void Send(ConnectionId to, ReadOnlySpan<byte> payload, bool guaranteed) { foreach (var m in FedPacket.Unpack(payload.ToArray())) Sent.Enqueue(m); }
        public void SendCoalescing(ConnectionId to, ReadOnlySpan<byte> payload, int key) => Send(to, payload, false);
        public void SendGuaranteedCoalescing(ConnectionId to, ReadOnlySpan<byte> payload, int key) => Send(to, payload, true);
        public List<ChatMessage> Answers() => [.. Sent.Where(m => FedMessageHeader.Read(m).Fmid == ChatMessage.Fmid).Select(m => ChatMessage.Decode(m))];
    }

    /// <summary>The player's own client while the AI flies: Ann and Bob are persons on our side, one bot is with us, one enemy is near.</summary>
    private sealed class Ap1dWorld : IDisposable
    {
        private readonly bool _saved = ClientWorld.DecisionSnapshotEnabled;
        public readonly ConnectionSession Cs = new();
        public readonly Ap1dWire Wire = new();
        public readonly PilotLease Lease;
        public readonly object Brain;
        public readonly BotManager Bots;
        public readonly PilotOrders Orders = new();
        public ClientWorld World => Cs.World;

        public Ap1dWorld()
        {
            ClientWorld.DecisionSnapshotEnabled = false;
            World.ShowBotPilotNames = true;
            Seat(World);
            DefenseMap(World);
            typeof(ClientWorld).GetProperty("MySideId")!.SetValue(World, (short?)0);
            World.Apply(new ExportStation { Station = Station(101, 0, 2) });
            World.Apply(new ExportStation { Station = Station(200, 1, 3) });
            World.Apply(new ExportStation { Station = Station(201, 1, 9) });          // no way leads there
            Ship(Mate, 0, "Ann", 500); Ship(Second, 0, "Bob", 600); Ship(Enemy, 1, "Foe", 900); Ship(BotMate, 0, "mcp-w1-b001-4523", 700);
            Set(Cs, "_transport", Wire);
            Lease = Cs.LendToPilot();
            Brain = Bot(Cs);
            Set(Brain, "Lease", Lease); Set(Brain, "Orders", Orders);
            Bots = Manager(Brain);
        }

        public void Ship(short id, short side, string name, float x, short hull = 15)
        {
            World.Apply(new PlayerInfo { ShipId = id, ISide = side, CharacterName = name });
            World.Apply(new ExportShip { ShipId = id, SideId = side, HullId = hull, CharacterName = name });
            World.Apply(new SingleShipUpdate { OidTarget = id, Ship = Pose(id, x) });
            World.Apply(new ShipStatusMessage { ShipId = id, HullId = hull, SectorId = 1, StationId = -1, ParentId = -1 });
        }

        public void Ordered(short by, short command, IgcObjectType type, short target, double now)
        {
            World.Apply(new QueuedCommandUpdate { CommandId = command, TargetType = type, TargetId = target, SenderId = by });
            Pass(now);
        }

        public void Pass(double now)
        {
            using var _ = Lease.Enter();
            Call("HandleOrders", Bots, Brain, now);
        }

        public bool Keeps(double now) { using var _ = Lease.Enter(); return (bool)Call("KeepPilotOrder", null, Brain, Cs, now)!; }

        public void Dispose() { Cs.Dispose(); ClientWorld.DecisionSnapshotEnabled = _saved; }
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void AP1D_a_persons_order_is_taken_answered_once_and_shown()
    {
        Allegiance.TestInfra.Require.Artwork();
        using var w = new Ap1dWorld();
        int local = 0;
        w.World.OutgoingChatRequested += _ => local++;
        w.Ordered(Mate, OrderChange.CidAttack, IgcObjectType.Station, 200, 100);
        Assert.Equal((OrderChange.CidAttack, (short)200, Mate), (w.Orders.Open!.Value.Command.CommandId, w.Orders.Open.Value.Command.TargetId, w.Orders.Open.Value.Command.SenderId));
        var answer = Assert.Single(w.Wire.Answers());
        Assert.Equal(((short)1178, Mate, (int)ChatTarget.Individual), (answer.VoiceOver, answer.OidRecipient, answer.ChatTarget));
        Assert.Equal(0, local);                                                         // the game's own key would have answered a second time
        Assert.Null(w.World.MyQueuedCommand);
        Assert.Equal((short)200, w.World.MyAcceptedCommand!.Value.TargetId);             // on the player's HUD, also after taking over
        var shown = (PilotOrder)Call("ShownOrder", null, w.Brain, w.Cs)!;
        Assert.Equal("Ann", shown.Giver);
        Assert.Contains(w.Wire.Sent, m => FedMessageHeader.Read(m).Fmid == OrderChange.Fmid);
        Assert.True(w.Keeps(101));                                                       // no key moment while it stands
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void AP1D_what_it_refuses()
    {
        Allegiance.TestInfra.Require.Artwork();
        using var w = new Ap1dWorld();
        double now = 100;
        void Refused(string why, short by, short command, IgcObjectType type, short target)
        {
            int before = w.Wire.Answers().Count;
            w.Ordered(by, command, type, target, now += 10);
            Assert.True(w.Orders.Open is null && w.Orders.Next is null, why);
            Assert.Null(w.World.MyQueuedCommand);
            Assert.Null(w.World.MyAcceptedCommand);
            var answers = w.Wire.Answers().Skip(before).ToList();
            if (by == Enemy) Assert.Empty(answers);
            else Assert.Equal((short)1185, Assert.Single(answers).VoiceOver);
        }
        Refused("the other side", Enemy, OrderChange.CidGoto, IgcObjectType.Station, 100);
        Refused("attack a friend", Mate, OrderChange.CidAttack, IgcObjectType.Station, 101);
        Refused("no way leads there", Mate, OrderChange.CidAttack, IgcObjectType.Station, 201);
        Refused("not there", Mate, OrderChange.CidGoto, IgcObjectType.Station, 999);
        Refused("capture needs another ship", Mate, OrderChange.CidCapture, IgcObjectType.Station, 200);
        Refused("repair without a nanite", Mate, OrderChange.CidRepair, IgcObjectType.Ship, Second);
        Refused("not an order to fly", Mate, OrderChange.CidJoin, IgcObjectType.Ship, Second);
        Refused("itself", Mate, OrderChange.CidGoto, IgcObjectType.Ship, 1);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void AP1D_a_person_outranks_a_bot_and_never_the_other_way()
    {
        Allegiance.TestInfra.Require.Artwork();
        using var w = new Ap1dWorld();
        w.Ordered(BotMate, OrderChange.CidGoto, IgcObjectType.Station, 100, 100);
        Assert.Null(w.Orders.Open);                                                      // a bot's order keeps its old place, behind the key moments
        Assert.Equal((short)100, Get<QueuedCommandState?>(w.Brain, "OrderedCommand")!.Value.TargetId);
        Assert.Empty(w.Wire.Answers());
        Assert.False(w.Keeps(100.5));
        w.Ordered(Mate, OrderChange.CidAttack, IgcObjectType.Station, 200, 101);
        Assert.Equal((short)200, w.Orders.Open!.Value.Command.TargetId);
        Assert.Null(Get<QueuedCommandState?>(w.Brain, "OrderedCommand"));
        w.Ordered(BotMate, OrderChange.CidGoto, IgcObjectType.Station, 100, 120);
        Assert.Equal((short)200, w.Orders.Open!.Value.Command.TargetId);
        Assert.Null(w.Orders.Next);
        Assert.Equal((short)200, w.World.MyAcceptedCommand!.Value.TargetId);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void AP1D_done_impossible_or_withdrawn_it_goes_on_by_itself()
    {
        Allegiance.TestInfra.Require.Artwork();
        using var w = new Ap1dWorld();
        // Its target dies.
        w.Ordered(Mate, OrderChange.CidAttack, IgcObjectType.Ship, Enemy, 100);
        Assert.True(w.Keeps(101));
        w.World.Apply(new ShipStatusMessage { ShipId = Enemy, HullId = 15, SectorId = -1, StationId = 200, ParentId = -1 });
        Assert.True(w.Keeps(102));
        Assert.False(w.Keeps(102 + PilotOrders.TargetGone));
        Assert.Null(w.Orders.Open);
        Assert.Null(w.World.MyAcceptedCommand);
        // There long enough.
        w.Ordered(Mate, OrderChange.CidGoto, IgcObjectType.Ship, Second, 200);
        w.World.Apply(new SingleShipUpdate { OidTarget = Second, Ship = Pose(Second, 10) });
        Assert.True(w.Keeps(201));
        Assert.True(w.Keeps(201 + PilotOrders.HoldPlace - 1));
        Assert.False(w.Keeps(201 + PilotOrders.HoldPlace));
        // Home, and out again a moment later: the order is done, although the ship was in the hangar between two looks around.
        w.Ordered(Mate, OrderChange.CidGoto, IgcObjectType.Station, 100, 300);
        Assert.True(w.Keeps(300.1));
        void At(short station) => w.World.Apply(new ShipStatusMessage { ShipId = 1, HullId = 15, SectorId = station < 0 ? (short)1 : (short)-1, StationId = station, ParentId = -1 });
        void Look(double now) { using var _ = w.Lease.Enter(); Set(w.Brain, "MomentCheckAt", 1000.0); Call("UpdateMoment", w.Bots, w.Brain, w.Cs, now); }
        Look(300.2); Assert.NotNull(w.Orders.Open);
        At(101); Look(300.3); Assert.NotNull(w.Orders.Open);      // another base: it launches and goes on
        At(100); Look(300.4); Assert.Null(w.Orders.Open);
        At(-1);
        Set(w.Brain, "MomentCheckAt", 0.0);
        // Its giver goes to the other side.
        w.Ordered(Mate, OrderChange.CidAttack, IgcObjectType.Station, 200, 400);
        Assert.NotNull(w.Orders.Open);
        w.Ship(Mate, 1, "Ann", 500);
        w.Pass(401);
        Assert.Null(w.Orders.Open);
        // The ship is lost: the pod flies home and not to the enemy.
        w.Ordered(Second, OrderChange.CidAttack, IgcObjectType.Station, 200, 600);
        Assert.NotNull(w.Orders.Open);
        short pod = Catalog.RepresentativeCore().HullTypes.Values.First(h => Catalog.IsLifepodHull(h.HullId)).HullId;
        w.World.Apply(new ExportShip { ShipId = 1, SideId = 0, HullId = pod, CharacterName = "probe" });
        Assert.False(w.Keeps(601));
        Assert.Null(w.Orders.Open);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void AP1D_the_default_order_is_attack_or_go_there()
    {
        Allegiance.TestInfra.Require.Artwork();
        using var w = new Ap1dWorld();
        w.Ordered(Mate, OrderChange.CidDefault, IgcObjectType.Station, 200, 100);
        Assert.Equal(OrderChange.CidAttack, w.Orders.Open!.Value.Command.CommandId);
        w.Ordered(Mate, OrderChange.CidDefault, IgcObjectType.Station, 101, 200);
        Assert.Equal(OrderChange.CidGoto, w.Orders.Open!.Value.Command.CommandId);
        // A point on the map, sent by the same person.
        w.World.RegisterCommandBuoy(new DataBuoyIGC([300, 0, 0], 1, 0, 29999, true), Mate);
        w.Ordered(Mate, OrderChange.CidGoto, IgcObjectType.Buoy, 29999, 400);
        Assert.Equal(IgcObjectType.Buoy, w.Orders.Open!.Value.Command.TargetType);
        Assert.True(w.Keeps(401));
    }

    /// <summary>Whatever the brain is told or has in mind: money, the command, the ship and the seat stay the person's.</summary>
    [Fact]
    public void AP1D_the_brain_cannot_give_away_what_is_the_players()
    {
        using var w = new Ap1dWorld();
        IFedMessage[] never = [new PlayerDonate { ShipID = Mate, MoneyGiven = 500 }, new SetTeamLeader { SideId = 0, ShipId = Mate }, new QuitMission(), new QuitSide()];
        var send = typeof(ConnectionSession).GetMethod("Send", Fields, [typeof(byte[])])!;
        using (w.Lease.Enter())
            foreach (var m in never) send.Invoke(w.Cs, [FedPacket.Pack([m.Encode()])]);
        Assert.Empty(w.Wire.Sent);
        Assert.Equal(never.Length, w.Lease.Dropped);
        foreach (var m in never) send.Invoke(w.Cs, [FedPacket.Pack([m.Encode()])]);     // the person's own thread may
        Assert.Equal(never.Length, w.Wire.Sent.Count);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void AP1D_an_order_that_is_open_at_the_take_over_is_kept_for_the_eyes_only()
    {
        Allegiance.TestInfra.Require.Artwork();
        using var w = new Ap1dWorld();
        w.Ordered(Mate, OrderChange.CidAttack, IgcObjectType.Station, 200, 100);
        w.Lease.Beat(null, null, (PilotOrder?)Call("ShownOrder", null, w.Brain, w.Cs));
        w.Lease.Revoke();
        while (w.Wire.Sent.TryDequeue(out _)) { }
        Assert.Equal("Ann", w.Lease.OpenOrder!.Giver);
        Assert.NotNull(w.World.MyAcceptedCommand);
        w.Ordered(Second, OrderChange.CidGoto, IgcObjectType.Station, 101, 110);          // the late pass of a brain that is out
        Assert.Empty(w.Wire.Sent);
        Assert.NotNull(w.World.MyQueuedCommand);                                          // the player's to answer
        Assert.Equal((short)200, w.World.MyAcceptedCommand!.Value.TargetId);
    }

    /// <summary>An enemy fighter shoots at the ship in open space and no friend is near. A bomber flies on, with and without a known enemy base,
    /// in every moment and between them; a fighter in the same place turns to fight.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData(true, true)] [InlineData(true, false)] [InlineData(false, true)]
    public void AP1B_a_bomber_pushes_on_and_leaves_fighters_to_its_gunners(bool bomber, bool knowsBase)
    {
        Allegiance.TestInfra.Require.Artwork();
        using var w = new Ap1dWorld();
        if (bomber) w.Ship(1, 0, "probe", 0, Catalog.RepresentativeCore().HullTypes.Values.First(h => h.Name == "Bomber").HullId);
        foreach (short friend in new[] { Mate, Second, BotMate })
            w.World.Apply(new ShipStatusMessage { ShipId = friend, HullId = 15, SectorId = -1, StationId = 100, ParentId = -1 });
        Allegiance.TestInfra.BM1BombRunWorld.Flying(w.World, 1, w.World.Ships[1].HullId);
        Allegiance.TestInfra.BM1BombRunWorld.Flying(w.World, Enemy, 15, x: 900);
        if (!knowsBase) w.World.Apply(new ExportStation { Station = Station(200, 0, 3) });
        Set(w.Brain, "ObjectivesPending", false); Set(w.Brain, "MeetingEngagement", true); Set(w.Brain, "Role", "fighter"); Set(w.Brain, "TargetSector", (short?)3);
        var attackers = Get<IDictionary<short, double>>(w.Brain, "RecentAttackers");
        bool fought = false;
        for (double now = 100; now < 200; now += 0.5)
        {
            attackers[Enemy] = now;
            using var _ = w.Lease.Enter();
            Call("UpdateMoment", w.Bots, w.Brain, w.Cs, now);
            Call("DriveCombat", w.Bots, w.Brain, now, null);
            fought |= Get<short?>(w.Brain, "TargetId") == Enemy;
            w.Lease.Beat(null);
        }
        Assert.Equal(!bomber, fought);
        Assert.True(w.Lease.TryRead(Environment.TickCount64, out ControlData _, out int _));   // it did fly
    }

    /// <summary>The same for the bots' own bombers: on the way, beside an enemy base and in a battle without a base. A pilot of that role in a
    /// borrowed fighter still turns to fight.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData(true, "way", false)] [InlineData(true, "way", true)] [InlineData(true, "base", false)] [InlineData(true, "battle", false)]
    [InlineData(false, "way", false)] [InlineData(false, "battle", false)]
    public void Bots_bombers_keep_pushing_and_leave_fighters_to_their_gunners(bool bomber, string place, bool small)
    {
        Allegiance.TestInfra.Require.Artwork();
        using var w = new Ap1dWorld();
        Set(w.Brain, "Lease", null);   // an ordinary bot, not the AI pilot
        short hull = bomber ? Catalog.RepresentativeCore().HullTypes.Values.First(h => h.Name == "Bomber").HullId : (short)15;
        w.Ship(1, 0, "probe", 0, hull);
        Allegiance.TestInfra.BM1BombRunWorld.Flying(w.World, 1, hull);
        Allegiance.TestInfra.BM1BombRunWorld.Flying(w.World, Enemy, 15, x: 900);
        short here = w.World.Ships[1].SectorId;
        w.World.Apply(new ExportStation { Station = Station(200, 1, place == "base" ? here : (short)3) });
        Set(w.Brain, "ObjectivesPending", false); Set(w.Brain, "MeetingEngagement", small); Set(w.Brain, "Role", "bomber"); Set(w.Brain, "HullId", hull);
        Set(w.Brain, "TargetSector", (short?)(place == "way" ? (short)3 : here));
        var attackers = Get<IDictionary<short, double>>(w.Brain, "RecentAttackers");
        bool fought = false, bombed = false;
        for (double now = 100; now < 130; now += 0.5)
        {
            attackers[Enemy] = now;
            using var _ = w.Lease.Enter();
            Call("DriveCombat", w.Bots, w.Brain, now, null);
            fought |= Get<short?>(w.Brain, "TargetId") == Enemy;
            bombed |= Get<short?>(w.Brain, "TargetId") == 200;
            w.Lease.Beat(null);
        }
        Assert.Equal(!bomber, fought);
        Assert.Equal(bomber && place == "base", bombed);
        Assert.True(w.Lease.TryRead(Environment.TickCount64, out ControlData _, out int _));
    }

    /// <summary>A pilot with nothing to do does not leave the sector, and two who follow each other do not either (seen 2026-12-30: 65 km out).</summary>
    [Trait("Requires", "Artwork")]
    [SkippableTheory]
    [InlineData(1000f, false)] [InlineData(3900f, false)] [InlineData(4100f, true)] [InlineData(60000f, true)]
    public void A_pilot_who_waits_turns_back_before_the_edge(float away, bool back)
    {
        Allegiance.TestInfra.Require.Artwork();
        using var w = new Ap1dWorld();
        Set(w.Brain, "Lease", null);
        Allegiance.TestInfra.BM1BombRunWorld.Flying(w.World, 1, 15, x: away);
        Allegiance.TestInfra.BM1BombRunWorld.Flying(w.World, 7, 15, x: away + 300);
        using var _ = w.Lease.Enter();
        Call("LoiterCombat", w.Bots, w.Brain, 100.0);
        w.Lease.Beat(null);
        Assert.True(w.Lease.TryRead(Environment.TickCount64, out ControlData sent, out int _));
        Assert.Equal(back, MathF.Abs(sent.Yaw) + MathF.Abs(sent.Pitch) > 0.2f);
        Assert.Equal(!back, (bool)Call("FlyWithTheWing", w.Bots, w.Brain, Get<ConnectionSession>(w.Brain, "Cs"), (short)7, w.World.Ships[1].SectorId)!);
    }

    [Theory]
    [InlineData("/x/bin/Release/net10.0/", "Release")] [InlineData("C:\\x\\bin\\Release\\net10.0\\", "Release")] [InlineData("/x/bin/Debug/net10.0/", "Debug")]
    public void A_skirmish_starts_the_bots_of_its_own_build(string running, string first) =>
        Assert.Equal(first, Allegiance.SinglePlayer.SkirmishHost.DriverBuilds(running)[0]);

    [Fact]
    public void The_way_back_goes_well_inside_and_a_far_aleph_gives_more_room()
    {
        Assert.Equal(4000f, LoiterLeash.Reach(0));
        Assert.Equal(9500f, LoiterLeash.Reach(8000));
        Assert.False(LoiterLeash.Back(false, 3999, 4000));
        Assert.True(LoiterLeash.Back(true, 2500, 4000));    // on its way back it goes on
        Assert.False(LoiterLeash.Back(true, 2300, 4000));
    }

    [Fact]
    public void AP1D_others_see_bot_at_the_name_and_the_bots_see_a_person()
    {
        using var w = new Ap1dWorld();
        string Name(short id) => w.World.Ships[id].CharacterName!;
        bool Known(short id) => (bool)Call("KnownBot", null, w.World, w.World.Ships[id])!;
        Assert.True(Known(BotMate));                                                      // "Viper_bot" in the player's own client
        w.World.Apply(new AiPilots { Allowed = true, ShipIds = [Mate] });
        Assert.Equal(("Ann_bot", "Bob"), (Name(Mate), Name(Second)));
        Assert.False(Known(Mate));                                                        // her crew and her wing stay
        w.World.Apply(new PlayerInfo { ShipId = Mate, ISide = 0, CharacterName = "Ann" }); // the roster comes again
        w.World.Apply(new ExportShip { ShipId = Mate, SideId = 0, HullId = 15, CharacterName = "Ann" });
        Assert.Equal("Ann_bot", Name(Mate));
        w.World.Apply(new AiPilots { Allowed = true, ShipIds = [Mate, BotMate, 1], Flying = true });
        Assert.Equal("Viper_bot_bot", Name(BotMate) + (Name(BotMate) == "Viper_bot" ? "_bot" : ""));
        Assert.DoesNotContain("_bot", Name(1));                                           // the own name never changes
        w.World.Apply(new AiPilots { Allowed = true });
        Assert.Equal(("Ann", "Bob"), (Name(Mate), Name(Second)));

        using var bot = new ConnectionSession();                                          // a program that drives bots keeps the plain name
        bot.World.Apply(new PlayerInfo { ShipId = Mate, ISide = 0, CharacterName = "Ann" });
        bot.World.Apply(new AiPilots { Allowed = true, ShipIds = [Mate] });
        Assert.Equal("Ann", bot.World.Ships[Mate].CharacterName);
    }
}
