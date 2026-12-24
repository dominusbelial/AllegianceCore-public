using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;

namespace Allegiance.Server;

public sealed partial class Server
{
    /// <summary>Port opt-in policy. Reuses all native admission gates
    /// (FedSrv/fsmission.cpp:4575-4721); only the eligible-side ordering changes.</summary>
    private short QuickPlaySide(Mission mission, ConnectionId from, string? name, out DelPositionReqReason refusal)
    {
        short chosen = -1;
        int bestHumans = int.MaxValue, bestTotal = int.MaxValue;
        DelPositionReqReason? firstRefusal = null;
        var game = GameSettingsSafe(mission);
        foreach (var side in mission.Sides)
        {
            if (BotsOnlySide(game, side.Id, from, mission, name)) continue;   // P1156: a human's refusal is the human side's
            if (CheckInitialPositionRequest(from, name, mission, side.Id) is { } denied)
            {
                firstRefusal ??= denied;
                continue;
            }
            int humans = 0, total = 0;
            foreach (var live in _peerShips.Values)
                if (ReferenceEquals(live.Ship.Mission, mission) && live.Ship.SideId == side.Id)
                {
                    total++;
                    if (!_config.PlayLog.IsBot(live.Ship.Name)) humans++;
                }
            // NPCs are not connected pilots; docked and parented peers above still count.
            foreach (var ship in mission.GetShips())
                if (ship.SideId == side.Id && ship.PilotType < Ship.PilotTypePlayer) total++;
            if (humans < bestHumans || humans == bestHumans && (total < bestTotal
                || total == bestTotal && (chosen < 0 || side.Id < chosen)))
            { chosen = side.Id; bestHumans = humans; bestTotal = total; }
        }
        refusal = firstRefusal ?? DelPositionReqReason.TeamFull;
        return chosen;
    }
}
