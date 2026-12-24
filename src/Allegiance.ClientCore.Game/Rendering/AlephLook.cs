using System;
using Allegiance.Core.Model;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>AL1 — which aleph is drawn (<c>visuals.aleph.look</c>). The order is the order of the choices in
/// <see cref="VisualFlags"/>.</summary>
public enum AlephLook
{
    /// <summary>The textured double funnel of P562, unchanged.</summary>
    Classic,
    /// <summary>A — native's single funnel (<c>effect/alephgeo.cpp:83-108</c>) as a deep gravity well. The default (AL2).</summary>
    Well,
    /// <summary>B — arms of gas and dust that bend into the throat.</summary>
    Spiral,
    /// <summary>C — the sector's sky bent around a dark centre, a thin ring of light and a few falling streams.</summary>
    Bent,
}

/// <summary>AL1 — the numbers the three looks share, in units of the drawn rim radius (warp radius ×
/// <see cref="Sector.WarpVisualScale"/>). Local +z is the warp's backward axis, as in <c>AlephConeHitTest</c>.</summary>
public static class AlephLookShape
{
    /// <summary>The circle at z = 0 that takes a ship through: native's cone has the warp's raw radius there.</summary>
    public const float Entrance = 1f / Sector.WarpVisualScale;

    /// <summary>Radius of a ball around the aleph's centre that holds every pixel of every look.</summary>
    public const float Reach = 1.5f;

    /// <summary>The well's wall: z over the distance from the axis. The same line as <c>WellZ</c> in AlephLook.fx.</summary>
    public static float WellZ(float r) => 0.19f / (r + 0.08f) - 0.3958f;

    /// <summary>The spiral's middle: z over the distance from the axis. The same line as <c>SpiralZ</c> in AlephLook.fx.</summary>
    public static float SpiralZ(float r) => 0.12f / (r + 0.09f) - 0.2449f;

    /// <summary>The funnel of the bent look's streams. The same line as <c>StreamZ</c> in AlephLook.fx.</summary>
    public static float StreamZ(float r) => 0.12f / (r + 0.10f) - 0.24f;

    /// <summary>Radius of the glimpse at rest, as a multiple of the warp's raw radius. Classic keeps its 1.3; the new looks
    /// have a throat of exactly the raw radius, and the glimpse sits inside its bright edge.</summary>
    public static float GlimpseRadiusFactor(AlephLook look) => look == AlephLook.Classic
        ? AlephGlimpseRenderer.RestingDiscRadiusFactor : 0.92f;

    /// <summary>The look to draw. Without options it is the default look, as for a player who never chose; who needs the
    /// native picture asks for <c>classic</c> by name.</summary>
    public static AlephLook Of(VisualOptions? options)
        => (AlephLook)(options?.Choice(VisualFlags.AlephLookKey) ?? VisualFlags.Find(VisualFlags.AlephLookKey)!.DefaultChoiceIndex);
}

/// <summary>AL1 — the three lights of an aleph, taken from its own native texture, so <c>aleph</c>, <c>homealeph</c> and
/// <c>neutralaleph</c> keep the colours players know.</summary>
public readonly record struct AlephPalette(Vector3 Core, Vector3 Mid, Vector3 Edge)
{
    /// <summary>What an aleph without artwork uses: the blue of <c>alephbmp</c>.</summary>
    public static AlephPalette Default { get; } = From(new Vector3(0.22f, 0.45f, 0.90f));

    /// <summary>Three lights around one hue: nearly white in the middle, the hue itself, and a deeper one outside.</summary>
    public static AlephPalette From(Vector3 hue)
    {
        float peak = MathF.Max(hue.X, MathF.Max(hue.Y, hue.Z));
        if (!(peak > 0.02f)) return Default;
        hue /= peak;
        // The texture's average is paler than the colour the eye remembers. The power leaves grey grey.
        var strong = Vector3.Max(new Vector3(MathF.Pow(hue.X, 1.9f), MathF.Pow(hue.Y, 1.9f), MathF.Pow(hue.Z, 1.9f)), new Vector3(0.05f));
        return new(Vector3.Lerp(Vector3.One, strong, 0.22f), strong * 0.92f, strong * strong * 0.62f);
    }

    /// <summary>The colour of a texture's bright parts. Dark pixels add almost nothing under native's additive blend, so they
    /// count by their brightness squared.</summary>
    public static AlephPalette FromPixels(ReadOnlySpan<Color> pixels)
    {
        double r = 0, g = 0, b = 0;
        foreach (var c in pixels)
        {
            double light = c.R + c.G + c.B;
            light *= light;
            r += c.R * light; g += c.G * light; b += c.B * light;
        }
        double peak = Math.Max(r, Math.Max(g, b));
        return peak <= 0 ? Default : From(new Vector3((float)(r / peak), (float)(g / peak), (float)(b / peak)));
    }
}

