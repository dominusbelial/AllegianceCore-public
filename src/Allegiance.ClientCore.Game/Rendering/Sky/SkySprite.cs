using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Vec = System.Numerics.Vector3;

namespace Allegiance.ClientCore.MonoGame.Rendering.Sky;

/// <summary>What stands above a storm for a moment. They come mixed.</summary>
[Flags]
internal enum SkySpriteForms { None = 0, Columns = 1, Carrots = 2, Jellyfish = 4 }

/// <summary>
/// The red lights that stand high above a thunderstorm for a moment after a stroke ("sprites"): thin columns, carrots with roots, and jellyfish
/// with a bell and tentacles. Asked for by the owner on 2026-12-30, "give it some combinations". Every one is different.
/// </summary>
internal sealed class SkySprite
{
    /// <summary>Seconds after the stroke's last flicker; the lower strands follow the upper part.</summary>
    public const float Delay = 0.09f, StrandsLater = 0.05f;
    private const float Rise = 0.04f, Fall = 0.42f;
    public const float Lasts = Delay + StrandsLater + Rise + 5.5f * Fall;

    public required SkySpriteForms Forms { get; init; }
    /// <summary>The bells, stems and halo; then the strands below. Triangles with their colour; positions are directions from the viewer.</summary>
    public required VertexPositionColorTexture[] Upper { get; init; }
    public required VertexPositionColorTexture[] Strands { get; init; }

    /// <param name="after">Seconds since the stroke's last flicker.</param>
    public static float Light(float after, bool strands)
    {
        float t = after - Delay - (strands ? StrandsLater : 0f);
        return t <= 0f ? 0f : Math.Min(1f, t / Rise) * MathF.Exp(-Math.Max(0f, t - Rise) / Fall);
    }

    /// <summary>Alone a little more often than mixed.</summary>
    public static SkySpriteForms Pick(Random random) => random.Next(20) switch
    {
        < 5 => SkySpriteForms.Columns,
        < 8 => SkySpriteForms.Carrots,
        < 11 => SkySpriteForms.Jellyfish,
        < 15 => SkySpriteForms.Jellyfish | SkySpriteForms.Columns,
        < 18 => SkySpriteForms.Carrots | SkySpriteForms.Columns,
        < 19 => SkySpriteForms.Jellyfish | SkySpriteForms.Carrots,
        _ => SkySpriteForms.Jellyfish | SkySpriteForms.Carrots | SkySpriteForms.Columns,
    };

    private static readonly Vector3 Red = new(1.0f, 0.20f, 0.17f), Pink = new(1.0f, 0.50f, 0.46f), Violet = new(0.46f, 0.20f, 0.72f);

