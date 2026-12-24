using System.Globalization;

namespace Allegiance.SinglePlayer.Challenges;

/// <summary>One finished try, and the best one in <c>player.json</c>. Name is there for somebody who reads the file.</summary>
public sealed record ChallengeResult(string Name, bool Reached, double Seconds, int Kills, int Losses)
{
    public static ChallengeResult From(Challenge challenge, ChallengeStatus status) => new(challenge.Name,
        status.Outcome == ChallengeOutcome.Reached, Math.Round(status.Facts.Seconds, 1), status.Facts.YourKills, status.Facts.YourLosses);

    /// <summary>Reaching the goal comes first. Then the faster try, except where the time is the goal or the goal was
    /// missed: there the longer one. Then fewer own losses, then more own kills.</summary>
    public bool Beats(ChallengeResult other, ChallengeGoalType goal)
    {
        if (Reached != other.Reached) return Reached;
        // A held base always takes the full time, so tenths of a second say nothing there.
        double mine = Seconds, theirs = other.Seconds;
        if (Reached && goal == ChallengeGoalType.HoldBase) mine = theirs = 0;
        else if (!Reached) (mine, theirs) = (-mine, -theirs);
        return (mine, Losses, -Kills).CompareTo((theirs, other.Losses, -other.Kills)) < 0;
    }

    public static string Clock(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, Math.Floor(seconds)));
        return time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) : time.ToString(@"m\:ss", CultureInfo.InvariantCulture);
    }

    public string Line => $"{(Reached ? "Reached" : "Not reached")} - {Clock(Seconds)}, {Kills} kill{(Kills == 1 ? "" : "s")}, {Losses} loss{(Losses == 1 ? "" : "es")}";
}

/// <summary>The best results, by <see cref="Challenge.Key"/>.</summary>
public static class ChallengeBook
{
    /// <summary>Keeps <paramref name="result"/> when it is the best so far. True when it was written.</summary>
    public static bool Keep(IDictionary<string, ChallengeResult> best, Challenge challenge, ChallengeResult result)
    {
        if (best.TryGetValue(challenge.Key, out var old) && old is not null && !result.Beats(old, challenge.Goal.Type)) return false;
        best[challenge.Key] = result;
        return true;
    }
}
