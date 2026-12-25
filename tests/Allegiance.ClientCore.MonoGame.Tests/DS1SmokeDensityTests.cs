using System.Text;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Rendering;
using Allegiance.Core.Sim;
using Allegiance.TestInfra;
using Microsoft.Xna.Framework;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>DS1 — damage and missile smoke with the number of puffs native has at 60 pictures a second, at every frame rate
/// (<c>effect/thinggeo.cpp:704-716,763-775</c>).</summary>
public sealed class DS1SmokeDensityTests
{
    private const float Radius = 12f;
    private static readonly MissileExhaust OneRocket = new([new SimVec(0f, 0f, 2.7f)], 0.83f);

    private static SimVec Flying(float speed) => new(0f, 0f, -speed);

    private static TrailMissile Missile(short id, float speed, float distance = 0f, double age = double.PositiveInfinity, float ready = 0f, SimVec? at = null) =>
        new(id, at ?? SimVec.Zero, new SimVec(0f, 0f, -1f), Orientation.Identity, Flying(speed), OneRocket, age, ready, distance);

    // Native's own words: clamp(int(speed * dt), 1, 3) and clamp(int(2 * speed * dt / size), 1, 3) per picture, at dt = 1/60.
    [Theory]
    [InlineData(0f, 60f)] [InlineData(119f, 60f)] [InlineData(120f, 120f)] [InlineData(179f, 120f)] [InlineData(180f, 180f)] [InlineData(900f, 180f)]
    public void A_damage_vent_has_one_puff_a_picture_two_from_120_and_three_from_180(float speed, float perSecond) =>
        Assert.Equal(perSecond, NativeSmoke.DamagePerSecond(speed));

    [Theory]
    [InlineData(0f, 0.83f, 60f)] [InlineData(49f, 0.83f, 60f)] [InlineData(51f, 0.83f, 120f)] [InlineData(76f, 0.83f, 180f)] [InlineData(300f, 0.83f, 180f)]
    [InlineData(51f, 0.42f, 180f)]   // a smaller exhaust needs more to close the line
    public void A_missile_fills_the_way_it_flew_with_at_most_three_pairs_a_picture(float speed, float size, float perSecond) =>
        Assert.Equal(perSecond, NativeSmoke.ExhaustPerSecond(speed, size));

    [Theory]
    [InlineData(30f)] [InlineData(60f)] [InlineData(75f)] [InlineData(144f)] [InlineData(240f)]
    public void Every_frame_rate_shows_the_same_number(float fps)
    {
        foreach (var (speed, damagePuffs, missileParticles) in new[] { (30f, 21, 140), (130f, 42, 419), (200f, 63, 419) })
        {
            var damage = new DamageDebrisParticles(); var trail = new MissileTrailParticles(); var random = new RandomTrailSource(1);
            for (int i = 0; i < (int)(3f * fps); i++)
            {
                damage.Update(1f / fps); damage.Emit(SimVec.Zero, Flying(speed), Orientation.Identity, Radius, 1, 1, 1f / fps, random);
                trail.Update(1f / fps, [Missile(1, speed)], random);
            }
            Assert.InRange(damage.ActiveCount, damagePuffs - 1, damagePuffs + 1);
            Assert.InRange(trail.ActiveCount, missileParticles - 2, missileParticles + 2);
        }
    }

    [Theory]
    [InlineData(30f)] [InlineData(60f)] [InlineData(144f)]
    public void Births_are_even_and_none_is_lost_or_doubled_when_the_frame_time_jumps(float fps)
    {
        var random = new Random(5); double now = 0; var births = new List<double>();
        while (now < 4)
        {
            float dt = (0.4f + 1.2f * (float)random.NextDouble()) / fps; now += dt;
            int n = NativeSmoke.Births(now, dt, 60f, 0.37f, out float newest);
            for (int p = n - 1; p >= 0; p--) births.Add(now - newest - p / 60.0);
        }
        Assert.InRange(births.Count, 238, 242);
        for (int i = 1; i < births.Count; i++) Assert.Equal(1.0 / 60.0, births[i] - births[i - 1], 3);
    }

    [Fact]
    public void A_missile_lights_its_motor_after_its_ready_time()   // Igc/missileigc.cpp:104,363,416
    {
        var pool = new MissileTrailParticles(); var random = new RandomTrailSource(1);
        for (int i = 1; i <= 30; i++) pool.Update(1f / 60f, [Missile(1, 100f, age: i / 60.0, ready: 0.5f)], random);
        Assert.Equal(0, pool.ActiveCount);
        for (int i = 31; i <= 36; i++) pool.Update(1f / 60f, [Missile(1, 100f, age: i / 60.0, ready: 0.5f)], random);
        Assert.InRange(pool.ActiveCount, 2, 40);
    }

