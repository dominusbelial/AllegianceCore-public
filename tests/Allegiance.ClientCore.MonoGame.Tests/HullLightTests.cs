using System.Diagnostics;
using System.Numerics;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Sky;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Rendering;
using Allegiance.TestInfra;
using Sim = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>SK2 — the sky's light on ships, stations and asteroids: the same for every model, never darker than native's, and absent with the flag off.</summary>
public sealed class HullLightTests
{
    /// <summary>A sky with one patch of light in a direction.</summary>
    private static SkyLight Sky(Vector3 toward, Vector3 colour, float rest = 0.05f)
    {
        var c = new Vector3[9];
        const int steps = 4000;
        for (int i = 0; i < steps; i++)
        {
            float z = 1 - (2 * i + 1f) / steps, a = i * 2.399963f, r = MathF.Sqrt(1 - z * z);
            var d = new Vector3(r * MathF.Cos(a), r * MathF.Sin(a), z);
            var light = colour * (rest + MathF.Pow(Math.Max(0f, Vector3.Dot(d, toward)), 6f)) * 0.03f * (4f * MathF.PI / steps);
            for (int k = 0; k < 9; k++) c[k] += light * SkyLight.Basis(k, d);
        }
        return new SkyLight(c);
    }

    private static readonly SectorLighting Native = SectorLighting.FromCluster([0.2f, 0.9f, 0.3f], 0xffffaaaa);
    private static readonly Vector3 Cloud = Vector3.Normalize(new(1f, -0.4f, 0.2f)), Red = new(1f, 0.2f, 0.2f);
    private static Vector3 V(Sim v) => new(v.X, v.Y, v.Z);
    private static float Purity(Vector3 c) => Math.Min(c.X, Math.Min(c.Y, c.Z)) / Math.Max(c.X, Math.Max(c.Y, c.Z));
    private static float Brightness(Vector3 shown) => SkyMath.Luminance(HullLight.Linear(shown));

    private static IEnumerable<Vector3> Directions(int count = 200)
    {
        for (int i = 0; i < count; i++)
        {
            float z = 1 - (2 * i + 1f) / count, a = i * 2.399963f, r = MathF.Sqrt(1 - z * z);
            yield return new(r * MathF.Cos(a), r * MathF.Sin(a), z);
        }
    }

    [Fact]
    public void Without_a_sky_the_light_is_natives()
    {
        Assert.Equal(Native, HullLight.For(Native, Sky(Cloud, Red), 0f));
        Assert.Null(Native.Sky);
        // What the renderers read: two lights and native's ambient, as before (Igc/clusterIGC.h:321-334).
        var settings = SectorLightingEffect.Derive(Native);
        Assert.False(settings.ThirdLightEnabled);
        Assert.Equal(new Microsoft.Xna.Framework.Vector3(0f, 0.5f, 1f), settings.AltColor);
        Assert.Equal(ShipRenderer.ShipAmbientFloor, HullLight.ShipAmbient(Native));
        Assert.Equal(ShipRenderer.ShipAmbientFloor, HullLight.ShipAmbient(null));
        Assert.True(new VisualOptions().IsOn(VisualFlags.SkyLightKey));   // SK3F
    }

    [Fact]
    public void The_key_light_and_both_directions_stay_natives()
    {
        var lit = HullLight.For(Native, Sky(Cloud, Red));
        Assert.Equal((Native.KeyDirection, Native.KeyColor, Native.AltDirection), (lit.KeyDirection, lit.KeyColor, lit.AltDirection));
    }

    [Fact]
    public void The_side_toward_the_cloud_takes_its_colour_and_the_far_side_stays_darker()
    {
        var lit = HullLight.For(Native, Sky(Cloud, Red));
        var sky = lit.Sky!.Value;
        Assert.True(Vector3.Dot(V(sky.Toward), Cloud) > 0.999f);
        Vector3 near = HullLight.Fill(lit, Cloud, raised: true), far = HullLight.Fill(lit with { AltColor = default }, -Cloud, raised: true);
        Assert.True(Brightness(near) > Brightness(far) * 1.3f, $"{near} {far}");
        Assert.True(near.X / near.Z > far.X / far.Z, "more of the cloud's colour on its side");
        // The constant blue is gone from a red sector, and paint of every colour still has light to show in.
        Assert.True(lit.AltColor.X > lit.AltColor.Z);
        Assert.True(Purity(V(lit.AltColor)) >= HullLight.BackPurity - 0.01f && Purity(V(lit.Ambient)) >= HullLight.AmbientPurity - 0.03f && Purity(V(sky.Colour)) >= HullLight.CloudPurity - 0.03f, lit.ToString());
    }

