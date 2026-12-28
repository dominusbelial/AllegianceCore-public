using System.Diagnostics;
using System.Numerics;
using System.Security.Cryptography;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Sky;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.TestInfra;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>SK1 — the procedural sky: the same for everybody, without seam or pole, readable, different next door, and alone
/// while it is on.</summary>
public sealed class ProceduralSkyTests
{
    /// <summary>Every map in packaging/artwork-manifest.txt that has sectors.</summary>
    private static readonly string[] Shipped = ["m2xspiderw", "XXV_simple", "training_1", "training_3", "training_5", "training_6", "training_nan"];

    private static SectorLook Look(SkyFamily family, uint seed = 12345) => new(1, seed, SkyMath.Normalize(new(1, 2, 0.5f)), true, Vector3.One,
        new(0.25f, 0.5f, 1f), new(0.7f, 0.5f, 1f), 1f, family, SkyMath.Normalize(new(-1f, 0.4f, 0.2f)));

    private static DataClusterIGC Sector(string map, short id)
        => MissionMap.Load(IgcReader.ParseFile(Path.Combine(ExternalPaths.Require(ExternalResourceKind.Artwork), map + ".igc"))).Clusters.First(c => c.ClusterId == id);

    private static string Hash(ProceduralSky sky)
    {
        using var all = new MemoryStream();
        using var to = new BinaryWriter(all);
        foreach (var face in sky.Faces) foreach (uint texel in face) to.Write(texel);
        foreach (var star in sky.Stars) { Put(star.Direction); Put(star.Colour); to.Write(star.Size); }
        foreach (var part in sky.Light.Coefficients) Put(part);
        return Convert.ToHexString(SHA256.HashData(all.ToArray()))[..16];
        void Put(Vector3 v) { to.Write(v.X); to.Write(v.Y); to.Write(v.Z); }
    }

    // ── the same sky for everybody ──────────────────────────────────────

    /// <summary>Fixed results: another processor, another .NET or a changed constant that gives another sky fails here.
    /// (Run with DOTNET_EnableHWIntrinsic=0, DOTNET_EnableAVX2=0 or DOTNET_EnableFMA=0 to be a weaker processor.)</summary>
    [Theory]
    [InlineData(SkyFamily.Emission, "592706A8A6362A5A")]
    [InlineData(SkyFamily.Wisps, "FB77A721E92BBA79")]
    [InlineData(SkyFamily.Dust, "17D9EB5ADF95F7E4")]
    public void The_same_sector_has_the_same_sky_everywhere(SkyFamily family, string expected)
    {
        Assert.Equal(expected, Hash(ProceduralSky.Create(Look(family), 32, workers: 5)!));
        // The threads only share the clouds; 64000 stars three times over would take most of this test.
        string Clouds(uint seed, int workers) => Hash(ProceduralSky.Create(Look(family, seed), 32, workers, cloudsOnly: true)!);
        Assert.Equal(Clouds(12345, 5), Clouds(12345, 1));
        Assert.NotEqual(Clouds(12345, 1), Clouds(54321, 1));
    }

    /// <summary>Rays are computed in groups as wide as the processor allows; a ray must not notice its neighbours.</summary>
    [Theory]
    [InlineData(SkyFamily.Emission)]
    [InlineData(SkyFamily.Wisps)]
    [InlineData(SkyFamily.Dust)]
    public void A_ray_does_not_depend_on_the_group_it_is_in(SkyFamily family)
    {
        var field = new SkyField(Look(family));
        var random = new SkyRandom(7);
        for (int n = 0; n < 400; n++)
        {
            float[] x = new float[Vector<float>.Count], y = new float[x.Length], z = new float[x.Length];
            for (int i = 0; i < x.Length; i++) { var d = random.OnSphere(); (x[i], y[i], z[i]) = (d.X, d.Y, d.Z); }
            field.Evaluate(new(x), new(y), new(z), out var r, out var g, out var b, out var t);
            int k = n % x.Length;
            field.Evaluate(new(x[k]), new(y[k]), new(z[k]), out var r1, out var g1, out var b1, out var t1);
            Assert.Equal((r[k], g[k], b[k], t[k]), (r1[0], g1[0], b1[0], t1[0]));
            field.Veil(new(x), new(y), new(z), g, t, out r, out g, out b);
            field.Veil(new(x[k]), new(y[k]), new(z[k]), g1, t1, out r1, out g1, out b1);
            Assert.Equal((r[k], g[k], b[k]), (r1[0], g1[0], b1[0]));
        }
    }

