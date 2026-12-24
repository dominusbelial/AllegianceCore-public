using System.Buffers.Binary;
using System.Globalization;

/// <summary>Loudness after ITU-R BS.1770 (K weighting, gated for the whole), sample peak, and the level of three bands.</summary>
internal sealed class Analyze
{
    public static int Run(string[] files)
    {
        foreach (string file in files)
        {
            var (samples, rate) = ReadWav(file);
            Console.WriteLine(Path.GetFileName(file));
            Console.WriteLine("  sec   LUFS   peak   <120  120-2k   >2k   onsets/s");
            int seconds = samples.Length / 2 / rate;
            var meter = new Meter(rate);
            for (int s = 0; s < seconds; s++)
                Console.WriteLine($"  {s,3} {meter.Second(samples.AsSpan(s * rate * 2, rate * 2))}");
            Console.WriteLine($"  all {Whole(samples, rate)}");
        }
        return 0;
    }

    public static string Whole(float[] samples, int rate) => new Meter(rate).Whole(samples);

    public static (float[] Samples, int Rate) ReadWav(string path)
    {
        byte[] b = File.ReadAllBytes(path);
        int at = 12, rate = 48000, bits = 16, channels = 2, format = 1;
        while (at + 8 <= b.Length)
        {
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(at + 4));
            string id = System.Text.Encoding.ASCII.GetString(b, at, 4);
            if (id == "fmt ")
            {
                format = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(at + 8));
                channels = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(at + 10));
                rate = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(at + 12));
                bits = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(at + 22));
            }
            if (id == "data")
            {
                // An unfinished file has no size yet.
                int length = (int)Math.Min(size == 0 ? uint.MaxValue : size, (uint)(b.Length - at - 8));
                if (channels != 2) throw new InvalidDataException("stereo only");
                var samples = new float[length / (bits / 8)];
                for (int i = 0; i < samples.Length; i++)
                    samples[i] = bits == 32 ? BinaryPrimitives.ReadSingleLittleEndian(b.AsSpan(at + 8 + i * 4))
                        : BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(at + 8 + i * 2)) / 32768f;
                _ = format;
                return (samples, rate);
            }
            at += 8 + (int)size + (int)(size & 1);
        }
        throw new InvalidDataException("no data");
    }

    public static void WriteWav(string path, ReadOnlySpan<float> samples, int rate)
    {
        using var file = new BinaryWriter(File.Create(path));
        file.Write("RIFF"u8); file.Write(36 + samples.Length * 4); file.Write("WAVEfmt "u8); file.Write(16);
        file.Write((short)3); file.Write((short)2); file.Write(rate); file.Write(rate * 8); file.Write((short)8); file.Write((short)32);
        file.Write("data"u8); file.Write(samples.Length * 4);
        foreach (float v in samples) file.Write(v);
    }

    internal sealed class Biquad(double b0, double b1, double b2, double a1, double a2)
    {
        private double _x1, _x2, _y1, _y2;
        public double Next(double x)
        {
            double y = b0 * x + b1 * _x1 + b2 * _x2 - a1 * _y1 - a2 * _y2;
            (_x2, _x1, _y2, _y1) = (_x1, x, _y1, y);
            return y;
        }
        public static Biquad HighShelf(double rate)   // BS.1770 stage 1, for any rate
        {
            double f0 = 1681.974450955533, g = 3.999843853973347, q = 0.7071752369554196;
            double k = Math.Tan(Math.PI * f0 / rate), vh = Math.Pow(10, g / 20), vb = Math.Pow(vh, 0.4996667741545416), a0 = 1 + k / q + k * k;
            return new((vh + vb * k / q + k * k) / a0, 2 * (k * k - vh) / a0, (vh - vb * k / q + k * k) / a0, 2 * (k * k - 1) / a0, (1 - k / q + k * k) / a0);
        }
        public static Biquad HighPassK(double rate)   // BS.1770 stage 2
        {
            double f0 = 38.13547087602444, q = 0.5003270373238773, k = Math.Tan(Math.PI * f0 / rate), a0 = 1 + k / q + k * k;
            return new(1, -2, 1, 2 * (k * k - 1) / a0, (1 - k / q + k * k) / a0);
        }
        public static Biquad Pass(double rate, double f, bool high)
        {
            double w = 2 * Math.PI * f / rate, c = Math.Cos(w), alpha = Math.Sin(w) / Math.Sqrt(2), a0 = 1 + alpha;
            double edge = high ? (1 + c) / 2 : (1 - c) / 2;
            return new(edge / a0, (high ? -1 : 1) * 2 * edge / a0, edge / a0, -2 * c / a0, (1 - alpha) / a0);
        }
    }

    internal sealed class Meter(int rate)
    {
        private readonly Biquad[] _shelf = [Biquad.HighShelf(rate), Biquad.HighShelf(rate)], _k = [Biquad.HighPassK(rate), Biquad.HighPassK(rate)];
        private readonly Biquad[][] _low = Chain(rate, 120, false), _lowCut = Chain(rate, 120, true), _mid = Chain(rate, 2000, false), _high = Chain(rate, 2000, true);
        private static Biquad[][] Chain(int rate, double f, bool high) =>
            [[Biquad.Pass(rate, f, high), Biquad.Pass(rate, f, high)], [Biquad.Pass(rate, f, high), Biquad.Pass(rate, f, high)]];
        private static double Run(Biquad[] chain, double x) => chain[1].Next(chain[0].Next(x));

        public static double Db(double power) => 10 * Math.Log10(Math.Max(power, 1e-12));

        public string Second(ReadOnlySpan<float> x)
        {
            double k = 0, low = 0, mid = 0, high = 0, peak = 0;
            int frames = x.Length / 2, hop = rate / 100;
            var steps = new double[frames / hop + 1];
            for (int i = 0; i < x.Length; i++)
            {
                int c = i & 1;
                double v = x[i];
                peak = Math.Max(peak, Math.Abs(v));
                double w = _k[c].Next(_shelf[c].Next(v));
                k += w * w;
                double l = Run(_low[c], v), m = Run(_mid[c], Run(_lowCut[c], v)), h = Run(_high[c], v);
                low += l * l; mid += m * m; high += h * h;
                steps[i / 2 / hop] += m * m + h * h;
            }
            // An onset: 10 ms at least 6 dB above the mean of the 50 ms before it.
            int onsets = 0;
            for (int i = 5; i < frames / hop; i++)
            {
                double before = (steps[i - 1] + steps[i - 2] + steps[i - 3] + steps[i - 4] + steps[i - 5]) / 5;
                if (steps[i] / hop > 1e-7 && steps[i] > 4 * before) onsets++;
            }
            return string.Create(CultureInfo.InvariantCulture,
                $"{-0.691 + Db(k / frames),6:0.0} {20 * Math.Log10(Math.Max(peak, 1e-6)),6:0.0} {Db(low / frames),6:0.0} {Db(mid / frames),6:0.0} {Db(high / frames),6:0.0} {onsets,6}");
        }

        public string Whole(ReadOnlySpan<float> x)
        {
            int block = rate / 10;
            int blocks = x.Length / 2 / block;
            var power = new double[blocks];
            double peak = 0, low = 0, mid = 0, high = 0;
            for (int i = 0; i < blocks * block * 2; i++)
            {
                int c = i & 1; double v = x[i];
                peak = Math.Max(peak, Math.Abs(v));
                double w = _k[c].Next(_shelf[c].Next(v));
                power[i / 2 / block] += w * w / block;
                double l = Run(_low[c], v), m = Run(_mid[c], Run(_lowCut[c], v)), h = Run(_high[c], v);
                low += l * l; mid += m * m; high += h * h;
            }
            var windows = new List<double>();   // 400 ms, 75 % overlap
            for (int i = 3; i < blocks; i++) windows.Add((power[i] + power[i - 1] + power[i - 2] + power[i - 3]) / 4);
            var loud = windows.Where(p => -0.691 + Db(p) > -70).ToList();
            double gate = loud.Count == 0 ? 0 : loud.Average() / 10;
            loud.RemoveAll(p => p < gate);
            double n = blocks * block;
            return string.Create(CultureInfo.InvariantCulture,
                $"{(loud.Count == 0 ? -99 : -0.691 + Db(loud.Average())),6:0.0} {20 * Math.Log10(Math.Max(peak, 1e-6)),6:0.0} {Db(low / n),6:0.0} {Db(mid / n),6:0.0} {Db(high / n),6:0.0}");
        }
    }
}

