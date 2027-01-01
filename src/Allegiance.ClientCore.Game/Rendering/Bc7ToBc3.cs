using System.Buffers.Binary;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// BC7 blocks turned into BC3 blocks, for graphics cards that cannot read BC7: every Mac, whose OpenGL ends at 4.1. Both formats take 16 bytes
/// for 4x4 texels, so each block is replaced where it lies and nothing else about a map changes. Runs on the thread that reads the files.
/// The alpha channel keeps its eight steps; colours lose a little, as in any BC3 texture.
/// </summary>
public static class Bc7ToBc3
{
    private readonly record struct Mode(int Subsets, int PartitionBits, int RotationBits, int SelectBits, int Colour, int Alpha, int EndBits, int SharedBits, int Index, int Second);

    private static readonly Mode[] Modes =
    [
        new(3, 4, 0, 0, 4, 0, 1, 0, 3, 0), new(2, 6, 0, 0, 6, 0, 0, 1, 3, 0), new(3, 6, 0, 0, 5, 0, 0, 0, 2, 0), new(2, 6, 0, 0, 7, 0, 1, 0, 2, 0),
        new(1, 0, 2, 1, 5, 6, 0, 0, 2, 3), new(1, 0, 2, 0, 7, 8, 0, 0, 2, 2), new(1, 0, 0, 0, 7, 7, 1, 0, 4, 0), new(2, 6, 0, 0, 5, 5, 1, 0, 2, 0),
    ];
    private static readonly byte[][] Weights = [[], [], [0, 21, 43, 64], [0, 9, 18, 27, 37, 46, 55, 64], [0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64]];

    /// <summary>One bit for each texel: its part of a block in two parts.</summary>
    private static readonly ushort[] Two =
    [
        0xCCCC, 0x8888, 0xEEEE, 0xECC8, 0xC880, 0xFEEC, 0xFEC8, 0xEC80, 0xC800, 0xFFEC, 0xFE80, 0xE800, 0xFFE8, 0xFF00, 0xFFF0, 0xF000,
        0xF710, 0x008E, 0x7100, 0x08CE, 0x008C, 0x7310, 0x3100, 0x8CCE, 0x088C, 0x3110, 0x6666, 0x366C, 0x17E8, 0x0FF0, 0x718E, 0x399C,
        0xAAAA, 0xF0F0, 0x5A5A, 0x33CC, 0x3C3C, 0x55AA, 0x9696, 0xA55A, 0x73CE, 0x13C8, 0x324C, 0x3BDC, 0x6996, 0xC33C, 0x9966, 0x0660,
        0x0272, 0x04E4, 0x4E40, 0x2720, 0xC936, 0x936C, 0x39C6, 0x639C, 0x9336, 0x9CC6, 0x817E, 0xE718, 0xCCF0, 0x0FCC, 0x7744, 0xEE22,
    ];
    /// <summary>Two bits for each texel: its part of a block in three parts.</summary>
    private static readonly uint[] Three =
    [
        0xAA685050, 0x6A5A5040, 0x5A5A4200, 0x5450A0A8, 0xA5A50000, 0xA0A05050, 0x5555A0A0, 0x5A5A5050, 0xAA550000, 0xAA555500, 0xAAAA5500, 0x90909090,
        0x94949494, 0xA4A4A4A4, 0xA9A59450, 0x2A0A4250, 0xA5945040, 0x0A425054, 0xA5A5A500, 0x55A0A0A0, 0xA8A85454, 0x6A6A4040, 0xA4A45000, 0x1A1A0500,
        0x0050A4A4, 0xAAA59090, 0x14696914, 0x69691400, 0xA08585A0, 0xAA821414, 0x50A4A450, 0x6A5A0200, 0xA9A58000, 0x5090A0A8, 0xA8A09050, 0x24242424,
        0x00AA5500, 0x24924924, 0x24499224, 0x50A50A50, 0x500AA550, 0xAAAA4444, 0x66660000, 0xA5A0A5A0, 0x50A050A0, 0x69286928, 0x44AAAA44, 0x66666600,
        0xAA444444, 0x54A854A8, 0x95809580, 0x96969600, 0xA85454A8, 0x80959580, 0xAA141414, 0x96960000, 0xAAAA1414, 0xA05050A0, 0xA0A5A5A0, 0x96000000,
        0x40804080, 0xA9A8A9A8, 0xAAAAAA44, 0x2A4A5254,
    ];
    /// <summary>The texel of the second and third part whose index has one bit less.</summary>
    private static readonly byte[] Anchor2 =
    [
        15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 2, 8, 2, 2, 8, 8, 15, 2, 8, 2, 2, 8, 8, 2, 2,
        15, 15, 6, 8, 2, 8, 15, 15, 2, 8, 2, 2, 2, 15, 15, 6, 6, 2, 6, 8, 15, 15, 2, 2, 15, 15, 15, 15, 15, 2, 2, 15,
    ];
    private static readonly byte[] Anchor3Second =
    [
        3, 3, 15, 15, 8, 3, 15, 15, 8, 8, 6, 6, 6, 5, 3, 3, 3, 3, 8, 15, 3, 3, 6, 10, 5, 8, 8, 6, 8, 5, 15, 15,
        8, 15, 3, 5, 6, 10, 8, 15, 15, 3, 15, 5, 15, 15, 15, 15, 3, 15, 5, 5, 5, 8, 5, 10, 5, 10, 8, 13, 15, 12, 3, 3,
    ];
    private static readonly byte[] Anchor3Third =
    [
        15, 8, 8, 3, 15, 15, 3, 8, 15, 15, 15, 15, 15, 15, 15, 8, 15, 8, 15, 3, 15, 8, 15, 8, 3, 15, 6, 10, 15, 15, 10, 8,
        15, 3, 15, 10, 10, 8, 9, 10, 6, 15, 8, 15, 3, 6, 6, 8, 15, 3, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 3, 15, 15, 8,
    ];