    /// <summary>The dust family's band of stars once ended in a clump on either side, twenty times as dense as the average.</summary>
    [Fact]
    public void The_band_of_stars_has_no_clump()
    {
        var stars = ProceduralSky.Create(Look(SkyFamily.Dust), 8)!.Stars;
        const float cosine = 0.9962f;   // five degrees
        float average = stars.Length * (1f - cosine) / 2f, most = 0f;
        for (int i = 0; i < stars.Length; i += 97) most = Math.Max(most, stars.Count(s => SkyMath.Dot(s.Direction, stars[i].Direction) > cosine) / average);
        Assert.InRange(most, 2f, 9f);
    }

    [Fact]
    public void Only_the_map_decides_the_look()
    {
        var cluster = new DataClusterIGC { ClusterId = 7, PosterName = "globe3", PlanetName = "plnt1", LightDirection = [0f, 0f, -2f], LightColor = 0xFF8080FF, StarSeed = 9 };
        var look = SectorLook.From(cluster);
        Assert.Equal(look, SectorLook.From(cluster with { }));
        Assert.Equal(-Vector3.UnitZ, look.SunDirection);
        Assert.True(look.HasSun);
        Assert.NotEqual(look.Seed, SectorLook.From(cluster with { ClusterId = 8 }).Seed);
        Assert.NotEqual(look.Seed, SectorLook.From(cluster with { StarSeed = 10 }).Seed);
        // No direction in the map: a fallback lights the hulls and no sun is drawn, as in the other tiers.
        foreach (float[] none in new float[][] { [0f, 0f, 0f], [] })
            Assert.False(SectorLook.From(cluster with { LightDirection = none }).HasSun);
        // Names no map uses do not break anything.
        foreach (string? poster in new[] { null, "", "globe", "globe99", "globe-1", "something" })
            Assert.InRange(SectorLook.From(cluster with { PosterName = poster! }).CloudColour.Length(), 0.5f, 1.8f);
    }

    [Fact]
    public void A_sky_nobody_waits_for_any_more_is_given_up_for_good()
    {
        // Unwanted once in the middle, then wanted again: such a sky had rows missing and stopped the client.
        int asked = 0;
        Assert.Null(ProceduralSky.Create(Look(SkyFamily.Wisps), 32, workers: 3, wanted: () => Interlocked.Increment(ref asked) != 40));
        Assert.NotNull(ProceduralSky.Create(Look(SkyFamily.Wisps), 32, workers: 3, wanted: () => true));
    }

    // ── no seam, no pole ────────────────────────────────────────────────

    private static Vector3 Sample(ProceduralSky sky, int face, Vector3 d)
    {
        var (middle, right, down) = ProceduralSky.Sides[face];
        float k = Vector3.Dot(d, middle);
        float x = (Vector3.Dot(d, right) / k + 1) * 0.5f * sky.Size - 0.5f + ProceduralSky.Border, y = (Vector3.Dot(d, down) / k + 1) * 0.5f * sky.Size - 0.5f + ProceduralSky.Border;
        int ix = (int)x, iy = (int)y;
        Vector3 At(int a, int b) => ProceduralSky.Unpack(sky.Faces[face][b * sky.Stride + a]);
        return Vector3.Lerp(Vector3.Lerp(At(ix, iy), At(ix + 1, iy), x - ix), Vector3.Lerp(At(ix, iy + 1), At(ix + 1, iy + 1), x - ix), y - iy);
    }

    private static float Most(Vector3 v) => Math.Max(Math.Abs(v.X), Math.Max(Math.Abs(v.Y), Math.Abs(v.Z)));

