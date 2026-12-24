using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;

namespace Allegiance.Server;

/// <summary>P1170 — tells an infected pilot (P1189: or one who is being cured), and nobody else, how full their meter is:
/// <see cref="InfectionUpdate"/> (223), at most five times a second while it changes and once when it ends.
/// Runs only when a zombie game is configured.</summary>
public sealed partial class Server
{
    private const double InfectionSendSeconds = 0.2;

    private readonly record struct InfectionSent(Ship Ship, byte Level, bool Holding, bool Carried, bool Cure, short Hive, double At);

    private readonly Dictionary<ConnectionId, InfectionSent> _infectionSent = new();
    private readonly Dictionary<Ship, InfectionEnd> _infectionEnds = new(ReferenceEqualityComparer.Instance);

    private void BroadcastInfection()
    {
        foreach (var peer in _infectionSent.Keys)
            if (!_peerShips.ContainsKey(peer)) _infectionSent.Remove(peer);   // allowed while enumerating
        // A gunner's own ship is the seat, which is immune: only the pilot has a meter to send.
        foreach (var (peer, live) in _peerShips) SendInfection(peer, live.Ship);
        _infectionEnds.Clear();
    }

    /// <summary>The full reading goes out before <see cref="InfectionFilled"/>, so the pilot's client knows
    /// which side they are about to join before any change of side reaches it.</summary>
    private void SendFullInfection(Ship victim)
    {
        foreach (var (peer, live) in _peerShips)
            if (ReferenceEquals(live.Ship, victim)) { SendInfection(peer, victim, now: true); return; }
    }

    private void SendInfection(ConnectionId peer, Ship ship, bool now = false)
    {
        bool known = _infectionSent.TryGetValue(peer, out var sent);
        if (known && !ReferenceEquals(sent.Ship, ship)) { EndInfection(peer, sent.Ship); known = false; }
        var state = InfectionOf(ship);
        if (state.Level <= 0)
        {
            if (known) EndInfection(peer, ship);
            return;
        }
        var next = new InfectionSent(ship, InfectionUpdate.Percent(state.Level), state.Holding, IsCarrying(ship), state.Cure, state.HiveSideId, _simNow);
        if (known && (next with { At = sent.At } == sent || (!now && _simNow - sent.At < InfectionSendSeconds - 1e-6))) return;
        _infectionSent[peer] = next;
        SendPeer(peer, FedPacket.Pack([new InfectionUpdate
        {
            ShipId = ship.Id, LevelPercent = next.Level, Holding = next.Holding, Carried = next.Carried, Cure = next.Cure, HiveSideId = next.Hive,
            HoldPercent = InfectionUpdate.Percent(state.HoldAt),
        }.Encode()]));
    }

    private void EndInfection(ConnectionId peer, Ship ship)
    {
        _infectionSent.Remove(peer);
        SendPeer(peer, FedPacket.Pack([new InfectionUpdate
        {
            ShipId = ship.Id,
            Reason = !_infectionEnds.TryGetValue(ship, out var why) ? InfectionReason.MatchOver : why switch
            {
                InfectionEnd.Docked => InfectionReason.Docked,
                InfectionEnd.Death => InfectionReason.Death,
                InfectionEnd.Faded => InfectionReason.Faded,
                _ => InfectionReason.ShipChanged,
            },
        }.Encode()]));
    }
}
