using Allegiance.Core.Model;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;

namespace Allegiance.Server;

/// <summary>P1156 — Humans vs AI (port-only, <c>games[].humansVsAi</c>). The rule judges requests only: a move the
/// server makes itself (<see cref="TryJoinSide"/>, conversion, the seats kept for the next match) is never refused.</summary>
public sealed partial class Server
{
    /// <summary>True when this requester may not ask for this side. Native has the same rule for its drone games: only
    /// the bot login may join team 0 (FedSrv/FedSrv.CPP:6676-6688). A name never counts. Every side but the human one
    /// is closed, so a team the host adds in the lobby is no way around it.</summary>
    private bool BotsOnlySide(GameConfig game, short sideId, ConnectionId? requester, Mission? mission = null, string? name = null) =>
        game.HumansVsAi is { } mode && sideId != mode.HumanSide
        && !(requester is { } conn && _botAuthenticated.Contains(conn))
        && !(mission is not null && HiveSeatOf(mission, requester, name) == sideId);   // P1168b: a converted pilot comes back to the hive

    private readonly Dictionary<ConnectionId, (Mission Mission, short[] Ships)> _botLoginsSent = new();
    private bool _humansVsAi;

    /// <summary>P1156b — tells the logged-in bots of a Humans vs AI game which ships are theirs
    /// (<see cref="BotLogins"/>), whenever that changes. Nobody else gets it. A bot that has logged on but has no seat
    /// yet is listed too, so it never looks like a human in between; so is one whose lost connection may still resume.</summary>
    private void BroadcastBotLogins()
    {
        foreach (var peer in _botLoginsSent.Keys)
            if (!_botAuthenticated.Contains(peer)) _botLoginsSent.Remove(peer);   // allowed while enumerating
        var lists = new Dictionary<Mission, short[]>();
        foreach (var peer in _botAuthenticated)
            if (ConnectionMission(peer) is { } mission)
            {
                if (!lists.TryGetValue(mission, out var ships)) lists[mission] = ships = BotLoginShips(mission);
                SendBotLogins(peer, mission, ships);
            }
    }

    /// <summary>At logon, before SIDE_ROSTER: a driver that has the roster but not this list knows that the server
    /// did not take it for a bot.</summary>
    private void SendBotLoginsAtLogon(ConnectionId peer)
    {
        if (_humansVsAi && _botAuthenticated.Contains(peer) && ConnectionMission(peer) is { } mission)
            SendBotLogins(peer, mission, BotLoginShips(mission));
    }

    private void SendBotLogins(ConnectionId peer, Mission mission, short[] ships)
    {
        if (GameSettingsSafe(mission).HumansVsAi is null) return;
        if (_botLoginsSent.TryGetValue(peer, out var sent) && ReferenceEquals(sent.Mission, mission) && sent.Ships.AsSpan().SequenceEqual(ships)) return;
        _botLoginsSent[peer] = (mission, ships);
        SendPeer(peer, FedPacket.Pack([new BotLogins { ShipIds = ships }.Encode()]));
    }

    private short[] BotLoginShips(Mission mission) =>
    [
        .. _botAuthenticated.Where(p => ReferenceEquals(ConnectionMission(p), mission))
            .Select(p => _peerShips.TryGetValue(p, out var live) ? live.Ship.Id : _pendingSideSelect[p].ShipId)
            .Concat(_parkedShips.Values.Where(p => p.BotLogin && ReferenceEquals(p.Live.Ship.Mission, mission)).Select(p => p.Live.Ship.Id))
            .Distinct().Order(),
    ];

    private void ValidateHumansVsAi()
    {
        _humansVsAi = _config.Games.Any(g => g.HumansVsAi is not null);
        foreach (var game in _config.Games)
            if (game.HumansVsAi is { } mode)
            {
                mode.Validate(game, _config.BotAuthenticationSecret);
                Console.WriteLine($"[boot] humansVsAi human={mode.HumanSide} ai={mode.AiSide}{(mode.Difficulty is { } level ? $" difficulty={level}" : "")}");
            }
    }
}
