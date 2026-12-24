using System.Runtime.CompilerServices;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;

namespace Allegiance.Server;

// GH1 — announces every ship that comes into a viewer's sector with one guaranteed SINGLE_SHIP_UPDATE, as native does:
// CFSShip::SetCluster tells the sector about the newcomer (FedSrv/fsship.cpp:511-545) and CFSPlayer::SetCluster tells
// the newcomer about every ship already there (:773-808). The client shows a ship only after this; a position update
// alone never does (clintlib/appmsg.cpp:813).
//
// Native calls SetCluster wherever a ship enters. The port has many such places and also withholds cloaked enemies
// from the pose stream (P270), so it compares instead: just before each pose pass, every ship that the pass may carry
// and that the viewer has not been told about is announced. Nothing can be streamed without having been announced.
public sealed partial class Server
{
    private sealed class ArrivalRoster
    {
        public readonly List<Ship> Ships = new();
        // The last change, so that a viewer who is up to date looks only at that.
        public readonly List<Ship> Came = new(), Left = new();
        public long Version, Before, Pass;
    }

    private sealed class ArrivalViewer(Ship viewer, short? side, Sector sector)
    {
        public readonly Ship Viewer = viewer;
        public readonly short? Side = side;
        public readonly Sector Sector = sector;
        public readonly HashSet<Ship> Told = new();
        public long Version = -1;
        // A cloaked ship is waiting to be seen, or a told ship was removed: look again although the roster is the same.
        public bool Pending;
    }

    private readonly ConditionalWeakTable<Sector, ArrivalRoster> _arrivalRosters = new();   // each goes with its sector
    private readonly Dictionary<ConnectionId, ArrivalViewer> _arrivalViewers = new();
    private readonly Dictionary<Ship, BroadcastPacket> _arrivalPackets = new();
    private readonly HashSet<Ship> _arrivalScratch = new();
    private long _arrivalVersion, _arrivalPass;

    /// <summary>The client drops every ship on SET_CLUSTER (clintlib/appmsg.cpp:1012-1023), so it needs all of them
    /// again. Call where that message is sent.</summary>
    private void ForgetArrivals(ConnectionId viewer) => _arrivalViewers.Remove(viewer);

    /// <summary>Clients were just told that this ship is dead or gone. Call where that message is sent: a ship can be
    /// back before the next pose pass, which would then not notice that it left.</summary>
    private void ForgetArrival(Ship ship)
    {
        foreach (var viewer in _arrivalViewers.Values)
            if (viewer.Told.Remove(ship)) viewer.Pending = true;
    }

    private void SendShipsUpdate()
    {
        AnnounceArrivals((uint)TickIndex);
        BroadcastShipsUpdate((uint)TickIndex);
    }

    // Sim thread, just ahead of the pose pass and in the ordered lane. A sector where nobody came
    // or went costs one list comparison.
    private void AnnounceArrivals(uint tick)
    {
        _arrivalPass++;
        foreach (var (peer, live) in SnapshotBroadcastPeers())
        {
            var self = live.Ship;
            var sector = BroadcastSectorFor(peer, live.Sector);
            var ships = sector.GetShipUpdateCandidates();
            var roster = _arrivalRosters.GetOrCreateValue(sector);
            bool looked = roster.Pass == _arrivalPass;
            roster.Pass = _arrivalPass;
            if (!looked && !SameShips(roster.Ships, ships))
            {
                _arrivalScratch.Clear();
                _arrivalScratch.UnionWith(roster.Ships);
                roster.Came.Clear();
                foreach (var ship in ships)
                    if (!_arrivalScratch.Remove(ship)) roster.Came.Add(ship);
                roster.Left.Clear();
                roster.Left.AddRange(_arrivalScratch);
                _arrivalScratch.Clear();
                roster.Ships.Clear();
                roster.Ships.AddRange(ships);
                roster.Before = roster.Version;
                roster.Version = ++_arrivalVersion;
            }
            if (!_arrivalViewers.TryGetValue(peer, out var viewer) || viewer.Viewer != self
                || viewer.Side != self.SideId || viewer.Sector != sector)
                _arrivalViewers[peer] = viewer = new(self, self.SideId, sector);
            if (viewer.Version == roster.Version && !viewer.Pending) continue;

            bool upToDate = viewer.Version == roster.Version, oneBehind = viewer.Version == roster.Before;
            if (oneBehind) viewer.Told.ExceptWith(roster.Left);
            else if (!upToDate) viewer.Told.IntersectWith(roster.Ships);
            var look = oneBehind && !viewer.Pending ? roster.Came : roster.Ships;
            viewer.Version = roster.Version;
            viewer.Pending = false;
            bool admin = HasAdminView(peer);
            foreach (var ship in look)
            {
                if (ship == self || viewer.Told.Contains(ship)) continue;
                if (!ShipPoseVisible(self, ship, admin)) { viewer.Pending = true; continue; }
                viewer.Told.Add(ship);
                if (!_arrivalPackets.TryGetValue(ship, out var packet))
                    _arrivalPackets.Add(ship, packet = PackBroadcast(Message(new SingleShipUpdate
                    {
                        OtTarget = SingleShipUpdate.ArrivalTarget, OidTarget = ship.Id,
                        Ship = CaptureShipUpdate(ship.Id, ship, tick),
                        BIsRipcording = ship.IsRipcordActive,   // fsship.cpp:542,807
                    })));
                SendPeer(peer, packet);
            }
        }
        _arrivalPackets.Clear();
    }

    private static bool SameShips(List<Ship> known, IReadOnlyList<Ship> now)
    {
        if (known.Count != now.Count) return false;
        for (int i = 0; i < known.Count; i++)
            if (!ReferenceEquals(known[i], now[i])) return false;
        return true;
    }
}
