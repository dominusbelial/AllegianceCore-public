// RS-F12 — differential eject-direction probe, C# arm (the oracle side).
//
// Records the bit pattern of every intermediate of the EJECT direction
// computation exactly as the production C# server performs it:
//
//   * Server.cs:1591-1597   RandomDirection() (native zlib/vector.cpp:37-49):
//       float sinPitch = (float)(Rng.NextDouble(...) * 2.0 - 1.0);
//       float cosPitch = MathF.Sqrt(1.0f - sinPitch * sinPitch);
//       float yaw      = (float)(Rng.NextDouble(...) * 2.0 * Math.PI);
//       return new Vector3(MathF.Cos(yaw) * cosPitch, MathF.Sin(yaw) * cosPitch, sinPitch);
//   * Server.Combat.cs:2721-2736 (Server.Combat.cs:2695 call site), the eject
//     blend/normalise:
//       Vector3 dp = vectorLook - p1;
//       float length2 = dp.LengthSquared();
//       if (length2 >= 1.0f) {
//           orientationForward = dp;
//           Vector3 fNew = f + dp * (8.0f / MathF.Sqrt(length2));
//           float l2 = fNew.LengthSquared();
//           if (l2 > 0.01f) f = fNew / MathF.Sqrt(l2);   // Vector3 / float
//       }
//       v -= f * 100.0f;
//
// The arithmetic uses System.Numerics.Vector3 itself (the production type), so
// the operator semantics under test are the runtime's, not a transcription.
//
// Modes:
//   cases <in.txt> <out.bin> [text]      run the pipeline over an input case
//                                        file; binary records are 28 LE u32
//                                        fields per case (see FIELDS below)
//   gen <seed> <count> <out.txt> <mix|tape>
//                                        derive `count` cases from consecutive
//                                        System.Random(seed) NextDouble pairs
//                                        (the real `_rand` draw stream, one
//                                        sample per loot roll / eject draw)
//   sincos <out.txt>                     2^20-input chunk hashes over every f32
//                                        in [0x00000000, 0x40c90fdc] (the
//                                        reachable `yaw` domain: all f32 < 2π,
//                                        plus the first f32 above it, which a
//                                        double draw just below 2π can round to)
//   sincos-dump <chunk> <out.bin>        per-input (sin, cos) u32 pairs of one
//                                        chunk, for listing mismatching inputs
using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Allegiance.Core.Collision;

static class Probe
{
    // The intermediate record, in order. Both arms must agree on this list.
    static readonly string[] Fields =
    {
        "sinPitch", "cosPitch", "yaw", "cosYaw", "sinYaw",
        "fx", "fy", "fz",
        "dpx", "dpy", "dpz", "length2", "scale",
        "fNewx", "fNewy", "fNewz", "l2", "sq", "inv",
        "fpx", "fpy", "fpz",
        "fwdx", "fwdy", "fwdz",
        "vpx", "vpy", "vpz",
    };
    const int FieldCount = 28;

    const uint MaxYawBits = 0x40C90FDC;   // first f32 >= 2π (see header)
    const int ChunkBits = 20;

    static void Main(string[] args)
    {
        if (args.Length == 0)
        {
            Console.Error.WriteLine("usage: rs-trig-probe cases|gen|sincos|sincos-dump ...");
            Environment.Exit(2);
        }
        switch (args[0])
        {
            case "cases":
                Cases(args[1], args[2], args.Length > 3 && args[3] == "text");
                break;
            case "gen":
                Gen(int.Parse(args[1], CultureInfo.InvariantCulture),
                    int.Parse(args[2], CultureInfo.InvariantCulture),
                    args[3], args[4],
                    args.Length > 5 ? int.Parse(args[5], CultureInfo.InvariantCulture) : 0);
                break;
            case "sincos":
                SinCosChunks(args[1]);
                break;
            case "sincos-dump":
                SinCosDump(int.Parse(args[1], CultureInfo.InvariantCulture), args[2]);
                break;
            default:
                Console.Error.WriteLine($"unknown mode {args[0]}");
                Environment.Exit(2);
                break;
        }
    }

