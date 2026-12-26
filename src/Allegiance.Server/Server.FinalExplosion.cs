using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;

namespace Allegiance.Server;

public sealed partial class Server
{
    // Port addition (the owner, 2026-12-25; for every deciding event 2026-12-26). Native shows the result in the moment the last base falls
    // (WinTrek/WinTrek.cpp:11033-11040), so nobody ever sees that base explode. With liveSettings.finalExplosionSeconds the
    // battle runs on for that long first. The result is fixed when the event happens: until it is shown nobody else can win, no
    // draw or clock replaces it, and the beaten side is not eliminated (which would send its pilots out of the battle).
    private sealed record FixedResult(short Winner, string? Reason, Side? Beaten, bool Departed, double At);
    private readonly Dictionary<Mission, FixedResult> _fixedResults = new();
    /// <summary>FS2 — what decided a match whose result is not out yet, and when.</summary>
    private readonly Dictionary<Mission, (FinalEvent What, double At)> _decidedBy = new();

    /// <summary>The result is known: shown already, or waiting for the last explosion to end.</summary>
    private bool ResultKnown(Mission mission) => mission.Stage == MissionStage.Over || _fixedResults.ContainsKey(mission);

    /// <summary>This event won the match for <paramref name="winner"/>.</summary>
    private void WinByEvent(Mission mission, short winner, string reason, FinalEvent what)
    {
        if (mission.IsTraining || ResultKnown(mission)) return;
        double wait = _config.LiveSettings?.FinalExplosionSeconds ?? 0;
        NoteDecided(mission, what, last: wait <= 0);
        if (wait <= 0) { DeclareGameOver(mission, winner, reason); return; }
        _fixedResults.Add(mission, new(winner, reason, null, false, _simNow + wait));
        Console.WriteLine(FormattableString.Invariant($"[gameover] side {winner} has won: {what.Line()}; the result follows in {wait:0.#} s"));
    }

    /// <summary>This event beat a side. When that leaves one side, or allies only, the match is won and the elimination waits;
    /// with other sides still at war it happens at once, as native.</summary>
    /// <param name="departed">The side has no player left (see <see cref="DeactivateSideForPeerDeparture"/>).</param>
    private void EliminateByEvent(Mission mission, Side side, FinalEvent what, bool departed = false)
    {
        if (ResultKnown(mission)) return;
        void Now() { if (departed) DeactivateSideForPeerDeparture(mission, side); else DeactivateSide(mission, side); }

        if (departed && _config.LiveSettings?.DebugMode == true || mission.IsTraining || !EndsWithout(mission, side, out bool certain)) { Now(); return; }
        double wait = _config.LiveSettings?.FinalExplosionSeconds ?? 0;
        bool waits = wait > 0 && certain;
        NoteDecided(mission, what, last: !waits);
        if (!waits)
        {
            Now();
            _decidedBy.Remove(mission);
            return;
        }
        _fixedResults.Add(mission, new(-1, null, side, departed, _simNow + wait));
        Console.WriteLine(FormattableString.Invariant($"[gameover] side {side.Id} is beaten: {what.Line()}; the result follows in {wait:0.#} s"));
    }

    /// <summary>Whether the match is over when this side falls, as CheckForVictoryByInactiveSidesAfterDeactivation judges it.</summary>
    /// <param name="certain">Nobody who joins or leaves can change that. Otherwise (a third side stands empty) the result must not wait.</param>
    private bool EndsWithout(Mission mission, Side side, out bool certain)
    {
        var left = mission.Sides.Where(s => s.Active && s != side).ToArray();
        certain = left.Length <= 1 || left[0].AllyGroup is { } allies && left.All(s => s.AllyGroup == allies);
        return certain || _config.LiveSettings?.DebugMode != true && left.Count(s => SideHasNonGhostPlayers(mission, s.Id)) <= 1;
    }

    private void ShowFixedResults(double now)
    {
        if (_fixedResults.Count == 0) return;
        foreach (var (mission, result) in _fixedResults.ToArray())
            if (!_missions.Contains(mission) || mission.Stage != MissionStage.Started) { _fixedResults.Remove(mission); _decidedBy.Remove(mission); }
            else if (now >= result.At)
            {
                _fixedResults.Remove(mission);
                // These two declare the winner themselves.
                if (result.Beaten is { } side && result.Departed) DeactivateSideForPeerDeparture(mission, side);
                else if (result.Beaten is { } beaten) DeactivateSide(mission, beaten);
                else DeclareGameOver(mission, result.Winner, result.Reason!);
                _decidedBy.Remove(mission);
            }
    }

    private void NoteDecided(Mission mission, FinalEvent what, bool last)
    {
        _decidedBy[mission] = (what, _simNow);
        if (MatchDecidedBy is null && !_config.FinalTape) return;
        var home = HomeOf(mission, what);
        MatchDecidedBy?.Invoke(mission, what, home, last);
        if (_config.FinalTape) TapeDecided(mission, what, home, last);
    }

    /// <summary>FS2 — for the host in the same process; on the simulation thread, with what <see cref="FinalTapeKeeper.Decided"/> takes.</summary>
    internal Action<Mission, FinalEvent, ExportStation?, bool>? MatchDecidedBy { get; set; }

    /// <summary>FS2 — tells the clients what decided the match, directly before its result.</summary>
    private void SendFinalEvent(Mission mission)
    {
        if (!_decidedBy.Remove(mission, out var decided)) return;
        byte[] packet = FedPacket.Pack([(decided.What with { Ago = (float)Math.Max(0, _simNow - decided.At) }).Encode()]);
        foreach (var (to, live) in _peerShips)
            if (ReferenceEquals(live.Ship.Mission, mission)) SendPeer(to, packet);
        Console.WriteLine($"[gameover] decided by: {decided.What.Line()} (sector {decided.What.Sector})");
    }

    private static void CheckFinalExplosion(LiveSettingsConfig? live)
    {
        if (live is { FinalExplosionSeconds: var s } && (!double.IsFinite(s) || s < 0 || s > 30))
            throw new InvalidDataException("liveSettings.finalExplosionSeconds must be finite and in [0, 30]");
    }
}
