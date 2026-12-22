using System;
using System.Collections.Generic;
using Allegiance.ClientCore.State;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using AxisQuad = Allegiance.ClientCore.MonoGame.Rendering.ParticleBillboardBatcher.AxisQuad;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>What one explosion category throws out at High detail.
/// <paramref name="Radius"/> is the ejecta length scale in world units: the native
/// fireball radius, except where that radius is a poor scale (the missile's native
/// "ignore the scale" radius of 1, trekigc.cpp:115-119, and the small station).</summary>
public readonly record struct EjectaPlan(float Radius, int Sparks, int Smoke, int Debris, int Burning)
{
    /// <summary>Missiles and mines throw sparks only. A probe shares the fighter's
    /// category (<c>c_etProbe = c_etSmallShip = 3</c>, igc.h:40-41); this server
    /// broadcasts no probe explosion, so nothing needs telling them apart.</summary>
    public static EjectaPlan For(int type) => type switch
    {
        ExplosionType.Missile => new(5f, 16, 0, 0, 0),
        ExplosionType.Mine => new(25f, 36, 0, 0, 0),
        ExplosionType.SmallShip => new(35f, 110, 36, 18, 4),
        ExplosionType.Asteroid => new(150f, 40, 40, 36, 0),
        ExplosionType.BigShip => new(165f, 170, 54, 30, 7),
        ExplosionType.SmallStation => new(180f, 210, 64, 38, 9),
        ExplosionType.LargeStation => new(350f, 260, 78, 50, 12),
        _ => default,
    };
}

/// <summary>
/// FX1 — the sparks, smoke and debris an explosion throws outward on the Volumetric
/// tier. A presentation addition behind <c>visuals.explosions.ejecta</c>: native draws
/// only fireball decals and the shock ring (effect/explosion.cpp:149-202) and stops
/// the damage smoke on death (Igc/shipIGC.cpp:1308-1316).
/// <para>Only the bursts are stored. Every particle is a closed-form function of the
/// burst's seed, its index and the blast's age, so a frame looks the same at any frame
/// rate and in any replay. Bursts outlive the <see cref="ExplosionEntity"/> that spawned
/// them, because the smoke lasts longer than the fireball.</para>
/// </summary>
public sealed class ExplosionEjecta
{
    /// <summary>Hard per-frame caps at High detail; Medium and Low scale them down. Smoke
    /// stays inside the shared field's <see cref="EnhancedSmokeField.MaxSmokeOnScreen"/>.</summary>
    public const int MaxSparks = 1200, MaxSmoke = 300, MaxDebris = 400;

    public const float SparkDrag = 1.9f, SmokeDrag = 1.5f, DebrisDrag = 0.45f;
    private const float SparkBirthWindow = 0.35f, SparkMaxLife = 1.5f;
    private const float SmokeBirthWindow = 0.35f, SmokeMinLife = 3.5f, SmokeMaxLife = 6f;
    private const float DebrisMinLife = 2f, DebrisMaxLife = 4f;
    /// <summary>Embers and smoke puffs strung out behind one burning chunk.</summary>
    private const int TrailEmbers = 7, TrailPuffs = 4;
    private const float EmberSpacing = 0.05f, PuffSpacing = 0.16f, PuffLife = 1.1f;
    private const float LongestLife = SmokeBirthWindow + SmokeMaxLife;
    private const int SmokeJets = 6;

    private sealed class Burst
    {
        public required ExplosionEntity Source;
        public required EjectaPlan Plan;
        public uint Seed;
        // This frame's view of the burst.
        public Vector3 CentreEye;
        public float Age;
        public long SeenPass;
    }

    private readonly List<Burst> _bursts = [];
    private readonly List<Burst> _visible = [];
    private readonly Dictionary<ExplosionEntity, Burst> _known = new(ReferenceEqualityComparer.Instance);
    private long _pass;
    private ParticleDensityBudget _sparkBudget = new(0), _smokeBudget = new(0), _debrisBudget = new(0);

    public int BurstCount => _bursts.Count;

