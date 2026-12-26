using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.State;

public sealed partial class ClientWorld
{
    /// <summary>FS2 — on a tape the own ship is a ship like the others; this is its number there.</summary>
    private const short OwnShipOnTape = short.MaxValue - 7;
    private bool _ownShipOnTape;

    /// <summary>The number under which this ship is known here while a tape plays.</summary>
    public short TapeShip(short ship) => _ownShipOnTape && ship == MyShipId ? OwnShipOnTape : ship;

    /// <summary>FS1/FS2 — look into the sector of a tape: the own ship counts as docked there. For a world that only plays a tape; the caller owns Gate.</summary>
    /// <param name="showOwn">The tape shows the own ship too: the player's recording has not shown it here.</param>
    public void EnterSectorTape(FinalTape tape, bool showOwn = false)
    {
        // A base that is still to be built comes with the event.
        if (tape.Base is { } home && tape.What.Kind != FinalEventKind.BaseBuilt && !StationWasDestroyed(home.Station.StationId)) Apply(home);
        _ownShipOnTape = showOwn && MyShipId is not null;
        if (_ownShipOnTape && _ships.TryGetValue(MyShipId!.Value, out var own))
            Apply(new ExportShip { ShipId = OwnShipOnTape, HullId = own.HullId, SideId = own.SideId, CharacterName = own.CharacterName });
        DockOwnShipIn(tape.Sector, tape.Base?.Station.StationId);
        _missiles.Clear();
        _projectiles.Clear();
    }

    private void DockOwnShipIn(short sector, short? station)
    {
        if (MyShipId is not { } me || !_ships.TryGetValue(me, out var own)) return;
        Apply(new ShipStatusMessage { ShipId = me, HullId = own.HullId, SectorId = sector, ParentId = -1, State = ShipStatusMessage.StateDocked,
            StationId = station ?? _stations.Values.Where(s => s.ClusterId == sector).Select(s => s.StationId).FirstOrDefault(short.MaxValue) });
    }

    /// <summary>FS2 — the event of the tape happens: the base falls, changes hands or is built. What happens to a ship is in the moments.</summary>
    public void ApplyTapeEvent(FinalEvent what, ExportStation? home)
    {
        switch (what.Kind)
        {
            case FinalEventKind.BaseDestroyed:
                if (_stations.Remove(what.Subject)) MarkSnapshotDirty();
                break;
            case FinalEventKind.BaseCaptured when _stations.TryGetValue(what.Subject, out var station) && station.SideId != what.Side:
                Apply(new StationCapture { StationId = what.Subject, SidOld = station.SideId, SidNew = what.Side, ShipIdCredit = what.Actor });
                break;
            case FinalEventKind.BaseBuilt when home is not null:
                Apply(home);
                break;
        }
    }

    /// <summary>FS2 — the own ship leaves with the event (it is destroyed, or docks) and there is no tape: the picture stays in the sector, as if it
    /// had not left, and the event is shown from what is known of it.</summary>
    public void ShowEventWithoutTape(FinalEvent what)
    {
        DockOwnShipIn(what.Sector, what.Kind == FinalEventKind.ShipDestroyed ? null : what.Subject);
        ApplyTapeEvent(what, null);
        if (what.Blast > 0) Apply(new ExplosionEvent { Type = what.Blast, ClusterId = what.Sector, Position = what.Position, Velocity = what.Velocity, Scale = what.Radius * 2 });
        MarkApplied();
    }

    private static ServerShipUpdate Renumbered(ServerShipUpdate pose, short ship)
    {
        Span<byte> bytes = stackalloc byte[ServerShipUpdate.Width];
        WireWriter w = new(bytes);
        pose.EncodeBody(ref w);
        System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(bytes, ship);
        WireReader r = new(bytes);
        return ServerShipUpdate.DecodeBody(ref r);
    }

