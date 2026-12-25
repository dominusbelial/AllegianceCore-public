namespace Allegiance.Tools.McpSpawner;

/// <summary>Port orchestration, off by default. On a small map a bomber reaches the enemy home within minutes, so one
/// cloaked bomber can end a large battle that has hardly begun. While the truce lasts, bombers fight at the battle sector.</summary>
internal sealed partial class BotManager
{
    private double _baseTruceUntil = double.NegativeInfinity;

    /// <summary>The truce runs from the end of the spawn, like the finale clock; it also covers the spawn itself.</summary>
    internal void BeginBaseTruce(double minutes) => Volatile.Write(ref _baseTruceUntil, minutes > 0 ? double.PositiveInfinity : double.NegativeInfinity);
    internal void StartBaseTruceClock(double minutes)
    {
        if (minutes <= 0) return;
        Volatile.Write(ref _baseTruceUntil, Now() + minutes * 60);
        Console.WriteLine(FormattableString.Invariant($"[base-truce] bombers leave enemy bases alone for {minutes:0.#} min"));
    }

    /// <summary>A pilot of the final attack is never held back.</summary>
    internal static bool BaseTruceHolds(double now, double until, bool finaleBomber) => now < until && !finaleBomber;
    private bool BaseTruce(ActiveBot bot, double now) => BaseTruceHolds(now, Volatile.Read(ref _baseTruceUntil), bot.FinaleBomberActive);

    internal static double ReadBaseTruceMinutes(IDictionary<string, System.Text.Json.JsonElement> args)
    {
        if (!args.TryGetValue("base_truce_minutes", out var value)) return 0;
        if (value.ValueKind == System.Text.Json.JsonValueKind.Number && value.TryGetDouble(out double minutes) && minutes is >= 0 and <= 240) return minutes;
        throw new ArgumentException("spawn_scenario: base_truce_minutes must be a number from 0 to 240");
    }
}
