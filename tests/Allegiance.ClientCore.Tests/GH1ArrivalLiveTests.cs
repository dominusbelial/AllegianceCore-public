using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.TestInfra;

namespace Allegiance.ClientCore.Tests;

public sealed partial class GH1GhostShipLiveTests
{
    /// <summary>What the server puts on the wire: each ship is announced exactly once per stay and before its first
    /// position, and a cloaked enemy the scanners cannot see is not given away.</summary>
    [SkippableFact]
    public void Every_ship_is_announced_once_before_its_first_position_and_a_cloaked_one_only_when_seen()
    {
        Require.Artwork();
        using var s = new Stage(enemy: true);
        s.Join("Alpha", 0);
        var (viewer, proxy) = s.Join("Viewer", 0);
        Ship a = s.Ships[0], b = s.Ships[1];
        var mission = a.Mission!;
        var elsewhere = mission.Sectors.First(x => x != s.Home);
        var log = new List<IFedMessage>();
        proxy.Tap = body =>
        {
            lock (log)
                foreach (var m in FedPacket.Unpack(body))
                    switch (m[2] | m[3] << 8)
                    {
                        case SetCluster.Fmid: log.Add(SetCluster.Decode(m)); break;
                        case SingleShipUpdate.Fmid: log.Add(SingleShipUpdate.Decode(m)); break;
                        case HeavyShipsUpdate.Fmid: log.Add(HeavyShipsUpdate.Decode(m)); break;
                        case ShipDelete.Fmid: log.Add(ShipDelete.Decode(m)); break;
                    }
        };
        void Move(Ship ship, Sector to, Vector3 at)
        {
            ship.Position = at; ship.Velocity = Vector3.Zero;
            Call(s.Server, "MoveShipToSector", ship, to, true);
            Call(s.Server, "SendOwnerSetCluster", ship, to);
        }
        Vector3 far = new(0, 0, 9000);

        // A cloaked ship of the other side, already in the sector the viewer comes to.
        var cloak = mission.Core.PartTypes.Values.First(p => p.Type is DataPartTypeIGC.Cloak);
        var hidden = s.Server.SpawnNpcShip(mission, elsewhere, a.SideId!.Value, far);
        var fighter = mission.Core.HullTypes.Values.First(h => h.HasCapability(DataHullTypeIGC.HabmFighter) && h.MaxEnergy > 0);
        hidden.ChangeHull(fighter); b.ChangeHull(fighter);
        hidden.MountPart(cloak with { Type = new DataPartTypeIGC.Cloak(.005f, .9f, 4, 4, -1, -1) }, 1, mountId: 0, fractionMounted: 255);
        float gap = 4000;
        void Hide()
        {
            if (b.Sector == elsewhere) { b.Position = far + new Vector3(gap, 0, 0); b.Velocity = Vector3.Zero; }
            hidden.Energy = 1e6f; hidden.StateM = ShipControlState.CloakActive; hidden.Position = far; hidden.Velocity = Vector3.Zero;
        }
        s.Until(() => { Hide(); return hidden.IsCloaked && hidden.Cloaking < .11f && !hidden.SeenBySide(b.SideId!.Value); }, 200, "does not cloak");
        lock (log) log.Clear();
        Move(b, elsewhere, far + new Vector3(4000, 0, 0));
        for (int i = 0; i < 20; i++) { Hide(); s.Tick(); }
        lock (log)
        {
            Assert.False(hidden.SeenBySide(b.SideId!.Value));
            Assert.DoesNotContain(log, m => m is SingleShipUpdate u && u.OidTarget == hidden.Id
                || m is HeavyShipsUpdate h && h.HeavyShipEntries.Any(e => e.ShipId == hidden.Id));
        }
        // The contact: near enough to be seen in spite of the cloak.
        gap = 100;
        s.Until(() => { Hide(); return hidden.SeenBySide(b.SideId!.Value); }, 60, "never seen");
        int shown = s.Until(() => { Hide(); return Drawn(viewer, hidden.Id, elsewhere.Id); }, 20, "the contact is not drawn");
        // Lost and found again: no departure, so no second announcement.
        gap = 4000;
        s.Until(() => { Hide(); return !hidden.SeenBySide(b.SideId!.Value); }, 60, "never lost");
        s.Until(() => { Hide(); return !Drawn(viewer, hidden.Id, elsewhere.Id); }, 40, "the lost contact is still drawn");
        gap = 100;
        s.Until(() => { Hide(); return hidden.SeenBySide(b.SideId!.Value); }, 60, "not seen again");
        int again = s.Until(() => { Hide(); return Drawn(viewer, hidden.Id, elsewhere.Id); }, 40, "the regained contact is not drawn");

        Move(b, s.Home, s.Near(60)); s.Tick(10);
        Move(a, elsewhere, far + new Vector3(0, 3000, 0)); s.Tick(10); Move(a, s.Home, s.Near(0)); s.Tick(10);
        Move(a, elsewhere, far + new Vector3(0, 3000, 0)); Move(a, s.Home, s.Near(0)); s.Tick(10);        // there and back within one tick
        Assert.Null(a.StationId);
        s.Until(() => Drawn(viewer, a.Id, s.Home.Id), 20, "not drawn at the end");

        lock (log)
        {
            var here = new HashSet<short>();
            int arrivals = 0, positions = 0;
            foreach (var message in log)
                switch (message)
                {
                    case SetCluster: here.Clear(); break;
                    case ShipDelete d: here.Remove(d.ShipId); break;
                    case SingleShipUpdate { OtTarget: SingleShipUpdate.ArrivalTarget } u:
                        arrivals++;
                        Assert.True(here.Add(u.OidTarget), $"ship {u.OidTarget} was announced twice");
                        break;
                    case HeavyShipsUpdate h:
                        foreach (var e in h.HeavyShipEntries.Where(e => e.ShipId != b.Id))
                        {
                            positions++;
                            Assert.True(here.Contains(e.ShipId), $"position of ship {e.ShipId} without an arrival");
                        }
                        break;
                }
            output.WriteLine($"contact drawn after {shown}, regained after {again} ticks; {arrivals} arrivals, {positions} positions");
            Assert.Equal(4, arrivals);        // the contact, and the other ship three times
            Assert.True(positions > 20);
        }
    }
}
