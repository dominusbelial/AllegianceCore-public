using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.Browser.Tests;

public sealed class P1123BrowserAlephTests
{
    [Fact]
    public void Disabled_glimpse_collects_and_prepares_nothing_even_after_live_toggle()
    {
        var world = new ClientWorld();
        world.Apply(new ExportCluster { Cluster = new DataClusterIGC { ClusterId = 2, PlanetName = "nebplnt19bmp" } });
        world.Apply(new ExportWarp { Warp = new DataWarpIGC { WarpId = 10, DestinationId = 20, ClusterId = 1, Radius = 30, Position = [0, 0, -1000] } });
        world.Apply(new ExportWarp { Warp = new DataWarpIGC { WarpId = 20, DestinationId = 10, ClusterId = 2 } });
        var effects = new BrowserSceneEffects(); effects.Warps.Add(world.Warps[10]);
        var prepared = new List<GlimpseTarget>();
        var projection = Matrix.CreatePerspectiveFieldOfView(1, 1, 1, 20000);
        effects.GatherGlimpses(world, Vector3.Zero);
        effects.CollectGlimpsePreparationTargets(projection, 800, prepared);
        Assert.Empty(effects.Glimpses); Assert.Empty(prepared);

        effects.Visuals.SetToggle(VisualFlags.AlephGlimpseKey, true);
        effects.GatherGlimpses(world, Vector3.Zero);
        effects.CollectGlimpsePreparationTargets(projection, 800, prepared);
        Assert.Equal((short)2, Assert.Single(prepared).DestSector); // P1110c partner warp resolution.

        effects.Visuals.SetToggle(VisualFlags.AlephGlimpseKey, false);
        // Previous-frame targets must not keep any destination planet/moon preparation alive.
        effects.CollectGlimpsePreparationTargets(projection, 800, prepared);
        Assert.Empty(prepared);
        effects.GatherGlimpses(world, Vector3.Zero); Assert.Empty(effects.Glimpses);
    }

    [Fact]
    public void Disabled_preparation_never_evaluates_a_target_or_pulse()
    {
        var output = new List<GlimpseTarget> { default };
        AlephGlimpseRenderer.CollectPreparationTargets(null!, default, 800,
            _ => throw new Exception("Disabled preparation must not evaluate pulses"), output, enabled: false);
        Assert.Empty(output);
    }
}
