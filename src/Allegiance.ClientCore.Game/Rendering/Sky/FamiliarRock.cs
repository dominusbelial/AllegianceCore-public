using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.Core;
using Vec = System.Numerics.Vector3;

namespace Allegiance.ClientCore.MonoGame.Rendering.Sky;

/// <summary>The outline and the painted surface of one of the game's own asteroids, for the huge rocks in the sky. The owner, 2026-12-30: "groups could
/// actually follow some of the familiar asteroid shapes too". Read on another thread.</summary>
internal sealed class FamiliarRock
{
    /// <summary>The asteroids of the shipped maps.</summary>
    public static readonly string[] Stems = ["bgrnd03", "bgrnd05", "bgrnd51", "bgrnd52", "bgrnd53", "bgrnd55", "bgrnd56"];

    private const int Cells = 40, Nodes = Cells + 1;
    private readonly record struct Side(Vec A, Vec AB, Vec AC, Vec Middle, float Cos, (float U, float V) Ua, (float U, float V) Ub, (float U, float V) Uc);
    private readonly Side[] _sides;
    private readonly float[] _far = new float[6 * Nodes * Nodes];
    private readonly MdlTexture _paint;
    private readonly float _mean;

    /// <summary>Which asteroid the n-th rock of a group looks like: mostly the plain brown ones, as in the sectors.</summary>
    public static int Common(int n) => Often[n % Often.Length];
    private static readonly int[] Often = [1, 0, 6, 1, 4, 0, 1, 6, 5, 0, 1, 3, 6, 0, 1, 2];

    /// <summary>For the pale ones: the asteroids that are nearly round.</summary>
    public static int Round(int n) => (n % 4) switch { 0 => 1, 1 => 2, 2 => 4, _ => 5 };

    /// <summary>The colours of its dark and of its light stone, as in the picture the sector's rocks are drawn with.</summary>
    public (Vec Dark, Vec Bright) Colours { get; }

    /// <summary>Null when the model or its picture is not there.</summary>
    /// <param name="look">Where the rocks of the present look have their pictures: a remodel pack's are redder than the shipped ones.</param>
    public static FamiliarRock? Read(IAssetSource assets, string stem, IAssetSource? look = null)
    {
        try
        {
            if (!assets.Exists(stem + ".mdl") || !assets.Exists(stem + "bmp.mdl")) return null;
            return new(MdlFile.Parse(AssetSources.ReadAllBytes(assets, stem + ".mdl")).Meshes, MdlTextureDecoder.Decode(AssetSources.ReadAllBytes(assets, stem + "bmp.mdl"), flipVertical: false),
                look is null ? null : MdlTextureDecoder.Decode(AssetSources.ReadAllBytes(look, stem + "bmp.mdl"), flipVertical: false));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or ArgumentException or IndexOutOfRangeException)
        {
            Console.WriteLine($"[sky] rock {stem} cannot be read ({ex.Message}): a made-up one instead");
            return null;
        }
    }

    internal FamiliarRock(IReadOnlyList<MdlMesh> meshes, MdlTexture paint, MdlTexture? look = null)
    {
        _paint = paint;
        Colours = Two((look ?? paint).Rgba);
        long sum = 0;
        for (int i = 0; i < paint.Rgba.Length; i += 4 * 16) sum += Light(i);
        _mean = Math.Max(1f, sum / Math.Max(1f, paint.Rgba.Length / 64f));
        float most = 0f;
        foreach (var mesh in meshes)
            for (int i = 0; i < mesh.Positions.Length; i += 3) most = Math.Max(most, new Vec(mesh.Positions[i], mesh.Positions[i + 1], mesh.Positions[i + 2]).Length());
        var sides = new List<Side>();
        foreach (var mesh in meshes)
            for (int t = 0; t + 2 < mesh.Indices.Length; t += 3)
            {
                Vec P(int i) => new Vec(mesh.Positions[3 * i], mesh.Positions[3 * i + 1], mesh.Positions[3 * i + 2]) / most;
                (float, float) T(int i) => (mesh.TexCoords[2 * i], mesh.TexCoords[2 * i + 1]);
                int ia = mesh.Indices[t], ib = mesh.Indices[t + 1], ic = mesh.Indices[t + 2];
                Vec a = P(ia), b = P(ib), c = P(ic), middle = a + b + c;
                if (a.LengthSquared() * b.LengthSquared() * c.LengthSquared() < 1e-12f || middle.LengthSquared() < 1e-9f) continue;
                middle = Vec.Normalize(middle);
                float cos = Math.Min(Vec.Dot(middle, Vec.Normalize(a)), Math.Min(Vec.Dot(middle, Vec.Normalize(b)), Vec.Dot(middle, Vec.Normalize(c))));
                sides.Add(new(a, b - a, c - a, middle, cos - 0.002f, T(ia), T(ib), T(ic)));
            }
        if (sides.Count == 0) throw new InvalidDataException("no triangles");
        _sides = [.. sides];
        // The model has flat sides with sharp edges. A mean over a small patch rounds them, or this large they would show.
        Parallel.For(0, 6 * Nodes, new ParallelOptions { MaxDegreeOfParallelism = 2 }, row =>
        {
            for (int x = 0; x < Nodes; x++)
            {
                var d = ShatterMesh.Direction(row / Nodes, 2f * x / Cells - 1f, 2f * (row % Nodes) / Cells - 1f);
                var right = Vec.Normalize(Vec.Cross(d, Math.Abs(d.Z) < 0.9f ? Vec.UnitZ : Vec.UnitX));
                var up = Vec.Cross(right, d);
                float total = Far(d).Far;
                for (int i = 0; i < 12; i++)
                {
                    float a = MathF.Tau * i / 6f + (i / 6) * 0.5f, wide = i < 6 ? 0.045f : 0.085f;
                    total += Far(Vec.Normalize(d + (right * MathF.Cos(a) + up * MathF.Sin(a)) * wide)).Far;
                }
                _far[row * Nodes + x] = total / 13f;
            }
        });
    }

