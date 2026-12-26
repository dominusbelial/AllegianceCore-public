using System.Runtime.CompilerServices;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;

namespace Allegiance.Server;

/// <summary>AP1D — the AI pilot online (port-only, <c>allowAiPilot</c>, default off). The client asks, the server decides, tells the
/// game whose ship the AI flies, and keeps what the AI does out of the person's statistics. The player stays a person in everything
/// else: the seat, the command, the team balance and the bots' view.</summary>
public sealed partial class Server
{
    private const double AiPilotListSeconds = 0.25;   // a client that switches all the time costs others four messages a second

    /// <summary>What the AI did with one player's ship in this match.</summary>
    internal sealed class AiPilotShare
    {
        internal double Seconds;
        internal int Kills, Deaths, Ejections, Rescues, TechsRecovered, Artifacts, Flags, WarpsSpotted, AsteroidsSpotted, HighValueTargetsSpotted;
        internal float MinerKills, BuilderKills, LayerKills, CarrierKills, PlayerKills, BaseKills, BaseCaptures, Repair;

        internal static AiPilotShare Of(PlayerScore s) => new()
        {
            Kills = s.Kills, Deaths = s.Deaths, Ejections = s.Ejections, Rescues = s.Rescues, TechsRecovered = s.TechsRecovered,
            Artifacts = s.Artifacts, Flags = s.Flags, WarpsSpotted = s.WarpsSpotted, AsteroidsSpotted = s.AsteroidsSpotted,
            HighValueTargetsSpotted = s.HighValueTargetsSpotted, MinerKills = s.MinerKills, BuilderKills = s.BuilderKills,
            LayerKills = s.LayerKills, CarrierKills = s.CarrierKills, PlayerKills = s.PlayerKills, BaseKills = s.BaseKills,
            BaseCaptures = s.BaseCaptures, Repair = s.Repair,
        };

        /// <summary>Adds what happened between two looks at a score. A score that was reset in between counts from zero.</summary>
        internal void Add(AiPilotShare from, AiPilotShare to, double seconds)
        {
            static int I(int a, int b) => b >= a ? b - a : b;
            static float F(float a, float b) => b >= a ? b - a : b;
            Seconds += Math.Max(0, seconds);
            Kills += I(from.Kills, to.Kills); Deaths += I(from.Deaths, to.Deaths); Ejections += I(from.Ejections, to.Ejections);
            Rescues += I(from.Rescues, to.Rescues); TechsRecovered += I(from.TechsRecovered, to.TechsRecovered);
            Artifacts += I(from.Artifacts, to.Artifacts); Flags += I(from.Flags, to.Flags);
            WarpsSpotted += I(from.WarpsSpotted, to.WarpsSpotted); AsteroidsSpotted += I(from.AsteroidsSpotted, to.AsteroidsSpotted);
            HighValueTargetsSpotted += I(from.HighValueTargetsSpotted, to.HighValueTargetsSpotted);
            MinerKills += F(from.MinerKills, to.MinerKills); BuilderKills += F(from.BuilderKills, to.BuilderKills);
            LayerKills += F(from.LayerKills, to.LayerKills); CarrierKills += F(from.CarrierKills, to.CarrierKills);
            PlayerKills += F(from.PlayerKills, to.PlayerKills); BaseKills += F(from.BaseKills, to.BaseKills);
            BaseCaptures += F(from.BaseCaptures, to.BaseCaptures); Repair += F(from.Repair, to.Repair);
        }

