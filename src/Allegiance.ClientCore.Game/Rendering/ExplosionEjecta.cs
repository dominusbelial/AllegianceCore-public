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
/// "ignore the scale" radius of 1, trekigc.cpp:115-119, and the small station).
/// <paramref name="Sparks"/> are the long fast streaks, <paramref name="Embers"/> (FX2) the
/// slow glowing specks that hang in the smoke.</summary>
public readonly record struct EjectaPlan(float Radius, int Sparks, int Embers, int Smoke, int Debris, int Burning)
{
    /// <summary>Missiles and mines throw sparks only. A probe shares the fighter's
    /// category (<c>c_etProbe = c_etSmallShip = 3</c>, igc.h:40-41); this server
    /// broadcasts no probe explosion, so nothing needs telling them apart.</summary>
    public static EjectaPlan For(int type) => type switch
    {
        ExplosionType.Missile => new(5f, 16, 12, 0, 0, 0),
        ExplosionType.Mine => new(25f, 36, 40, 0, 0, 0),
        ExplosionType.SmallShip => new(35f, 110, 260, 72, 18, 4),
        ExplosionType.Asteroid => new(150f, 40, 40, 60, 36, 0),
        ExplosionType.BigShip => new(165f, 170, 400, 104, 30, 7),
        ExplosionType.SmallStation => new(180f, 210, 460, 124, 38, 9),
        ExplosionType.LargeStation => new(350f, 260, 540, 150, 50, 12),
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
/// rate and in any replay. HX1 — a burst ends with the original's explosion,
/// like everything else of the blast (<see cref="HybridLength"/>).</para>
/// </summary>
public sealed class ExplosionEjecta
{
    /// <summary>Hard per-frame caps at High detail; Medium and Low scale them down. Smoke
    /// stays inside the shared field's <see cref="EnhancedSmokeField.MaxSmokeOnScreen"/>.
    /// <see cref="MaxSparks"/> covers streaks, embers and the trails of burning chunks together.</summary>
    public const int MaxSparks = 1200, MaxSmoke = 300, MaxDebris = 400;

    public const float SparkDrag = 2.4f, EmberDrag = 1.5f, SmokeDrag = 1.9f, DebrisDrag = 0.45f;
    private const float SparkBirthWindow = 0.30f, SparkMaxLife = 1.4f;
    /// <summary>FX2 — initial streak speeds in radii per second. Drag stops the fastest about
    /// 14 radii out; most are far slower, so the burst has a dense middle and a few long rays.</summary>
    private const float SparkMinSpeed = 5f, SparkMaxSpeed = 34f;
    /// <summary>FX2 — a streak is as long as the path it flew in this many seconds.</summary>
    public const float StreakSeconds = 0.085f;
    private const float EmberBirthWindow = 0.30f, EmberMinLife = 1f, EmberMaxLife = 3f;
    private const float SmokeBirthWindow = 0.30f, SmokeMinLife = 3f, SmokeMaxLife = 6f;
    /// <summary>Nothing flies further than this many radii from the blast.</summary>
    private const float FarthestReach = 16f;
    private const float DebrisMinLife = 2f, DebrisMaxLife = 4f;
    /// <summary>Embers and smoke puffs strung out behind one burning chunk.</summary>
    private const int TrailEmbers = 7, TrailPuffs = 4;
    private const float EmberSpacing = 0.05f, PuffSpacing = 0.16f, PuffLife = 1.1f;
    private const float LongestLife = SmokeBirthWindow + SmokeMaxLife;
    private const int SmokeJets = 6;

    /// <summary>FX2 — one camera-relative puff. <paramref name="Heat"/> (0..1) is how strongly the
    /// blast still lights it, from the direction <paramref name="ToFire"/>;
    /// <paramref name="Shape"/> picks one of the puff masks.</summary>
    public readonly record struct SmokePuff(Vector3 CentreEye, float Half, float Alpha, float Angle, int Shape,
        float Heat, Vector3 ToFire);

    private sealed class Burst
    {
        public required ExplosionEntity Source;
        public required EjectaPlan Plan;
        public uint Seed;
        public float End, Fade;   // HX1: when it is over, seconds after the start, and the time in which its smoke goes
        // This frame's view of the burst.
        public Vector3 CentreEye;
        public float Age;
        public long SeenPass;
        public float Left => HybridLength.Embers(Age, End);
    }

    private readonly List<Burst> _bursts = [];
    private readonly List<Burst> _visible = [];
    private readonly Dictionary<ExplosionEntity, Burst> _known = new(ReferenceEqualityComparer.Instance);
    private long _pass;
    private ParticleDensityBudget _sparkBudget = new(0), _smokeBudget = new(0), _debrisBudget = new(0);

    /// <summary>UL2 — <c>explosions.debris</c>: the pieces are solid bodies (<see cref="WreckPieces"/>) that burn on until the blast is over.</summary>
    public bool Solid { get; set; }

    public int BurstCount => _bursts.Count;

    /// <summary>Additive velocity-stretched streaks, camera-relative.</summary>
    public List<AxisQuad> Sparks { get; } = [];
    /// <summary>Premultiplied dark chunks, camera-relative.</summary>
    public List<AxisQuad> Debris { get; } = [];
    /// <summary>UL2 — solid pieces beyond their blast centre: drawn before the fireball. Empty unless <see cref="Solid"/>.</summary>
    public List<WreckPiece> PiecesBehind { get; } = [];
    /// <summary>UL2 — solid pieces nearer than their blast centre: drawn after it.</summary>
    public List<WreckPiece> PiecesInFront { get; } = [];
    /// <summary>Puffs beyond their blast centre, far to near: drawn before the fireball.</summary>
    public List<SmokePuff> SmokeBehind { get; } = [];
    /// <summary>Puffs nearer than their blast centre, far to near: drawn after it.</summary>
    public List<SmokePuff> SmokeInFront { get; } = [];

    public void Reset()
    {
        _bursts.Clear(); _visible.Clear(); _known.Clear();
        ClearViews();
    }

    private void ClearViews()
    {
        Sparks.Clear(); Debris.Clear(); PiecesBehind.Clear(); PiecesInFront.Clear(); SmokeBehind.Clear(); SmokeInFront.Clear();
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
                burst = new Burst { Source = e, Plan = plan, Seed = SeedFor(e), End = HybridLength.End(ExplosionPresets.For(e.Type)), Fade = HybridLength.Fade(ExplosionPresets.For(e.Type)) };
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
            bool withdrawn = b.SeenPass != _pass && age < b.End;
            if (withdrawn || age > b.End + 0.25f) { _known.Remove(b.Source); continue; }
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
            if (Vector3.Dot(b.CentreEye, forward) < -FarthestReach * b.Plan.Radius) continue;
            _visible.Add(b);
            sparks += SparkWant(b, scale); smoke += SmokeWant(b, scale); debris += DebrisWant(b, scale);
        }

        // When the caps bite, every blast is thinned by the same share. Dealing out the
        // running total keeps the sum at the cap without starving small blasts.
        long sparkSum = 0, smokeSum = 0, debrisSum = 0;
        foreach (var b in _visible)
        {
            AddSparks(b, scale, Share(ref sparkSum, SparkWant(b, scale), sparks, _sparkBudget.Capacity));
            AddSmoke(b, scale, forward, Share(ref smokeSum, SmokeWant(b, scale), smoke, _smokeBudget.Capacity));
            AddDebris(b, forward, Share(ref debrisSum, DebrisWant(b, scale), debris, _debrisBudget.Capacity));
        }
        // Alpha-blended smoke lit differently puff by puff needs its order.
        _farToNear.Forward = forward;
        SmokeBehind.Sort(_farToNear);
        SmokeInFront.Sort(_farToNear);
    }

    private readonly FarToNear _farToNear = new();

    private sealed class FarToNear : IComparer<SmokePuff>
    {
        public Vector3 Forward;
        public int Compare(SmokePuff a, SmokePuff b) => Vector3.Dot(b.CentreEye, Forward).CompareTo(Vector3.Dot(a.CentreEye, Forward));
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
    /// <summary>How long pieces last at most.</summary>
    private float PiecesEnd(Burst b) => Solid ? b.End : MathF.Min(DebrisMaxLife, b.End);
    private int Burning(Burst b, float scale) => b.Age < PiecesEnd(b) ? Scaled(b.Plan.Burning, scale) : 0;
    private static int Streaks(Burst b, float scale) =>
        b.Age < SparkBirthWindow + SparkMaxLife ? Scaled(b.Plan.Sparks, scale) : 0;
    private static int Embers(Burst b, float scale) =>
        b.Age < MathF.Min(EmberBirthWindow + EmberMaxLife, b.End) ? Scaled(b.Plan.Embers, scale) : 0;
    private int SparkWant(Burst b, float scale) =>
        Streaks(b, scale) + Embers(b, scale) + Burning(b, scale) * TrailEmbers;
    /// <summary>One population's part of a blast's quota.</summary>
    private static int Part(int quota, int part, int want) => want <= quota ? part : (int)((long)quota * part / want);
    private int SmokeWant(Burst b, float scale) =>
        (b.Age < LongestLife ? Scaled(b.Plan.Smoke, scale) : 0) + Burning(b, scale) * TrailPuffs;
    private int DebrisWant(Burst b, float scale) => b.Age < PiecesEnd(b) ? Scaled(b.Plan.Debris, scale) : 0;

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
        var c = age01 < 0.45f ? Vector3.Lerp(white, orange, MathHelper.Clamp((age01 - 0.12f) / 0.33f, 0f, 1f))
                              : Vector3.Lerp(orange, red, MathHelper.Clamp((age01 - 0.45f) / 0.4f, 0f, 1f));
        return new Color(c.X, c.Y, c.Z, MathHelper.Clamp((1f - age01) / 0.45f, 0f, 1f));
    }

    private static AxisQuad Streak(Vector3 centre, Vector3 along, float halfLength, float halfWidth, Color colour)
    {
        // Lie along the motion and face the camera; seen end-on it stays a dot.
        var side = Vector3.Cross(along, centre);
        side = side.LengthSquared() < 1e-8f ? Vector3.Cross(along, MathF.Abs(along.Y) < 0.9f ? Vector3.Up : Vector3.Right) : side;
        side.Normalize();
        // Thinner than about a pixel it would flicker: keep the width and dim it instead.
        float least = centre.Length() * MinWidthPerDistance;
        if (halfWidth < least)
        {
            colour.A = (byte)(colour.A * MathF.Max(0.25f, halfWidth / least));
            halfWidth = least;
        }
        return new AxisQuad(centre, along * MathF.Max(halfLength, halfWidth), side * halfWidth, colour);
    }

    private const float MinWidthPerDistance = 0.0016f;

    private void AddSparks(Burst b, float scale, int quota)
    {
        float r = b.Plan.Radius;
        int want = SparkWant(b, scale);
        int streaks = Part(quota, Streaks(b, scale), want), embers = Part(quota, Embers(b, scale), want);
        for (int i = 0; i < streaks; i++)
        {
            uint s = Stream(b.Seed, 1, i);
            var dir = Direction(ref s);
            // Three quarters leave with the first flash, the rest with the follow-up blasts.
            float born = i % 4 == 0 ? Between(ref s, 0f, SparkBirthWindow) : 0f;
            float life = Between(ref s, 0.35f, SparkMaxLife);
            float quick = EnhancedVfx.Rand01(ref s);
            float speed = r * MathHelper.Lerp(SparkMinSpeed, SparkMaxSpeed, quick * quick);
            float width = r * Between(ref s, 0.022f, 0.048f);
            float t = b.Age - born;
            if (t < 0f || t >= life) continue;
            if (!Admit(_sparkBudget, 1f - t / life)) return;
            float flown = Travel(speed, SparkDrag, t);
            float length = MathF.Min(speed * MathF.Exp(-SparkDrag * t) * StreakSeconds, flown + 0.2f * r);
            var pos = b.CentreEye + dir * (0.3f * r + flown - length * 0.5f);
            Sparks.Add(Streak(pos, dir, MathF.Max(width * 1.5f, length * 0.5f), width, HotColor(t / life)));
        }
        for (int i = 0; i < embers; i++)
        {
            uint s = Stream(b.Seed, 6, i);
            var dir = Direction(ref s);
            float born = Between(ref s, 0f, EmberBirthWindow);
            float life = Between(ref s, EmberMinLife, EmberMaxLife);
            float quick = EnhancedVfx.Rand01(ref s);
            float speed = r * MathHelper.Lerp(0.5f, 6.5f, quick * quick);
            float half = r * Between(ref s, 0.014f, 0.030f);
            float phase = EnhancedVfx.Rand01(ref s) * MathF.Tau, rate = Between(ref s, 1.5f, 4f);
            var sway = Direction(ref s);
            float t = b.Age - born;
            if (t < 0f || t >= life || b.Left <= 0f) continue;
            float f = t / life;
            if (!Admit(_sparkBudget, 1f - f)) return;
            // Slow, swaying on the smoke's own eddies, flickering as it burns down.
            var pos = b.CentreEye + dir * (0.25f * r + Travel(speed, EmberDrag, t))
                + sway * (r * 0.16f * t * MathF.Sin(phase + rate * t));
            var colour = HotColor(0.36f + 0.52f * f);
            colour.A = (byte)(255f * MathF.Min(MathHelper.Clamp((1f - f) / 0.3f, 0f, 1f), b.Left) * (0.75f + 0.25f * MathF.Sin(phase + rate * 5f * t)));
            Sparks.Add(Streak(pos, dir, half * (1.2f + 1.5f * MathF.Exp(-4f * t)), half, colour));
        }
        int burning = Burning(b, scale);
        for (int i = 0; i < quota - streaks - embers && burning > 0; i++)
        {
            int step = i / burning;
            var c = ChunkAt(b, i % burning);
            float back = step * EmberSpacing;
            float t = b.Age - back;
            if (t < 0f || b.Age >= c.Life * 0.7f) continue;
            float fade = (step + 1f) / (TrailEmbers + 1f);
            if (!Admit(_sparkBudget, 1f - fade)) return;
            var pos = b.CentreEye + c.Dir * (0.35f * r + Travel(c.Speed, DebrisDrag, t));
            float half = c.Half * (0.85f - 0.6f * fade) * (Solid ? 0.7f : 1f);
            if (Solid) pos -= c.Dir * (half * 2.2f);   // behind the piece, not through it
            Sparks.Add(Streak(pos, c.Dir, half * 2.2f, half, HotColor(MathF.Max(fade, b.Age / c.Life))));
        }
    }

    private void AddSmoke(Burst b, float scale, Vector3 forward, int quota)
    {
        float r = b.Plan.Radius;
        float centreDepth = Vector3.Dot(b.CentreEye, forward);
        int own = Part(quota, b.Age < LongestLife ? Scaled(b.Plan.Smoke, scale) : 0, SmokeWant(b, scale));
        void Add(Vector3 fromCentre, float half, float alpha, float heat, float angle, uint seed)
        {
            var rel = b.CentreEye + fromCentre;
            var list = Vector3.Dot(rel, forward) > centreDepth ? SmokeBehind : SmokeInFront;
            list.Add(new SmokePuff(rel, half, alpha, angle, (int)(seed >> 7 & 3), heat,
                Vector3.Normalize(-fromCentre + new Vector3(1e-4f, 0f, 0f))));
        }
        for (int i = 0; i < Math.Min(own, quota); i++)
        {
            uint s = Stream(b.Seed, 3, i);
            // Three in five make the billowing ball, born with the flash. The rest follow a few
            // jets, so the ball has arms instead of a round outline.
            bool ball = i % 5 < 3;
            uint j = Stream(b.Seed, 2, i % SmokeJets);
            var dir = ball ? Direction(ref s) : Vector3.Normalize(Direction(ref j) + Direction(ref s) * 0.30f);
            float born = Between(ref s, 0f, ball ? 0.10f : SmokeBirthWindow);
            float life = Between(ref s, SmokeMinLife, SmokeMaxLife);
            float reach = EnhancedVfx.Rand01(ref s);
            float speed = r * (ball ? MathHelper.Lerp(0.6f, 2.6f, reach) : MathHelper.Lerp(1.8f, 6.5f, reach));
            float size = Between(ref s, 0.65f, 1.35f) * (ball ? 1f : 1.1f - 0.45f * reach);
            float angle = EnhancedVfx.Rand01(ref s) * MathF.Tau, spin = Between(ref s, -0.35f, 0.35f);
            float t = b.Age - born;
            if (t <= 0f || t >= life) continue;
            float f = t / life, left = HybridLength.Smoke(b.Age, reach, b.End, b.Fade);
            if (left <= 0f) continue;
            if (!Admit(_smokeBudget, 1f - f)) return;
            var at = dir * (0.30f * r + Travel(speed, SmokeDrag, t));
            // A quick puff-up, then a slow spread while it thins.
            float half = r * size * (0.26f + 0.42f * (1f - MathF.Exp(-3.2f * t)) + 0.55f * f);
            float alpha = SmokeAlpha * MathHelper.Clamp(t / 0.05f, 0f, 1f) * MathF.Pow(1f - f, 1.3f) * left;
            // The fire cools, and lights what is close to it more.
            float heat = MathF.Exp(-0.8f * b.Age) / (1f + at.LengthSquared() / (5f * r * r));
            Add(at, half, alpha, heat, angle + spin * t, s);
        }
        int burning = Burning(b, scale);
        for (int i = 0; i < quota - own && burning > 0; i++)
        {
            int step = i / burning;
            var c = ChunkAt(b, i % burning);
            float behind = (step + 1) * PuffSpacing;
            float t = b.Age - behind;
            if (t < 0f || t >= c.Life * 0.7f || b.Left <= 0f) continue;
            float f = MathF.Min(behind / PuffLife, 0.99f);
            if (!Admit(_smokeBudget, 1f - f)) return;
            uint s = Stream(b.Seed, 4, i);
            Add(c.Dir * (0.35f * r + Travel(c.Speed, DebrisDrag, t)), c.Half * (1.8f + 3.4f * f),
                SmokeAlpha * (1f - f) * (1f - f) * b.Left, 0.7f * MathF.Exp(-6f * behind), EnhancedVfx.Rand01(ref s) * MathF.Tau, s);
        }
    }

    /// <summary>Opacity of the middle of a fresh puff.</summary>
    private const float SmokeAlpha = 0.62f;

    private readonly record struct Chunk(Vector3 Dir, float Speed, float Life, float Half, float Spin, float Phase, Vector3 Axis);

    private Chunk ChunkAt(Burst b, int index)
    {
        uint s = Stream(b.Seed, 5, index);
        float r = b.Plan.Radius;
        var c = new Chunk(Direction(ref s), r * Between(ref s, 0.8f, 2.6f), Between(ref s, DebrisMinLife, DebrisMaxLife),
            r * Between(ref s, 0.035f, 0.090f), Between(ref s, 2f, 8f), EnhancedVfx.Rand01(ref s) * MathF.Tau, Direction(ref s));
        if (!Solid) return c;
        // One in seven is a large section: slower, and it turns slowly.
        bool section = index % 7 == 3;
        float life = b.End * (section ? 1f : Between(ref s, 0.5f, 1f));
        return section ? c with { Life = life, Half = 2.2f * c.Half, Speed = 0.5f * c.Speed, Spin = 0.25f * c.Spin } : c with { Life = life, Spin = 0.6f * c.Spin };
    }

    private void AddDebris(Burst b, Vector3 forward, int quota)
    {
        for (int i = 0; i < quota; i++)
        {
            var c = ChunkAt(b, i);
            if (b.Age >= c.Life || b.Left <= 0f) continue;
            if (!Admit(_debrisBudget, 1f - b.Age / c.Life)) return;
            if (Solid) { AddPiece(b, c, i, forward); continue; }
            // A flat plate spinning about its own axis: the quad foreshortens as it tumbles.
            var u = Vector3.Normalize(Vector3.Cross(c.Axis, MathF.Abs(c.Axis.Y) < 0.9f ? Vector3.Up : Vector3.Right));
            var v = Vector3.Cross(c.Axis, u);
            float a = c.Phase + c.Spin * b.Age;
            var across = u * MathF.Cos(a) + v * MathF.Sin(a);
            // Lit by the fireball at first, then plain dark metal; premultiplied.
            float glow = MathF.Exp(-1.6f * b.Age);
            float alpha = MathF.Min(MathHelper.Clamp((1f - b.Age / c.Life) / 0.25f, 0f, 1f), b.Left);
            var rgb = Vector3.Lerp(new Vector3(0.30f, 0.30f, 0.33f), new Vector3(0.62f, 0.34f, 0.16f), glow) * alpha;
            Debris.Add(new AxisQuad(b.CentreEye + c.Dir * (0.35f * b.Plan.Radius + Travel(c.Speed, DebrisDrag, b.Age)),
                c.Axis * c.Half, across * c.Half * 0.75f, new Color(rgb.X, rgb.Y, rgb.Z, alpha)));
        }
    }

    private void AddPiece(Burst b, in Chunk c, int index, Vector3 forward)
    {
        var way = c.Dir * (0.35f * b.Plan.Radius + Travel(c.Speed, DebrisDrag, b.Age));
        uint s = Stream(b.Seed, 8, index);
        // It tumbles about one axis and rolls about its own.
        var turn = Matrix.CreateFromAxisAngle(Vector3.Up, c.Phase + 0.4f * c.Spin * b.Age) * Matrix.CreateFromAxisAngle(c.Axis, c.Phase + c.Spin * b.Age);
        float left = b.Age / c.Life, far = way.LengthSquared() / (b.Plan.Radius * b.Plan.Radius);
        var piece = new WreckPiece(b.CentreEye + way, turn, c.Half, (int)(s % WreckPieces.ShapeCount),
            MathF.Max(0f, 1f - 1.1f * left) * Between(ref s, 0.7f, 1f), MathF.Exp(-0.55f * b.Age) / (1f + 0.25f * far), -c.Dir,
            MathF.Min(MathHelper.Clamp((1f - left) / 0.2f, 0f, 1f), b.Left));
        (Vector3.Dot(way, forward) > 0f ? PiecesBehind : PiecesInFront).Add(piece);
    }
}
