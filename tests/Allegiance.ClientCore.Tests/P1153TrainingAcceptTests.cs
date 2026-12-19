using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.ClientCore.Training;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.SinglePlayer;
using Allegiance.TestInfra;

namespace Allegiance.ClientCore.Tests;

/// <summary>
/// P1153 — a training mission's commander-issued queued GOTO must be ACCEPTED.
///
/// <para><b>Native path.</b> Mission 4 goal 03 creates a waypoint buoy with
/// <c>CreateWaypointAction</c> and immediately issues
/// <c>SetCommandAction(pShip, c_cmdQueued, OT_buoy, buoyID, c_cidGoto)</c>
/// (<c>training/mission4.cpp:331-337</c>) — the order names a REAL mission buoy, and
/// native's accept gate is only <c>pmodel &amp;&amp; GetShip()-&gt;LegalCommand(cid, pmodel)</c>
/// (<c>WinTrek/WinTrek.cpp:10652-10656</c>). The accept itself then writes both slots
/// (SetTarget + SetAccepted, <c>WinTrek.cpp:10682-10683</c>); in this port the current
/// slot rides the client glue's ChangeSelection path
/// (<c>P1153TrainingAcceptWindowTests</c> asserts it on the real handler).</para>
///
/// <para><b>Port defect (P1137 regression).</b> The port delivers the same order over
/// the wire (<c>QUEUED_COMMAND_UPDATE</c> 215) carrying
/// <c>SenderId = CommanderShip.Id</c> (<c>TrainingHost.IssueCommand</c> →
/// <c>Server.QueueCommandForPlayer</c>), while the mission's own waypoint was
/// registered locally only (<c>ClientTrainingSite.CreateWaypoint</c> →
/// <c>RegisterCommandBuoy(buoy)</c>, provenance <c>Na</c>). P1137 keyed every buoy
/// resolution by the order's sender, so the commander's order could not resolve the
/// mission's own buoy: <c>LegalQueuedCommand</c> returned false,
/// <c>AcceptQueuedCommand</c> consumed nothing, and the order stayed queued forever
/// — the observed Mission 4 goal 3.5 stall (P1152 § Window blocked).</para>
/// </summary>
[Collection("Training")]
public sealed class P1153TrainingAcceptTests
{
    private const short MyShipId = 8096;
    private const short Sector = 1030;
    private const short BuoyId = 700;

    private static DataHullTypeIGC MakeHull() => new(
        Price: 0, TimeToBuild: 0, ModelName: "mdl", IconName: "ico", Name: "test",
        Description: "", GroupId: 0, TtbmRequired: [], TtbmEffects: [],
        Mass: 550f, Signature: 0f, Speed: 120f,
        MaxTurnRates: [4.5f, 4.5f, 4.5f],
        TurnTorques: [5000f, 5000f, 5000f],
        Thrust: 52500f, SideMultiplier: 4f, BackMultiplier: 4f, ScannerRange: 1000f,
        MaxFuel: 100f, Ecm: 0f, Length: 30f, MaxEnergy: 0f, RechargeRate: 0f,
        RipcordSpeed: 0f, RipcordCost: 0f, MaxAmmo: 0, HullId: 486, SuccessorHullId: -1,
        MaxWeapons: 0, MaxFixedWeapons: 2, HitPoints: 518f, HardpointOffset: 740,
        DefenseType: 0, CapacityMagazine: 0, CapacityDispenser: 0, CapacityChaffLauncher: 0,
        PreferredPartsTypes: [], HabmCapabilities: 0, TextureName: "", PmEquipment: [],
        InteriorSound: 0, ExteriorSound: 0, MainThrusterInteriorSound: 0,
        MainThrusterExteriorSound: 0, ManuveringThrusterInteriorSound: 0,
        ManuveringThrusterExteriorSound: 0, Hardpoints: []);

    private static ClientWorld WorldWithOwnShip(short shipId = MyShipId)
    {
        var world = new ClientWorld();
        world.Apply(new SetCluster
        {
            SectorId = Sector,
            Ship = ServerShipUpdate.FromModel(
                shipId,
                new Ship(shipId, MakeHull(), Vector3.Zero, Vector3.Zero, Orientation.Identity),
                1u),
            Cookie = 0x1,
        });
        return world;
    }

    private static DataBuoyIGC Buoy(short id, float x, short sector = Sector) =>
        new([x, 0f, 0f], sector, DataBuoyIGC.CBuoyWaypoint, id, true);

