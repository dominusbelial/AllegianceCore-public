using System;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>HH1 — one hit on a hull, ready for look A.</summary>
/// <param name="At">The hit in the world. With a model, only its direction from the hull's middle counts, see <see cref="HullHitBursts.Add"/>.</param>
/// <param name="Normal">Native's: from the hull's middle to the hit (<c>Igc/projectileIGC.cpp:222-225</c>).</param>
/// <param name="Pixels">Pixels a unit has on the screen there; decides how much is worth making.</param>
/// <param name="Still">The hull does not move, so <paramref name="At"/> is exact.</param>
public readonly record struct HullImpact(HullKind Kind, short Id, Vector3 At, Vector3 Normal, float Radius, float Strength, float Pixels,
    bool Own = false, bool Still = false);

/// <summary>HH1 — what is alive of look A: sparks in space, and spots on hulls that carry light and arcs. Fixed size; nothing is allocated
/// after it is made. Everything about a spark follows from the moment it started, so a frame's length does not change its path.</summary>
public sealed class HullHitBursts
{
    public const int MostSparks = 1024, MostSpots = 48, SpotsAHull = 5;

    /// <summary>New height maps in one frame. A hit past this has sparks alone.</summary>
    public const int MapsAFrame = 6;

    internal struct Spark
    {
        public Vector3 From, Carry, Speed;
        public double Born;
        public float Drag, Life, Size, Light;
        public bool Own, Flash;

        /// <summary>Its place after <paramref name="age"/> seconds: drag alone, there is no gravity.</summary>
        public readonly Vector3 After(float age) => From + Carry * age + Speed * ((1f - MathF.Exp(-Drag * age)) / Drag);
        public readonly Vector3 Moving(float age) => Speed * MathF.Exp(-Drag * age);
    }

    internal struct Spot
    {
        public HullKind Kind;
        public short Id;
        public bool Own;
        public HullPatch Patch;
        public float Unit, Strength, Heat;
        public double Hit, HeatAt, Until;
        public int Seed, Slot;
    }

    private readonly Spark[] _sparks = new Spark[MostSparks];
    private readonly Spot[] _spots = new Spot[MostSpots];
    private readonly float[] _heights = new float[MostSpots * HullPatch.Points];
    private readonly bool[] _taken = new bool[MostSpots];
    private readonly Random _random = new(1117);
    private int _first, _count, _spotCount, _maps, _seed;

    /// <summary>Seconds since the pool was made, by the game's own clock.</summary>
    public double Clock { get; private set; }
    public int SparkCount => _count;
    public int SpotCount => _spotCount;
    public bool Empty => _count == 0 && _spotCount == 0;

    internal ref readonly Spark SparkAt(int i) => ref _sparks[(_first + i) % MostSparks];
    internal ref readonly Spot SpotAt(int i) => ref _spots[i];
    internal ReadOnlySpan<float> HeightsOf(in Spot spot) => _heights.AsSpan(spot.Slot * HullPatch.Points, HullPatch.Points);

    /// <summary>How hot a spot is now: hits add up to 1 and it cools by half in a sixth of a second.</summary>
    internal float HeatOf(in Spot spot) => spot.Heat * MathF.Exp(-(float)(Clock - spot.HeatAt) * 4.2f);

    public void Update(float seconds)
    {
        _maps = 0;
        if (!(seconds > 0f)) return;
        Clock += seconds;
        while (_count > 0 && Clock - _sparks[_first].Born >= _sparks[_first].Life) { _first = (_first + 1) % MostSparks; _count--; }
        for (int i = _spotCount - 1; i >= 0; i--) if (Clock >= _spots[i].Until) Remove(i);
    }

    public void Reset() { _first = _count = _spotCount = 0; Array.Clear(_taken); }

    /// <summary>Removes the spots of hulls that <paramref name="keep"/> refuses: gone, hidden, cloaked, or with the camera inside.</summary>
    internal void Keep(Func<HullKind, short, bool> keep)
    {
        for (int i = _spotCount - 1; i >= 0; i--) if (!keep(_spots[i].Kind, _spots[i].Id)) Remove(i);
    }

    private void Remove(int i)
    {
        _taken[_spots[i].Slot] = false;
        _spots[i] = _spots[--_spotCount];
    }