    /// <summary>FS1 — the next moment of the tape, at <see cref="NowSeconds"/>.</summary>
    public void ApplySectorTape(short sector, SectorTapeFrame frame, long localMs)
    {
        var here = frame.Ships.Select(s => TapeShip(s.Pose.ShipId)).ToHashSet();
        foreach (var gone in _ships.Shared.Values.Where(s => !s.IsMine && s.SectorId == sector && s.StationId < 0 && !here.Contains(s.ShipId)).ToArray())
            Apply(new ShipStatusMessage { ShipId = gone.ShipId, HullId = gone.HullId, SectorId = -1, StationId = -1, ParentId = -1 });
        foreach (var (hull, side, taped) in frame.Ships)
        {
            if (taped.ShipId == MyShipId && !_ownShipOnTape) continue;
            var pose = taped.ShipId == MyShipId ? Renumbered(taped, OwnShipOnTape) : taped;
            if (!_ships.TryGetValue(pose.ShipId, out var ship)) Apply(new ExportShip { ShipId = pose.ShipId, HullId = hull, SideId = side, CharacterName = "" });
            if (ship is null || ship.SectorId != sector || ship.StationId >= 0 || ship.ParentId >= 0 || ship.HullId != hull || ship.Unknown || ship.State != ShipStatusMessage.StateFlying)
                Apply(new ShipStatusMessage { ShipId = pose.ShipId, HullId = hull, SectorId = sector, StationId = -1, ParentId = -1 });
            Apply(new SingleShipUpdate { OidTarget = pose.ShipId, Ship = pose });
            // Alone that pose does not say where a ship is: a pilot also gets it of comrades in other sectors.
            var shown = _ships[pose.ShipId];
            shown.PoseSectorId = sector;
            shown.IsGone = shown.IsDead = false;
        }
        _missiles.Clear();
        foreach (var m in frame.Missiles)
        {
            _missiles[m.Id] = new()
            {
                MissileId = m.Id, TypeId = m.Type, ClusterId = sector, LauncherId = TapeShip(m.Launcher), TargetType = (Allegiance.Core.IgcObjectType)m.TargetType,
                TargetId = m.TargetType == (sbyte)Allegiance.Core.IgcObjectType.Ship ? TapeShip(m.Target) : m.Target, Position = m.Position, Forward = m.Forward, SampledAgeSeconds = m.Age, LastUpdatedLocalMs = localMs,
            };
        }
        _projectiles.Clear();
        foreach (var p in frame.Rounds)
        {
            _projectiles.Add(new()
            {
                ProjectileTypeId = p.Type, LauncherId = TapeShip(p.Launcher), Position = p.Position, Velocity = p.Velocity, Forward = p.Forward,
                Lifespan = p.Lifespan, ReceivedLocalMs = localMs,
            });
        }
        if (frame.Health is { } health) Apply(new StationsUpdate { Entries = [health] });
        foreach (var blast in frame.Blasts) Apply(blast);
        MarkApplied();
    }

    // ---- the tape of a server elsewhere ----

    /// <summary>FS2 — what decided this match, when its server said so; null before the result and for a match that ended without such a moment.</summary>
    public FinalEvent? DecidedBy { get; private set; }

    private (short Subject, byte[] Bytes, int Have)? _tapeParts;
    /// <summary>The server's answer to <see cref="Session.ConnectionSession.AskFinalTape"/>, packed: empty when it has none, null while it is on its way.</summary>
    public (short Subject, byte[] Packed)? FinalTapeAnswer { get; private set; }

    internal void ForgetFinalTape() { _tapeParts = null; FinalTapeAnswer = null; }

    private void Apply(FinalTapePart part)
    {
        if (part.Total == 0) { _tapeParts = null; FinalTapeAnswer = (part.Subject, []); return; }
        if (part.Offset == 0) _tapeParts = (part.Subject, new byte[part.Total], 0);
        if (_tapeParts is not { } tape || tape.Subject != part.Subject || tape.Bytes.Length != part.Total || tape.Have != part.Offset) { _tapeParts = null; return; }
        part.Part.CopyTo(tape.Bytes, part.Offset);
        int have = tape.Have + part.Part.Length;
        _tapeParts = tape with { Have = have };
        if (have == part.Total) (_tapeParts, FinalTapeAnswer) = (null, (part.Subject, tape.Bytes));
    }
}