        /// <summary>The person's own part of a finished score, for the career.</summary>
        internal PlayerScore Without(PlayerScore s, float[] constants)
        {
            var own = new PlayerScore
            {
                Rank = s.Rank, CombatRating = s.CombatRating, RankRatio = s.RankRatio, Win = s.Win, Lose = s.Lose, Assists = s.Assists,
                CommandWin = s.CommandWin, CommandLose = s.CommandLose, CommandCredit = s.CommandCredit, TimeCommanded = s.TimeCommanded,
                TimePlayed = Math.Max(0, s.TimePlayed - (float)Seconds),
                Kills = Math.Max(0, s.Kills - Kills), Deaths = Math.Max(0, s.Deaths - Deaths), Ejections = Math.Max(0, s.Ejections - Ejections),
                Rescues = Math.Max(0, s.Rescues - Rescues), TechsRecovered = Math.Max(0, s.TechsRecovered - TechsRecovered),
                Artifacts = Math.Max(0, s.Artifacts - Artifacts), Flags = Math.Max(0, s.Flags - Flags),
                WarpsSpotted = Math.Max(0, s.WarpsSpotted - WarpsSpotted), AsteroidsSpotted = Math.Max(0, s.AsteroidsSpotted - AsteroidsSpotted),
                HighValueTargetsSpotted = Math.Max(0, s.HighValueTargetsSpotted - HighValueTargetsSpotted),
                MinerKills = Math.Max(0, s.MinerKills - MinerKills), BuilderKills = Math.Max(0, s.BuilderKills - BuilderKills),
                LayerKills = Math.Max(0, s.LayerKills - LayerKills), CarrierKills = Math.Max(0, s.CarrierKills - CarrierKills),
                PlayerKills = Math.Max(0, s.PlayerKills - PlayerKills), BaseKills = Math.Max(0, s.BaseKills - BaseKills),
                BaseCaptures = Math.Max(0, s.BaseCaptures - BaseCaptures), Repair = Math.Max(0, s.Repair - Repair),
            };
            own.CalculateScore(constants);
            if (own.CommandCredit) own.Score = Math.Max(own.Score, s.Score);   // the commander's score is for the command, not for flying
            return own;
        }
    }

    private sealed record AiPilotFlight(Mission Mission, PlayerScore Score, AiPilotShare Before, double Since);

    private readonly Dictionary<ConnectionId, AiPilotFlight> _aiPilots = new();
    private readonly Dictionary<ConnectionId, ushort> _aiPilotNumbers = new();
    private readonly Dictionary<ConnectionId, (Mission Mission, short[] Ships, bool Flying)> _aiPilotsSent = new();
    // Kept with the score, so it survives a lost connection exactly as long as the score does.
    private readonly ConditionalWeakTable<PlayerScore, AiPilotShare> _aiPilotShares = new();
    private double _aiPilotsNext;

    internal bool AiFlies(short shipId) => _aiPilots.Keys.Any(p => _peerShips.TryGetValue(p, out var live) && live.Ship.Id == shipId);

    private void HandleAiPilots(ConnectionId from, AiPilots wish)
    {
        var mission = ConnectionMission(from);
        if (mission is null) return;
        _aiPilotNumbers[from] = wish.Number;
        if (wish.Flying && MayFlyByAi(from, mission, out var live))
        {
            if (!_aiPilots.ContainsKey(from))
            {
                _aiPilots[from] = new(mission, live.PlayerScore, AiPilotShare.Of(live.PlayerScore), _simNow);
                if (_playSessions.TryGetValue(from, out var session))
                    session.Match.Bots.Add(session.Callsign + Allegiance.Core.Identity.BotPilotNames.Ending);
                Console.WriteLine($"[ai-pilot] {from} ship {live.Ship.Id}: the AI flies");
            }
        }
        else if (wish.Flying) Console.WriteLine($"[ai-pilot] {from}: refused ({(_config.AllowAiPilot ? "no seat in a running match" : "allowAiPilot is off")})");
        else StopAiPilot(from);
        if (_config.AllowAiPilot) SendAiPilots(from, mission, AiPilotShips(mission), answer: true);
        else SendPeer(from, FedPacket.Pack([new AiPilots { Number = wish.Number }.Encode()]));
    }

    private bool MayFlyByAi(ConnectionId peer, Mission mission, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out LiveShip? live)
    {
        live = null;
        return _config.AllowAiPilot && mission.Stage == MissionStage.Started && _peerShips.TryGetValue(peer, out live)
            && ReferenceEquals(live.Ship.Mission, mission) && live.Ship.SideId is >= 0;
    }

