using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Xunit;
using Orientation = Allegiance.Core.Sim.Orientation;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// P1147 — the starmap cluster-goto buoy uses the CLIENT's buoy-id counter,
/// not a hard-coded 0.
///
/// <para>Native builds the cluster-goto buoy on the client
/// (WinTrek/sectormap.cpp:1553-1566): <c>DataBuoyIGC</c>'s constructor defaults
/// <c>buoyID</c> to <c>NA</c> (Igc/igc.h:1921), so
/// <c>CreateObject(OT_buoy, …)</c> takes the next id from that client's own
/// mission counter (<c>GenerateNewBuoyID()</c> = <c>m_nextBuoyID++</c>,
/// Igc/missionigc.h:852-855, consumed at Igc/buoyigc.cpp:58). The id rides the
/// <c>FM_CS_CHATBUOY(108)</c> export (clintlib/clintlib.cpp:2434-2440); the
/// server forwards the buoy unchanged (FedSrv/FedSrv.CPP:5295-5308) and
/// receivers recreate it with the sender's id (clintlib/appmsg.cpp:2660-2686,
/// self-echo skipped at :2667).</para>
///
/// <para>The port hard-coded <c>BuoyId: 0</c>
/// (Rendering/StarmapClick.cs). Because received buoys are keyed by
/// (sender, id) (<c>ClientWorld.Orders.cs</c> <c>_senderBuoys</c>, P1137/
/// P1145), every starmap goto from one client collided: a second goto
/// overwrote the first one's entry, so a teammate still holding the first
/// order saw its waypoint resolve to the wrong sector, and releasing one
/// order dropped the other's buoy. The fix draws the id from the SAME
/// per-client allocator the position orders use
/// (<c>Game1.Commanding.cs</c> <c>NextProvisionalBuoyId</c>, counting down
/// from 30000 and skipping ids already in <c>World.CommandBuoys</c>).</para>
///
/// <para>These tests drive the REAL desktop call site
/// (<c>Game1.RunConsolePickCluster</c>, the composing starmap-goto leg —
/// console.cpp:1753-1791) over a loopback transport and pin:</para>
/// <list type="number">
/// <item>the allocator helper skips claimed ids and never repeats;</item>
/// <item>two consecutive starmap gotos from one client carry DIFFERENT ids,
/// both distinct from the client's outstanding waypoint id (and from the old
/// hard-coded 0) — with the pre-fix builder this fails because both messages
/// carried id 0;</item>
/// <item>end to end, a receiver that gets both cluster-goto CHATBUOYs from the
/// same sender resolves each order to ITS OWN sector, and accepting the second
/// order (replacing the first) releases the first order's buoy while KEEPING
/// the second order's buoy.</item>
/// </list>
/// </summary>
public sealed class P1147ClusterGotoBuoyIdTests
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Static;
    private const short SenderShipId = 10;

    private static void Set(Game1 game, string name, object value) =>
        typeof(Game1).GetField(name, Hidden)!.SetValue(game, value);

    private static object? Call(Game1 game, string name, params object?[] args) =>
        typeof(Game1).GetMethod(name, Hidden)!.Invoke(game, args);

    private sealed class Site : ITransportSite
    {
        public readonly TaskCompletionSource<ConnectionId> Joined = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly ConcurrentQueue<byte[]> Received = new();
        public void OnPeerJoined(ConnectionId id, string name) => Joined.TrySetResult(id);
        public void OnPeerLeft(ConnectionId id) { }
        public void OnSessionLost() { }
        public void OnReceive(ConnectionId id, ReadOnlySpan<byte> bytes)
        { foreach (var message in FedPacket.Unpack(bytes)) Received.Enqueue(message); }
    }

    private static async Task Until(Func<bool> done)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!done()) await Task.Delay(5, timeout.Token);
    }

    /// <summary>Headless Game1 wired for the composing starmap-goto leg:
    /// the P748 discipline (GetUninitializedObject + explicit field install),
    /// with the chat compose already active so RunConsolePickCluster takes the
    /// command-compose goto branch (console.cpp:1753-1791). GetUninitializedObject
    /// skips field initializers, so the allocator counter must be installed
    /// explicitly at its production starting value (Game1.Commanding.cs
    /// <c>_positionBuoyId = 30000</c>).</summary>
    private static Game1 Headless(ConnectionSession session)
    {
        var game = (Game1)RuntimeHelpers.GetUninitializedObject(typeof(Game1));
        GC.SuppressFinalize(game);
        Set(game, "_session", session);
        Set(game, "_chatRecipient", new ChatSubjects());
        Set(game, "_chatActive", true);
        Set(game, "_composeState", NativeComposeState.Chat);
        Set(game, "_positionBuoyId", (short)30000);
        var state = typeof(Game1).GetField("_state", Hidden)!;
        state.SetValue(game, Enum.Parse(state.FieldType, "Flying"));
        return game;
    }

    /// <summary>A connected loopback sender with own ship <see cref="SenderShipId"/>,
    /// plus an OUTSTANDING waypoint order whose provisional id is
    /// <paramref name="claimedWaypointId"/> (30000 by default) — the id the
    /// goto allocator must skip. Returns the pieces the tests need.</summary>
    private static async Task<(ConnectionSession Session, TcpTransport Host, Site Site, Game1 Game)> BootSenderAsync()
    {
        var site = new Site();
        var host = new TcpTransport(site);
        host.Host(0);
        var session = new ConnectionSession();
        session.Connect(host.BoundPort, "P1147 goto ids");
        await site.Joined.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var w = session.World;
        w.Apply(new SetCluster { SectorId = 1, Ship = ServerShipUpdate.FromValues(SenderShipId, 0, default, 0,
            Vector3.Zero, Orientation.Identity, Vector3.Zero, [0, 0, 0], 1, 1, 1, 1, 1, 0, 1) });
        w.Apply(new ExportShip { ShipId = SenderShipId, SideId = 0, CharacterName = "p1147" });
        // An outstanding waypoint order at the counter's starting id — exactly
        // what the position path leaves claimed in World.CommandBuoys.
        w.RegisterCommandBuoy(new DataBuoyIGC([1f, 2f, 3f], 1, DataBuoyIGC.CBuoyWaypoint, 30000, true));
        return (session, host, site, Headless(session));
    }

    private static async Task<List<ChatBuoy>> DrainChatBuoysAsync(Site site, int count)
    {
        var sent = new List<ChatBuoy>();
        await Until(() =>
        {
            while (site.Received.TryDequeue(out var m))
                if (FedMessageHeader.Read(m).Fmid == ChatBuoy.Fmid)
                    sent.Add(ChatBuoy.Decode(m));
            return sent.Count >= count;
        });
        return sent;
    }

    // ── the allocator itself ────────────────────────────────────────────────

    [Fact]
    public void Provisional_buoy_allocator_skips_claimed_ids_and_never_repeats()
    {
        using var session = new ConnectionSession();
        var game = Headless(session);
        // 30000 is claimed by an outstanding waypoint order (the position path
        // and every received buoy occupy World.CommandBuoys).
        session.World.RegisterCommandBuoy(new DataBuoyIGC([1f, 2f, 3f], 1, DataBuoyIGC.CBuoyWaypoint, 30000, true));

        short id1 = (short)Call(game, "NextProvisionalBuoyId")!;
        short id2 = (short)Call(game, "NextProvisionalBuoyId")!;

        Assert.Equal((short)29999, id1);   // 30000 claimed → skipped
        Assert.Equal((short)29998, id2);   // consecutive ids never repeat
        Assert.NotEqual(id1, id2);
    }

    // ── two consecutive starmap gotos on the wire ───────────────────────────

    [Fact]
    public async Task Two_consecutive_starmap_gotos_carry_different_buoy_ids()
    {
        var (session, host, site, game) = await BootSenderAsync();
        try
        {
            // Two starmap right-clicks while composing → two cluster-goto
            // orders (console.cpp:1753-1791), sectors 7 then 8.
            Call(game, "RunConsolePickCluster", (short)7);
            Call(game, "RunConsolePickCluster", (short)8);
            var sent = await DrainChatBuoysAsync(site, 2);

            Assert.Equal(2, sent.Count);
            Assert.All(sent, c => Assert.Equal("goto", c.Message));
            var id1 = sent[0].Db.BuoyId;
            var id2 = sent[1].Db.BuoyId;

            // P1147: consecutive gotos from one client NEVER share an id…
            Assert.NotEqual(id1, id2);
            // …neither is the old hard-coded 0…
            Assert.NotEqual((short)0, id1);
            Assert.NotEqual((short)0, id2);
            // …and the allocator skipped the outstanding waypoint id (30000),
            // counting down 29999, 29998 exactly like the position orders.
            Assert.DoesNotContain((short)30000, new[] { id1, id2 });
            Assert.Equal((short)29999, id1);
            Assert.Equal((short)29998, id2);

            // The rest of the buoy is still byte-for-byte native
            // (sectormap.cpp:1553-1557): position (0,0,0), c_buoyCluster,
            // invisible, clusterID = the clicked sector.
            foreach (var c in sent)
            {
                Assert.Equal([0f, 0f, 0f], c.Db.Position);
                Assert.Equal(DataBuoyIGC.CBuoyCluster, c.Db.Type);
                Assert.False(c.Db.Visible);
            }
            Assert.Equal((short)7, sent[0].Db.ClusterId);
            Assert.Equal((short)8, sent[1].Db.ClusterId);
        }
        finally
        {
            host.Shutdown();
            session.Dispose();
        }
    }

    // ── end to end: the receiver resolves both orders independently ─────────

    [Fact]
    public async Task Receiver_resolves_two_sender_cluster_goto_orders_and_replacing_one_keeps_the_other()
    {
        var (session, host, site, game) = await BootSenderAsync();
        List<ChatBuoy> sent;
        try
        {
            Call(game, "RunConsolePickCluster", (short)7);
            Call(game, "RunConsolePickCluster", (short)8);
            sent = await DrainChatBuoysAsync(site, 2);
        }
        finally
        {
            host.Shutdown();
            session.Dispose();
        }
        Assert.Equal(2, sent.Count);
        short id1 = sent[0].Db.BuoyId;
        short id2 = sent[1].Db.BuoyId;
        Assert.NotEqual(id1, id2);

        // A teammate receiver (own ship 701 — the sender's ship 10 is a remote
        // provenance key) gets both cluster-goto CHATBUOYs through the REAL
        // receive path (ReceiveChat → RegisterCommandBuoy with the sender).
        var receiver = ReceiverWorld();
        receiver.Apply(sent[0]);
        receiver.Apply(sent[1]);

        // Order #1 (sector 7) resolves to ITS OWN sector…
        receiver.Apply(new QueuedCommandUpdate
        {
            CommandId = OrderChange.CidGoto,
            TargetType = IgcObjectType.Buoy,
            TargetId = id1,
            SenderId = SenderShipId,
        });
        Assert.True(receiver.TryCommandTarget(receiver.MyQueuedCommand!.Value, out var sector1, out _));
        Assert.Equal((short)7, sector1);
        Assert.NotNull(receiver.AcceptQueuedCommand());

        // …and so does order #2 (sector 8) — with the old hard-coded 0 both
        // buoys shared the (sender, 0) provenance key and THIS assertion saw
        // sector 8 for the first order.
        receiver.Apply(new QueuedCommandUpdate
        {
            CommandId = OrderChange.CidGoto,
            TargetType = IgcObjectType.Buoy,
            TargetId = id2,
            SenderId = SenderShipId,
        });
        Assert.True(receiver.TryCommandTarget(receiver.MyQueuedCommand!.Value, out var sector2, out _));
        Assert.Equal((short)8, sector2);
        // While #2 is pending, the accepted #1 still holds its buoy.
        Assert.True(receiver.TryCommandBuoy(SenderShipId, id1, out _));

        // Accepting #2 replaces #1: the replaced order's buoy is released
        // (P1145 semantics), but the LIVE order's buoy SURVIVES — with the old
        // hard-coded 0 the release dropped the shared entry and the live order
        // lost its waypoint too.
        Assert.NotNull(receiver.AcceptQueuedCommand());
        Assert.False(receiver.TryCommandBuoy(SenderShipId, id1, out _),
            "the replaced order's buoy provenance must be released (P1145)");
        Assert.True(receiver.TryCommandBuoy(SenderShipId, id2, out var kept),
            "the live order's buoy must survive the replacement (P1147)");
        Assert.Equal((short)8, kept.ClusterId);
        Assert.True(receiver.TryCommandTarget(receiver.MyAcceptedCommand!.Value, out var acceptedSector, out _));
        Assert.Equal((short)8, acceptedSector);
    }

    // ── receiver fixture (the P1145 world: own ship + hull so orders can be
    //    accepted; LegalQueuedCommand, ClientWorld.Orders.cs) ────────────────

    private const short ReceiverShipId = 701;

    private static DataHullTypeIGC MakeHull() => new(
        Price: 0, TimeToBuild: 0, ModelName: "mdl", IconName: "ico", Name: "test",
        Description: "", GroupId: 0, TtbmRequired: [], TtbmEffects: [],
        Mass: 550f, Signature: 0f, Speed: 120f,
        MaxTurnRates: [4.5f, 4.5f, 4.5f],
        TurnTorques: [5000f, 5000f, 5000f],
        Thrust: 52500f, SideMultiplier: 4f, BackMultiplier: 4f, ScannerRange: 1000f,
        MaxFuel: 100f, Ecm: 0f, Length: 30f, MaxEnergy: 0f, RechargeRate: 0f,
        RipcordSpeed: 0f, RipcordCost: 0f, MaxAmmo: 0, HullId: 999, SuccessorHullId: -1,
        MaxWeapons: 0, MaxFixedWeapons: 0, HitPoints: 518f, HardpointOffset: 740,
        DefenseType: 0, CapacityMagazine: 0, CapacityDispenser: 0, CapacityChaffLauncher: 0,
        PreferredPartsTypes: [], HabmCapabilities: 0, TextureName: "", PmEquipment: [],
        InteriorSound: 0, ExteriorSound: 0, MainThrusterInteriorSound: 0,
        MainThrusterExteriorSound: 0, ManuveringThrusterInteriorSound: 0,
        ManuveringThrusterExteriorSound: 0, Hardpoints: []);

    private static ClientWorld ReceiverWorld()
    {
        var world = new ClientWorld();
        world.Apply(new SetCluster
        {
            SectorId = 1,
            Ship = ServerShipUpdate.FromModel(
                ReceiverShipId,
                new Ship(ReceiverShipId, MakeHull(), Vector3.Zero, Vector3.Zero, Orientation.Identity),
                1u),
            Cookie = 0x1,
        });
        return world;
    }
}
