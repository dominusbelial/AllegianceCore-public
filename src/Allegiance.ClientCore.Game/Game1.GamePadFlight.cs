using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame;

// The desktop and browser call exactly the same pad bindings/axis override.
public sealed partial class Game1
{
    /// <summary>
    /// P1118 — which analog source's throttle latch carries the throttle this
    /// frame. The pad/touch latch (<see cref="_gamePadFlight"/>) and the VR
    /// controller's latch (<c>_vrFlight</c>, in <c>Game1.VrInput.cs</c>) are
    /// separate instances, each updated at most once per frame; the arbiter
    /// decides whose latched value is folded in (the one that moved last), so no
    /// latch sees two different axis sets in one frame. Flat play never leaves
    /// the pad: with no VR source the pad owns it exactly as before.
    /// Created on first use rather than by a field initialiser, so a
    /// <see cref="Game1"/> built without running constructors (the headless tests)
    /// has one too.
    /// </summary>
    private FlightThrottleArbiter? _throttleArbiter;

    /// <summary>P1145 A-01b — did an analogue stick's throttle latch take over
    /// this frame (native's <c>bThrottleChange</c>, the <c>fabs(axis −
    /// fOldJoyThrottle) &gt; g_fJoystickDeadZone</c> edge at
    /// <c>WinTrek.cpp:10862-10869</c>, returned at <c>:11015</c> into
    /// <c>bControlsInUse</c> at <c>:8253</c>)? Set by the pad / touch / VR folds
    /// (the USB joystick's own edge is read directly in <c>UpdateFlying</c>), read
    /// and cleared once per flying frame by the autopilot disengage check. A
    /// resting stick never sets it: the latch only reports a take-over edge.
    /// </summary>
    private bool _analogThrottleMoved;

    /// <summary>P1146 A-01c — the pilot throttle writers that fired in the current
    /// flying frame (<see cref="FlightInput.ThrottleWriter"/>): native's
    /// <c>bThrottleChange</c> sources, which count whether or not the axis value
    /// actually moved (WinTrek.cpp:10917-10975, returned at :11015 into
    /// <c>bControlsInUse</c> at :8253). Each writer site ORs its bit in — the
    /// keyboard steps/presets (<c>Game1.FlightInput.cs</c>, browser
    /// <c>Game1.Flight.cs</c> / <c>Game1.KeyboardActions.cs</c>), the wheel, match
    /// speed, and the pad / touch shoulder steps — and the host's disengage
    /// check folds it through <see cref="FlightInput.ThrottleChange"/> and clears it
    /// once per frame. The autopilot plan's own throttle and the hangar / launch /
    /// training / pane resets never touch it (they are not pilot input).
    /// Declared here because this partial is compiled into BOTH heads.</summary>
    private FlightInput.ThrottleWriter _throttleWriters;

    /// <summary>See <see cref="_throttleArbiter"/>.</summary>
    private FlightThrottleArbiter ThrottleArbiter => _throttleArbiter ??= new();

    /// <summary>
    /// P499 — post-Translate gamepad override over a keyboard-based command,
    /// the same shape as the P380 joystick block above: a connected pad's
    /// analog sticks override the turn axes (when outside deadzone) and latch
    /// the throttle; its buttons OR into stateM alongside the keyboard (fire /
    /// booster, never replace); its shoulder buttons step the P445 throttle
    /// axis exactly like the = / - keys. Returns the (possibly unchanged)
    /// command.
    /// </summary>
    private FlightCommand ApplyGamePadFlight(FlightCommand cmd)
        => CurrentPadState() is { IsConnected: true } pad ? ApplyGamePadFold(cmd, pad) : cmd;

    /// <summary>
    /// The pad fold itself, for the caller that already sampled the pad state.
    /// The desktop composition samples the pad once per frame and hands the same
    /// state here (<c>Game1.FlightSources.cs</c>); a separate name keeps
    /// <see cref="ApplyGamePadFlight"/> the single "read the pad and fold it"
    /// entry point the browser head and its tests call.
    /// </summary>
    private FlightCommand ApplyGamePadFold(FlightCommand cmd, in GamePadState gp)
    {
        var raw = GamePadFlightRoles.Gather(
            gp.ThumbSticks.Left.X, gp.ThumbSticks.Left.Y,
            gp.ThumbSticks.Right.X, gp.ThumbSticks.Right.Y,
            GamePadFlightRoles.DefaultLayout);
        var gpr = _gamePadFlight.Update(raw);
        // P1118 — the pad's latch only carries the throttle when it is the source
        // that moved last; the VR controller has its own latch and the arbiter
        // hands the throttle between them (see FlightThrottleArbiter). P1120 — the
        // arbiter also needs to know whether this latch holds a live throttle, so a
        // VR tracking blip can leave the throttle with the VR when the pad is idle.
        ThrottleArbiter.NotePad(raw.Throttle, gpr.ThrottleOverride, gpr.ThrottleMoved);
        // P1145 A-01b — native's throttle-axis edge disengages the autopilot.
        if (gpr.ThrottleMoved) _analogThrottleMoved = true;
        cmd = cmd with
        {
            Controls = cmd.Controls with
            {
                Yaw = gpr.YawActive ? gpr.Yaw : cmd.Controls.Yaw,
                Pitch = gpr.PitchActive ? gpr.Pitch : cmd.Controls.Pitch,
                Roll = gpr.RollActive ? gpr.Roll : cmd.Controls.Roll,
                Throttle = ThrottleArbiter.PadOwns
                    ? gpr.ThrottleOverride ?? cmd.Controls.Throttle
                    : cmd.Controls.Throttle,
            },
        };

        // Buttons: A (or right trigger) fires, B (or left trigger) boosts — the
        // same P221/P220 held-continuous semantics as Space / Shift. Use
        // FireContribution so group-fire/single-weapon selection still applies.
        // (MonoGame: face buttons live on gp.Buttons, triggers on gp.Triggers.)
        var b = gp.Buttons;
        if (b.A == ButtonState.Pressed || gp.Triggers.Right > 0.5f)
            cmd = cmd with { StateM = cmd.StateM | FlightInput.FireContribution(true, _groupFire, _selectedMount) };
        if (b.B == ButtonState.Pressed || gp.Triggers.Left > 0.5f)
            cmd = cmd with { StateM = cmd.StateM | ShipControlState.AfterburnerButton };

        // Shoulder throttle steps (RB up / LB down) — edge-detected like the
        // = / - keys so holding never re-fires, stepping the same P445 axis.
        // P1146 A-01c — a step that fires is a throttle WRITER (native's
        // TK_ThrottleUp/Down bThrottleChange, WinTrek.cpp:10917-10936), counted
        // whether or not the value moved (a saturated step at ±1 counts too).
        if (b.RightShoulder == ButtonState.Pressed && !_padRbWasDown)
        {
            _throttle = FlightInput.StepThrottleUp(_throttle);
            _throttleWriters |= FlightInput.ThrottleWriter.Step;
            Console.WriteLine($"[monogame] pad RB -> throttle {_throttle:F2}");
        }
        if (b.LeftShoulder == ButtonState.Pressed && !_padLbWasDown)
        {
            _throttle = FlightInput.StepThrottleDown(_throttle);
            _throttleWriters |= FlightInput.ThrottleWriter.Step;
            Console.WriteLine($"[monogame] pad LB -> throttle {_throttle:F2}");
        }
        _padRbWasDown = b.RightShoulder == ButtonState.Pressed;
        _padLbWasDown = b.LeftShoulder == ButtonState.Pressed;

        return cmd;
    }

}
