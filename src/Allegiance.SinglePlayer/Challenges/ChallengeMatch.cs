using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Srv = Allegiance.Server.Server;

namespace Allegiance.SinglePlayer.Challenges;

/// <summary>
/// MA-037 — watches one local match for its challenge: takes the facts a few times a second under the host's tick
/// lock and hands them to the judge. It reads the match and never writes to it.
/// </summary>
internal sealed class ChallengeMatch
{
    internal const double SampleSeconds = .25;
    private const short You = 0, Enemy = 1;
    private readonly string _pilot;
    private readonly ChallengeJudge _judge;
    private Mission? _mission;
    private Station[] _yourHomes = [], _enemyHomes = [];
    private readonly HashSet<Station> _enemyBases = [];
    private double _started, _next;
    private ChallengeStatus _status;

    internal ChallengeMatch(Challenge challenge, string pilot, string startCode)
    {
        Challenge = challenge;
        _pilot = pilot;
        StartCode = startCode;
        _judge = new(challenge);
        _status = _judge.Status;
    }

    internal Challenge Challenge { get; }
    /// <summary>See <see cref="ChallengeStart"/>.</summary>
    internal string StartCode { get; }
    /// <summary>The newest judgement; read from any thread.</summary>
    internal ChallengeStatus Status => Volatile.Read(ref _status);
    /// <summary>Every sample, for the unattended runs: the facts and the pilots of your side.</summary>
    internal Action<ChallengeFacts, Srv.PilotTally[]>? Sampled;

    /// <summary>After a tick, under the tick lock.</summary>
    internal void AfterTick(Srv server)
    {
        if (_mission is null)
        {
            // A match that ended before anybody could play was replaced; the challenge is the first one that starts.
            if (server.Missions[0] is not { Stage: MissionStage.Started } mission) return;
            _mission = mission;
            _started = server.SimNow;
            _yourHomes = Homes(mission, You);
            _enemyHomes = Homes(mission, Enemy);
        }
        if (server.SimNow < _next || _mission.Stage != MissionStage.Started) return;
        _next = server.SimNow + SampleSeconds;
        Look(server, over: false, null);
    }

    /// <summary>The server decided a match, before it puts the next one in its place.</summary>
    internal void Decided(Srv server, Mission mission, short? winner)
    {
        if (ReferenceEquals(mission, _mission)) Look(server, over: true, winner);
    }

    private void Look(Srv server, bool over, short? winner)
    {
        var mission = _mission!;
        foreach (var sector in mission.Sectors)
            foreach (var station in sector.StationRuntimes)
                if (station.SideId == Enemy && !station.Dead) _enemyBases.Add(station);
        var side = mission.Sides.First(s => s.Id == You);
        var tallies = server.PilotTallies(mission, You);
        var you = tallies.FirstOrDefault(t => t.Name == _pilot);
        var facts = new ChallengeFacts(server.SimNow - _started)
        {
            Over = over, Winner = winner,
            HomeLost = _yourHomes.Any(s => Lost(s, You)), EnemyHomeLost = _enemyHomes.Any(s => Lost(s, Enemy)),
            EnemyBasesLost = _enemyBases.Count(s => Lost(s, Enemy)),
            SideKills = side.Kills, SideLosses = side.Deaths,
            YourKills = you.Kills, YourLosses = you.Losses, YourMoney = you.Money,
        };
        Volatile.Write(ref _status, _judge.Observe(facts));
        Sampled?.Invoke(facts, tallies);
    }

    private static bool Lost(Station station, short owner) => station.Dead || station.SideId != owner;

    /// <summary>The bases a side starts with. Every map gives a side one per home sector.</summary>
    private static Station[] Homes(Mission mission, short side) => mission.Sectors.SelectMany(s => s.StationRuntimes)
        .Where(s => s.SideId == side && !s.Dead && s.Type.HasCapability(DataStationTypeIGC.SabmRestart)).ToArray();
}
