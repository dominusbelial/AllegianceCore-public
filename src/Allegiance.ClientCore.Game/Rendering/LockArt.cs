using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>The original's lock marker drawn again from smooth shapes, for the Modern HUD: the same brackets, the same green
/// and gold corners and the same four petals, without the stairs its 64 pixels show on a large screen. The Classic HUD keeps
/// the original picture.</summary>
/// <remarks>One quarter is described, in the original's pixels: (0,0) is the outer corner, (32,32) the target. The other three mirror it.</remarks>
public static class LockArt
{
    /// <summary>Width of the marker in the original's pixels.</summary>
    public const int NativeSize = 64;
    private const int TextureSize = 256;
    private const float Margin = 1.5f;   // Room for the dark edge outside the outer corner.

    /// <summary>A shape shaded from one colour to another between two points, with a lighter rim.</summary>
    private sealed record Shape(Vector2[] Points, Vector3 From, Vector3 To, Vector2 A, Vector2 B, float Rim, Vector2? Hole = null);

    private static readonly Vector3 DarkBronze = new(.36f, .19f, .05f), Bronze = new(.74f, .46f, .18f), Gold = new(1f, .86f, .12f),
        PaleGold = new(1f, .95f, .55f), Green = new(.12f, .62f, .10f), PaleGreen = new(.50f, .95f, .30f), Orange = new(1f, .38f, .02f);

    private static readonly Shape[] Partial = Both(
        new(P(19,-.2f, 24.6f,5.2f, 19,5.2f), Orange, Gold, new(19, 0), new(21, 5), .25f),
        new(P(0,0, 3,0, 4.8f,2, 19,2, 19,4, 10,4, 10,6.6f, 6.6f,10, 4,10, 4,19, 2,19, 2,4.8f, 0,3), Bronze, DarkBronze, new(1, 1), new(12, 12), .3f, new(6, 6)));

    private static readonly Shape[] Full = Both(
        new(P(23.2f,15.4f, 23.2f,23.2f, 15.4f,23.2f, 16.6f,20.4f, 18.6f,18.6f, 20.4f,16.6f), Orange, PaleGold, new(18.6f, 18.6f), new(23.2f, 23.2f), .15f),
        new(P(8,8, 10.4f,8.6f, 12.4f,10.4f, 12.4f,12.4f, 10.4f,12.4f, 8.6f,10.4f), Green, PaleGreen, new(8, 8), new(12, 12), .3f),
        new(P(18.8f,5, 21.6f,8.1f, 11.4f,8.1f, 9.3f,9.3f, 8.1f,11.4f, 8.1f,21.6f, 5,18.8f, 6.8f,11, 8,8, 11,6.8f), Green, PaleGreen, new(6.5f, 6.5f), new(12, 12), .15f),
        new(P(9.8f,5, 19,5, 18,7, 11.4f,7, 9,8, 8,9, 7,11.4f, 7,18, 5,19, 5,9.8f, 6.2f,7.6f, 7.6f,6.2f), PaleGold, Gold, new(5, 5), new(10, 10), .15f),
        new(P(0,0, 2.6f,0, 4.6f,2, 11,2, 12,3, 20,3, 23.3f,6.4f, 23.3f,8.1f, 21.4f,8.1f, 18.8f,5, 9.8f,5, 5,9.8f, 5,18.8f, 8.1f,21.4f, 8.1f,23.3f,
            6.4f,23.3f, 3,20, 3,12, 2,11, 2,4.6f, 0,2.6f), Bronze, DarkBronze, new(1, 1), new(14, 14), .3f));

    /// <summary>The marker for partial or full lock, with its smaller copies, so that it is smooth at every size.</summary>
    public static Texture2D Create(GraphicsDevice device, bool full)
    {
        var texture = new Texture2D(device, TextureSize, TextureSize, true, SurfaceFormat.Color);
        for (int level = 0, size = TextureSize; size > 0; level++, size /= 2) texture.SetData(level, null, Draw(full, size), 0, size * size);
        return texture;
    }

    /// <summary>PF1 — the one colour of the pre-lock's flower: a cold white, beside the lock's green and gold.</summary>
    public static readonly Color PreLockColour = new(232, 240, 255);

    /// <summary>PF1 — the same for the jet HUD, whose own full lock is already nearly white: a grey.</summary>
    public static readonly Color PreLockGrey = new(150, 158, 172);

    /// <summary>PF1 — full lock and pre-lock from the same drawing.</summary>
    public static (Texture2D Full, Texture2D PreLock) CreateFull(GraphicsDevice device)
    {
        var full = new Texture2D(device, TextureSize, TextureSize, true, SurfaceFormat.Color);
        var neutral = new Texture2D(device, TextureSize, TextureSize, true, SurfaceFormat.Color);
        for (int level = 0, size = TextureSize; size > 0; level++, size /= 2)
        {
            var pixels = Draw(true, size);
            full.SetData(level, null, pixels, 0, size * size);
            neutral.SetData(level, null, Neutral(pixels, size, edge: false), 0, size * size);
        }
        return (full, neutral);
    }

