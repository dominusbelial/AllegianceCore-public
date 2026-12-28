using System.Runtime.InteropServices;

namespace Allegiance.ClientCore.Web;

/// <summary>Google's Brotli decoder, which .NET links into every page but does not offer there.</summary>
internal static unsafe partial class BrotliDecoder
{
    [LibraryImport("libSystem.IO.Compression.Native")]
    private static partial int BrotliDecoderDecompress(nuint packedSize, byte* packed, nuint* size, byte* output);

    public static byte[] Unpack(byte[] packed, int most)
    {
        for (int room = Math.Min(most, Math.Max(64 * 1024, packed.Length * 16)); ; room = Math.Min(most, room * 4))
        {
            var output = new byte[room];
            nuint size = (nuint)room;
            int result;
            fixed (byte* from = packed, to = output) result = BrotliDecoderDecompress((nuint)packed.Length, from, &size, to);
            if (result == 1) return output[..(int)size];
            if (room == most) throw new InvalidDataException("damaged or too large Brotli data");
        }
    }
}