/// <summary>Turns two captures of one moment into a pair for the ear: 16 bit as a sound card plays them (what is over full
/// scale is cut off there too), and once more with today's mix turned down to the loudness of the new one.</summary>
internal static class Pair
{
    public static int Run(string today, string fresh, string folder, string name)
    {
        var (a, rate) = Analyze.ReadWav(today);
        var (b, _) = Analyze.ReadWav(fresh);
        Directory.CreateDirectory(Path.Combine(folder, "same-loudness"));
        Write(Path.Combine(folder, name + "-1-today.wav"), a, rate, 1);
        Write(Path.Combine(folder, name + "-2-new.wav"), b, rate, 1);
        double Loud(float[] x) => double.Parse(Analyze.Whole(x, rate).Trim().Split(' ')[0], CultureInfo.InvariantCulture);
        float down = (float)Math.Min(1, Math.Pow(10, (Loud(b) - Loud(a)) / 20));
        Write(Path.Combine(folder, "same-loudness", name + "-1-today.wav"), a.Select(v => Math.Clamp(v, -1, 1)).ToArray(), rate, down);
        Write(Path.Combine(folder, "same-loudness", name + "-2-new.wav"), b, rate, 1);
        return 0;
    }

    private static void Write(string path, float[] x, int rate, float gain)
    {
        using var file = new BinaryWriter(File.Create(path));
        file.Write("RIFF"u8); file.Write(36 + x.Length * 2); file.Write("WAVEfmt "u8); file.Write(16);
        file.Write((short)1); file.Write((short)2); file.Write(rate); file.Write(rate * 4); file.Write((short)4); file.Write((short)16);
        file.Write("data"u8); file.Write(x.Length * 2);
        foreach (float v in x) file.Write((short)(Math.Clamp(v * gain, -1, 1) * 32767));
    }
}
