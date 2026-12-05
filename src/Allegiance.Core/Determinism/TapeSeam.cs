using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Allegiance.Core.Determinism;

/// <summary>
/// RS-H03 — the numeric stream ids written into a <c>RngDraw</c> (0x0101) record
/// (<c>tools/rs-oracle/tapes/sites.csv</c>, column <c>tape_stream_id</c>). A
/// stream is one <b>generator</b>: the id follows the <see cref="Random"/>
/// instance, never the subsystem, because the draw ORDER that a replay must
/// reproduce is the generator's order. The subsystem is named by the site id
/// (<see cref="TapeSites"/>) carried in the same record, so a weapon-spread draw,
/// a treasure placement draw and a chatter draw that all come from the mission's
/// one generator are distinguishable and still share one ordinal sequence (the
/// native model is one process-wide <c>rand()</c> stream per mission,
/// <c>zlib/zmath.h:114-129</c>, <c>FedSrv/FedSrv.CPP:10245</c>).
/// </summary>
public static class TapeStreams
{
    public const ushort Mission = 1;
    public const ushort Warp = 2;
    public const ushort Map = 3;
    public const ushort Civ = 4;
    public const ushort Goals = 5;
    public const ushort Cadence = 6;
    public const ushort Timescale = 7;
    public const ushort Cookie = 8;
    public const ushort Rotation = 9;
}

/// <summary>RS-H03 — the <c>source</c> byte of a <c>TimeSample</c> (0x0100)
/// record: what kind of clock was read and in which unit the raw bits are
/// expressed.</summary>
public static class TimeSources
{
    /// <summary><see cref="Stopwatch.GetTimestamp"/> — monotonic ticks.</summary>
    public const byte MonotonicTicks = 0;
    /// <summary><see cref="System.DateTime.UtcNow"/>.<c>Ticks</c> — UTC.</summary>
    public const byte UtcTicks = 1;
    /// <summary>Simulation dt in seconds, raw IEEE-754 binary64 bits.</summary>
    public const byte SimSeconds = 2;
    /// <summary>Sim time scale, raw IEEE-754 binary64 bits.</summary>
    public const byte TimeScale = 3;
    /// <summary><see cref="Environment.TickCount64"/> — monotonic milliseconds.</summary>
    public const byte MonotonicMilliseconds = 4;
}

/// <summary>RS-H03 — the <c>operation</c> field of an <c>RngDraw</c> record.
/// Each value names exactly one <see cref="System.Random"/> member, so a
/// differently-typed draw at a site is a different operation and fails playback
/// at the caller.</summary>
public static class RngOperations
{
    public const uint Next = 1;              // Next()
    public const uint NextMax = 2;           // Next(max)
    public const uint NextRange = 3;         // Next(min, max)
    public const uint NextDouble = 4;        // NextDouble()
    public const uint NextSingle = 5;        // NextSingle()
    public const uint NextBytes = 6;         // NextBytes(count); result = FNV-1a64 of the bytes
    public const uint NextInt64 = 7;         // NextInt64()
    public const uint Guid = 8;              // Guid.NewGuid(); argumentA/B = high/low 64 bits

    public static string Name(uint operation) => operation switch
    {
        Next => "Next()",
        NextMax => "Next(max)",
        NextRange => "Next(min,max)",
        NextDouble => "NextDouble()",
        NextSingle => "NextSingle()",
        NextBytes => "NextBytes",
        NextInt64 => "NextInt64()",
        Guid => "Guid.NewGuid()",
        _ => "op#" + operation,
    };
}

/// <summary>RS-H03 — the sink the simulation writes typed samples to. The
/// production implementation is the RS-H02 journal (<c>InboundJournal</c>,
/// Server); <see cref="PlaybackTape"/> is the test-only implementation that
/// serves recorded values back. Nothing in Core calls this when a run is not
/// recording — the seam holds a null.</summary>
public interface ISimTape
{
    /// <summary>One random draw. <paramref name="ordinal"/> is the per-stream call
    /// index assigned by the generator wrapper (0-based, contiguous).</summary>
    void Rng(ushort stream, ushort site, long ordinal, uint operation, long argumentA, long argumentB,
        ulong resultBits);
    void Time(byte source, ushort site, long valueBits);
}

/// <summary>RS-H03 — the clock seam. <c>null</c> in production without the
/// recorder (the site reads the OS clock directly, exactly as before);
/// <see cref="RecordingClock"/> records and <see cref="PlaybackClock"/> serves a
/// recorded sample.</summary>
public interface IClockSource
{
    long Read(byte source, ushort site);
}

