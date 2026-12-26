using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>HH1 — look A as quads, without a graphics device. Positions are relative to the camera. The same moment gives the same quads, so a
/// second VR eye shows the same picture.</summary>
public sealed class HullHitQuads
{
    /// <summary>The most arcs in one picture; those of the newest spots come first.</summary>
    public const int MostArcs = 64;
    internal const int MostQuads = 6000;
    private const int MostJoints = 16, LightQuads = HullHitBursts.MostSpots * (HullPatch.Side - 1) * (HullPatch.Side - 1);

    /// <summary>The time a spark's streak covers.</summary>
    private const float Shutter = 1f / 26f;
    /// <summary>The thinnest line in pixels at 1080 lines; taller pictures keep the same share of their height.</summary>
    public const float ThinnestPixels = 1.35f;
    /// <summary>The line picture has half its light at this share of its half width.</summary>
    private const float LineShare = 0.315f;

    // The four pictures of the atlas, as their left upper corner.
    private static readonly Vector2 Round = new(0f, 0f), Streak = new(0.5f, 0f), Line = new(0f, 0.5f), Star = new(0.5f, 0.5f);

    private readonly VertexPositionColorTexture[] _corners = new VertexPositionColorTexture[MostQuads * 4], _onHull = new VertexPositionColorTexture[LightQuads * 4];
    private readonly Vector3[] _joints = new Vector3[MostJoints], _grid = new Vector3[HullPatch.Points];
    private readonly bool[] _there = new bool[HullPatch.Points];
    private int _quads, _hullQuads, _arcs;
    private BeamView _lens;
    private float _least;

    /// <summary>Quads that add light, and quads of light on the plating.</summary>
    public VertexPositionColorTexture[] Corners => _corners;
    public VertexPositionColorTexture[] OnHull => _onHull;
    public int Count => _quads;
    public int OnHullCount => _hullQuads;
    public int Arcs => _arcs;

    /// <summary>Told every joint of every arc; for tests.</summary>
    internal Action<Vector3>? OnJoint;

    /// <summary>Answers where a hull is drawn this frame; false when it is not.</summary>
    public delegate bool Frames(HullKind kind, short id, out HullFrame frame);

    /// <summary>Makes the frame's quads.</summary>
    public void Build(HullHitBursts bursts, Frames frames, Vector3 cameraEye, in Matrix view, in Matrix projection, int height, bool simple, bool inside)
    {
        _quads = _hullQuads = _arcs = 0;
        if (bursts.Empty) return;
        _lens = BeamView.From(view, projection, height);
        _least = ThinnestPixels * MathF.Max(1f, height / 1080f);
        if (!simple)
            for (int i = bursts.SpotCount - 1; i >= 0; i--)
            {
                ref readonly var spot = ref bursts.SpotAt(i);
                if (frames(spot.Kind, spot.Id, out var frame) && !frame.Bare)
                    Lie(bursts, spot, frame, frame.Centre - cameraEye);
            }
        for (int i = 0; i < bursts.SparkCount; i++) Fly(bursts, bursts.SparkAt(i), cameraEye, inside);
    }

    // ── sparks ──────────────────────────────────────────────────────────

    private void Fly(HullHitBursts bursts, in HullHitBursts.Spark spark, Vector3 cameraEye, bool inside)
    {
        float age = (float)(bursts.Clock - spark.Born);
        if (age < 0f || age >= spark.Life) return;
        var head = spark.After(age) - cameraEye;
        float light = spark.Light * Seen(head, spark.Own, inside);
        if (light <= 0.004f) return;
        float left = 1f - age / spark.Life, scale = _lens.Pixels(head);
        if (spark.Flash)
        {
            float size = spark.Size * (0.7f + 0.5f * (1f - left)), pixels = size * scale;
            if (pixels < _least) { light *= pixels / _least; size = _least / scale; }
            Card(head, size, HullHitShape.Glowing(0.35f + 0.65f * left) * (light * left), Star);
            Card(head, size * 1.7f, new Vector3(0.75f, 0.28f, 0.07f) * (light * left), Round);
            return;
        }
        float wide = spark.Size * (0.55f + 0.45f * left);
        (wide, float dim) = AtLeast(wide, scale, 0.65f);
        light *= dim;
        // The way it came while the shutter was open, seen from the ship it left.
        float before = MathF.Max(0f, age - Shutter);
        var way = spark.Moving(age) * 0.5f + spark.Moving(before) * 0.5f;
        var tail = head - way * (age - before);
        var to = head - _lens.Eye;
        var along = head - tail;
        var across = Vector3.Cross(along, to);
        float turned = across.Length();
        if (turned > 1e-5f) across /= turned;
        else { across = _lens.Right; along = _lens.Up; }
        // The picture's light sits at 0.6 of its half length and falls off beyond.
        var ahead = Vector3.Cross(to, across);
        ahead.Normalize();
        if (Vector3.Dot(ahead, along) < 0f) ahead = -ahead;
        float half = wide / LineShare;
        head += ahead * half; tail -= ahead * half;
        Quad(ref _quads, _corners, tail + across * half, head + across * half, tail - across * half, head - across * half,
            HullHitShape.Glowing(left) * light, Streak);
    }

