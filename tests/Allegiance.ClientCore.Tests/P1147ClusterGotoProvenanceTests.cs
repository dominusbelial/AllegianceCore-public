using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Xunit;
using Orientation = Allegiance.Core.Sim.Orientation;

namespace Allegiance.ClientCore.Tests;

/// <summary>
/// P1147 — receiver side of the starmap cluster-goto buoy-id fix.
///
/// <para>Native assigns the cluster-goto buoy a CLIENT-side id
/// (DataBuoyIGC.buoyID defaults to NA, Igc/igc.h:1921 → GenerateNewBuoyID,
/// Igc/buoyigc.cpp:58, Igc/missionigc.h:852-855), the server forwards it
/// unchanged (FedSrv/FedSrv.CPP:5295-5308) and receivers recreate the buoy
/// with the sender's id (clintlib/appmsg.cpp:2660-2686). The port keyed
/// received buoys by (sender, id) (<c>ClientWorld.Orders.cs</c>
/// <c>_senderBuoys</c>, P1137/P1145) while the desktop builder hard-coded
/// <c>BuoyId: 0</c> — so two cluster-goto CHATBUOYs from ONE client landed on
/// the same provenance key: the second overwrote the first, the first order's
/// waypoint resolved to the WRONG sector, and releasing/replacing one order
/// dropped the other's buoy.</para>
///
/// <para>With the sender fixed (Game1.Commanding.cs
/// <c>NextProvisionalBuoyId</c>, the same counter the position orders use),
/// consecutive gotos carry DIFFERENT ids and each order keeps its own entry.
/// These tests pin the receiver-side contract with the ids the fixed sender
/// hands out; the sender-side wire proof (the real RunConsolePickCluster call
/// sites, which FAILS with the pre-fix hard-coded 0) lives in
/// tests/Allegiance.ClientCore.MonoGame.Tests/P1147ClusterGotoBuoyIdTests.cs.</para>
/// </summary>
public sealed class P1147ClusterGotoProvenanceTests
{
    private const short MyShipId = 701;
    private const short Sector = 1;
    private const short Sender = 4;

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

    private static ClientWorld World()
    {
        var world = new ClientWorld();
        world.Apply(new SetCluster
        {
            SectorId = Sector,
            Ship = ServerShipUpdate.FromModel(
                MyShipId,
                new Ship(MyShipId, MakeHull(), Vector3.Zero, Vector3.Zero, Orientation.Identity),
                1u),
            Cookie = 0x1,
        });
        return world;
    }

    /// <summary>A cluster-goto buoy exactly as the FIXED sender builds it
    /// (StarmapClick.BuildClusterGotoBuoy): position (0,0,0),
    /// <c>c_buoyCluster</c>, invisible, and the sender's next allocator id
    /// (sectormap.cpp:1553-1557; Igc/igc.h:1921 buoyID=NA →
    /// Igc/buoyigc.cpp:58 GenerateNewBuoyID).</summary>
    private static DataBuoyIGC ClusterGoto(short cluster, short buoyId) =>
        new([0f, 0f, 0f], cluster, DataBuoyIGC.CBuoyCluster, buoyId, false);

    /// <summary>Deliver one cluster-goto CHATBUOY through the real receive
    /// path (ClientWorld.Callbacks ReceiveChat(ChatBuoy) →
    /// RegisterCommandBuoy(db, sender)), then the owner-only
    /// QUEUED_COMMAND_UPDATE(215) that names it — the same two-leg delivery
    /// the P1145 fixture uses for waypoint orders.</summary>
    private static void ReceiveClusterGotoOrder(ClientWorld world, short sender, short buoyId, short cluster)
    {
        world.Apply(new ChatBuoy
        {
            Message = "goto",
            Cd = new ChatData
            {
                SidSender = sender,
                ChatTarget = (int)ChatTarget.Individual,
                OidRecipient = MyShipId,
                VoiceOver = -1,
                CommandID = OrderChange.CidGoto,
            },
            Db = ClusterGoto(cluster, buoyId),
        });
        world.Apply(new QueuedCommandUpdate
        {
            CommandId = OrderChange.CidGoto,
            TargetType = IgcObjectType.Buoy,
            TargetId = buoyId,
            SenderId = sender,
        });
    }