    /// <summary>A hit on a hull that is drawn. The server's place is a tick ahead of or behind the drawn ship, so the place is found anew: along
    /// native's normal, which points from the middle of the ship to the hit, on the drawn model.</summary>
    /// <param name="turn">Takes the model's axes to the hull's; <paramref name="scale"/> its units to the world's.</param>
    /// <returns>Where the hit was put, in the world.</returns>
    public Vector3 Add(in HullImpact hit, in HullFrame frame, RayMesh? hull, in Matrix turn, float scale)
    {
        var way = hit.Normal.LengthSquared() > 1e-8f ? Vector3.Normalize(hit.Normal) : Vector3.UnitY;
        var back = Matrix.Transpose(frame.Turn);
        var inward = -Vector3.TransformNormal(way, back);
        var at = Vector3.TransformNormal(hit.At - frame.Centre, back);
        var normal = -inward;
        float unit = HullHitShape.Unit(hit.Radius);
        bool found = hull is not null && Find(hull, turn, scale, hit, inward, ref at, ref normal);
        var place = frame.Centre + Vector3.TransformNormal(at, frame.Turn);
        var facing = Vector3.TransformNormal(normal, frame.Turn);

        float heat = 0f;
        if (found && !frame.Bare && HullHitShape.Reach(unit, hit.Strength) * hit.Pixels > 3f)
            heat = Spread(hit, hull!, turn, scale, at, normal, unit);
        // Many hits on one place: the spot stays hot, and each further hit throws less.
        Throw(place, Vector3.Normalize(facing * 0.75f + way * 0.25f), frame.Bare ? Vector3.Zero : frame.Velocity, unit, hit, 1f - 0.55f * heat);
        return place;
    }

    /// <summary>A hit on something that is not drawn: sparks at the server's place, which do not follow anything.</summary>
    public void AddLoose(in HullImpact hit)
        => Throw(hit.At, hit.Normal.LengthSquared() > 1e-8f ? Vector3.Normalize(hit.Normal) : Vector3.UnitY, Vector3.Zero, HullHitShape.Unit(hit.Radius), hit, 1f);

