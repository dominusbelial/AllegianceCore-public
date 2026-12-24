using System;
using System.Collections.Generic;
using Allegiance.ClientCore.State;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>FX3 — one mining beam to draw, relative to the camera's origin.</summary>
/// <param name="Nose">Where the beam leaves the drawn hull.</param>
/// <param name="End">The place on the rock, or native's tip (<c>trekigc.cpp:2277</c>) when nothing is touched.</param>
/// <param name="Cut">The last place touched on a rock: sparks and dust come from there.</param>
/// <param name="Normal">The rock's surface at <paramref name="Cut"/>; zero if there was none yet.</param>
/// <param name="ShipRadius">Half the hull's length.</param>
/// <param name="Active">False once mining has stopped and the beam has gone out: only the sparks and the dust already in flight are left.</param>
/// <param name="Touches">The beam meets a drawn rock now.</param>
/// <param name="Since">Game seconds at which this ship began to mine.</param>
/// <param name="Light">How far the beam is lit: it comes up and goes out over a moment instead of a single picture.</param>
/// <param name="Until">Game seconds of the last frame with a touch; nothing is thrown out after it.</param>
public readonly record struct MiningBeam(short ShipId, Vector3 Nose, Vector3 End, Vector3 Cut, Vector3 Normal, float ShipRadius,
    bool Active, bool Touches, double Since, double Until, float Light = 1f);

/// <summary>FX3 — the camera as the beam needs it. <paramref name="PixelScale"/> is the size in pixels of one unit at a
/// distance of one unit.</summary>
public readonly record struct BeamView(Vector3 Eye, Vector3 Right, Vector3 Up, Vector3 Backward, float PixelScale, int Height)
{
    public static BeamView From(in Matrix view, in Matrix projection, int height)
    {
        var axes = CameraAxes.From(view);
        return new(-(axes.Right * view.M41 + axes.Up * view.M42 + axes.Backward * view.M43), axes.Right, axes.Up, axes.Backward,
            projection.M22 * height * 0.5f, height);
    }

    public float Depth(Vector3 at) => -Vector3.Dot(at - Eye, Backward);

    /// <summary>Pixels per unit at a place.</summary>
    public float Pixels(Vector3 at) => PixelScale / MathF.Max(Depth(at), 1f);
}

/// <summary>FX3 — the mining beam's looks as quads: no graphics device, no state and no chance. Everything follows from the game
/// clock, the ship's id and the two ends, so a second VR eye and a repeated frame show the same picture.</summary>
public sealed class MiningBeamShape
{
    /// <summary>The thinnest a beam is ever drawn, in pixels of a picture 1080 pixels high.</summary>
    public const float ThinnestPixels = 1.5f;

    /// <summary>A beam's texture shows its bright line on this share of the quad's width.</summary>
    internal const float LineShare = 1f / 3f;

    private const int MostJoints = 96;

    /// <summary>Quads one beam may need: four threads, a dot at their sharp bends, the line and what flies off.</summary>
    public const int MostQuads = 640;

    // The four pictures of the atlas, as their left upper corner.
    internal static readonly Vector2 Glow = new(0f, 0f), Dust = new(0.5f, 0f), Line = new(0f, 0.5f), Spark = new(0.5f, 0.5f);

    private readonly VertexPositionColorTexture[] _corners;
    private BeamView _lens;
    private double _now;
    private float _fade, _lit;

    public MiningBeamShape(int quads) => _corners = new VertexPositionColorTexture[quads * 4];

    public VertexPositionColorTexture[] Corners => _corners;
    public int Quads { get; private set; }
    public void Clear() => Quads = 0;
    public bool Full => Quads + MostQuads > _corners.Length / 4;

    /// <summary>How wide a beam's bright line is on the ship's scale, in units.</summary>
    public static float LineUnits(float shipRadius) => Math.Clamp(shipRadius * 0.045f, 0.6f, 2.0f);