    [Theory]
    [InlineData(SkyFamily.Emission)]
    [InlineData(SkyFamily.Wisps)]
    [InlineData(SkyFamily.Dust)]
    public void No_edge_or_corner_of_the_cube_shows(SkyFamily family)
    {
        // The cloud lies right on a corner, where three sides meet.
        var sky = ProceduralSky.Create(Look(family) with { CloudDirection = Vector3.Normalize(new(1, 1, 1)) }, 128, workers: 4, cloudsOnly: true)!;
        float worst = 0, usual = 0, light = 0; int count = 0;
        for (int a = 0; a < 6; a++)
            for (int b = a + 1; b < 6; b++)
            {
                Vector3 m = ProceduralSky.Sides[a].Middle, n = ProceduralSky.Sides[b].Middle;
                if (Vector3.Dot(m, n) != 0) continue;   // opposite sides
                var along = Vector3.Cross(m, n);
                for (int i = -512; i <= 512; i++)       // 512 = the corner
                {
                    var d = Vector3.Normalize(m + n + along * (i / 512f));
                    // Both sides draw this direction. What they show may differ by no more than two neighbours on one side do.
                    var here = Sample(sky, a, d);
                    float seam = Most(here - Sample(sky, b, d));
                    var beside = Vector3.Normalize(m + n * (1 - 2f / 128) + along * (i / 512f));
                    worst = Math.Max(worst, seam); usual = Math.Max(usual, Most(here - Sample(sky, a, beside)));
                    light = Math.Max(light, Most(here)); count++;
                }
            }
        Assert.Equal(12 * 1025, count);
        Assert.True(light > 0.1f, "the cloud must lie on the edges for this to mean anything");
        Assert.True(worst <= usual, $"across an edge {worst}, between neighbours {usual}");
        Assert.True(worst <= 0.04f, $"across an edge {worst}");
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(-1f)]
    public void The_poles_are_like_any_other_place(float pole)
    {
        // The same cloud at the pole and on the horizon: a pinched or stretched pole would change how fast it varies.
        float Detail(Vector3 cloud, Vector3 a, Vector3 b)
        {
            var sky = ProceduralSky.Create(Look(SkyFamily.Emission) with { CloudDirection = cloud }, 128, workers: 4, cloudsOnly: true)!;
            int face = Enumerable.Range(0, 6).First(f => Vector3.Dot(ProceduralSky.Sides[f].Middle, cloud) > 0.99f);
            float sum = 0; int n = 0;
            for (int ring = 1; ring <= 20; ring++)
                for (int i = 0; i < 64; i++, n++)
                {
                    Vector3 On(int k) => Vector3.Normalize(cloud + (a * MathF.Cos(k * MathF.Tau / 64) + b * MathF.Sin(k * MathF.Tau / 64)) * (ring * 0.01f));
                    sum += Most(Sample(sky, face, On(i)) - Sample(sky, face, On(i + 1)));
                }
            return sum / n;
        }
        float atPole = Detail(new(0, 0, pole), Vector3.UnitX, Vector3.UnitY), level = Detail(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);
        Assert.InRange(atPole / level, 0.4f, 2.5f);
    }

    // ── what is in it ───────────────────────────────────────────────────

    [Theory]
    [InlineData(SkyFamily.Emission)]
    [InlineData(SkyFamily.Wisps)]
    [InlineData(SkyFamily.Dust)]
    public void Clouds_are_brighter_on_the_side_that_faces_the_sun(SkyFamily family)
    {
        var cloud = Vector3.UnitX;
        // Light on the +Y half against the -Y half, once with the sun on each side.
        float Lean(float side)
        {
            float lean = 0;
            for (uint seed = 1; seed <= 3; seed++)
            {
                var sky = ProceduralSky.Create(Look(family, seed) with { CloudDirection = cloud, SunDirection = new(0, side, 0) }, 32, workers: 4, cloudsOnly: true)!;
                Vector3 toward = sky.Light.Toward(Vector3.UnitY), away = sky.Light.Toward(-Vector3.UnitY);
                lean += (toward - away).Length() * Math.Sign((toward - away).X + (toward - away).Y + (toward - away).Z) / sky.Light.Mean.Length();
            }
            return lean;
        }
        Assert.True(Lean(1f) > Lean(-1f), $"{Lean(1f)} {Lean(-1f)}");
    }

