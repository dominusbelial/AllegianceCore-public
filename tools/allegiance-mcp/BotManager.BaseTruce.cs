using System.Collections.Concurrent;
using System.Text.Json;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core.Wire;

namespace Allegiance.Tools.McpSpawner;

/// <summary>Port orchestration, off by default. On a small map a bomber reaches the enemy home within minutes, so one
/// cloaked bomber can end a large battle that has hardly begun. While the truce lasts, bombers fight at the battle sector.
/// Each side can have its own length, so that one side attacks first.</summary>
internal sealed partial class BotManager
{
    private sealed partial class ActiveBot { public bool TruceHolds; public int TruceMatch; }

    private double[]? _baseTruceUntil;   // null: no truce. The first match
    private double[]? _baseTruceMinutes;
    private ConcurrentDictionary<int, double>? _baseTruceFrom;   // later matches: when each one began

    /// <summary>The truce runs from the end of the spawn, like the finale clock; it also covers the spawn itself.</summary>
    internal void BeginBaseTruce(double[] minutes)
        => Volatile.Write(ref _baseTruceUntil, [.. minutes.Select(m => m > 0 ? double.PositiveInfinity : double.NegativeInfinity)]);
    internal void StartBaseTruceClock(double[] minutes)
    {
        if (!minutes.Any(m => m > 0)) return;
        double now = Now();
        _baseTruceFrom = new();
        Volatile.Write(ref _baseTruceMinutes, minutes);   // last: whoever sees it sees the other one too
        Volatile.Write(ref _baseTruceUntil, [.. minutes.Select(m => m > 0 ? now + m * 60 : double.NegativeInfinity)]);
        Console.WriteLine($"[base-truce] bombers leave enemy bases alone, minutes by side: {string.Join(", ", minutes.Select(m => FormattableString.Invariant($"{m:0.#}")))}");
    }

    /// <summary>A pilot of the final attack is never held back.</summary>
    internal static bool BaseTruceHolds(double now, double until, bool finaleBomber) => now < until && !finaleBomber;
    private bool BaseTruce(ActiveBot bot, double now) => BaseTruceHolds(now, bot.TruceMatch == 0
        ? BaseTruceOf(Volatile.Read(ref _baseTruceUntil), bot.Side, double.NegativeInfinity)
        : LaterTruce(BaseTruceOf(Volatile.Read(ref _baseTruceMinutes), bot.Side, 0), _baseTruceFrom is { } began && began.TryGetValue(bot.TruceMatch, out double from) ? from : null), bot.FinaleBomberActive);

    /// <summary>The truce of a second or later match. Until the match has begun it holds.</summary>
    internal static double LaterTruce(double minutes, double? began) =>
        minutes <= 0 ? double.NegativeInfinity : began is { } from ? from + minutes * 60 : double.PositiveInfinity;

    /// <summary>A new match has a truce of its own, from the moment the first pilot sees it begin.</summary>
    private void WatchBaseTruce(ActiveBot bot, ClientWorld world, double now)
    {
        if (bot.TruceMatch > 0 && Volatile.Read(ref _baseTruceMinutes) is not null && _baseTruceFrom is { } began && !began.ContainsKey(bot.TruceMatch)
            && world.GameOverResult is null && world.Mission?.Stage == MissionStageMessage.StageStarted && began.TryAdd(bot.TruceMatch, now))
            Console.WriteLine($"[base-truce] match {bot.TruceMatch + 1}: starts again");
        bot.TruceHolds = BaseTruce(bot, now);
    }

    /// <summary>A bomber in a sector with an enemy base.</summary>
    private static bool AtEnemyBase(ActiveBot bot, ConnectionSession cs)
    {
        if (!bot.Role.Equals("bomber", StringComparison.OrdinalIgnoreCase)) return false;
        short sector = CsSector(cs);
        lock (cs.Gate) return cs.World.Stations.Values.Any(s => s.ClusterId == sector && s.SideId >= 0 && s.SideId != bot.Side);
    }

    /// <summary>The value of a side. The last one also counts for every side after it.</summary>
    internal static double BaseTruceOf(double[]? bySide, int side, double none) => bySide is not { Length: > 0 } ? none : bySide[Math.Clamp(side, 0, bySide.Length - 1)];

    /// <summary>One number for all sides, or a list by side number.</summary>
    internal static double[] ReadBaseTruceMinutes(IDictionary<string, JsonElement> args)
    {
        if (!args.TryGetValue("base_truce_minutes", out var value)) return [];
        if (value.ValueKind != JsonValueKind.Array) return [Minutes(value)];
        if (value.GetArrayLength() is 0 or > 6) throw Wrong();
        return [.. value.EnumerateArray().Select(Minutes)];

        static double Minutes(JsonElement v) => v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double m) && m is >= 0 and <= 240 ? m : throw Wrong();
        static ArgumentException Wrong() => new("spawn_scenario: base_truce_minutes must be a number from 0 to 240, or a list of 1 to 6 of them, one for each side");
    }
}
