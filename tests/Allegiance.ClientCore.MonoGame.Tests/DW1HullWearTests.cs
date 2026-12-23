using System.Diagnostics;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.TestInfra;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>DW1 — damage wear on remodelled hulls: visuals.ships.damageWear and visuals.stations.damageWear.</summary>
public sealed class DW1HullWearTests
{
    private const short Ship = 7;
    private const double Frame = 1.0 / 60;

    /// <summary>Observe one hull for a number of frames and return the last level.</summary>
    private static float Run(HullWearLevels levels, ref double now, float hull, int frames, short kind = 0)
    {
        float level = 0f;
        for (int i = 0; i < frames; i++)
        {
            levels.BeginFrame();
            level = levels.Observe(Ship, DamageDebrisTracker.DamageFrameCount(hull), now, kind);
            now += Frame;
        }
        return level;
    }

    [Fact]
    public void Every_hull_value_settles_on_its_smoke_vent_count_and_stage()
    {
        for (int thousandths = 0; thousandths <= 1000; thousandths++)
        {
            float hull = thousandths / 1000f;
            int vents = DamageDebrisTracker.DamageFrameCount(hull);
            double now = 5;
            var levels = new HullWearLevels();
            Assert.Equal(vents, Run(levels, ref now, hull, 1));
            var look = levels.Look(Ship, now);
            Assert.Equal(vents > 0, look.Visible);
            Assert.Equal(vents >= 6, look.Seams == 1f);
            Assert.Equal(vents >= 8, look.Edges == 1f);
            Assert.Equal(vents >= 9, look.Heavy == 1f);
            Assert.Equal(vents >= 9, look.Molten > 0f);
        }
    }

    [Fact]
    public void Wear_grows_with_every_vent()
    {
        for (int vents = 1; vents < DamageDebrisTracker.MaxDamageFrames; vents++)
        {
            HullWearLook less = HullWearLook.For(vents - 1), more = HullWearLook.For(vents);
            Assert.True(more.Seams + more.Edges + more.Heavy > less.Seams + less.Edges + less.Heavy, $"vent {vents}");
            Assert.True(more.Seams >= less.Seams && more.Edges >= less.Edges && more.Heavy >= less.Heavy && more.Molten >= less.Molten);
        }
        Assert.Equal(HullWearLook.For(9f), HullWearLook.For(10f));
        Assert.Equal(default, HullWearLook.For(float.NaN));
    }

    [Fact]
    public void A_vent_fades_in_over_its_fade_time_and_never_runs_ahead_of_the_smoke()
    {
        var levels = new HullWearLevels();
        double now = 0;
        Assert.Equal(0f, Run(levels, ref now, 1f, 2));
        float last = 0f;
        foreach (float hull in new[] { 0.9f, 0.85f, 0.6f, 0.3f, 0.05f })
        {
            int vents = DamageDebrisTracker.DamageFrameCount(hull);
            for (int i = 0; i < 25; i++)
            {
                float level = Run(levels, ref now, hull, 1);
                Assert.InRange(level, last, vents);
                if (i == 8 && vents > (int)last) Assert.True(level < vents, "the step must fade in, not pop");
                last = level;
            }
            Assert.Equal(vents, last, 3);
        }
    }

    [Fact]
    public void Full_repair_returns_to_pristine_within_the_fade_time()
    {
        var levels = new HullWearLevels();
        double now = 0;
        Assert.Equal(9f, Run(levels, ref now, 0.1f, 1));
        float half = Run(levels, ref now, 1f, 9);
        Assert.InRange(half, 1f, 8f);
        Assert.Equal(0f, Run(levels, ref now, 1f, 12));
        Assert.Equal(default, levels.Look(Ship, now));
        Assert.False(levels.Look(Ship, now).Visible);
    }

    [Fact]
    public void Partial_repair_recedes_to_the_look_of_the_hull_it_has_now()
    {
        var levels = new HullWearLevels();
        double now = 0, fresh = 0;
        Run(levels, ref now, 0.1f, 30);
        var other = new HullWearLevels();
        Assert.Equal(Run(other, ref fresh, 0.55f, 1), Run(levels, ref now, 0.55f, 30));
        Assert.Equal(other.Look(Ship, 3), levels.Look(Ship, 3));
    }