    /// <summary>PF1 — the same marker in <see cref="PreLockColour"/>: every pixel keeps its cover, the bright ones become the colour and
    /// only the dark lines between the parts stay dark. <paramref name="edge"/> adds the dark rim the original's picture lacks, so that
    /// a white flower is seen before a white planet.</summary>
    internal static Color[] Neutral(Color[] pixels, int size, bool edge)
    {
        var result = new Color[pixels.Length];
        for (int i = 0; i < pixels.Length; i++)
        {
            var p = pixels[i];
            if (p.A == 0)
            {
                int x = i % size, y = i / size;
                if (edge && (Solid(x - 1, y) || Solid(x + 1, y) || Solid(x, y - 1) || Solid(x, y + 1))) result[i] = new Color(0, 0, 0, 170);
                continue;
            }
            // A premultiplied pixel's strongest channel says how lit it is, whatever its hue.
            float lit = Math.Clamp(MathF.Max(p.R, MathF.Max(p.G, p.B)) / (float)p.A * 1.7f - .35f, 0, 1) * p.A / 255f;
            // White needs a stronger dark edge than green and gold do.
            if (lit <= 0) { result[i] = new Color((byte)0, (byte)0, (byte)0, (byte)Math.Min(255, p.A * 9 / 5)); continue; }
            result[i] = new Color((byte)(PreLockColour.R * lit), (byte)(PreLockColour.G * lit), (byte)(PreLockColour.B * lit), p.A);
        }
        return result;

        bool Solid(int x, int y) => x >= 0 && y >= 0 && x < size && y < size && pixels[y * size + x].A > 0;
    }

    /// <summary>The marker's pixels at one size, premultiplied.</summary>
    internal static Color[] Draw(bool full, int size)
    {
        var pixels = new Color[size * size];
        int half = Math.Max(1, size / 2);
        float unit = (32 + Margin) / half;   // The original's pixels in one of ours.
        for (int y = 0; y < half; y++)
            for (int x = 0; x < half; x++)
            {
                var c = Quarter(full ? Full : Partial, full, new((x + .5f) * unit - Margin, (y + .5f) * unit - Margin), unit);
                foreach (int row in new[] { y, size - 1 - y }) pixels[row * size + x] = pixels[row * size + size - 1 - x] = c;
            }
        return pixels;
    }

    private static Color Quarter(Shape[] shapes, bool full, Vector2 at, float unit)
    {
        Vector3 colour = default;
        float alpha = 0, nearest = 99;
        void Over(Vector3 c, float a) { colour = colour * (1 - a) + c * a; alpha += (1 - alpha) * a; }
        var layers = shapes.Select(s => (Shape: s, Distance: Distance(s, at))).ToArray();
        foreach (var (_, d) in layers) nearest = MathF.Min(nearest, d);
        Over(Vector3.Zero, .55f * Math.Clamp(1 - nearest / Margin, 0, 1));   // The dark edge: readable before a nebula or an explosion.
        foreach (var (s, d) in layers)
        {
            float cover = Math.Clamp(.5f - d / unit, 0, 1);
            if (cover <= 0) continue;
            var along = s.B - s.A;
            var c = Vector3.Lerp(s.From, s.To, Math.Clamp(Vector2.Dot(at - s.A, along) / along.LengthSquared(), 0, 1));
            Over(Vector3.Lerp(c, Vector3.One, s.Rim * Math.Clamp(1 + d / .8f, 0, 1)), cover);
        }
        // The gold stud of the full lock; the partial lock has the original's hole there.
        if (full) { float d = Vector2.Distance(at, new(6, 6)) - 1.1f; Over(Vector3.Lerp(Gold, PaleGold, Math.Clamp(-d, 0, 1)), Math.Clamp(.5f - d / unit, 0, 1)); }
        return new Color(colour.X, colour.Y, colour.Z, alpha);
    }

    /// <summary>Distance to the shape's edge, negative inside.</summary>
    private static float Distance(Shape s, Vector2 at)
    {
        float best = float.MaxValue;
        bool inside = false;
        var p = s.Points;
        for (int i = 0, j = p.Length - 1; i < p.Length; j = i++)
        {
            var edge = p[j] - p[i];
            best = MathF.Min(best, Vector2.DistanceSquared(at, p[i] + edge * Math.Clamp(Vector2.Dot(at - p[i], edge) / edge.LengthSquared(), 0, 1)));
            if (p[i].Y > at.Y != p[j].Y > at.Y && at.X < edge.X * (at.Y - p[i].Y) / edge.Y + p[i].X) inside = !inside;
        }
        float d = inside ? -MathF.Sqrt(best) : MathF.Sqrt(best);
        return s.Hole is { } hole ? MathF.Max(d, 1.15f - Vector2.Distance(at, hole)) : d;
    }

    /// <summary>Shapes that are not their own mirror image across the diagonal appear on both arms.</summary>
    private static Shape[] Both(params Shape[] shapes) =>
        [.. shapes.SelectMany(s => s.Points.All(p => s.Points.Contains(new(p.Y, p.X))) ? new[] { s } :
            [s, s with { Points = [.. s.Points.Select(p => new Vector2(p.Y, p.X))], A = new(s.A.Y, s.A.X), B = new(s.B.Y, s.B.X) }])];

    private static Vector2[] P(params float[] xy) => [.. xy.Chunk(2).Select(p => new Vector2(p[0], p[1]))];
}
