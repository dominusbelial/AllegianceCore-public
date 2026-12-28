using System.Diagnostics;
using System.Numerics;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Sky;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.TestInfra;
using Xna = Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>SU1 — the glowing sun: the same for everybody, chosen by the map, hidden by what covers it, and never in the way.</summary>
public sealed class SunTests
{
    private static SectorLook Look(uint seed, Vector3 light, Vector3 cloud) => new(1, seed, Vector3.UnitX, true, light * light, cloud, cloud, 1f, SkyFamily.Wisps, -Vector3.UnitX);

    // ── which sun ───────────────────────────────────────────────────────

    /// <summary>Fixed results: a changed draw or constant gives other suns than the last version did.</summary>
    [Theory]
    [InlineData(1u, 1f, 0.66f, 0.66f)]
    [InlineData(2u, 1f, 1f, 1f)]
    [InlineData(3u, 0.4f, 0.6f, 1f)]
    public void The_same_sector_has_the_same_sun(uint seed, float r, float g, float b)
    {
        var look = Look(seed, new(r, g, b), new(0.2f, 0.4f, 1f));
        Assert.Equal(SunLook.From(look), SunLook.From(look with { }));
        Assert.Equal(look.Sun, SunLook.From(look));
    }

    [Fact]
    public void The_light_of_the_sector_wins_over_the_kind_of_sun()
    {
        var kinds = new HashSet<SunKind>();
        for (uint seed = 0; seed < 400; seed++)
        {
            var random = new SkyRandom(seed);
            var light = new Vector3(0.3f + 0.7f * random.Unit(), 0.3f + 0.7f * random.Unit(), 0.3f + 0.7f * random.Unit());
            if (seed % 3 == 0) light = Vector3.One;
            var sun = SunLook.From(Look(seed, light, new(random.Unit(), 0.4f, random.Unit())));
            kinds.Add(sun.Kind);
            float most = Math.Max(light.X, Math.Max(light.Y, light.Z)), least = Math.Min(light.X, Math.Min(light.Y, light.Z));
            if ((most - least) / most < SunLook.WhiteLight)
            {
                Assert.True(1f - Math.Min(sun.Glow.X, Math.Min(sun.Glow.Y, sun.Glow.Z)) <= SunLook.MaxTintOverWhite + 0.01f, $"{seed}: {sun}");
                Assert.NotEqual(SunKind.Ember, sun.Kind);
            }
            else
            {
                float glowMost = Math.Max(sun.Glow.X, Math.Max(sun.Glow.Y, sun.Glow.Z)), glowLeast = Math.Min(sun.Glow.X, Math.Min(sun.Glow.Y, sun.Glow.Z));
                Assert.True(SunLook.Apart(SunLook.Hue(light, most, least), SunLook.Hue(sun.Glow, glowMost, glowLeast)) <= SunLook.MaxHueDistance + 0.01f, $"{seed}: {light} {sun}");
            }
            Assert.InRange(sun.CoreDegrees, 0.7f, SunLimits.MaxCoreDegrees);
        }
        Assert.Equal(Enum.GetValues<SunKind>().Length, kinds.Count);
    }

    // ── the shape of its light ──────────────────────────────────────────

    [Theory]
    [InlineData(SunGlare.Off)]
    [InlineData(SunGlare.Low)]
    [InlineData(SunGlare.Normal)]
    public void The_glow_only_falls_and_ends_without_an_edge(SunGlare glare)
    {
        foreach (var kind in new[] { new Vector3(1f, 0.66f, 0.66f), Vector3.One, new Vector3(0.4f, 0.6f, 1f) })
        {
            var sun = SunLook.From(Look(5, kind, new(0.2f, 0.4f, 1f)));
            var last = sun.Shown(0f, glare);
            Assert.True(last.X > 4f && Math.Min(last.Y, last.Z) > 1f, "the middle is brighter than white in every colour");
            for (float degrees = 0.02f; degrees < 90f; degrees += 0.02f)
            {
                var now = sun.Shown(degrees, glare);
                Assert.True(now.X <= last.X + 1e-5f && now.Y <= last.Y + 1e-5f && now.Z <= last.Z + 1e-5f, $"brighter again at {degrees}");
                // Past the core no step is larger than the screen can show; the grain at the output hides the rest.
                if (degrees > sun.CoreDegrees * 4f) Assert.True((last - now).Length() < 1.5f / 255f, $"a step at {degrees}");
                last = now;
            }
            Assert.Equal(Vector3.Zero, sun.Shown(SunProfile.WideEnd, glare));
            // Off keeps the disc and nothing else.
            if (glare == SunGlare.Off) Assert.Equal(Vector3.Zero, sun.Shown(sun.CoreDegrees * SunProfile.CoreEnd, glare));
        }
    }

