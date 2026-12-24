namespace Allegiance.Tools.McpSpawner;

/// <summary>
/// MA-037 — the few numbers a bot draws when it is made (the end of its name and how it weaves). Without a seed they
/// are random, as before. With one, each number follows from the seed and the bot's own number, so it does not matter
/// which thread or worker makes which bot first.
/// </summary>
internal static class BotStartRandom
{
    internal static int Next(long? seed, int bot, int draw, int below)
        => seed is { } s ? (int)(Mix(s, bot, draw) % (ulong)below) : Random.Shared.Next(below);

    internal static double NextDouble(long? seed, int bot, int draw)
        => seed is { } s ? (Mix(s, bot, draw) >> 11) * (1.0 / (1UL << 53)) : Random.Shared.NextDouble();

    // SplitMix64: whole numbers only, so the same on every machine.
    private static ulong Mix(long seed, int bot, int draw)
    {
        ulong z = unchecked((ulong)seed * 0x9E3779B97F4A7C15UL + ((ulong)(uint)bot << 8 | (uint)draw) * 0xBF58476D1CE4E5B9UL + 0x94D049BB133111EBUL);
        z = unchecked((z ^ z >> 30) * 0xBF58476D1CE4E5B9UL);
        z = unchecked((z ^ z >> 27) * 0x94D049BB133111EBUL);
        return z ^ z >> 31;
    }
}
