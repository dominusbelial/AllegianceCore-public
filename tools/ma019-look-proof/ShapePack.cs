// MA-022 — a remodel pack of generated shapes. Only the outer size of each classic ship is used, so the pack has no game art,
// and every ship has a shape that cannot be mistaken for the classic one.
using System.Security.Cryptography;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Tools.MdlToGlb;
using Microsoft.Xna.Framework;

internal static class ShapePack
{
    /// <summary>The Gunship's and Bombers' model: a ship that the pack lacks.</summary>
    public const string LeftOut = "bom20";
    private const string Skin = "ma022skin";
    private const int Size = 1024;

    public static void Build(string output)
    {
        var art = AssetSources.Artwork;
        var core = StaticCore.Load(IgcReader.Parse(AssetSources.ReadAllBytes(art, "PCore001.igc")));
        Directory.CreateDirectory(output);
        int models = 0;
        foreach (string stem in core.HullTypes.Values.Select(h => h.ModelName?.Trim().ToLowerInvariant() ?? "").Where(s => s.Length > 0 && s != LeftOut).Distinct())
        {
            if (!art.Exists(stem + ".mdl")) continue;
            var file = MdlFile.Parse(AssetSources.ReadAllBytes(art, stem + ".mdl"));
            Write(output, stem, Skin, Ship(file));
            models++;
        }
        byte[] paint = Paint(), texture = MdlTextureWriter.Write(Skin, Size, Size, paint);
        File.WriteAllBytes(Path.Combine(output, Skin + ".mdl"), texture);
        TestPack.Maps(Path.Combine(output, "hd", "textures", Skin), TestPack.Flip(MdlTextureDecoderRgba(texture)));
        TestPack.Manifest(Path.Combine(output, "hd"), [(Skin, Convert.ToHexString(SHA256.HashData(texture)))]);
        Console.WriteLine($"MA022_SHAPES {models} models, without {LeftOut}");
    }

    private static byte[] MdlTextureDecoderRgba(byte[] texture) => Allegiance.Core.MdlTextureDecoder.Decode(texture, flipVertical: false).Rgba;

    private static void Write(string folder, string stem, string texture, GlbMesh mesh)
        => File.WriteAllBytes(Path.Combine(folder, stem + ".mdl"), MdlWriter.Write(new GlbExportModel
        {
            Name = stem, Meshes = [mesh], Mounts = [], Lights = [], Collision = null, TextureStems = [texture], LodPixelRadii = [],
            SourceMdlFrames = [new("thrust", [0, 0, 0], [0, 0, -1], [0, 1, 0])],
        }));

    /// <summary>A body with a pointed nose (+Z in the file), two swept wings, a fin and two engine blocks.</summary>
    private static GlbMesh Ship(MdlFile classic)
    {
        Vector3 low = new(float.MaxValue), high = new(float.MinValue);
        foreach (var mesh in classic.Meshes)
            for (int i = 0; i < mesh.VertexCount; i++)
            {
                var p = new Vector3(mesh.Positions[3 * i], mesh.Positions[3 * i + 1], mesh.Positions[3 * i + 2]);
                low = Vector3.Min(low, p); high = Vector3.Max(high, p);
            }
        // A little inside the box, so that corners do not reach further than the classic ship does.
        Vector3 middle = (low + high) / 2, half = (high - low) * .42f;
        var positions = new List<float>(); var normals = new List<float>(); var uvs = new List<float>(); var indices = new List<ushort>();
        // A block between two rectangles, each given as centre and half size at one z. All in parts of the half size.
        void Block(float z0, Vector2 c0, Vector2 s0, float z1, Vector2 c1, Vector2 s1)
        {
            Vector3 At(float z, Vector2 c, Vector2 s, int x, int y) => middle + half * new Vector3(c.X + s.X * x, c.Y + s.Y * y, z);
            Vector3[] p = [At(z0, c0, s0, -1, -1), At(z0, c0, s0, 1, -1), At(z0, c0, s0, 1, 1), At(z0, c0, s0, -1, 1),
                At(z1, c1, s1, -1, -1), At(z1, c1, s1, 1, -1), At(z1, c1, s1, 1, 1), At(z1, c1, s1, -1, 1)];
            var centre = p.Aggregate(Vector3.Zero, (a, b) => a + b) / 8;
            foreach (int[] q in new[] { new[] { 0, 1, 2, 3 }, [4, 5, 6, 7], [0, 1, 5, 4], [3, 2, 6, 7], [0, 3, 7, 4], [1, 2, 6, 5] })
            {
                var normal = Vector3.Cross(p[q[2]] - p[q[0]], p[q[3]] - p[q[1]]);
                if (normal.LengthSquared() < 1e-12f) continue;
                normal.Normalize();
                var order = q;
                if (Vector3.Dot(normal, p[q[0]] + p[q[2]] - 2 * centre) < 0) { normal = -normal; order = [q[3], q[2], q[1], q[0]]; }
                int first = positions.Count / 3;
                for (int i = 0; i < 4; i++)
                {
                    var v = p[order[i]];
                    positions.AddRange([v.X, v.Y, v.Z]); normals.AddRange([normal.X, normal.Y, normal.Z]);
                    uvs.AddRange([i is 1 or 2 ? 1 : 0, i >= 2 ? 1 : 0]);
                }
                foreach (int i in new[] { 0, 2, 1, 0, 3, 2 }) indices.Add((ushort)(first + i));   // native winding
            }
        }
        Block(-.8f, Vector2.Zero, new(.28f, .55f), .3f, Vector2.Zero, new(.24f, .5f));
        Block(.3f, Vector2.Zero, new(.24f, .5f), 1f, new(0, -.1f), new(.04f, .08f));
        Block(-.8f, new(0, .7f), new(.03f, .3f), -.2f, new(0, .5f), new(.02f, .1f));
        foreach (int side in new[] { -1, 1 })
        {
            Block(-.9f, new(.62f * side, 0), new(.38f, .08f), .2f, new(.35f * side, 0), new(.12f, .06f));
            Block(-1f, new(.5f * side, 0), new(.14f, .3f), -.35f, new(.5f * side, 0), new(.12f, .24f));
        }
        return new("m0", Skin, [.. positions], [.. uvs], [.. normals], [.. indices]);
    }

    /// <summary>Light blue plates with dark seams and a yellow band.</summary>
    private static byte[] Paint()
    {
        var rgba = new byte[Size * Size * 4];
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                bool seam = x % 128 < 6 || y % 128 < 6, band = y is > 460 and < 560;
                int plate = (x / 128 * 7 + y / 128 * 13) % 5 * 8, i = (y * Size + x) * 4;
                (int r, int g, int b) = seam ? (30, 40, 52) : band ? (230, 180, 40) : (90 + plate, 150 + plate, 200 + plate);
                rgba[i] = (byte)r; rgba[i + 1] = (byte)g; rgba[i + 2] = (byte)b; rgba[i + 3] = 255;
            }
        return rgba;
    }
}
