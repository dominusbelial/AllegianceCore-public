using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.Browser.Tests;

/// <summary>NG1 — the browser client draws the probe, aleph-bomb and blast-round
/// explosions, each only in the sector being viewed.</summary>
public sealed class NG1ExplosionTests
{
    [Fact]
    public void Probe_aleph_and_round_explosions_are_drawn_in_their_own_sector_only()
    {
        var world = new ClientWorld();
        world.Apply(new EnterGame());
        world.Apply(new ExportProbe
        {
            Probe = new DataProbeExport(P0: new SimVec(1, 0, 0), Time0: 0u, ProbeId: 7, ExportF: true, ProbetypeId: 901,
                SideId: 0, ClusterId: 1, ShipId: 5, OtTarget: -1, OidTarget: -1, CreateNow: true),
        });
        world.Apply(new ProbeDestroyed { ClusterId = 1, ProbeId = 7 });
        world.Apply(new ExplosionEvent { Type = ExplosionType.Missile, ClusterId = 1, Position = new(2, 0, 0), Scale = 120 });
        foreach (short mouth in new short[] { 1, 2 })           // a dual aleph bomb: both mouths, both told to every side that knows it
            world.Apply(new ExplosionEvent { Type = ExplosionType.BigShip, ClusterId = mouth, Position = new(3, 0, 0), Scale = 500 });

        var draw = new List<ExplosionEntity>();
        BrowserCombatEffects.GatherExplosions(world, 1, Environment.TickCount64, draw);
        Assert.Equal([ExplosionType.SmallShip, ExplosionType.Missile, ExplosionType.BigShip], draw.Select(b => b.Type));
        BrowserCombatEffects.GatherExplosions(world, 2, Environment.TickCount64, draw);
        Assert.Equal(ExplosionType.BigShip, Assert.Single(draw).Type);
    }
}