    // ── the production pipeline ────────────────────────────────────────────
    // Every bit pattern is captured as soon as it exists; the widths are the
    // production ones (float/double), so a difference anywhere downstream is
    // attributed to the first field that differs.
    static float[] Pipeline(double pitchDraw, double yawDraw, Vector3 p1, Vector3 look,
                            Vector3 velocity, bool noLook)
    {
        var r = new float[FieldCount];
        // Server.cs:1591-1597.
        float sinPitch = (float)(pitchDraw * 2.0 - 1.0);
        float cosPitch = MathF.Sqrt(1.0f - sinPitch * sinPitch);
        float yaw = (float)(yawDraw * 2.0 * Math.PI);
        float cosYaw = MathF.Cos(yaw);
        float sinYaw = MathF.Sin(yaw);
        Vector3 f = new(cosYaw * cosPitch, sinYaw * cosPitch, sinPitch);
        r[0] = sinPitch;
        r[1] = cosPitch;
        r[2] = yaw;
        r[3] = cosYaw;
        r[4] = sinYaw;
        r[5] = f.X; r[6] = f.Y; r[7] = f.Z;

        // Server.Combat.cs:2721-2736.
        Vector3 orientationForward = f;
        Vector3 dp = look - p1;
        float length2 = dp.LengthSquared();
        float scale = 8.0f / MathF.Sqrt(length2);       // unused below length2 < 1
        Vector3 fNew = f + dp * scale;
        float l2 = fNew.LengthSquared();
        float sq = MathF.Sqrt(l2);
        float inv = 1.0f / sq;                          // Vector3 operator / float
        r[8] = dp.X; r[9] = dp.Y; r[10] = dp.Z;
        r[11] = length2;
        r[12] = scale;
        r[13] = fNew.X; r[14] = fNew.Y; r[15] = fNew.Z;
        r[16] = l2;
        r[17] = sq;
        r[18] = inv;
        if (!noLook && length2 >= 1.0f)
        {
            orientationForward = dp;
            if (l2 > 0.01f) f = fNew / sq;
        }
        r[19] = f.X; r[20] = f.Y; r[21] = f.Z;
        r[22] = orientationForward.X; r[23] = orientationForward.Y; r[24] = orientationForward.Z;
        Vector3 v = velocity - f * 100.0f;
        r[25] = v.X; r[26] = v.Y; r[27] = v.Z;
        return r;
    }

    static void Cases(string input, string output, bool text)
    {
        var lines = File.ReadAllLines(input);
        var bits = new uint[(long)lines.Length * FieldCount];
        var txt = text ? new StringBuilder() : null;
        int n = 0;
        foreach (var line in lines)
        {
            if (line.Length == 0 || line[0] == '#') continue;
            var t = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            double pitch = BitConverter.UInt64BitsToDouble(Convert.ToUInt64(t[0], 16));
            double yaw = BitConverter.UInt64BitsToDouble(Convert.ToUInt64(t[1], 16));
            var p1 = new Vector3(F(t[2]), F(t[3]), F(t[4]));
            var look = new Vector3(F(t[5]), F(t[6]), F(t[7]));
            var velocity = new Vector3(F(t[8]), F(t[9]), F(t[10]));
            bool noLook = t[11] == "1";
            var r = Pipeline(pitch, yaw, p1, look, velocity, noLook);
            for (int k = 0; k < FieldCount; k++)
                bits[(long)n * FieldCount + k] = BitConverter.SingleToUInt32Bits(r[k]);
            if (txt is not null)
            {
                txt.Append("case ").Append(n);
                for (int k = 0; k < FieldCount; k++)
                    txt.Append(' ').Append(Fields[k]).Append('=')
                       .Append(BitConverter.SingleToUInt32Bits(r[k]).ToString("x8"));
                txt.Append('\n');
            }
            n++;
        }
        if (txt is not null)
        {
            File.WriteAllText(output, txt.ToString());
            return;
        }
        var bytes = new byte[(long)n * FieldCount * 4];
        Buffer.BlockCopy(bits, 0, bytes, 0, bytes.Length);
        File.WriteAllBytes(output, bytes);
        Console.Out.WriteLine($"cases={n} fields={FieldCount} bytes={bytes.Length}");
    }

    static float F(string hex) => BitConverter.UInt32BitsToSingle(Convert.ToUInt32(hex, 16));

    // ── the RNG-derived case generator ─────────────────────────────────────
    // Geometry table: per-case (p1, look, velocity, noLook). `mix` cycles it;
    // `tape` pins geometry 0, the RS-F10 scale50 eject geometry
    // (p1 = the tape's p1 = (100,0,0), launcher ship 10000 at the origin).
    static readonly (float[] p1, float[] look, float[] v, bool noLook)[] Geoms =
    {
        (new[] { 100f, 0f, 0f }, new[] { 0f, 0f, 0f }, new[] { 0f, 0f, 0f }, false),
        (new[] { 100f, 2f, -2f }, new[] { 0f, 0f, 0f }, new[] { 10f, -5f, 3f }, false),
        (new[] { 0f, 0f, 0f }, new[] { 37.5f, -12.25f, 6.5f }, new[] { 0f, 0f, 0f }, false),
        (new[] { 5f, 5f, 5f }, new[] { 5.5f, 5f, 5f }, new[] { 1f, 2f, 3f }, false),      // length2 < 1
        (new[] { 200f, -50f, 25f }, new[] { -30f, 17f, 4f }, new[] { -20f, 1.5f, 9f }, false),
        (new[] { 1f, 2f, 3f }, new[] { 1f, 2f, 4f }, new[] { 0.5f, 0.5f, 0.5f }, false),  // length2 = 1 boundary
        (new[] { 0f, 0f, 0f }, new[] { 0.6f, 0.8f, 0f }, new[] { 0f, 0f, 0f }, false),    // length2 = 1 exactly
        (new[] { 1000f, 1000f, 1000f }, new[] { -1000f, -999f, 1000f }, new[] { 300f, -200f, 100f }, false),
        (new[] { 0f, 0f, 0f }, new[] { 0f, 0f, 0f }, new[] { 1f, 2f, 3f }, true),         // no look vector
    };

