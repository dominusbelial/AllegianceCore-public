using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Allegiance.Update.Remodel;

public sealed class RemodelPackCookOptions
{
    /// <summary>The working pack; its files may be links.</summary>
    public required string Folder { get; init; }
    /// <summary>A new folder for the result: plain files only, ready for <see cref="RemodelPackBuilder"/>.</summary>
    public required string Output { get; init; }
    /// <summary>The largest side of an HD map in pixels; 0 keeps every map as it is.</summary>
    public int MaxMap { get; init; }
    /// <summary>The same for the two maps that only say how the surface shines (metallic, roughness); 0 = like <see cref="MaxMap"/>.</summary>
    public int MaxSurfaceMap { get; init; }
    /// <summary>The largest side of the plain 16-bit pictures (<c>*bmp.mdl</c>) that are drawn without HD maps; 0 keeps them.</summary>
    public int MaxPicture { get; init; }
    /// <summary>Rounds the points of the meshes (<see cref="RemodelPackCooker.RoundMeshes"/>): nothing moves by more than a 65,000th of the
    /// model, and the pack gets about a fifth smaller to download.</summary>
    public bool RoundMeshes { get; init; }
    /// <summary>Without the <c>planets</c> folder.</summary>
    public bool SkipPlanets { get; init; }
    /// <summary>Texts that go beside the models (LICENSE.txt, README.txt).</summary>
    public IReadOnlyList<string> Texts { get; init; } = [];
}

/// <summary>What the cooker did.</summary>
public sealed record RemodelPackCooked(int Files, long BytesBefore, long BytesAfter, int MapsCut, int PicturesCut);

/// <summary>RP2 — makes the folder that is published out of the folder that is worked with: links become files, and for the standard pack the
/// textures get smaller. An HD map already holds its own smaller sizes (mip levels), so the large ones are cut off; nothing is compressed again,
/// and the picture is exactly the one the game shows from farther away. The meshes stay as they are, or are rounded.</summary>
public static class RemodelPackCooker
{
    private const int DdsHeader = 148;
    private static readonly string[] SurfaceMaps = ["metallic", "roughness"];