    /// <summary>The person has the ship again, or is gone. What the AI did since the hand-over is booked as the AI's.</summary>
    private void StopAiPilot(ConnectionId peer)
    {
        if (!_aiPilots.Remove(peer, out var flight)) return;
        var after = AiPilotShare.Of(flight.Score);
        double seconds = _simNow - flight.Since;
        _aiPilotShares.GetValue(flight.Score, _ => new()).Add(flight.Before, after, seconds);
        if (_playSessions.TryGetValue(peer, out var session)) session.Ai.Add(flight.Before, after, seconds);
        Console.WriteLine($"[ai-pilot] {peer}: the AI no longer flies ({seconds:F0} s)");
    }

    private void StopAiPilots(Mission mission)
    {
        foreach (var peer in _aiPilots.Where(p => ReferenceEquals(p.Value.Mission, mission)).Select(p => p.Key).ToArray()) StopAiPilot(peer);
    }

    /// <summary>The score that goes to the person's career: without the AI's part. The shares end with the match.</summary>
    private PlayerScore CareerScoreOf(PlayerScore score, Mission mission)
    {
        if (!_aiPilotShares.TryGetValue(score, out var share)) return score;
        _aiPilotShares.Remove(score);   // the same score object goes on into the next match
        return share.Without(score, mission.Core.Constants.FloatConstants);
    }

    private void ForgetAiPilot(ConnectionId peer)
    {
        StopAiPilot(peer);
        _aiPilotNumbers.Remove(peer);
        _aiPilotsSent.Remove(peer);
    }

    /// <summary>Once a tick, only when allowed: ends what may not go on, and tells everybody in a game when its list changed.</summary>
    private void BroadcastAiPilots()
    {
        if (_aiPilots.Count > 0)
            foreach (var (peer, flight) in _aiPilots.ToArray())
                if (!ReferenceEquals(ConnectionMission(peer), flight.Mission) || !MayFlyByAi(peer, flight.Mission, out var live)
                    || !ReferenceEquals(live.PlayerScore, flight.Score)) StopAiPilot(peer);
        if (_simNow < _aiPilotsNext) return;
        bool sent = false;
        var lists = new Dictionary<Mission, short[]>();
        foreach (var peer in _peerShips.Keys.Concat(_pendingSideSelect.Keys))
        {
            if (_botAuthenticated.Contains(peer) || ConnectionMission(peer) is not { } mission) continue;
            if (!lists.TryGetValue(mission, out var ships)) lists[mission] = ships = AiPilotShips(mission);
            sent |= SendAiPilots(peer, mission, ships);
        }
        if (sent) _aiPilotsNext = _simNow + AiPilotListSeconds;
    }

    private void SendAiPilotsAtLogon(ConnectionId peer)
    {
        if (_config.AllowAiPilot && !_botAuthenticated.Contains(peer) && ConnectionMission(peer) is { } mission)
            SendAiPilots(peer, mission, AiPilotShips(mission));
    }

    private bool SendAiPilots(ConnectionId peer, Mission mission, short[] ships, bool answer = false)
    {
        bool flying = _aiPilots.ContainsKey(peer);
        if (!answer && _aiPilotsSent.TryGetValue(peer, out var sent) && ReferenceEquals(sent.Mission, mission) && sent.Flying == flying
            && sent.Ships.AsSpan().SequenceEqual(ships)) return false;
        _aiPilotsSent[peer] = (mission, ships, flying);
        SendPeer(peer, FedPacket.Pack([new AiPilots { Allowed = true, Flying = flying, Number = _aiPilotNumbers.GetValueOrDefault(peer), ShipIds = ships }.Encode()]));
        return true;
    }

    private short[] AiPilotShips(Mission mission) => _aiPilots.Count == 0 ? [] :
        [.. _aiPilots.Where(p => ReferenceEquals(p.Value.Mission, mission) && _peerShips.ContainsKey(p.Key)).Select(p => _peerShips[p.Key].Ship.Id).Order()];
}
