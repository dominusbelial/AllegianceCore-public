namespace Allegiance.Tools.McpSpawner;

/// <summary>MA-034 — when a side strikes before the final phase, with how many, and at what.
/// Pure: the caller supplies what the side's own clients have seen and what its pilots carry.</summary>
internal static class EarlyStrikePolicy
{
    /// <summary>How often a side without a strike looks for a target it can destroy.</summary>
    internal const double CheckSeconds = 20;
    /// <summary>A useful wing that stopped growing this long ago goes without the rest.</summary>
    internal const double PatienceSeconds = 45;
    /// <summary>After this long the side goes with any wing that can destroy the base, and stands down if nobody is armed.</summary>
    internal const double PrepareSeconds = 300;
    /// <summary>After this long the armed pilots go back to ordinary duty, and the side looks again.</summary>
    internal const double GiveUpSeconds = 600;
    /// <summary>A pilot that lost its ship on the way to the dock tries again after this long.</summary>
    internal const double RefitRetrySeconds = 25;
    /// <summary>Pause between two strikes. Short, so that the next wave finds the base still damaged.</summary>
    internal const double RegroupSeconds = 15;
    /// <summary>How long released bombers keep attacking before they turn home.</summary>
    internal const double AttackSeconds = 150;
    /// <summary>Time to gather at the target, on top of the planned flight.</summary>
    internal const double GatherSeconds = 240;

    /// <summary>The largest early wing: three in four combat pilots. At least one stays on ordinary duty, which
    /// includes defending home, unless the team has fewer than four.</summary>
    internal static int WingCap(int combatants, int maxWing)
        => Math.Clamp(combatants < 4 ? combatants : combatants - combatants / 4, 1, Math.Max(1, maxWing));

    internal readonly record struct Option(short Station, bool RestartBase, StrikeVolley.Requirement Need);

    /// <summary>Enough to launch without waiting for the rest. Half of a small wing dies before its rounds land, so this
    /// is twice the bombers that would destroy an undefended base, plus one, as far as the side has them.</summary>
    internal static int Useful(StrikeVolley.Requirement need, int cap) => Math.Clamp(2 * need.KillBombers + 1, 1, Math.Max(1, cap));

    /// <summary>A base the wing can destroy in one volley. Bases that leave spare bombers come first, then restart
    /// bases, because losing the last one ends the match (native <c>Allegiance/src/FedSrv/fsmission.cpp:3698-3714</c>),
    /// then the one that needs fewest bombers. Null when every known base is too strong; the side then waits for
    /// better weapons.</summary>
    internal static Option? PickTarget(IEnumerable<Option> known, int cap)
        => known.Where(o => o.Need is { LoadoutCount: > 0, CanKill: true }).OrderByDescending(o => o.Need.KillBombers < cap)
            .ThenByDescending(o => o.RestartBase)
            .ThenBy(o => o.Need.KillBombers).ThenBy(o => o.Station).Select(o => (Option?)o).FirstOrDefault();

    /// <summary>The armed pilots worth sending together. The planner sizes a wing by its weakest member, so one pilot
    /// with a poor weapon could raise the demand beyond the team. <paramref name="kills"/> is what each pilot's own
    /// loadout would need; the answer is the highest of them to accept.</summary>
    internal static int WeakestAccepted(IReadOnlyCollection<int> kills)
        => kills.Distinct().OrderByDescending(k => (double)kills.Count(x => x <= k) / k).ThenBy(k => k).FirstOrDefault();

    /// <summary>P1156b2 — a small side also takes on a base that needs this many runs.</summary>
    internal const int MaxRuns = 2;
    /// <summary>P1156b2 — a kill this recent means one defender fewer for a moment.</summary>
    internal const double OpeningSeconds = 30;

    /// <summary>P1156b2 — one run of several: never asks for more bombers than the side can send.</summary>
    internal static StrikeVolley.Requirement OneRun(StrikeVolley.Requirement need, int cap)
        => need with { KillBombers = Math.Min(need.KillBombers, Math.Max(1, cap)) };

    /// <summary>P1156b2 — the pilots left over fly along as escorts. From eight pilots on, some stay home.</summary>
    internal static int Escorts(int combatants, int bombers) => Math.Max(0, combatants - bombers - combatants / 8);

    /// <param name="ready">Armed, launched pilots with a known route to the target.</param>
    internal static bool ShouldLaunch(bool targetSeen, int ready, StrikeVolley.Requirement need, int cap,
        double secondsSinceGrowth, double secondsPreparing)
    {
        if (!targetSeen || need is not { LoadoutCount: > 0, CanKill: true } || ready < need.KillBombers) return false;
        if (ready >= cap || secondsPreparing >= PrepareSeconds) return true;
        return ready >= Useful(need, cap) && secondsSinceGrowth >= PatienceSeconds;
    }
}