    /// <summary>The width of a line on the screen: it follows distance and picture height, and stops getting thinner at
    /// <see cref="ThinnestPixels"/>. Taller pictures get the same share of their height; small ones never less than those pixels.</summary>
    /// <returns>The width in pixels, and how much of its light is left: a line held at the least width gets dimmer instead of thinner,
    /// but keeps enough to be found.</returns>
    public static (float Pixels, float Light) LineWidth(float units, float pixelsPerUnit, int height)
    {
        float wanted = units * pixelsPerUnit, least = ThinnestPixels * MathF.Max(1f, height / 1080f);
        return wanted >= least ? (wanted, 1f) : (least, MathF.Max(0.45f, MathF.Sqrt(wanted / least)));
    }

    /// <summary>What distance leaves of a beam: all of it up to 3,500 units, nothing from 9,000 on. Native's own bolt grows dim
    /// too, by its size on the screen (<c>effect/efgeo.cpp:926-933</c>).</summary>
    public static float Fade(float distance) => 1f - EffectLooks.Smooth(3500f, 9000f, distance);

    private readonly record struct Colours(Vector3 Core, Vector3 Glow, Vector3 Heat);
    private static readonly Colours Arc = new(new(0.80f, 0.93f, 1.00f), new(0.22f, 0.50f, 1.00f), new(1.00f, 0.62f, 0.30f));
    private static readonly Colours Drill = new(new(1.00f, 0.94f, 0.74f), new(1.00f, 0.58f, 0.14f), new(1.00f, 0.50f, 0.16f));

    /// <summary>Add one beam.</summary>
    public void Add(MiningBeamLook look, in MiningBeam beam, in BeamView view, double now, EffectsDetail detail)
    {
        if (look == MiningBeamLook.Classic || Full) return;
        _lens = view; _now = now; _lit = 1f;
        var middle = (beam.Nose + beam.End) * 0.5f;
        float distance = (middle - view.Eye).Length();
        _fade = Fade(distance);
        float length = (beam.End - beam.Nose).Length();
        if (_fade <= 0f || view.Depth(middle) < -(length + beam.ShipRadius * 2f)) return;
        var colours = look == MiningBeamLook.Arc ? Arc : Drill;
        float unit = LineUnits(beam.ShipRadius);
        bool simple = detail == EffectsDetail.Low, cut = beam.Normal != Vector3.Zero;

        // Matter first: the light lies over it.
        if (cut && !simple) ThrowDust(beam, unit, detail == EffectsDetail.High ? 14 : 8, look == MiningBeamLook.Drill ? 1.25f : 1f);
        if (beam.Active)
        {
            _lit = beam.Light;
            if (length > 0.01f) Beam(look, beam, colours, unit, length, detail);
            Ends(look, beam, colours, unit);
            _lit = 1f;
        }
        if (cut && !simple) ThrowSparks(beam, unit, (detail == EffectsDetail.High ? 30 : 16) + (look == MiningBeamLook.Drill ? 6 : 0));
    }

    // ── the beam ────────────────────────────────────────────────────────