    [Fact]
    public void The_smoke_stays_behind_the_missile_so_one_that_comes_at_you_is_in_front_of_it()
    {
        var pool = new MissileTrailParticles(); var random = new RandomTrailSource(1); var at = SimVec.Zero;
        for (int i = 0; i < 180; i++) { at += Flying(150f) * (1f / 60f); pool.Update(1f / 60f, [Missile(1, 150f, at: at)], random); }
        var nozzle = at + OneRocket.Rockets[0];
        Assert.All(pool.Enumerate(), p => Assert.True(p.Position.Z > nozzle.Z - 0.25f, $"{p.Kind} {p.Position.Z - nozzle.Z:0.00} ahead of the nozzle"));
    }

    [Theory]
    [InlineData(30)] [InlineData(60)] [InlineData(144)]
    public void The_measured_velocity_of_an_accelerating_missile_is_steady_at_every_frame_rate(int fps)
    {
        // Updates every 50 ms, each seen at the next frame; 120 units a second and 60 more every second.
        var smoother = new MissileMotionSmoother(); var thrust = new SimVec(0f, 0f, -60f); double worst = 0;
        for (int i = 0; i < 2 * fps; i++)
        {
            double now = (i + 0.37) / fps, sent = Math.Floor(now / 0.05) * 0.05;
            smoother.BeginFrame(now);
            smoother.Observe(1, new SimVec(0f, 0f, (float)-(120 * sent + 30 * sent * sent)));
            if (now > 0.5) worst = Math.Max(worst, Math.Abs(-smoother.Velocity(1, thrust).Z - (120 + 60 * now)) / (120 + 60 * now));
            smoother.EndFrame();
        }
        Assert.True(worst < 0.06, $"{worst:P1} off");
    }

    [Fact]
    public void A_missile_without_a_rocket_frame_has_no_smoke()
    {
        var pool = new MissileTrailParticles();
        for (int i = 0; i < 60; i++) pool.Update(1f / 60f, [Missile(1, 150f) with { Exhaust = MissileExhaust.None }], new RandomTrailSource(1));
        Assert.Equal(0, pool.ActiveCount);
    }

    [Fact]
    public void A_full_pool_keeps_the_near_ships_whole_and_some_smoke_for_all()
    {
        const int Ships = 200, Vents = 5;
        var pool = new DamageDebrisParticles(); var random = new RandomTrailSource(1);
        for (int i = 0; i < 120; i++)
        {
            pool.Update(1f / 60f);
            for (int s = 0; s < Ships; s++)
                pool.Emit(new SimVec(s * 1000f, 0f, 0f), SimVec.Zero, Orientation.Identity, Radius, (short)s, Vents, 1f / 60f, random, distance: s * 1000f);
            Assert.True(pool.ActiveCount <= pool.Capacity);
        }
        Assert.InRange(pool.ActiveCount, pool.Capacity * 0.85f, pool.Capacity * 0.97f);
        var each = new int[Ships];
        foreach (var p in pool.Enumerate()) each[(int)MathF.Round(p.Position.X / 1000f)]++;
        Assert.All(each[..15], n => Assert.InRange(n, 21 * Vents - 6, 21 * Vents + 6));
        Assert.All(each, n => Assert.True(n >= 2, $"a ship with {n} puffs"));
        Assert.True(each[^1] < 21);
    }

    [Fact]
    public void Nobody_is_thinned_as_long_as_all_fit_and_the_missile_pool_has_the_same_rule()
    {
        var pool = new MissileTrailParticles(); var random = new RandomTrailSource(1); var missiles = new List<TrailMissile>();
        for (short m = 0; m < 10; m++) missiles.Add(Missile(m, 150f, m * 1000f, at: new SimVec(m * 1000f, 0f, 0f)));
        for (int i = 0; i < 200; i++) pool.Update(1f / 60f, missiles, random);
        Assert.InRange(pool.ActiveCount, 4170, 4210);
        for (short m = 10; m < 60; m++) missiles.Add(Missile(m, 150f, m * 1000f, at: new SimVec(m * 1000f, 0f, 0f)));
        for (int i = 0; i < 200; i++) pool.Update(1f / 60f, missiles, random);
        var each = new int[60];
        foreach (var p in pool.Enumerate()) each[(int)MathF.Round(p.Position.X / 1000f)]++;
        Assert.All(each[..9], n => Assert.InRange(n, 410, 425));
        Assert.All(each, n => Assert.True(n >= 10));
    }

