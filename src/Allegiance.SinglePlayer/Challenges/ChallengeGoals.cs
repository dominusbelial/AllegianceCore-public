using System.Globalization;

namespace Allegiance.SinglePlayer.Challenges;

public enum ChallengeGoalType { Win, HoldBase, DestroyStation, Kills, Money }
public enum ChallengeStation { Home, Any }

/// <summary>What a challenge asks for. Two conditions can be added to every goal: your own kills, and a limit on your
/// own losses.</summary>
public sealed record ChallengeGoal(ChallengeGoalType Type)
{
    /// <summary>hold-base: how long.</summary>
    public double Minutes { get; init; }
    /// <summary>destroy-station: the base the enemy starts with, or any enemy base.</summary>
    public ChallengeStation Station { get; init; }
    /// <summary>kills and money: how many.</summary>
    public int Count { get; init; }
    /// <summary>You must destroy at least this many enemy ships yourself.</summary>
    public int YourKills { get; init; }
    /// <summary>You may lose at most this many ships. Null: no limit.</summary>
    public int? YourLosses { get; init; }
}

/// <summary>
/// MA-037 — the one place that says which goals exist: their names in a file, what they need, their words on screen
/// (<see cref="Sentence"/>) and when they are reached or missed (<see cref="ChallengeJudge"/>). A goal reads the match
/// and never changes it. A new goal is a row here, a sentence and a case in the judge.
/// </summary>
public static class ChallengeGoals
{
    public sealed record Kind(ChallengeGoalType Type, string Name, string Meaning, string[] Fields);

    public static readonly Kind[] All =
    [
        new(ChallengeGoalType.Win, "win", "your side wins the match", []),
        new(ChallengeGoalType.HoldBase, "hold-base", "your starting base still stands, and is still yours, after \"minutes\"", ["minutes"]),
        new(ChallengeGoalType.DestroyStation, "destroy-station", "the enemy loses its starting base (\"station\": \"home\") or any base (\"any\")", ["station"]),
        new(ChallengeGoalType.Kills, "kills", "your side destroys \"count\" enemy ships", ["count"]),
        new(ChallengeGoalType.Money, "money", "you have \"count\" credits in your own account", ["count"]),
    ];

    public static Kind Of(ChallengeGoalType type) => All.First(k => k.Type == type);

    /// <summary>The goal in plain words, without the conditions.</summary>
    public static string Short(ChallengeGoal goal) => goal.Type switch
    {
        ChallengeGoalType.Win => "Win the match",
        ChallengeGoalType.HoldBase => "Keep your starting base",
        ChallengeGoalType.DestroyStation => goal.Station == ChallengeStation.Home ? "Take out the enemy's starting base" : "Take out an enemy base",
        ChallengeGoalType.Kills => $"Your side destroys {Count(goal.Count, "ship")}",
        ChallengeGoalType.Money => string.Create(CultureInfo.InvariantCulture, $"Have {goal.Count} credits in your own account"),
        _ => throw new ArgumentOutOfRangeException(nameof(goal)),
    };

    /// <summary>The whole goal as one sentence, with its time and conditions.</summary>
    public static string Sentence(Challenge challenge)
    {
        var goal = challenge.Goal;
        string text = Short(goal);
        if (goal.Type == ChallengeGoalType.HoldBase) text += $" for {Minutes(goal.Minutes)}";
        else if (challenge.TimeLimitMinutes is { } limit) text += $" within {Minutes(limit)}";
        if (goal.YourKills > 0) text += $", and destroy {Count(goal.YourKills, "ship")} yourself";
        if (goal.YourLosses is { } losses) text += losses == 0 ? ", without losing your ship" : $", losing at most {Count(losses, "ship")} yourself";
        return text + ".";
    }

    private static string Minutes(double value) => string.Create(CultureInfo.InvariantCulture, $"{value:0.##} minute{(value == 1 ? "" : "s")}");
    private static string Count(int n, string what) => string.Create(CultureInfo.InvariantCulture, $"{n} {what}{(n == 1 ? "" : "s")}");
}