    private void Beam(MiningBeamLook look, in MiningBeam beam, in Colours colours, float unit, float length, EffectsDetail detail)
    {
        var along = (beam.End - beam.Nose) / length;
        var side = Vector3.Normalize(Vector3.Cross(MathF.Abs(along.Y) > 0.9f ? Vector3.UnitX : Vector3.UnitY, along));
        var up = Vector3.Cross(along, side);
        int own = beam.ShipId * 7919;
        bool simple = detail == EffectsDetail.Low, touches = beam.Touches, arc = look == MiningBeamLook.Arc;
        float breath = 0.90f + 0.10f * Wave(arc ? 11.3 : 4.1, own);
        // Without a rock the light runs out towards the tip instead of ending in the open.
        float Ending(float s) => touches ? 1f : 1f - EffectLooks.Smooth(0.45f, 1f, s);

        // Soft light around everything, then the line itself.
        // No more joints than the picture can show: one in about five pixels.
        float seen = length * _lens.Pixels((beam.Nose + beam.End) * 0.5f) / 5f;
        int steps = simple ? 6 : (int)Math.Clamp(seen, 6f, detail == EffectsDetail.High ? 48f : 18f);
        for (int pass = 0; pass < 2; pass++)
        {
            var colour = pass == 0 ? colours.Glow * (arc ? 0.42f : 0.50f) : colours.Core;
            float width = pass == 0 ? unit * (arc ? 7f : 8f) : unit * (arc ? 0.85f : 1.15f);
            var last = default(Rail);
            for (int i = 0; i <= steps; i++)
            {
                float s = EffectLooks.Smooth(0f, 1f, i / (float)steps);   // closer together at the ends
                var at = beam.Nose + along * (length * s);
                float light = breath * Ending(s);
                if (arc)
                    at += (side * Wave(13.7, own + 1, s * 9f) + up * Wave(17.1, own + 2, s * 11f)) * (MathF.Sin(MathF.PI * s) * MathF.Min(unit * 0.55f, length * 0.03f));
                else
                    // Pulses of light that travel to the rock, evenly in units whatever the beam's length.
                    light *= 0.74f + 0.40f * MathF.Pow(0.5f + 0.5f * Wave(-13.0, own, s * length * 0.16f), 3f);
                // The soft light has round ends, not cut ones; the lamps at nose and rock lie over them.
                if (pass == 0)
                {
                    float end = MathF.Min(MathF.Min(s, 1f - s) * length / MathF.Min(unit * 6f, length * 0.4f), 1f);
                    light *= end * end * (3f - 2f * end);
                }
                Strip(ref last, i, at, along, pass == 0 ? width * (0.35f + 0.65f * light / (breath * 1.2f)) : width, colour * light);
            }
        }

        int threads = simple ? 1 : arc ? (detail == EffectsDetail.High ? 4 : 3) : 2;
        int joints = (int)Math.Min(Math.Max(seen, 6f), simple ? 10f : detail == EffectsDetail.High ? MostJoints : 40f);
        float reach = MathF.Min(beam.ShipRadius * (arc ? 0.20f : 0.11f), length * (arc ? 0.22f : 0.14f));
        // From far away the threads lie inside the line's own least width.
        if (reach * _lens.Pixels((beam.Nose + beam.End) * 0.5f) < ThinnestPixels) threads = 0;
        for (int t = 0; t < threads; t++)
        {
            int seed = own + 31 * (t + 1);
            float flicker = arc ? 0.55f + 0.45f * Wave(7.0 + 2.3 * t, seed) * Wave(3.1 + t, seed + 5) : 0.85f;
            for (int i = 0; i <= joints; i++)
            {
                float s = i / (float)joints;
                float open = MathF.Sqrt(MathF.Sin(MathF.PI * MathF.Min(s, 0.999f)));
                float x, y;
                if (arc)
                {
                    // Sums of waves that run along the thread: it writhes, but never jumps like native's new shape per frame.
                    float a = s * (4f + t) * MathF.Min(length / 25f, 2.2f);
                    x = 0.62f * Wave(5.1 + t, seed + 1, a) + 0.38f * Wave(-11.9, seed + 2, a * 2.7f) + 0.13f * Wave(23.0, seed + 6, a * 4.3f);
                    y = 0.62f * Wave(-4.3 - t, seed + 3, a) + 0.38f * Wave(9.7, seed + 4, a * 2.3f) + 0.13f * Wave(-27.0, seed + 7, a * 4.0f);
                    open = MathHelper.Lerp(open, 1f, s * 0.35f);   // they grope around on the rock
                }
                else
                {
                    float turn = Phase(-7.5) + s * length * 0.22f + t * MathF.PI;
                    x = MathF.Cos(turn); y = MathF.Sin(turn);
                }
                var at = beam.Nose + along * (length * s) + (side * x + up * y) * (reach * open);
                Joint(at, unit * 0.42f, Vector3.Lerp(colours.Glow, colours.Core, 0.45f) * (0.80f * flicker * Ending(s) * (1f - EffectLooks.Smooth(0.93f, 1f, s))), i == joints);
            }
            Thread(unit * 0.42f);
        }
    }

    private struct Rail { public Vector3 A, B; public Color Colour; }

    /// <summary>One more joint of a line that faces the camera.</summary>
    private void Strip(ref Rail last, int joint, Vector3 at, Vector3 along, float width, Vector3 light)
    {
        float scale = _lens.Pixels(at);
        var (pixels, left) = LineWidth(width, scale, _lens.Height);
        var across = Vector3.Cross(along, at - _lens.Eye);
        float size = across.Length();
        // Seen along its length a line has no side to turn to the camera.
        across = size > 1e-4f ? across / size : _lens.Right;
        across *= pixels / scale * 0.5f / LineShare;
        var next = new Rail { A = at + across, B = at - across, Colour = Lit(light * left * Near(at, 2f, 9f)) };
        if (joint > 0) Piece(last, next);
        last = next;
    }

