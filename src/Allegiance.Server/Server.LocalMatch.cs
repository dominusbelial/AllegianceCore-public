using Allegiance.Core.Model;

namespace Allegiance.Server;

/// <summary>MA-037 — what the single-player host may read about its own match. Reading only: nothing here changes it.</summary>
public sealed partial class Server
{
    public readonly record struct PilotTally(string Name, int Kills, int Losses, int Money);

    /// <summary>A match was decided. Called on the simulation thread after the scores are final and before the next match
    /// replaces this one. Null winner: a draw.</summary>
    internal Action<Mission, short?>? MissionDecided;

    /// <summary>The connected pilots of one side. Simulation thread, or under the host's tick lock.</summary>
    internal PilotTally[] PilotTallies(Mission mission, short side) => _peerShips
        .Where(kv => ReferenceEquals(kv.Value.Ship.Mission, mission) && kv.Value.Ship.SideId == side)
        .Select(kv => new PilotTally(_peerNames.GetValueOrDefault(kv.Key) ?? "", kv.Value.PlayerScore.Kills, kv.Value.PlayerScore.Deaths, kv.Value.Wallet.Money))
        .ToArray();
}
