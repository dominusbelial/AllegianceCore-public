using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.State;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.Browser.Tests;

public sealed class P1131BrowserSceneTests
{
    [Fact]
    public void Docked_preview_switches_warp_effects_without_moving_the_pilot()
    {
        var world = new ClientWorld();
        world.Apply(new ExportShip { ShipId = 1, HullId = 1, SideId = 0, CharacterName = "Pilot" });
        world.Apply(new ShipStatusMessage { ShipId = 1, HullId = 1, SectorId = 1, StationId = 30, State = ShipStatusMessage.StateDocked });
        world.Apply(new ExportWarp { Warp = new(10, 20, 25, "plnt19", "", "Home", [0, 0, -100], [0, 0, 1], [0, 0, 0, 0], 1, 1) });
        world.Apply(new ExportWarp { Warp = new(20, 10, 25, "plnt19", "", "Preview", [0, 0, 100], [0, 0, -1], [0, 0, 0, 0], 1, 2) });
        var own = world.Ships[1];
        var effects = new BrowserSceneEffects();
        effects.BeginFrame(world, own, .016f, 0);
        Assert.Equal((short)10, Assert.Single(effects.Warps).WarpId);
        effects.BeginFrame(world, own, .016f, .016, viewSector: 2);
        Assert.Equal((short)20, Assert.Single(effects.Warps).WarpId);
        Assert.Equal((short)1, own.SectorId);
        effects.BeginFrame(world, own, .016f, .032, viewSector: 1);
        Assert.Equal((short)10, Assert.Single(effects.Warps).WarpId);
    }
}
