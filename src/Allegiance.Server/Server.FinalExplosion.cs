using Allegiance.Core.Model;
using Allegiance.Core.Sim;

namespace Allegiance.Server;

public sealed partial class Server
{
    // Port addition (Domingo 2026-12-25). Native shows the result in the moment the last base falls
    // (WinTrek/WinTrek.cpp:11033-11040), so nobody ever sees that base explode. With liveSettings.finalExplosionSeconds the
    // battle runs on for that long first. The result is fixed when the base falls: until it is shown nobody else can win, no
    // draw or clock replaces it, and the beaten side is not eliminated (which would send its pilots out of the battle).
    private readonly Dictionary<Mission, (short Winner, string? Reason, short Beaten, double At)> _fixedResults = new();

    /// <summary>The result is known: shown already, or waiting for the last base to finish exploding.</summary>
    private bool ResultKnown(Mission mission) => mission.Stage == MissionStage.Over || _fixedResults.ContainsKey(mission);

    /// <summary>A base fell and that won the match.</summary>
    private void WinByFallenBase(Mission mission, short winner, string reason)
    {
        double wait = _config.LiveSettings?.FinalExplosionSeconds ?? 0;
        if (wait <= 0 || mission.IsTraining) { DeclareGameOver(mission, winner, reason); return; }
        if (!_fixedResults.TryAdd(mission, (winner, reason, -1, _simNow + wait))) return;
        Console.WriteLine(FormattableString.Invariant($"[gameover] side {winner} has won; the result follows in {wait:0.#} s, after the explosion"));
    }

    /// <summary>A side's last base was destroyed. When that leaves one side, or allies only, the match is won and the
    /// elimination waits; with other sides still at war it happens at once, as native.</summary>
    private void EliminateByFallenBase(Mission mission, Side side)
    {
        double wait = _config.LiveSettings?.FinalExplosionSeconds ?? 0;
        var left = mission.Sides.Where(s => s.Active && s != side).ToArray();
        bool decided = left.Length == 1 || left.Length > 1 && left[0].AllyGroup is { } allies && left.All(s => s.AllyGroup == allies);
        if (wait <= 0 || !decided) { DeactivateSide(mission, side); return; }
        _fixedResults[mission] = (-1, null, side.Id, _simNow + wait);
        Console.WriteLine(FormattableString.Invariant($"[gameover] side {side.Id} lost its last base; the result follows in {wait:0.#} s, after the explosion"));
    }

    private void ShowFixedResults(double now)
    {
        if (_fixedResults.Count == 0) return;
        foreach (var (mission, result) in _fixedResults.ToArray())
            if (!_missions.Contains(mission) || mission.Stage != MissionStage.Started) _fixedResults.Remove(mission);
            else if (now >= result.At)
            {
                _fixedResults.Remove(mission);
                if (result.Reason is { } reason) DeclareGameOver(mission, result.Winner, reason);
                else DeactivateSide(mission, mission.Sides.First(s => s.Id == result.Beaten));      // declares the winner itself
            }
    }

    private static void CheckFinalExplosion(LiveSettingsConfig? live)
    {
        if (live is { FinalExplosionSeconds: var s } && (!double.IsFinite(s) || s < 0 || s > 30))
            throw new InvalidDataException("liveSettings.finalExplosionSeconds must be finite and in [0, 30]");
    }
}