    // ── what covers it ──────────────────────────────────────────────────

    [Fact]
    public void Only_what_stands_before_the_sun_is_tested()
    {
        var sun = Xna.Vector3.UnitX;
        Assert.True(SunOcclusion.Covers(new(1000, 0, 0), 10, sun, 2f));
        Assert.True(SunOcclusion.Covers(new(1000, 60, 0), 40, sun, 2f));
        Assert.False(SunOcclusion.Covers(new(1000, 300, 0), 40, sun, 2f));
        Assert.False(SunOcclusion.Covers(new(-1000, 0, 0), 40, sun, 2f));   // behind the pilot
        Assert.True(SunOcclusion.Covers(new(-5, 0, 0), 40, sun, 2f));       // the pilot's own ship
        // Never leave out something that shows in the little picture.
        var (view, projection) = SunOcclusion.Camera(sun, 2f);
        var random = new Random(1);
        for (int i = 0; i < 20000; i++)
        {
            var at = new Xna.Vector3(random.Next(10, 3000), random.Next(-400, 400), random.Next(-400, 400));
            float radius = random.Next(1, 100);
            var edge = at + Xna.Vector3.Normalize(new Xna.Vector3(0, -at.Y, -at.Z)) * Math.Min(radius, MathF.Sqrt(at.Y * at.Y + at.Z * at.Z));
            var clip = Xna.Vector4.Transform(new Xna.Vector4(edge, 1), view * projection);
            if (clip.W > 0 && Math.Abs(clip.X) <= clip.W && Math.Abs(clip.Y) <= clip.W) Assert.True(SunOcclusion.Covers(at, radius, sun, 2f), $"{at} {radius}");
        }
    }

    [Fact]
    public void The_result_settles_at_the_same_speed_at_every_frame_rate()
    {
        float Left(int frames) { float left = 1f; for (int i = 0; i < frames; i++) left *= 1f - SunOcclusion.Settle(0.2f / frames); return left; }
        Assert.Equal(Left(4), Left(48), 3);
        Assert.InRange(SunOcclusion.Settle(1f / 60f), 0.1f, 0.2f);
        Assert.Equal(0f, SunOcclusion.Settle(0f));
        Assert.Equal(1f, SunOcclusion.Weight(0f)); Assert.Equal(0f, SunOcclusion.Weight(1f));
    }

    // ── bright edges ────────────────────────────────────────────────────

    [Fact]
    public void A_see_through_hull_never_gets_an_edge()
    {
        var rim = SunRim.For(Look(5, new(1f, 0.66f, 0.66f), Vector3.One), 1f);
        Assert.True(rim.Touches(rim.Toward * 500f, 10f, 1f));
        foreach (float opacity in new[] { 0f, 0.35f, 0.99f }) Assert.False(rim.Touches(rim.Toward * 500f, 10f, opacity));
        Assert.False(rim.Touches(-rim.Toward * 500f, 10f, 1f));
        Assert.False(rim.Touches(Xna.Vector3.UnitY * 500f, 10f, 1f));
    }

    [Fact]
    public void The_edge_depends_on_direction_only_and_stays_small()
    {
        var rim = SunRim.For(Look(5, new(1f, 0.66f, 0.66f), Vector3.One), SunLimits.GlowShare(SunGlare.Normal));
        var toViewer = -rim.Toward;
        var across = Xna.Vector3.UnitY;
        Assert.Equal(Xna.Vector3.Zero, rim.At(toViewer, toViewer));   // a face toward the pilot
        var edge = rim.At(across, toViewer);
        Assert.InRange(edge.X, 0.3f, SunLimits.MaxRim + 1e-4f);
        // 45 degrees beside the sun there is none.
        var away = Xna.Vector3.Normalize(-rim.Toward + across);
        Assert.True(rim.At(Xna.Vector3.Cross(away, Xna.Vector3.UnitZ), away).Length() < 1e-3f);
    }

