using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.State;

/// <summary>
/// BB2 — which object an <c>EXPLOSION_EVENT(207)</c> belongs to, and so which way its shock ring lies. The message names
/// no object, but the server sends each death as one unbroken run on the ordered lane:
/// <list type="bullet">
/// <item>ship: KILL_SHIP(105), 207, SHIP_DELETE(20) (<c>Server.Combat.cs</c> BroadcastKillShip). A ship removed with
/// no damage gets no KILL_SHIP: 207, then SHIP_DELETE with SDR_TERMINATE.</item>
/// <item>station: STATION_DESTROYED(59), which already takes it out of the world, then 207.</item>
/// <item>asteroids and probes: no 207; the client makes the blast from the destroyed notice.</item>
/// <item>mines, aleph bombs, missiles and blast rounds: 207 alone, and native has no object for them either
/// (<c>Igc/shipIGC.h:2024</c>, <c>Igc/clusterIGC.cpp:407</c>, <c>Igc/missileigc.cpp:531</c>).</item>
/// </list>
/// </summary>
public sealed partial class ClientWorld
{
    /// <summary>The messages of one death arrive together; anything older belongs to another event.</summary>
    private const double DeathRunSeconds = 1.0;

    /// <summary>How far a ship removed without KILL_SHIP may be from its blast: the server's position against ours.</summary>
    private const float OwnBlastDistance = 200f;

    private readonly record struct EndedShip(short Id, bool Died, short? Sector, ShockRingAxes? Axes, double At);
    private readonly record struct EndedStation(short Sector, ShockRingAxes Axes, double At);

    private EndedShip? _endedShip;
    private EndedStation? _endedStation;
    private (ExplosionEntity Blast, double At)? _unclaimedShipBlast;

    private bool SameDeath(double at) => Math.Abs(NowSeconds() - at) <= DeathRunSeconds;

    /// <summary>KILL_SHIP: call before the ship's sector pose is retired.</summary>
    private void NoteShipEnd(ShipEntity ship, bool died) => _endedShip = new(ship.ShipId, died, ship.PoseSectorId,
        ship.Latest is { } pose ? ShockRingAxes.Of(pose.Orientation) : null, NowSeconds());

    /// <summary>STATION_DESTROYED: a station this client never saw clears the note, so its blast is unknown.</summary>
    private void NoteStationEnd(short stationId) => _endedStation = _stations.TryGetValue(stationId, out var station)
        ? new(station.ClusterId, ShockRingAxes.Of(station.Forward, station.Up), NowSeconds()) : null;

    private void SetRingAxes(ExplosionEntity blast)
    {
        switch (blast.Type)
        {
            case ExplosionType.SmallShip or ExplosionType.BigShip:
                // A pod-out is told to the whole mission but its EJECT only to the sector, so one from elsewhere may
                // still be waiting here. A death is always closed by its own SHIP_DELETE.
                if (_endedShip is { } ship && SameDeath(ship.At) && (ship.Died || ship.Sector == blast.ClusterId))
                {
                    _endedShip = null;
                    ClaimBlast(blast, ship.Id, ship.Sector == blast.ClusterId ? ship.Axes : null);
                }
                else _unclaimedShipBlast = (blast, NowSeconds());   // an aleph bomb, or a quiet removal
                break;
            case ExplosionType.SmallStation or ExplosionType.LargeStation:
                ClaimBlast(blast, -1, _endedStation is { } station && SameDeath(station.At)
                    && station.Sector == blast.ClusterId ? station.Axes : null);
                _endedStation = null;
                break;
            case ExplosionType.Asteroid:
                blast.RingSource = ShockRingSource.Unknown;   // the server sends none; see Apply(AsteroidDestroyed)
                break;
        }
    }

    private static void ClaimBlast(ExplosionEntity blast, short shipId, ShockRingAxes? axes)
    {
        blast.ShipId = shipId;
        blast.RingAxes = axes ?? ShockRingAxes.Point;
        blast.RingSource = axes is null ? ShockRingSource.Unknown : ShockRingSource.LastKnown;
    }

    /// <summary>SHIP_DELETE: call before the ship's sector pose is retired.</summary>
    private void CloseShipEnd(ShipEntity ship, int reason)
    {
        if (_endedShip?.Id == ship.ShipId) _endedShip = null;
        if (reason != ShipDelete.SdrTerminate || _unclaimedShipBlast is not { } waiting) return;
        if (!SameDeath(waiting.At) || ship.PoseSectorId != waiting.Blast.ClusterId || ship.Latest is not { } pose
            || (pose.Position - waiting.Blast.Position).LengthSquared() > OwnBlastDistance * OwnBlastDistance) return;
        _unclaimedShipBlast = null;
        ClaimBlast(waiting.Blast, ship.ShipId, ShockRingAxes.Of(pose.Orientation));
    }
}