    /// <summary>Additive velocity-stretched streaks, camera-relative.</summary>
    public List<AxisQuad> Sparks { get; } = [];
    /// <summary>Premultiplied dark chunks, camera-relative.</summary>
    public List<AxisQuad> Debris { get; } = [];
    /// <summary>World-space puffs beyond their blast centre: drawn before the fireball.</summary>
    public List<EnhancedSmokeField.Puff> SmokeBehind { get; } = [];
    /// <summary>World-space puffs nearer than their blast centre: drawn after it.</summary>
    public List<EnhancedSmokeField.Puff> SmokeInFront { get; } = [];

    public void Reset()
    {
        _bursts.Clear(); _visible.Clear(); _known.Clear();
        ClearViews();
    }

    private void ClearViews()
    {
        Sparks.Clear(); Debris.Clear(); SmokeBehind.Clear(); SmokeInFront.Clear();
    }

    public static float DetailScale(EffectsDetail detail) => detail switch
    {
        EffectsDetail.Low => 0.3f,
        EffectsDetail.High => 1f,
        _ => 0.6f,
    };

    /// <summary>Stable per blast: where it happened, what it was and how it moved.
    /// The receipt time is left out because it differs between runs.</summary>
    public static uint SeedFor(ExplosionEntity e)
    {
        uint h = EnhancedVfx.Hash((uint)e.Type + 0x9E3779B9u);
        void Mix(float v) => h = EnhancedVfx.Hash(h ^ (uint)BitConverter.SingleToInt32Bits(v)) + 0x9E3779B9u;
        Mix(e.Position.X); Mix(e.Position.Y); Mix(e.Position.Z);
        Mix(e.Velocity.X); Mix(e.Velocity.Y); Mix(e.Velocity.Z);
        return h;
    }

    /// <summary>Start a burst for each blast not seen before and retire finished ones.
    /// A blast that leaves the list before its own fireball ends takes its burst with it:
    /// the server's event replaced a locally cued one, or it went out of view range (it
    /// comes back identical, since nothing here depends on when it was first seen).</summary>
    public void Observe(IReadOnlyList<ExplosionEntity> explosions, long nowMs)
    {
        _pass++;
        for (int i = 0; i < explosions.Count; i++)
        {
            var e = explosions[i];
            if (!_known.TryGetValue(e, out var burst))
            {
                var plan = EjectaPlan.For(e.Type);
                if (plan.Sparks == 0) continue;
                burst = new Burst { Source = e, Plan = plan, Seed = SeedFor(e) };
                _known.Add(e, burst);
                _bursts.Add(burst);
            }
            burst.SeenPass = _pass;
        }
        int kept = 0;
        for (int i = 0; i < _bursts.Count; i++)
        {
            var b = _bursts[i];
            float age = (nowMs - b.Source.ReceivedLocalMs) / 1000f;
            // A retired burst must not outlast its entity, or the entity would start it again.
            float fireball = ExplosionPresets.For(b.Source.Type).TotalDurationSeconds;
            bool withdrawn = b.SeenPass != _pass && age < fireball;
            if (withdrawn || age > MathF.Max(LongestLife, fireball) + 0.25f) { _known.Remove(b.Source); continue; }
            b.Age = MathF.Max(0f, age);
            _bursts[kept++] = b;
        }
        _bursts.RemoveRange(kept, _bursts.Count - kept);
    }

