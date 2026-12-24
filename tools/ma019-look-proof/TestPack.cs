// MA-020 — a stand-in remodel pack made from the classic art, for machines without remodel bakes: four times the
// triangles, a 1024-texel texture in a clearly different colour, and compressed HD maps for both looks.
using System.Security.Cryptography;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Rendering;
using Allegiance.Tools.MdlToGlb;

internal static class TestPack
{
    private const int Size = 1024;

    public static void Build(string output)
    {
        var art = AssetSources.Artwork;
        var core = StaticCore.Load(IgcReader.Parse(AssetSources.ReadAllBytes(art, "PCore001.igc")));
        string remodel = Directory.CreateDirectory(Path.Combine(output, "remodel")).FullName;
        var textures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int models = 0;
        foreach (string stem in core.HullTypes.Values.Select(h => h.ModelName?.Trim().ToLowerInvariant() ?? "").Where(s => s.Length > 0).Distinct().Order())
        {
            if (!art.Exists(stem + ".mdl")) continue;
            var file = MdlFile.Parse(AssetSources.ReadAllBytes(art, stem + ".mdl"));
            var stems = HdPrewarm.TextureStems(file, new(stem, null), s => art.Exists(s + ".mdl")).ToArray();
            if (stems.Length == 0 || stems.Any(s => !art.Exists(s + ".mdl")) || file.Meshes.Any(m => m.VertexCount == 0)) continue;
            string inherited = NativeShipResolver.ResolveTextureStem(file, null, stem, s => art.Exists(s + ".mdl")) ?? stems[0];
            File.WriteAllBytes(Path.Combine(remodel, stem + ".mdl"), MdlWriter.Write(new GlbExportModel
            {
                Name = stem, Meshes = file.Meshes.Select((m, i) => Subdivide(m, i, m.TextureStem ?? inherited)).ToArray(), Mounts = [], Lights = [],
                Collision = null, TextureStems = stems, LodPixelRadii = [],
                SourceMdlFrames = [new("thrust", [0, 0, 0], [0, 0, -1], [0, 1, 0])],
            }));
            textures.UnionWith(stems);
            models++;
        }
        var done = new System.Collections.Concurrent.ConcurrentBag<(string Stem, string Classic, string Remodel)>();
        Parallel.ForEach(textures, new ParallelOptions { MaxDegreeOfParallelism = 4 }, stem =>
        {
            byte[] native = AssetSources.ReadAllBytes(art, stem + ".mdl");
            MdlTexture source;
            try { source = MdlTextureDecoder.Decode(native, flipVertical: false); }
            catch (InvalidDataException) { return; }   // a text texture: its ship falls back to classic
            byte[] plain = MdlTextureWriter.ResampleRgba(source.Rgba, source.Width, source.Height, Size, Size);
            byte[] tinted = Repaint(plain);
            byte[] texture = MdlTextureWriter.Write(stem, Size, Size, tinted);
            File.WriteAllBytes(Path.Combine(remodel, stem + ".mdl"), texture);
            // A binary texture's HD maps are stored bottom row first.
            Maps(Path.Combine(output, "hd", "textures", stem), Flip(plain));
            Maps(Path.Combine(remodel, "hd", "textures", stem), Flip(MdlTextureDecoder.Decode(texture, flipVertical: false).Rgba));
            done.Add((stem, Hash(native), Hash(texture)));
        });
        Manifest(Path.Combine(output, "hd"), done.Select(d => (d.Stem, d.Classic)));
        Manifest(Path.Combine(remodel, "hd"), done.Select(d => (d.Stem, d.Remodel)));
        Console.WriteLine($"MA020_PACK {models} models, {done.Count} textures");
    }