    [Fact]
    public void The_average_light_is_that_of_the_picture()
    {
        // SK4's veil is not in the light on the hulls: it comes from all sides.
        var sky = ProceduralSky.Create(Look(SkyFamily.Emission), 64, workers: 4, veil: false)!;
        var sum = Vector3.Zero; float weight = 0;
        for (int f = 0; f < 6; f++)
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                {
                    float u = (2 * x + 1f) / 64 - 1, v = (2 * y + 1f) / 64 - 1, w = MathF.Pow(1 + u * u + v * v, -1.5f);
                    var c = ProceduralSky.Unpack(sky.Faces[f][(y + ProceduralSky.Border) * sky.Stride + x + ProceduralSky.Border]);
                    sum += c * c * w; weight += w;
                }
        var mean = sum / weight;
        // The stars add a little to the clouds.
        Assert.InRange(sky.Light.Mean.Z / mean.Z, 0.98f, 1.25f);
        // Brighter toward the cloud than away from it.
        Assert.True(sky.Light.Toward(sky.Look.CloudDirection).Length() > 2f * sky.Light.Toward(-sky.Look.CloudDirection).Length());
    }

    // ── SK4: the veil ───────────────────────────────────────────────────

    /// <summary>The veil's own faint stars come after the others. The dust family is left out: its 64,000 stars twice took over 20 s on GitHub's
    /// machines, and <see cref="The_same_sector_has_the_same_sky_everywhere"/> already compares all of them with a stored sum.</summary>
    [Theory]
    [InlineData(SkyFamily.Emission)]
    [InlineData(SkyFamily.Wisps)]
    public void The_veil_adds_its_stars_after_the_others(SkyFamily family)
    {
        ProceduralSky with = ProceduralSky.Create(Look(family), 8)!, without = ProceduralSky.Create(Look(family), 8, veil: false)!;
        Assert.Equal(without.Stars, with.Stars[..without.Stars.Length]);
        Assert.InRange(with.Stars.Length - without.Stars.Length, 1000, 6016);
    }

    /// <summary>The cloud the owner approved, and the light it throws on the hulls are what they were without the veil.</summary>
    [Theory]
    [InlineData(SkyFamily.Emission)]
    [InlineData(SkyFamily.Wisps)]
    [InlineData(SkyFamily.Dust)]
    public void The_veil_leaves_the_main_cloud_as_it_was(SkyFamily family)
    {
        ProceduralSky with = ProceduralSky.Create(Look(family), 32, workers: 4, cloudsOnly: true)!, without = ProceduralSky.Create(Look(family), 32, workers: 4, cloudsOnly: true, veil: false)!;
        Assert.Equal(without.Light.Coefficients, with.Light.Coefficients);
        int bright = 0;
        for (int f = 0; f < 6; f++)
            for (int i = 0; i < with.Faces[f].Length; i++)
            {
                Vector3 was = ProceduralSky.Unpack(without.Faces[f][i]), now = ProceduralSky.Unpack(with.Faces[f][i]);
                Assert.True(now.X >= was.X && now.Y >= was.Y && now.Z >= was.Z, "the veil only adds light");
                if (Most(was) < 0.25f) continue;
                bright++;
                Assert.True(Most(now - was) <= 0.03f, $"{was} became {now}");
            }
        Assert.True(bright > 25, $"only {bright} bright points");   // of 6 x 32 x 32
    }

    /// <summary>What a stored brightness becomes on the screen with the filmic output (TonemapGrain.fx, PS_Aces), 0..255.</summary>
    private static float OnScreen(Vector3 stored)
    {
        float x = HullLight.Linear(Math.Max(stored.X, Math.Max(stored.Y, stored.Z)));
        x = x * (2.51f * x + 0.03f) / (x * (2.43f * x + 0.59f) + 0.14f);
        return 255f * (x <= 0.0031308f ? x * 12.92f : 1.055f * MathF.Pow(x, 1f / 2.4f) - 0.055f);
    }