    [Fact]
    public void Two_cluster_goto_buoys_from_one_sender_resolve_to_their_own_sectors()
    {
        var world = World();
        // The fixed sender counts its provisional ids DOWN from 30000
        // (Game1.Commanding.cs NextProvisionalBuoyId), so two consecutive
        // cluster-goto orders from ONE client carry different ids.
        ReceiveClusterGotoOrder(world, Sender, 30000, 1052);
        Assert.True(world.TryCommandTarget(world.MyQueuedCommand!.Value, out var first, out _));
        Assert.Equal((short)1052, first);
        Assert.NotNull(world.AcceptQueuedCommand());

        ReceiveClusterGotoOrder(world, Sender, 29999, 1053);
        Assert.True(world.TryCommandTarget(world.MyQueuedCommand!.Value, out var second, out _));
        Assert.Equal((short)1053, second);

        // Both buoys coexist under distinct (sender, id) provenance keys —
        // with the pre-fix hard-coded 0 the second registration overwrote the
        // first and BOTH orders resolved to sector 1053.
        Assert.True(world.TryCommandBuoy(Sender, 30000, out var keptFirst));
        Assert.Equal((short)1052, keptFirst.ClusterId);
        Assert.True(world.TryCommandBuoy(Sender, 29999, out var keptSecond));
        Assert.Equal((short)1053, keptSecond.ClusterId);
    }

    [Fact]
    public void Replacing_one_cluster_goto_order_keeps_the_other_orders_buoy()
    {
        var world = World();
        ReceiveClusterGotoOrder(world, Sender, 30000, 1052);
        Assert.NotNull(world.AcceptQueuedCommand());
        Assert.True(world.TryCommandBuoy(Sender, 30000, out _), "the accepted order names its buoy");

        // A second cluster-goto order from the SAME sender arrives and is
        // accepted, replacing the first (P1145 replace semantics).
        ReceiveClusterGotoOrder(world, Sender, 29999, 1053);
        Assert.NotNull(world.AcceptQueuedCommand());

        // The replaced order's buoy provenance is released…
        Assert.False(world.TryCommandBuoy(Sender, 30000, out _),
            "the replaced order's buoy must be released (P1145 item 2)");
        // …but the LIVE order's buoy SURVIVES. With the pre-fix hard-coded 0
        // both buoys shared the (sender, 0) key and this release dropped the
        // live order's waypoint too.
        Assert.True(world.TryCommandBuoy(Sender, 29999, out var kept));
        Assert.Equal((short)1053, kept.ClusterId);
        Assert.True(world.TryCommandTarget(world.MyAcceptedCommand!.Value, out var sector, out _));
        Assert.Equal((short)1053, sector);
        Assert.DoesNotContain((short)30000, world.CommandBuoys.Keys);
    }

    [Fact]
    public void Releasing_the_pending_cluster_goto_order_keeps_the_accepted_orders_buoy()
    {
        var world = World();
        ReceiveClusterGotoOrder(world, Sender, 30000, 1052);
        Assert.NotNull(world.AcceptQueuedCommand());

        // A second order from the same sender is pending; rejecting it must
        // not touch the ACCEPTED order's buoy (different provenance keys).
        ReceiveClusterGotoOrder(world, Sender, 29999, 1053);
        world.RejectQueuedCommand();

        Assert.True(world.TryCommandBuoy(Sender, 30000, out var accepted));
        Assert.Equal((short)1052, accepted.ClusterId);
        Assert.True(world.TryCommandTarget(world.MyAcceptedCommand!.Value, out var sector, out _));
        Assert.Equal((short)1052, sector);
    }
}
