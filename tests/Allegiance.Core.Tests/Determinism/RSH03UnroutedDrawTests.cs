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

    /// <summary>RS-H04 item 0 — every receiver the RS-H03 review found now names its
    /// caller: the loot/ammo/fuel rolls, the pedestal pick, the random civ pick, the
    /// relaunch jitter and the eject heading record their own frozen site code instead
    /// of the <see cref="TapeSites.Unrouted"/> catch-all, and the values are exactly the
    /// unwrapped generator's.</summary>
    [Fact]
    public void Routed_server_draws_record_their_own_site_code_and_keep_the_unwrapped_values()
    {
        const int seed = 0x5EED;
        var plain = new Random(seed);
        var tape = new ListTape();
        var wrapped = new RecordingRandom(new Random(seed), TapeStreams.Mission, tape);

        int lootPart = Rng.Next(wrapped, TapeSites.LootPartRoll, 5);
        int lootAmmo = Rng.Next(wrapped, TapeSites.LootAmmoRoll, 5);
        int lootFuel = Rng.Next(wrapped, TapeSites.LootFuelRoll, 5);
        int pedestal = Rng.Next(wrapped, TapeSites.FlagPedestalPick, 7);
        int civ = Rng.Next(wrapped, TapeSites.RandomCivPick, 3);
        double jitter = Rng.NextDouble(wrapped, TapeSites.RelaunchJitter);
        double eject = Rng.NextDouble(wrapped, TapeSites.EjectDirection);

        Assert.Equal(plain.Next(5), lootPart);
        Assert.Equal(plain.Next(5), lootAmmo);
        Assert.Equal(plain.Next(5), lootFuel);
        Assert.Equal(plain.Next(7), pedestal);
        Assert.Equal(plain.Next(3), civ);
        Assert.Equal(BitConverter.DoubleToInt64Bits(plain.NextDouble()), BitConverter.DoubleToInt64Bits(jitter));
        Assert.Equal(BitConverter.DoubleToInt64Bits(plain.NextDouble()), BitConverter.DoubleToInt64Bits(eject));

        Assert.Equal(
            new ushort[]
            {
                TapeSites.LootPartRoll, TapeSites.LootAmmoRoll, TapeSites.LootFuelRoll,
                TapeSites.FlagPedestalPick, TapeSites.RandomCivPick,
                TapeSites.RelaunchJitter, TapeSites.EjectDirection,
            },
            tape.Draws.Select(d => d.Site).ToArray());
        Assert.DoesNotContain(tape.Draws, d => d.Site == TapeSites.Unrouted);
        for (int i = 0; i < tape.Draws.Count; i++) Assert.Equal(i, tape.Draws[i].Ordinal);
    }
}
