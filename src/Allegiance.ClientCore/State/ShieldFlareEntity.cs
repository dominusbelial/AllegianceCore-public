using Allegiance.Core.Collision;

namespace Allegiance.ClientCore.State;

/// <summary>NG2 — one pending shield flare, from one SHIELD_FLARE(222) message.
/// <see cref="HullId"/> is the ship's hull when the hit arrived: a hit that also ejects the
/// pilot must not flare on the pod, because native loads a new model, without flares, for the
/// new hull (<c>Igc/shipIGC.cpp:1412</c>). <see cref="Offset"/> is native <c>deltaP</c>.</summary>
public readonly record struct ShieldFlareEntity(short ShipId, short ClusterId, short HullId, Vector3 Offset);
