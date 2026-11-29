using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Allegiance.Core.Rendering;

/// <summary>A decoded, premultiplied sprite. Rows start at the top left.</summary>
public sealed record GalaxySprite(byte[] Rgba, int W, int H);
public readonly record struct GalaxyUv(float U0, float V0, float U1, float V1);
public sealed record GalaxyAtlasData(int Width, int Height, byte[] Rgba, GalaxyUv[] Uvs)
{
    public int SpriteCount => Uvs.Length - 1;
    public int LrdIndex => SpriteCount;
}

/// <summary>P1110: the P589 shelf layout, pixels and LRD shared by desktop and
/// publication. No graphics device, PNG decoder or platform dependency.</summary>
public static class GalaxyAtlas
{
    public const int Width = 1024;
    private const int Gap = 2;
    public const string AssetPrefix = "p589gal/atlas-";
    public const string AssetSuffix = ".rgba";
    public const int HeaderSize = 60;
    public const int Version = 1;
    public const int MaxHeight = 4096;
    public const int MaxSprites = 1024;

    /// <summary>Keep the original single-precision multiply and truncation,
    /// including low-alpha pixels. Integer division can round differently.</summary>
    public static byte[] Premultiply(ReadOnlySpan<byte> rgba)
    {
        if (rgba.Length % 4 != 0) throw new ArgumentException("RGBA length", nameof(rgba));
        var result = rgba.ToArray();
        for (int i = 0; i < result.Length; i += 4)
        {
            float a = rgba[i + 3] / 255f;
            result[i] = (byte)(rgba[i] * a);
            result[i + 1] = (byte)(rgba[i + 1] * a);
            result[i + 2] = (byte)(rgba[i + 2] * a);
        }
        return result;
    }

    public static GalaxyAtlasData Build(IReadOnlyList<GalaxySprite> sprites)
    {
        if (sprites.Count is < 1 or > MaxSprites) throw new ArgumentException("Sprite count", nameof(sprites));
        int x = Gap, y = Gap, rowH = 0, maxBottom = Gap;
        var rects = new List<(int X, int Y, int W, int H)>();
        foreach (var sprite in sprites)
        {
            int w = sprite.W, h = sprite.H;
            if (w <= 0 || w > Width - 2 * Gap || h <= 0 || h > MaxHeight - 2 * Gap ||
                sprite.Rgba.Length != (long)w * h * 4)
                throw new ArgumentException("Sprite size", nameof(sprites));
            if (x + w + Gap > Width) { x = Gap; y += rowH + Gap; rowH = 0; }
            rects.Add((x, y, w, h));
            x += w + Gap;
            rowH = Math.Max(rowH, h);
            maxBottom = Math.Max(maxBottom, y + h);
        }
        const int lrd = 24;
        int lrdX = x, lrdY = y;
        if (lrdX + lrd + Gap > Width) { lrdX = Gap; lrdY = y + rowH + Gap; }
        maxBottom = Math.Max(maxBottom, lrdY + lrd);
        rects.Add((lrdX, lrdY, lrd, lrd));
        int height = maxBottom + Gap;
        if (height > MaxHeight) throw new ArgumentException("Atlas height", nameof(sprites));
        var pixels = new byte[Width * height * 4];
        var uvs = new GalaxyUv[rects.Count];
        for (int i = 0; i < rects.Count; i++)
        {
            var r = rects[i];
            byte[] src = i < sprites.Count ? sprites[i].Rgba : BuildLrdSprite(lrd);
            for (int yy = 0; yy < r.H; yy++)
                src.AsSpan(yy * r.W * 4, r.W * 4).CopyTo(pixels.AsSpan(((r.Y + yy) * Width + r.X) * 4));
            uvs[i] = new(r.X / (float)Width, r.Y / (float)height,
                (r.X + r.W) / (float)Width, (r.Y + r.H) / (float)height);
        }
        return new(Width, height, pixels, uvs);
    }