    /// <summary>Convert whole blocks where they lie. <paramref name="opaque"/>: every texel gets full alpha.</summary>
    public static void Convert(Span<byte> blocks, bool opaque)
    {
        Span<byte> texels = stackalloc byte[64];
        for (int at = 0; at + 16 <= blocks.Length; at += 16)
        {
            var block = blocks.Slice(at, 16);
            Decode(block, texels);
            Encode(texels, block, opaque);
        }
    }

    /// <summary>Give blocks that are BC3 already full alpha.</summary>
    public static void MakeOpaque(Span<byte> blocks)
    {
        for (int at = 0; at + 16 <= blocks.Length; at += 16) FullAlpha(blocks.Slice(at, 8));
    }

    private static void FullAlpha(Span<byte> alpha) { alpha.Clear(); alpha[0] = alpha[1] = 255; }

    /// <summary>One BC7 block as 16 RGBA texels. A block with a reserved mode is black without alpha, as the format says.</summary>
    public static void Decode(ReadOnlySpan<byte> block, Span<byte> texels)
    {
        var bits = new UInt128(BinaryPrimitives.ReadUInt64LittleEndian(block[8..]), BinaryPrimitives.ReadUInt64LittleEndian(block));
        int Take(int count) { int value = (int)(uint)(bits & ((1u << count) - 1)); bits >>= count; return value; }
        int kind = System.Numerics.BitOperations.TrailingZeroCount(block[0] | 0x100);
        if (kind == 8) { texels[..64].Clear(); return; }
        var mode = Modes[kind];
        Take(kind + 1);
        int partition = Take(mode.PartitionBits), rotation = Take(mode.RotationBits), select = Take(mode.SelectBits), ends = mode.Subsets * 2;
        Span<int> end = stackalloc int[24];
        for (int channel = 0; channel < 4; channel++)
            for (int i = 0; i < ends; i++)
                end[i * 4 + channel] = channel < 3 ? Take(mode.Colour) : mode.Alpha > 0 ? Take(mode.Alpha) : 255;
        int colourBits = mode.Colour, alphaBits = mode.Alpha;
        if (mode.EndBits + mode.SharedBits > 0)
        {
            int shared = 0;
            for (int i = 0; i < ends; i++)
            {
                if (mode.EndBits > 0 || i % 2 == 0) shared = Take(1);
                for (int channel = 0; channel < (alphaBits > 0 ? 4 : 3); channel++) end[i * 4 + channel] = end[i * 4 + channel] << 1 | shared;
            }
            colourBits++;
            if (alphaBits > 0) alphaBits++;
        }
        for (int i = 0; i < ends * 4; i++)
        {
            int width = i % 4 < 3 ? colourBits : alphaBits;
            if (width > 0) end[i] = end[i] << 8 - width | end[i] >> 2 * width - 8;
        }
        int Part(int texel) => mode.Subsets switch { 2 => Two[partition] >> texel & 1, 3 => (int)(Three[partition] >> 2 * texel & 3), _ => 0 };
        bool Short(int texel) => texel == 0 || mode.Subsets == 2 && texel == Anchor2[partition]
            || mode.Subsets == 3 && (texel == Anchor3Second[partition] || texel == Anchor3Third[partition]);
        Span<byte> first = stackalloc byte[16], second = stackalloc byte[16];
        for (int i = 0; i < 16; i++) first[i] = Weights[mode.Index][Take(mode.Index - (Short(i) ? 1 : 0))];
        if (mode.Second > 0) for (int i = 0; i < 16; i++) second[i] = Weights[mode.Second][Take(mode.Second - (i == 0 ? 1 : 0))];
        for (int i = 0; i < 16; i++)
        {
            int from = Part(i) * 8, colour = first[i], alpha = mode.Second > 0 ? second[i] : first[i];
            if (select == 1) (colour, alpha) = (alpha, colour);
            for (int channel = 0; channel < 4; channel++)
            {
                int weight = channel < 3 ? colour : alpha;
                texels[i * 4 + channel] = (byte)((64 - weight) * end[from + channel] + weight * end[from + 4 + channel] + 32 >> 6);
            }
            if (rotation > 0) (texels[i * 4 + 3], texels[i * 4 + rotation - 1]) = (texels[i * 4 + rotation - 1], texels[i * 4 + 3]);
        }
    }

