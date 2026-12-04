using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.TestInfra;

namespace Allegiance.ClientCore.MonoGame.Tests;

[Collection("P1125")]
public sealed class P1129GhostHangarTests
{
    [Theory]
    [InlineData("Classic", 1920)]
    [InlineData("Classic", 800)]
    [InlineData("Modern", 1920)]
    [InlineData("Modern", 800)]
    public void Real_docked_ghost_overlay_keeps_truthful_flags_and_only_death_visible(string style, int width)
    {
        using var fixture = new P1129HudFrameFixture("ghost-docked", style, width);
        fixture.Head.Set("_flightHudBuffers", new HudSnapshotBuffers());
        var capture = fixture.Head.Bind<Func<ClientWorld, ShipEntity, HudModel>>("CaptureBrowserGhostHud");
        var model = capture(fixture.World, fixture.Own);
        Assert.True(model.Context.Docked);
        Assert.True(model.Context.Ghost);
        Assert.False(model.Context.CommandView);
        Assert.True(model.DeathVisible);
        Assert.False(model.FlightVisible);
        Assert.False(model.InstrumentsVisible);
        Assert.False(model.PodVisible);
        Assert.Equal(fixture.Own.Latest!.HullFraction, model.Telemetry!.Value.HullFraction);
        Assert.Equal(fixture.Own.Latest.FuelFraction, model.Telemetry.Value.FuelFraction);
        Assert.Equal(fixture.Own.Latest.StateM, model.Telemetry.Value.ControlState);
    }
}
