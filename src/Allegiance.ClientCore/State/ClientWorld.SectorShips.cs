using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.State;

// GH1 — which ships are in the viewer's sector: the port of native's `pship->GetCluster() != NULL`. Position updates
// travel in another lane than kills and departures and can be overtaken by them, so they must never answer that
// question: native skips an update for a ship in no cluster (clintlib/appmsg.cpp:727 light, :813 heavy).
public sealed partial class ClientWorld
{
    // Ship id -> server tick of its arrival. Private to this connection, also when bots of one side share a world:
    // each connection has its own message order, so a late copy of a kill on one must not hide a ship from another.
    private readonly Dictionary<short, uint> _sectorShips = new();

    // Servers before GH1, and recordings of them, send no arrivals. There a position update has to show a ship, but
    // still never revives a dead one. The first arrival ends that: such a server announces every ship. Asked anew for
    // each match, because a recording starts at one (MatchRecorder) and must play back as it was seen.
    private bool _arrivalsAnnounced;

    private void ForgetSectorShips(bool newMatch = false)
    {
        _sectorShips.Clear();
        _endedMissiles.Clear();
        if (newMatch) _arrivalsAnnounced = false;
    }

    /// <summary>Whether a position update stamped <paramref name="time"/> may touch this ship.</summary>
    private bool AcceptsPosition(short shipId, uint time)
    {
        if (_sectorShips.TryGetValue(shipId, out uint arrived)) return time >= arrived;
        if (_arrivalsAnnounced || _ships.TryGetValue(shipId, out var ship) && ship.IsDead) return false;
        _sectorShips[shipId] = 0;
        return true;
    }

    /// <summary>A ship entered the viewer's sector (<see cref="SingleShipUpdate.ArrivalTarget"/>), native
    /// <c>ship->SetCluster(pcluster)</c> (clintlib/appmsg.cpp:1160-1170).</summary>
    private void ApplyArrival(SingleShipUpdate update)
    {
        _arrivalsAnnounced = true;
        if (update.OidTarget == MyShipId) return;            // appmsg.cpp:1128-1129: our own comes with SET_CLUSTER
        _sectorShips[update.OidTarget] = update.Ship.Time;
        MarkSnapshotDirty();
        var e = Upsert(update.OidTarget);
        // Shared bot world: another bot in this sector may already know a newer pose.
        if (_botWorld is not null && e.Latest is { } previous && previous.Time > update.Ship.Time && !e.IsNotVisible) return;
        ShowInSector(e, ViewedSector(), update.Ship, arrival: true);
        e.WireRipcording = update.BIsRipcording;             // appmsg.cpp:1154
    }
}