    /// <summary>⭐ The regression: Mission 4 goal 03's scripted waypoint is created by
    /// the production training site and then ordered by the commander; the accept key
    /// must consume it (native <c>pmodel &amp;&amp; LegalCommand</c>,
    /// <c>WinTrek.cpp:10655-10656</c>) and write the current slot exactly like
    /// native SetTarget.</summary>
    [SkippableFact, Trait("Requires", "Artwork")]
    public void Commander_queued_goto_to_the_missions_own_buoy_is_accepted()
    {
        Require.Artwork();
        using var host = TrainingHost.Start(TrainingHost.EnemyEngagement);
        using var connection = new ConnectionSession();
        var world = WorldWithOwnShip();
        var site = new ClientTrainingSite(new ClientTrainingFacilities
        {
            World = () => world,
            Session = connection,
            Host = host,
        });

        // Mission 4 goal 03 (mission4.cpp:331-336): the mission's own waypoint, then
        // the commander's queued goto for it.
        site.CreateWaypoint(BuoyId, new System.Numerics.Vector3(4000f, 0f, 0f), Sector,
            DataBuoyIGC.CBuoyWaypoint, visible: true);
        world.Apply(new QueuedCommandUpdate
        {
            CommandId = OrderChange.CidGoto,
            TargetType = IgcObjectType.Buoy,
            TargetId = BuoyId,
            SenderId = (short)site.CommanderId,
        });

        Assert.Equal(BuoyId, world.MyQueuedCommand!.Value.TargetId);
        Assert.True(world.LegalQueuedCommand(world.MyQueuedCommand.Value),
            "the mission's own buoy is a real mission model (missionigc.h:852-855) — the commander's order must resolve it");

        var accepted = world.AcceptQueuedCommand();

        Assert.NotNull(accepted);                        // RED before the fix: legality refused it
        Assert.Equal(OrderChange.CidGoto, accepted!.Value.CommandId);
        Assert.Equal(IgcObjectType.Buoy, accepted.Value.TargetType);
        Assert.Equal(BuoyId, accepted.Value.TargetId);
        Assert.Null(world.MyQueuedCommand);              // native SetCommand(c_cmdQueued, NULL, c_cidNone)
        Assert.Equal(accepted, world.MyAcceptedCommand);

        // Both resolutions native has: the commander's order's provenance, and the
        // mission's own id (the client autopilot / by-id readers).
        Assert.True(world.TryCommandBuoy((short)site.CommanderId, BuoyId, out var bySender));
        Assert.True(world.TryCommandBuoy(BuoyId, out var byId));
        Assert.Equal(bySender.Position, byId.Position);
        // The native SetTarget half of the accept (the c_cmdCurrent slot the plan is
        // built from, WinTrek.cpp:10682-10683) rides the client glue's
        // ChangeSelection path; P1153TrainingAcceptWindowTests asserts it on the real
        // handler (`world.MyCurrentCommand` and the host plan).
    }

    /// <summary>P1137's subject stays fixed at the lookup level: a RECEIVED buoy keeps
    /// its provenance and still wins over a same-numbered local buoy, and a different
    /// sender gets no fallback.</summary>
    [Fact]
    public void Received_buoy_still_wins_over_a_same_numbered_local_buoy()
    {
        var world = WorldWithOwnShip();
        world.RegisterCommandBuoy(Buoy((short)30000, 10f));       // my own waypoint
        var theirs = Buoy((short)30000, 800f);
        world.RegisterCommandBuoy(theirs, sender: 3);             // teammate, same number
        world.Apply(new QueuedCommandUpdate
        {
            CommandId = OrderChange.CidGoto,
            TargetType = IgcObjectType.Buoy,
            TargetId = 30000,
            SenderId = 3,
        });

        var accepted = world.AcceptQueuedCommand();

        Assert.NotNull(accepted);
        Assert.True(world.TryCommandBuoy(3, 30000, out var ordered));
        Assert.Equal(theirs.Position, ordered.Position);
        Assert.True(world.TryCommandBuoy((short)30000, out var mine));
        Assert.Equal(10f, mine.Position[0]);                      // my own buoy is untouched
        Assert.False(world.TryCommandBuoy(sender: 4, (short)30000, out _),
            "another sender gets no fallback to my local buoy (P1137)");
    }

    /// <summary>An order whose sender owns no such buoy and whose id is not a local
    /// model stays illegal (nothing consumed), exactly like a dangling native command
    /// target (no model ⇒ SetCommand never runs).</summary>
    [Fact]
    public void Unknown_remote_buoy_id_remains_illegal()
    {
        var world = WorldWithOwnShip();
        world.Apply(new QueuedCommandUpdate
        {
            CommandId = OrderChange.CidGoto,
            TargetType = IgcObjectType.Buoy,
            TargetId = (short)30111,
            SenderId = 3,
        });

        Assert.False(world.LegalQueuedCommand(world.MyQueuedCommand!.Value));
        Assert.Null(world.AcceptQueuedCommand());
        Assert.NotNull(world.MyQueuedCommand);
    }
}
