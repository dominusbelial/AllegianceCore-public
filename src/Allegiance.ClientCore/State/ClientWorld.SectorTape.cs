using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.State;

/// <summary>FS1 — one moment of one sector: everything in it that flies, and what exploded since the moment before.</summary>
/// <param name="Health">The base's state; null when it has fallen.</param>
public sealed record SectorTapeFrame(double At, (short Hull, short Side, ServerShipUpdate Pose)[] Ships, MissileEntity[] Missiles,
    ProjectileEntity[] Rounds, ExplosionEvent[] Blasts, StationsUpdateEntry? Health, ExportStation Base);

public sealed partial class ClientWorld
{
    /// <summary>FS1 — look into another sector: the own ship counts as docked at its base. For a world that only plays a tape; the caller owns Gate.</summary>
    public void EnterSectorTape(short sector, SectorTapeFrame first)
    {
        if (!StationWasDestroyed(first.Base.Station.StationId)) Apply(first.Base);
        if (MyShipId is { } me && _ships.TryGetValue(me, out var own))
            Apply(new ShipStatusMessage { ShipId = me, HullId = own.HullId, SectorId = sector, StationId = first.Base.Station.StationId, ParentId = -1,
                State = ShipStatusMessage.StateDocked });
        _missiles.Clear();
        _projectiles.Clear();
    }

    /// <summary>FS1 — the base of the tape has fallen.</summary>
    public void EndTapeBase(short station)
    {
        if (_stations.Remove(station)) MarkSnapshotDirty();
    }

    /// <summary>FS1 — the next moment of the tape, at <see cref="NowSeconds"/>.</summary>
    public void ApplySectorTape(short sector, SectorTapeFrame frame, long localMs)
    {
        var here = frame.Ships.Select(s => s.Pose.ShipId).ToHashSet();
        foreach (var gone in _ships.Shared.Values.Where(s => !s.IsMine && s.SectorId == sector && s.StationId < 0 && !here.Contains(s.ShipId)).ToArray())
            Apply(new ShipStatusMessage { ShipId = gone.ShipId, HullId = gone.HullId, SectorId = -1, StationId = -1, ParentId = -1 });
        foreach (var (hull, side, pose) in frame.Ships)
        {
            if (pose.ShipId == MyShipId) continue;
            if (!_ships.TryGetValue(pose.ShipId, out var ship)) Apply(new ExportShip { ShipId = pose.ShipId, HullId = hull, SideId = side, CharacterName = "" });
            if (ship is null || ship.SectorId != sector || ship.StationId >= 0 || ship.ParentId >= 0 || ship.HullId != hull || ship.Unknown || ship.State != ShipStatusMessage.StateFlying)
                Apply(new ShipStatusMessage { ShipId = pose.ShipId, HullId = hull, SectorId = sector, StationId = -1, ParentId = -1 });
            Apply(new SingleShipUpdate { OidTarget = pose.ShipId, Ship = pose });
        }
        _missiles.Clear();
        foreach (var m in frame.Missiles)
        {
            m.LastUpdatedLocalMs = localMs;
            _missiles[m.MissileId] = m;
        }
        _projectiles.Clear();
        foreach (var p in frame.Rounds)
        {
            p.ReceivedLocalMs = localMs;
            _projectiles.Add(p);
        }
        if (frame.Health is { } health) Apply(new StationsUpdate { Entries = [health] });
        foreach (var blast in frame.Blasts) Apply(blast);
        MarkApplied();
    }
}
