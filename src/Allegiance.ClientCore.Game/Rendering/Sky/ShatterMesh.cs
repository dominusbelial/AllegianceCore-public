using System.Buffers.Binary;
using System.Numerics;

namespace Allegiance.ClientCore.MonoGame.Rendering.Sky;

/// <summary>
/// SK3D — a globe of triangles that lies on Shatter's height map and nowhere below it: each corner stands as high as the highest ground
/// in the squares around it. The shader starts from it and walks down to the exact ground, so the outline shows the basin and the cracks.
/// </summary>
internal static class ShatterMesh
{
    /// <summary>Squares along one side of a cube face.</summary>
    public const int Cells = 128;
    public const int PerFace = (Cells + 1) * (Cells + 1);
    /// <summary>Room for the smoothing of the outline, in planet radii.</summary>
    public const float Margin = 0.02f;

    /// <summary>The direction of a place on a face of a cube map, u and v from -1 to 1 (px nx py ny pz nz).</summary>
    internal static Vector3 Direction(int face, float u, float v) => Vector3.Normalize(face switch
    {
        0 => new(1, -v, -u), 1 => new(-1, -v, u), 2 => new(u, 1, v), 3 => new(u, -1, -v), 4 => new(u, -v, 1), _ => new(-u, -v, -1),
    });

    /// <summary>The corners of all six faces, row after row.</summary>
    public static Vector3[] Corners(PlanetMap height, float relief) => Steps(height, relief).Last()!;

    /// <summary>BR1 — the same in pieces for a page, which has no other thread: null after each, the corners last.</summary>
    internal static IEnumerable<Vector3[]?> Steps(PlanetMap height, float relief)
    {
        var high = new float[6 * PerFace];
        var shared = new Dictionary<(int, int, int), float>();
        for (int face = 0; face < 6; face++)
        {
            var squares = new float[Cells * Cells];
            for (int y = 0; y < Cells; y++)
            {
                Highest(height, face, y, squares);
                if (y % 16 == 15) yield return null;
            }
            for (int y = 0; y <= Cells; y++)
                for (int x = 0; x <= Cells; x++)
                {
                    float top = 0f;
                    for (int j = Math.Max(0, y - 1); j <= Math.Min(Cells - 1, y); j++)
                        for (int i = Math.Max(0, x - 1); i <= Math.Min(Cells - 1, x); i++) top = Math.Max(top, squares[j * Cells + i]);
                    high[face * PerFace + y * (Cells + 1) + x] = top;
                    if (x % Cells != 0 && y % Cells != 0) continue;
                    // On an edge of the cube two or three faces share a corner: all take the highest, or the globe would gape there.
                    var key = Key(face, x, y);
                    shared[key] = Math.Max(shared.GetValueOrDefault(key), top);
                }
        }
        var corners = new Vector3[6 * PerFace];
        for (int face = 0; face < 6; face++)
        {
            yield return null;
            for (int y = 0; y <= Cells; y++)
                for (int x = 0; x <= Cells; x++)
                {
                    int at = face * PerFace + y * (Cells + 1) + x;
                    float top = x % Cells != 0 && y % Cells != 0 ? high[at] : shared[Key(face, x, y)];
                    corners[at] = Direction(face, 2f * x / Cells - 1f, 2f * y / Cells - 1f) * (1f + relief * top + Margin);
                }
        }
        yield return corners;
    }

    /// <summary>Triangles of one face; seen from outside they run clockwise.</summary>
    public static short[] Triangles()
    {
        var indices = new short[Cells * Cells * 6];
        int at = 0;
        for (int y = 0; y < Cells; y++)
            for (int x = 0; x < Cells; x++)
            {
                int a = y * (Cells + 1) + x, b = a + 1, c = a + Cells + 1, d = c + 1;
                foreach (int i in (ReadOnlySpan<int>)[a, b, c, c, b, d]) indices[at++] = (short)i;
            }
        return indices;
    }

    private static (int, int, int) Key(int face, int x, int y)
    {
        // The corner on the cube itself, in whole steps.
        int u = 2 * x - Cells, v = 2 * y - Cells;
        return face switch { 0 => (Cells, -v, -u), 1 => (-Cells, -v, u), 2 => (u, Cells, v), 3 => (u, -Cells, -v), 4 => (u, -v, Cells), _ => (-u, -v, -Cells) };
    }

    /// <summary>The highest ground in one row of squares of a face, one texel beyond its edges included (the card blends neighbouring texels).</summary>
    private static void Highest(PlanetMap map, int face, int y, float[] squares)
    {
        int size = map.Width, bytes = 0;
        for (int level = 0; level < map.Levels; level++) { var (row, rows) = map.Shape(level); bytes += row * rows; }
        var data = map.Data.AsSpan(PlanetMap.Header + face * bytes);
        // BC4 is read by its blocks: the larger of the two ends is at least as high as every texel.
        int texel = map.Bc == 0 ? 1 : 4, side = Math.Max(1, size / texel);
        for (int x = 0; x < Cells; x++)
        {
            int left = Math.Max(0, x * size / Cells - 1) / texel, right = Math.Min(side - 1, ((x + 1) * size / Cells + 1) / texel);
            int top = Math.Max(0, y * size / Cells - 1) / texel, bottom = Math.Min(side - 1, ((y + 1) * size / Cells + 1) / texel);
            float highest = 0f;
            for (int j = top; j <= bottom; j++)
                for (int i = left; i <= right; i++)
                    highest = Math.Max(highest, map.Bc == 0
                        ? BinaryPrimitives.ReadUInt16LittleEndian(data[((j * side + i) * 2)..]) / 65535f
                        : Math.Max(data[(j * side + i) * 8], data[(j * side + i) * 8 + 1]) / 255f);
            squares[y * Cells + x] = highest;
        }
    }
}
