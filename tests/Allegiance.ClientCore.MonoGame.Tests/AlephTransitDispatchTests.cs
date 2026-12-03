using System;
using System.Collections.Generic;
using Allegiance.ClientCore.State;
using Allegiance.ClientCore.MonoGame.Rendering;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>P1123 — the same dispatcher is used by both heads for visible
/// arrivals/departures. Native has no transit-triggered aleph animation.</summary>
public class AlephTransitDispatchTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void Visible_transits_dispatch_only_the_requested_enhancements(bool glimpse, bool swell, bool bombPulse)
    {
        var options = new VisualOptions();
        options.SetToggle(VisualFlags.AlephGlimpseKey, glimpse);
        options.SetToggle(VisualFlags.AlephTransitSwellKey, swell);
        options.SetToggle(VisualFlags.AlephBombPulseKey, bombPulse);
        var swells = new List<short>(); var pulses = new WarpPulseController();
        var logged = new List<AlephTransitSignal>();
        AlephVisuals.DispatchTransits(options, [new(11, 808, 100), new(12, 809, 100)],
            pulses, swells.Add, logged.Add, 100);
        Assert.Equal(swell ? new short[] { 11, 12 } : Array.Empty<short>(), swells);
        Assert.Equal(glimpse ? 2 : 0, pulses.ActiveCount);
        Assert.Equal(glimpse ? 2 : 0, logged.Count);
        Assert.Equal(glimpse, pulses.Strength(11, 100.2) > 0);
    }

    [Fact]
    public void Same_warp_two_sources_coalesces_and_switching_off_retires_active_pulses()
    {
        var options = new VisualOptions(); options.SetToggle(VisualFlags.AlephGlimpseKey, true);
        var pulses = new WarpPulseController();
        AlephVisuals.DispatchTransits(options, [new(11, 808, 100), new(11, 809, 100)], pulses, _ => { }, null, 100);
        Assert.Equal(1, pulses.ActiveCount);
        options.SetToggle(VisualFlags.AlephGlimpseKey, false);
        AlephVisuals.DispatchTransits(options, [], pulses, _ => throw new Exception("No transit"), null, 100.1);
        Assert.Equal(0, pulses.ActiveCount);
    }

    [Fact]
    public void Arrival_edge_uses_the_same_independent_flags()
    {
        var options = new VisualOptions(); var pulses = new WarpPulseController(); int swells = 0;
        AlephVisuals.TriggerTransit(options, 11, pulses, _ => swells++, 100);
        Assert.Equal(0, swells); Assert.Equal(0, pulses.ActiveCount);
        options.SetToggle(VisualFlags.AlephTransitSwellKey, true);
        AlephVisuals.TriggerTransit(options, 11, pulses, _ => swells++, 100);
        Assert.Equal(1, swells); Assert.Equal(0, pulses.ActiveCount);
        options.SetToggle(VisualFlags.AlephTransitSwellKey, false);
        options.SetToggle(VisualFlags.AlephGlimpseKey, true);
        AlephVisuals.TriggerTransit(options, 11, pulses, _ => swells++, 100);
        Assert.Equal(1, swells); Assert.Equal(1, pulses.ActiveCount);
    }
}