    [Fact]
    public void The_fade_does_not_depend_on_the_frame_rate()
    {
        float At(int steps)
        {
            var levels = new HullWearLevels();
            levels.BeginFrame(); levels.Observe(Ship, 0, 0);
            for (int i = 1; i <= steps; i++) { levels.BeginFrame(); levels.Observe(Ship, 6, 0.15 * i / steps); }
            levels.BeginFrame();
            return levels.Observe(Ship, 6, 0.15);
        }
        Assert.Equal(3f, At(1), 3);
        Assert.Equal(At(1), At(30), 3);
    }

    [Fact]
    public void Respawn_launch_and_a_new_hull_never_inherit_wear()
    {
        var levels = new HullWearLevels();
        double now = 0;
        Run(levels, ref now, 0.1f, 10, kind: 3);
        // The same id with another hull: an escape pod, or a respawn in a new ship.
        Assert.Equal(0f, Run(levels, ref now, 1f, 1, kind: 4));

        Run(levels, ref now, 0.1f, 10, kind: 4);
        levels.BeginFrame(); // docked or out of sight for a frame
        Assert.Equal(default, levels.Look(Ship, now));
        Assert.Equal(0f, Run(levels, ref now, 1f, 1, kind: 4));

        Run(levels, ref now, 0.1f, 10);
        levels.Reset();
        Assert.Equal(default, levels.Look(Ship, now));
    }

    [Fact]
    public void Flicker_is_slight_and_differs_between_hulls()
    {
        var values = Enumerable.Range(0, 600).Select(i => HullWearLook.Flicker(i * Frame, Ship)).ToArray();
        Assert.All(values, v => Assert.InRange(v, 0.8f, 1f));
        Assert.True(values.Max() - values.Min() > 0.1f);
        Assert.NotEqual(HullWearLook.Flicker(1, 1), HullWearLook.Flicker(1, 2));
    }

    [Fact]
    public void A_cloaked_hull_shows_no_wear()
    {
        var molten = HullWearLook.For(9f);
        Assert.Equal(molten, molten.Through(1f));
        Assert.True(molten.Through(0.75f).Molten is > 0f and < 1f);
        // Cloaked opacity ranges down from 1; from half of it on, the stock technique draws the hull.
        for (float opacity = 0f; opacity <= 0.5f; opacity += 0.05f) Assert.False(molten.Through(opacity).Visible);
    }

    [Fact]
    public void Only_a_masked_material_wears_and_its_unlit_colour_map_is_opaque()
    {
        var worn = HullWearLook.For(9f);
        HdPack.Material plain = new("hull", "", Compressed: true), masked = plain with { DamageAlpha = true };
        Assert.False(HdMaterialRenderer.ShowsWear(plain, worn));
        Assert.True(HdMaterialRenderer.ShowsWear(masked, worn));
        Assert.False(HdMaterialRenderer.ShowsWear(masked, default));
        Assert.True(HdMaterialRenderer.ReadsOpaque(masked, unlit: true));
        Assert.False(HdMaterialRenderer.ReadsOpaque(masked, unlit: false));
        Assert.False(HdMaterialRenderer.ReadsOpaque(plain, unlit: true));
    }

    [Fact]
    public void Both_flags_exist_and_are_off_by_default()
    {
        foreach (string key in new[] { VisualFlags.ShipDamageWearKey, VisualFlags.StationDamageWearKey })
        {
            var options = new VisualOptions();
            Assert.False(options.IsOn(key));
            options.SetToggle(key, true);
            Assert.True(options.IsOn(key));
        }
    }

    /// <summary>On a real GL context: every worn technique links and equals its stock technique at
    /// zero wear, and masked colour maps blend as opaque ones (Classic HD stations, cloaked ships).</summary>
    [Trait("Requires", "Gpu")]
    [SkippableFact]
    public async Task Worn_shaders_and_opaque_uploads_hold_on_real_gl()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AllegianceCore.slnx"))) dir = dir.Parent;
        string repo = dir?.FullName ?? throw new DirectoryNotFoundException("repo");
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = repo };
        foreach (string arg in new[] { Path.Combine(repo, "tools/dw1-wear-proof/bin/Debug/net10.0/dw1-wear-proof.dll"), "check",
            Path.Combine(repo, "src/Allegiance.ClientCore.MonoGame/Content/Shaders/NativePbr.ogl.mgfxo") }) start.ArgumentList.Add(arg);
        start.Environment["SDL_VIDEODRIVER"] = "offscreen"; start.Environment["ALSOFT_DRIVERS"] = "null";
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(true); Assert.Fail("DW1 GL check timed out"); }
        string output = await stdout + await stderr;
        Require.GraphicsDevice(output);
        Assert.True(process.ExitCode == 0, output);
        Assert.Contains("DW1_GL_PASS", output);
    }
}
