using System.Globalization;

namespace Allegiance.Tools.McpSpawner;

/// <summary>P1156b — <c>--humans-vs-ai HUMAN_SIDE:AI_SIDE</c>: the AI side is a whole team that grows with the
/// number of humans, and the human side gets only a small filler. Sizes are seats, the commander's included, as
/// for <c>--backfill-seats</c>. Port orchestration, no native rule.</summary>
internal sealed record HumansVsAiMode(short HumanSide, short AiSide, int MinAi = 5, double Ratio = 1.5, int MinHumanSide = 3)
{
    /// <summary>P1156b2 — how the AI side flies. The bots beside the humans always fly at normal.</summary>
    internal BotLevel Level { get; init; } = BotLevel.Normal;
    /// <summary>P1156b2 — who runs the humans' economy.</summary>
    internal AiCommander Commander { get; init; } = AiCommander.Auto;

    /// <summary>The tolerance keeps 10 humans x 1.1 at 11.</summary>
    internal int AiSeats(int humans, int maxPerTeam) =>
        Math.Min(maxPerTeam, Math.Max(MinAi, (int)Math.Min(int.MaxValue, Math.Ceiling(humans * Ratio - 1e-6))));

    /// <summary>One seat always stays free: a side filled to the brim with bots would refuse the very human the
    /// filler would step aside for.</summary>
    internal int HumanSideSeats(int maxPerTeam) => Math.Min(MinHumanSide, Math.Max(1, maxPerTeam - 1));

    /// <summary>P1172 — a zombie game keeps one hive seat free as well: the server converts nobody into a full side
    /// (<c>Server.NoSeatOn</c>), and only then does a bot step aside.</summary>
    internal int HiveSeats(int humans, int maxPerTeam) => AiSeats(humans, Math.Max(1, maxPerTeam - 1));

    internal static (short Human, short Ai) ParseSides(string text)
    {
        var parts = text.Split(':');
        if (parts.Length != 2 || !short.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out short human)
            || !short.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out short ai) || human > 1 || ai > 1 || human == ai)
            throw new ArgumentException("--humans-vs-ai requires HUMAN_SIDE:AI_SIDE, 0:1 or 1:0, as in the server's games[].humansVsAi");
        return (human, ai);
    }
}

/// <summary>P1156b — the number of humans the AI side is sized for. It follows a rise after a few seconds and a
/// fall after the backfill's reconnect grace, and then only to the level that held all that time. So a human who
/// drops and returns, or looks in for a moment, moves nobody.</summary>
internal sealed class SteadyHumanCount(double riseSeconds = 5, double fallSeconds = 30)
{
    private int? _count;
    private int _nearest;       // the value closest to _count seen since it was left
    private double? _since;
    private bool _rising;

    /// <summary>The roster is rebuilt between matches; a change has to hold in the new one.</summary>
    internal void NewMatch() => _since = null;

    internal int Update(int humans, double now)
    {
        if (_count is not { } count) { _count = humans; return humans; }
        if (humans == count) { _since = null; return count; }
        bool rising = humans > count;
        if (_since is null || rising != _rising) { _since = now; _rising = rising; _nearest = humans; }
        _nearest = rising ? Math.Min(_nearest, humans) : Math.Max(_nearest, humans);
        if (now - _since.Value < (rising ? riseSeconds : fallSeconds)) return count;
        _count = _nearest;
        _since = null;
        return _nearest;
    }
}

/// <summary>The setup is wrong and trying again cannot help: stops the driver instead of the usual retries.</summary>
internal sealed class BotSetupException(string message) : Exception(message);