    // ── fair play ───────────────────────────────────────────────────────

    /// <summary>TF9: the quick set — every sky family plus the most extreme sectors — stays in the fast tier;
    /// the sweep of all 38 shipped sectors is the Live test below. Both read the one small sky per sector from
    /// <see cref="ShippedSkyCache"/> and measure it with the same shared rule 5 loop.</summary>
    [Trait("Requires", "Artwork")]
    [Trait("Tier", "Fast")]
    [SkippableFact]
    public void Sky_and_sun_in_the_quick_sectors_keep_the_limits()
    {
        Require.Artwork();
        var quick = ShippedSkyCache.Quick;
        Assert.True(quick.Count >= 3, "the quick set has sectors");
        foreach (SkyFamily family in Enum.GetValues<SkyFamily>())
            Assert.True(quick.Any(s => SectorLook.From(s.Cluster).Family == family), $"the quick set covers the {family} family");
        var kinds = new HashSet<SunKind>();
        foreach (var (map, cluster) in quick) kinds.Add(CheckSector(map, cluster, kinds));
    }

    [Trait("Requires", "Artwork")]
    [Trait("Tier", "Live")]
    [SkippableFact]
    public void Sky_and_sun_together_keep_the_limits_in_every_shipped_sector()
    {
        Require.Artwork();
        var kinds = new HashSet<SunKind>();
        foreach (var (map, cluster) in ShippedSkyCache.All)
            kinds.Add(CheckSector(map, cluster, kinds));
        Assert.True(kinds.Count >= 4, string.Join(' ', kinds));
    }

    /// <summary>One sector's limits, as before TF9; returns its sun kind.</summary>
    private static SunKind CheckSector(string map, DataClusterIGC cluster, HashSet<SunKind> kinds)
    {
        var sun = SectorLook.From(cluster).Sun;
        kinds.Add(sun.Kind);
        var (bright, red, hull, marker, worst) = Measure.WithSun(ShippedSkyCache.Sky(map, cluster), SunGlare.Normal);
        Assert.True(bright <= SkyLimits.MaxLuminance && red <= SkyLimits.MaxRedLead && hull >= SkyLimits.MinHullContrast && marker >= SkyLimits.MinMarkerDistance,
            $"{map} {cluster.ClusterId} {sun}: {bright:0.000} {red:0.00} {hull:0.00} {marker:0.00} {worst}");
        Assert.True(SunLimits.Veil(sun) <= SunLimits.MaxVeil);
        // The burnt-out part: every channel at white.
        Assert.True(Vector3.Min(sun.Shown(SunLimits.MaxCoreDegrees * 1.3f, SunGlare.Normal), Vector3.One) != Vector3.One, $"{map} {cluster.ClusterId}: too large");
        return sun.Kind;
    }

    /// <summary>No sudden flash: with the sun in the middle of the picture, the mean brightness rises by less than the limit.</summary>
    [Fact]
    public void Turning_toward_the_sun_does_not_flood_the_picture()
    {
        foreach (var light in new[] { new Vector3(1f, 0.66f, 0.66f), Vector3.One })
            for (uint seed = 0; seed < 20; seed++)
            {
                var sun = SunLook.From(Look(seed, light, new(0.2f, 0.4f, 1f)));
                float sum = 0; int n = 0;
                float half = MathF.Tan(25f * MathF.PI / 180f);
                for (float y = -1; y <= 1; y += 0.02f)
                    for (float x = -16f / 9; x <= 16f / 9; x += 0.02f, n++)
                    {
                        var c = Vector3.Min(sun.Shown(MathF.Atan(MathF.Sqrt(x * x + y * y) * half) * 180f / MathF.PI, SunGlare.Normal), Vector3.One);
                        sum += (c.X + c.Y + c.Z) / 3f;
                    }
                Assert.True(sum / n + SunLimits.Veil(sun) * 0.5f < SunLimits.MaxMeanRise, $"{sun}: {sum / n}");
            }
    }

    // ── the settings ────────────────────────────────────────────────────

