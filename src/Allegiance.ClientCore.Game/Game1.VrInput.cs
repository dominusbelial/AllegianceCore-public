using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.Core.Sim;
using Allegiance.ClientCore.MonoGame.Vr;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// P1115 — the VR Touch controller's slice of <see cref="Game1"/> (the same
/// partial class as the gamepad and touch slices). It is the ONLY place the
/// OpenXR action state meets the game: the sticks and grips are handed to the
/// pad's own <see cref="GamePadFlightRoles"/> mapper and a
/// <see cref="JoystickFlightController"/> (<see cref="VrFlightMapping"/>), which
/// dead-zones, rescales and latches the throttle exactly as a pad does (P1118:
/// its own instance, so a pad and the controllers never feed one latch twice in
/// a frame), and the
/// buttons OR into the same <see cref="FlightCommand"/> fields the gamepad slice
/// fills. There is no second flight model, and nothing here runs unless a VR
/// sink is attached with a tracked controller: keyboard and gamepad keep
/// working, both in VR and flat.
///
/// <para>The same slice also turns the aim pose into a pointer for the screens
/// that are the port's pointer surfaces (hangar and loadout, the starmap, the
/// intro and connect screens) by synthesising the <see cref="MouseState"/> they
/// already read, hit-tested on the screen quad the VR frame is showing
/// (<see cref="VrScreenPointer"/>). The trigger that fires in flight is the
/// pointer's click in those screens.</para>
/// </summary>
public sealed partial class Game1
{
    // The last flight state logged, so the log carries one line per change and
    // not one per frame (the headset-free proof reads these lines).
    private (float Throttle, float Yaw, float Pitch, float Roll) _vrLoggedAxes;
    private bool _vrNextWasDown, _vrPreviousWasDown, _vrNearestWasDown;

    // P1118 — the VR controller's OWN flight state (dead zone/rescale + native
    // throttle latch), separate from the pad/touch `_gamePadFlight` for the same
    // reason the USB joystick has its own (Game1.cs:1209-1213): one instance per
    // analog device, so no latch is fed two different axis sets in one frame. With
    // a pad connected and the controllers tracked, the pad's update and the VR
    // update used to alternate on the one instance; the throttle baseline and
    // take-over test of each source were then taken against the other's value.
    private readonly JoystickFlightController _vrFlight = new();
    private bool _vrFlightPresentLastFrame;

    /// <summary>P1120 — the VR device is there this frame (a frame sink is
    /// attached), whether or not its controllers are tracked: the latch belongs to
    /// the device, not to the tracking state.</summary>
    private bool VrFlightPresent => _vrHost is { Attached: true };

    /// <summary>P1118 — the VR source is contributing axes this frame: a sink is
    /// attached and its controller is tracked (the aim pose is valid).</summary>
    private bool VrFlightTracked => VrFlightPresent && _vrHost!.Controllers.Tracked;

    /// <summary>
    /// Drop the VR latch only when the VR DEVICE goes away (or a new one arrives),
    /// so a reconnect starts from a clean slate.
    ///
    /// <para>P1120 — a tracking loss is not the device going away. The Quest aim
    /// pose drops for a frame or a few during ordinary play (controller occluded,
    /// leaving the tracking volume); resetting the latch on that edge made the
    /// throttle fall back to the keyboard and, on return, the fresh first sample
    /// was only a baseline, so the latch never re-engaged while the stick still sat
    /// where the player left it — the throttle was gone until they moved it more
    /// than the dead zone. Native has no tracking concept at all: its one device's
    /// latch is never cleared by a sampling gap, only by a keyboard throttle command
    /// (<c>WinTrek/WinTrek.cpp:10923-10960</c>, <c>:10978-10985</c>).</para>
    /// </summary>
    private void SyncVrFlightSource()
    {
        bool present = VrFlightPresent;
        if (present == _vrFlightPresentLastFrame) return;
        _vrFlightPresentLastFrame = present;
        _vrFlight.Reset();
    }

    /// <summary>True while the aim pose is a pointer rather than a gun: the
    /// screens with a pointer (docked hangar/loadout, the starmap, the intro and
    /// connect screens) are exactly the ones outside flight. In flight the
    /// trigger fires and the sticks fly.</summary>
    private bool VrPointerActive => _vrHost is { Attached: true }
        && (_state != ClientState.Flying || _dockedActive);

