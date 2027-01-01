using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Allegiance.ClientCore.MonoGame.Rendering;

namespace Allegiance.ClientCore.MonoGame.Tests;

public sealed class Bc7ToBc3Tests
{
    private static byte[] Blocks(int count)
    {
        var blocks = new byte[count * 16];
        for (int i = 0; i < count; i++)
        {
            SHA256.HashData(Encoding.ASCII.GetBytes($"bc7 {i}")).AsSpan(0, 16).CopyTo(blocks.AsSpan(i * 16));
            int mode = i % 8;
            blocks[i * 16] = (byte)(blocks[i * 16] & ~((2 << mode) - 1) | 1 << mode);
        }
        return blocks;
    }

    [Fact]
    public void Blocks_of_all_eight_modes_decode_as_in_another_decoder()
    {
        var blocks = Blocks(8192);
        var texels = new byte[blocks.Length * 4];
        for (int i = 0; i < blocks.Length; i += 16) Bc7ToBc3.Decode(blocks.AsSpan(i, 16), texels.AsSpan(i * 4, 64));
        // The sum of what Pillow 12.1.1 makes of the same blocks.
        Assert.Equal("f4ffadec75bde9853a51539ef3534ec0a3b02afef8dab239f0fb027c221bcaf5", Convert.ToHexStringLower(SHA256.HashData(texels)));
    }

    [Fact]
    public void A_block_of_one_colour_stays_that_colour_and_keeps_its_alpha()
    {
        // Mode 5: both ends the same, 7 bits of colour, 8 of alpha.
        UInt128 block = 1u << 5;
        int at = 8;
        void Put(int value, int bits) { block |= (UInt128)(uint)value << at; at += bits; }
        foreach (int colour in new[] { 100, 60, 20 }) { Put(colour, 7); Put(colour, 7); }
        Put(77, 8); Put(77, 8);
        var bytes = new byte[16];
        BinaryPrimitives.WriteUInt128LittleEndian(bytes, block);
        var opaque = bytes.ToArray();

        Bc7ToBc3.Convert(bytes, opaque: false);
        Assert.Equal(77, bytes[0]);
        Assert.Equal(77, bytes[1]);
        int packed = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(8));
        Assert.InRange((packed >> 11) * 255 / 31 - 201, -5, 5);
        Assert.InRange((packed >> 5 & 63) * 255 / 63 - 120, -3, 3);
        Assert.InRange((packed & 31) * 255 / 31 - 40, -5, 5);

        Bc7ToBc3.Convert(opaque, opaque: true);
        Assert.Equal([255, 255, 0, 0, 0, 0, 0, 0], opaque[..8]);
        Assert.Equal(bytes[8..], opaque[8..]);
    }
}
