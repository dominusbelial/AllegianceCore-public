// MA-047 — look packs and a small "original art" folder made from numbers alone: balls, spikes, checks and tones.
// Used by the proof tool and, linked, by MA047LookPackTests. Contains no game art.
using System.Buffers.Binary;
using System.Text;
using Allegiance.Core;
using Allegiance.Core.Imaging;
using Allegiance.Tools.MdlToGlb;

internal static class PackMaker
{
    public const string Manifest = """{"name":"Test pack","version":"1.0","author":"Nobody","licence":"CC0"}""";

    public static string Folder(string root, string id, string? manifest = Manifest)
    {
        string dir = Directory.CreateDirectory(Path.Combine(root, id)).FullName;
        if (manifest is not null) File.WriteAllText(Path.Combine(dir, "pack.json"), manifest);
        return dir;
    }

    public static string NamedManifest(string name) => Manifest.Replace("Test pack", name);

    public static byte[] Pixels(int width, int height, (byte R, byte G, byte B) a, (byte R, byte G, byte B)? b = null, int cell = 32)
    {
        var rgba = new byte[width * height * 4];
        for (int i = 0; i < width * height; i++)
        {
            var c = b is { } other && (i % width / cell + i / width / cell) % 2 == 1 ? other : a;
            (rgba[4 * i], rgba[4 * i + 1], rgba[4 * i + 2], rgba[4 * i + 3]) = (c.R, c.G, c.B, 255);
        }
        return rgba;
    }

    public static byte[] Png((byte, byte, byte) a, (byte, byte, byte)? b = null, int size = 64) => RgbPng.Encode(size, size, Pixels(size, size, a, b, size / 8));

    public static byte[] Texture(string stem, (byte, byte, byte) colour, int size = 64) => MdlTextureWriter.Write(stem, size, size, Pixels(size, size, colour));

    /// <summary>A ball of rings and segments. <paramref name="spikes"/> pushes every second corner in, which no original has.</summary>
    public static GlbMesh Ball(string? texture, float radius, int segments = 16, bool spikes = false)
    {
        int rings = segments / 2;
        var (p, n, t, order) = (new List<float>(), new List<float>(), new List<float>(), new List<ushort>());
        for (int y = 0; y <= rings; y++)
            for (int x = 0; x <= segments; x++)
            {
                float down = MathF.PI * y / rings, round = 2 * MathF.PI * x / segments;
                float[] at = [MathF.Sin(down) * MathF.Cos(round), MathF.Cos(down), MathF.Sin(down) * MathF.Sin(round)];
                float r = spikes && (x % segments + y) % 2 == 1 ? radius * .45f : radius;
                p.AddRange(at.Select(v => v * r)); n.AddRange(at); t.AddRange([(float)x / segments, (float)y / rings]);
            }
        for (int y = 0; y < rings; y++)
            for (int x = 0; x < segments; x++)
            {
                ushort a = (ushort)(y * (segments + 1) + x), b = (ushort)(a + 1), c = (ushort)(a + segments + 1), d = (ushort)(c + 1);
                order.AddRange([a, c, b, b, c, d]);   // native winding: clockwise seen from outside
            }
        return new("ball", texture, [.. p], [.. t], [.. n], [.. order]);
    }

    public static byte[] Model(string stem, GlbMesh[] meshes, params GlbLodLevel[] levels) => MdlWriter.Write(new GlbExportModel
    {
        Name = stem, Meshes = meshes, LodLevels = levels, Mounts = [], Lights = [], Collision = null, LodPixelRadii = levels.Select(l => l.PixelRadius).ToArray(),
        TextureStems = meshes.Concat(levels.SelectMany(l => l.Meshes)).Select(m => m.TextureStem).OfType<string>().Distinct().ToArray(),
        SourceMdlFrames = [new("thrust", [0, 0, 0], [0, 0, -1], [0, 1, 0]), new("wepemt", [1, 2, 3], [0, 0, 1], [0, 1, 0])],
    });

    public static byte[] Wave(double seconds, double hertz, int channels = 1, int rate = 22050)
    {
        int frames = (int)(seconds * rate), bytes = frames * channels * 2;
        var data = new byte[44 + bytes];
        "RIFF"u8.CopyTo(data); "WAVEfmt "u8.CopyTo(data.AsSpan(8)); "data"u8.CopyTo(data.AsSpan(36));
        void U32(int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(at), value);
        void U16(int at, int value) => BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(at), (ushort)value);
        U32(4, 36 + bytes); U32(16, 16); U16(20, 1); U16(22, channels); U32(24, rate); U32(28, rate * channels * 2); U16(32, channels * 2); U16(34, 16); U32(40, bytes);
        for (int i = 0; i < frames * channels; i++)
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(44 + 2 * i), (short)(8000 * Math.Sin(2 * Math.PI * hertz * (i / channels) / rate)));
        return data;
    }

    /// <summary>A stand-in for the game's art folder: a hull with its own binary texture and collision hull, and a station
    /// whose texture is a picture, as <c>ss303bmp.mdl</c> names <c>ss303.png</c>.</summary>
    public static void WriteArt(string dir)
    {
        Directory.CreateDirectory(dir);
        void Put(string name, byte[] data) => File.WriteAllBytes(Path.Combine(dir, name), data);
        Put("hull.mdl", Model("hull", [Ball("hullbmp", 10)], new GlbLodLevel(20, [Ball("hullbmp", 10, 6)])));
        Put("hullbmp.mdl", Texture("hullbmp", (255, 0, 0)));
        Put("hull.cvh", Encoding.ASCII.GetBytes("the original hit shape"));
        Put("station.mdl", Model("station", [Ball("stationbmp", 50)]));
        Put("stationbmp.mdl", Encoding.ASCII.GetBytes("ImportImageFromFile(\"station.png\", true)"));
        Put("station.png", Png((255, 0, 0)));
        Put("core.igc", [1, 2, 3]);
    }
}