    /// <param name="storm">Where the flash was.</param>
    /// <param name="size">Height of a whole sprite, in radians.</param>
    public static SkySprite Make(Vec storm, SkySpriteForms forms, float size, Random random)
    {
        var up = Math.Abs(storm.Z) > 0.92f ? Vec.UnitX : Vec.UnitZ;
        up = Vec.Normalize(up - storm * Vec.Dot(up, storm));
        var right = Vec.Cross(up, storm);
        // The storm's top is the bottom of the picture; x and y count in sprite heights.
        Vector3 Place(Vector2 p)
        {
            var d = Vec.Normalize(storm + (right * p.X + up * (p.Y + 0.25f)) * size);
            return new Vector3(d.X, d.Y, d.Z);
        }
        List<VertexPositionColorTexture> upper = [], strands = [];
        float Range(float low, float high) => low + (high - low) * random.NextSingle();

        bool jelly = forms.HasFlag(SkySpriteForms.Jellyfish), carrots = forms.HasFlag(SkySpriteForms.Carrots), columns = forms.HasFlag(SkySpriteForms.Columns);
        if (jelly)
        {
            float x = carrots || columns ? Range(-0.25f, 0.25f) : 0f, scale = Range(0.85f, 1.1f);
            Jelly(new Vector2(x, 0.95f), scale);
            // Sometimes a small one beside the large one.
            if (random.Next(3) == 0) Jelly(new Vector2(x + (random.Next(2) * 2 - 1) * Range(0.62f, 0.80f), Range(0.80f, 1.10f)), scale * Range(0.40f, 0.60f));
        }
        if (carrots)
            for (int i = 0, n = jelly ? 2 : 2 + random.Next(3); i < n; i++) Carrot(Spread(i, n, jelly ? 0.95f : 0.55f), Range(0.55f, 1f));
        if (columns)
        {
            int n = jelly || carrots ? 4 + random.Next(4) : 6 + random.Next(7);
            float wide = jelly || carrots ? 1.15f : Range(0.45f, 0.85f);
            for (int i = 0; i < n; i++) Column(Spread(i, n, wide), Range(0.35f, 0.85f), Range(0.55f, 0.85f), Range(0.45f, 1f));
        }
        if (random.NextDouble() < 0.35) Glow(new Vector2(0f, 1.38f), 0.85f, 0.09f, Red * 0.12f);
        return new SkySprite { Forms = forms, Upper = [.. upper], Strands = [.. strands] };

        float Spread(int i, int n, float wide) => wide * ((i + 0.5f) / n * 2f - 1f) + Range(-0.4f, 0.4f) * wide / n;

        // A thin straight pillar with a few brighter beads.
        void Column(float x, float length, float middle, float light)
        {
            float lean = Range(-0.03f, 0.03f);
            var line = new Vector2[9];
            for (int i = 0; i < line.Length; i++) line[i] = new(x + lean * (i / 8f - 0.5f) + Range(-0.002f, 0.002f), middle + length * (0.5f - i / 8f));
            Strand(upper, line, s => 0.015f * (0.7f + 0.3f * MathF.Sin(MathF.PI * s)), s => Vector3.Lerp(Pink, Vector3.Lerp(Red, Violet, s), Math.Min(1f, 0.35f + s)) * (1.0f * light * MathF.Pow(MathF.Sin(MathF.PI * Math.Clamp(s, 0f, 1f)), 0.7f)));
            for (int i = random.Next(3); i > 0; i--) { float s = Range(0.25f, 0.85f); Glow(new Vector2(x + lean * (s - 0.5f), middle + length * (0.5f - s)), 0.016f, 0.022f, Pink * (0.5f * light)); }
        }

        // A stem, short branches that open upward, roots that thin out below.
        void Carrot(float x, float scale)
        {
            float top = Range(0.80f, 0.95f), foot = top - 0.42f * scale;
            var stem = Line(new Vector2(x, top), new Vector2(x + Range(-0.03f, 0.03f), foot), 0.02f, 10);
            Strand(upper, stem, s => scale * (0.045f - 0.030f * s) * (0.6f + 0.4f * MathF.Sin(MathF.PI * Math.Min(1f, s * 1.5f + 0.15f))), s => Vector3.Lerp(Pink, Red, s) * (0.60f * Math.Min(1f, 5f * s + 0.1f)));
            Glow(new Vector2(x, top - 0.10f * scale), 0.12f * scale, 0.15f * scale, Red * 0.30f);
            for (int i = 0, n = 5 + random.Next(4); i < n; i++)
            {
                float side = Spread(i, n, 1f), from = Range(0.02f, 0.16f) * scale;
                Strand(upper, Curve(new Vector2(x, top - from), new Vector2(x + side * 0.10f * scale, top + 0.03f * scale), new Vector2(x + side * 0.17f * scale, top + Range(0.08f, 0.17f) * scale), 8),
                    s => 0.010f * scale * (1f - 0.6f * s), s => Red * (0.45f * (1f - s)));
            }
            for (int i = 0, n = 6 + random.Next(5); i < n; i++)
            {
                float side = Spread(i, n, 1f);
                Strand(strands, Wavy(Curve(new Vector2(x, foot + Range(0.05f, 0.22f) * scale), new Vector2(x + side * 0.05f, foot - 0.02f), new Vector2(x + side * 0.15f * scale, foot - Range(0.12f, 0.36f) * scale), 12), 0.004f),
                    s => 0.008f * scale * (1f - 0.7f * s), s => Vector3.Lerp(Red, Violet, Math.Min(1f, s * 1.4f)) * (0.55f * (1f - s)));
            }
        }

        // A bell of soft light, brighter along its rim, with hair above and a curtain of tentacles.
        void Jelly(Vector2 middle, float scale)
        {
            float wide = 0.36f * scale, high = 0.21f * scale;
            Glow(middle + new Vector2(0f, high * 0.25f), wide * 1.35f, high * 1.9f, Red * 0.34f);
            Glow(middle + new Vector2(0f, high * 0.35f), wide * 0.85f, high * 1.05f, Pink * 0.20f);
            var rim = new Vector2[17];
            for (int i = 0; i < rim.Length; i++) { float a = MathF.PI * (i / 16f); rim[i] = middle + new Vector2(-MathF.Cos(a) * wide, MathF.Sin(a) * high); }
            Strand(upper, rim, s => 0.085f * scale, s => Red * (0.20f * MathF.Pow(MathF.Sin(MathF.PI * Math.Clamp(s, 0f, 1f)), 0.6f)));
            for (int i = 0, n = 12 + random.Next(6); i < n; i++)
            {
                float a = MathF.PI * (0.12f + 0.76f * (i + Range(0.1f, 0.9f)) / n);
                var foot = middle + new Vector2(-MathF.Cos(a) * wide * 0.8f, MathF.Sin(a) * high * 0.8f);
                var tip = middle + new Vector2(-MathF.Cos(a) * wide * 1.25f, MathF.Sin(a) * high * Range(1.3f, 2.3f));
                Strand(upper, Line(foot, tip, 0.006f, 5), s => 0.010f * scale, s => Red * (0.26f * (1f - s) * Math.Min(1f, 0.1f + 3f * s)));
            }
            for (int i = 0, n = 20 + random.Next(10); i < n; i++)
            {
                float side = Spread(i, n, 1f), length = Range(0.45f, 1.15f) * scale * (1f - 0.45f * side * side);
                var from = middle + new Vector2(side * wide * 0.92f, high * (0.35f * (1f - side * side)));
                // They hang inward first and then drift apart.
                var end = middle + new Vector2(side * wide * Range(0.55f, 1.05f), -length);
                float light = Range(0.35f, 1f);
                Strand(strands, Wavy(Curve(from, middle + new Vector2(side * wide * 0.80f, -length * 0.4f), end, 16), 0.005f * scale),
                    s => 0.012f * scale * (1f - 0.6f * s), s => Vector3.Lerp(Pink, Vector3.Lerp(Red, Violet, Math.Min(1f, s * 1.3f)), Math.Min(1f, s * 4f)) * (0.80f * light * MathF.Pow(1f - s, 0.6f) * Math.Min(1f, 0.04f + 7f * s)));
            }
        }

        Vector2[] Line(Vector2 from, Vector2 to, float bend, int pieces)
        {
            var line = new Vector2[pieces + 1];
            for (int i = 0; i <= pieces; i++) line[i] = Vector2.Lerp(from, to, i / (float)pieces) + new Vector2(Range(-bend, bend) * 0.3f, 0f);
            return line;
        }

        Vector2[] Curve(Vector2 a, Vector2 b, Vector2 c, int pieces)
        {
            var line = new Vector2[pieces + 1];
            for (int i = 0; i <= pieces; i++) { float t = i / (float)pieces; line[i] = Vector2.Lerp(Vector2.Lerp(a, b, t), Vector2.Lerp(b, c, t), t); }
            return line;
        }

        Vector2[] Wavy(Vector2[] line, float much)
        {
            float phase = Range(0f, 6f), step = Range(0.6f, 1.1f);
            for (int i = 1; i < line.Length; i++) line[i].X += much * i / line.Length * 2f * MathF.Sin(phase + i * step);
            return line;
        }

        // A soft strip along a line; s runs from 0 to 1.
        void Strand(List<VertexPositionColorTexture> mesh, Vector2[] line, Func<float, float> width, Func<float, Vector3> colour)
        {
            const int rows = 2;
            for (int i = 1; i < line.Length; i++)
                for (int r = -rows; r < rows; r++) { Add(i - 1, r); Add(i, r); Add(i - 1, r + 1); Add(i - 1, r + 1); Add(i, r); Add(i, r + 1); }

            void Add(int i, int row)
            {
                float s = i / (line.Length - 1f), off = row / (float)rows;
                var along = line[Math.Min(i + 1, line.Length - 1)] - line[Math.Max(i - 1, 0)];
                along.Normalize();
                Put(mesh, line[i] + new Vector2(-along.Y, along.X) * (off * width(s)), colour(s) * ((1f - off * off) * (1f - off * off)));
            }
        }

        // A soft oval.
        void Glow(Vector2 middle, float wide, float high, Vector3 colour)
        {
            const int rings = 6, parts = 20;
            for (int r = 0; r < rings; r++)
                for (int p = 0; p < parts; p++) { Add(r, p); Add(r + 1, p); Add(r, p + 1); Add(r, p + 1); Add(r + 1, p); Add(r + 1, p + 1); }

            void Add(int ring, int part)
            {
                float t = ring / (float)rings, a = MathF.Tau * (part % parts) / parts, fade = (1f - t * t) * (1f - t * t);
                Put(upper, middle + new Vector2(MathF.Cos(a) * wide * t, MathF.Sin(a) * high * t), colour * fade);
            }
        }

        void Put(List<VertexPositionColorTexture> mesh, Vector2 at, Vector3 colour)
            => mesh.Add(new(Place(at), new Color(colour.X, colour.Y, colour.Z, 1f), Vector2.Zero));
    }
}
