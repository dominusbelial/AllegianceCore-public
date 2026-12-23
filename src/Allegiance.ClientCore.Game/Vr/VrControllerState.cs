using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Vr;

/// <summary>
/// P1115 — one frame of the VR controller's flight state, as the presenter polls
/// it from the OpenXR action set (<see cref="VrActionCatalog"/>) and hands it to
/// the game through <see cref="IVrFrameSink.Controllers"/>. Pure data: the
/// presenter fills it, the game maps it onto the flight path
/// (<see cref="VrFlightMapping"/>) and the pointer (<see cref="VrScreenPointer"/>),
/// and the tests build it by hand.
///
/// <para>Stick values are the raw OpenXR floats, −1..+1 (thumbstick y is up
/// positive; the right stick's x is right positive). Roll is two floats because
/// the two grips are two inputs: <see cref="Roll"/> is right minus left, so a
/// right grip rolls right. The aim pose is in the presenter's seat space (the
/// recentred local space the eyes and the screen quad are placed in).</para>
/// </summary>
public readonly record struct VrControllerState(
    bool Tracked,
    float Throttle,
    float Strafe,
    float Pitch,
    float Yaw,
    float RollLeft,
    float RollRight,
    bool Select,
    bool Missile,
    bool Afterburner,
    bool NextTarget,
    bool PreviousTarget,
    bool NearestTarget,
    bool Menu,
    bool Recenter,
    bool AimValid,
    Vector3 AimOrigin,
    Vector3 AimDirection,
    bool SnapLeft = false,
    bool SnapRight = false)
{
    /// <summary>No controller is tracked (the game then leaves its command alone).</summary>
    public static VrControllerState None => default;

    /// <summary>Right grip positive, left grip negative: the single roll axis
    /// <see cref="GamePadFlightRoles"/> takes on its left-X input.</summary>
    public float Roll => RollRight - RollLeft;

    /// <summary>True when anything the flight path reads is off its rest value —
    /// what the presenter logs once per change.</summary>
    public bool AnyFlightInput =>
        Throttle != 0f || Strafe != 0f || Pitch != 0f || Yaw != 0f || Roll != 0f
        || Select || Missile || Afterburner;
}
