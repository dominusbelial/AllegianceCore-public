using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.Tests;

/// <summary>
/// P1137 item 3 — waypoint buoys are keyed by PROVENANCE, not by id alone.
/// Every client hands out its own provisional waypoint ids counting down from
/// 30000 (<c>Game1.Commanding.cs</c> <c>_positionBuoyId</c>, browser
/// <c>Game1.Sectors.cs</c> <c>_waypointId</c>), and a received buoy used to be
/// stored by id alone (<c>ClientWorld.RegisterCommandBuoy</c>), so a teammate's
/// order that picked the same number silently replaced the player's own waypoint
/// and the autopilot flew to the teammate's point. Native never sees the clash:
/// every buoy comes from one mission-wide counter
/// (<c>Igc/missionigc.h:852-855</c>, <c>Igc/buoyigc.cpp:58</c>).
/// </summary>
public sealed class P1137BuoyProvenanceTests
{
    private static DataBuoyIGC Buoy(short id, float x, short cluster = 1, bool visible = true) =>
        new([x, 0f, 0f], cluster, DataBuoyIGC.CBuoyWaypoint, id, visible);

    [Fact]
    public void Two_senders_using_the_same_id_keep_both_targets()
    {
        var world = new ClientWorld();
        var alpha = Buoy(30000, 100f);
        var bravo = Buoy(30000, 900f);
        world.RegisterCommandBuoy(alpha, 2);
        world.RegisterCommandBuoy(bravo, 3);

        Assert.True(world.TryCommandBuoy(2, 30000, out var fromAlpha));
        Assert.Equal(alpha.Position, fromAlpha.Position);
        Assert.True(world.TryCommandBuoy(3, 30000, out var fromBravo));
        Assert.Equal(bravo.Position, fromBravo.Position);
        // The shared id table never holds two buoys for one number: the first
        // sender claimed it and the later buoy did not overwrite it.
        Assert.Single(world.CommandBuoys);
        Assert.Equal(alpha.Position, world.CommandBuoys[30000].Position);
    }

    [Fact]
    public void Own_order_survives_a_teammates_order_with_the_same_id()
    {
        var world = new ClientWorld();
        var mine = Buoy(30000, 10f);
        world.RegisterCommandBuoy(mine);                 // my own provisional buoys own their id
        var theirs = Buoy(30000, 800f);
        world.RegisterCommandBuoy(theirs, 3);            // teammate, same number

        Assert.Equal(mine.Position, world.CommandBuoys[30000].Position);
        Assert.True(world.TryCommandBuoy(30000, out var byId));
        Assert.Equal(mine.Position, byId.Position);

        // The teammate's own order still resolves to the buoy that came with it.
        world.Apply(new QueuedCommandUpdate
        {
            CommandId = OrderChange.CidGoto, TargetType = IgcObjectType.Buoy,
            TargetId = 30000, SenderId = 3,
        });
        Assert.True(world.TryCommandTarget(world.MyQueuedCommand!.Value, out _, out var name));
        Assert.Equal("waypoint", name);
        Assert.True(world.TryCommandBuoy(world.MyQueuedCommand!.Value, out var ordered));
        Assert.Equal(theirs.Position, ordered.Position);
    }

    [Fact]
    public void Replacing_the_pending_order_prunes_the_teammates_buoy()
    {
        var world = new ClientWorld();
        var mine = Buoy(30000, 10f);
        world.RegisterCommandBuoy(mine);
        world.RegisterCommandBuoy(Buoy(30000, 800f), 3);
        world.Apply(new QueuedCommandUpdate
        {
            CommandId = OrderChange.CidGoto, TargetType = IgcObjectType.Buoy,
            TargetId = 30000, SenderId = 3,
        });
        Assert.True(world.TryCommandBuoy(3, 30000, out _));

        // The order is consumed/replaced: its provenance entry goes, my own buoy
        // and its id-table entry stay (they are still my live waypoint).
        world.Apply(new QueuedCommandUpdate { CommandId = OrderChange.CidNone, TargetType = (IgcObjectType)(-1), TargetId = -1 });
        Assert.False(world.TryCommandBuoy(3, 30000, out _));
        Assert.True(world.TryCommandBuoy(30000, out var kept));
        Assert.Equal(mine.Position, kept.Position);
        Assert.Null(world.MyQueuedCommand);
    }
}