    [Fact]
    public void A_dim_or_even_sky_gives_little_or_no_light_from_one_side()
    {
        float bright = HullLight.For(Native, Sky(Cloud, Red)).Sky!.Value.Colour.X;
        Assert.True(HullLight.For(Native, Sky(Cloud, Red * 0.05f)).Sky!.Value.Colour.X < bright * 0.8f);
        Assert.True(HullLight.For(Native, Sky(Cloud, Red, rest: 50f)).Sky!.Value.Colour.X < bright * 0.4f);
        var none = HullLight.For(Native, new SkyLight(new Vector3[9]));
        Assert.Equal(0f, none.Sky!.Value.Colour.X);
        Assert.True(float.IsFinite(none.Ambient.X) && float.IsFinite(none.AltColor.X) && none.Ambient.X > 0.2f);
    }

    [Fact]
    public void It_fades_in_without_a_step()
    {
        var sky = Sky(Cloud, Red);
        var last = HullLight.Fill(Native, Cloud, raised: true);
        for (float t = 0.01f; t <= 1f; t += 0.01f)
        {
            var now = HullLight.Fill(HullLight.For(Native, sky, t), Cloud, raised: true);
            Assert.True(Vector3.Distance(now, last) < 0.03f, $"a step at {t}");
            last = now;
        }
    }

    /// <summary>The pure half of "every model path gets the same light"; the GL check below draws both.</summary>
    [Fact]
    public void Both_ways_of_drawing_get_the_same_values()
    {
        var lit = HullLight.For(Native, Sky(Cloud, Red));
        var s = SectorLightingEffect.Derive(lit);
        Assert.True(s.ThirdLightEnabled);
        Assert.Equal(-V(lit.Sky!.Value.Toward), new Vector3(s.SkyDirection.X, s.SkyDirection.Y, s.SkyDirection.Z));
        Assert.Equal(V(lit.Sky!.Value.Colour), new Vector3(s.SkyColor.X, s.SkyColor.Y, s.SkyColor.Z));
        // Ships without HD maps, HD models, content models: one ambient floor.
        var ship = NativeShipRenderer.WithShipAmbientFloor(lit).Ambient;
        var hd = HullLight.ShipAmbient(lit);
        Assert.Equal(new Vector3(hd.X, hd.Y, hd.Z), V(ship));
    }

    /// <summary>The lower limit: in no direction darker than native's light, so nothing can hide in the sky's; and not so much brighter that it gives a ship away.
    /// TF9: the quick set — every sky family plus the most extreme sectors — stays in the fast tier; the sweep of all
    /// 38 shipped sectors is the Live test below. Both read the one small sky per sector from <see cref="ShippedSkyCache"/>.</summary>
    [Trait("Requires", "Artwork")]
    [Trait("Tier", "Fast")]
    [SkippableFact]
    public void In_the_quick_sectors_no_side_is_darker_than_with_natives_light()
    {
        Require.Artwork();
        var quick = ShippedSkyCache.Quick;
        Assert.True(quick.Count >= 3, "the quick set has sectors");
        foreach (SkyFamily family in Enum.GetValues<SkyFamily>())
            Assert.True(quick.Any(s => SectorLook.From(s.Cluster).Family == family), $"the quick set covers the {family} family");
        var bad = NoSideIsDarker(quick);
        Assert.True(bad.Length == 0, bad.Length + " " + string.Join("\n", bad.Take(5)));
    }

