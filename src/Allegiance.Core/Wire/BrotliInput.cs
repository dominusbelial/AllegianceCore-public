using System.IO.Compression;

namespace Allegiance.Core.Wire;

/// <summary>Reads Brotli data. .NET leaves its decoder out of a page, so the page brings its own.</summary>
public static class BrotliInput
{
    /// <summary>Unpacks everything, or fails above the given number of bytes. Null: .NET's own stream.</summary>
    public static Func<byte[], int, byte[]>? Decoder { get; set; }

    internal static Stream Open(byte[] packed, int most) => Decoder is { } decoder
        ? new MemoryStream(decoder(packed, most))
        : new BrotliStream(new MemoryStream(packed), CompressionMode.Decompress);
}