/// <summary>RS-H03 — a recorded draw as a replay sees it. <c>Ordinal</c> is the
/// per-stream call index (0-based, in record order) and is what proves no draw
/// was skipped or added.</summary>
public readonly record struct RngDrawRecord(ushort Stream, ushort Site, uint Operation,
    long ArgumentA, long ArgumentB, ulong ResultBits, long Ordinal, long Tick);

/// <summary>RS-H03 — an ordered source of recorded draws for one stream. The
/// test-only journal reader in <c>tools/rs-oracle/journal-replay/Replay.cs</c>
/// implements it straight from the tape bytes.</summary>
public interface IDrawSource
{
    /// <summary>The next recorded draw for <paramref name="stream"/> in tape
    /// order. Throws <see cref="TapeDivergenceException"/> when a draw was
    /// expected and the tape has none (an extra draw at the caller).</summary>
    RngDrawRecord Next(ushort stream);
}

/// <summary>RS-H03 — a replay disagreement, raised <b>at the caller</b>: the
/// exception names the stream, site, ordinal and the expected vs actual draw so
/// the first differing call is the first failing call, not the end of the run.</summary>
public sealed class TapeDivergenceException : Exception
{
    public TapeDivergenceException(string message, ushort stream, ushort site, long ordinal,
        string expected, string actual) : base(message)
    {
        Stream = stream; Site = site; Ordinal = ordinal; Expected = expected; Actual = actual;
    }

    public ushort Stream { get; }
    public ushort Site { get; }
    public long Ordinal { get; }
    public string Expected { get; }
    public string Actual { get; }
}

/// <summary>RS-H03 — the base type of the two seams that a draw site sees. It is
/// sealed-derived (<see cref="RecordingRandom"/>, <see cref="PlaybackRandom"/>)
/// and the draw sites test for this ONE type before doing anything else, so a
/// recorder-off run pays one type test per draw and no interface dispatch, no
/// allocation and no lock. <see cref="SiteDraw(Random, ushort)"/> is the only
/// place that test lives.</summary>
public abstract class TapedSource : Random
{
    protected TapedSource(ushort stream) : base(0) => Stream = stream;

    /// <summary>The generator stream this source belongs to.</summary>
    public ushort Stream { get; }

    /// <summary>The next per-stream call ordinal (the recording side assigns it;
    /// the playback side compares the recorded one).</summary>
    protected long Ordinal;

    /// <summary>RS-H04 — the live per-stream ordinal, read by the canonical state hash
    /// (an "RNG position"): the number of draws this generator has produced.</summary>
    public long OrdinalPosition => Ordinal;

    internal abstract double NextDoubleAt(ushort site);
    internal abstract float NextSingleAt(ushort site);
    internal abstract int NextAt(ushort site);
    internal abstract int NextAt(ushort site, int max);
    internal abstract int NextAt(ushort site, int min, int max);
    internal abstract long NextInt64At(ushort site);
    internal abstract void NextBytesAt(ushort site, Span<byte> buffer);
    internal abstract Guid NextGuidAt(ushort site);

    // Every public draw of System.Random is routed to the typed draw at the
    // Unrouted site. Without these overrides a call site that still uses the plain
    // Random API (e.g. `_rand.Next(5)`) on a wrapped generator would draw from this
    // object's own base(0) state instead of the wrapped generator, so turning the
    // recorder on would change the game.
    public sealed override int Next() => NextAt(TapeSites.Unrouted);
    public sealed override int Next(int maxValue) => NextAt(TapeSites.Unrouted, maxValue);
    public sealed override int Next(int minValue, int maxValue) => NextAt(TapeSites.Unrouted, minValue, maxValue);
    public sealed override double NextDouble() => NextDoubleAt(TapeSites.Unrouted);
    public sealed override float NextSingle() => NextSingleAt(TapeSites.Unrouted);
    public sealed override long NextInt64() => NextInt64At(TapeSites.Unrouted);
    public sealed override long NextInt64(long maxValue)
        => throw new NotSupportedException("RS-H03: NextInt64(max) has no taped form; add one before using it on a taped generator");
    public sealed override long NextInt64(long minValue, long maxValue)
        => throw new NotSupportedException("RS-H03: NextInt64(min,max) has no taped form; add one before using it on a taped generator");
    public sealed override void NextBytes(byte[] buffer) => NextBytesAt(TapeSites.Unrouted, buffer);
    public sealed override void NextBytes(Span<byte> buffer) => NextBytesAt(TapeSites.Unrouted, buffer);
    protected sealed override double Sample() => NextDoubleAt(TapeSites.Unrouted);
}