    /// <summary>What distance, the eye's nearness and the pilot's view leave of a light.</summary>
    private float Seen(Vector3 at, bool own, bool inside)
    {
        var to = at - _lens.Eye;
        float depth = _lens.Depth(at), distance = to.Length();
        if (depth < 0.5f) return 0f;
        float light = HullHitShape.Far(distance) * EffectLooks.Smooth(1.5f, 6f, distance);
        if (own) light *= inside ? 0.8f * HullHitShape.ClearView(depth / distance) : 0.75f;
        return light;
    }

    /// <summary>A line held at the least width loses light instead of getting thinner.</summary>
    private (float Wide, float Light) AtLeast(float wide, float scale, float share = 1f)
    {
        float least = _least * share / scale;
        return wide >= least ? (wide, 1f) : (least, MathF.Sqrt(wide / least));
    }

    // ── on the hull ─────────────────────────────────────────────────────

    private void Lie(HullHitBursts bursts, in HullHitBursts.Spot spot, in HullFrame frame, Vector3 centre)
    {
        var middle = centre + Vector3.TransformNormal(spot.Patch.At, frame.Turn);
        float seen = Seen(middle, spot.Own, false), scale = _lens.Pixels(middle), reach = spot.Patch.Reach * scale;
        if (seen <= 0.01f || reach < 3f) return;
        var heights = bursts.HeightsOf(spot);
        float since = (float)(bursts.Clock - spot.Hit), all = MathF.Max((float)(spot.Until - spot.Hit), 0.05f), over = Math.Clamp(since / all, 0f, 1f);

        float electric = 0f;
        // Arcs fade in with their size on the screen: a tangle of a few pixels is only noise.
        float detail = EffectLooks.Smooth(5f, 13f, reach);
        if (detail > 0f)
        {
            int arcs = HullHitShape.Arcs(MathF.Min(1f, spot.Strength + 0.2f * bursts.HeatOf(spot))), joints = (int)Math.Clamp(reach / 4.5f, 5f, MostJoints);
            for (int a = 0; a < arcs && _arcs < MostArcs; a++)
                electric += Arc(bursts, spot, heights, frame, centre, a, joints, over, seen * detail);
            electric /= arcs;
        }

        float flash = MathF.Exp(-since * 15f) * (0.6f + 0.4f * spot.Strength), heat = bursts.HeatOf(spot);
        var warm = new Vector3(3.0f, 1.65f, 0.7f) * flash + new Vector3(0.6f, 0.19f, 0.04f) * heat;
        Shine(spot, heights, frame, centre, (warm + HullHitShape.ArcGlow * (0.85f * electric)) * seen);

        // The metal itself glows and cools.
        float size = spot.Unit * (0.20f + 0.12f * spot.Strength);
        if (heat > 0.05f && size * scale > 0.8f)
        {
            var x = Vector3.TransformNormal(spot.Patch.X, frame.Turn) * size; var y = Vector3.TransformNormal(spot.Patch.Y, frame.Turn) * size;
            var at = Nearer(middle + Vector3.TransformNormal(spot.Patch.Normal, frame.Turn) * (spot.Unit * 0.04f), spot.Unit);
            Quad(ref _quads, _corners, at - x - y, at + x - y, at - x + y, at + x + y, HullHitShape.Glowing(heat * 0.9f) * (0.75f * seen * EffectLooks.Smooth(0.05f, 0.3f, heat)), Round);
        }
    }