    public static RemodelPackCooked Cook(RemodelPackCookOptions o)
    {
        string root = Path.GetFullPath(o.Folder), output = Path.GetFullPath(o.Output);
        if (!Directory.Exists(root)) throw new RemodelPackException("There is no such pack folder.");
        if ((output + Path.DirectorySeparatorChar).StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new RemodelPackException("The output folder must not be inside the pack folder.");
        if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any()) throw new RemodelPackException("The output folder is not empty.");
        foreach (int size in new[] { o.MaxMap, o.MaxSurfaceMap, o.MaxPicture })
            if (size != 0 && (size < 4 || !int.IsPow2(size))) throw new RemodelPackException("A size must be a power of two, 4 or more.");

        string manifestPath = Path.Combine(root, "hd", "manifest.json");
        var manifest = File.Exists(manifestPath) ? JsonNode.Parse(File.ReadAllText(manifestPath)) as JsonObject : null;
        var textures = manifest?["textures"] as JsonObject;
        if (manifest is not null && (textures is null || (int?)manifest["schema"] != 3)) throw new RemodelPackException("hd/manifest.json is not a compressed pack (schema 3).");

        var jobs = new List<string>();
        void Walk(string folder, string prefix)
        {
            foreach (string path in Directory.EnumerateFileSystemEntries(folder))
            {
                string name = prefix + Path.GetFileName(path);
                if (Directory.Exists(path)) { if (name != "planets" || !o.SkipPlanets) Walk(path, name + "/"); continue; }
                if (name == "hd/manifest.json") continue;
                if (!RemodelPackFormat.MayContain(name)) throw new RemodelPackException($"{name} does not belong in a remodel pack.");
                if (name.StartsWith("hd/textures/", StringComparison.Ordinal) && textures?.ContainsKey(name.Split('/')[2]) != true)
                    throw new RemodelPackException($"{name} is not in hd/manifest.json.");
                jobs.Add(name);
            }
        }
        Walk(root, "");
        if (jobs.Count == 0) throw new RemodelPackException("The pack folder is empty.");

        long before = 0, after = 0;
        int maps = 0, pictures = 0;
        var gate = new object();
        try
        {
            Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 4, 1, 8) }, name =>
            {
                byte[] old = File.ReadAllBytes(Path.Combine(root, name)), data = old;
                string[] part = name.Split('/');
                string stem = Path.GetFileNameWithoutExtension(name);
                bool map = part is ["hd", "textures", _, _] && name.EndsWith(".dds", StringComparison.OrdinalIgnoreCase);
                if (map) data = CutMap(name, old, SurfaceMaps.Contains(stem) && o.MaxSurfaceMap != 0 ? o.MaxSurfaceMap : o.MaxMap);
                else if (part.Length == 1 && o.MaxPicture != 0) data = CutPicture(old, o.MaxPicture);
                bool picture16 = data != old && !map;
                if (part.Length == 1 && o.RoundMeshes && !picture16 && name.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase)) data = RoundMeshes(old);
                string target = Path.Combine(output, name);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllBytes(target, data);
                lock (gate)
                {
                    before += old.Length; after += data.Length;
                    if (data != old) { if (map) maps++; else if (picture16) pictures++; }
                    // The game compares the plain picture with this checksum before it uses the HD maps.
                    if (picture16 && part.Length == 1 && Entry(textures, stem) is { } picture)
                    {
                        if (!string.Equals((string?)picture["native"]?["TextureSha256"], RemodelPackFormat.Hash(old), StringComparison.OrdinalIgnoreCase))
                            throw new RemodelPackException($"{name} is not the picture hd/manifest.json was made for.");
                        picture["native"]!["TextureSha256"] = RemodelPackFormat.Hash(data);
                    }
                    if (map && data != old && Entry(textures, part[2]) is { } entry && entry["maps"]?[stem] is JsonObject about)
                    {
                        var (width, height, mips) = Size(data);
                        about["width"] = width; about["height"] = height; about["mipCount"] = mips; about["residentBytes"] = (long)(data.Length - DdsHeader);
                        entry["residentBytes"] = ((JsonObject)entry["maps"]!).Sum(m => m.Value?["residentBytes"] is { } bytes ? long.Parse(bytes.ToJsonString()) : 0);
                    }
                }
            });
        }
        catch (AggregateException e) when (e.InnerExceptions.OfType<RemodelPackException>().FirstOrDefault() is { } reason) { throw reason; }
        if (manifest is not null)
            File.WriteAllText(Path.Combine(output, "hd", "manifest.json"), manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true, NewLine = "\n" }));
        foreach (string text in o.Texts)
        {
            if (!RemodelPackFormat.MayContain(Path.GetFileName(text))) throw new RemodelPackException($"{Path.GetFileName(text)} does not belong in a remodel pack.");
            File.Copy(text, Path.Combine(output, Path.GetFileName(text)));
        }
        return new(jobs.Count + (manifest is null ? 0 : 1) + o.Texts.Count, before, after, maps, pictures);
    }

    private static JsonObject? Entry(JsonObject? textures, string stem)
        => textures?.FirstOrDefault(t => string.Equals(t.Key, stem, StringComparison.OrdinalIgnoreCase)).Value as JsonObject;

    private static (int Width, int Height, int Mips) Size(ReadOnlySpan<byte> dds)
        => (Int(dds, 16), Int(dds, 12), Int(dds, 28));

    private static int Int(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadInt32LittleEndian(data[at..]);

    /// <summary>Cuts the largest mip levels off a block-compressed DDS file with a DX10 header.</summary>
    internal static byte[] CutMap(string name, byte[] dds, int max)
    {
        if (max == 0) return dds;
        if (dds.Length < DdsHeader || !dds.AsSpan(0, 4).SequenceEqual("DDS "u8) || !dds.AsSpan(84, 4).SequenceEqual("DX10"u8))
            throw new RemodelPackException($"{name} is not a DDS file this tool can cut.");
        int block = Int(dds, 128) switch
        {
            70 or 71 or 72 or 79 or 80 or 81 => 8,             // BC1, BC4
            76 or 77 or 78 or 82 or 83 or 84 or 97 or 98 or 99 => 16,   // BC3, BC5, BC7
            var other => throw new RemodelPackException($"{name} has the format {other}, which this tool does not know."),
        };
        var (width, height, mips) = Size(dds);
        static long Level(int w, int h, int block) => (long)((w + 3) / 4) * ((h + 3) / 4) * block;
        long all = 0;
        for (int i = 0; i < mips; i++) all += Level(Math.Max(1, width >> i), Math.Max(1, height >> i), block);
        if (all != dds.Length - DdsHeader) throw new RemodelPackException($"{name} does not have the length its header says.");
        int cut = 0;
        long skip = 0;
        while (Math.Max(width, height) > max)
        {
            if (++cut >= mips) throw new RemodelPackException($"{name} has no smaller size inside.");
            skip += Level(width, height, block);
            width = Math.Max(1, width / 2); height = Math.Max(1, height / 2);
        }
        if (cut == 0) return dds;
        byte[] result = [.. dds.AsSpan(0, DdsHeader), .. dds.AsSpan(DdsHeader + (int)skip)];
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(12), height);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(16), width);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(20), (int)Level(width, height, block));
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(28), mips - cut);
        return result;
    }

    /// <summary>Rounds every mesh in a model: places to a 32,768th of the model's size, normals to 1/256, texture places to 1/8192. The numbers
    /// stay 32-bit floats and the file its length, but their last digits, which nobody can see and nothing can compress, are zero. All meshes of a
    /// file share one step, so parts that touch still do.</summary>
    internal static byte[] RoundMeshes(byte[] mdl)
    {
        const int Vertex = 32;
        var found = new List<(int At, int Count)>();
        float size = 0f;
        for (int at = 0; at + 8 <= mdl.Length;)
        {
            if (MeshAt(mdl, at) is not { } mesh) { at += 4; continue; }
            found.Add((at + 8, mesh.Vertices));
            for (int axis = 0; axis < 3; axis++)
            {
                float low = float.MaxValue, high = float.MinValue;
                for (int i = 0; i < mesh.Vertices; i++) { float v = Single(mdl, at + 8 + i * Vertex + axis * 4); low = Math.Min(low, v); high = Math.Max(high, v); }
                size = Math.Max(size, high - low);
            }
            at += 8 + mesh.Vertices * Vertex + mesh.Indices * 2;
        }
        if (found.Count == 0 || !(size > 0f)) return mdl;
        double step = Math.Pow(2, Math.Floor(Math.Log2(size / 32768.0)));
        byte[] result = (byte[])mdl.Clone();
        foreach (var (at, count) in found)
            for (int i = 0; i < count; i++)
                for (int n = 0; n < 8; n++)
                {
                    int place = at + i * Vertex + n * 4;
                    double unit = n < 3 ? step : n < 5 ? 1.0 / 8192 : 1.0 / 256;
                    BinaryPrimitives.WriteSingleLittleEndian(result.AsSpan(place), (float)(Math.Round(Single(mdl, place) / unit) * unit) + 0f);
                }
        return result;
    }

    private static float Single(byte[] data, int at) => BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(at));

    /// <summary>A mesh begins here: two counts, then points of eight floats (place, texture place, normal) and 16-bit numbers of points. Every
    /// point and every number is looked at, so nothing else is taken for one. The small whole
    /// numbers in front of a mesh can line up with its first points; read as fractions they are smaller than anything in a mesh.</summary>
    private static (int Vertices, int Indices)? MeshAt(byte[] mdl, int at)
    {
        uint vertices = BinaryPrimitives.ReadUInt32LittleEndian(mdl.AsSpan(at)), indices = BinaryPrimitives.ReadUInt32LittleEndian(mdl.AsSpan(at + 4));
        if (vertices is < 3 or > 65536 || indices < 3 || indices % 3 != 0) return null;
        long end = at + 8L + vertices * 32L + indices * 2L;
        if (end > mdl.Length) return null;
        for (int i = 0; i < vertices; i++)
        {
            int p = at + 8 + i * 32;
            for (int n = 0; n < 8; n++) if (float.IsSubnormal(Single(mdl, p + n * 4))) return null;
            for (int n = 0; n < 5; n++) if (!(Math.Abs(Single(mdl, p + n * 4)) < 1e5f)) return null;
            float x = Single(mdl, p + 20), y = Single(mdl, p + 24), z = Single(mdl, p + 28), length = x * x + y * y + z * z;
            if (!(length is > 0.9f and < 1.1f or 0f)) return null;
        }
        for (long i = at + 8L + vertices * 32L; i < end; i += 2)
            if (BinaryPrimitives.ReadUInt16LittleEndian(mdl.AsSpan((int)i)) >= vertices) return null;
        return ((int)vertices, (int)indices);
    }

    /// <summary>Halves a plain 16-bit (5-6-5) picture until it is small enough. Every other file comes back as it is.</summary>
    internal static byte[] CutPicture(byte[] mdl, int max)
    {
        // The picture's own header: width, height, bytes per line, bits, red, green and blue mask; the pixels are the end of the file.
        for (int at = 0; at <= Math.Min(400, mdl.Length - 40); at += 4)
        {
            int width = Int(mdl, at), height = Int(mdl, at + 4);
            if (width is < 8 or > 8192 || height is < 8 or > 8192 || Int(mdl, at + 8) != width * 2 || Int(mdl, at + 12) != 16
                || Int(mdl, at + 16) != 0xF800 || Int(mdl, at + 20) != 0x7E0 || Int(mdl, at + 24) != 0x1F) continue;
            int start = mdl.Length - width * height * 2;
            if (start < at + 28 || start > at + 64) return mdl;
            if (Math.Max(width, height) <= max || !int.IsPow2(width) || !int.IsPow2(height)) return mdl;
            var pixels = new ushort[width * height];
            Buffer.BlockCopy(mdl, start, pixels, 0, pixels.Length * 2);
            while (Math.Max(width, height) > max && Math.Min(width, height) > 1)
            {
                int w = width / 2, h = height / 2;
                var half = new ushort[w * h];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int a = pixels[2 * y * width + 2 * x], b = pixels[2 * y * width + 2 * x + 1],
                            c = pixels[(2 * y + 1) * width + 2 * x], d = pixels[(2 * y + 1) * width + 2 * x + 1];
                        int Mean(int shift, int mask) => ((a >> shift & mask) + (b >> shift & mask) + (c >> shift & mask) + (d >> shift & mask) + 2) / 4 << shift;
                        half[y * w + x] = (ushort)(Mean(11, 31) | Mean(5, 63) | Mean(0, 31));
                    }
                (pixels, width, height) = (half, w, h);
            }
            byte[] result = new byte[start + pixels.Length * 2];
            mdl.AsSpan(0, start).CopyTo(result);
            BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(at), width);
            BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(at + 4), height);
            BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(at + 8), width * 2);
            Buffer.BlockCopy(pixels, 0, result, start, pixels.Length * 2);
            return result;
        }
        return mdl;
    }
}
