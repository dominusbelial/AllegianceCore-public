using Allegiance.Core.Identity;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;

namespace Allegiance.Server;

public sealed partial class Server
{
    /// <summary>Embedded host lifetime ends with the player. Native removes players with
    /// QSR_ServerShutdown before destruction (FedSrv/fsmission.cpp:281-283).</summary>
    public void EndLanHost()
    {
        if (!RequireLanListeners || _shutdown) return;
        CompleteBroadcastSnapshot();
        FlushBroadcastSnapshots();
        foreach (var peer in _peerShips.ToArray())
        {
            SendPeer(peer.Key, FedPacket.Pack([new QuitMission
            {
                ShipId = peer.Value.Ship.Id, Reason = QuitSideReason.ServerShutdown,
                Message = "The host ended the LAN game."
            }.Encode()]));
            _tickHashes?.PeerClosing(peer.Key.Value);   // RS-H04 — close order in the offer digest
            AfterQueuedSends(() => _host.Transport!.ClosePeerAfterFlush(peer.Key));
        }
    }

    /// <summary>HO1 — bytes sent to other computers since the start.</summary>
    internal long BytesToOthers => _host?.Transport?.BytesToOthers ?? 0;

    /// <summary>HO1 — how long this match has run; 0 before its start.</summary>
    internal double MatchSeconds(Mission mission) => _gameStartedAt.TryGetValue(mission, out double start) ? _simNow - start : 0;

    /// <summary>HO1 — for the person who hosts. Under the host's tick lock. A bot is one of this computer's own connections with a bot's name:
    /// a guest who calls himself like a bot is still a person.</summary>
    internal HostedMatch DescribeHostedMatch()
    {
        var mission = Missions[0];
        var people = new List<HostedPerson>();
        int bots = 0;
        void Count(ConnectionId peer, string name, string? side)
        {
            if (BotNameRules.IsBot(_config.PlayLog.BotNames, name) && _host.Transport?.IsPeerLoopback(peer) == true) bots++;
            else people.Add(new(new string([.. name.Select(c => char.IsControl(c) ? '?' : c)]), side));
        }
        foreach (var (peer, live) in _peerShips) Count(peer, live.Ship.Name ?? "", mission.Sides.FirstOrDefault(s => s.Id == live.Ship.SideId)?.Name);
        foreach (var (peer, waiting) in _pendingSideSelect) Count(peer, waiting.Request.CharacterName ?? "", null);
        return new(mission.Stage, MatchSeconds(mission), bots, people, _timeScale);
    }
}

/// <summary>HO1 — somebody in a hosted game. No side yet: still choosing one.</summary>
public sealed record HostedPerson(string Name, string? Side);

/// <summary>HO1 — a hosted game at one moment.</summary>
/// <param name="Speed">1, or less while the server slows the game down to keep up.</param>
public sealed record HostedMatch(MissionStage Stage, double Seconds, int Bots, IReadOnlyList<HostedPerson> People, double Speed);
