using System.Collections.Generic;
using Allegiance.Core;
using Allegiance.Core.Wire;
using Allegiance.Core.Sim;
using Allegiance.ClientCore.State;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using NumericsVec2 = System.Numerics.Vector2;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// The mouse-input slice of <see cref="Game1"/> (P587). Partial class — shares
/// the <c>Game1</c> type, so private field/method access across the split files
/// is unaffected.
///
/// <para>Native has TWO mouse modes toggled by TK_ToggleMouse (WinTrek.cpp:
/// 9289-9298, <c>m_bEnableVirtualJoystick</c>; the port binds it to <b>M</b>,
/// <c>_mouseFlightEnabled</c>):</para>
/// <list type="bullet">
/// <item><b>Virtual joystick ON</b> (the mouse flies the ship): the buttons
/// follow <c>mouseButtonCommandMap</c> in <c>Artwork/defaultinputmap.mdl</c> —
/// <c>(0,55) (2,56) (9,58) (8,59) (1,90)</c>, i.e. left = TK 55
/// (<c>TK_FireWeapon</c>), middle = TK 56 (<c>TK_FireMissile</c>), wheel =
/// throttle up/down (58/59, already ported P445), right = TK 90
/// (<c>TK_TargetCenter</c>). The joystick <c>buttonCommandMap</c> triple
/// <c>(0,0,55) (0,1,56)</c> confirms 55 = FireWeapon and 56 = FireMissile.</item>
/// <item><b>Virtual joystick OFF</b> (the mouse is a free POINTER): clicks pick
/// per <c>console.cpp</c> <c>ResolvePick</c> (:1857-1900) / <c>PickObject</c>
/// (:1912-1990) — left = OWN-SIDE ships (make them the command recipient),
/// right = whatever <c>LegalCommand</c> allows, <b>stations included</b>; a
/// right-click issues the default command (<c>c_cidDefault</c> → the ship's
/// default order, e.g. dock a friendly base) which sets the command target and
/// the autopilot (SetTarget :8823). A drag &gt; 100 px² cancels the pick.</item>
/// </list>
/// </summary>
public sealed partial class Game1
{
    /// <summary>
    /// P587 — called every flying frame from <see cref="Game1.FlightInput.UpdateFlying"/>.
    /// Dispatches the mode-dependent mouse buttons (native's two TK_ToggleMouse
    /// modes). Returns the fire stateM bits the mouse contributes in
    /// virtual-joystick mode (0 when the mouse is in pointer mode), so the
    /// caller ORs it into the translated command — the same unified
    /// <c>IsTrekKeyDown(TK_FireWeapon, bReadKeyboard)</c> shape native uses
    /// (WinTrek.cpp:10876).<br/>
    /// <b>Virtual joystick ON:</b> left = fire weapon (held), middle = fire
    /// missile (held, shared 250 ms throttle), right = target centre (edge).<br/>
    /// <b>Virtual joystick OFF:</b> no fire; left/right are pointer picks
    /// (see <see cref="HandlePointerPickClick"/>).
    /// </summary>
    private int HandleFlightMouseButtons(MouseState ms)
    {
        bool films = MouseFilms;
        var all = ms;
        ms = WithoutFilmButtons(ms);
        bool left = ms.LeftButton == ButtonState.Pressed;
        bool right = ms.RightButton == ButtonState.Pressed;
        bool middle = ms.MiddleButton == ButtonState.Pressed;
        if (films) { (_ptrLeftDown, _ptrRightDown, _ptrLeftWasDown, _ptrRightWasDown) = (false, false, all.LeftButton == ButtonState.Pressed, all.RightButton == ButtonState.Pressed); return 0; }   // F2H

        if (_mouseFlightEnabled && !CommandCameraActive)
        {
            int fire = 0;
            // Left = TK_FireWeapon (55): held, continuous like Space.
            if (left)
                fire |= FlightInput.FireContribution(true, _groupFire, _selectedMount);

            // Middle = TK_FireMissile (56): held, throttled like Left Ctrl.
            if (middle && !AiPilotFlies)
            {
                long nowMs = Environment.TickCount64;
                if (nowMs - _lastMissileSendMs >= 250)
                {
                    _lastMissileSendMs = nowMs;
                    _session.SendFireMissile();
                    Console.WriteLine("[monogame] fire missile (mouse middle) -> FIRE_MISSILE(70)");
                }
            }

            // Right = TK_TargetCenter (90): edge-triggered like the ' key.
            if (right && !_ptrRightWasDown)
                SelectCentermostTarget();

            _ptrRightWasDown = right;
            return fire;
        }

        // LV1 — native picks nothing in vmOverride (console.cpp:3276-3282).
        if (LaunchShotRunning && _launchView!.Look == Rendering.LaunchViewLook.Classic)
        {
            (_ptrLeftDown, _ptrRightDown, _ptrLeftWasDown, _ptrRightWasDown) = (false, false, left, right);
            return 0;
        }
        // Pointer mode (virtual joystick off): clicks pick; no fire.
        HandlePointerPickClick(ms, left, right);
        return 0;
    }