    /// <summary>The lower limit: in no direction darker than native's light, so nothing can hide in the sky's; and not so much brighter that it gives a ship away.</summary>
    [Trait("Requires", "Artwork")]
    [Trait("Tier", "Live")]
    [SkippableFact]
    public void In_every_shipped_sector_no_side_is_darker_than_with_natives_light()
    {
        Require.Artwork();
        var sectors = ShippedSkyCache.All;
        Assert.True(sectors.Count >= 38);
        var bad = NoSideIsDarker(sectors);
        Assert.True(bad.Length == 0, bad.Length + " " + string.Join("\n", bad.Take(5)));
    }

    private static string[] NoSideIsDarker(IEnumerable<(string Map, DataClusterIGC Cluster)> sectors) => sectors.AsParallel().WithDegreeOfParallelism(4).SelectMany(s =>
    {
        var native = NativeScene.Light(s.Cluster);
        var lit = HullLight.For(native, ShippedSkyCache.Sky(s.Map, s.Cluster).Light);
        var wrong = new List<string>();
        foreach (bool raised in new[] { false, true })
            foreach (var n in Directions())
            {
                float before = Brightness(HullLight.Fill(native, n, raised)), after = Brightness(HullLight.Fill(lit, n, raised));
                float allowed = Brightness(HullLight.Fill(native, n, raised) + new Vector3(HullLight.CloudMost)) * 1.2f;
                if (after < before * 0.97f || after > allowed) wrong.Add($"{s.Map} {s.Cluster.ClusterId} {n} {raised}: {before:0.000} -> {after:0.000}");
            }
        return wrong;
    }).ToArray();

    [Fact]
    public void The_steady_state_allocates_nothing()
    {
        var sky = Sky(Cloud, Red);
        float sum = 0;
        void Frames() { for (int i = 0; i < 200; i++) { var l = HullLight.For(Native, sky, 0.5f); sum += HullLight.ShipAmbient(l).X + SectorLightingEffect.Derive(l).SkyColor.X; } }
        Frames();
        long least = long.MaxValue;
        for (int round = 0; round < 5; round++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            Frames();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.Equal(0, least);
        Assert.True(sum > 0);
    }

    [Trait("Requires", "Gpu")]
    [SkippableFact]
    public async Task Both_shaders_draw_the_same_light_on_real_gl()
    {
        Require.Artwork();
        string repo = Repo();
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = repo };
        foreach (string arg in new[] { Path.Combine(repo, "tools/sk1-sky-proof/bin/Debug/net10.0/sk1-sky-proof.dll"), "light", "check" }) start.ArgumentList.Add(arg);
        start.Environment["SDL_VIDEODRIVER"] = "offscreen"; start.Environment["ALSOFT_DRIVERS"] = "null";
        start.Environment["ALLEGIANCE_ARTWORK_PATH"] = ExternalPaths.Require(ExternalResourceKind.Artwork);
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(true); Assert.Fail("SK2 GL check timed out"); }
        string output = await stdout + await stderr;
        Require.GraphicsDevice(output);
        Assert.True(process.ExitCode == 0 && output.Contains("SK2_GL_PASS"), output);
    }

    /// <summary>The sky shader contains the hull lighting of the sun shader, so a change there must reach it too; the stock shaders have none of it.</summary>
    [Fact]
    public void The_compiled_sky_shader_belongs_to_its_sources()
    {
        string shaders = Path.Combine(Repo(), "src/Allegiance.ClientCore.MonoGame/Content/Shaders");
        string Text(string name) => System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(Path.Combine(shaders, name)));
        string stock = Text("NativePbr.ogl.mgfxo"), sun = Text("NativePbrSun.ogl.mgfxo"), sky = Text("NativePbrSky.ogl.mgfxo");
        int from = stock.IndexOf("#ifdef GL_ES", StringComparison.Ordinal), to = stock.LastIndexOf("gl_FragColor", StringComparison.Ordinal);
        Assert.Contains(stock[from..to], sky, StringComparison.Ordinal);
        foreach (string technique in new[] { "NativePbrSky", "EffectLitPbrSky", "NativePbrHdrSky", "EffectLitPbrHdrSky" }) Assert.Contains(technique, sky, StringComparison.Ordinal);
        Assert.DoesNotContain("SkyOnHull", stock, StringComparison.Ordinal);
        Assert.DoesNotContain("SkyOnHull", sun, StringComparison.Ordinal);
    }

    private static string Repo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AllegianceCore.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("repo");
    }
}
