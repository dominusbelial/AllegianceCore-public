using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>BP1 — the booster exhaust behind <c>visuals.booster.look</c>: the setting and its row, native's emitters and counts, the
/// ports of looks A and B, and their memory of each ship. What A and B draw is measured by <c>bp1-booster-proof check</c>, which the
/// last test runs. That <c>standard</c> gives the pixels of the build before was compared with <c>bp1-booster-proof ... still=on</c>;
/// here its pool and renderer are shown to run alone. No test touches a player profile.</summary>
public sealed class BP1BoosterLookTests
{
    private static readonly string Repo = FindRepo();
    private static string FindRepo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AllegianceCore.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("repository root");
    }

    private sealed class Fixed : ITrailRandom
    {
        public float T = 0.5f;
        public float Range(float min, float max) => min + T * (max - min);
        public SimVec Direction() => new(1f, 0f, 0f);
    }

    private static MdlFrame Frame(string name, float x, float y, float z) => new() { Name = name, Position = [x, y, z], Forward = [0f, 0f, -1f], Up = [0f, 1f, 0f] };

    // Native's forward is -z of the matrix, so a model's nose (+z) points along the ship's forward.
    private static EngineTrailShip Ship(short id = 1, float speed = 100f, float power = 1f, float x = 0f, float radius = 7f)
    {
        var o = new Orientation(); o.Set(new SimVec(0f, 0f, 1f), new SimVec(0f, 1f, 0f));
        return new(id, new SimVec(x, 0f, 0f), new SimVec(0f, 0f, speed), o, radius, power);
    }

    // ── the setting ─────────────────────────────────────────────────────

    [Fact]
    public void Standard_is_the_default_and_every_unknown_value_falls_back_to_it()
    {
        Assert.Equal(BoosterLook.Standard, BoosterShape.Of(null));
        var options = new VisualOptions();
        Assert.Equal(BoosterLook.Standard, BoosterShape.Of(options));
        foreach (int index in new[] { -1, 4, 99 })
        {
            options.SetChoice(VisualFlags.BoosterLookKey, 2);
            Assert.Equal(BoosterLook.Jet, BoosterShape.Of(options));
            options.SetChoice(VisualFlags.BoosterLookKey, index);
            Assert.Equal(BoosterLook.Standard, BoosterShape.Of(options));
        }
        foreach (string bad in new[] { "\"plasma\"", "7", "true", "null" })
            Assert.Equal(BoosterLook.Standard, BoosterShape.Of(JsonSerializer.Deserialize<VisualOptions>($$"""{"booster.look":{{bad}}}""")));
        var stored = JsonSerializer.Deserialize<VisualOptions>("""{"booster.look":"b"}""");
        Assert.Equal(BoosterLook.Blaze, BoosterShape.Of(VisualOptions.Resolve(stored, "booster.look=nonsense", out var warnings)));
        Assert.Single(warnings);
        Assert.Equal(Enum.GetValues<BoosterLook>().Length, VisualFlags.Find(VisualFlags.BoosterLookKey)!.Choices!.Length);
    }

    [Theory]
    [InlineData("standard", BoosterLook.Standard)]
    [InlineData("classic", BoosterLook.Classic)]
    [InlineData("a", BoosterLook.Jet)]
    [InlineData("B", BoosterLook.Blaze)]
    public void A_look_is_chosen_by_name_and_survives_the_profile(string name, BoosterLook look)
    {
        var chosen = VisualOptions.Resolve(null, "booster.look=" + name, out var warnings);
        Assert.Empty(warnings);
        Assert.Equal(look, BoosterShape.Of(chosen));
        var profile = JsonSerializer.Deserialize<VisualOptions>($$"""{"booster.look":"{{name}}"}""")!;
        Assert.Equal(look, BoosterShape.Of(JsonSerializer.Deserialize<VisualOptions>(JsonSerializer.Serialize(profile))));
        // A choice nobody made is not written.
        Assert.DoesNotContain("booster.look", JsonSerializer.Serialize(new VisualOptions()));
    }

    [Fact]
    public void The_options_page_shows_the_row_and_says_that_classic_leaves_ships_out()
    {
        var options = new VisualOptions();
        var state = new OptionsMenuModel.OptionsState(true, true, false, false, true, .1f, Visuals: options);
        var menu = new OptionsMenuModel();
        menu.Row0 = menu.Rows(state).ToList().FindIndex(r => r.Command == OptionsMenuModel.OptionsCommand.OpenVisualsMenu);
        menu.Activate(state);
        string[] names = ["standard", "classic", "a", "b"];
        for (int i = 0; i < names.Length; i++)
        {
            options.SetChoice(VisualFlags.BoosterLookKey, i);
            Assert.Contains(menu.Rows(state), r => r.Label.StartsWith("Booster exhaust: " + names[i] + " - ") && r.Label.Contains("none on some ships"));
        }
    }

    // ── classic: native's emitters ──────────────────────────────────────

    [Theory]
    [InlineData("rocket1", ExhaustFrameKind.Rocket)]
    [InlineData("smoke01", ExhaustFrameKind.Smoke)]
    [InlineData("smokerocket", ExhaustFrameKind.Rocket)]   // "rocket" is asked first (thinggeo.cpp:786-796)
    [InlineData("thrust01", ExhaustFrameKind.None)]
    [InlineData("Smoke01", ExhaustFrameKind.None)]         // ZString::Find is case-sensitive
    [InlineData("SS_strobe", ExhaustFrameKind.None)]
    public void The_frame_name_decides_the_emitter(string name, ExhaustFrameKind kind)
    {
        Assert.Equal(kind, ShipExhaust.KindOf(name));
        var pool = new BoosterClassicParticles();
        pool.Emit(Ship(speed: 1f), [Frame(name, 1f, 2f, -3f)], 2f, 1f / 60f, new Fixed());
        var kinds = pool.Particles.ToArray().Select(p => p.Kind).ToArray();
        Assert.Equal(kind switch
        {
            ExhaustFrameKind.Rocket => [BoosterClassicParticles.Kind.Fire, BoosterClassicParticles.Kind.Smoke],
            ExhaustFrameKind.Smoke => [BoosterClassicParticles.Kind.Booster],
            _ => Array.Empty<BoosterClassicParticles.Kind>(),
        }, kinds);
    }

    [Fact]
    public void A_booster_particle_has_natives_place_speed_size_and_life()
    {
        var pool = new BoosterClassicParticles();
        const float Dt = 0.02f;
        // 100 units a second for 0.02 s is 2 units: int(2 * 2 / 4) = 1 particle (thinggeo.cpp:770).
        pool.Emit(Ship(), [Frame("smoke01", 1f, 2f, -3f)], 2f, Dt, new Fixed());
        var p = Assert.Single(pool.Particles.ToArray());
        var offset = NativeFrameAnchors.WorldOffset(new SimVec(1f, 2f, -3f), 2f, Ship().Orientation);
        // The place of the last picture + the frame + 0.4 of variance + half a frame's way at 13.5 x 4 units a second, backwards.
        Assert.Equal(offset.X + 0.4f, p.Position.X, 3);
        Assert.Equal(offset.Y, p.Position.Y, 3);
        Assert.Equal(-100f * Dt + offset.Z - 13.5f * 4f * Dt * 0.5f, p.Position.Z, 3);
        Assert.Equal(100f - 13.5f * 4f, p.Velocity.Z, 3);
        Assert.Equal((4f, 2f), (p.Size, p.Duration));
        // The spread reaches the size itself along every axis.
        var wide = new BoosterClassicParticles();
        wide.Emit(Ship(), [Frame("smoke01", 0f, 0f, 0f)], 1f, Dt, new Fixed { T = 1f });
        Assert.Equal(4.5f, wide.Particles[0].Velocity.X, 3);
        Assert.Equal(100f - 15f * 4.5f + 4.5f, wide.Particles[0].Velocity.Z, 3);
        pool.Update(2f); Assert.Equal(1, pool.ActiveCount);      // drawn up to and including two seconds
        pool.Update(0.001f); Assert.Equal(0, pool.ActiveCount);
    }

    [Theory]
    [InlineData(0f, 1f / 60f, 1f, 1)]      // a ship that stands still still smokes
    [InlineData(100f, 1f / 60f, 1f, 1)]    // 1.7 units
    [InlineData(300f, 1f / 60f, 1f, 2)]    // 5 units: int(2.5)
    [InlineData(100f, 1f / 15f, 1f, 3)]    // 6.7 units: int(3.3)
    [InlineData(300f, 1f / 10f, 1f, 3)]    // 30 units: 15, but SmokeEffects loads as 3
    [InlineData(100f, 1f / 60f, 0.25f, 3)] // little power: more, smaller steps
    public void The_count_follows_speed_and_frame_time_up_to_three(float speed, float dt, float power, int expected)
    {
        Assert.Equal(expected, BoosterClassicParticles.PerFrame(speed, dt, power));
        var pool = new BoosterClassicParticles();
        pool.Emit(Ship(speed: speed, power: power), [Frame("smoke01", 0f, 0f, 0f), Frame("smoke02", 1f, 0f, 0f)], 1f, dt, new Fixed());
        Assert.Equal(expected * 2, pool.ActiveCount);
    }

    [Fact]
    public void Without_a_frame_or_power_native_shows_nothing_and_a_full_buffer_drops_the_oldest()
    {
        var pool = new BoosterClassicParticles(); var random = new Fixed();
        pool.Emit(Ship(), null, 1f, 0.1f, random);
        pool.Emit(Ship(), [Frame("thrust01", 0f, 0f, 0f)], 1f, 0.1f, random);
        pool.Emit(Ship(power: 0f), [Frame("smoke01", 0f, 0f, 0f)], 1f, 0.1f, random);
        pool.Emit(Ship(), [Frame("smoke01", 0f, 0f, 0f)], 1f, 0f, random);
        Assert.Equal(0, pool.ActiveCount);
        Assert.Equal(768, BoosterClassicParticles.Capacity);   // 256 x 3 (particlegeo.cpp:266,314)
        for (int i = 0; i < 768 + 5; i++) pool.Emit(Ship(speed: 0f, x: i), [Frame("smoke01", 0f, 0f, 0f)], 1f, 0.01f, random);
        Assert.Equal(768, pool.ActiveCount);
        Assert.Equal(5.4f, pool.Particles.ToArray().Min(p => p.Position.X), 2);   // ships 0 to 4 have gone
        pool.Reset(); Assert.Equal(0, pool.ActiveCount);
    }

    [Fact]
    public void The_booster_curves_are_natives()
    {
        // particlegeo.cpp:172-196: bright orange for a tenth of the life, then the smoke's grey, fading out; from 1 to 2 times the size.
        Assert.Equal((1f, 0.75f, 0.25f, 0.25f), NativeParticleCurves.BoosterColor(0f));
        var (r, g, b, a) = NativeParticleCurves.BoosterColor(0.55f);
        Assert.Equal((0.125f, 0.1f, 0.125f, 0.125f), (MathF.Round(r, 4), MathF.Round(g, 4), MathF.Round(b, 4), MathF.Round(a, 4)));
        Assert.Equal(0f, NativeParticleCurves.BoosterColor(1f).A, 5);
        Assert.Equal(1f, NativeParticleCurves.BoosterSizeScale(0f), 4);
        Assert.Equal(2f, NativeParticleCurves.BoosterSizeScale(1f), 4);
    }

    // ── A and B: the ports ──────────────────────────────────────────────

    private static readonly MdlMesh[] NoMesh = [];

    [Fact]
    public void Ports_of_hulls_with_no_one_two_and_four_nozzles()
    {
        Assert.Empty(ShipExhaust.Measure(NoMesh, [Frame("strobe", 0f, 0f, 0f)]));   // today's point is used then
        var one = Assert.Single(ShipExhaust.Measure(NoMesh, [Frame("thrust01", 0f, 0f, -4f), Frame("smoke01", 0f, 0f, -4f)]));
        Assert.True(one.Flame && one.Smoke);
        // Only "thrust" frames: the smoke leaves the nozzles.
        var two = ShipExhaust.Measure(NoMesh, [Frame("thrust01", -1f, 0f, -4f), Frame("thrust02", 1f, 0f, -4f)]);
        Assert.Equal(2, two.Count); Assert.All(two, p => Assert.True(p.Flame && p.Smoke));
        // Only "smoke" frames: they burn too, so no ship loses its booster.
        Assert.All(ShipExhaust.Measure(NoMesh, [Frame("smoke01", -1f, 0f, -4f), Frame("smoke02", 1f, 0f, -4f)]), p => Assert.True(p.Flame && p.Smoke));
        // Four nozzles around one smoke frame, as on the Ga'Taraan Adv Fighter: four flames, one stream of smoke.
        var four = ShipExhaust.Measure(NoMesh, [Frame("thrust01", -1.2f, 0.7f, -4f), Frame("thrust02", 1.2f, 0.7f, -4f), Frame("thrust03", -1.2f, -0.7f, -4f), Frame("thrust04", 1.2f, -0.7f, -4f), Frame("smoke01", 0f, 0f, -4f)]);
        Assert.Equal(4, four.Count(p => p.Flame)); Assert.Equal(1, four.Count(p => p.Smoke));
        Assert.DoesNotContain(four, p => p.Flame && p.Smoke);
        // Many smoke frames are joined, and no flame gets lost.
        var many = ShipExhaust.Measure(NoMesh, Enumerable.Range(0, 7).Select(i => Frame("smoke0" + i, i * 1.5f, 0f, -4f)).ToArray());
        Assert.Equal(7, many.Count(p => p.Flame)); Assert.Equal(ShipExhaust.MaxSmokePorts, many.Count(p => p.Smoke));
        // Two frames on one engine burn once.
        Assert.Single(ShipExhaust.Measure(NoMesh, [Frame("thrust01", 0f, 0f, -4f), Frame("thrust02", 0.01f, 0f, -4f)]));
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Every_hull_of_the_core_has_what_the_report_says()
    {
        Require.Artwork();
        string art = ExternalPaths.Resolve(ExternalResourceKind.Artwork);
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, "PCore001.igc")));
        int rocket = 0, smoke = 0, thrust = 0, none = 0;
        foreach (string stem in core.HullTypes.Values.Select(h => h.ModelName.Trim().ToLowerInvariant()).Distinct())
        {
            var mdl = MdlFile.Parse(File.ReadAllBytes(Path.Combine(art, stem + ".mdl")));
            var kinds = mdl.Frames.Select(f => ShipExhaust.KindOf(f.Name)).ToArray();
            var ports = ShipExhaust.Measure(mdl.Meshes, mdl.Frames);
            if (kinds.Contains(ExhaustFrameKind.Rocket)) rocket++;
            else if (kinds.Contains(ExhaustFrameKind.Smoke)) smoke++;
            else if (ports.Count > 0) thrust++;
            else none++;
            if (ports.Count > 0) Assert.True(ports.Any(p => p.Flame) && ports.Count(p => p.Smoke) is >= 1 and <= 3, stem);
        }
        Assert.Equal((0, 121, 38, 20), (rocket, smoke, thrust, none));
        var own = MdlFile.Parse(File.ReadAllBytes(Path.Combine(art, "wc_gtadv.mdl")));
        var four = ShipExhaust.Measure(own.Meshes, own.Frames);
        Assert.Equal((4, 1), (four.Count(p => p.Flame), four.Count(p => p.Smoke)));
    }

    // ── A and B: what each ship leaves behind ───────────────────────────

    private static BoostingShip Boosting(short id, Vector3 at, Vector3 velocity, float power = 1f)
        => new(id, at, velocity, Vector3.UnitX, Vector3.UnitY, -Vector3.UnitZ, 7f, power, 1f, null, false);

    [Theory]
    [InlineData(15f)]
    [InlineData(60f)]
    [InlineData(144f)]
    public void Puffs_leave_on_one_beat_whatever_the_frame_rate(float fps)
    {
        var plumes = new BoosterPlumes(); var speed = new Vector3(0f, 0f, 320f);
        for (int i = 0; i <= 3 * fps; i++)
        {
            plumes.Begin(BoosterLook.Jet, 1f / fps);
            plumes.Add(Boosting(1, speed * (i / fps), speed), Vector3.Zero);
            plumes.End(Vector3.Zero);
        }
        var trail = plumes.Trails[0];
        Assert.InRange(trail.Count, BoosterPlumes.Puffs - 1, BoosterPlumes.Puffs + 1);
        float beat = BoosterShape.SmokeSeconds(BoosterLook.Jet) / BoosterPlumes.Puffs, now = plumes.Now;
        for (int i = 1; i < trail.Count; i++)
        {
            Assert.Equal(beat, trail[i].Born - trail[i - 1].Born, 3);
            // Each one was at the ship's place at its own time, not at that of the picture.
            Assert.Equal(320f * (trail[i].Born - now), trail[i].Position.Z - trail.Ship.Position.Z, 0);
        }
    }

    [Fact]
    public void When_all_places_are_taken_a_nearer_ship_takes_the_farthest_ones_and_every_ship_keeps_its_flame()
    {
        var plumes = new BoosterPlumes();
        void Frame(bool late)
        {
            plumes.Begin(BoosterLook.Blaze, 1f / 60f);
            for (short i = 0; i < 200; i++) plumes.Add(Boosting(i, new Vector3(0f, 0f, 100f + i * 10f), default), Vector3.Zero);
            if (late) { plumes.Add(Boosting(500, new Vector3(0f, 0f, 50f), default), Vector3.Zero); plumes.Add(Boosting(501, new Vector3(0f, 0f, 9000f), default), Vector3.Zero); }
            plumes.End(Vector3.Zero);
        }
        Frame(false);
        Assert.Equal(BoosterPlumes.MaxShips, plumes.TrailCount); Assert.Equal(200, plumes.Ships.Count);
        Frame(true);
        var ids = plumes.Trails.ToArray().Select(t => t.Id).ToHashSet();
        Assert.Contains((short)500, ids); Assert.DoesNotContain((short)501, ids); Assert.DoesNotContain((short)127, ids); Assert.Contains((short)0, ids);
        Assert.Equal(202, plumes.Ships.Count);
        Assert.Equal(99f, plumes.SecondsLit(501));   // without a place there is no kick, only the steady flame
    }

    [Fact]
    public void A_ship_that_lets_go_or_jumps_or_goes_into_the_cockpit()
    {
        var plumes = new BoosterPlumes(); var speed = new Vector3(0f, 0f, 100f);
        void Step(Vector3? at) { plumes.Begin(BoosterLook.Blaze, 0.05f); if (at is { } p) plumes.Add(Boosting(1, p, speed), Vector3.Zero); plumes.End(Vector3.Zero); }
        for (int i = 0; i < 20; i++) Step(speed * (i * 0.05f));
        int full = plumes.Trails[0].Count;
        Assert.True(full > 15);
        Step(null);
        Assert.Empty(plumes.Ships); Assert.True(plumes.Trails[0].Count > 15);   // the smoke lives on
        Step(speed * 1.05f + new Vector3(5000f, 0f, 0f));
        Assert.InRange(plumes.Trails[0].Count, 1, 2);                             // no line across the sector
        plumes.Drop(1); Assert.Equal(0, plumes.TrailCount);
        Step(speed); for (int i = 0; i < 40; i++) Step(null);
        Assert.Equal(0, plumes.TrailCount);
        plumes.Begin(BoosterLook.Jet, 0.05f); plumes.Add(Boosting(2, default, default, power: 0f), Vector3.Zero);
        Assert.Empty(plumes.Ships);                                               // no thrust power, no exhaust
    }

    [Fact]
    public void A_new_sector_forgets_all_exhaust()
    {
        var pools = new FlightEffectPools();
        pools.BeginView(1, 1);
        pools.BoosterClassic.Emit(Ship(), [Frame("smoke01", 0f, 0f, 0f)], 1f, 0.1f, new Fixed());
        pools.BoosterPlumes.Begin(BoosterLook.Jet, 0.1f); pools.BoosterPlumes.Add(Boosting(1, default, default), Vector3.Zero);
        pools.BeginView(1, 2);
        Assert.Equal((0, 0), (pools.BoosterClassic.ActiveCount, pools.BoosterPlumes.TrailCount));
    }

    [Fact]
    public void The_numbers_have_no_steps_and_fit_small_and_large_ships()
    {
        foreach (var look in new[] { BoosterLook.Jet, BoosterLook.Blaze })
        {
            for (float p = 0f; p < 1f; p += 0.01f)
            {
                Assert.InRange(BoosterShape.Light(p + 0.01f) - BoosterShape.Light(p), 0f, 0.03f);
                Assert.InRange(BoosterShape.Kick(p * 0.7f) - BoosterShape.Kick(p * 0.7f + 0.007f), 0f, 0.07f);
                Assert.True(BoosterShape.PuffRadius(look, p + 0.01f, 0.5f, 7f) >= BoosterShape.PuffRadius(look, p, 0.5f, 7f));
            }
            Assert.Equal(0f, BoosterShape.PuffDensity(look, 1f, 5f)); Assert.Equal(0f, BoosterShape.PuffDensity(look, 0f, 0f));
            // One to two and a half radii of a fighter, and never longer than a capital ship.
            Assert.InRange(BoosterShape.FlameLength(look, BoosterShape.FlameRadius(0.35f, 7f), 7f) / 7f, 1f, 2.5f);
            Assert.InRange(BoosterShape.FlameLength(look, BoosterShape.FlameRadius(5f, 150f), 150f) / 150f, 0.4f, 1.6f);
        }
        Assert.Equal((0f, 1f), (BoosterShape.Light(0f), BoosterShape.Light(1f)));
        Assert.Equal((1f, 0f), (BoosterShape.Kick(0f), BoosterShape.Kick(0.6f)));
    }

    [Fact]
    public void A_frame_of_200_ships_allocates_nothing()
    {
        var plumes = new BoosterPlumes(); var classic = new BoosterClassicParticles(); var random = new RandomTrailSource(1);
        var decals = new List<ParticleBillboard>(BoosterClassicParticles.Capacity); MdlFrame[] frames = [Frame("smoke01", 0f, 0f, 0f)];
        var ship = Ship(); long bytes = -1;
        for (int frame = 0; frame < 200; frame++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            plumes.Begin(BoosterLook.Blaze, 1f / 60f); classic.Update(1f / 60f);
            for (short i = 0; i < 200; i++) { plumes.Add(Boosting(i, new Vector3(i, 0f, frame), Vector3.UnitZ * 60f), Vector3.Zero); classic.Emit(ship, frames, 1f, 1f / 60f, random); }
            plumes.End(Vector3.Zero); classic.Gather(BoosterClassicParticles.Kind.Booster, Vector3.Zero, decals);
            bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Assert.Equal(0, bytes);
    }

    // ── the shader file, the wiring and the drawn result ────────────────

    [Fact]
    public void The_committed_shader_belongs_to_its_source()
    {
        byte[] source = File.ReadAllBytes(Path.Combine(Repo, "src/Allegiance.ClientCore.Game/Shaders/BoosterPlume.fx"));
        string content = Path.Combine(Repo, "src/Allegiance.ClientCore.MonoGame", BoosterPlumeRenderer.ShaderPath);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(source)), File.ReadAllText(content.Replace(".ogl.mgfxo", ".fx.sha256")).Trim());
        string compiled = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(content));
        foreach (string part in new[] { "FlamePlain", "FlameJet", "FlameBlaze", "PuffPlain", "Puff" }) Assert.Contains(part, compiled);
    }

    [Fact]
    public void Standard_leaves_before_anything_new_runs()
    {
        string source = File.ReadAllText(Path.Combine(Repo, "src/Allegiance.ClientCore.Game/Game1.BoosterLook.cs"));
        int body = source.IndexOf("private bool DrawBoosterLook(", StringComparison.Ordinal);
        int leave = source.IndexOf("if (look == BoosterLook.Standard) return false;", body, StringComparison.Ordinal);
        Assert.InRange(source.IndexOf("_engineTrail.Reset", body, StringComparison.Ordinal), leave, int.MaxValue);
        Assert.DoesNotContain("SetValue", source[body..leave]);
        string scene = File.ReadAllText(Path.Combine(Repo, "src/Allegiance.ClientCore.Game/Game1.Rendering.cs"));
        Assert.Contains("if (!DrawBoosterLook(cameraEye, view, proj, (float)dt, me))", scene);
    }

    /// <summary>On a graphics device, both looks and the Low form: light only behind the nozzle and with soft edges, nothing through a
    /// hull, no step in the light at any distance, no gaps in the smoke at 320 units a second and 15 pictures a second, the right
    /// bend in a turn, and no allocations with 200 ships in three draw calls.</summary>
    [Trait("Requires", "Gpu")]
    [SkippableFact]
    public async Task Both_looks_keep_the_rules_when_drawn()
    {
        string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        string tool = Path.Combine(Repo, "tools/bp1-booster-proof/bin", configuration, "net10.0/bp1-booster-proof.dll");
        Skip.IfNot(File.Exists(tool), "tools/build-tools.sh has not built bp1-booster-proof");
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            { WorkingDirectory = Repo, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(tool); start.ArgumentList.Add("check");
        start.Environment["SDL_VIDEODRIVER"] = "offscreen"; start.Environment["ALSOFT_DRIVERS"] = "null";
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(true); Assert.Fail("BP1 check timed out"); }
        string output = await stdout + await stderr;
        Require.GraphicsDevice(output);
        Assert.True(process.ExitCode == 0, output);
        Assert.Contains("BP1_CHECK_PASS", output);
    }
}