/// <summary>RS-H03 — the recording wrapper. It draws from the SAME underlying
/// <see cref="System.Random"/> it wraps, so the returned values are byte-identical
/// to a recorder-off run with the same seed; it only additionally writes one
/// record per draw. One instance is the whole cost of recording (no per-draw
/// allocation beyond the journal's buffer at tick end).</summary>
public sealed class RecordingRandom : TapedSource
{
    private readonly Random _inner;
    private readonly ISimTape _tape;

    public RecordingRandom(Random inner, ushort stream, ISimTape tape) : base(stream)
    {
        _inner = inner;
        _tape = tape;
    }

    /// <summary>The generator that actually draws (diagnostics/tests).</summary>
    public Random Inner => _inner;

    internal override double NextDoubleAt(ushort site)
    {
        double value = _inner.NextDouble();
        _tape.Rng(Stream, site, Ordinal, RngOperations.NextDouble, 0, 0, (ulong)BitConverter.DoubleToInt64Bits(value));
        Ordinal++;
        return value;
    }

    internal override float NextSingleAt(ushort site)
    {
        float value = _inner.NextSingle();
        _tape.Rng(Stream, site, Ordinal, RngOperations.NextSingle, 0, 0, (ulong)BitConverter.SingleToInt32Bits(value));
        Ordinal++;
        return value;
    }

    internal override int NextAt(ushort site)
    {
        int value = _inner.Next();
        _tape.Rng(Stream, site, Ordinal, RngOperations.Next, 0, 0, (ulong)(uint)value);
        Ordinal++;
        return value;
    }

    internal override int NextAt(ushort site, int max)
    {
        int value = _inner.Next(max);
        _tape.Rng(Stream, site, Ordinal, RngOperations.NextMax, max, 0, (ulong)(uint)value);
        Ordinal++;
        return value;
    }

    internal override int NextAt(ushort site, int min, int max)
    {
        int value = _inner.Next(min, max);
        _tape.Rng(Stream, site, Ordinal, RngOperations.NextRange, min, max, (ulong)(uint)value);
        Ordinal++;
        return value;
    }

    internal override long NextInt64At(ushort site)
    {
        long value = _inner.NextInt64();
        _tape.Rng(Stream, site, Ordinal, RngOperations.NextInt64, 0, 0, (ulong)value);
        Ordinal++;
        return value;
    }

    internal override void NextBytesAt(ushort site, Span<byte> buffer)
    {
        _inner.NextBytes(buffer);
        _tape.Rng(Stream, site, Ordinal, RngOperations.NextBytes, buffer.Length, 0, Fingerprint(buffer));
        Ordinal++;
    }

    /// <summary>A GUID is OS entropy, not a draw of the wrapped generator, so it
    /// never advances it (draw order with a recorder off is unchanged); the value
    /// is recorded as its two 64-bit halves, which playback reconstructs exactly.</summary>
    internal override Guid NextGuidAt(ushort site)
    {
        var value = Guid.NewGuid();
        Span<byte> raw = stackalloc byte[16];
        value.TryWriteBytes(raw);
        long high = (long)System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(raw[8..]);
        long low = (long)System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(raw);
        _tape.Rng(Stream, site, Ordinal, RngOperations.Guid, high, low, (ulong)low);
        Ordinal++;
        return value;
    }

    /// <summary>FNV-1a 64 over the produced bytes (NextBytes has no taped producer:
    /// cookie/identity byte draws are security entropy, see sites.csv).</summary>
    internal static ulong Fingerprint(ReadOnlySpan<byte> bytes)
    {
        ulong hash = 14695981039346656037UL;
        foreach (byte b in bytes) { hash ^= b; hash *= 1099511628211UL; }
        return hash;
    }
}

/// <summary>RS-H03 — the playback wrapper (test-only). It never draws: it asks
/// the recorded stream for the next draw and refuses an extra, missing or
/// differently typed/bounded call at that call. The returned value is the
/// recorded bit pattern, so downstream state is reproduced exactly.</summary>
public sealed class PlaybackRandom : TapedSource
{
    private readonly IDrawSource _source;

    public PlaybackRandom(IDrawSource source, ushort stream) : base(stream)
    {
        _source = source;
        Ordinal = -1;
    }