    private static void Encode(ReadOnlySpan<byte> texels, Span<byte> block, bool opaque)
    {
        if (opaque) FullAlpha(block[..8]);
        else EncodeAlpha(texels, block[..8]);
        EncodeColour(texels, block[8..]);
    }

    private static void EncodeAlpha(ReadOnlySpan<byte> texels, Span<byte> block)
    {
        int low = 255, high = 0;
        for (int i = 3; i < 64; i += 4) { low = Math.Min(low, texels[i]); high = Math.Max(high, texels[i]); }
        ulong bits = 0;
        if (high > low)
            for (int i = 0; i < 16; i++)
            {
                int step = ((texels[i * 4 + 3] - low) * 14 + (high - low)) / (2 * (high - low));   // 0 = low .. 7 = high
                bits |= (ulong)(step switch { 7 => 0, 0 => 1, _ => 8 - step }) << 3 * i;
            }
        BinaryPrimitives.WriteUInt64LittleEndian(block, bits << 16 | (uint)(low << 8) | (uint)high);
    }

    private static void EncodeColour(ReadOnlySpan<byte> texels, Span<byte> block)
    {
        // The line through the colours along which they differ most.
        Span<float> mean = stackalloc float[3], axis = stackalloc float[3], c = stackalloc float[6];
        for (int i = 0; i < 16; i++) for (int k = 0; k < 3; k++) mean[k] += texels[i * 4 + k] / 16f;
        for (int i = 0; i < 16; i++)
        {
            float r = texels[i * 4] - mean[0], g = texels[i * 4 + 1] - mean[1], b = texels[i * 4 + 2] - mean[2];
            c[0] += r * r; c[1] += r * g; c[2] += r * b; c[3] += g * g; c[4] += g * b; c[5] += b * b;
        }
        axis[0] = c[0] + c[1] + c[2] + 1e-3f; axis[1] = c[1] + c[3] + c[4] + 1e-3f; axis[2] = c[2] + c[4] + c[5] + 1e-3f;
        for (int pass = 0; pass < 4; pass++)
        {
            float x = c[0] * axis[0] + c[1] * axis[1] + c[2] * axis[2], y = c[1] * axis[0] + c[3] * axis[1] + c[4] * axis[2], z = c[2] * axis[0] + c[4] * axis[1] + c[5] * axis[2];
            float size = MathF.Max(MathF.Abs(x), MathF.Max(MathF.Abs(y), MathF.Abs(z)));
            if (size < 1e-6f) break;
            (axis[0], axis[1], axis[2]) = (x / size, y / size, z / size);
        }
        float least = float.MaxValue, most = float.MinValue, square = axis[0] * axis[0] + axis[1] * axis[1] + axis[2] * axis[2];
        for (int i = 0; i < 16; i++)
        {
            float along = ((texels[i * 4] - mean[0]) * axis[0] + (texels[i * 4 + 1] - mean[1]) * axis[1] + (texels[i * 4 + 2] - mean[2]) * axis[2]) / MathF.Max(square, 1e-9f);
            least = MathF.Min(least, along); most = MathF.Max(most, along);
        }
        Span<float> one = stackalloc float[3], two = stackalloc float[3];
        for (int k = 0; k < 3; k++) (one[k], two[k]) = (mean[k] + axis[k] * most, mean[k] + axis[k] * least);
        uint best = uint.MaxValue;
        // Once as found, then with the ends that fit the chosen steps best.
        for (int pass = 0; pass < 3; pass++)
        {
            ushort a = Pack(one), b = Pack(two);
            if (a < b) (a, b) = (b, a);
            uint error = Steps(texels, a, b, out uint steps);
            if (error < best)
            {
                best = error;
                BinaryPrimitives.WriteUInt16LittleEndian(block, a); BinaryPrimitives.WriteUInt16LittleEndian(block[2..], b); BinaryPrimitives.WriteUInt32LittleEndian(block[4..], steps);
            }
            if (error == 0 || a == b || !Refit(texels, steps, one, two)) break;
        }
    }