/// <summary>AL1 — the one noise texture behind the looks, made in code. Four independent channels that repeat seamlessly:
/// R and G soft clouds, B thin bright ridges, A fine grain.</summary>
public static class AlephNoise
{
    public const int Size = 256;

    public static Color[] Pixels()
    {
        var pixels = new Color[Size * Size];
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                float u = x / (float)Size, v = y / (float)Size;
                float r = Clouds(u, v, 4, 5, 11), g = Clouds(u, v, 6, 4, 29);
                float ridge = 0f, weight = 0.55f;
                for (int o = 0, f = 5; o < 4; o++, f *= 2, weight *= 0.5f)
                    ridge += weight * MathF.Pow(1f - MathF.Abs(2f * Value(u, v, f, 47 + o) - 1f), 3f);
                pixels[y * Size + x] = new Color(Stretch(r), Stretch(g), Math.Clamp(ridge, 0f, 1f), Clouds(u, v, 24, 2, 83));
            }
        return pixels;
    }

    private static float Stretch(float v) => Math.Clamp((v - 0.5f) * 1.7f + 0.5f, 0f, 1f);

    private static float Clouds(float u, float v, int frequency, int octaves, int seed)
    {
        float sum = 0f, weight = 0.5f, total = 0f;
        for (int o = 0; o < octaves; o++, frequency *= 2, weight *= 0.5f)
        {
            sum += weight * Value(u, v, frequency, seed + o);
            total += weight;
        }
        return sum / total;
    }

    /// <summary>Smooth noise on a lattice of <paramref name="frequency"/> cells that wraps at 1.</summary>
    private static float Value(float u, float v, int frequency, int seed)
    {
        float x = u * frequency, y = v * frequency;
        int ix = (int)x, iy = (int)y;
        float fx = x - ix, fy = y - iy;
        fx = fx * fx * fx * (fx * (fx * 6f - 15f) + 10f);
        fy = fy * fy * fy * (fy * (fy * 6f - 15f) + 10f);
        float a = Cell(ix, iy), b = Cell(ix + 1, iy), c = Cell(ix, iy + 1), d = Cell(ix + 1, iy + 1);
        return MathHelper.Lerp(MathHelper.Lerp(a, b, fx), MathHelper.Lerp(c, d, fx), fy);

        float Cell(int cx, int cy)
        {
            uint h = (uint)(cx % frequency) * 374761393u + (uint)(cy % frequency) * 668265263u + (uint)seed * 2246822519u;
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xFFFFFF) / (float)0xFFFFFF;
        }
    }

    public static Texture2D Create(GraphicsDevice gd)
    {
        var texture = new Texture2D(gd, Size, Size);
        texture.SetData(Pixels());
        return texture;
    }
}

/// <summary>AL1 — the clock of the looks. Every value is a texture offset that wraps at 1 (or an angle at 2π), worked out in
/// double precision, so nothing jumps or grows coarse in a long match. The layers take 45 to 130 seconds per round, at rates
/// without a common multiple, so the picture as a whole does not come back.</summary>
public static class AlephFlow
{
    private const double A = 1 / 61.0, B = 1 / 23.7, C = 1 / 37.3, D = 1 / 15.1, ArmTurn = 0.115;

    public static Vector4 Offsets(double seconds) => new(Wrap(seconds * A), Wrap(seconds * B), Wrap(seconds * C), Wrap(seconds * D));

    public static float Arms(double seconds) => (float)(seconds * ArmTurn % (2 * Math.PI));

    private static float Wrap(double v) => (float)(v - Math.Floor(v));
}