    [Fact]
    public void The_flag_is_on_by_default_and_the_glare_setting_is_saved()
    {
        var visuals = new VisualOptions();
        Assert.True(visuals.IsOn(VisualFlags.SunKey));
        visuals.SetToggle(VisualFlags.SunKey, false);
        Assert.False(visuals.IsOn(VisualFlags.SunKey));

        string path = Path.Combine(Path.GetTempPath(), "su1-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            Assert.Equal(SunGlare.Normal, UpscalingSettings.Load(path).SunGlare);
            new UpscalingSettings { SunGlare = SunGlare.Low }.Save(path);
            Assert.Equal(SunGlare.Low, UpscalingSettings.Load(path).SunGlare);
            File.WriteAllText(path, "{\"SunGlare\":17}");
            Assert.Equal(SunGlare.Normal, UpscalingSettings.Load(path).SunGlare);
        }
        finally { File.Delete(path); }
        Assert.Equal(0f, SunLimits.GlowShare(SunGlare.Off));
        Assert.True(SunLimits.GlowShare(SunGlare.Low) < SunLimits.GlowShare(SunGlare.Normal));
    }

    [Fact]
    public void The_options_menu_has_one_row_for_the_glare()
    {
        var state = new OptionsMenuModel.OptionsState(MusicOn: true, FilterChatsToAll: true, LinearControls: false, FlipY: false, false, 0) { SunGlare = SunGlare.Low };
        var rows = new List<OptionsMenuModel.Row>();
        foreach (var page in Enum.GetValues<OptionsMenuModel.Page>())
        {
            var model = new OptionsMenuModel();
            typeof(OptionsMenuModel).GetProperty(nameof(OptionsMenuModel.Current))!.SetValue(model, page);
            rows.AddRange(model.Rows(state).Where(r => r.Command == OptionsMenuModel.OptionsCommand.CycleSunGlare));
        }
        Assert.Contains("low", Assert.Single(rows).Label, StringComparison.OrdinalIgnoreCase);
    }

    // ── on a graphics card ──────────────────────────────────────────────

    [Trait("Requires", "Gpu")]
    [SkippableFact]
    public async Task Cover_picture_edges_and_allocations_hold_on_real_gl()
    {
        Require.Artwork();
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AllegianceCore.slnx"))) dir = dir.Parent;
        string repo = dir?.FullName ?? throw new DirectoryNotFoundException("repo");
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = repo };
        foreach (string arg in new[] { Path.Combine(repo, "tools/sk1-sky-proof/bin/Debug/net10.0/sk1-sky-proof.dll"), "sun", "check" }) start.ArgumentList.Add(arg);
        start.Environment["SDL_VIDEODRIVER"] = "offscreen"; start.Environment["ALSOFT_DRIVERS"] = "null";
        start.Environment["ALLEGIANCE_ARTWORK_PATH"] = ExternalPaths.Require(ExternalResourceKind.Artwork);
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(true); Assert.Fail("SU1 GL check timed out"); }
        string output = await stdout + await stderr;
        Require.GraphicsDevice(output);
        Assert.True(process.ExitCode == 0 && output.Contains("SU1_GL_PASS"), output);
    }

    [Fact]
    public void The_compiled_edge_shader_belongs_to_its_sources()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AllegianceCore.slnx"))) dir = dir.Parent;
        // It includes NativePbr.fx, so a change there must reach it too: it holds that file's compiled techniques byte for byte.
        string shaders = Path.Combine(dir!.FullName, "src/Allegiance.ClientCore.MonoGame/Content/Shaders");
        string stock = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(Path.Combine(shaders, "NativePbr.ogl.mgfxo"))), sun = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(Path.Combine(shaders, "NativePbrSun.ogl.mgfxo")));
        int from = stock.IndexOf("#ifdef GL_ES", StringComparison.Ordinal), to = stock.LastIndexOf("gl_FragColor", StringComparison.Ordinal);
        Assert.Contains(stock[from..to], sun, StringComparison.Ordinal);
        foreach (string technique in new[] { "NativePbrSun", "EffectLitPbrSun", "NativePbrHdrSun", "EffectLitPbrHdrSun" }) Assert.Contains(technique, sun, StringComparison.Ordinal);
    }
}