    /// <summary>The middle of the picture along the line: it only changes across.</summary>
    private void Piece(in Rail a, in Rail b)
        => Quad(a.A, b.A, a.B, b.B, a.Colour, b.Colour, a.Colour, b.Colour, Line + new Vector2(0.25f, 0f), 0f);

    // The thread that is being drawn: its joints, their light, and which way is across from each to the next.
    private readonly (Vector3 At, Vector3 Light, Vector3 Across)[] _thread = new (Vector3, Vector3, Vector3)[MostJoints + 1];
    private int _threadJoints;

    /// <summary>One more joint of the thread. Where a thread folds towards the camera its joints lie closer together than it is wide and
    /// would burst into a star, so those are left out.</summary>
    private void Joint(Vector3 at, float width, Vector3 light, bool ends)
    {
        if (_threadJoints > 0)
        {
            ref var last = ref _thread[_threadJoints - 1];
            var to = at - _lens.Eye;
            var across = Vector3.Cross(at - last.At, to) / MathF.Max(to.Length(), 0.01f);
            float seen = across.Length(), scale = _lens.Pixels(at);
            if (seen < LineWidth(width, scale, _lens.Height).Pixels / scale * (ends ? 0.05f : 0.8f)) return;
            last.Across = across / seen;
        }
        _thread[_threadJoints++] = (at, light, default);
    }

    /// <summary>Draws the thread. It keeps its width whichever way it runs; a sharp bend is a round dot between two ends that fade.</summary>
    private void Thread(float width)
    {
        float open = 1f;   // how straight the thread runs through the joint at which the next piece starts
        for (int i = 0; i + 1 < _threadJoints; i++)
        {
            ref readonly var from = ref _thread[i];
            ref readonly var to = ref _thread[i + 1];
            var after = i + 2 < _threadJoints ? to.Across : from.Across;
            var before = i > 0 ? _thread[i - 1].Across : from.Across;
            float straight = EffectLooks.Smooth(0.35f, 0.92f, Vector3.Dot(from.Across, after));
            Piece(Side(from.At, from.Light * open, Vector3.Lerp(from.Across, before + from.Across, open), width),
                Side(to.At, to.Light * straight, Vector3.Lerp(from.Across, from.Across + after, straight), width));
            if (straight < 0.99f)
            {
                float scale = _lens.Pixels(to.At);
                var (pixels, left) = LineWidth(width, scale, _lens.Height);
                // The round picture has half its light at 0.3 of its radius.
                float radius = pixels / scale * 0.5f / 0.3f;
                Flat(to.At, _lens.Right * radius, _lens.Up * radius, Lit(to.Light * (left * Near(to.At, 2f, 9f) * (1f - straight))), Glow);
            }
            open = straight;
        }
        _threadJoints = 0;
    }

    private Rail Side(Vector3 at, Vector3 light, Vector3 across, float width)
    {
        float scale = _lens.Pixels(at);
        var (pixels, left) = LineWidth(width, scale, _lens.Height);
        across *= pixels / scale * 0.5f / LineShare / MathF.Max(across.Length(), 1e-4f);
        return new Rail { A = at + across, B = at - across, Colour = Lit(light * left * Near(at, 2f, 9f)) };
    }

    // ── nose and contact ────────────────────────────────────────────────

