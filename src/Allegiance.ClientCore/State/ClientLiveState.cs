using Allegiance.Core;

namespace Allegiance.ClientCore.State;

/// <summary>
/// P424 — the live pending queued order the local player's own ship currently
/// holds, learned from the owner-only <c>QUEUED_COMMAND_UPDATE(215)</c> message
/// (see <see cref="ClientWorld.Apply(QueuedCommandUpdate)"/>). Native exposes
/// this as the <c>c_cmdQueued</c> slot on the client's own ship copy
/// (<c>SetQueuedCommand</c>, <c>WinTrek.cpp:10713-10727</c>); this renderer-only
/// client has no sim to derive it from, so the server streams it. When
/// <see cref="CommandId"/> is <see cref="Allegiance.Core.Wire.OrderChange.CidNone"/>
/// (-1) there is no pending order (fresh / accepted / rejected / auto-rejected).
/// </summary>
/// <param name="CommandId">The pending order's action (CommandID), CidNone when none.</param>
/// <param name="TargetType">The order target's object type (OT_invalid when none).</param>
/// <param name="TargetId">The order target's id (NA when none).</param>
/// <param name="SenderId">P1137 — the ship that issued the order (<c>-1</c> for the
/// local player's own orders). A waypoint buoy's id is only unique per sender:
/// each client hands out its own provisional ids counting down from 30000, so
/// two clients can use the same number and the sender is what tells the received
/// buoys apart (<see cref="ClientWorld.TryCommandBuoy(short, short, out DataBuoyIGC)"/>).</param>
public readonly record struct QueuedCommandState(short CommandId, IgcObjectType TargetType, short TargetId,
    short SenderId = -1);

/// <summary>
/// P423 — the live per-asteroid state a client learns from the periodic
/// <c>FM_S_ASTEROIDS_UPDATE</c> (179) sync. Distinct from the static
/// <see cref="DataAsteroidIGC"/> definition (arrived via
/// <c>EXPORT(26)/OT_asteroid</c>, held in <see cref="ClientWorld.Asteroids"/>),
/// this is the rock's <em>running</em> condition — refreshed each cadence tick
/// and decaying as it is mined / damaged — exactly the two real native readouts
/// (<c>GetOreFraction</c>, <c>GetFraction</c>, asteroidigc.h:172-190) mapped by
/// <c>ModelData::GetOre</c>/<c>GetPercentHitPoints</c> (consoledata.cpp).
/// </summary>
/// <param name="OreFraction">The rock's remaining He3 ore as a 0..1 fraction
/// (live <c>Asteroid.OreRemaining / OreMax</c>). This is <b>resource content</b>,
/// a completely separate value from <see cref="Fraction"/> (structural health).</param>
/// <param name="Fraction">The rock's current structural hit-points fraction
/// 0..1 (live <c>Asteroid.Fraction</c>, decremented only by weapon damage).</param>
/// <param name="InhibitOreExpiry">SIM-0044 — wall-clock seconds since the Unix
/// epoch until which the client's locally-predicted ore for this rock should
/// not be overwritten by server ASTEROIDS_UPDATE packets. Native inhibits He3
/// ore updates for a few seconds after the own ship enters a cluster
/// (trekigc.cpp:4057-4064; asteroidigc.h:58-82).</param>
public readonly record struct AsteroidLiveState(float OreFraction, float Fraction, double InhibitOreExpiry = 0.0);

/// <summary>
/// P423 — the live per-station state a client learns from the periodic
/// <c>FM_S_STATIONS_UPDATE</c> (57) sync. Like <see cref="AsteroidLiveState"/>
/// this is the <em>running</em> counterpart of the static
/// <see cref="DataStationIGC"/> definition: a station is a real damageable
/// target (it has an armor pool + shield), so it participates in the generic
/// target health bar alongside ships and asteroids.
/// </summary>
/// <param name="HullFraction">The station's live armor/hull fraction 0..1
/// (<c>Station.ArmorFraction</c>).</param>
/// <param name="ShieldFraction">The station's live shield fraction 0..1
/// (<c>Station.ShieldFraction</c>).</param>
public readonly record struct StationLiveState(float HullFraction, float ShieldFraction);