    /// <param name="skip">samples consumed before the first case, so a case can
    /// sit at an arbitrary `_rand` stream position (Skip=3 reproduces the
    /// RS-F10 failing eject: three loot-roll samples, then its pitch/yaw pair).</param>
    static void Gen(int seed, int count, string output, string mode, int skip)
    {
        var rng = new Random(seed);
        for (int k = 0; k < skip; k++) rng.NextDouble();
        var sb = new StringBuilder(count * 96);
        for (int k = 0; k < count; k++)
        {
            // One NextDouble per draw, exactly like the `_rand` stream: a
            // `Next(5)` loot roll consumes one sample, an eject consumes two.
            double pitchDraw = rng.NextDouble();
            double yawDraw = rng.NextDouble();
            var g = mode == "tape" ? Geoms[0] : Geoms[k % Geoms.Length];
            sb.Append(BitConverter.DoubleToUInt64Bits(pitchDraw).ToString("x16")).Append(' ')
              .Append(BitConverter.DoubleToUInt64Bits(yawDraw).ToString("x16"));
            foreach (var v in g.p1) sb.Append(' ').Append(Hex(v));
            foreach (var v in g.look) sb.Append(' ').Append(Hex(v));
            foreach (var v in g.v) sb.Append(' ').Append(Hex(v));
            sb.Append(' ').Append(g.noLook ? '1' : '0').Append('\n');
        }
        File.WriteAllText(output, sb.ToString());
        Console.Out.WriteLine($"gen seed={seed} count={count} mode={mode} skip={skip}");
    }

    static string Hex(float f) => BitConverter.SingleToUInt32Bits(f).ToString("x8");

    // ── exhaustive sin/cos over the reachable yaw domain ───────────────────
    // FNV-1a 64 over the little-endian u32 bit patterns in increasing input
    // order, separately for sin and cos. Identical hasher in the Rust arm.
    static ulong Fnv1a(ulong hash, uint value)
    {
        for (int k = 0; k < 4; k++)
        {
            hash ^= (byte)(value >> (8 * k));
            hash *= 1099511628211UL;
        }
        return hash;
    }

    static void SinCosChunks(string output)
    {
        long inputs = (long)MaxYawBits + 1;
        int chunks = (int)((inputs + (1 << ChunkBits) - 1) >> ChunkBits);
        var sinHash = new ulong[chunks];
        var cosHash = new ulong[chunks];
        var started = DateTime.UtcNow;
        Parallel.For(0, chunks, c =>
        {
            long lo = (long)c << ChunkBits;
            long hi = Math.Min(lo + (1 << ChunkBits), inputs);
            ulong hs = 14695981039346656037UL, hc = 14695981039346656037UL;
            for (long i = lo; i < hi; i++)
            {
                float x = BitConverter.UInt32BitsToSingle((uint)i);
                hs = Fnv1a(hs, BitConverter.SingleToUInt32Bits(MathF.Sin(x)));
                hc = Fnv1a(hc, BitConverter.SingleToUInt32Bits(MathF.Cos(x)));
            }
            sinHash[c] = hs;
            cosHash[c] = hc;
            if ((c & 0xFF) == 0) Console.Error.Write('.');
        });
        Console.Error.WriteLine();
        var sb = new StringBuilder();
        sb.Append($"# inputs={inputs} chunks={chunks} chunkbits={ChunkBits} maxbits={MaxYawBits:x8}\n");
        for (int c = 0; c < chunks; c++)
        {
            long lo = (long)c << ChunkBits;
            long hi = Math.Min(lo + (1 << ChunkBits), inputs) - 1;
            sb.Append($"{c} {lo:x8} {hi:x8} {sinHash[c]:x16} {cosHash[c]:x16}\n");
        }
        File.WriteAllText(output, sb.ToString());
        Console.Out.WriteLine($"sincos inputs={inputs} chunks={chunks} elapsed={(DateTime.UtcNow - started).TotalSeconds:0.0}s");
    }

    static void SinCosDump(int chunk, string output)
    {
        long lo = (long)chunk << ChunkBits;
        long hi = Math.Min(lo + (1 << ChunkBits), (long)MaxYawBits + 1);
        var bytes = new byte[(hi - lo) * 8];
        for (long i = lo; i < hi; i++)
        {
            float x = BitConverter.UInt32BitsToSingle((uint)i);
            BitConverter.TryWriteBytes(bytes.AsSpan((int)((i - lo) * 8), 4),
                BitConverter.SingleToUInt32Bits(MathF.Sin(x)));
            BitConverter.TryWriteBytes(bytes.AsSpan((int)((i - lo) * 8) + 4, 4),
                BitConverter.SingleToUInt32Bits(MathF.Cos(x)));
        }
        File.WriteAllBytes(output, bytes);
        Console.Out.WriteLine($"sincos-dump chunk={chunk} inputs={hi - lo}");
    }
}