    private static ushort Pack(ReadOnlySpan<float> colour)
        => (ushort)((int)Math.Clamp(colour[0] * 31 / 255 + 0.5f, 0, 31) << 11 | (int)Math.Clamp(colour[1] * 63 / 255 + 0.5f, 0, 63) << 5 | (int)Math.Clamp(colour[2] * 31 / 255 + 0.5f, 0, 31));

    private static uint Steps(ReadOnlySpan<byte> texels, ushort a, ushort b, out uint steps)
    {
        Span<int> line = stackalloc int[12];
        for (int end = 0; end < 2; end++)
        {
            int packed = end == 0 ? a : b, r = packed >> 11, g = packed >> 5 & 63, blue = packed & 31;
            (line[end * 3], line[end * 3 + 1], line[end * 3 + 2]) = (r << 3 | r >> 2, g << 2 | g >> 4, blue << 3 | blue >> 2);
        }
        for (int k = 0; k < 3; k++) (line[6 + k], line[9 + k]) = ((2 * line[k] + line[3 + k]) / 3, (line[k] + 2 * line[3 + k]) / 3);
        uint total = 0;
        steps = 0;
        for (int i = 0; i < 16; i++)
        {
            int least = int.MaxValue, at = 0;
            for (int step = 0; step < 4; step++)
            {
                int r = texels[i * 4] - line[step * 3], g = texels[i * 4 + 1] - line[step * 3 + 1], blue = texels[i * 4 + 2] - line[step * 3 + 2], off = r * r + g * g + blue * blue;
                if (off < least) (least, at) = (off, step);
            }
            total += (uint)least;
            steps |= (uint)at << 2 * i;
        }
        return total;
    }

    /// <summary>Least squares: the two ends for which the steps already chosen come closest to the texels.</summary>
    private static bool Refit(ReadOnlySpan<byte> texels, uint steps, Span<float> one, Span<float> two)
    {
        ReadOnlySpan<float> share = [1f, 0f, 2f / 3, 1f / 3];
        float aa = 0, ab = 0, bb = 0;
        Span<float> x = stackalloc float[3], y = stackalloc float[3];
        for (int i = 0; i < 16; i++)
        {
            float a = share[(int)(steps >> 2 * i & 3)], b = 1 - a;
            aa += a * a; ab += a * b; bb += b * b;
            for (int k = 0; k < 3; k++) { x[k] += a * texels[i * 4 + k]; y[k] += b * texels[i * 4 + k]; }
        }
        float size = aa * bb - ab * ab;
        if (size < 1e-4f) return false;
        for (int k = 0; k < 3; k++) (one[k], two[k]) = ((x[k] * bb - y[k] * ab) / size, (y[k] * aa - x[k] * ab) / size);
        return true;
    }
}
