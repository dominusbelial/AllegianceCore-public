using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;

namespace Allegiance.Server;

public sealed partial class Server
{
    /// <summary>MA041 — null unless <c>movementReport</c> is set.</summary>
    private MovementReport? _movement;
    internal MovementReport? TestMovementReport => _movement;

    private void OpenMovementReport()
    {
        if (!_config.MovementReport) return;
        _movement = new();
        Console.WriteLine("[boot] movement report = on (MA041; one line per player with unusual movement at the end of a match)");
    }

    /// <summary>The record of a peer that flies its own ship, or null when the report is off.</summary>
    private MovementReport.Player? NoteMovementHeard(ConnectionId from, Ship ship, PeerShipUpdate pu, bool currentCookie)
    {
        if (_movement is null || ship.Mission is not { } mission) return null;
        pu.Movement = _movement.For(pu.Movement, mission, ship, _peerNames.GetValueOrDefault(from) ?? ship.Name ?? "");
        MovementReport.Heard(pu.Movement, _simNow, currentCookie);
        return pu.Movement;
    }

    private void NoteMovementCollision(Ship party1, Ship? party2)
    {
        if (_movement is null) return;
        _movement.Collided(party1, _simNow);
        if (party2 is not null) _movement.Collided(party2, _simNow);
    }

    private void EndMovementMatch(Mission mission)
    {
        if (_movement is null) return;
        long number;
        lock (_matchups) number = _matchups.TryGetValue(mission, out var matchup) ? matchup.Number : 0;
        foreach (string line in _movement.End(mission, number, name => ConsoleText(name))) Console.WriteLine(line);
    }

    private void ShutdownMovementReport()
    {
        if (_movement is null) return;
        foreach (var mission in _movement.Open()) EndMovementMatch(mission);
        _movement = null;
    }
}
