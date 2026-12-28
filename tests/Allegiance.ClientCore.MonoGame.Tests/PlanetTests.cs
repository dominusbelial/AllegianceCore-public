using System.Diagnostics;
using System.Numerics;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Sky;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.TestInfra;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>SK3B — the planets of the computed sky (<c>visuals.space.planets</c>).</summary>
public class PlanetTests
{
    private static readonly string[] Shipped = ["m2xspiderw", "XXV_simple", "training_1", "training_3", "training_5", "training_6", "training_nan"];

    private static DataClusterIGC Sector(string planet = "nebplnt09bmp", byte radius = 100, byte latitude = 120, byte longitude = 60, float[]? light = null)
        => new(1, light ?? [1f, 0f, 0f], 0x00FFFFFF, 0, 0, 7, 0, 0, "Test", "globe1bmp", planet, latitude, longitude, radius, false, false);

    [Fact]
    public void On_until_switched_off()
    {
        var visuals = new VisualOptions();
        Assert.True(visuals.IsOn(VisualFlags.PlanetsKey));
        visuals.SetToggle(VisualFlags.PlanetsKey, false);
        Assert.False(visuals.IsOn(VisualFlags.PlanetsKey));
        Assert.Equal(1f, new SkyDraw(default, default, default, null).SunSeen);
    }