    private RngDrawRecord Expect(ushort site, uint operation, long a, long b, bool ignoreArguments = false)
    {
        var record = _source.Next(Stream);          // throws if the tape has no draw left
        long expected = Ordinal + 1;
        if (record.Stream != Stream || record.Site != site || record.Operation != operation
            || (!ignoreArguments && (record.ArgumentA != a || record.ArgumentB != b))
            || record.Ordinal != expected)
        {
            throw new TapeDivergenceException(
                $"RngDraw mismatch at stream {Stream} site {site} ordinal {expected}: "
                + $"expected {RngOperations.Name(operation)}({a},{b}) at site {record.Site} "
                + $"ordinal {record.Ordinal}, got {RngOperations.Name(record.Operation)}"
                + $"({record.ArgumentA},{record.ArgumentB}) at site {site} ordinal {expected}",
                Stream, site, expected,
                $"{RngOperations.Name(record.Operation)} stream={record.Stream} site={record.Site} " +
                $"ordinal={record.Ordinal} args=({record.ArgumentA},{record.ArgumentB})",
                $"{RngOperations.Name(operation)} stream={Stream} site={site} ordinal={expected} args=({a},{b})");
        }
        Ordinal = expected;
        return record;
    }

    internal override double NextDoubleAt(ushort site)
        => BitConverter.Int64BitsToDouble((long)Expect(site, RngOperations.NextDouble, 0, 0).ResultBits);

    internal override float NextSingleAt(ushort site)
        => BitConverter.Int32BitsToSingle((int)(uint)Expect(site, RngOperations.NextSingle, 0, 0).ResultBits);

    internal override int NextAt(ushort site) => (int)(uint)Expect(site, RngOperations.Next, 0, 0).ResultBits;

    internal override int NextAt(ushort site, int max)
        => (int)(uint)Expect(site, RngOperations.NextMax, max, 0).ResultBits;

    internal override int NextAt(ushort site, int min, int max)
        => (int)(uint)Expect(site, RngOperations.NextRange, min, max).ResultBits;

    internal override long NextInt64At(ushort site)
        => (long)Expect(site, RngOperations.NextInt64, 0, 0).ResultBits;

    internal override void NextBytesAt(ushort site, Span<byte> buffer)
        => throw new TapeDivergenceException(
            $"NextBytes(stream {Stream}) cannot be replayed: the tape carries a 64-bit fingerprint only",
            Stream, site, Ordinal + 1, "no recorded bytes", $"{buffer.Length} bytes");

    internal override Guid NextGuidAt(ushort site)
    {
        var record = Expect(site, RngOperations.Guid, long.MinValue, long.MinValue, ignoreArguments: true);
        Span<byte> raw = stackalloc byte[16];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(raw, record.ResultBits);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(raw[8..], (ulong)record.ArgumentA);
        return new Guid(raw);
    }
}

/// <summary>RS-H03 — recording clock (production seam). Reads the same clock the
/// site read before and writes one <c>TimeSample</c>.</summary>
public sealed class RecordingClock : IClockSource
{
    private readonly ISimTape _tape;

    public RecordingClock(ISimTape tape) => _tape = tape;

    internal ISimTape Tape => _tape;

    public long Read(byte source, ushort site)
    {
        long value = ReadRaw(source);
        _tape.Time(source, site, value);
        return value;
    }

    internal static long ReadRaw(byte source) => source switch
    {
        TimeSources.MonotonicTicks => Stopwatch.GetTimestamp(),
        TimeSources.UtcTicks => DateTime.UtcNow.Ticks,
        TimeSources.MonotonicMilliseconds => Environment.TickCount64,
        _ => throw new ArgumentOutOfRangeException(nameof(source)),
    };
}

/// <summary>RS-H03 — playback clock (test-only): serves the next recorded sample
/// for a source and fails at the caller when a sample is missing, extra or for a
/// different site.</summary>
public sealed class PlaybackClock : IClockSource
{
    private readonly List<(byte Source, ushort Site, long Bits)> _samples;
    private readonly int[] _cursor = new int[8];

    public PlaybackClock(IEnumerable<(byte Source, ushort Site, long Bits)> samples)
        => _samples = new List<(byte, ushort, long)>(samples);

