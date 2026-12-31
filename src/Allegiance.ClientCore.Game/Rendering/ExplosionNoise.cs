using Allegiance.ClientCore.State;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>HX1 — the noise of the near-quality fireball (<c>VolumetricNear.fx</c>) as a repeating volume: two octaves of value noise,
/// the finer one at twice the scale. The shader reads it at two scales for four octaves.</summary>
public static class ExplosionNoise
{
    /// <summary>Cells a side of the coarser octave, NOISE_CELLS in the shader. A ball is seven across, so no repeat shows in it.</summary>
    public const int Cells = 16;
    public const int Size = 64;

    /// <summary>Reading between texels in straight lines flattens the noise by a twentieth, which costs the fire its deep reds.</summary>
    private const float Contrast = 1.05f;

    /// <summary>0..1 at a texel; evenly spread values at the corners of the cells and smooth steps between them.</summary>
    public static float At(int x, int y, int z) =>
        Math.Clamp(0.5f + Contrast * ((2f * Octave(x, y, z, Cells) + Octave(x, y, z, 2 * Cells)) / 3f - 0.5f), 0f, 1f);

    private static float Octave(int x, int y, int z, int cells)
    {
        static (int, int, float) Split(int at, int cells)
        {
            float p = at * (float)cells / Size;
            int cell = (int)p;
            float f = p - cell;
            return (cell, (cell + 1) % cells, f * f * (3f - 2f * f));
        }
        var (x0, x1, fx) = Split(x, cells);
        var (y0, y1, fy) = Split(y, cells);
        var (z0, z1, fz) = Split(z, cells);
        float Corner(int cx, int cy, int cz) => (EnhancedVfx.Hash((uint)(cx + cells * (cy + cells * cz)) * 0x9E3779B1u + (uint)cells) & 0xFFFF) / 65535f;
        float Row(int cy, int cz) => MathHelper.Lerp(Corner(x0, cy, cz), Corner(x1, cy, cz), fx);
        return MathHelper.Lerp(MathHelper.Lerp(Row(y0, z0), Row(y1, z0), fy), MathHelper.Lerp(Row(y0, z1), Row(y1, z1), fy), fz);
    }

    /// <summary>BR1 — where a page finds the texels made ahead (<see cref="Write"/>); making them holds its picture for a quarter of a second.</summary>
    internal const string ReadyPath = "remodel/explosion.noise";

    internal static void Write(Stream to) => to.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(Texels().AsSpan()));

    internal static Color[] Read(Stream from)
    {
        var texels = new Color[Size * Size * Size];
        from.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(texels.AsSpan()));
        return texels;
    }

    public static Texture3D Make(GraphicsDevice gd)
    {
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        Color[] texels;
        if (ContentFiles.ComesInPacks && File.Exists("Content/" + ReadyPath)) { using var file = ContentFiles.Open("Content/" + ReadyPath); texels = Read(file); }
        else texels = Texels();
        var texture = new Texture3D(gd, Size, Size, Size, false, SurfaceFormat.Color);
        texture.SetData(texels);
        if (!HostPlatform.HasThreads) OneThread.Told("the explosion noise", started);
        return texture;
    }

    private static Color[] Texels()
    {
        var texels = new Color[Size * Size * Size];
        Parallel.For(0, Size, z =>
        {
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    byte v = (byte)MathF.Round(255f * At(x, y, z));
                    texels[(z * Size + y) * Size + x] = new Color(v, v, v, v);
                }
        });
        // UL2 — the other three channels are the same noise from three other places, so that one read gives a direction too.
        static int Place(int x, int y, int z) => ((z % Size) * Size + y % Size) * Size + x % Size;
        var first = Array.ConvertAll(texels, t => t.R);
        Parallel.For(0, Size, z =>
        {
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                    texels[Place(x, y, z)] = new Color(first[Place(x, y, z)], first[Place(x + 19, y + 37, z + 11)], first[Place(x + 41, y + 7, z + 29)], first[Place(x + 5, y + 23, z + 47)]);
        });
        return texels;
    }
}
