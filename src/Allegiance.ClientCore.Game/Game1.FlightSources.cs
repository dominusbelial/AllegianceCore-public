using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// P1118 — the analog-source composition of one flying frame, split out of
/// <c>UpdateFlying</c> so the order, the pad/touch
/// exclusivity and the throttle hand-off live in one readable place, and so a
/// headless test can drive the real composition with a synthetic pad (no test
/// host has a gamepad device to query).
///
/// <para>Order and precedence, unchanged from P499/P501/P1115: the USB joystick
/// has already had its chance at the turn axes; an active gamepad wins the
/// pad/touch slot (touch overlay hidden, touch ignored), otherwise touch takes
/// it; the VR controller is folded last, so a tracked controller wins the turn
/// axes over a pad's sticks while the pad's buttons still OR in from its fold.
/// Every analog source skips the frame while chat is being composed.</para>
///
/// <para>P1118 adds the throttle hand-off: the pad/touch latch and the VR latch
/// are separate <see cref="JoystickFlightController"/> instances (each updated at
/// most once per frame), and <see cref="FlightThrottleArbiter"/> picks which
/// latched value this frame's throttle carries — the source whose throttle axis
/// moved last. Losing a source hands the throttle to the other one (or to the
/// keyboard) on that frame. P1120 narrows that: a VR tracking loss is not a lost
/// source, so it neither hands the throttle away nor resets the VR latch's
/// engagement — only a source that really goes away, or a pad/touch latch that is
/// being flown, takes the throttle over. See the type's remarks for the native
/// rule this generalises (<c>WinTrek.cpp:10855-10882</c>).</para>
/// </summary>
public sealed partial class Game1
{
    private FlightCommand ApplyAnalogFlightSources(
        FlightCommand cmd, bool composing, bool joystickTurnActive, GamePadState? pad)
    {
        // P1118 — the VR latch belongs to the VR device: SyncVrFlightSource drops it
        // only when the sink goes away, BEFORE the pad/touch source folds, so the
        // hand-off happens on that frame with a live value instead of a frame later.
        // P1120 — a tracking loss is NOT the device going away: it must not drop the
        // latch or hand the throttle on (the aim pose blips for a frame or a few on a
        // Quest), so the throttle comes back on the frame tracking does.
        SyncVrFlightSource();

        bool padConnected = pad is { IsConnected: true };
        bool touchPresent = !padConnected && TouchAvailable();
        // Hand the throttle on when the source that owns it is gone this frame (its
        // device disappeared, or the pad/touch panel went away), so it never stays
        // with an absent source (or with a stale latch). A VR tracking blip stays
        // with the VR unless the pad/touch latch is actually flying.
        ThrottleArbiter.Sync(padConnected || touchPresent, VrFlightPresent, VrFlightTracked);

        if (!composing && !joystickTurnActive)
        {
            if (pad is { IsConnected: true } connected)
                cmd = ApplyGamePadFold(cmd, connected);
            else if (touchPresent)
                cmd = ApplyTouchFlight(cmd);
        }
        if (!composing)
            cmd = ApplyVrFlight(cmd);
        return cmd;
    }

    /// <summary>Fold the bound joysticks into the frame's command. The keyboard stays the base
    /// layer: a turn axis replaces it only outside its dead zone, and buttons are added to it.
    /// Native reads all of it in <c>SenseJoystick</c> (<c>WinTrek.cpp:10818-11016</c>).</summary>
    private FlightCommand ApplyJoystickFlight(FlightCommand cmd, in JoystickBindingFrame frame,
        out bool turnActive, out bool strafeActive, out bool throttleMoved)
    {
        turnActive = strafeActive = throttleMoved = false;
        if (!frame.AnyBound) return cmd;
        var jsr = _joystickFlight.Update(frame.Axes, frame.DeadZones);
        cmd = cmd with
        {
            Controls = cmd.Controls with
            {
                // A turn axis only overrides the keyboard base layer when it
                // is outside the deadzone (active); a centered stick leaves the
                // keyboard arrow value standing, exactly the task-prescribed
                // "override when outside deadzone" shape.
                Yaw = jsr.YawActive ? jsr.Yaw : cmd.Controls.Yaw,
                Pitch = jsr.PitchActive ? jsr.Pitch : cmd.Controls.Pitch,
                Roll = jsr.RollActive ? jsr.Roll : cmd.Controls.Roll,
                // Latched throttle: null keeps the keyboard/idle (-1) value.
                Throttle = jsr.ThrottleOverride ?? cmd.Controls.Throttle,
            },
        };
        turnActive = jsr.TurnAxesActive;
        // P1145 A-01b — a throttle-axis take-over on this stick is
        // native's bThrottleChange (:10862-10869 → returned at :11015).
        throttleMoved = jsr.ThrottleMoved;

        // Merge joystick buttons with the keyboard's (native's
        // IsTrekKeyDown(TK_*, bReadKeyboard) unified check): fire uses the
        // same group/single-weapon selection as the Space key, booster the
        // same AfterburnerButton bit as Shift.
        if (frame.Fire)
            cmd = cmd with { StateM = cmd.StateM | FlightInput.FireContribution(true, _groupFire, _selectedMount) };
        if (frame.Booster)
            cmd = cmd with { StateM = cmd.StateM | ShipControlState.AfterburnerButton };
        // Side thrusters, the same bits as the strafe keys (FlightInput.Translate).
        if (frame.StrafeLeft)
            cmd = cmd with { StateM = cmd.StateM | ShipControlState.LeftButton };
        if (frame.StrafeRight)
            cmd = cmd with { StateM = cmd.StateM | ShipControlState.RightButton };
        if (frame.StrafeUp)
            cmd = cmd with { StateM = cmd.StateM | ShipControlState.UpButton };
        if (frame.StrafeDown)
            cmd = cmd with { StateM = cmd.StateM | ShipControlState.DownButton };
        // Like the keyboard check below, left and right strafe count as manual input.
        strafeActive = frame.StrafeLeft || frame.StrafeRight;
        return cmd;
    }
}