    /// <summary>The pointer this frame: the VR aim ray's hit on the screen quad,
    /// as the left-button state the menus read, or null when the ray misses (or
    /// there is no VR pointer), in which case the real mouse applies.</summary>
    private MouseState? ReadVrPointerMouse()
    {
        if (!VrPointerActive) return null;
        var controllers = _vrHost!.Controllers;
        if (!controllers.AimValid) return null;
        var viewport = HudViewport;
        // A stereo frame draws a menu whole on the modal panel; the flat frame is
        // the virtual screen quad the presenter builds (VirtualScreen). A frame
        // that had eye views but drew no scene (the intro, the lobby) went out
        // flat, so the test is what was drawn, not what the headset offered.
        var (topLeft, topRight, bottomLeft, bottomRight) = _vrEyesDrawn
            ? VrScreenPointer.ModalCorners(viewport.Width, viewport.Height)
            : VrScreenPointer.FlatCorners(viewport.Width, viewport.Height);
        // A stereo frame's panel hangs in the seat, which snap turn may have turned.
        var (origin, direction) = _vrEyesDrawn && _vrSnap is { Active: true } snap
            ? (snap.Place(controllers.AimOrigin), snap.Point(controllers.AimDirection))
            : (controllers.AimOrigin, controllers.AimDirection);
        if (!VrScreenPointer.TryHit(origin, direction,
                topLeft, topRight, bottomLeft, bottomRight, out var uv)) return null;
        var (x, y) = VrScreenPointer.Pixel(uv, viewport.Width, viewport.Height);
        return new MouseState(x, y, 0,
            controllers.Select ? ButtonState.Pressed : ButtonState.Released,
            ButtonState.Released, ButtonState.Released, ButtonState.Released, ButtonState.Released);
    }

    /// <summary>The pointer the menus read: the VR aim pointer when it has a
    /// hit, otherwise the real mouse on the HUD image. Used by the screens with a pointer surface
    /// (see <see cref="ReadVrPointerMouse"/>).</summary>
    private MouseState PointerMouse => ReadVrPointerMouse() ?? HudMouse();

    /// <summary>The real mouse in the HUD's pixels. In a flat frame those are the
    /// window's; a stereo frame's HUD image keeps its size whatever the window's
    /// is, so the window is stretched over it.</summary>
    private MouseState HudMouse()
    {
        var mouse = Mouse.GetState();
        if (!_vrEyesDrawn) return mouse;
        var pp = GraphicsDevice.PresentationParameters;
        return OnHudImage(mouse, pp.BackBufferWidth, pp.BackBufferHeight);
    }

    /// <summary>The mouse moved onto the HUD image, its buttons and wheels as
    /// they were.</summary>
    private static MouseState OnHudImage(MouseState mouse, int windowWidth, int windowHeight)
    {
        var at = VrScreenPointer.OnHudImage(new Vector2(mouse.X, mouse.Y), windowWidth, windowHeight);
        return new MouseState((int)MathF.Floor(at.X), (int)MathF.Floor(at.Y), mouse.ScrollWheelValue, mouse.LeftButton,
            mouse.MiddleButton, mouse.RightButton, mouse.XButton1, mouse.XButton2, mouse.HorizontalScrollWheelValue);
    }

    /// <summary>A touch in the HUD's pixels, as <see cref="HudMouse"/>.</summary>
    private Vector2 WindowToHud(Vector2 at)
    {
        if (!_vrEyesDrawn) return at;
        var pp = GraphicsDevice.PresentationParameters;
        return VrScreenPointer.OnHudImage(at, pp.BackBufferWidth, pp.BackBufferHeight);
    }