    private static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data));

    public static void Manifest(string folder, IEnumerable<(string Stem, string Hash)> entries)
        => File.WriteAllText(Path.Combine(folder, "manifest.json"), "{\"schema\":3,\"textures\":{"
            + string.Join(',', entries.OrderBy(e => e.Stem).Select(e => $"\"{e.Stem}\":{{\"native\":{{\"TextureSha256\":\"{e.Hash}\"}}}}")) + "}}");

    /// <summary>Every triangle in four.</summary>
    private static GlbMesh Subdivide(MdlMesh m, int index, string texture)
    {
        List<float> p = [.. m.Positions], n = [.. m.Normals], t = [.. m.TexCoords];
        if (m.VertexCount + m.Indices.Length > ushort.MaxValue) return new("m" + index, texture, m.Positions, m.TexCoords, m.Normals, m.Indices);
        var middle = new Dictionary<(int, int), ushort>();
        ushort Middle(int a, int b)
        {
            var key = a < b ? (a, b) : (b, a);
            if (middle.TryGetValue(key, out ushort v)) return v;
            v = (ushort)(p.Count / 3);
            for (int i = 0; i < 3; i++) { p.Add((p[3 * a + i] + p[3 * b + i]) / 2); n.Add((n[3 * a + i] + n[3 * b + i]) / 2); }
            for (int i = 0; i < 2; i++) t.Add((t[2 * a + i] + t[2 * b + i]) / 2);
            return middle[key] = v;
        }
        var indices = new List<ushort>();
        for (int i = 0; i < m.Indices.Length; i += 3)
        {
            ushort a = m.Indices[i], b = m.Indices[i + 1], c = m.Indices[i + 2], ab = Middle(a, b), bc = Middle(b, c), ca = Middle(c, a);
            indices.AddRange([a, ab, ca, ab, b, bc, ca, bc, c, ab, bc, ca]);
        }
        return new("m" + index, texture, [.. p], [.. t], [.. n], [.. indices]);
    }

    /// <summary>Orange with dark panel lines: impossible to mistake for the classic paint.</summary>
    private static byte[] Repaint(byte[] rgba)
    {
        var result = new byte[rgba.Length];
        for (int i = 0; i < rgba.Length; i += 4)
        {
            int x = i / 4 % Size, y = i / 4 / Size;
            int light = 70 + (rgba[i] + rgba[i + 1] + rgba[i + 2]) / 3;
            if (x % 64 < 3 || y % 64 < 3) light /= 3;
            result[i] = (byte)Math.Min(255, light * 5 / 4); result[i + 1] = (byte)(light * 5 / 9); result[i + 2] = (byte)(light / 6); result[i + 3] = 255;
        }
        return result;
    }

    internal static byte[] Flip(byte[] rgba)
    {
        var result = new byte[rgba.Length];
        int stride = Size * 4;
        for (int y = 0; y < Size; y++) Buffer.BlockCopy(rgba, y * stride, result, (Size - 1 - y) * stride, stride);
        return result;
    }

    internal static void Maps(string folder, byte[] colour)
    {
        Directory.CreateDirectory(folder);
        Dds(Path.Combine(folder, "basecolor.dds"), 3, Size, colour);
        Dds(Path.Combine(folder, "emission.dds"), 3, Size, new byte[colour.Length]);
        Dds(Path.Combine(folder, "normal.dds"), 5, Size, null);
        Dds(Path.Combine(folder, "metallic.dds"), 4, Size, null);
        Dds(Path.Combine(folder, "roughness.dds"), 4, Size, null);
    }

    /// <summary>A mipmapped BC3 colour map, or constant BC4/BC5 data (value one half).</summary>
    public static void Dds(string path, int bc, int size, byte[]? rgba)
    {
        using var writer = new BinaryWriter(File.Create(path));
        var h = new uint[36];
        h[0] = 124; h[2] = h[3] = (uint)size; h[6] = 1 + (uint)Math.Log2(size); h[18] = 32; h[19] = 4; h[20] = 0x30315844;
        h[31] = bc switch { 5 => 83u, 4 => 80u, _ => 78u }; h[32] = 3; h[34] = 1;
        writer.Write("DDS "u8);
        foreach (uint value in h) writer.Write(value);
        byte[] flat = bc == 5 ? [128, 128, 0, 0, 0, 0, 0, 0, 128, 128, 0, 0, 0, 0, 0, 0] : [128, 128, 0, 0, 0, 0, 0, 0];
        for (int side = size; ; side /= 2)
        {
            int blocks = (side + 3) / 4;
            for (int i = 0; i < blocks * blocks; i++)
                if (rgba is null) writer.Write(flat); else Block(writer, rgba, side, i % blocks * 4, i / blocks * 4);
            if (side == 1) break;
            if (rgba is not null) rgba = Half(rgba, side);
        }
    }

    private static byte[] Half(byte[] rgba, int side)
    {
        int half = side / 2;
        var result = new byte[half * half * 4];
        for (int y = 0; y < half; y++)
            for (int x = 0; x < half; x++)
                for (int c = 0; c < 4; c++)
                {
                    int At(int dx, int dy) => rgba[((2 * y + dy) * side + 2 * x + dx) * 4 + c];
                    result[(y * half + x) * 4 + c] = (byte)((At(0, 0) + At(1, 0) + At(0, 1) + At(1, 1) + 2) / 4);
                }
        return result;
    }

    private static void Block(BinaryWriter writer, byte[] rgba, int side, int left, int top)
    {
        Span<int> at = stackalloc int[16], light = stackalloc int[16];
        int low = 0, high = 0;
        for (int i = 0; i < 16; i++)
        {
            at[i] = (Math.Min(side - 1, top + i / 4) * side + Math.Min(side - 1, left + i % 4)) * 4;
            light[i] = rgba[at[i]] * 2 + rgba[at[i] + 1] * 3 + rgba[at[i] + 2];
            if (light[i] < light[low]) low = i;
            if (light[i] > light[high]) high = i;
        }
        ushort c0 = Rgb565.Pack(rgba[at[high]], rgba[at[high] + 1], rgba[at[high] + 2]), c1 = Rgb565.Pack(rgba[at[low]], rgba[at[low] + 1], rgba[at[low] + 2]);
        uint bits = 0;
        int range = light[high] - light[low];
        for (int i = 0; i < 16; i++)
        {
            int step = range == 0 ? 0 : (light[high] - light[i]) * 3 / range;            // 0 = c0 ... 3 = c1
            bits |= (step switch { 0 => 0u, 1 => 2u, 2 => 3u, _ => 1u }) << (2 * i);
        }
        writer.Write((ulong)0xFFFF); writer.Write(c0); writer.Write(c1); writer.Write(bits);   // alpha 1, then the colours
    }
}
