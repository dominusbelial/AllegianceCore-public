using System.Globalization;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;

namespace Allegiance.Server;

/// <summary>What was going on when the server corrected a position. The first that fits wins. The first
/// three are the game itself; the last two are what the report is about.</summary>
internal enum CorrectionCause { Launch, Warp, Collision, Connection, None }

/// <summary>
/// MA041 — counts the position corrections of each player in each match, and at the end of the match
/// names the players whose pattern is unusual, with the numbers. Off unless <c>movementReport</c> is
/// true in server.json. It only watches <c>Server.ProcessPeerShipUpdate</c>: no rule, packet or random
/// draw depends on it, and nobody is told or punished. A bad connection looks unusual too, so the line
/// carries delay, loss and silences. Simulation thread only.
/// </summary>
internal sealed class MovementReport
{
    /// <summary>A warp or launch explains a correction for this long, in simulation seconds.</summary>
    internal const double RepositionWindow = 2.0;
    /// <summary>The client does not simulate collisions, so a bump ends in a correction.</summary>
    internal const double CollisionWindow = 1.5;
    /// <summary>More than three missed updates (one every 0.15 s, native Messages.h:226).</summary>
    internal const double GapSeconds = 0.5;
    /// <summary>A silence or a late pose still explains a correction this long after it.</summary>
    internal const double ConnectionWindow = 1.0;
    internal const double LateSeconds = 0.4;
    /// <summary>Corrections closer together than this belong to one burst.</summary>
    internal const double BurstSpacing = 2.0;

    // What counts as unusual. Any one of the three is enough.
    internal const int MinimumCorrections = 10;
    internal const double MinimumShare = 0.02;
    internal const int LongBurst = 10;
    internal const int BigJumps = 3;
    internal const float BigJump = 500f;

    private readonly Dictionary<Mission, Match> _matches = [];

    private sealed class Match
    {
        internal readonly Dictionary<string, Player> Players = new(StringComparer.OrdinalIgnoreCase);
        internal readonly Dictionary<Ship, Player> ByShip = new(ReferenceEqualityComparer.Instance);
    }

    /// <summary>One player in one match. A player who reconnects under the same name continues it.</summary>
    internal sealed class Player(string name, Mission mission)
    {
        internal readonly string Name = name;
        internal readonly Mission Mission = mission;
        internal Ship? Ship;
        /// <summary>The match is over and its line is written.</summary>
        internal bool Closed;

        internal int Accepted, Corrections, Ignored;
        internal int Speed, Distance, Travel;
        internal readonly int[] Causes = new int[5];
        internal int BigUnexplained, Sized;
        internal double SizeSum, SizeMax, SpeedRatioMax;

        internal int Bursts, BurstCount, LargestBurst;
        internal double BurstStart, LastCorrectionAt = double.NegativeInfinity, LargestBurstSeconds;

        internal double DelaySum, DelayMax, CorrectionDelaySum;
        internal int Gaps;
        internal double GapMax;
        internal int LossSamples;
        internal double LossSum, LossMax;
        internal int Answers;
        internal double AnswerSum, AnswerMax;

        internal double LastHeardAt = double.NaN, LastLateAt = double.NegativeInfinity;
        internal double RepositionedAt = double.NegativeInfinity, CollidedAt = double.NegativeInfinity;
        internal double ResetSentAt = double.NaN;

        internal int Judged => Accepted + Corrections;
        /// <summary>Corrections that no launch, warp or collision explains. Only these can be unusual: a
        /// pilot pushing against a rock is corrected again and again.</summary>
        internal int Open => Causes[(int)CorrectionCause.Connection] + Causes[(int)CorrectionCause.None];
        internal bool Unusual => Open >= MinimumCorrections && Open >= MinimumShare * Judged
            || LargestBurst >= LongBurst || BigUnexplained >= BigJumps;
    }

    internal int MatchCount => _matches.Count;