    private void Ends(MiningBeamLook look, in MiningBeam beam, in Colours colours, float unit)
    {
        int own = beam.ShipId * 7919;
        float shiver = 0.86f + 0.14f * Wave(21.0, own + 8) * Wave(8.7, own + 9);
        // The nose: calm, small, a little in front of the hull it sits on.
        Lamp(beam.Nose, unit * 3.4f, 2.2f, colours.Glow * (0.65f * shiver), unit);
        Lamp(beam.Nose, unit * 1.3f, 1.4f, colours.Core * 0.85f, unit);
        if (!beam.Touches) return;
        // The rock glows where it is cut: a hot patch lying on its surface, and light in front of it.
        float heat = 0.80f + 0.20f * Wave(6.3, own + 10) * Wave(14.9, own + 11);
        var side = Vector3.Normalize(Vector3.Cross(MathF.Abs(beam.Normal.Y) > 0.9f ? Vector3.UnitX : Vector3.UnitY, beam.Normal));
        var up = Vector3.Cross(beam.Normal, side);
        var on = beam.End + beam.Normal * (unit * 0.35f);
        float patch = unit * (look == MiningBeamLook.Drill ? 8.5f : 7.0f);
        // Drawn nearer to the eye and smaller by as much: the same picture, but no edge where a neighbouring face of the rock rises.
        float nearer = Nearer(on, unit * 5f);
        Flat(_lens.Eye + (on - _lens.Eye) * nearer, side * (patch * nearer), up * (patch * nearer), Lit(colours.Heat * (0.85f * heat)), Glow);
        Lamp(beam.End, unit * 5.0f, 5.0f, Vector3.Lerp(colours.Glow, colours.Heat, 0.45f) * (0.55f * heat), unit * 5f);
        Lamp(beam.End, unit * 2.4f, 2.6f, Vector3.Lerp(colours.Core, colours.Heat, 0.25f) * shiver, unit * 5f);
    }

    /// <summary>A round light that faces the camera, moved towards it so that the surface behind does not cut it in two. It never
    /// gets smaller than <paramref name="least"/> pixels (at 1080).</summary>
    private void Lamp(Vector3 at, float radius, float least, Vector3 light, float lift)
    {
        float scale = _lens.Pixels(at), pixels = radius * scale, bound = least * MathF.Max(1f, _lens.Height / 1080f);
        if (pixels < bound) { light *= MathF.Max(0.5f, pixels / bound); radius = bound / scale; }
        var to = _lens.Eye - at;
        float distance = to.Length();
        if (distance < 0.5f) return;
        float nearer = Nearer(at, lift);
        at = _lens.Eye - to * nearer;
        radius *= nearer;
        Flat(at, _lens.Right * radius, _lens.Up * radius, Lit(light * Near(at, 3f, 14f)), Glow);
    }

    /// <summary>The share of a place's distance that is left when it moves <paramref name="lift"/> units towards the eye.</summary>
    private float Nearer(Vector3 at, float lift) => 1f - MathF.Min(lift / MathF.Max((at - _lens.Eye).Length(), 0.01f), 0.3f);

    // ── what flies off ──────────────────────────────────────────────────

    /// <summary>The life of one bit of a stream: each place in the stream throws a new one as soon as the last is gone. False when
    /// its birth lies outside the time this ship cut the rock.</summary>
    private bool Born(in MiningBeam beam, int place, float shortest, float longest, out float age, out float life, out uint seed)
    {
        uint fixedSeed = Hash((uint)beam.ShipId * 2654435761u + (uint)place * 40503u);
        life = MathHelper.Lerp(shortest, longest, Part(fixedSeed, 0));
        double turns = _now / life + Part(fixedSeed, 1);
        double number = Math.Floor(turns);
        age = (float)((turns - number) * life);
        seed = Hash(fixedSeed ^ (uint)(long)number);
        double born = _now - age;
        return born >= beam.Since && born <= beam.Until;
    }

    /// <summary>A direction away from the rock, in a wide cone.</summary>
    private static Vector3 Away(Vector3 normal, uint seed, float width)
    {
        float turn = Part(seed, 2) * MathHelper.TwoPi, flat = Part(seed, 3) * 2f - 1f, round = MathF.Sqrt(1f - flat * flat);
        return Vector3.Normalize(normal + new Vector3(round * MathF.Cos(turn), round * MathF.Sin(turn), flat) * width);
    }