    /// <summary>Light on the plating round the hit, along the hull's own shape.</summary>
    private void Shine(in HullHitBursts.Spot spot, ReadOnlySpan<float> heights, in HullFrame frame, Vector3 centre, Vector3 light)
    {
        const int Side = HullPatch.Side;
        if (light.X + light.Y + light.Z < 0.02f || _hullQuads + (Side - 1) * (Side - 1) > LightQuads) return;
        for (int j = 0; j < Side; j++)
            for (int i = 0; i < Side; i++)
            {
                _there[j * Side + i] = spot.Patch.Corner(heights, i, j, spot.Unit * 0.03f, out var at);
                _grid[j * Side + i] = Nearer(centre + Vector3.TransformNormal(at, frame.Turn), spot.Unit);
            }
        float cliff = spot.Patch.Reach * 0.8f;
        for (int j = 0; j < Side - 1; j++)
            for (int i = 0; i < Side - 1; i++)
            {
                int k = j * Side + i;
                if (!(_there[k] && _there[k + 1] && _there[k + Side] && _there[k + Side + 1])) continue;
                if (MathF.Abs(heights[k] - heights[k + Side + 1]) > cliff || MathF.Abs(heights[k + 1] - heights[k + Side]) > cliff) continue;
                Quad(ref _hullQuads, _onHull, _grid[k], _grid[k + 1], _grid[k + Side], _grid[k + Side + 1], light, Round, i, j, Side - 1);
            }
    }

    /// <summary>The same place in the picture, a little closer to the eye, so that the hull's fine shape does not cut through it.</summary>
    private Vector3 Nearer(Vector3 at, float unit)
    {
        var to = _lens.Eye - at;
        float distance = MathF.Max(to.Length(), 0.01f);
        return at + to * (MathF.Min(unit * 0.12f, distance * 0.02f) / distance);
    }

    /// <summary>One arc: a jagged line over the hull from near the hit to a place that wanders. It strikes anew some fourteen times a
    /// second and stays away more and more often towards its end. Returns its light.</summary>
    private float Arc(HullHitBursts bursts, in HullHitBursts.Spot spot, ReadOnlySpan<float> heights, in HullFrame frame, Vector3 centre,
        int number, int joints, float over, float seen)
    {
        int own = spot.Seed * 16 + number;
        double beat = bursts.Clock * (13.0 + 2.6 * number) + number * 0.37;
        int strike = (int)beat;
        float since = (float)(beat - strike);
        if (HullHitShape.Chance(own, strike, 1) < 0.10f + 0.62f * over * over) return 0f;
        float light = (0.6f + 0.4f * HullHitShape.Chance(own, strike, 2)) * (1f - 0.6f * since) * (1f - 0.45f * over);

        float angle = MathHelper.TwoPi * (HullHitShape.Chance(own, 7) + number / 3f) + 0.8f * MathF.Sin((float)(bursts.Clock % 1000.0) * (2.3f + number) + own)
            + 1.9f * (HullHitShape.Chance(own, strike / 3, 3) - 0.5f);
        float length = 0.52f + 0.42f * HullHitShape.Chance(own, strike / 2, 4);
        // Not over the hull's edge: a third of a turn on there may be more of it.
        for (int i = 0; i < 2 && !spot.Patch.Surface(heights, 0.45f * MathF.Cos(angle), 0.45f * MathF.Sin(angle), 0f, out _); i++) angle += MathHelper.TwoPi / 3f;
        var way = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
        var beside = new Vector2(-way.Y, way.X);
        var from = way * -0.10f + beside * (0.22f * (HullHitShape.Chance(own, strike / 3, 5) - 0.5f));
        float hop = spot.Unit * 0.16f * HullHitShape.Chance(own, strike, 6);
        int made = 0;
        for (int i = 0; i < joints; i++)
        {
            float s = i / (float)(joints - 1), open = MathF.Sqrt(MathF.Sin(MathF.PI * MathF.Min(s, 0.985f)));
            // Large bends with small ones on them.
            float bend = s * 4f;
            int b = (int)bend;
            float wide = MathHelper.Lerp(HullHitShape.Chance(own, strike, 20 + b), HullHitShape.Chance(own, strike, 21 + b), bend - b) - 0.5f;
            float fine = HullHitShape.Chance(own, strike, 40 + i) - 0.5f, slip = HullHitShape.Chance(own, strike, 70 + i) - 0.5f;
            var p = from + way * (length * (s + slip * 0.5f / joints)) + beside * (length * open * (0.62f * wide + 0.26f * fine));
            if (!spot.Patch.Surface(heights, p.X, p.Y, spot.Unit * 0.05f + hop * MathF.Sin(MathF.PI * s), out var at)) break;
            _joints[made++] = Nearer(centre + Vector3.TransformNormal(at, frame.Turn), spot.Unit);
        }
        if (made < 3) return 0f;
        if (OnJoint is { } note) for (int i = 0; i < made; i++) note(_joints[i]);
        _arcs++;
        // The glow lies in round lights along the arc: a wide band would fold over itself at every bend.
        for (int i = 1; i < made; i += 3)
            Card(_joints[i], spot.Unit * 0.42f, HullHitShape.ArcGlow * (0.42f * light * seen), Round);
        Bolt(made, spot.Unit * (0.030f + 0.016f * spot.Strength), HullHitShape.ArcCore * (light * seen));
        return light;
    }

