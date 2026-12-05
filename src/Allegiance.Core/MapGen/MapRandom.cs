namespace Allegiance.Core.MapGen;

/// <summary>
/// P811 — the small RNG surface the procedural map generator draws on. It is
/// swappable so a <see cref="MapGenParams.Seed"/> yields a byte-identical
/// mission map (<see cref="SeededMapRandom"/>) while an unseeded run keeps
/// drawing from the ambient process RNG (<see cref="SharedMapRandom"/>),
/// matching native's model: the map maker seeds its RNG once per run from the
/// mission's random seed (<c>srand(iSeed)</c>, and every subsequent draw —
/// cluster decorations, asteroid placement, Brawl's scatter count — goes
/// through that one stream (<c>rand()</c>), so a fixed seed reproduces the
/// whole generated map.
/// </summary>
public interface IMapRandom
{
    /// <summary>A non-negative random int in [0, int.MaxValue) — <c>rand()</c>.</summary>
    int Next();

    /// <summary>A random int in <c>[min, max)</c> — the C# <see cref="System.Random.Next(int,int)"/>
    /// contract, used everywhere the port draws native <c>randomInt(lo, hi)</c>
    /// (which is inclusive; callers pass <c>hi+1</c> to mirror it).</summary>
    int Next(int min, int max);

    /// <summary>A random double in [0, 1) — <c>(double)rand()/RAND_MAX</c>.</summary>
    double NextDouble();
}

/// <summary>Draws from the ambient <see cref="Random.Shared"/>, i.e. the
/// generator's historic (non-reproducible) behaviour when no seed is set.</summary>
public sealed class SharedMapRandom : IMapRandom
{
    public static readonly SharedMapRandom Instance = new();

    private SharedMapRandom() { }

    public int Next() => Random.Shared.Next();
    public int Next(int min, int max) => Random.Shared.Next(min, max);
    public double NextDouble() => Random.Shared.NextDouble();
}

/// <summary>A <see cref="System.Random"/> fixed to one seed: the same seed
/// reproduces the identical stream of draws (and therefore the identical
/// generated map) on any run and any platform — the basis of
/// <c>--map-seed N</c> reproducibility.</summary>
public sealed class SeededMapRandom : IMapRandom
{
    private readonly System.Random _rng;

    public SeededMapRandom(int seed) => _rng = new System.Random(seed);

    public int Next() => _rng.Next();
    public int Next(int min, int max) => _rng.Next(min, max);
    public double NextDouble() => _rng.NextDouble();
}

/// <summary>Factory for the map generator's RNG: a set seed produces a
/// deterministic stream, an absent seed keeps the shared (non-reproducible)
/// stream. RS-H03 adds the recorder: with a <see cref="Allegiance.Core.Determinism.ISimTape"/>
/// installed the same draws go through <see cref="RecordingMapRandom"/>, which
/// draws from the SAME inner source (identical map for the same seed) and writes
/// one typed record per draw. With no tape the returned object is exactly the one
/// the caller got before.</summary>
public static class MapRandomFactory
{
    public static IMapRandom FromSeed(int? seed) =>
        seed is { } s ? new SeededMapRandom(s) : SharedMapRandom.Instance;

    public static IMapRandom FromSeed(int? seed, Allegiance.Core.Determinism.ISimTape? tape) =>
        tape is null ? FromSeed(seed) : new RecordingMapRandom(FromSeed(seed), tape);
}

/// <summary>RS-H03 — records the map generator's draws (stream
/// <see cref="Allegiance.Core.Determinism.TapeStreams.Map"/>) and delegates the
/// value to the identical inner generator.</summary>
public sealed class RecordingMapRandom : IMapRandom
{
    private readonly IMapRandom _inner;
    private readonly Allegiance.Core.Determinism.ISimTape _tape;

    public RecordingMapRandom(IMapRandom inner, Allegiance.Core.Determinism.ISimTape tape)
    {
        _inner = inner;
        _tape = tape;
    }

    private long _ordinal;

    public int Next()
    {
        int value = _inner.Next();
        _tape.Rng(Allegiance.Core.Determinism.TapeStreams.Map,
            Allegiance.Core.Determinism.TapeSites.MapRandomNext, _ordinal++,
            Allegiance.Core.Determinism.RngOperations.Next, 0, 0, (ulong)(uint)value);
        return value;
    }

    public int Next(int min, int max)
    {
        int value = _inner.Next(min, max);
        _tape.Rng(Allegiance.Core.Determinism.TapeStreams.Map,
            Allegiance.Core.Determinism.TapeSites.MapRandomNextMax, _ordinal++,
            Allegiance.Core.Determinism.RngOperations.NextRange, min, max, (ulong)(uint)value);
        return value;
    }

    public double NextDouble()
    {
        double value = _inner.NextDouble();
        _tape.Rng(Allegiance.Core.Determinism.TapeStreams.Map,
            Allegiance.Core.Determinism.TapeSites.MapRandomNextDouble, _ordinal++,
            Allegiance.Core.Determinism.RngOperations.NextDouble, 0, 0,
            (ulong)BitConverter.DoubleToInt64Bits(value));
        return value;
    }
}
