using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.Core.Sim;

namespace Allegiance.ClientCore.MonoGame.Vr;

/// <summary>
/// P1115 — the touch controller's flight mapping: the bridge from the OpenXR
/// action state (<see cref="VrControllerState"/>) to the SAME inputs the gamepad
/// path produces. There is no second flight model: the sticks and grips go
/// through <see cref="GamePadFlightRoles.Gather"/> — the pad mapper — so the
/// roles, the signs and the layout toggles are shared, and the result is fed to
/// the game's own <see cref="JoystickFlightController"/> (whose dead zone,
/// rescale and throttle latch are native's, exactly as for a pad or a USB
/// joystick). Strafe is not a turn axis in this port: like the joystick's side
/// thrusters it becomes the <see cref="ShipControlState"/> left/right button
/// bits, and a trigger held past the dead zone is a button.
///
/// <para><b>Role order</b> (<see cref="GamePadFlightRoles.Gather"/>: left X,
/// left Y, right X, right Y): left X = roll (the grips), left Y = throttle, right
/// X = yaw, right Y = pitch. The brief's default mapping is the same one:
/// left stick = throttle + strafe, right stick = pitch/yaw, grips = roll.</para>
/// </summary>
public static class VrFlightMapping
{
    /// <summary>How far a thumbstick must leave its centre for the digital
    /// strafe thrusters to fire: the pad's trigger threshold, so a stick pushed
    /// halfway already strafes.</summary>
    public const float StrafeThreshold = 0.5f;

    /// <summary>The four turn/throttle roles for this frame, in the controller's
    /// convention (dead zone and latch come later, in
    /// <see cref="JoystickFlightController.Update(in JoystickAxes, float)"/>).</summary>
    public static JoystickAxes Axes(in VrControllerState state) =>
        GamePadFlightRoles.Gather(state.Roll, state.Throttle, state.Yaw, state.Pitch,
            GamePadFlightRoles.DefaultLayout);

    /// <summary>The strafe bits the left stick asks for: past
    /// <see cref="StrafeThreshold"/> to the left or the right, the same
    /// <see cref="ShipControlState"/> buttons the Q/E keys and the joystick's
    /// side thrusters set (native TK_ThrustLeft/TK_ThrustRight).</summary>
    public static int StrafeBits(float strafe) => strafe switch
    {
        <= -StrafeThreshold => ShipControlState.LeftButton,
        >= StrafeThreshold => ShipControlState.RightButton,
        _ => 0,
    };
}
