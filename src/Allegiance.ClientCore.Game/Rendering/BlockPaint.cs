using System.Numerics;
using System.Runtime.InteropServices;
using Allegiance.Core.Rendering;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>BR1 — packs a picture into BC1 blocks (half a byte for each texel, no opacity) for the page's files. A tool's code: the game only
/// uploads the result. Two end colours lie on the main axis of a block's colours and are then fitted to the sixteen texels.</summary>
internal static class BlockPaint
{
    public static byte[] Pack(ReadOnlySpan<Rgba32> pixels, int width, int height)
    {
        int across = (width + 3) / 4, down = (height + 3) / 4;
        var result = new byte[across * down * 8];
        Span<Vector3> block = stackalloc Vector3[16];
        for (int by = 0; by < down; by++)
            for (int bx = 0; bx < across; bx++)
            {
                for (int i = 0; i < 16; i++)
                {
                    var p = pixels[Math.Min(by * 4 + i / 4, height - 1) * width + Math.Min(bx * 4 + i % 4, width - 1)];
                    block[i] = new(p.R, p.G, p.B);
                }
                PackBlock(block, result.AsSpan((by * across + bx) * 8, 8));
            }
        return result;
    }

    private static void PackBlock(ReadOnlySpan<Vector3> block, Span<byte> to)
    {
        var mean = Vector3.Zero;
        foreach (var c in block) mean += c / 16f;
        float rr = 0, rg = 0, rb = 0, gg = 0, gb = 0, bb = 0;
        foreach (var c in block)
        {
            var d = c - mean;
            rr += d.X * d.X; rg += d.X * d.Y; rb += d.X * d.Z; gg += d.Y * d.Y; gb += d.Y * d.Z; bb += d.Z * d.Z;
        }
        var axis = Vector3.One;
        for (int i = 0; i < 8; i++)
        {
            axis = new(axis.X * rr + axis.Y * rg + axis.Z * rb, axis.X * rg + axis.Y * gg + axis.Z * gb, axis.X * rb + axis.Y * gb + axis.Z * bb);
            float length = axis.Length();
            if (length < 1e-6f) { axis = Vector3.Zero; break; }
            axis /= length;
        }
        float low = 0, high = 0;
        foreach (var c in block) { float t = Vector3.Dot(c - mean, axis); low = Math.Min(low, t); high = Math.Max(high, t); }
        Vector3 a = mean + axis * high, b = mean + axis * low;
        float best = float.MaxValue;
        for (int round = 0; round < 3; round++)
        {
            ushort first = Short(a), second = Short(b);
            if (first < second) (first, second) = (second, first);
            Vector3 c0 = Colour(first), c1 = Colour(second);
            uint picks = 0;
            float error = 0;
            // The least squares of a and b for these picks, for the next round.
            float aa = 0, ab = 0, bbSum = 0;
            Vector3 ax = Vector3.Zero, bx = Vector3.Zero;
            for (int i = 0; i < 16; i++)
            {
                int pick = 0;
                float nearest = float.MaxValue;
                for (int k = 0; k < (first == second ? 1 : 4); k++)
                {
                    float distance = Vector3.DistanceSquared(block[i], Vector3.Lerp(c0, c1, Share(k)));
                    if (distance < nearest) { nearest = distance; pick = k; }
                }
                picks |= (uint)pick << 2 * i;
                error += nearest;
                float v = Share(pick), u = 1f - v;
                aa += u * u; ab += u * v; bbSum += v * v; ax += u * block[i]; bx += v * block[i];
            }
            if (error < best)
            {
                best = error;
                MemoryMarshal.Write(to, first); MemoryMarshal.Write(to[2..], second); MemoryMarshal.Write(to[4..], picks);
            }
            float det = aa * bbSum - ab * ab;
            if (first == second || MathF.Abs(det) < 1e-4f) break;
            a = (ax * bbSum - bx * ab) / det;
            b = (bx * aa - ax * ab) / det;
        }
    }

    private static float Share(int pick) => pick switch { 0 => 0f, 1 => 1f, 2 => 1f / 3f, _ => 2f / 3f };

    private static ushort Short(Vector3 c)
    {
        static int To(float v, int most) => (int)MathF.Round(Math.Clamp(v, 0f, 255f) * most / 255f);
        return (ushort)(To(c.X, 31) << 11 | To(c.Y, 63) << 5 | To(c.Z, 31));
    }

    internal static Vector3 Colour(ushort c) => new((c >> 11) * 255f / 31f, (c >> 5 & 63) * 255f / 63f, (c & 31) * 255f / 31f);
}