    public long Read(byte source, ushort site)
    {
        int next = _cursor[source];
        for (int i = 0; i < _samples.Count; i++)
        {
            var s = _samples[i];
            if (s.Source != source) continue;
            if (next-- == 0)
            {
                if (s.Site != site)
                    throw new TapeDivergenceException(
                        $"TimeSample mismatch: expected source {source} site {s.Site}, got site {site}",
                        TapeStreams.Cadence, site, _cursor[source], $"site {s.Site}", $"site {site}");
                _cursor[source]++;
                return s.Bits;
            }
        }
        throw new TapeDivergenceException(
            $"TimeSample missing: no recorded sample for source {source} site {site}",
            TapeStreams.Cadence, site, _cursor[source], "end of tape", $"site {site}");
    }
}

/// <summary>RS-H03 — the draw-site helpers. Each draws through the wrapped
/// generator when one is installed and through the plain <see cref="Random"/>
/// otherwise: the recorder-off path is exactly master's draw, preceded by one
/// type test on a sealed hierarchy. No delegate, no interface call, no
/// allocation.</summary>
public static class Rng
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double NextDouble(Random rng, ushort site)
        => rng is TapedSource t ? t.NextDoubleAt(site) : rng.NextDouble();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float NextSingle(Random rng, ushort site)
        => rng is TapedSource t ? t.NextSingleAt(site) : rng.NextSingle();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Next(Random rng, ushort site)
        => rng is TapedSource t ? t.NextAt(site) : rng.Next();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Next(Random rng, ushort site, int max)
        => rng is TapedSource t ? t.NextAt(site, max) : rng.Next(max);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Next(Random rng, ushort site, int min, int max)
        => rng is TapedSource t ? t.NextAt(site, min, max) : rng.Next(min, max);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long NextInt64(Random rng, ushort site)
        => rng is TapedSource t ? t.NextInt64At(site) : rng.NextInt64();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void NextBytes(Random rng, ushort site, Span<byte> buffer)
    {
        if (rng is TapedSource t) t.NextBytesAt(site, buffer);
        else rng.NextBytes(buffer);
    }

    /// <summary>A GUID from the taped cookie stream when recording, the OS value
    /// otherwise (master's call, no draw of any generator consumed).</summary>
    public static Guid NextGuid(Random? rng, ushort site)
        => rng is TapedSource t ? t.NextGuidAt(site) : Guid.NewGuid();

    /// <summary>Draw on an unwrapped ambient generator (<see cref="Random.Shared"/>)
    /// at a boot site while recording: the value comes from the same generator as
    /// before, the record from <paramref name="tape"/> when it is installed. With a
    /// null tape this is master's single call. Boot seed draws are one per site per
    /// run, so the ordinal written is 0.</summary>
    public static int Next(Random rng, ISimTape? tape, ushort stream, ushort site, int max)
    {
        int value = rng.Next(max);
        tape?.Rng(stream, site, 0, RngOperations.NextMax, max, 0, (ulong)(uint)value);
        return value;
    }
}

/// <summary>RS-H03 — clock reads at taped sites. With a null clock source (every
/// production run without the recorder) each helper is the same OS read as
/// master plus one null test.</summary>
public static class TapeClock
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long Monotonic(IClockSource? clock, ushort site)
        => clock is null ? Stopwatch.GetTimestamp() : clock.Read(TimeSources.MonotonicTicks, site);

    public static double MonotonicSeconds(IClockSource? clock, ushort site)
        => Monotonic(clock, site) / (double)Stopwatch.Frequency;

    public static long UtcTicks(IClockSource? clock, ushort site)
        => clock is null ? DateTime.UtcNow.Ticks : clock.Read(TimeSources.UtcTicks, site);

    public static long MillisecondCount(IClockSource? clock, ushort site)
        => clock is null ? Environment.TickCount64 : clock.Read(TimeSources.MonotonicMilliseconds, site);

    /// <summary>A millisecond value the site already measured on its own
    /// monotonic clock: recorded when recording, served when playing back, and
    /// returned unchanged with no recorder.</summary>
    public static long SampleLong(IClockSource? clock, byte source, ushort site, long value)
    {
        if (clock is null) return value;
        if (clock is RecordingClock recording)
        {
            recording.Tape.Time(source, site, value);
            return value;
        }
        return clock.Read(source, site);
    }

    /// <summary>Record a value the site already computed (sim dt, time scale):
    /// no clock read, one null test when not recording. Playback verifies the
    /// recorded site and returns the recorded bits.</summary>
    public static double Sample(IClockSource? clock, byte source, ushort site, double value)
    {
        if (clock is null) return value;
        if (clock is RecordingClock recording)
        {
            recording.Tape.Time(source, site, BitConverter.DoubleToInt64Bits(value));
            return value;
        }
        return BitConverter.Int64BitsToDouble(clock.Read(source, site));
    }
}