    private void ThrowSparks(in MiningBeam beam, float unit, int count)
    {
        float scale = _lens.Pixels(beam.Cut);
        if (unit * 0.5f * scale < 0.35f) return;   // less than a pixel each
        float seen = EffectLooks.Smooth(0.35f, 0.9f, unit * 0.5f * scale);
        for (int i = 0; i < count; i++)
        {
            if (!Born(beam, i, 0.35f, 1.05f, out float age, out float life, out uint seed)) continue;
            var way = Away(beam.Normal, seed, 0.85f);
            float speed = unit * MathHelper.Lerp(16f, 58f, Part(seed, 4)), t = age / life;
            const float Drag = 2.4f;
            float gone = (1f - MathF.Exp(-Drag * age)) / Drag, now = speed * MathF.Exp(-Drag * age);
            var at = beam.Cut + way * (speed * gone);
            var across = Vector3.Cross(way, at - _lens.Eye);
            float size = across.Length();
            across = size > 1e-4f ? across / size : _lens.Up;
            float thick = MathF.Max(unit * 0.30f, 0.9f * MathF.Max(1f, _lens.Height / 1080f) / scale);
            float tail = MathF.Max(thick, now * 0.06f + unit * 0.35f);
            // White-hot, then orange, then dark red.
            var colour = t < 0.35f ? Vector3.Lerp(new(1f, 0.95f, 0.78f), new(1f, 0.62f, 0.22f), t / 0.35f)
                : Vector3.Lerp(new(1f, 0.62f, 0.22f), new(0.55f, 0.10f, 0.02f), (t - 0.35f) / 0.65f);
            Flat(at, way * tail, across * thick, Lit(colour * ((1f - t * t) * seen * Near(at, 3f, 14f))), Spark);
        }
    }

    private void ThrowDust(in MiningBeam beam, float unit, int count, float amount)
    {
        float seen = _fade * EffectLooks.Smooth(3f, 9f, unit * 5f * _lens.Pixels(beam.Cut));
        if (seen <= 0f) return;
        for (int i = 0; i < count; i++)
        {
            if (!Born(beam, 100 + i, 2.2f, 3.8f, out float age, out float life, out uint seed)) continue;
            float t = age / life;
            var way = Away(beam.Normal, seed, 0.8f);
            var at = beam.Cut + way * (unit * (1.5f + MathHelper.Lerp(3.2f, 6.5f, Part(seed, 4)) * age));
            float size = unit * MathHelper.Lerp(2.4f, 9.0f, MathF.Sqrt(t)), turn = Part(seed, 5) * MathHelper.TwoPi + (Part(seed, 6) - 0.5f) * age;
            float hides = 0.44f * amount * seen * MathF.Min(t * 6f, 1f) * (1f - t) * Near(at, 8f, 30f);
            // Young dust is lit by the cut, old dust is grey.
            var colour = Vector3.Lerp(new(0.88f, 0.62f, 0.42f), new(0.42f, 0.39f, 0.36f), MathF.Min(t * 2.2f, 1f)) * hides;
            var a = (_lens.Right * MathF.Cos(turn) + _lens.Up * MathF.Sin(turn)) * size;
            var b = (_lens.Up * MathF.Cos(turn) - _lens.Right * MathF.Sin(turn)) * size;
            Flat(at, a, b, new Color(colour.X, colour.Y, colour.Z, hides), Dust);
        }
    }

    // ── small parts ─────────────────────────────────────────────────────

    private Color Lit(Vector3 light)
    {
        light *= _fade * _lit;
        return new Color(light.X, light.Y, light.Z, 0f);   // no alpha: light hides nothing
    }

    private float Near(Vector3 at, float gone, float full) => EffectLooks.Smooth(gone, full, (at - _lens.Eye).Length());

    /// <summary>An angle that turns at a rate, exact in a long match.</summary>
    private float Phase(double rate) => (float)(_now * rate % (Math.PI * 2));

    private float Wave(double rate, int seed, float shift = 0f) => MathF.Sin(Phase(rate) + shift + Part(Hash((uint)seed), 0) * MathHelper.TwoPi);

    private static uint Hash(uint h)
    {
        h ^= h >> 16; h *= 0x7feb352du; h ^= h >> 15; h *= 0x846ca68bu; h ^= h >> 16;
        return h;
    }

    /// <summary>One of several independent numbers from 0 to 1 that belong to a seed.</summary>
    private static float Part(uint seed, uint which) => (Hash(seed + which * 0x9E3779B9u) & 0xFFFFFF) / (float)0x1000000;