    [Theory]
    [InlineData("nebplnt01bmp", PlanetWorld.Haven)]
    [InlineData("nebplnt35bmp", PlanetWorld.Rust)]
    [InlineData("nebplnt33bmp", PlanetWorld.Tempest)]
    [InlineData("nebplnt19bmp", PlanetWorld.Shatter)]
    [InlineData("nebplnt40bmp", PlanetWorld.Rust)]
    [InlineData("nebplnt55bmp", PlanetWorld.Shatter)]
    [InlineData("NEBPLNT45BMP", PlanetWorld.Ember)]
    [InlineData("nebplnt41bmp", null)]   // a nebula and two galaxies
    [InlineData("nebplnt42bmp", null)]
    [InlineData("nebplnt43bmp", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void A_picture_has_its_world(string? picture, PlanetWorld? world) => Assert.Equal(world, PlanetLook.ForPicture(picture).World);

    [Fact]
    public void Every_picture_of_the_map_maker_and_any_other_name_has_an_answer()
    {
        for (int i = 0; i < 70; i++)
        {
            var (world, share, older) = PlanetLook.ForPicture($"nebplnt{i:00}bmp");
            Assert.True(world is null ? i is 41 or 42 or 43 : share is > 0.3f and < 1f, $"{i}");
            // An older pack has only the first three worlds.
            Assert.InRange(older, PlanetWorld.Ember, PlanetWorld.Haven);
            if (world <= PlanetWorld.Haven) Assert.Equal(world, older);
        }
        var own = PlanetLook.ForPicture("myplanetbmp");
        Assert.NotNull(own.World);
        Assert.Equal(own, PlanetLook.ForPicture("MyPlanetBmp"));   // the same everywhere
    }

    [Fact]
    public void Direction_and_size_are_natives()
    {
        var planet = SectorLook.From(Sector(radius: 125)).Planet!.Value;
        var native = NativeSkyMath.PlanetDirection(120, 60);
        Assert.Equal(new Vector3(native.X, native.Y, native.Z), planet.Direction);
        // efimage.cpp: a square of half-width 125, 400 away; the globe fills 0.97 of the picture.
        Assert.Equal(MathF.Atan(125f / 400f * 0.97f), planet.HalfAngle, 5);
        Assert.Equal(17.35f, PlanetLook.NativeHalfAngle(125) * 180f / MathF.PI, 1);
        Assert.Equal(1f, PlanetLook.SizeFactor(1050, "Ganymede"));
        Assert.Null(SectorLook.From(Sector(radius: 0)).Planet);
        Assert.Null(SectorLook.From(Sector(planet: "")).Planet);
    }

    [Fact]
    public void The_sky_itself_does_not_know_about_the_planet()
    {
        // Seed, clouds and stars are SK1's; the planet is an answer beside them.
        var with = SectorLook.From(Sector());
        Assert.Equal(with, SectorLook.From(Sector()));
        Assert.NotEqual(default, with.Seed);
        Assert.Equal(with.CloudDirection, (with with { Planet = null }).CloudDirection);
    }

    [Fact]
    public void Axes_are_square_and_show_the_wanted_place()
    {
        foreach (var direction in new[] { Vector3.UnitX, Vector3.Normalize(new(0.3f, -0.7f, 0.2f)), Vector3.UnitZ, -Vector3.UnitZ })
            for (int lon = 0; lon < 360; lon += 45)
            {
                var (x, y, z) = PlanetRenderer.Axes(direction, 14, lon, 16);
                Assert.True(Vector3.Distance(Vector3.Cross(x, y), z) < 1e-4f && Math.Abs(Vector3.Dot(x, y)) < 1e-4f && Math.Abs(x.Length() - 1) < 1e-4f);
                // The viewer's direction in planet space: latitude 14 and this longitude.
                var local = new Vector3(Vector3.Dot(-direction, x), Vector3.Dot(-direction, y), Vector3.Dot(-direction, z));
                Assert.Equal(MathF.Sin(14 * MathF.PI / 180), local.Y, 4);
                Assert.Equal(MathF.Sin(lon * MathF.PI / 180) * MathF.Cos(14 * MathF.PI / 180), local.X, 4);
            }
    }

    [Fact]
    public void The_sun_goes_softly_behind_the_planet()
    {
        var planet = SectorLook.From(Sector(radius: 125)).Planet!.Value;
        var side = Vector3.Normalize(Vector3.Cross(planet.Direction, Vector3.UnitZ));
        float Seen(float degrees)
        {
            float a = degrees * MathF.PI / 180f;
            return planet.SunSeen(planet.Direction * MathF.Cos(a) + side * MathF.Sin(a), 2f * MathF.PI / 180f);
        }
        float edge = planet.HalfAngle * 180f / MathF.PI, last = 0;
        Assert.Equal(0f, Seen(0)); Assert.Equal(0f, Seen(edge - 2.1f)); Assert.Equal(1f, Seen(edge + 2.1f)); Assert.Equal(1f, Seen(150));
        Assert.Equal(0.5f, Seen(edge), 2);
        for (float d = edge - 3; d < edge + 3; d += 0.05f)
        {
            float now = Seen(d);
            Assert.InRange(now - last, -1e-4f, 0.03f);   // no jump
            last = now;
        }
    }

    [Fact]
    public void A_weak_sun_makes_the_planet_darker_never_brighter()
    {
        var white = SectorLook.From(Sector());
        foreach (var world in Enum.GetValues<PlanetWorld>())
        {
            var numbers = PlanetNumbers.Of(world);
            Assert.Equal(numbers.Dim, numbers.DimIn(white), 3);
            Assert.True(numbers.DimIn(white with { SunColour = new(0.3f, 0.1f, 0.1f) }) < numbers.Dim);
            // The brightest thing any of these worlds shows, a white cloud, stays under SK1's limit.
            Assert.True(MathF.Pow(0.92f * numbers.Dim, 2.2f) <= SkyLimits.MaxLuminance, $"{world}");
        }
    }

    [Fact]
    public void The_pack_is_checked_before_it_is_used()
    {
        string root = Directory.CreateTempSubdirectory("sk3b-").FullName;
        try
        {
            Assert.Null(PlanetPack.Find(null));
            Assert.Null(PlanetPack.Find(root));
            Directory.CreateDirectory(Path.Combine(root, "planets", "ember"));
            Assert.NotNull(PlanetPack.Find(root));
            // The planets that come with the game: used without a pack or with one that has none, and after the pack's own.
            string game = Path.Combine(root, "game");
            Assert.Null(PlanetPack.Find(null, game));
            Directory.CreateDirectory(Path.Combine(game, "planets"));
            Assert.Equal(Path.Combine(game, "planets"), PlanetPack.Find(null, game));
            Assert.Equal(Path.Combine(game, "planets"), PlanetPack.Find(Path.Combine(root, "planets"), game));
            Assert.Equal(Path.Combine(root, "planets"), PlanetPack.Find(root, game));
            Assert.Throws<InvalidDataException>(() => PlanetPack.Read(PlanetPack.Find(root)!, PlanetWorld.Ember));
            foreach (byte[] bad in new[] { [], new byte[10], new byte[400] })
                Assert.Throws<InvalidDataException>(() => PlanetPack.Check("color", bad));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [SkippableFact]
    public void Shipped_maps_have_planets_the_sun_can_light()
    {
        Require.Artwork();
        string art = ExternalPaths.Require(ExternalResourceKind.Artwork);
        int planets = 0;
        foreach (string map in Shipped)
            foreach (var cluster in MissionMap.Load(IgcReader.ParseFile(Path.Combine(art, map + ".igc"))).Clusters)
            {
                var look = SectorLook.From(cluster);
                if (look.Planet is not { } planet) continue;
                planets++;
                Assert.True(look.HasSun);
                // The planet is lit from where the hulls are lit.
                var key = NativeScene.Light(cluster).KeyDirection;
                Assert.True(Vector3.Dot(look.SunDirection, new(-key.X, -key.Y, -key.Z)) > 0.999f, $"{map} {cluster.ClusterId}");
                Assert.Equal(1f, planet.SunSeen(look.SunDirection, 0.05f));   // no shipped map hides its sun
            }
        Assert.True(planets >= 20, $"{planets}");
    }

    /// <summary>SK3D — the three sectors that are being filmed keep their planets, and every world is used.</summary>
    [SkippableFact]
    public void The_new_worlds_are_on_the_shipped_maps_and_the_filmed_sectors_stay()
    {
        Require.Artwork();
        string art = ExternalPaths.Require(ExternalResourceKind.Artwork);
        PlanetWorld? Of(DataClusterIGC c) => SectorLook.From(c).Planet?.World;
        var agreed = MissionMap.Load(IgcReader.ParseFile(Path.Combine(art, "m2xspiderw.igc"))).Clusters.ToDictionary(c => c.Name.Trim(), Of);
        Assert.Equal(PlanetWorld.Haven, agreed["Alderan"]);
        Assert.Equal(PlanetWorld.Tempest, agreed["Ganymede"]);
        Assert.Null(agreed["Organia"]);
        Assert.Equal(5, agreed.Values.OfType<PlanetWorld>().Distinct().Count());
    }

    /// <summary>SK3D — Ember, Tempest and Haven were approved as they are. Whoever changes them on purpose looks at them again
    /// (<c>sk1-sky-proof planet same</c> compares pixels) and then puts the new value here.</summary>
    [Fact]
    public void The_first_three_worlds_are_drawn_as_before()
    {
        // 2026-12-26: the glow of the cities is read at a level that follows the size of the maps; with maps of 1024 every pixel is as before
        // (`sk1-sky-proof planet same` with both shaders).
        byte[] shader = File.ReadAllBytes(Path.Combine(Repo(), "src/Allegiance.ClientCore.MonoGame/Content/Shaders/Planet.ogl.mgfxo"));
        Assert.Equal("f927bb56658676716de73b2f1328dbe6acc5fa651f2c2c54ec431783f22e6a1e", Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(shader)));
    }

    /// <summary>SK3D — a height map with 16 bits of noise.</summary>
    private static PlanetMap Heights(int size, Func<int, int, int, ushort> at)
    {
        using var file = new MemoryStream();
        var w = new BinaryWriter(file);
        w.Write(new byte[PlanetMap.Header]);
        for (int face = 0; face < 6; face++)
            for (int side = size, level = 0; side > 0; side /= 2, level++)
                for (int i = 0; i < side * side; i++) w.Write(level == 0 ? at(face, i % side, i / side) : (ushort)0);
        return new PlanetMap("height", size, size, 6, 0, file.ToArray());
    }

    [Fact]
    public void Shatters_globe_lies_nowhere_under_its_ground_and_has_no_gaps()
    {
        const int size = 256;
        const float relief = 0.06f;
        var random = new Random(7);
        var ground = new ushort[6 * size * size];
        for (int i = 0; i < ground.Length; i++) ground[i] = (ushort)(random.Next(40) == 0 ? 65535 : random.Next(20000));
        var corners = ShatterMesh.Corners(Heights(size, (f, x, y) => ground[(f * size + y) * size + x]), relief);
        Assert.Equal(6 * ShatterMesh.PerFace, corners.Length);
        var edges = new Dictionary<(int, int, int), Vector3>();
        for (int face = 0; face < 6; face++)
            for (int y = 0; y <= ShatterMesh.Cells; y++)
                for (int x = 0; x <= ShatterMesh.Cells; x++)
                {
                    var corner = corners[face * ShatterMesh.PerFace + y * (ShatterMesh.Cells + 1) + x];
                    // The texels around this corner, two to a square.
                    for (int j = Math.Max(0, 2 * y - 2); j < Math.Min(size, 2 * y + 2); j++)
                        for (int i = Math.Max(0, 2 * x - 2); i < Math.Min(size, 2 * x + 2); i++)
                            Assert.True(corner.Length() >= 1f + relief * ground[(face * size + j) * size + i] / 65535f, $"{face} {x} {y}");
                    if (x % ShatterMesh.Cells != 0 && y % ShatterMesh.Cells != 0) continue;
                    var d = Vector3.Normalize(corner) * 10000f;
                    var key = ((int)MathF.Round(d.X), (int)MathF.Round(d.Y), (int)MathF.Round(d.Z));
                    if (edges.TryGetValue(key, out var other)) Assert.True(Vector3.Distance(corner, other) < 1e-5f, $"a gap at {face} {x} {y}");
                    else edges[key] = corner;
                }
        Assert.Equal(12 * ShatterMesh.Cells - 12 + 8, edges.Count);

        // Seen from outside every triangle runs the same way round.
        var triangles = ShatterMesh.Triangles();
        for (int face = 0; face < 6; face++)
            for (int i = 0; i < triangles.Length; i += 3)
            {
                Vector3 At(int k) => corners[face * ShatterMesh.PerFace + triangles[i + k]];
                var way = Vector3.Cross(Vector3.Normalize(At(1)) - Vector3.Normalize(At(0)), Vector3.Normalize(At(2)) - Vector3.Normalize(At(0)));
                Assert.True(Vector3.Dot(way, At(0)) < 0f, $"{face} {i}");
            }
    }

    [Fact]
    public void Shatters_ring_turns_evenly_and_never_jumps()
    {
        for (double degrees = 0; degrees < 3000; degrees += 0.5)
        {
            float now = ShatterRing.Turned(degrees), next = ShatterRing.Turned(degrees + 0.5);
            Assert.InRange(now, 0f, 1f);
            float step = next - now;
            Assert.Equal(0.5 * 10 / 24 / 360, step < 0 ? step + 1 : step, 5);
        }
    }

    [Fact]
    public void Clouds_do_not_jump_when_the_ground_has_gone_round()
    {
        foreach (int turns in new[] { 1, 2, 9 })
        {
            var before = PlanetRenderer.CloudsAhead(360 * turns - 0.01, 0.2);
            var after = PlanetRenderer.CloudsAhead(360 * turns + 0.01, 0.2);
            Assert.InRange(Vector2.Distance(new(before.Cos, before.Sin), new(after.Cos, after.Sin)), 0f, 0.001f);
        }
    }

    [Fact]
    public void The_compiled_shader_belongs_to_its_source()
    {
        var start = new ProcessStartInfo("python3") { WorkingDirectory = Repo(), RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string a in new[] { "tools/planet-shader/derive.py", "--check" }) start.ArgumentList.Add(a);
        using var process = Process.Start(start)!;
        string output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, output);
    }

    [Trait("Requires", "Gpu")]
    [Trait("Tier", "Live")]   // 20 to 45 s: it starts the real client
    [SkippableTheory]
    [InlineData("gl", "SK3B_GL_PASS")]
    [InlineData("client", "SK3B_CLIENT_PASS")]
    public async Task Globe_light_cover_fallback_and_cost_hold_on_real_gl(string what, string pass)
    {
        Require.Artwork();
        string art = ExternalPaths.Require(ExternalResourceKind.Artwork);
        string repo = Repo();
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = repo };
        foreach (string arg in new[] { Path.Combine(repo, "tools/sk1-sky-proof/bin/Debug/net10.0/sk1-sky-proof.dll"), "planet", "check", what }) start.ArgumentList.Add(arg);
        start.Environment["SK1_VISUALS"] = "space.planets=off";   // the client check begins with a client that never had them on
        start.Environment["SDL_VIDEODRIVER"] = "offscreen"; start.Environment["ALSOFT_DRIVERS"] = "null";
        start.Environment["ALLEGIANCE_ARTWORK_PATH"] = art;
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(150));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(true); Assert.Fail("SK3B check timed out: " + await stdout); }
        string output = await stdout + await stderr;
        Require.GraphicsDevice(output);
        Assert.True(process.ExitCode == 0 && output.Contains(pass), output);
    }

    private static string Repo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AllegianceCore.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("repo");
    }
}