    /// <summary>
    /// P587 — build a world→normalized-screen projector for the CURRENT flight
    /// camera framing (mirrors the targeting pass's camera selection so the
    /// pick hits where the pilot sees the model). Returns false when the own
    /// pose cannot be projected (caller aborts the pick).
    /// </summary>
    private bool TryPointerProjection(SimVec simPos, Orientation simOrient, out Func<SimVec, (float Sx, float Sy)?> project) =>
        TryPointerProjection(simPos, simOrient, out project, out _);

    private bool TryPointerProjection(SimVec simPos, Orientation simOrient, out Func<SimVec, (float Sx, float Sy)?> project,
        out Func<SimVec, float, PickArea?> area)
    {
        project = null!;
        area = null!;
        var xnaPos = PoseConverter.ToXna(simPos - _ownDrawnBehind);   // OS4 — the camera hangs on the drawn ship
        var rot = PoseConverter.ToXnaRotation(simOrient);
        float aspect = HudViewport.AspectRatio;

        Matrix view, projection;
        Vector3 eye;
        if (_camSmoothInit)
        {
            eye = _camDisplay.Eye;
            view = Matrix.CreateLookAt(Vector3.Zero, _camDisplay.Forward,
                Vector3.Transform(Vector3.Up, _camDisplay.Orient));
            projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(_camDisplay.FovDeg), aspect, 10, 80000);
        }
        else if (_cameraMode == CameraMode.Cockpit)
            (view, projection) = _cockpitCamera.Matrices(xnaPos, rot, aspect, out eye);
        else if (_directorActive)
            (view, projection) = _chaseCamera.Matrices(xnaPos, rot, aspect, 0f, out eye, _myRenderRadius);
        else
            (view, projection, eye) = ComputeFlightCamera(xnaPos, rot, simOrient, aspect, 0f);
        var viewProj = view * projection;

        project = p =>
        {
            var rel = PoseConverter.ToXna(p) - eye;
            var clip = Vector4.Transform(new Vector4(rel.X, rel.Y, rel.Z, 1f), viewProj);
            if (clip.W <= 1e-6f) return null;
            float sx = clip.X / clip.W;
            float sy = clip.Y / clip.W;
            if (MathF.Abs(sx) > 1f || MathF.Abs(sy) > 1f) return null;
            return (sx, sy);
        };
        // Beside a base its middle can be off the screen while its walls fill it.
        area = (p, radius) =>
        {
            var rel = PoseConverter.ToXna(p) - eye;
            var clip = Vector4.Transform(new Vector4(rel.X, rel.Y, rel.Z, 1f), viewProj);
            return clip.W <= 1e-6f || radius <= 0f ? null
                : new PickArea(clip.X / clip.W, clip.Y / clip.W, radius * MathF.Abs(projection.M11) / clip.W, radius * MathF.Abs(projection.M22) / clip.W);
        };
        return true;
    }


}
