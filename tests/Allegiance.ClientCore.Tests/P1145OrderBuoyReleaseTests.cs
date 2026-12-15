using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.Tests;

/// <summary>
/// P1145 item 2 — a replaced order's received waypoint buoy is released.
///
/// <para>P1137 added <c>ClientWorld.ReleaseCommandBuoy</c>
/// (<c>src/Allegiance.ClientCore/State/ClientWorld.Orders.cs</c>): once no command
/// slot names a teammate's buoy any more, its provenance entry
/// (<c>_senderBuoys</c>) and its claim on the shared id table (<c>_commandBuoys</c> /
/// <c>_commandBuoyOwners</c>) go. <c>ClearAcceptedCommand</c>,
/// <c>SetCurrentCommand</c> and <c>RejectQueuedCommand</c> called it after changing
/// their slot, but three slot WRITES did not, so the table could grow with every
/// teammate waypoint for a whole mission:
/// <list type="bullet">
/// <item><c>AcceptQueuedCommand</c>'s <c>else MyAcceptedCommand = command</c>
/// (drops the OLD accepted command),</item>
/// <item><c>Apply(OrderChange)</c> for <c>CmdAccepted</c>,</item>
/// <item><c>Apply(OrderChange)</c> for <c>CmdCurrent</c>.</item>
/// </list>
/// The fix captures the replaced value, assigns, then releases — the same order the
/// existing helpers use, so a buoy still named by another slot is kept (native's
/// slots are independent <c>IshipIGC</c> command entries,
/// <c>Igc/shipIGC.h:721-772</c>; the buoy registry entry is released only when no
/// slot holds it — port-only bookkeeping, classified a port bug, not native).</para>
/// </summary>
public sealed class P1145OrderBuoyReleaseTests
{
    private const short MyShipId = 701;
    private const short Sector = 1;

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

    private static DataBuoyIGC Buoy(short id) =>
        new([id * 10f, 0f, 0f], Sector, DataBuoyIGC.CBuoyWaypoint, id, true);

    /// <summary>A teammate's waypoint order: register the buoy under its sender,
    /// then deliver the owner-only pending-order update (QUEUED_COMMAND_UPDATE,
    /// 215) that names it.</summary>
    private static void ReceiveWaypointOrder(ClientWorld world, short sender, short buoyId)
    {
        world.RegisterCommandBuoy(Buoy(buoyId), sender);
        world.Apply(new QueuedCommandUpdate
        {
            CommandId = OrderChange.CidGoto,
            TargetType = IgcObjectType.Buoy,
            TargetId = buoyId,
            SenderId = sender,
        });
    }

    [Fact]
    public void Accepting_a_new_order_releases_the_replaced_accepted_orders_buoy()
    {
        var world = World();
        ReceiveWaypointOrder(world, sender: 4, buoyId: 30002);
        Assert.NotNull(world.AcceptQueuedCommand());
        Assert.True(world.TryCommandBuoy(4, 30002, out _), "the first accepted order names its buoy");

        // A second legal order replaces the accepted slot.
        ReceiveWaypointOrder(world, sender: 5, buoyId: 30003);
        Assert.NotNull(world.AcceptQueuedCommand());

        Assert.Equal(30003, world.MyAcceptedCommand!.Value.TargetId);
        Assert.True(world.TryCommandBuoy(5, 30003, out _));
        Assert.False(world.TryCommandBuoy(4, 30002, out _),
            "the replaced accepted order's buoy provenance must be released (P1145 item 2)");
        Assert.DoesNotContain((short)30002, world.CommandBuoys.Keys);
    }

    [Fact]
    public void CmdAccepted_from_the_wire_releases_the_replaced_accepted_buoy()
    {
        var world = World();
        ReceiveWaypointOrder(world, sender: 3, buoyId: 30001);
        Assert.NotNull(world.AcceptQueuedCommand());
        Assert.True(world.TryCommandBuoy(3, 30001, out _));

        // The server relays the new accepted command (ORDER_CHANGE 93, slot
        // c_cmdAccepted, appmsg.cpp:1831-1855).
        world.Apply(new OrderChange
        {
            ShipID = MyShipId,
            Command = OrderChange.CmdAccepted,
            CommandId = OrderChange.CidGoto,
            ObjectType = IgcObjectType.Asteroid,
            ObjectID = 505,
        });

        Assert.Equal(IgcObjectType.Asteroid, world.MyAcceptedCommand!.Value.TargetType);
        Assert.False(world.TryCommandBuoy(3, 30001, out _),
            "CmdAccepted replaced the slot, so the old buoy provenance must be released (P1145 item 2)");
    }

    [Fact]
    public void CmdCurrent_release_keeps_a_buoy_another_slot_still_names()
    {
        var world = World();
        ReceiveWaypointOrder(world, sender: 6, buoyId: 30004);
        Assert.NotNull(world.AcceptQueuedCommand());

        // The current (target) command mirrors the same buoy order, so it inherits
        // the sender from the accepted slot (P1137 WithKnownSender).
        world.Apply(new OrderChange
        {
            ShipID = MyShipId,
            Command = OrderChange.CmdCurrent,
            CommandId = OrderChange.CidGoto,
            ObjectType = IgcObjectType.Buoy,
            ObjectID = 30004,
        });
        Assert.Equal(6, world.MyCurrentCommand!.Value.SenderId);

        // Clearing the accepted slot must NOT release it while the current slot
        // still names it — the release runs after the slot change and checks every
        // slot.
        world.Apply(new OrderChange
        {
            ShipID = MyShipId,
            Command = OrderChange.CmdAccepted,
            CommandId = OrderChange.CidNone,
            ObjectType = (IgcObjectType)(-1),
            ObjectID = -1,
        });
        Assert.Null(world.MyAcceptedCommand);
        Assert.True(world.TryCommandBuoy(6, 30004, out _),
            "the current slot still names the buoy, so it must stay");

        // Replacing the current slot with a non-buoy target now releases it.
        world.Apply(new OrderChange
        {
            ShipID = MyShipId,
            Command = OrderChange.CmdCurrent,
            CommandId = OrderChange.CidGoto,
            ObjectType = IgcObjectType.Asteroid,
            ObjectID = 505,
        });
        Assert.False(world.TryCommandBuoy(6, 30004, out _),
            "CmdCurrent replaced the last slot naming the buoy, so it must be released (P1145 item 2)");
        Assert.DoesNotContain((short)30004, world.CommandBuoys.Keys);
    }
}