    /// <summary>The mean colour of the darker and of the lighter texels.</summary>
    private static (Vec, Vec) Two(byte[] rgba)
    {
        float mean = 0f; int n = 0;
        for (int i = 0; i + 3 < rgba.Length; i += 4 * 7) { mean += rgba[i] + rgba[i + 1] + rgba[i + 2]; n++; }
        mean /= Math.Max(1, n);
        Vec dark = default, bright = default; int darks = 0, brights = 0;
        for (int i = 0; i + 3 < rgba.Length; i += 4 * 7)
        {
            var c = new Vec(rgba[i], rgba[i + 1], rgba[i + 2]) / 255f;
            float light = (c.X + c.Y + c.Z) * 255f;
            if (light < mean * 0.8f) { dark += c; darks++; }
            else if (light > mean * 1.4f) { bright += c; brights++; }
        }
        var middle = new Vec(mean / 765f);
        dark = darks == 0 ? middle * 0.6f : dark / darks;
        bright = brights == 0 ? middle * 1.8f : bright / brights;
        // So small and far away a rock in full colour would look like a lamp: nearer to grey, and none much brighter than the brown ones.
        float grey = (bright.X + bright.Y + bright.Z) / 3f;
        bright = Vec.Lerp(new Vec(grey), bright, 0.65f) * Math.Min(1f, 0.30f / Math.Max(grey, 0.01f));
        return (dark, bright);
    }

    private int Light(int at) => (_paint.Rgba[at] * 3 + _paint.Rgba[at + 1] * 5 + _paint.Rgba[at + 2] * 2) / 10;

    /// <summary>How far the outermost side is in this direction, 1 at most, and where on the picture.</summary>
    private (float Far, float U, float V) Far(Vec d)
    {
        (float Far, float U, float V) best = (0.3f, 0f, 0f);
        foreach (ref readonly var s in _sides.AsSpan())
        {
            if (Vec.Dot(d, s.Middle) < s.Cos) continue;
            var p = Vec.Cross(d, s.AC);
            float det = Vec.Dot(s.AB, p);
            if (Math.Abs(det) < 1e-9f) continue;
            float u = -Vec.Dot(s.A, p) / det;
            if (u < -0.001f || u > 1.001f) continue;
            var q = Vec.Cross(-s.A, s.AB);
            float v = Vec.Dot(d, q) / det;
            if (v < -0.001f || u + v > 1.001f) continue;
            float far = Vec.Dot(s.AC, q) / det;
            if (far > best.Far) best = (far, s.Ua.U + (s.Ub.U - s.Ua.U) * u + (s.Uc.U - s.Ua.U) * v, s.Ua.V + (s.Ub.V - s.Ua.V) * u + (s.Uc.V - s.Ua.V) * v);
        }
        return best;
    }

    /// <summary>The rounded outline.</summary>
    public float Outline(Vec d)
    {
        // The inverse of ShatterMesh.Direction.
        float x = Math.Abs(d.X), y = Math.Abs(d.Y), z = Math.Abs(d.Z);
        var (face, u, v) = x >= y && x >= z ? d.X > 0f ? (0, -d.Z / x, -d.Y / x) : (1, d.Z / x, -d.Y / x)
            : y >= z ? d.Y > 0f ? (2, d.X / y, d.Z / y) : (3, d.X / y, -d.Z / y)
            : d.Z > 0f ? (4, d.X / z, -d.Y / z) : (5, -d.X / z, -d.Y / z);
        float fx = Math.Clamp((u + 1f) * 0.5f * Cells, 0f, Cells - 0.001f), fy = Math.Clamp((v + 1f) * 0.5f * Cells, 0f, Cells - 0.001f);
        int ix = (int)fx, iy = (int)fy, at = (face * Nodes + iy) * Nodes + ix;
        fx -= ix; fy -= iy;
        (fx, fy) = (fx * fx * (3f - 2f * fx), fy * fy * (3f - 2f * fy));
        return (_far[at] * (1f - fx) + _far[at + 1] * fx) * (1f - fy) + (_far[at + Nodes] * (1f - fx) + _far[at + Nodes + 1] * fx) * fy;
    }

    /// <summary>How light its picture is there, about 1 in the mean.</summary>
    public float Paint(Vec d)
    {
        var (_, u, v) = Far(d);
        int x = (int)((u - MathF.Floor(u)) * _paint.Width) % _paint.Width, y = (int)((v - MathF.Floor(v)) * _paint.Height) % _paint.Height;
        // A cube map's texel is wider than one of the picture: the mean of a few.
        int sum = 0;
        for (int j = -1; j <= 1; j++)
            for (int i = -1; i <= 1; i++)
                sum += Light(4 * ((y + 3 * j + _paint.Height) % _paint.Height * _paint.Width + (x + 3 * i + _paint.Width) % _paint.Width));
        return sum / 9f / _mean;
    }
}