    /// <summary>Draws <see cref="_joints"/> as one line that faces the eye and gets thinner towards its end.</summary>
    private void Bolt(int count, float wide, Vector3 light)
    {
        Vector3 a = default, b = default, before = default;
        var colour = Vector3.Zero;
        for (int i = 0; i < count; i++)
        {
            var at = _joints[i];
            var along = _joints[Math.Min(i + 1, count - 1)] - _joints[Math.Max(i - 1, 0)];
            var across = Vector3.Cross(along, at - _lens.Eye);
            float turned = across.Length();
            across = turned > 1e-5f ? across / turned : _lens.Right;
            // Where the arc folds back the two sides would change places.
            if (i > 0 && Vector3.Dot(across, before) < 0f) across = -across;
            before = across;
            float s = i / (float)(count - 1);
            var (half, dim) = AtLeast(wide * (1f - 0.55f * s), _lens.Pixels(at));
            across *= half / LineShare * 0.5f;
            var next = light * (dim * (1f - 0.75f * s * s * s));
            if (i > 0) Quad(ref _quads, _corners, a, at + across, b, at - across, colour, next, Line + new Vector2(0.25f, 0f));
            (a, b, colour) = (at + across, at - across, next);
        }
    }

    // ── quads ───────────────────────────────────────────────────────────

    private void Card(Vector3 at, float half, Vector3 light, Vector2 picture)
    {
        Vector3 x = _lens.Right * half, y = _lens.Up * half;
        Quad(ref _quads, _corners, at - x + y, at + x + y, at - x - y, at + x - y, light, picture);
    }

    private static Color Packed(Vector3 light) => new(light.X / HullHitShape.Brightest, light.Y / HullHitShape.Brightest, light.Z / HullHitShape.Brightest, 1f);

    /// <summary>A part of a grid of <paramref name="cells"/> x <paramref name="cells"/> quads that share one picture.</summary>
    private static void Quad(ref int quads, VertexPositionColorTexture[] into, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 light, Vector2 picture,
        int i = 0, int j = 0, int cells = 1)
    {
        if ((quads + 1) * 4 > into.Length) return;
        var colour = Packed(light);
        float step = 0.5f / cells;
        var from = picture + new Vector2(i * step, j * step);
        int v = quads++ * 4;
        into[v] = new(a, colour, from); into[v + 1] = new(b, colour, from + new Vector2(step, 0f));
        into[v + 2] = new(c, colour, from + new Vector2(0f, step)); into[v + 3] = new(d, colour, from + new Vector2(step, step));
    }

    /// <summary>A piece of a line: the picture changes only across, the light along.</summary>
    private static void Quad(ref int quads, VertexPositionColorTexture[] into, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 near, Vector3 far, Vector2 picture)
    {
        if ((quads + 1) * 4 > into.Length) return;
        Color one = Packed(near), two = Packed(far);
        int v = quads++ * 4;
        var low = picture + new Vector2(0f, 0.5f);
        into[v] = new(a, one, picture); into[v + 1] = new(b, two, picture); into[v + 2] = new(c, one, low); into[v + 3] = new(d, two, low);
    }
}
