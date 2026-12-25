using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Allegiance.ClientCore.MonoGame.Assets;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>FA1 — one picture in memory: rows from the top, red, green, blue, alpha, premultiplied.</summary>
public sealed record FactionPicture(int Width, int Height, byte[] Rgba);

/// <summary>FA1 — reads the player's faction pictures and prepares them for looks A and B. No graphics device: all of it runs beside
/// the game. Every lobby picture is the same metal wall (<see cref="FactionArt.DefaultPicture"/>) with a darker emblem on it, so
/// the wall divided out of the picture leaves the emblem alone. Nothing is drawn that is not in the player's files.</summary>
public static partial class FactionArtPictures
{
    /// <summary>How much finer the prepared emblem is than its 423 x 305 file.</summary>
    public const int Fine = 4;

    /// <summary>The empty border around the emblem's glow, in the file's pixels.</summary>
    public const int GlowBorder = 72;

    [GeneratedRegex("ImportImageFromFile\\s*\\(\\s*\"([^\"]+)\"")]
    private static partial Regex Import();

    /// <summary>A picture by its native name, or null when the player has none (native's <c>LoadImage</c> gives none either,
    /// <c>engine/modeler.cpp:2463-2510</c>). Throws for a file it cannot read.</summary>
    public static FactionPicture? Load(IAssetSource assets, string name)
    {
        string file = name + ".mdl";
        if (!assets.Exists(file)) return null;
        byte[] data = AssetSources.ReadAllBytes(assets, file);
        if (data.Length >= 4 && BinaryPrimitives.ReadUInt32LittleEndian(data) == MdlTextureDecoder.MdlMagic)
        {
            var decoded = MdlTextureDecoder.Decode(data, flipVertical: false);
            return new(decoded.Width, decoded.Height, decoded.Rgba);
        }
        var match = Import().Match(Encoding.UTF8.GetString(data));
        if (!match.Success) throw new InvalidDataException("no picture in " + file);
        return assets.Exists(match.Groups[1].Value) ? ReadPng(AssetSources.ReadAllBytes(assets, match.Groups[1].Value)) : null;
    }