    /// <summary>
    /// P1115 — post-Translate VR controller override over the keyboard command,
    /// the same shape as <see cref="ApplyGamePadFlight"/> and
    /// <see cref="ApplyTouchFlight"/>: the sticks/grips override the turn axes
    /// (through the VR controller's OWN <see cref="JoystickFlightController"/>
    /// dead zone/rescale and throttle latch, P1118), the left stick past the
    /// strafe threshold sets the side-thruster bits, and held buttons OR into
    /// stateM. Edge buttons fire the actions their keys would (missile with the
    /// same 250 ms throttle, target next/previous/nearest, the main menu).
    /// Returns the (possibly unchanged) command.
    /// </summary>
    private FlightCommand ApplyVrFlight(FlightCommand cmd)
    {
        if (_vrHost is not { Attached: true }) return cmd;
        var vr = _vrHost.Controllers;
        if (!vr.Tracked) return cmd;

        var axes = VrFlightMapping.Axes(vr);
        var gpr = _vrFlight.Update(axes);
        // P1118 — only the source that moved last carries the throttle; the VR latch
        // is separate from the pad's, so neither sees the other's axes in a frame.
        ThrottleArbiter.NoteVr(axes.Throttle, gpr.ThrottleMoved);
        // P1145 A-01b — native's throttle-axis edge disengages the autopilot.
        if (gpr.ThrottleMoved) _analogThrottleMoved = true;
        var before = cmd;
        cmd = cmd with
        {
            Controls = cmd.Controls with
            {
                Yaw = gpr.YawActive ? gpr.Yaw : cmd.Controls.Yaw,
                Pitch = gpr.PitchActive ? gpr.Pitch : cmd.Controls.Pitch,
                Roll = gpr.RollActive ? gpr.Roll : cmd.Controls.Roll,
                Throttle = ThrottleArbiter.VrOwns
                    ? gpr.ThrottleOverride ?? cmd.Controls.Throttle
                    : cmd.Controls.Throttle,
            },
            // Side thrusters: the same bits the Q/E keys and the joystick's
            // strafe buttons set.
            StateM = cmd.StateM | VrFlightMapping.StrafeBits(vr.Strafe),
        };

        // Held buttons, the P221 fire / P220 booster semantics of the keys.
        if (vr.Select)
            cmd = cmd with { StateM = cmd.StateM | FlightInput.FireContribution(true, _groupFire, _selectedMount) };
        if (vr.Afterburner)
            cmd = cmd with { StateM = cmd.StateM | ShipControlState.AfterburnerButton };

        // Fire missile: held, with the same ~250 ms send throttle as the key and
        // touch paths (the magazine's load deadline stays the limiter).
        long nowMs = ClientNowMilliseconds;
        if (vr.Missile)
        {
            if (nowMs - _lastMissileSendMs >= 250 && _session.World.MissileLock.IsReady)
            {
                _lastMissileSendMs = nowMs;
                _session.SendFireMissile();
                Console.WriteLine("[vr] missile -> FIRE_MISSILE(70)");
            }
        }
        else
        {
            _lastMissileSendMs = ClientNowMilliseconds - 250;
        }

        // Target edges, reusing the T key's and the unbound TK_Target* actions'
        // own selection path (SelectRemainderTarget).
        if (vr.NextTarget && !_vrNextWasDown)
        {
            HandleTargetCycleKey();
            Console.WriteLine("[vr] controller next target");
        }
        if (vr.PreviousTarget && !_vrPreviousWasDown)
        {
            SelectRemainderTarget("Target", StepDirection.Previous);
            Console.WriteLine("[vr] controller previous target");
        }
        if (vr.NearestTarget && !_vrNearestWasDown)
        {
            SelectRemainderTarget("Target", StepDirection.Nearest);
            Console.WriteLine("[vr] controller nearest target");
        }
        _vrNextWasDown = vr.NextTarget;
        _vrPreviousWasDown = vr.PreviousTarget;
        _vrNearestWasDown = vr.NearestTarget;

        // The menu button's tap (the presenter turns a hold into a recenter).
        if (vr.Menu)
        {
            ToggleMainMenu();
            Console.WriteLine("[vr] controller menu");
        }

        LogVrFlight(before, cmd, gpr);
        return cmd;
    }

    /// <summary>One log line per change of what the controller contributed, so
    /// the headset-free proof can show the action state reaching the flight
    /// command. The axes are the dead-zoned, latched ones the sim receives, and
    /// the buttons are the stateM bits this slice set.</summary>
    private void LogVrFlight(in FlightCommand before, in FlightCommand after, in JoystickFlightResult gpr)
    {
        var axes = (Throttle: after.Controls.Throttle, Yaw: after.Controls.Yaw,
            Pitch: after.Controls.Pitch, Roll: after.Controls.Roll);
        bool changed = MathF.Abs(axes.Throttle - _vrLoggedAxes.Throttle) >= 0.01f
            || MathF.Abs(axes.Yaw - _vrLoggedAxes.Yaw) >= 0.01f
            || MathF.Abs(axes.Pitch - _vrLoggedAxes.Pitch) >= 0.01f
            || MathF.Abs(axes.Roll - _vrLoggedAxes.Roll) >= 0.01f
            || after.StateM != before.StateM;
        if (!changed) return;
        _vrLoggedAxes = axes;
        Console.WriteLine($"[vr] flight input: throttle {axes.Throttle:0.00} yaw {axes.Yaw:0.00} " +
                          $"pitch {axes.Pitch:0.00} roll {axes.Roll:0.00}{(gpr.ThrottleOverride is null ? " (throttle: keys)" : "")}");
    }
}
