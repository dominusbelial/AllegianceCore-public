using System;
using System.Collections.Generic;
using System.Linq;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Wire;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

public sealed class P1123AlephVisualTests
{
    [Fact]
    public void New_flags_default_off_have_free_hotkeys_and_appear_on_the_visuals_page()
    {
        var options = new VisualOptions();
        var menu = new OptionsMenuModel();
        var state = new OptionsMenuModel.OptionsState(true, true, false, false, true, .1f, Visuals: options);
        menu.Row0 = menu.Rows(state).ToList().FindIndex(r => r.Command == OptionsMenuModel.OptionsCommand.OpenVisualsMenu);
        menu.Activate(state);
        foreach (string key in Keys)
        {
            var definition = Assert.IsType<VisualFlag>(VisualFlags.Find(key));
            Assert.False(definition.DefaultOn); Assert.False(options.IsOn(key));
            Assert.NotEqual('\0', definition.Hotkey);
            Assert.Single(VisualFlags.Definitions, d => d.Hotkey == definition.Hotkey);
            var rows = menu.Rows(state);
            int row = Enumerable.Range(0, rows.Count).Single(i => menu.VisualKeyAt(i, state) == key);
            Assert.Contains(definition.Label + ": off", rows[row].Label);
        }
    }
    private static readonly string[] Keys = [VisualFlags.AlephGlimpseKey, VisualFlags.AlephTransitSwellKey, VisualFlags.AlephBombPulseKey];

    [Theory]
    [InlineData(false, "aleph.glimpse=on", false, false)]
    [InlineData(true, "aleph.glimpse=off", true, true)]
    [InlineData(true, "aleph.glimpse=off", null, false)]
    [InlineData(true, null, null, true)]
    [InlineData(false, null, null, false)]
    public void Legacy_override_wins_over_visuals_then_profile_without_persisting(bool profileOn, string? spec, bool? legacy, bool expected)
    {
        var profile = new VisualOptions(); profile.SetToggle(VisualFlags.AlephGlimpseKey, profileOn);
        var resolved = AlephGlimpseFlag.Resolve(profile, spec, legacy, out var warnings);
        Assert.Empty(warnings); Assert.Equal(expected, resolved.IsOn(VisualFlags.AlephGlimpseKey));
        Assert.Equal(profileOn, profile.IsOn(VisualFlags.AlephGlimpseKey));
        resolved.SetToggle(VisualFlags.AlephGlimpseKey, !expected);
        Assert.Equal(!expected, resolved.IsOn(VisualFlags.AlephGlimpseKey)); // Options remains live.
    }

    // Values computed independently from effect/alephgeo.cpp:157-186,
    // duration=10, base=.1, maxSwell=5.9, sin(pi*8.5*progress)^2.
    [Theory]
    [InlineData(10, .1)]
    [InlineData(7.5, .449002187219)]
    [InlineData(5, 2.0175)]
    [InlineData(2.5, 5.587730315031)]
    [InlineData(0, 10.72)]
    [InlineData(-.125, 1.575)]
    [InlineData(-.25, .1)]
    [InlineData(-1, .1)]
    public void Native_bomb_curve_matches_independent_reference_values(double remaining, double expected)
        => Assert.Equal(expected, WarpVortex.StarScaleCountdown(remaining, 10), precision: 4);

    [Fact]
    public void Scene_and_preview_resolve_live_flags_and_native_bomb_precedence_identically()
    {
        var options = new VisualOptions();
        Assert.Equal(.1f, WarpBombVisual.ResolveStarScale(options, null, 4));
        options.SetToggle(VisualFlags.AlephTransitSwellKey, true);
        Assert.Equal(4f, WarpBombVisual.ResolveStarScale(options, null, 4));
        var bomb = new WarpBombVisual.Countdown(5, 10, 1);
        Assert.Equal(2.0175, WarpBombVisual.ResolveStarScale(options, bomb, 4), precision: 4);
        options.SetToggle(VisualFlags.AlephTransitSwellKey, false);
        Assert.Equal(2.0175, WarpBombVisual.ResolveStarScale(options, bomb, 4), precision: 4);
        Assert.Equal(.1f, WarpBombVisual.ResolveStarScale(options, null, 4)); // No lingering transit after toggle off.
        Assert.Equal(.1f, WarpBombVisual.ResolveStarScale(options, bomb with { RemainingSeconds = -.25 }, 4));
    }

    [Fact]
    public void Last_bomb_at_either_mouth_wins_even_when_received_on_the_same_clock_tick()
    {
        var world = new ClientWorld { NowSeconds = () => 1000 };
        world.Apply(new EnterGame());
        world.Apply(new ExportWarp { Warp = new DataWarpIGC { WarpId = 400, DestinationId = 401 } });
        world.Apply(new ExportWarp { Warp = new DataWarpIGC { WarpId = 401, DestinationId = 400 } });
        world.ObserveServerTime(100000, 1000000);
        var output = new Dictionary<short, WarpBombVisual.Countdown>();
        world.Apply(new WarpBomb { WarpIdBombed = 400, TimeExplosion = 110000 });
        world.Apply(new WarpBomb { WarpIdBombed = 401, TimeExplosion = 115000 });
        world.Apply(new WarpBomb { WarpIdBombed = 400, TimeExplosion = 120000 });
        WarpBombVisual.Capture(world, output);
        Assert.Equal(output[400], output[401]); Assert.Equal(20, output[400].DurationSeconds);
        Assert.Equal(20, output[401].RemainingSeconds);
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    [InlineData(4)] [InlineData(5)] [InlineData(6)] [InlineData(7)]
    public void Real_bomb_receipt_animates_both_mouths_on_server_clock_independent_of_flags(int mask)
    {
        double now = 1000;
        var world = new ClientWorld { NowSeconds = () => now };
        world.Apply(new EnterGame());
        world.Apply(new ExportWarp { Warp = new DataWarpIGC { WarpId = 400, DestinationId = 401, ClusterId = 1 } });
        world.Apply(new ExportWarp { Warp = new DataWarpIGC { WarpId = 401, DestinationId = 400, ClusterId = 2 } });
        world.ObserveServerTime(100000, 1000000);
        world.Apply(new WarpBomb { WarpIdBombed = 400, TimeExplosion = 110000, ExpendableIdMissile = 950 });
        Assert.Equal(10, Assert.Single(world.WarpBombs.Values).CountdownSeconds);
        var options = new VisualOptions();
        for (int i = 0; i < Keys.Length; i++) options.SetToggle(Keys[i], (mask & (1 << i)) != 0);
        var output = new Dictionary<short, WarpBombVisual.Countdown>();
        now += 5;
        WarpBombVisual.Capture(world, output);
        Assert.Equal(2, output.Count); Assert.Equal(output[400], output[401]);
        Assert.Equal(2.0175, output[400].StarScale, precision: 4);
        Assert.Equal((mask & 4) != 0, WarpBombVisual.OptionalPulse(options, output[400], 5) > 0);
        // Re-capture with a different time scale and without rendering the far mouth.
        world.TimeScale = 2; now += 2.5;
        WarpBombVisual.Capture(world, output);
        Assert.Equal(10.72, output[401].StarScale, precision: 4);
        now += .0625;
        WarpBombVisual.Capture(world, output);
        Assert.Equal(1.575, output[401].StarScale, precision: 4);
    }
}
