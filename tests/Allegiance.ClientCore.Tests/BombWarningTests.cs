using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;
using Srv = global::Allegiance.Server.Server;
using Allegiance.Tools.McpSpawner;

namespace Allegiance.ClientCore.Tests;

/// <summary>NB1 — the warning of an enemy Nova Bomb (probe 94).</summary>
public sealed class BombWarningTests
{
    private const short Bomb = 94, Scanner = 17;

    private static void Drop(ClientWorld world, short id, short type, short side, short sector, float z) => world.Apply(new ExportProbe
    {
        Probe = new DataProbeExport(P0: new Vector3(0f, 0f, z), Time0: 12u, ProbeId: id, ExportF: true, ProbetypeId: type,
            SideId: side, ClusterId: sector, ShipId: 5, OtTarget: -1, OidTarget: -1, CreateNow: true),
    });

    [SkippableFact]
    public void Warns_once_of_each_enemy_bomb_in_the_sector_and_gives_the_nearest_distance()
    {
        Require.Artwork();
        var core = Catalog.RepresentativeCore();
        var world = new ClientWorld { NowSeconds = () => 42.0 };
        world.Apply(new EnterGame());
        var warning = new BombWarning();
        bool Look(double now) => warning.Update(world, core, sector: 3, mySide: 0, new Vector3(0, 0, 0), now);

        Drop(world, 1, Scanner, side: 1, sector: 3, 500);   // a scanner
        Drop(world, 2, Bomb, side: 0, sector: 3, 600);      // the own side's bomb
        Drop(world, 3, Bomb, side: 1, sector: 4, 700);      // in another sector
        Assert.False(Look(0));
        Assert.Null(warning.Distance);

        Drop(world, 4, Bomb, side: 1, sector: 3, 2000);
        Assert.True(Look(1));
        Assert.Equal(2000f, warning.Distance);
        Assert.False(Look(2));                              // said once
        Drop(world, 5, Bomb, side: 1, sector: 3, 900);
        Assert.False(Look(3));                              // a second bomb at once: no second call
        Assert.Equal(900f, warning.Distance);
        Drop(world, 6, Bomb, side: 1, sector: 3, 1500);
        Assert.True(Look(20));

        foreach (short id in (short[])[4, 5, 6]) world.Apply(new ProbeDestroyed { ClusterId = 3, ProbeId = id });
        Assert.False(Look(21));
        Assert.Null(warning.Distance);
    }
}
