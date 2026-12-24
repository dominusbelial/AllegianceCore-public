using System.Numerics;
using System.Runtime.CompilerServices;

namespace Allegiance.ClientCore.MonoGame.Rendering.Sky;

/// <summary>
/// Three-dimensional gradient noise for the procedural sky (SK1), several directions at a time.
/// It uses only +, -, *, floor and integer steps. Those give the same bits on every processor and for every
/// SIMD width, so every player computes the same sky.
/// </summary>
internal static class SkyNoise
{
    private static Vector<float> V(float x) => new(x);

    public static uint Avalanche(uint h)
    {
        h ^= h >> 16; h *= 0x85EBCA6B; h ^= h >> 13; h *= 0xC2B2AE35; h ^= h >> 16;
        return h;
    }

    /// <summary>About -1..1, zero mean.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector<float> Gradient(Vector<float> x, Vector<float> y, Vector<float> z, int seed)
    {
        var fx = Vector.Floor(x); var fy = Vector.Floor(y); var fz = Vector.Floor(z);
        var ix = Vector.ConvertToInt32(fx) * 73856093;
        var iy = Vector.ConvertToInt32(fy) * 19349663;
        var iz = Vector.ConvertToInt32(fz) * 83492791 + new Vector<int>(seed);
        x -= fx; y -= fy; z -= fz;
        var x1 = x - Vector<float>.One; var y1 = y - Vector<float>.One; var z1 = z - Vector<float>.One;
        var ix1 = ix + new Vector<int>(73856093); var iy1 = iy + new Vector<int>(19349663); var iz1 = iz + new Vector<int>(83492791);
        var u = Fade(x); var v = Fade(y); var w = Fade(z);
        var a = Mix(Mix(Corner(ix, iy, iz, x, y, z), Corner(ix1, iy, iz, x1, y, z), u),
                    Mix(Corner(ix, iy1, iz, x, y1, z), Corner(ix1, iy1, iz, x1, y1, z), u), v);
        var b = Mix(Mix(Corner(ix, iy, iz1, x, y, z1), Corner(ix1, iy, iz1, x1, y, z1), u),
                    Mix(Corner(ix, iy1, iz1, x, y1, z1), Corner(ix1, iy1, iz1, x1, y1, z1), u), v);
        return Mix(a, b, w) * V(1.6f);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector<float> Corner(Vector<int> ix, Vector<int> iy, Vector<int> iz, Vector<float> x, Vector<float> y, Vector<float> z)
    {
        var h = ix ^ iy ^ iz;
        h = (h ^ Vector.ShiftRightLogical(h, 15)) * 0x2C1B3C6D;
        h = (h ^ Vector.ShiftRightLogical(h, 12)) * 0x297A2D39;
        h ^= Vector.ShiftRightLogical(h, 15);
        var mask = new Vector<int>(1023);
        var gx = Vector.ConvertToSingle(h & mask) - V(511.5f);
        var gy = Vector.ConvertToSingle(Vector.ShiftRightLogical(h, 10) & mask) - V(511.5f);
        var gz = Vector.ConvertToSingle(Vector.ShiftRightLogical(h, 20) & mask) - V(511.5f);
        return (gx * x + gy * y + gz * z) * V(1f / 512f);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector<float> Fade(Vector<float> t) => t * t * t * (t * (t * V(6f) - V(15f)) + V(10f));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector<float> Mix(Vector<float> a, Vector<float> b, Vector<float> t) => a + (b - a) * t;

    /// <summary>Smooth detail: <paramref name="octaves"/> layers, each half as strong and about twice as fine.</summary>
    public static Vector<float> Cloud(Vector<float> x, Vector<float> y, Vector<float> z, int seed, int octaves, float gain = 0.5f)
    {
        var sum = Vector<float>.Zero;
        float amplitude = 1f;
        for (int i = 0; i < octaves; i++)
        {
            sum += Gradient(x, y, z, seed + i * 1013) * V(amplitude);
            amplitude *= gain;
            // A turn between layers hides the grid the noise is built on.
            var nx = (x * V(0.80f) + z * V(0.60f)) * V(2.03f);
            var nz = (z * V(0.80f) - x * V(0.60f)) * V(2.03f);
            var ny = y * V(2.03f) + V(17.3f);
            x = nx * V(0.8f) - ny * V(0.6f); y = nx * V(0.6f) + ny * V(0.8f); z = nz;
        }
        return sum;
    }

    /// <summary>Thin bright creases, 0..1: the filaments.</summary>
    public static Vector<float> Ridge(Vector<float> x, Vector<float> y, Vector<float> z, int seed, int octaves)
    {
        var sum = Vector<float>.Zero;
        var weight = Vector<float>.One;
        float amplitude = 0.5f;
        for (int i = 0; i < octaves; i++)
        {
            var n = Vector<float>.One - Vector.Abs(Gradient(x, y, z, seed + i * 1013)) * V(1.7f);
            n = Vector.Max(n, Vector<float>.Zero);
            n *= n;
            sum += n * weight * V(amplitude);
            weight = Vector.Min(n * V(1.6f), Vector<float>.One);
            amplitude *= 0.55f;
            var nx = (x * V(0.80f) + z * V(0.60f)) * V(2.07f);
            var nz = (z * V(0.80f) - x * V(0.60f)) * V(2.07f);
            var ny = y * V(2.07f) + V(11.7f);
            x = nx * V(0.8f) - ny * V(0.6f); y = nx * V(0.6f) + ny * V(0.8f); z = nz;
        }
        return sum;
    }
}