    [Fact]
    public void Nothing_is_allocated_once_the_battle_runs()
    {
        var damage = new DamageDebrisParticles(); var trail = new MissileTrailParticles(); var random = new RandomTrailSource(1);
        var damageViews = new List<DamageDebrisView>(); var trailViews = new List<TrailParticleView>(); var missiles = new List<TrailMissile>();
        for (short m = 0; m < 100; m++) missiles.Add(Missile(m, 150f, m * 20f));
        var puffs = new List<EnhancedSmokeField.Puff>(); var bins = new ParticleTextureBins<string>(); var budget = new ParticleDensityBudget(EnhancedSmokeField.MaxSmokeOnScreen);
        var upright = Orientation.Identity;   // each call makes one
        string[] frames = [.. Enumerable.Range(0, VfxAssets.SmokeGridFrames).Select(i => "frame " + i)];
        void Frame()
        {
            damage.Update(1f / 60f);
            for (short s = 0; s < 200; s++) damage.Emit(new SimVec(s, 0f, 0f), Flying(110f), upright, Radius, s, 5, 1f / 60f, random, distance: s * 10f);
            damage.CopyTo(damageViews);
            trail.Update(1f / 60f, missiles, random); trail.CopyTo(trailViews);
            puffs.Clear();
            foreach (var p in trailViews) if (p.Kind == TrailParticleKind.Smoke) puffs.Add(EnhancedSmokeSizing.NativePuff(new Vector3(p.Position.X, p.Position.Y, p.Position.Z), p.Size, p.RemainingFrac, p.Seed));
            EnhancedSmokeField.Gather(puffs, new Vector3(0f, 0f, 60f), Matrix.Identity, null, ParticleNearFade.Off, default, default, frames, budget, bins);
            bins.Clear();
        }
        for (int i = 0; i < 300; i++) Frame();
        // The bins grow to the largest number one texture ever had, which wanders a little: some frames may add to them.
        int clean = 0;
        for (int i = 0; i < 60; i++) { long before = GC.GetAllocatedBytesForCurrentThread(); Frame(); if (GC.GetAllocatedBytesForCurrentThread() == before) clean++; }
        Assert.InRange(clean, 55, 60);
    }

    /// <summary><c>m_fSize</c> is half a decal's side (<c>engine/context.cpp:211-224</c>), 0.75 to 3 times (<c>effect/particlegeo.cpp:51-54</c>).</summary>
    [Fact]
    public void The_enhanced_puff_has_natives_size_and_keeps_its_look_for_life()
    {
        var young = EnhancedSmokeSizing.NativePuff(Vector3.Zero, 2f, 1f, 7); var old = EnhancedSmokeSizing.NativePuff(Vector3.One, 2f, 0f, 7);
        Assert.Equal(1.5f, young.Half, 4); Assert.Equal(6f, old.Half, 4);
        Assert.Equal(0.5f, young.OverOwnShip);   // P561 took all smoke away before the own ship
        Assert.Equal(young.Seed, old.Seed); Assert.Equal(young.Angle, old.Angle);
        Assert.InRange(NativeSmoke.Angle(7), 0f, MathF.Tau);
    }

    [Trait("Requires", "Artwork")]
    [SkippableFact]
    public void Every_missile_of_the_core_smokes_from_its_own_rocket_frames_and_five_have_none()
    {
        Require.Artwork();
        string art = ExternalPaths.Resolve(ExternalResourceKind.Artwork)!;
        var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, "PCore001.igc")));
        var assets = new DirectoryAssetSource(art);
        var without = new List<string>(); int with = 0;
        foreach (var (_, type) in core.MissileTypes)
        {
            string stem = type.ModelName.Trim(); var mdl = MdlFile.Parse(File.ReadAllBytes(Path.Combine(art, stem + ".mdl")));
            var exhaust = MissileExhaust.Read(mdl, assets, stem);
            Assert.DoesNotContain(mdl.Frames, f => f.Name.Contains("smoke", StringComparison.OrdinalIgnoreCase));
            if (exhaust.Rockets.Count == 0) { without.Add(stem); continue; }
            with++;
            Assert.Equal(mdl.Frames.Count(f => f.Name.Contains("rocket")), exhaust.Rockets.Count);
            Assert.InRange(exhaust.Size, 0.4f, 1.25f);   // Igc/missileigc.cpp:53
        }
        Assert.Equal(51, with);
        Assert.Equal(["artifact", "artifact", "artifact", "artifact", "mis404"], without.Order());
    }
}