    private void Flat(Vector3 at, Vector3 a, Vector3 b, Color colour, Vector2 picture)
        => Quad(at - a + b, at + a + b, at - a - b, at + a - b, colour, colour, colour, colour, picture, 0.5f);

    private void Quad(Vector3 leftUp, Vector3 rightUp, Vector3 leftDown, Vector3 rightDown, Color lu, Color ru, Color ld, Color rd, Vector2 picture, float wide)
    {
        int at = Quads * 4;
        if (at + 4 > _corners.Length) return;
        _corners[at] = new(leftUp, lu, picture);
        _corners[at + 1] = new(rightUp, ru, picture + new Vector2(wide, 0f));
        _corners[at + 2] = new(leftDown, ld, picture + new Vector2(0f, 0.5f));
        _corners[at + 3] = new(rightDown, rd, picture + new Vector2(wide, 0.5f));
        Quads++;
    }
}

/// <summary>FX3 — remembers for each miner since when it has been cutting and where it touched last, so that sparks and dust
/// can drift on for a moment after the beam has gone. It never starts a beam; the last light of one takes
/// <see cref="GoesOut"/> to go out. World positions; fixed size.</summary>
public sealed class MiningBeamTracker
{
    /// <summary>The longest life of anything thrown out.</summary>
    public const double Drift = 3.8;

    /// <summary>Seconds in which a beam comes up to its full light, and in which it goes out.</summary>
    public const double ComesUp = 0.12, GoesOut = 0.18;

    /// <summary>A pause shorter than this is no new start: the mining bit can miss an update.</summary>
    private const double Pause = 0.25;

    private struct Slot
    {
        public bool Used;
        public double Seen;
        public MiningBeam Beam;
    }

    private readonly Slot[] _slots = new Slot[MiningBoltRenderer.MaxBolts];

    public void Reset() => Array.Clear(_slots);

    /// <summary>A beam that is drawn in this frame.</summary>
    public void Report(short ship, Vector3 nose, Vector3 end, Vector3 normal, float shipRadius, double now)
    {
        int at = -1;
        for (int i = 0; i < _slots.Length && at < 0; i++) if (_slots[i].Used && _slots[i].Beam.ShipId == ship) at = i;
        bool goesOn = at >= 0 && now >= _slots[at].Seen && now - _slots[at].Seen <= Pause;
        for (int i = 0; i < _slots.Length && at < 0; i++) if (!_slots[i].Used || Over(_slots[i], now)) at = i;
        if (at < 0) return;
        bool touches = normal != Vector3.Zero;
        var old = goesOn ? _slots[at].Beam : new MiningBeam(ship, default, default, default, default, 0f, true, false, now, double.MinValue);
        _slots[at] = new Slot
        {
            Used = true, Seen = now,
            Beam = old with
            {
                Nose = nose, End = end, ShipRadius = shipRadius, Touches = touches,
                Cut = touches ? end : old.Cut, Normal = touches ? normal : old.Normal, Until = touches ? now : old.Until,
            },
        };
    }

    private static bool Over(in Slot slot, double now) => now < slot.Seen || (now - slot.Seen >= GoesOut && now - slot.Beam.Until > Drift);

    /// <summary>Everything to draw now, relative to <paramref name="eye"/>: the beams reported at this moment, and what the
    /// others have left in flight.</summary>
    public void Gather(double now, Vector3 eye, List<MiningBeam> into)
    {
        into.Clear();
        for (int i = 0; i < _slots.Length; i++)
        {
            ref var slot = ref _slots[i];
            if (!slot.Used) continue;
            if (Over(slot, now)) { slot.Used = false; continue; }
            var beam = slot.Beam;
            double quiet = now - slot.Seen;
            bool active = quiet < GoesOut;
            // Some light from the first picture on, so that a beam does not start late.
            float light = EffectLooks.Smooth(-0.05f, (float)ComesUp, (float)(slot.Seen - beam.Since)) * (1f - EffectLooks.Smooth(0f, (float)GoesOut, (float)quiet));
            into.Add(beam with { Nose = beam.Nose - eye, End = beam.End - eye, Cut = beam.Cut - eye, Active = active, Touches = beam.Touches && active, Light = light });
        }
    }
}