    /// <summary>Build this frame's particles. <paramref name="viewRange"/> is the radial
    /// view distance (infinite when that rule is off); <paramref name="density"/> is the
    /// benchmark's effects-density multiplier.</summary>
    public void Gather(short sector, Vector3 eye, Matrix view, EffectsDetail detail,
        float viewRange = float.PositiveInfinity, float density = 1f)
    {
        ClearViews();
        _visible.Clear();
        float scale = DetailScale(detail) * MathHelper.Clamp(density, 0f, 1f);
        SetCapacity(ref _sparkBudget, MaxSparks, scale);
        SetCapacity(ref _smokeBudget, MaxSmoke, scale);
        SetCapacity(ref _debrisBudget, MaxDebris, scale);
        var forward = new Vector3(-view.M13, -view.M23, -view.M33);

        long sparks = 0, smoke = 0, debris = 0;
        foreach (var b in _bursts)
        {
            var e = b.Source;
            if (e.ClusterId != sector) continue;
            b.CentreEye = new Vector3(e.Position.X, e.Position.Y, e.Position.Z) - eye
                + new Vector3(e.Velocity.X, e.Velocity.Y, e.Velocity.Z) * b.Age;
            if (b.CentreEye.Length() > viewRange) continue;
            // Nothing flies further than 12 radii, so a blast that far behind is unseen.
            if (Vector3.Dot(b.CentreEye, forward) < -12f * b.Plan.Radius) continue;
            _visible.Add(b);
            sparks += SparkWant(b, scale); smoke += SmokeWant(b, scale); debris += DebrisWant(b, scale);
        }

        // When the caps bite, every blast is thinned by the same share. Dealing out the
        // running total keeps the sum at the cap without starving small blasts.
        long sparkSum = 0, smokeSum = 0, debrisSum = 0;
        foreach (var b in _visible)
        {
            AddSparks(b, scale, Share(ref sparkSum, SparkWant(b, scale), sparks, _sparkBudget.Capacity));
            AddSmoke(b, scale, eye, forward, Share(ref smokeSum, SmokeWant(b, scale), smoke, _smokeBudget.Capacity));
            AddDebris(b, Share(ref debrisSum, DebrisWant(b, scale), debris, _debrisBudget.Capacity));
        }
    }

    private static void SetCapacity(ref ParticleDensityBudget budget, int max, float scale)
    {
        int capacity = (int)(max * scale);
        if (budget.Capacity != capacity) budget = new ParticleDensityBudget(capacity);
        budget.Reset();
    }

    private static int Share(ref long sum, int want, long total, int cap)
    {
        long before = sum;
        sum += want;
        return total <= cap ? want : (int)(sum * cap / total - before * cap / total);
    }

    /// <summary>The budget's own rule at capacity is to evict, which cannot take back a
    /// quad already in the draw list; refusing instead is what makes the cap hard.</summary>
    private static bool Admit(ParticleDensityBudget budget, float remaining) =>
        !budget.IsFull && budget.TryAdmit(remaining);

    private static int Scaled(int count, float scale) => (int)MathF.Ceiling(count * scale);
    private static int Burning(Burst b, float scale) => b.Age < DebrisMaxLife ? Scaled(b.Plan.Burning, scale) : 0;
    private static int SparkWant(Burst b, float scale) =>
        (b.Age < SparkBirthWindow + SparkMaxLife ? Scaled(b.Plan.Sparks, scale) : 0) + Burning(b, scale) * TrailEmbers;
    private static int SmokeWant(Burst b, float scale) =>
        (b.Age < LongestLife ? Scaled(b.Plan.Smoke, scale) : 0) + Burning(b, scale) * TrailPuffs;
    private static int DebrisWant(Burst b, float scale) => b.Age < DebrisMaxLife ? Scaled(b.Plan.Debris, scale) : 0;

    /// <summary>Independent random stream for one particle.</summary>
    private static uint Stream(uint seed, uint kind, int index)
    {
        uint s = EnhancedVfx.Hash(seed ^ (kind * 0x85EBCA77u) ^ ((uint)index * 0x9E3779B1u));
        return s == 0 ? 1u : s;
    }

    private static Vector3 Direction(ref uint s)
    {
        float y = EnhancedVfx.Rand01(ref s) * 2f - 1f;
        float a = EnhancedVfx.Rand01(ref s) * MathF.Tau;
        float r = MathF.Sqrt(MathF.Max(0f, 1f - y * y));
        return new Vector3(r * MathF.Cos(a), y, r * MathF.Sin(a));
    }

    private static float Between(ref uint s, float min, float max) => min + (max - min) * EnhancedVfx.Rand01(ref s);

    /// <summary>Distance covered after <paramref name="t"/> seconds under linear drag.</summary>
    public static float Travel(float speed, float drag, float t) => speed * (1f - MathF.Exp(-drag * t)) / drag;