    /// <summary>The owner's recording: every direction but that of the cloud was black. No view, wherever it points, may be nearly all black
    /// again, and the veil must stay a veil.</summary>
    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void No_direction_of_a_shipped_sector_is_black()
    {
        Require.Artwork();
        string art = ExternalPaths.Require(ExternalResourceKind.Artwork);
        const int size = 24;
        var lit = new List<float>(); var problems = new List<string>();
        foreach (string map in Shipped)
            foreach (var cluster in MissionMap.Load(IgcReader.ParseFile(Path.Combine(art, map + ".igc"))).Clusters)
            {
                var look = SectorLook.From(cluster);
                var sky = ProceduralSky.Create(look, size, workers: 4, cloudsOnly: true)!;
                var right = Vector3.Normalize(Vector3.Cross(look.CloudDirection, Vector3.UnitZ));
                foreach (var view in new[] { -look.CloudDirection, right, -right, Vector3.UnitZ, -Vector3.UnitZ })
                {
                    var seen = new List<float>();
                    for (int f = 0; f < 6; f++)
                        for (int y = 0; y < size; y++)
                            for (int x = 0; x < size; x++)
                            {
                                var (m, r, d) = ProceduralSky.Sides[f];
                                // 35 degrees around the middle: about what the screen shows.
                                var toward = Vector3.Normalize(m + r * ((2 * x + 1f) / size - 1) + d * ((2 * y + 1f) / size - 1));
                                // Near the sun its own glow lights the sky and the veil steps back.
                                if (Vector3.Dot(toward, view) < 0.82f || (look.HasSun && Vector3.Dot(toward, look.SunDirection) > 0.6f)) continue;
                                seen.Add(OnScreen(ProceduralSky.Unpack(sky.Faces[f][(y + ProceduralSky.Border) * sky.Stride + x + ProceduralSky.Border])));
                            }
                    if (seen.Count < 80) continue;   // almost all of it is near the sun
                    float share = seen.Count(v => v > 6f) / (float)seen.Count;
                    lit.Add(share);
                    if (share < 0.50f) problems.Add($"{map} {cluster.ClusterId} toward {view}: only {share:P0} is lit");
                }
            }
        Assert.True(problems.Count == 0, string.Join('\n', problems));
        lit.Sort();
        Assert.True(lit[lit.Count / 2] >= 0.9f, $"the usual view is lit over {lit[lit.Count / 2]:P0}");
    }

    [Theory]
    [InlineData(0.3f, 1080)]
    [InlineData(1.0f, 2160)]
    public void Stars_are_points_of_a_few_pixels_at_every_size(float size, int lines)
    {
        float pixel = 2f / (1.303f * lines);   // 75 degrees
        var quad = ProceduralSkyRenderer.StarQuads([new(Vector3.UnitX, Vector3.One, size)], pixel);
        float across = Microsoft.Xna.Framework.Vector3.Distance(quad[0].Position, quad[1].Position) / quad[0].Position.Length() / pixel;
        Assert.InRange(across, 4.5f * size, 4.8f * size);
    }

