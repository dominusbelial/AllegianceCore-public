using Allegiance.Core.Determinism;
using Xunit;

namespace Allegiance.Core.Tests.Determinism;

/// <summary>
/// RS-H03 review — a call site that still uses the plain <see cref="System.Random"/>
/// API (for example <c>Server.Combat.cs</c> <c>_rand.Next(5)</c>) on a generator the
/// recorder has wrapped must draw from the wrapped generator, exactly as with the
/// recorder off, and must still be recorded in stream order (site
/// <see cref="TapeSites.Unrouted"/>).
/// </summary>
[Trait("Tier", "Fast")]
public sealed class RSH03UnroutedDrawTests
{
    private sealed class ListTape : ISimTape
    {
        public readonly List<(ushort Stream, ushort Site, long Ordinal, uint Op, ulong Bits)> Draws = new();
        public void Rng(ushort stream, ushort site, long ordinal, uint operation, long argumentA, long argumentB,
            ulong resultBits) => Draws.Add((stream, site, ordinal, operation, resultBits));
        public void Time(byte source, ushort site, long valueBits) { }
    }

    [Fact]
    public void Plain_Random_api_on_a_recorded_generator_matches_the_unwrapped_generator()
    {
        const int seed = 0x5EED;
        var plain = new Random(seed);
        var tape = new ListTape();
        Random wrapped = new RecordingRandom(new Random(seed), TapeStreams.Mission, tape);

        for (int i = 0; i < 64; i++)
        {
            Assert.Equal(plain.Next(5), wrapped.Next(5));
            Assert.Equal(plain.Next(), wrapped.Next());
            Assert.Equal(plain.Next(-7, 300), wrapped.Next(-7, 300));
            Assert.Equal(BitConverter.DoubleToInt64Bits(plain.NextDouble()), BitConverter.DoubleToInt64Bits(wrapped.NextDouble()));
            Assert.Equal(BitConverter.SingleToInt32Bits(plain.NextSingle()), BitConverter.SingleToInt32Bits(wrapped.NextSingle()));
            Assert.Equal(plain.NextInt64(), wrapped.NextInt64());
            // Mixed with a routed draw: one shared stream, one ordinal sequence.
            Assert.Equal(BitConverter.DoubleToInt64Bits(plain.NextDouble()),
                BitConverter.DoubleToInt64Bits(Rng.NextDouble(wrapped, TapeSites.WeaponSpread)));
        }

        Assert.Equal(64 * 7, tape.Draws.Count);
        for (int i = 0; i < tape.Draws.Count; i++) Assert.Equal(i, tape.Draws[i].Ordinal);
        Assert.Equal(64 * 6, tape.Draws.Count(d => d.Site == TapeSites.Unrouted));
        Assert.Equal(64, tape.Draws.Count(d => d.Site == TapeSites.WeaponSpread));
    }
}