    /// <summary>White-hot → orange → red, fading out at the end of life.</summary>
    public static Color HotColor(float age01)
    {
        var white = new Vector3(1f, 0.95f, 0.80f);
        var orange = new Vector3(1f, 0.52f, 0.14f);
        var red = new Vector3(0.75f, 0.13f, 0.03f);
        var c = age01 < 0.4f ? Vector3.Lerp(white, orange, age01 / 0.4f)
                             : Vector3.Lerp(orange, red, MathHelper.Clamp((age01 - 0.4f) / 0.4f, 0f, 1f));
        return new Color(c.X, c.Y, c.Z, MathHelper.Clamp((1f - age01) / 0.45f, 0f, 1f));
    }

    private static AxisQuad Streak(Vector3 centre, Vector3 along, float halfLength, float halfWidth, Color colour)
    {
        // Lie along the motion and face the camera; seen end-on it stays a dot.
        var side = Vector3.Cross(along, centre);
        side = side.LengthSquared() < 1e-8f ? Vector3.Cross(along, MathF.Abs(along.Y) < 0.9f ? Vector3.Up : Vector3.Right) : side;
        side.Normalize();
        return new AxisQuad(centre, along * halfLength, side * halfWidth, colour);
    }

    private void AddSparks(Burst b, float scale, int quota)
    {
        float r = b.Plan.Radius;
        int own = b.Age < SparkBirthWindow + SparkMaxLife ? Scaled(b.Plan.Sparks, scale) : 0;
        for (int i = 0; i < Math.Min(own, quota); i++)
        {
            uint s = Stream(b.Seed, 1, i);
            var dir = Direction(ref s);
            // Two thirds leave with the first flash, the rest with the follow-up blasts.
            float born = i % 3 == 0 ? Between(ref s, 0f, SparkBirthWindow) : 0f;
            float life = Between(ref s, 0.4f, SparkMaxLife);
            float speed = r * Between(ref s, 3.5f, 12f);
            float width = r * Between(ref s, 0.016f, 0.034f);
            float t = b.Age - born;
            if (t < 0f || t >= life) continue;
            if (!Admit(_sparkBudget, 1f - t / life)) return;
            float now = speed * MathF.Exp(-SparkDrag * t);
            var pos = b.CentreEye + dir * (0.3f * r + Travel(speed, SparkDrag, t));
            Sparks.Add(Streak(pos, dir, MathF.Max(width * 1.5f, now * 0.032f), width, HotColor(t / life)));
        }
        int burning = Burning(b, scale);
        for (int i = 0; i < quota - own; i++)
        {
            int step = i / burning;
            var c = ChunkAt(b, i % burning);
            float back = step * EmberSpacing;
            float t = b.Age - back;
            if (t < 0f || b.Age >= c.Life * 0.7f) continue;
            float fade = (step + 1f) / (TrailEmbers + 1f);
            if (!Admit(_sparkBudget, 1f - fade)) return;
            var pos = b.CentreEye + c.Dir * (0.35f * r + Travel(c.Speed, DebrisDrag, t));
            float half = c.Half * (1.5f - fade);
            Sparks.Add(Streak(pos, c.Dir, half * 1.6f, half, HotColor(MathF.Max(fade, b.Age / c.Life))));
        }
    }