    // ── every map we ship ───────────────────────────────────────────────

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Every_shipped_sector_is_readable_and_unlike_its_neighbours()
    {
        Require.Artwork();
        Assert.Equal(0, Measure.Run(ExternalPaths.Require(ExternalResourceKind.Artwork), Shipped, rows: false, size: 64));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void No_sun_is_baked_into_the_sky()
    {
        Require.Artwork();
        foreach (short id in new short[] { 1050, 1053, 1056, 1058, 1059 })
        {
            var look = SectorLook.From(Sector("m2xspiderw", id));
            var sky = ProceduralSky.Create(look, 64, workers: 4, cloudsOnly: true)!;
            Assert.True(Vector3.Dot(look.SunDirection, look.CloudDirection) <= SectorLook.MaxSunCosine + 1e-4f);
            int face = Enumerable.Range(0, 6).MaxBy(f => Vector3.Dot(ProceduralSky.Sides[f].Middle, look.SunDirection));
            Assert.True(Most(Sample(sky, face, look.SunDirection)) < 0.12f, $"sector {id} is bright where the sun stands");
        }
    }

    // ── the setting ─────────────────────────────────────────────────────

    [Fact]
    public void The_setting_goes_through_all_four_and_is_saved()
    {
        var seen = new List<string> { "black" };
        for (int i = 0; i < 4; i++) seen.Add(Game1.LaunchOptions.NextSkyTier(seen[^1], skyPack: true));
        Assert.Equal(["black", "native", "hd", "procedural", "black"], seen);
        // SK5 — the installers have no sky pack: no telescope sky, and who had chosen it gets the new one.
        Assert.Equal("procedural", Game1.LaunchOptions.NextSkyTier("native", skyPack: false));
        Assert.Equal("black", Game1.LaunchOptions.NextSkyTier("procedural", skyPack: false));
        Assert.Equal("procedural", Game1.LaunchOptions.AvailableSkyTier("hd", skyPack: false));
        Assert.Equal("hd", Game1.LaunchOptions.AvailableSkyTier("hd", skyPack: true));
        foreach (string kept in new[] { "black", "native", "procedural" }) Assert.Equal(kept, Game1.LaunchOptions.AvailableSkyTier(kept, skyPack: false));

        string path = Path.Combine(Path.GetTempPath(), "sk1-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            Assert.Equal("procedural", UpscalingSettings.Load(path).Sky);   // SK3F — the default
            new UpscalingSettings { Sky = "native" }.Save(path);
            Assert.Equal("native", UpscalingSettings.Load(path).Sky);
            File.WriteAllText(path, "{\"Sky\":\"nonsense\"}");
            Assert.Equal("black", UpscalingSettings.Load(path).Sky);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void The_menu_has_one_row_for_it_or_none()
    {
        var state = new OptionsMenuModel.OptionsState(MusicOn: true, FilterChatsToAll: true, LinearControls: false, FlipY: false, false, 0);
        IReadOnlyList<OptionsMenuModel.Row> Sky(string? tier)
        {
            var found = new List<OptionsMenuModel.Row>();
            foreach (var page in Enum.GetValues<OptionsMenuModel.Page>())
            {
                var model = new OptionsMenuModel();
                typeof(OptionsMenuModel).GetProperty(nameof(OptionsMenuModel.Current))!.SetValue(model, page);
                found.AddRange(model.Rows(state with { SkyTier = tier }).Where(r => r.Command == OptionsMenuModel.OptionsCommand.CycleSkyTier));
            }
            return found;
        }
        Assert.Empty(Sky(null));   // the browser
        string[] labels = [.. Game1.LaunchOptions.SkyTiers.Select(t => Assert.Single(Sky(t)).Label)];
        Assert.Equal(4, labels.Distinct().Count());
    }

    /// <summary>The real client: with the tier on none of the old layers exists or has a file opened; the old tiers come back with
    /// the picture of a client that never left them.</summary>
    [Trait("Requires", "Gpu")]
    [Trait("Tier", "Live")]
    [SkippableFact]
    public async Task Old_layers_are_gone_with_the_tier_on_and_come_back_unchanged()
    {
        Require.Artwork();
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AllegianceCore.slnx"))) dir = dir.Parent;
        string repo = dir?.FullName ?? throw new DirectoryNotFoundException("repo");
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = repo };
        start.ArgumentList.Add(Path.Combine(repo, "tools/sk1-sky-proof/bin/Debug/net10.0/sk1-sky-proof.dll"));
        start.ArgumentList.Add("check");
        start.Environment["SDL_VIDEODRIVER"] = "offscreen"; start.Environment["ALSOFT_DRIVERS"] = "null";
        start.Environment["ALLEGIANCE_ARTWORK_PATH"] = ExternalPaths.Require(ExternalResourceKind.Artwork);
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(240));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(true); Assert.Fail("SK1 client check timed out"); }
        string output = await stdout + await stderr;
        Require.GraphicsDevice(output);
        Assert.True(process.ExitCode == 0 && output.Contains("SK1_CHECK_PASS"), string.Join('\n', output.Split('\n').Where(l => l.Contains("[check]") || l.Contains("xception"))));
    }
}
