using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>NL1 — the lights of ships, probes and stations: the model's own lights with native's place, colour, time and cutoff,
/// the three invented ones for stand-ins only, what a cloak and the fog hide, a probe's smoke, and the looks of
/// <c>visuals.modelLights.look</c>. Profiles are temporary files.</summary>
public sealed class NL1ModelLightsTests
{
    private const string Key = VisualFlags.ModelLightsLookKey;
    private static readonly Matrix View = Matrix.CreateLookAt(Vector3.Zero, Vector3.Forward, Vector3.Up);
    private static readonly Matrix Projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(60f), 16f / 9f, 1f, 20000f);
    private static readonly NavStrobeTiming Native = new(1.25f, 0f, 0.1f, 0f, 0.05f);

    private static MdlLight Light(float x, float y, float z, float red = 1f, float alpha = 0.5f, float phase = 0f)
        => new([red, 0.5f, 0.25f, alpha], [x, y, z], 1.25f, phase, 0.1f, 0f, 0.05f);

    private static (List<NavStrobeView> Decals, List<LampView> Lamps) Lights(ModelLightsLook look, IReadOnlyList<MdlLight> lights, float distance,
        float seconds = 0.1f, float opacity = 1f, float radius = 7f, float scale = 2f, Matrix? rotation = null)
    {
        var decals = new List<NavStrobeView>(); var lamps = new List<LampView>();
        NativeScene.AppendModelLights(look, lights, new Vector3(0f, 0f, -distance), rotation ?? Matrix.Identity, radius, scale, Vector3.Zero, View, Projection, 1920f, seconds, opacity, decals, lamps);
        return (decals, lamps);
    }

    // ── native's lights ─────────────────────────────────────────────────

    [Fact]
    public void Every_light_has_the_model_s_place_colour_and_size()
    {
        var lights = new[] { Light(1f, 2f, 3f), Light(-4f, 0f, 1f, red: 0.2f, alpha: 1f) };
        var (decals, _) = Lights(ModelLightsLook.Classic, lights, 40f);
        Assert.Equal(2, decals.Count);
        // The mesh is turned half around its own up axis and scaled (thinggeo.cpp:1482-1510).
        Assert.Equal(-2f, decals[0].Position.X, 4); Assert.Equal(4f, decals[0].Position.Y, 4); Assert.Equal(-46f, decals[0].Position.Z, 4);
        Assert.Equal(1f, decals[0].HalfExtent, 3);   // half a model unit at the peak (efapp.cpp:210-222)
        Assert.Equal(new Vector3(0.2f, 0.5f, 0.25f), decals[1].Rgb);
        Assert.Equal(0.5f, decals[0].Alpha); Assert.Equal(1f, decals[1].Alpha);
        // A new look has the same lamps at the same places, relative to the camera.
        var (none, lamps) = Lights(ModelLightsLook.Real, lights, 40f);
        Assert.Empty(none); Assert.Equal(2, lamps.Count);
        for (int i = 0; i < 2; i++)
        {
            Assert.True(Vector3.Distance(lamps[i].Position, PoseConverter.ToXna(decals[i].Position)) < 1e-3f);
            Assert.Equal(decals[i].Rgb, lamps[i].Rgb);
            Assert.Equal(1f, lamps[i].Unit); Assert.Equal(1f, lamps[i].Light, 3); Assert.Equal(1f, lamps[i].Flash, 3);
        }
    }

    [Theory]
    [InlineData(ModelLightsLook.Classic)]
    [InlineData(ModelLightsLook.Real)]
    [InlineData(ModelLightsLook.Cinema)]
    public void A_hull_without_lights_shows_none_and_none_show_below_32_pixels(ModelLightsLook look)
    {
        static int Count((List<NavStrobeView> Decals, List<LampView> Lamps) shown) => shown.Decals.Count + shown.Lamps.Count;
        Assert.Equal(0, Count(Lights(look, [], 40f)));
        // radius × M11 × half the width / distance = 32 (thinggeo.cpp:1618-1630).
        float cutoff = 7f * Projection.M11 * 960f / 32f;
        Assert.Equal(0, Count(Lights(look, [Light(0, 0, 0)], cutoff * 1.001f)));
        Assert.Equal(1, Count(Lights(look, [Light(0, 0, 0)], cutoff * 0.95f)));
        Assert.Equal(0, Count(Lights(look, [Light(0, 0, 0)], -40f)));   // behind the camera
    }

    [Theory]
    [InlineData(0.05f, true)]
    [InlineData(0.1f, true)]
    [InlineData(0.14f, true)]
    [InlineData(0.16f, false)]
    [InlineData(1.2f, false)]
    [InlineData(1.35f, true)]   // the next period
    public void Two_ships_of_a_type_flash_in_step(float seconds, bool lit)
    {
        // One LightsGeo per model on the one model clock (modeler.cpp:2590-2598, efapp.cpp:672,691).
        var lights = new[] { Light(1f, 0f, 0f) };
        var one = Lights(ModelLightsLook.Classic, lights, 40f, seconds).Decals;
        var two = Lights(ModelLightsLook.Classic, lights, 60f, seconds, rotation: Matrix.CreateRotationY(1f)).Decals;
        Assert.Equal(lit ? 1 : 0, one.Count);
        Assert.Equal(one.Select(v => v.HalfExtent), two.Select(v => v.HalfExtent));
        // A light with a phase has not flashed before it (efapp.cpp:180-194).
        Assert.Empty(Lights(ModelLightsLook.Classic, [Light(0, 0, 0, phase: 2f)], 40f, seconds).Decals);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void The_lights_of_the_core_are_those_of_the_model_files()
    {
        Require.Artwork();
        string art = ExternalPaths.Resolve(ExternalResourceKind.Artwork);
        // Counts from an independent look at the files (tools/nl1-lights-proof table): fighter, capital ships, a carrier, probes, and
        // hulls that native gives no light at all.
        foreach (var (stem, count) in new[] { ("wc_gtadv", 4), ("wc_gcfig", 4), ("cap405", 4), ("cap20", 8), ("cap502", 82), ("utl105", 7), ("utl02", 6), ("quizfigv2", 0), ("cap401", 0), ("proxexpl", 0) })
        {
            byte[] bytes = File.ReadAllBytes(Path.Combine(art, stem + ".mdl"));
            var lights = MdlFile.Parse(bytes).Lights;
            Assert.Equal(count, lights.Count);
            var decals = Lights(ModelLightsLook.Classic, lights, 40f, 50.1f).Decals;
            Assert.Equal(count, decals.Count);
            foreach (var (light, decal) in lights.Zip(decals))
            {
                Assert.Equal(new Vector3(light.Color[0], light.Color[1], light.Color[2]), decal.Rgb);
                Assert.Equal((1.25f, 0f, 0.1f, 0f, 0.05f), (light.Period, light.Phase, light.RampUp, light.Hold, light.RampDown));
                // The record lies in the file as it was read: colour, then the times, then the place.
                var record = new[] { light.Color[0], light.Color[1], light.Color[2], light.Color[3] }.SelectMany(BitConverter.GetBytes).ToArray();
                Assert.True(bytes.AsSpan().IndexOf(record) >= 0);
            }
        }
    }

    // ── stand-ins, the cockpit, the fog and the cloak ───────────────────

    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    /// <summary>What Game1 queues for the ships 1 (the pilot's) and 2, both drawn with a stand-in.</summary>
    private static List<NavStrobeView> Queue(Action<Action<string, object>, HashSet<short>, HashSet<short>> prepare)
    {
        var game = (Game1)RuntimeHelpers.GetUninitializedObject(typeof(Game1));
        GC.SuppressFinalize(game);
        void Set(string name, object value) => typeof(Game1).GetField(name, Hidden)!.SetValue(game, value);
        object New(string name) { var made = Activator.CreateInstance(typeof(Game1).GetField(name, Hidden)!.FieldType, true)!; Set(name, made); return made; }
        var output = (List<NavStrobeView>)New("_drawNavStrobes");
        var cloaked = (HashSet<short>)New("_cloakedShips");
        New("_navStrobeEmitters"); New("_nativeShipRefById"); New("_drawLamps");
        var drawn = ((FlightRenderSnapshot)New("_frame")).DrawShips;
        drawn.Add(1); drawn.Add(2);
        Set("_cameraMode", CameraMode.Chase);
        Set("_nowSeconds", 0.1);
        foreach (short id in new short[] { 1, 2 })
            typeof(Game1).GetMethod("UpdateNavStrobes", Hidden)!.Invoke(game, [id, new SimVec(id * 100f, 0f, 0f), new Orientation(), 7f, true]);
        prepare(Set, drawn, cloaked);
        typeof(Game1).GetMethod("AddShipLights", Hidden)!.Invoke(game, [(short)1, Vector3.Zero, View, Projection, 0.1]);
        return output;
    }

    private static int Near(List<NavStrobeView> lights, short id) => lights.Count(l => MathF.Abs(l.Position.X - id * 100f) < 20f);

    [Fact]
    public void Only_a_stand_in_has_the_invented_lights_and_a_hidden_ship_has_none()
    {
        var both = Queue((_, _, _) => { });
        Assert.Equal((1, 1), (Near(both, 1), Near(both, 2)));   // red flashes at 0.1 s, green and white later
        Assert.All(both, l => Assert.Equal(1f, l.Alpha));
        // Native hides hull and lights of a ship its side cannot see (WinTrek.cpp:7969-8045, thinggeo.cpp:1595-1650).
        var fog = Queue((_, drawn, _) => drawn.Remove(2));
        Assert.Equal((1, 0), (Near(fog, 1), Near(fog, 2)));
        // The own hull is not drawn from the cockpit (WinTrek.cpp:7297-7300).
        var cockpit = Queue((set, _, _) => set("_cameraMode", CameraMode.Cockpit));
        Assert.Equal((0, 1), (Near(cockpit, 1), Near(cockpit, 2)));
        // A cloaked hull that is still drawn: its lights are as faint as the hull.
        var cloak = Queue((_, _, cloaked) => cloaked.Add(2));
        Assert.Equal(CloakVisual.Opacity(0.1), cloak.Single(l => l.Position.X > 150f).Alpha, 4);
    }

    [Theory]
    [InlineData(ModelLightsLook.Classic)]
    [InlineData(ModelLightsLook.Cinema)]
    public void A_cloak_dims_the_model_s_lights(ModelLightsLook look)
    {
        var (decals, lamps) = Lights(look, [Light(0, 0, 0)], 40f, opacity: 0.25f);
        Assert.Equal(0.125f, look == ModelLightsLook.Classic ? decals.Single().Alpha : lamps.Single().Alpha, 4);
        var gone = Lights(ModelLightsLook.Real, [Light(0, 0, 0)], 40f, opacity: 0f);
        Assert.Empty(gone.Lamps);
    }

    // ── a probe's smoke ─────────────────────────────────────────────────

    private sealed class HalfRandom : ITrailRandom { public float Range(float min, float max) => (min + max) / 2f; public SimVec Direction() => new(1f, 0f, 0f); }

    [Fact]
    public void A_probe_smokes_from_ninety_percent_down_and_stops_when_repaired()
    {
        var random = new HalfRandom();
        int Puffs(float hull)
        {
            var pool = new DamageDebrisParticles();
            int vents = ProbeDamageSmoke.Emit(pool, 9, new SimVec(1f, 2f, 3f), 6f, hull, 1f / 60f, random);
            Assert.Equal(DamageDebrisTracker.DamageFrameCount(hull), vents);
            Assert.Equal(vents > 0, pool.ActiveCount > 0);
            foreach (var puff in pool.Enumerate()) Assert.True((puff.Position - new SimVec(1f, 2f, 3f)).Length() < 12f);
            return vents;
        }
        Assert.Equal(0, Puffs(1f)); Assert.Equal(0, Puffs(0.91f));
        Assert.True(Puffs(0.5f) > Puffs(0.85f)); Assert.True(Puffs(0.85f) > 0);
        Assert.Equal(0, Puffs(0f));   // destroyed: the explosion takes over
        // A repair: the same pool empties by itself once the vents are shut.
        var smoke = new DamageDebrisParticles();
        ProbeDamageSmoke.Emit(smoke, 9, SimVec.Zero, 6f, 0.4f, 1f / 60f, random);
        ProbeDamageSmoke.Emit(smoke, 9, SimVec.Zero, 6f, 0.95f, 1f / 60f, random);
        smoke.Update(1f);
        Assert.Equal(0, smoke.ActiveCount);
    }

    // ── the looks ───────────────────────────────────────────────────────

    [Theory]
    [InlineData(ModelLightsLook.Real)]
    [InlineData(ModelLightsLook.Cinema)]
    public void A_look_keeps_native_s_rhythm(ModelLightsLook look)
    {
        float best = 0f, at = 0f, last = 0f;
        for (int i = 0; i <= 1250; i++)
        {
            float t = i / 1000f;
            var (light, flash) = ModelLamp.At(look, t, Native);
            if (light > best) (best, at) = (light, t);
            Assert.InRange(light, 0f, 1f);
            Assert.InRange(MathF.Abs(light - last), 0f, 0.05f);   // no step from one millisecond to the next
            // The glint only while native's own decal is lit, and it is never brighter than that.
            Assert.True(flash <= NavStrobeMath.Pulse(t, Native) + 0.13f);
            if (t is > 0.151f and < 1.25f) Assert.Equal(0f, flash);
            if (t is > 0.1f and < 1.25f) Assert.True(light <= last + 1e-4f);   // one flash a period, then only darker
            // Far away nothing is left of the afterglow.
            Assert.Equal(flash, ModelLamp.At(look, t, Native, ModelLamp.AfterglowAt(48f)).Light);
            last = light;
        }
        Assert.Equal(1f, best, 3); Assert.Equal(0.1f, at, 3);
        Assert.Equal(0f, ModelLamp.At(look, 1.1f, Native).Light);
        Assert.Equal(0f, ModelLamp.At(look, 0.05f, Native with { Phase = 0.2f }).Light);
    }

    [Fact]
    public void Lamps_come_up_softly_above_the_cutoff_and_share_the_hull()
    {
        float Alpha(float pixels) => Lights(ModelLightsLook.Real, [Light(0, 0, 0, alpha: 1f)], 7f * Projection.M11 * 960f / pixels).Lamps.Select(l => l.Alpha).DefaultIfEmpty(0f).Single();
        Assert.True(Alpha(33f) is > 0f and < 0.05f); Assert.InRange(Alpha(38f), 0.4f, 0.6f); Assert.Equal(1f, Alpha(60f), 3);
        var row = Enumerable.Range(0, 40).Select(i => Light(i * 0.1f, 0f, 0f)).Append(Light(50f, 0f, 0f)).ToArray();
        var shares = ModelLamp.Shares(row);
        Assert.Equal(1f, shares[40]); Assert.InRange(shares[20], 0.02f, 0.1f);
        Assert.Same(shares, ModelLamp.Shares(row));
        // On the screen a lamp near the camera stops growing.
        Assert.Equal(4f, ModelLampRenderer.ScreenUnit(4f, 95f), 1); Assert.True(ModelLampRenderer.ScreenUnit(5000f, 95f) < 95f);
    }

    [Fact]
    public void Queueing_lights_allocates_nothing()
    {
        var lights = Enumerable.Range(0, 60).Select(i => Light(i, 0, 0)).ToArray();
        var decals = new List<NavStrobeView>(1024); var lamps = new List<LampView>(1024);
        long Run()
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int frame = 0; frame < 200; frame++)
            {
                decals.Clear(); lamps.Clear();
                for (int look = 0; look < 3; look++)
                    NativeScene.AppendModelLights((ModelLightsLook)look, lights, new Vector3(0, 0, -40f), Matrix.Identity, 7f, 2f, Vector3.Zero, View, Projection, 1920f, 0.1f, 1f, decals, lamps);
            }
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Run(); Run();
        Assert.Equal(0, Run());
        Assert.Equal((60, 120), (decals.Count, lamps.Count));
    }

    // ── the setting ─────────────────────────────────────────────────────

    [Fact]
    public void Classic_is_the_default_and_every_unknown_value_falls_back_to_it()
    {
        Assert.Equal(["classic", "a", "b"], VisualFlags.Find(Key)!.Choices!);
        Assert.Equal(ModelLightsLook.Classic, ModelLamp.Of(null));
        Assert.Equal(ModelLightsLook.Classic, ModelLamp.Of(new VisualOptions()));
        foreach (string bad in new[] { "\"c\"", "7", "true", "null" })
        {
            var read = JsonSerializer.Deserialize<VisualOptions>($$"""{"{{Key}}":{{bad}},"viewRange":12000}""")!;
            Assert.Equal(ModelLightsLook.Classic, ModelLamp.Of(read));
            Assert.Equal(12000f, read.ViewRange);
        }
        var stored = JsonSerializer.Deserialize<VisualOptions>($$"""{"{{Key}}":"b"}""");
        Assert.Equal(ModelLightsLook.Cinema, ModelLamp.Of(VisualOptions.Resolve(stored, Key + "=c", out var warnings)));
        Assert.Single(warnings);
        Assert.Equal(ModelLightsLook.Real, ModelLamp.Of(VisualOptions.Resolve(stored, Key + "=a", out _)));
    }

    [Fact]
    public void A_profile_keeps_a_choice_and_never_writes_one_nobody_made()
    {
        string path = Path.Combine(Path.GetTempPath(), "nl1-" + Guid.NewGuid().ToString("N"), "player.json");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, """{"visuals":{"viewRange":12000}}""");
            var profile = IntroPreferences.Load(path);
            profile.Visuals!.SetToggle(VisualFlags.AlephGlimpseKey, false);
            profile.Save(path);
            Assert.DoesNotContain(Key, File.ReadAllText(path));
            foreach (int look in new[] { 2, 1, 0 })
            {
                profile = IntroPreferences.Load(path);
                profile.Visuals!.SetChoice(Key, look);
                profile.Save(path);
                Assert.Equal((ModelLightsLook)look, ModelLamp.Of(IntroPreferences.Load(path).Visuals));
                Assert.Contains($"\"{Key}\": \"{VisualFlags.Find(Key)!.Choices![look]}\"", File.ReadAllText(path));
            }
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, true); }
    }

    // ── the shader ──────────────────────────────────────────────────────

    private static readonly string Repo = FindRepo();

    private static string FindRepo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AllegianceCore.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("repo");
    }

    [Fact]
    public void The_committed_shader_belongs_to_its_source()
    {
        byte[] source = File.ReadAllBytes(Path.Combine(Repo, "src/Allegiance.ClientCore.Game/Shaders/ModelLamp.fx"));
        string content = Path.Combine(Repo, "src/Allegiance.ClientCore.MonoGame", ModelLampRenderer.ShaderPath);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(source)), File.ReadAllText(content.Replace(".ogl.mgfxo", ".fx.sha256")).Trim());
        string compiled = Encoding.Latin1.GetString(File.ReadAllBytes(content));
        foreach (string part in new[] { "LampReal", "LampCinema", "LampSimple", "Pool" }) Assert.Contains(part, compiled);
    }

    /// <summary>On a graphics device: a hull hides the lamps behind it, a lamp far away does not flicker as it moves by parts of a
    /// pixel, the light ends inside its quad, the Low form needs no depth, and a frame of 400 lamps allocates nothing.</summary>
    [Trait("Requires", "Gpu")]
    [SkippableFact]
    public async Task Both_looks_keep_the_rules_when_drawn()
    {
        string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        string tool = Path.Combine(Repo, "tools/nl1-lights-proof/bin", configuration, "net10.0/nl1-lights-proof.dll");
        Skip.IfNot(File.Exists(tool), "tools/build-tools.sh has not built nl1-lights-proof");
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            { WorkingDirectory = Repo, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(tool); start.ArgumentList.Add("check");
        start.Environment["SDL_VIDEODRIVER"] = "offscreen"; start.Environment["ALSOFT_DRIVERS"] = "null";
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(true); Assert.Fail("NL1 check timed out"); }
        string output = await stdout + await stderr;
        Require.GraphicsDevice(output);
        Assert.True(process.ExitCode == 0, output);
        Assert.Contains("NL1_CHECK_PASS", output);
    }
}