    private void AddSmoke(Burst b, float scale, Vector3 eye, Vector3 forward, int quota)
    {
        float r = b.Plan.Radius;
        float centreDepth = Vector3.Dot(b.CentreEye, forward);
        int own = b.Age < LongestLife ? Scaled(b.Plan.Smoke, scale) : 0;
        void Add(Vector3 rel, float half, float f, float heat, float angle, uint seed)
        {
            var list = Vector3.Dot(rel, forward) > centreDepth ? SmokeBehind : SmokeInFront;
            list.Add(new EnhancedSmokeField.Puff(rel + eye, half, 1f - f * f, angle, 1f, seed | 1u,
                new Vector3(0.95f, 0.42f, 0.13f) * heat));
        }
        for (int i = 0; i < Math.Min(own, quota); i++)
        {
            // Puffs share a few jets and are spread along each, so the smoke leaves in
            // overlapping streamers rather than a shell of separate discs.
            uint j = Stream(b.Seed, 2, i % SmokeJets);
            var jet = Direction(ref j);
            uint s = Stream(b.Seed, 3, i);
            var dir = Vector3.Normalize(jet + Direction(ref s) * 0.24f);
            float born = Between(ref s, 0f, SmokeBirthWindow);
            float life = Between(ref s, SmokeMinLife, SmokeMaxLife);
            float reach = (i / SmokeJets + EnhancedVfx.Rand01(ref s)) / (Scaled(b.Plan.Smoke, scale) / (float)SmokeJets + 1f);
            float speed = r * MathHelper.Lerp(0.9f, 5.4f, reach);
            float size = Between(ref s, 0.8f, 1.2f) * (1.25f - 0.5f * reach);
            float angle = EnhancedVfx.Rand01(ref s) * MathF.Tau;
            float t = b.Age - born;
            if (t <= 0f || t >= life) continue;
            float f = t / life;
            if (!Admit(_smokeBudget, 1f - f)) return;
            // Quick puff-up, then a slow spread.
            float half = r * size * (0.20f + 0.31f * (1f - MathF.Exp(-1.8f * t)) + 0.16f * f);
            Add(b.CentreEye + dir * (0.45f * r + Travel(speed, SmokeDrag, t)), half, f, MathF.Exp(-2.2f * t), angle, s);
        }
        int burning = Burning(b, scale);
        for (int i = 0; i < quota - own; i++)
        {
            int step = i / burning;
            var c = ChunkAt(b, i % burning);
            float behind = (step + 1) * PuffSpacing;
            float t = b.Age - behind;
            if (t < 0f || t >= c.Life * 0.7f) continue;
            float f = MathF.Min(behind / PuffLife, 0.99f);
            if (!Admit(_smokeBudget, 1f - f)) return;
            uint s = Stream(b.Seed, 4, i);
            Add(b.CentreEye + c.Dir * (0.35f * r + Travel(c.Speed, DebrisDrag, t)),
                c.Half * (1.6f + 3f * f), f, 0.7f * MathF.Exp(-6f * behind), EnhancedVfx.Rand01(ref s) * MathF.Tau, s);
        }
    }

    private readonly record struct Chunk(Vector3 Dir, float Speed, float Life, float Half, float Spin, float Phase, Vector3 Axis);

    private static Chunk ChunkAt(Burst b, int index)
    {
        uint s = Stream(b.Seed, 5, index);
        float r = b.Plan.Radius;
        return new Chunk(Direction(ref s), r * Between(ref s, 0.8f, 2.6f), Between(ref s, DebrisMinLife, DebrisMaxLife),
            r * Between(ref s, 0.035f, 0.090f), Between(ref s, 2f, 8f), EnhancedVfx.Rand01(ref s) * MathF.Tau, Direction(ref s));
    }

    private void AddDebris(Burst b, int quota)
    {
        for (int i = 0; i < quota; i++)
        {
            var c = ChunkAt(b, i);
            if (b.Age >= c.Life) continue;
            if (!Admit(_debrisBudget, 1f - b.Age / c.Life)) return;
            // A flat plate spinning about its own axis: the quad foreshortens as it tumbles.
            var u = Vector3.Normalize(Vector3.Cross(c.Axis, MathF.Abs(c.Axis.Y) < 0.9f ? Vector3.Up : Vector3.Right));
            var v = Vector3.Cross(c.Axis, u);
            float a = c.Phase + c.Spin * b.Age;
            var across = u * MathF.Cos(a) + v * MathF.Sin(a);
            // Lit by the fireball at first, then plain dark metal; premultiplied.
            float glow = MathF.Exp(-1.6f * b.Age);
            float alpha = MathHelper.Clamp((1f - b.Age / c.Life) / 0.25f, 0f, 1f);
            var rgb = Vector3.Lerp(new Vector3(0.30f, 0.30f, 0.33f), new Vector3(0.62f, 0.34f, 0.16f), glow) * alpha;
            Debris.Add(new AxisQuad(b.CentreEye + c.Dir * (0.35f * b.Plan.Radius + Travel(c.Speed, DebrisDrag, b.Age)),
                c.Axis * c.Half, across * c.Half * 0.75f, new Color(rgb.X, rgb.Y, rgb.Z, alpha)));
        }
    }
}