    public static List<GalaxySprite> FallbackSprites()
    {
        var sprites = new List<GalaxySprite>();
        foreach (var (ex, ey) in new[] { (1f, 1f), (1.6f, 0.6f), (0.6f, 1.6f), (1.3f, 0.85f) })
        {
            const int S = 64;
            var rgba = new byte[S * S * 4];
            for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                float nx = (x - S / 2f) / (S / 2f), ny = (y - S / 2f) / (S / 2f);
                float rr = MathF.Sqrt((nx / ex) * (nx / ex) + (ny / ey) * (ny / ey));
                // bright core + soft falloff (rough galaxy profile)
                float core = MathF.Exp(-rr * rr * 5f);
                float halo = MathF.Exp(-rr * rr * 1.2f);
                float v = Math.Clamp(0.25f * halo + 0.75f * core, 0f, 1f);
                int i = (y * S + x) * 4;
                rgba[i] = rgba[i + 1] = rgba[i + 2] = (byte)(v * 255);
                rgba[i + 3] = (byte)(v * 255); // premultiplied
            }
            sprites.Add(new(rgba, S, S));
        }
        return sprites;
    }

    private static byte[] BuildLrdSprite(int size)
    {
        var rgba = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float dx = (x - size / 2f) / (size / 2f), dy = (y - size / 2f) / (size / 2f);
            float rr = MathF.Sqrt(dx * dx + dy * dy);
            float core = MathF.Exp(-rr * rr * 18f);   // bright compact core
            float halo = MathF.Exp(-rr * rr * 3f);    // faint extended halo
            float v = Math.Clamp(0.35f * halo + 0.65f * core, 0f, 1f);
            int i = (y * size + x) * 4;
            rgba[i] = rgba[i + 1] = rgba[i + 2] = (byte)(v * 255);
            rgba[i + 3] = (byte)(v * 255);
        }
        return rgba;
    }


    /// <summary>SHA256 of ordinal source records: LE32 UTF8 name length, name,
    /// LE64 original byte length, original PNG bytes. Paths are relative POSIX.</summary>
    public static byte[] SourceHash(IEnumerable<(string Name, byte[] Bytes)> sources)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> length = stackalloc byte[8];
        foreach (var (name, bytes) in sources.OrderBy(s => s.Name, StringComparer.Ordinal))
        {
            byte[] encoded = Encoding.UTF8.GetBytes(name);
            BinaryPrimitives.WriteInt32LittleEndian(length, encoded.Length);
            hash.AppendData(length[..4]); hash.AppendData(encoded);
            BinaryPrimitives.WriteInt64LittleEndian(length, bytes.LongLength);
            hash.AppendData(length); hash.AppendData(bytes);
        }
        return hash.GetHashAndReset();
    }

    public static string AssetName(ReadOnlySpan<byte> sourceHash)
    {
        if (sourceHash.Length != 32) throw new ArgumentException("Source SHA256 length", nameof(sourceHash));
        return AssetPrefix + Convert.ToHexStringLower(sourceHash) + AssetSuffix;
    }

    public static bool IsAssetName(string name) => name.Length == AssetPrefix.Length + 64 + AssetSuffix.Length &&
        name.StartsWith(AssetPrefix, StringComparison.Ordinal) && name.EndsWith(AssetSuffix, StringComparison.Ordinal) &&
        name.AsSpan(AssetPrefix.Length, 64).IndexOfAnyExcept("0123456789abcdef") < 0;

    /// <summary>Little-endian GALATLAS v1: version, width, height, galaxy count,
    /// LRD index, source SHA256; count+1 float32 UV quads; raw premultiplied RGBA.
    /// The verified pack name binds the header's source hash. The pack's SHA256
    /// authenticates the complete file before this reader is called.</summary>
    public static void Write(Stream output, GalaxyAtlasData atlas, byte[] sourceHash)
    {
        if (sourceHash.Length != 32) throw new ArgumentException("Source SHA256 length", nameof(sourceHash));
        using var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true);
        writer.Write("GALATLAS"u8); writer.Write(Version); writer.Write(atlas.Width); writer.Write(atlas.Height);
        writer.Write(atlas.SpriteCount); writer.Write(atlas.LrdIndex); writer.Write(sourceHash);
        foreach (var uv in atlas.Uvs) { writer.Write(uv.U0); writer.Write(uv.V0); writer.Write(uv.U1); writer.Write(uv.V1); }
        writer.Write(atlas.Rgba);
    }

    public static GalaxyAtlasData Read(Stream input, string assetName)
    {
        if (!IsAssetName(assetName)) throw new InvalidDataException("Invalid atlas source hash name");
        using var reader = new BinaryReader(input, Encoding.UTF8, leaveOpen: true);
        if (!reader.ReadBytes(8).AsSpan().SequenceEqual("GALATLAS"u8) || reader.ReadInt32() != Version)
            throw new InvalidDataException("Invalid galaxy atlas magic/version");
        int width = reader.ReadInt32(), height = reader.ReadInt32(), count = reader.ReadInt32(), lrd = reader.ReadInt32();
        if (width != Width || height is < 28 or > MaxHeight || count is < 1 or > MaxSprites || lrd != count)
            throw new InvalidDataException("Invalid galaxy atlas dimensions/count/LRD");
        var sourceHash = reader.ReadBytes(32);
        if (sourceHash.Length != 32 || AssetName(sourceHash) != assetName)
            throw new InvalidDataException("Galaxy atlas source hash mismatch");
        int pixelLength = checked(width * height * 4);
        long expected = HeaderSize + (count + 1L) * 16 + pixelLength;
        if (input.CanSeek && input.Length != expected) throw new InvalidDataException("Invalid galaxy atlas length");
        var uvs = new GalaxyUv[count + 1];
        for (int i = 0; i <= count; i++)
        {
            var uv = new GalaxyUv(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            if (!float.IsFinite(uv.U0) || !float.IsFinite(uv.V0) || !float.IsFinite(uv.U1) || !float.IsFinite(uv.V1) ||
                uv.U0 <= 0 || uv.V0 <= 0 || uv.U1 >= 1 || uv.V1 >= 1 || uv.U0 >= uv.U1 || uv.V0 >= uv.V1)
                throw new InvalidDataException("Invalid galaxy atlas UV");
            if (i == lrd && (MathF.Abs((uv.U1 - uv.U0) * width - 24) > .001f ||
                MathF.Abs((uv.V1 - uv.V0) * height - 24) > .001f))
                throw new InvalidDataException("Invalid galaxy atlas LRD UV");
            uvs[i] = uv;
        }
        var pixels = new byte[pixelLength];
        input.ReadExactly(pixels);
        if (input.ReadByte() != -1) throw new InvalidDataException("Trailing galaxy atlas data");
        return new(width, height, pixels, uvs);
    }
}