    internal Player For(Player? current, Mission mission, Ship ship, string name)
    {
        if (current is null || current.Closed || !ReferenceEquals(current.Mission, mission))
        {
            if (!_matches.TryGetValue(mission, out var match)) _matches[mission] = match = new();
            if (!match.Players.TryGetValue(name, out current)) match.Players[name] = current = new(name, mission);
            current.LastHeardAt = current.ResetSentAt = double.NaN;      // time away is not a silence
        }
        if (!ReferenceEquals(current.Ship, ship))
        {
            var ships = _matches[mission].ByShip;
            if (current.Ship is { } old) ships.Remove(old);
            ships[ship] = current;
            current.Ship = ship;
        }
        return current;
    }

    /// <summary>The server itself moved the ship: warp, launch, respawn or eject.</summary>
    internal static void Repositioned(Player player, double now)
    {
        player.RepositionedAt = now;
        player.LastHeardAt = player.ResetSentAt = double.NaN;            // docked or in transit, not silent
    }

    internal void Collided(Ship ship, double now)
    {
        if (ship.Mission is { } mission && _matches.TryGetValue(mission, out var match)
            && match.ByShip.TryGetValue(ship, out var player)) player.CollidedAt = now;
    }

    /// <summary>A timed update arrived, whatever becomes of it.</summary>
    internal static void Heard(Player player, double now, bool currentCookie)
    {
        double gap = now - player.LastHeardAt;                           // NaN after a reposition: no gap
        if (gap >= GapSeconds)
        {
            player.Gaps++;
            player.GapMax = Math.Max(player.GapMax, gap);
            player.LastLateAt = now;
        }
        player.LastHeardAt = now;
        // The first update that knows the new cookie answers our reset, so this round trip is measured
        // here and not taken from the client's clock. It is a hint, not proof: a client can wait, and
        // the cookie is a counter that can be guessed.
        if (currentCookie && !double.IsNaN(player.ResetSentAt))
        {
            double answer = now - player.ResetSentAt;
            player.Answers++;
            player.AnswerSum += answer;
            player.AnswerMax = Math.Max(player.AnswerMax, answer);
            player.ResetSentAt = double.NaN;
        }
    }

    /// <summary>The pose was older or newer than the 1.5 s window, or outside the legal area. The
    /// server ignores it without a correction.</summary>
    internal static void Ignored(Player player, double now, float delay)
    {
        player.Ignored++;
        if (delay >= LateSeconds) player.LastLateAt = now;
    }

    internal static void Accepted(Player player, double now, float delay)
    {
        player.Accepted++;
        NoteDelay(player, now, delay);
    }

    internal static CorrectionCause Corrected(Player player, double now, float delay, float distance, float speedRatio,
        bool speed, bool envelope, bool travel, double launchedAt, PeerLink? link)
    {
        player.Corrections++;
        NoteDelay(player, now, delay);
        player.CorrectionDelaySum += delay;
        if (speed) player.Speed++;
        if (envelope) player.Distance++;
        if (travel) player.Travel++;
        if (float.IsFinite(distance))
        {
            player.Sized++;
            player.SizeSum += distance;
            player.SizeMax = Math.Max(player.SizeMax, distance);
        }
        if (speed && float.IsFinite(speedRatio)) player.SpeedRatioMax = Math.Max(player.SpeedRatioMax, speedRatio);

        if (link is { } l)
        {
            player.LossSamples++;
            player.LossSum += l.Loss;
            player.LossMax = Math.Max(player.LossMax, l.Loss);
        }

        var cause = now - launchedAt <= RepositionWindow ? CorrectionCause.Launch
            : now - player.RepositionedAt <= RepositionWindow ? CorrectionCause.Warp
            : now - player.CollidedAt <= CollisionWindow ? CorrectionCause.Collision
            : now - player.LastLateAt <= ConnectionWindow ? CorrectionCause.Connection
            : CorrectionCause.None;
        player.Causes[(int)cause]++;
        if (cause >= CorrectionCause.Connection) NoteBurst(player, now);
        if (cause == CorrectionCause.None && !(distance < BigJump)) player.BigUnexplained++;
        player.ResetSentAt = now;
        return cause;
    }

