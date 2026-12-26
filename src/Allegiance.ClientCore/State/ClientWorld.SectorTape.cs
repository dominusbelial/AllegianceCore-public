using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.State;

public sealed partial class ClientWorld
{
    /// <summary>FS1 — look into another sector: the own ship counts as docked at its base. For a world that only plays a tape; the caller owns Gate.</summary>
    public void EnterSectorTape(short sector, ExportStation home)
    {
        if (!StationWasDestroyed(home.Station.StationId)) Apply(home);
        if (MyShipId is { } me && _ships.TryGetValue(me, out var own))
            Apply(new ShipStatusMessage { ShipId = me, HullId = own.HullId, SectorId = sector, StationId = home.Station.StationId, ParentId = -1,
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
            _missiles[m.Id] = new()
            {
                MissileId = m.Id, TypeId = m.Type, ClusterId = sector, LauncherId = m.Launcher, TargetType = (Allegiance.Core.IgcObjectType)m.TargetType,
                TargetId = m.Target, Position = m.Position, Forward = m.Forward, SampledAgeSeconds = m.Age, LastUpdatedLocalMs = localMs,
            };
        }
        _projectiles.Clear();
        foreach (var p in frame.Rounds)
        {
            _projectiles.Add(new()
            {
                ProjectileTypeId = p.Type, LauncherId = p.Launcher, Position = p.Position, Velocity = p.Velocity, Forward = p.Forward,
                Lifespan = p.Lifespan, ReceivedLocalMs = localMs,
            });
        }
        if (frame.Health is { } health) Apply(new StationsUpdate { Entries = [health] });
        foreach (var blast in frame.Blasts) Apply(blast);
        MarkApplied();
    }

    // ---- the tape of a server elsewhere ----

    private (short Station, byte[] Bytes, int Have)? _tapeParts;
    /// <summary>The server's answer to <see cref="Session.ConnectionSession.AskFinalTape"/>, packed: empty when it has none, null while it is on its way.</summary>
    public (short Station, byte[] Packed)? FinalTapeAnswer { get; private set; }

    internal void ForgetFinalTape() { _tapeParts = null; FinalTapeAnswer = null; }

    private void Apply(FinalTapePart part)
    {
        if (part.Total == 0) { _tapeParts = null; FinalTapeAnswer = (part.StationId, []); return; }
        if (part.Offset == 0) _tapeParts = (part.StationId, new byte[part.Total], 0);
        if (_tapeParts is not { } tape || tape.Station != part.StationId || tape.Bytes.Length != part.Total || tape.Have != part.Offset) { _tapeParts = null; return; }
        part.Part.CopyTo(tape.Bytes, part.Offset);
        int have = tape.Have + part.Part.Length;
        _tapeParts = tape with { Have = have };
        if (have == part.Total) (_tapeParts, FinalTapeAnswer) = (null, (part.StationId, tape.Bytes));
    }
}
