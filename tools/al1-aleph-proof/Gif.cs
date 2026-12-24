using Microsoft.Xna.Framework;

// AL1 — an animated GIF from a list of frames: one palette for the whole clip (median cut), a light ordered dither, and only
// what changed since the last frame. Written here because no video encoder is installed on the build machine.
static class Gif
{
    public static void Write(string path, int w, int h, List<Color[]> frames, int hundredths)
    {
        var palette = Palette(frames);
        var near = new byte[32768];
        for (int i = 0; i < near.Length; i++) near[i] = Nearest(palette, (i >> 10) * 8 + 4, (i >> 5 & 31) * 8 + 4, (i & 31) * 8 + 4);
        using var o = new BinaryWriter(File.Create(path));
        o.Write("GIF89a"u8); o.Write((ushort)w); o.Write((ushort)h); o.Write((byte)0xF7); o.Write((byte)0); o.Write((byte)0);
        for (int i = 0; i < 256; i++) { var c = i < palette.Count ? palette[i] : Color.Black; o.Write(c.R); o.Write(c.G); o.Write(c.B); }
        o.Write((byte)0x21); o.Write((byte)0xFF); o.Write((byte)11); o.Write("NETSCAPE2.0"u8);
        o.Write((byte)3); o.Write((byte)1); o.Write((ushort)0); o.Write((byte)0);
        int[] bayer = [0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5];
        Color[]? shown = null;   // what the viewer sees so far, before the palette
        foreach (var frame in frames)
        {
            var pixels = new byte[w * h];
            var now = shown is null ? new Color[w * h] : shown;
            for (int i = 0; i < pixels.Length; i++)
            {
                var c = frame[i];
                if (shown is not null && Math.Abs(c.R - now[i].R) + Math.Abs(c.G - now[i].G) + Math.Abs(c.B - now[i].B) < 14) { pixels[i] = 255; continue; }
                now[i] = c;
                int d = (bayer[(i / w & 3) * 4 + (i % w & 3)] - 8) / 2;
                int Q(int v) => Math.Clamp(v + d, 0, 255) >> 3;
                pixels[i] = near[Q(c.R) << 10 | Q(c.G) << 5 | Q(c.B)];
            }
            shown = now;
            o.Write((byte)0x21); o.Write((byte)0xF9); o.Write((byte)4); o.Write((byte)0x05); o.Write((ushort)hundredths); o.Write((byte)255); o.Write((byte)0);
            o.Write((byte)0x2C); o.Write((ushort)0); o.Write((ushort)0); o.Write((ushort)w); o.Write((ushort)h); o.Write((byte)0);
            Lzw(o, pixels);
        }
        o.Write((byte)0x3B);
    }

    private static byte Nearest(List<Color> p, int r, int g, int b)
    {
        int best = 0, distance = int.MaxValue;
        for (int i = 0; i < p.Count; i++)
        {
            int x = p[i].R - r, y = p[i].G - g, z = p[i].B - b, d = 3 * x * x + 4 * y * y + 2 * z * z;
            if (d < distance) { distance = d; best = i; }
        }
        return (byte)best;
    }

    private static List<Color> Palette(List<Color[]> frames)
    {
        var sample = new List<Color>();
        for (int f = 0; f < frames.Count; f += 4) for (int i = f % 7; i < frames[f].Length; i += 7)
            if (frames[f][i].R + frames[f][i].G + frames[f][i].B > 12 || i % 49 == 0) sample.Add(frames[f][i]);
        var boxes = new List<List<Color>> { sample };
        static (int Range, int Axis) Widest(List<Color> b)
        {
            int[] lo = [255, 255, 255], hi = [0, 0, 0];
            foreach (var c in b) { int[] v = [c.R, c.G, c.B]; for (int a = 0; a < 3; a++) { lo[a] = Math.Min(lo[a], v[a]); hi[a] = Math.Max(hi[a], v[a]); } }
            int axis = 0; for (int a = 1; a < 3; a++) if (hi[a] - lo[a] > hi[axis] - lo[axis]) axis = a;
            return (hi[axis] - lo[axis], axis);
        }
        var widths = new List<(int Range, int Axis)> { Widest(sample) };
        while (boxes.Count < 255)
        {
            int pick = 0; double most = -1;
            for (int i = 0; i < boxes.Count; i++) { double s = widths[i].Range * Math.Sqrt(boxes[i].Count); if (boxes[i].Count > 1 && s > most) { most = s; pick = i; } }
            if (most <= 0) break;
            int axis = widths[pick].Axis; var box = boxes[pick];
            box.Sort((a, b) => axis == 0 ? a.R - b.R : axis == 1 ? a.G - b.G : a.B - b.B);
            var upper = box.GetRange(box.Count / 2, box.Count - box.Count / 2); box = box.GetRange(0, box.Count / 2);
            boxes[pick] = box; widths[pick] = Widest(box); boxes.Add(upper); widths.Add(Widest(upper));
        }
        return [.. boxes.Select(b => new Color((int)b.Average(c => c.R), (int)b.Average(c => c.G), (int)b.Average(c => c.B)))];
    }

    private static void Lzw(BinaryWriter o, byte[] pixels)
    {
        o.Write((byte)8);
        var block = new byte[255]; int used = 0, bits = 0, held = 0, size = 9, next = 258;
        var table = new Dictionary<int, int>();
        void Byte(byte b) { block[used++] = b; if (used == 255) { o.Write((byte)255); o.Write(block, 0, 255); used = 0; } }
        void Code(int c) { held |= c << bits; bits += size; while (bits >= 8) { Byte((byte)held); held >>= 8; bits -= 8; } }
        Code(256);
        int prefix = pixels[0];
        for (int i = 1; i < pixels.Length; i++)
        {
            int key = prefix << 8 | pixels[i];
            if (table.TryGetValue(key, out int code)) { prefix = code; continue; }
            Code(prefix);
            if (next < 4096) { table[key] = next; if (next == 1 << size && size < 12) size++; next++; }
            else { Code(256); table.Clear(); size = 9; next = 258; }
            prefix = pixels[i];
        }
        Code(prefix); Code(257);
        if (bits > 0) Byte((byte)held);
        if (used > 0) { o.Write((byte)used); o.Write(block, 0, used); }
        o.Write((byte)0);
    }
}