    private static void NoteBurst(Player player, double now)
    {
        if (now - player.LastCorrectionAt > BurstSpacing)
        {
            player.Bursts++;
            player.BurstCount = 0;
            player.BurstStart = now;
        }
        player.LastCorrectionAt = now;
        if (++player.BurstCount > player.LargestBurst)
        {
            player.LargestBurst = player.BurstCount;
            player.LargestBurstSeconds = now - player.BurstStart;
        }
    }

    private static void NoteDelay(Player player, double now, float delay)
    {
        player.DelaySum += delay;
        player.DelayMax = Math.Max(player.DelayMax, delay);
        if (delay >= LateSeconds) player.LastLateAt = now;
    }

    internal IEnumerable<Player> Players(Mission mission) =>
        _matches.TryGetValue(mission, out var match) ? match.Players.Values : [];

    internal Mission[] Open() => [.. _matches.Keys];

    /// <summary>Close the match: one line per unusual player, then how many were watched.</summary>
    internal List<string> End(Mission mission, long number, Func<string, string> clean)
    {
        var lines = new List<string>();
        if (!_matches.Remove(mission, out var match)) return lines;
        foreach (var player in match.Players.Values) player.Closed = true;
        foreach (var player in match.Players.Values.Where(p => p.Unusual)
            .OrderByDescending(p => p.Causes[(int)CorrectionCause.None]).ThenByDescending(p => p.Corrections)
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
            lines.Add(Line(number, clean(player.Name), player));
        lines.Add(Text($"[movement] match {number}: {match.Players.Count} players watched, {lines.Count} unusual"));
        return lines;
    }

    internal static string Line(long number, string name, Player p)
    {
        int n = p.Corrections;
        string Cause(CorrectionCause cause) => p.Causes[(int)cause].ToString(CultureInfo.InvariantCulture);
        int none = p.Causes[(int)CorrectionCause.None], connection = p.Causes[(int)CorrectionCause.Connection];
        int open = p.Open;
        string gist = none * 2 > open ? "mostly with no known cause"
            : connection * 2 > open ? "mostly while the connection was bad" : "partly while the connection was bad";
        return Text($"[movement] match {number} player '{name}': unusual movement, {gist}. ")
            + Text($"corrections={n} of {p.Judged} updates ({100.0 * n / Math.Max(1, p.Judged):0.0}%), ignored={p.Ignored}; ")
            + Text($"size mean={p.SizeSum / Math.Max(1, p.Sized):0}m max={p.SizeMax:0}m; ")
            + Text($"over speed={p.Speed}{(p.Speed > 0 ? Text($" (up to {p.SpeedRatioMax:0.0}x the limit)") : "")} distance={p.Distance} travel={p.Travel}; ")
            + Text($"bursts={p.Bursts} largest={p.LargestBurst} in {p.LargestBurstSeconds:0.0}s; ")
            + $"after launch={Cause(CorrectionCause.Launch)} warp={Cause(CorrectionCause.Warp)} collision={Cause(CorrectionCause.Collision)} "
            + $"bad connection={Cause(CorrectionCause.Connection)} no known cause={Cause(CorrectionCause.None)}; "
            + Text($"delay mean={1000 * p.DelaySum / Math.Max(1, p.Judged):0}ms at corrections={1000 * p.CorrectionDelaySum / Math.Max(1, n):0}ms max={1000 * p.DelayMax:0}ms; ")
            + (p.Answers > 0 ? Text($"answer to reset mean={1000 * p.AnswerSum / p.Answers:0}ms max={1000 * p.AnswerMax:0}ms; ") : "answer to reset none; ")
            + (p.LossSamples > 0 ? Text($"loss at corrections mean={100 * p.LossSum / p.LossSamples:0.0}% max={100 * p.LossMax:0.0}%; ") : "loss not measured; ")
            + Text($"silences={p.Gaps} longest={p.GapMax:0.0}s");
    }

    private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