/// <summary>What the judge may know: only things the local match already keeps. Side 0 is yours.</summary>
public readonly record struct ChallengeFacts(double Seconds)
{
    public bool Over { get; init; }
    /// <summary>The native result once <see cref="Over"/>. Null is a draw.</summary>
    public short? Winner { get; init; }
    /// <summary>Your starting base was destroyed or captured.</summary>
    public bool HomeLost { get; init; }
    public bool EnemyHomeLost { get; init; }
    /// <summary>Enemy bases destroyed or captured since the start, whoever did it.</summary>
    public int EnemyBasesLost { get; init; }
    public int SideKills { get; init; }
    public int SideLosses { get; init; }
    public int YourKills { get; init; }
    public int YourLosses { get; init; }
    public int YourMoney { get; init; }
}

public enum ChallengeOutcome { Running, Reached, Missed }

/// <summary>The judge's last word on one match.</summary>
public sealed record ChallengeStatus(ChallengeOutcome Outcome, string Reason, ChallengeFacts Facts, double? SecondsLeft)
{
    public bool Decided => Outcome != ChallengeOutcome.Running;
}

/// <summary>
/// MA-037 — judges one match. Feed it facts in time order; the first decision is final. It has no way to act on the
/// match, so the rules stay native.
/// </summary>
public sealed class ChallengeJudge(Challenge challenge)
{
    private bool _done;
    public ChallengeStatus Status { get; private set; } = new(ChallengeOutcome.Running, "", default, Limit(challenge));

    private static double? Limit(Challenge c) => (c.Goal.Type == ChallengeGoalType.HoldBase ? c.Goal.Minutes : c.TimeLimitMinutes) * 60;

    public ChallengeStatus Observe(in ChallengeFacts facts)
    {
        if (Status.Decided) return Status;
        var (outcome, reason) = Judge(facts);
        double? left = Limit(challenge) is { } limit ? Math.Max(0, limit - facts.Seconds) : null;
        return Status = new(outcome, reason, facts, left);
    }

    private (ChallengeOutcome, string) Judge(in ChallengeFacts f)
    {
        var goal = challenge.Goal;
        if (goal.YourLosses is { } most && f.YourLosses > most) return Missed("You lost too many ships.");
        bool kills = f.YourKills >= goal.YourKills;
        bool time = Limit(challenge) is { } limit && f.Seconds >= limit;
        bool won = f.Over && f.Winner == 0;

        if (goal.Type == ChallengeGoalType.HoldBase)
        {
            if (f.HomeLost) return Missed("Your starting base was lost.");
            // Nobody is left to attack the base once your side has won.
            if (!time && !won) return f.Over ? Missed("The match ended before the time was up.") : Running;
            return kills ? Reached("Your starting base still stands.") : Missed("The base stands, but you needed more kills of your own.");
        }

        // A base that fell or a kill that counted stays done while you still need your own kills.
        _done |= goal.Type switch
        {
            ChallengeGoalType.Win => won,
            ChallengeGoalType.DestroyStation => goal.Station == ChallengeStation.Home ? f.EnemyHomeLost : f.EnemyBasesLost > 0,
            ChallengeGoalType.Kills => f.SideKills >= goal.Count,
            ChallengeGoalType.Money => f.YourMoney >= goal.Count,
            _ => throw new InvalidOperationException($"No judge for {goal.Type}"),
        };
        if (_done && kills) return Reached(goal.Type switch
        {
            ChallengeGoalType.Win => "Your side won the match.",
            ChallengeGoalType.DestroyStation => goal.Station == ChallengeStation.Home ? "The enemy's starting base is gone." : "An enemy base is gone.",
            ChallengeGoalType.Kills => "Your side has the kills.",
            _ => "The credits are in your account.",
        });
        if (f.Over) return Missed(_done ? "The match ended before you had enough kills of your own."
            : goal.Type != ChallengeGoalType.Win ? "The match ended before the goal was reached."
            : f.Winner is null ? "The match ended in a draw." : "The enemy won the match.");
        if (time) return Missed(_done ? "Time is up, and you needed more kills of your own." : "Time is up.");
        return Running;
    }

    private static readonly (ChallengeOutcome, string) Running = (ChallengeOutcome.Running, "");
    private static (ChallengeOutcome, string) Reached(string why) => (ChallengeOutcome.Reached, why);
    private static (ChallengeOutcome, string) Missed(string why) => (ChallengeOutcome.Missed, why);
}