    /// <summary>The own hull with the camera inside. The hull cannot be seen from there, so a few sparks fly past the canopy on the side of the
    /// hit; <see cref="HullHitShape.ClearView"/> keeps the middle of the view free. A hit from behind shows nothing.</summary>
    public void AddInside(in HullImpact hit, Vector3 eye, Vector3 forward, Vector3 velocity)
    {
        var way = hit.Normal.LengthSquared() > 1e-8f ? Vector3.Normalize(hit.Normal) : forward;
        float ahead = Vector3.Dot(way, forward);
        if (ahead < 0.05f) return;
        var side = way - forward * ahead;
        if (side.LengthSquared() < 0.01f)
        {
            float turn = MathHelper.TwoPi * (float)_random.NextDouble();
            var right = Vector3.Normalize(Vector3.Cross(forward, MathF.Abs(forward.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
            side = right * MathF.Cos(turn) + Vector3.Cross(right, forward) * MathF.Sin(turn);
        }
        side.Normalize();
        const float Away = 9f;   // units from the eye, 33 degrees beside the view's axis
        var place = eye + (forward * 0.84f + side * 0.545f) * Away;
        Throw(place, side, velocity, 0.55f, hit with { Strength = hit.Strength * 0.5f, Own = true }, 0.7f);
    }

    private static bool Find(RayMesh hull, in Matrix turn, float scale, in HullImpact hit, Vector3 inward, ref Vector3 at, ref Vector3 normal)
    {
        float radius = MathF.Max(hit.Radius, 1f);
        // On a hull that stands still the place is exact; arms and rings further out were not hit.
        if (hit.Still)
        {
            var near = at - inward * (radius * 0.12f);
            if (hull.Enter(turn, scale, Vector3.Zero, near, inward, radius * 0.4f, out float gone, out var facing))
            { at = near + inward * gone; normal = facing; return true; }
        }
        var from = inward * (-2.5f * radius);
        if (hull.Enter(turn, scale, Vector3.Zero, from, inward, 2.5f * radius, out float far, out var outside))
        { at = from + inward * far; normal = outside; return true; }
        // Through a gap between wings and body: the nearest of a few lines beside it that does meet the hull.
        var side = Vector3.Normalize(Vector3.Cross(MathF.Abs(inward.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX, inward));
        var up = Vector3.Cross(inward, side);
        for (int ring = 1; ring <= 3; ring++)
        {
            float first = float.MaxValue;
            for (int i = 0; i < 8; i++)
            {
                float angle = MathHelper.TwoPi * (i + 0.5f * (ring & 1)) / 8f;
                var beside = from + (side * MathF.Cos(angle) + up * MathF.Sin(angle)) * (radius * 0.13f * ring);
                if (!hull.Enter(turn, scale, Vector3.Zero, beside, inward, 3.5f * radius, out far, out outside) || far >= first) continue;
                first = far; at = beside + inward * far; normal = outside;
            }
            if (first < float.MaxValue) return true;
        }
        return false;
    }

    /// <summary>Starts a spot, or feeds the one that is there already. Returns how hot the place was before.</summary>
    private float Spread(in HullImpact hit, RayMesh hull, in Matrix turn, float scale, Vector3 at, Vector3 normal, float unit)
    {
        int same = 0, coldest = -1, nearest = -1;
        float close = float.MaxValue;
        for (int i = 0; i < _spotCount; i++)
        {
            ref var spot = ref _spots[i];
            if (spot.Kind != hit.Kind || spot.Id != hit.Id) continue;
            same++;
            if (coldest < 0 || spot.Until < _spots[coldest].Until) coldest = i;
            float d = Vector3.Distance(spot.Patch.At, at) / spot.Patch.Reach;
            if (d < close) (close, nearest) = (d, i);
        }
        double until = Clock + HullHitShape.ArcSeconds(hit.Strength, (float)_random.NextDouble());
        float adds = 0.55f + 0.45f * hit.Strength;
        if (nearest >= 0 && close < 0.6f)
        {
            ref var spot = ref _spots[nearest];
            float before = HeatOf(spot);
            spot.Heat = MathF.Min(1f, before + adds);
            spot.HeatAt = spot.Hit = Clock;
            spot.Until = Math.Max(spot.Until, until);
            spot.Strength = MathF.Max(spot.Strength, hit.Strength);
            return before;
        }
        if (_maps >= MapsAFrame) return 0f;
        if (same >= SpotsAHull) Remove(coldest);
        else if (_spotCount == MostSpots)
        {
            int oldest = 0;
            for (int i = 1; i < _spotCount; i++) if (_spots[i].Until < _spots[oldest].Until) oldest = i;
            Remove(oldest);
        }
        int slot = Array.IndexOf(_taken, false);
        _maps++;
        // On a thin part, a smaller map finds more of it.
        var heights = _heights.AsSpan(slot * HullPatch.Points, HullPatch.Points);
        float reach = HullHitShape.Reach(unit, hit.Strength), roll = MathHelper.TwoPi * (float)_random.NextDouble();
        if (!HullPatch.Measure(hull, turn, scale, at, normal, reach, roll, heights, out var patch)
            && !HullPatch.Measure(hull, turn, scale, at, normal, reach * 0.5f, roll, heights, out patch)) return 0f;
        _taken[slot] = true;
        _spots[_spotCount++] = new Spot
        {
            Kind = hit.Kind, Id = hit.Id, Own = hit.Own, Patch = patch, Unit = unit, Strength = hit.Strength, Heat = MathF.Min(1f, adds),
            Hit = Clock, HeatAt = Clock, Until = until, Seed = ++_seed, Slot = slot,
        };
        return 0f;
    }

    private float Chance(float from, float to) => from + (to - from) * (float)_random.NextDouble();

    private void Throw(Vector3 at, Vector3 normal, Vector3 carry, float unit, in HullImpact hit, float share)
    {
        float strength = hit.Strength;
        PushSpark(new Spark
        {
            From = at + normal * (unit * 0.12f), Carry = carry, Drag = 1f, Born = Clock, Life = 0.07f + 0.05f * strength,
            Size = unit * (0.75f + 0.55f * strength), Light = 0.55f + 0.45f * share, Own = hit.Own, Flash = true,
        });
        // Fewer where they are too small to be told apart, and fewer when the pool fills up.
        float seen = EffectLooks.Smooth(0.6f, 7f, unit * hit.Pixels), room = 1f - 0.7f * _count / MostSparks;
        int sparks = Math.Max(2, (int)MathF.Round(HullHitShape.Sparks(strength) * share * room * (0.2f + 0.8f * seen)));
        for (int i = 0; i < sparks; i++)
        {
            // Most fly wide and short, some straight and far.
            float straight = Chance(0f, 1f);
            Vector3 loose;
            do loose = new Vector3(Chance(-1f, 1f), Chance(-1f, 1f), Chance(-1f, 1f)); while (loose.LengthSquared() > 1f);
            var way = normal + loose * MathHelper.Lerp(1.05f, 0.4f, straight);
            float out_ = Vector3.Dot(way, normal);
            if (out_ < 0.12f) way += normal * (0.12f - out_);   // never into the hull
            way.Normalize();
            float drag = Chance(2.6f, 5f), reach = unit * (0.9f + 4.6f * straight * straight * straight + 1.2f * Chance(0f, 1f)) * (0.8f + 0.55f * strength);
            PushSpark(new Spark
            {
                From = at + normal * (unit * 0.05f), Carry = carry, Speed = way * (reach * drag), Drag = drag, Born = Clock,
                Life = MathHelper.Lerp(0.22f, 0.85f, Chance(0f, 1f) * (0.45f + 0.55f * straight)) * (0.9f + 0.35f * strength),
                Size = unit * Chance(0.012f, 0.024f) * (0.9f + 0.5f * strength), Light = Chance(0.65f, 1f), Own = hit.Own,
            });
        }
    }

    private void PushSpark(in Spark spark)
    {
        if (_count == MostSparks) { _first = (_first + 1) % MostSparks; _count--; }
        _sparks[(_first + _count++) % MostSparks] = spark;
    }
}
