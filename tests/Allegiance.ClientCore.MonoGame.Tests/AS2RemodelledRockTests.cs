using System.Diagnostics;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>AS2 — remodelled asteroids: which mesh is drawn, when the option shows, and (on a GPU) the loading rules.</summary>
public sealed class AS2RemodelledRockTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "as2-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    [Fact]
    public void A_rock_gains_detail_as_it_grows_and_loses_it_later_as_it_shrinks()
    {
        var detail = RockDetail.Classic;
        var changes = new List<(float Pixels, RockDetail Detail)>();
        void Step(float pixels)
        {
            var next = RockDetailRule.Next(detail, pixels);
            if (next != detail) changes.Add((pixels, next));
            detail = next;
        }
        for (float p = 1; p <= 1000; p++) Step(p);
        for (float p = 1000; p >= 1; p--) Step(p);
        Assert.Equal([(RockDetailRule.DistanceFrom, RockDetail.Distance), (RockDetailRule.CloseFrom, RockDetail.Close),
            (RockDetailRule.CloseUntil - 1, RockDetail.Distance), (RockDetailRule.DistanceUntil - 1, RockDetail.Classic)], changes);
    }

    [Theory]
    [InlineData(RockDetailRule.DistanceUntil, RockDetailRule.DistanceFrom)]
    [InlineData(RockDetailRule.CloseUntil, RockDetailRule.CloseFrom)]
    public void A_rock_that_wavers_between_two_limits_does_not_flicker(float low, float high)
    {
        Assert.True(high >= low * 1.2f);
        foreach (var start in Enum.GetValues<RockDetail>())
        {
            var detail = RockDetailRule.Next(start, low);
            int changes = 0;
            for (int i = 0; i < 200; i++)
            {
                var next = RockDetailRule.Next(detail, low + (high - low) * (.5f + .49f * MathF.Sin(i)));
                if (next != detail) changes++;
                detail = next;
            }
            Assert.Equal(0, changes);
        }
    }

    [Fact]
    public void A_large_change_skips_the_middle_mesh()
    {
        Assert.Equal(RockDetail.Close, RockDetailRule.Next(RockDetail.Classic, 900));
        Assert.Equal(RockDetail.Classic, RockDetailRule.Next(RockDetail.Close, 5));
    }

    [Fact]
    public void Size_on_the_screen_follows_radius_distance_zoom_and_window()
    {
        float at = RockDetailRule.Pixels(200, 4000, 2, 1000);
        Assert.Equal(100, at, 3);                                              // 2 * 200 m wide, 4000 m away
        Assert.Equal(at * 2, RockDetailRule.Pixels(400, 4000, 2, 1000), 3);
        Assert.Equal(at / 2, RockDetailRule.Pixels(200, 8000, 2, 1000), 3);
        Assert.Equal(at / 2, RockDetailRule.Pixels(200, 4000, 1, 1000), 3);
        Assert.Equal(at / 2, RockDetailRule.Pixels(200, 4000, -2, 500), 3);    // a flipped projection is the same size
        Assert.Equal(RockDetail.Close, RockDetailRule.Next(RockDetail.Classic, RockDetailRule.Pixels(200, 0, 2, 1000)));   // inside it
    }

    [Fact]
    public void A_rock_counts_as_in_view_exactly_when_it_touches_the_view()
    {
        var projection = Matrix.CreatePerspectiveFieldOfView(1.2f, 16f / 9, 1, 10_000);
        var frustum = new BoundingFrustum(projection);
        var random = new Random(3);
        int seen = 0, hidden = 0;
        for (int i = 0; i < 20_000; i++)
        {
            var at = new Vector3(random.NextSingle() - .5f, random.NextSingle() - .5f, random.NextSingle() - .5f) * 6000;
            float radius = 50 + 400 * random.NextSingle();
            // Beside the near plane the two differ: the rule has no near plane, and may say yes where nothing shows.
            bool real = frustum.Intersects(new BoundingSphere(at, radius));
            bool rule = RockDetailRule.InView(at, radius, projection);
            if (real) { Assert.True(rule, $"{at} {radius}"); seen++; }
            else if (!rule) hidden++;
        }
        Assert.True(seen > 2000 && hidden > 12_000, $"{seen} {hidden}");
    }

    [Fact]
    public void The_flag_is_on_by_default_and_can_be_saved_and_overridden()
    {
        Assert.True(new VisualOptions().IsOn(VisualFlags.AsteroidRemodelKey));   // WL1 — part of the new look
        var off = new VisualOptions(); off.SetToggle(VisualFlags.AsteroidRemodelKey, false);
        Assert.False(off.Clone().IsOn(VisualFlags.AsteroidRemodelKey));
        Assert.Equal("asteroids.remodel", VisualFlags.AsteroidRemodelKey);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_option_only_shows_with_rocks_in_the_pack(bool pack)
    {
        var state = new OptionsMenuModel.OptionsState(MusicOn: true, FilterChatsToAll: true, LinearControls: false,
            FlipY: false, VirtualJoystick: true, Deadzone: 0.1f, Visuals: new VisualOptions(), HasRockRemodels: pack);
        var menu = new OptionsMenuModel();
        menu.Row0 = menu.Rows(state).ToList().FindIndex(r => r.Command == OptionsMenuModel.OptionsCommand.OpenVisualsMenu);
        menu.Activate(state);
        Assert.Equal(OptionsMenuModel.Page.Visuals, menu.Current);
        Assert.Equal(pack ? 1 : 0, menu.Rows(state).Count(r => r.Label.StartsWith("Remodelled asteroids: on - ")));
    }

    [Theory]
    [InlineData(true, "bgrnd52.mdl", "bgrnd52_lod.mdl")]
    [InlineData(true, "BGRND03.mdl", "BGRND03_lod.mdl", "fig05.mdl")]
    [InlineData(false, "fig05.mdl", "fig05_lod.mdl")]     // ships only
    [InlineData(false, "bgrnd52.mdl", "bgrnd52bmp.mdl")]  // no distance mesh
    [InlineData(false)]
    public void A_pack_has_rocks_when_one_has_both_meshes(bool expected, params string[] files)
    {
        foreach (string folder in new[] { "pack", "classic" }) Directory.CreateDirectory(Path.Combine(_dir, folder));
        foreach (string file in files) File.WriteAllText(Path.Combine(_dir, "pack", file), "x");
        foreach (string file in new[] { "bgrnd52.mdl", "bgrnd52_lod.mdl" }) File.WriteAllText(Path.Combine(_dir, "classic", file), "x");   // does not count
        var look = new LookAssetSource(new DirectoryAssetSource(Path.Combine(_dir, "pack")), new DirectoryAssetSource(Path.Combine(_dir, "classic")));
        Assert.Equal(expected, RemodelledRocks.PackHasRocks(look));
    }

    /// <summary>The renderer on a real GL context with a made-up pack: off is the classic picture, damaged rocks stay
    /// classic with one log line, loading stopped at every point, 50 switches without a leak.</summary>
    [Trait("Requires", "Gpu")]
    [SkippableFact]
    public async Task Rock_renderer_keeps_its_rules_on_real_gl()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AllegianceCore.slnx"))) dir = dir.Parent;
        string repo = dir?.FullName ?? throw new DirectoryNotFoundException("repo");
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = repo };
        start.ArgumentList.Add(Path.Combine(repo, "tools/as2-rock-proof/bin/Debug/net10.0/as2-rock-proof.dll"));
        start.ArgumentList.Add("check");
        start.Environment["SDL_VIDEODRIVER"] = "offscreen"; start.Environment["ALSOFT_DRIVERS"] = "null";
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(true); Assert.Fail("AS2 GL check timed out"); }
        string output = await stdout + await stderr;
        Require.GraphicsDevice(output);
        Assert.True(process.ExitCode == 0, output);
        Assert.Contains("AS2_GL_PASS", output);
    }
}
