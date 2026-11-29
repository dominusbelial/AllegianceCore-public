using System.Text;

namespace Allegiance.Core.Rendering;

public sealed record PremultipliedTextureData(int Width, int Height, byte[] Rgba);

/// <summary>P1110b: one bounded, top-left-row raw premultiplied RGBA texture.
/// The verified logical name commits to the original PNG record; pack SHA256
/// authenticates the entire derived file. No decoder or graphics dependency.</summary>
public static class PremultipliedTexture
{
    public const int Version = 1;
    public const int HeaderSize = 52;
    public const int MaxDimension = 1024;
    public const string AssetPrefix = "p589obj/";
    private const string Suffix = ".rgba";

    public static string AssetName(string sourceName, ReadOnlySpan<byte> sourceHash)
    {
        if (sourceHash.Length != 32) throw new ArgumentException("Source SHA256 length", nameof(sourceHash));
        if (!sourceName.StartsWith(AssetPrefix, StringComparison.Ordinal) ||
            !sourceName.EndsWith(".png", StringComparison.Ordinal) ||
            !ValidSlug(sourceName.AsSpan(AssetPrefix.Length, sourceName.Length - AssetPrefix.Length - 4)))
            throw new ArgumentException("Invalid painting source name", nameof(sourceName));
        return sourceName[..^4] + "-" + Convert.ToHexStringLower(sourceHash) + Suffix;
    }

    private static bool ValidSlug(ReadOnlySpan<char> slug) => slug.Length is > 0 and <= 128 &&
        slug.IndexOfAnyExcept("abcdefghijklmnopqrstuvwxyz0123456789-") < 0;

    public static bool IsAssetName(string name)
    {
        int hashStart = name.Length - Suffix.Length - 64;
        return hashStart > AssetPrefix.Length && name.StartsWith(AssetPrefix, StringComparison.Ordinal) &&
            name.EndsWith(Suffix, StringComparison.Ordinal) && name[hashStart - 1] == '-' &&
            ValidSlug(name.AsSpan(AssetPrefix.Length, hashStart - AssetPrefix.Length - 1)) &&
            name.AsSpan(hashStart, 64).IndexOfAnyExcept("0123456789abcdef") < 0;
    }

    public static string SourceName(string assetName) => IsAssetName(assetName)
        ? assetName[..^(64 + 1 + 5)] + ".png"
        : throw new InvalidDataException("Invalid premultiplied texture name");

    private static int PixelLength(int width, int height)
    {
        if (width is < 1 or > MaxDimension || height is < 1 or > MaxDimension)
            throw new InvalidDataException("Invalid premultiplied texture dimensions");
        return checked(width * height * 4);
    }

    /// <summary>LE PMULRGBA, version, width, height, source SHA256, RGBA bytes.
    /// Uses GalaxyAtlas.SourceHash and GalaxyAtlas.Premultiply unchanged.</summary>
    public static void Write(Stream output, PremultipliedTextureData texture, byte[] sourceHash)
    {
        if (sourceHash.Length != 32) throw new ArgumentException("Source SHA256 length", nameof(sourceHash));
        if (texture.Rgba.Length != PixelLength(texture.Width, texture.Height))
            throw new InvalidDataException("Invalid premultiplied texture pixels");
        using var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true);
        writer.Write("PMULRGBA"u8); writer.Write(Version); writer.Write(texture.Width); writer.Write(texture.Height);
        writer.Write(sourceHash); writer.Write(texture.Rgba);
    }

    public static PremultipliedTextureData Read(Stream input, string assetName)
    {
        string sourceName = SourceName(assetName);
        using var reader = new BinaryReader(input, Encoding.UTF8, leaveOpen: true);
        if (!reader.ReadBytes(8).AsSpan().SequenceEqual("PMULRGBA"u8) || reader.ReadInt32() != Version)
            throw new InvalidDataException("Invalid premultiplied texture magic/version");
        int width = reader.ReadInt32(), height = reader.ReadInt32();
        int length = PixelLength(width, height);
        byte[] hash = reader.ReadBytes(32);
        if (hash.Length != 32 || AssetName(sourceName, hash) != assetName)
            throw new InvalidDataException("Premultiplied texture source hash mismatch");
        if (input.CanSeek && input.Length - input.Position != length)
            throw new InvalidDataException("Invalid premultiplied texture length");
        var pixels = new byte[length]; input.ReadExactly(pixels);
        if (input.ReadByte() != -1) throw new InvalidDataException("Trailing premultiplied texture data");
        return new(width, height, pixels);
    }
}