    /// <summary>The plain PNG files of the artwork: 8 bits, red green blue with or without alpha, not interlaced. The game's own reader
    /// needs the graphics device and so the game's thread.</summary>
    public static FactionPicture ReadPng(byte[] file)
    {
        if (file.Length < 33 || BinaryPrimitives.ReadUInt64BigEndian(file) != 0x89504E470D0A1A0A) throw new InvalidDataException("not a PNG");
        int width = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(16)), height = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(20));
        int bytes = (file[24], file[25], file[28]) switch { (8, 2, 0) => 3, (8, 6, 0) => 4, _ => throw new InvalidDataException("unsupported kind of PNG") };
        if (width is < 1 or > 4096 || height is < 1 or > 4096) throw new InvalidDataException("PNG size");
        using var packed = new MemoryStream();
        for (int at = 8; at + 12 <= file.Length;)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(at));
            if (length < 0 || length > file.Length - at - 12) throw new InvalidDataException("PNG is cut off");
            if (file.AsSpan(at + 4, 4).SequenceEqual("IDAT"u8)) packed.Write(file, at + 8, length);
            at += length + 12;
        }
        packed.Position = 0;
        int stride = width * bytes;
        var lines = new byte[(stride + 1) * height];
        using (var plain = new ZLibStream(packed, CompressionMode.Decompress)) plain.ReadExactly(lines);
        var rgba = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            int row = y * (stride + 1) + 1, up = row - stride - 1;
            byte filter = lines[row - 1];
            for (int i = 0; i < stride; i++)
            {
                int a = i >= bytes ? lines[row + i - bytes] : 0, b = y > 0 ? lines[up + i] : 0, c = i >= bytes && y > 0 ? lines[up + i - bytes] : 0;
                lines[row + i] += (byte)(filter switch { 0 => 0, 1 => a, 2 => b, 3 => (a + b) / 2, 4 => Paeth(a, b, c), _ => throw new InvalidDataException("PNG filter") });
            }
            for (int x = 0; x < width; x++)
            {
                int from = row + x * bytes, to = (y * width + x) * 4, alpha = bytes == 4 ? lines[from + 3] : 255;
                for (int k = 0; k < 3; k++) rgba[to + k] = (byte)(lines[from + k] * alpha / 255);
                rgba[to + 3] = (byte)alpha;
            }
        }
        return new(width, height, rgba);
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    private static float[] Brightness(FactionPicture picture)
    {
        var light = new float[picture.Width * picture.Height];
        for (int i = 0; i < light.Length; i++)
            light[i] = 0.299f * picture.Rgba[i * 4] + 0.587f * picture.Rgba[i * 4 + 1] + 0.114f * picture.Rgba[i * 4 + 2];
        return light;
    }

    /// <summary>How strongly the emblem darkens the wall at every pixel, 0 to 1. The older pictures are 335 lines high, the wall 305: the
    /// same wall, cut off, so its last line stands in for the few lines the names reach into; below them is no emblem.</summary>
    public static float[] Emblem(FactionPicture picture, FactionPicture wall)
    {
        var a = Brightness(picture); var b = Brightness(wall);
        var emblem = new float[a.Length];
        var line = new float[picture.Width];
        for (int y = 0; y < Math.Min(picture.Height, wall.Height + 11); y++)
        {
            for (int x = 0; x < picture.Width; x++)
            {
                float behind = b[Math.Min(y, wall.Height - 1) * wall.Width + Math.Min(x, wall.Width - 1)], front = a[y * picture.Width + x];
                // In the wall's darkest corner a step of one is a large part of the light, but not an emblem.
                emblem[y * picture.Width + x] = Math.Clamp(1f - (front + 2f) / (behind + 2f), 0f, 1f) * Math.Clamp((behind - front) / 12f, 0f, 1f);
            }
            // What darkens a whole line of the wall is not the emblem either: the lower half of the Mars picture is 0.22 darker.
            var row = emblem.AsSpan(y * picture.Width, picture.Width);
            row.CopyTo(line); Array.Sort(line);
            float all = line[line.Length / 6];
            if (all > 0.04f) foreach (ref float value in row) value = Math.Max(0f, (value - all) / (1f - all));
        }
        return emblem;
    }

    private static float Smooth(float from, float to, float x)
    {
        float t = Math.Clamp((x - from) / (to - from), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>From what darkening on a pixel belongs to the emblem. Most emblems darken the wall by 0.4, the palest (Valkyrie) by less
    /// than 0.2, so the strongest tenth of the picture sets it, up to a limit for pictures with a dark emblem and a pale name.</summary>
    public static float Threshold(float[] emblem)
    {
        Span<int> counts = stackalloc int[256];
        int all = 0;
        foreach (float value in emblem) if (value > 0.06f) { counts[(int)(value * 255f)]++; all++; }
        int left = all / 10, at = 255;
        while (at > 0 && (left -= counts[at]) > 0) at--;
        return Math.Clamp(at / 255f * 0.45f, 0.06f, 0.18f);
    }

    /// <summary>Cubic enlargement: soft without any ring (B-spline) for the wall, or sharp (Catmull-Rom) for thin lines.</summary>
    public static float[] Enlarge(float[] from, int width, int height, int times, bool sharp = false)
    {
        int w = width * times, h = height * times;
        Span<float> weight = stackalloc float[4 * times];
        for (int i = 0; i < times; i++)
        {
            float t = (i + 0.5f) / times - 0.5f; if (t < 0f) t += 1f;
            float u = 1f - t;
            if (sharp)
            {
                weight[i * 4] = -0.5f * t * u * u; weight[i * 4 + 1] = 1f + t * t * (1.5f * t - 2.5f);
                weight[i * 4 + 2] = 1f + u * u * (1.5f * u - 2.5f); weight[i * 4 + 3] = -0.5f * u * t * t;
                continue;
            }
            weight[i * 4] = u * u * u / 6f; weight[i * 4 + 1] = (3f * t * t * t - 6f * t * t + 4f) / 6f;
            weight[i * 4 + 2] = (3f * u * u * u - 6f * u * u + 4f) / 6f; weight[i * 4 + 3] = t * t * t / 6f;
        }
        int First(int i) => (int)MathF.Floor((i + 0.5f) / times - 0.5f) - 1;
        var wide = new float[w * height];
        for (int x = 0; x < w; x++)
        {
            int first = First(x), k = x % times * 4;
            int x0 = Math.Clamp(first, 0, width - 1), x1 = Math.Clamp(first + 1, 0, width - 1), x2 = Math.Clamp(first + 2, 0, width - 1), x3 = Math.Clamp(first + 3, 0, width - 1);
            float w0 = weight[k], w1 = weight[k + 1], w2 = weight[k + 2], w3 = weight[k + 3];
            for (int y = 0; y < height; y++)
                wide[y * w + x] = from[y * width + x0] * w0 + from[y * width + x1] * w1 + from[y * width + x2] * w2 + from[y * width + x3] * w3;
        }
        var large = new float[w * h];
        for (int y = 0; y < h; y++)
        {
            int first = First(y), k = y % times * 4;
            int y0 = Math.Clamp(first, 0, height - 1) * w, y1 = Math.Clamp(first + 1, 0, height - 1) * w, y2 = Math.Clamp(first + 2, 0, height - 1) * w, y3 = Math.Clamp(first + 3, 0, height - 1) * w;
            float w0 = weight[k], w1 = weight[k + 1], w2 = weight[k + 2], w3 = weight[k + 3];
            for (int x = 0; x < w; x++)
                large[y * w + x] = wide[y0 + x] * w0 + wide[y1 + x] * w1 + wide[y2 + x] * w2 + wide[y3 + x] * w3;
        }
        return large;
    }

    private static byte Dithered(float value, Random grain, float amount)
        => (byte)Math.Clamp(value + (grain.NextSingle() - 0.5f) * amount + 0.5f, 0f, 255f);

    private static FactionPicture White(float[] alpha, int width, int height, float grainAmount)
    {
        var rgba = new byte[alpha.Length * 4];
        var grain = new Random(1);
        for (int i = 0; i < alpha.Length; i++)
        {
            if (alpha[i] <= 0.002f) continue;
            byte a = Dithered(alpha[i] * 255f, grain, alpha[i] < 0.995f ? grainAmount : 0f);
            rgba[i * 4] = rgba[i * 4 + 1] = rgba[i * 4 + 2] = rgba[i * 4 + 3] = a;
        }
        return new(width, height, rgba);
    }

    /// <summary>The emblem as white light with clean edges, <see cref="Fine"/> times as fine as the file.</summary>
    public static FactionPicture EmblemPicture(float[] emblem, int width, int height)
    {
        float from = Threshold(emblem), to = from * 1.33f;
        var large = Enlarge(emblem, width, height, Fine, sharp: true);
        for (int i = 0; i < large.Length; i++) large[i] = Smooth(from, to, large[i]) * (0.72f + 0.28f * Math.Clamp((large[i] - to) / (3f * from), 0f, 1f));
        return White(large, width * Fine, height * Fine, 0f);
    }

    /// <summary>The same emblem as a soft glow, with <see cref="GlowBorder"/> around it.</summary>
    public static FactionPicture GlowPicture(float[] emblem, int width, int height)
    {
        int w = width + 2 * GlowBorder, h = height + 2 * GlowBorder;
        float from = Threshold(emblem);
        var glow = new float[w * h]; var other = new float[w * h];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++) glow[(y + GlowBorder) * w + x + GlowBorder] = Smooth(from, from * 1.47f, emblem[y * width + x]);
        const int radius = 11;   // three passes: a soft bell of about twice this width
        for (int pass = 0; pass < 3; pass++) { Blur(glow, other, w, h, 1, w, radius); Blur(other, glow, h, w, w, 1, radius); }
        return White(glow, w, h, 1f);
    }

    /// <summary>One running mean along lines of <paramref name="length"/> pixels that lie <paramref name="step"/> apart.</summary>
    private static void Blur(float[] from, float[] to, int length, int lines, int step, int next, int radius)
    {
        for (int line = 0; line < lines; line++)
        {
            int start = line * next; float sum = 0f;
            for (int i = 0; i < radius; i++) sum += from[start + i * step];
            for (int i = 0; i < length; i++)
            {
                if (i + radius < length) sum += from[start + (i + radius) * step];
                if (i - radius - 1 >= 0) sum -= from[start + (i - radius - 1) * step];
                to[start + i * step] = MathF.Max(0f, sum / (2 * radius + 1));
            }
        }
    }

    /// <summary>The wall in grey, twice as fine, with a fine grain: drawn dim, the grain hides the steps of 8-bit colour.</summary>
    public static FactionPicture WallPicture(FactionPicture wall)
    {
        const int times = 2;
        var large = Enlarge(Brightness(wall), wall.Width, wall.Height, times);
        var rgba = new byte[large.Length * 4];
        var grain = new Random(1);
        for (int i = 0; i < large.Length; i++)
        {
            // A steeper curve: drawn dim, the ribs and rivets would vanish otherwise.
            byte v = Dithered(255f * MathF.Pow(MathF.Min(large[i] / 178f, 1f), 1.8f), grain, 12f);
            rgba[i * 4] = rgba[i * 4 + 1] = rgba[i * 4 + 2] = v; rgba[i * 4 + 3] = 255;
        }
        return new(wall.Width * times, wall.Height * times, rgba);
    }

    /// <summary>The next smaller level of a picture for the graphics card, by the mean of four pixels.</summary>
    public static FactionPicture Half(FactionPicture picture)
    {
        int w = Math.Max(1, picture.Width / 2), h = Math.Max(1, picture.Height / 2);
        var rgba = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int a = (Math.Min(2 * y, picture.Height - 1) * picture.Width + Math.Min(2 * x, picture.Width - 1)) * 4;
                int right = 2 * x + 1 < picture.Width ? 4 : 0, down = 2 * y + 1 < picture.Height ? picture.Width * 4 : 0;
                for (int k = 0; k < 4; k++)
                    rgba[(y * w + x) * 4 + k] = (byte)((picture.Rgba[a + k] + picture.Rgba[a + right + k] + picture.Rgba[a + down + k] + picture.Rgba[a + right + down + k] + 2) / 4);
            }
        return new(w, h, rgba);
    }
}
