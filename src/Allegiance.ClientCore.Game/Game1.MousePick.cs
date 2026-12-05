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
        bool left = ms.LeftButton == ButtonState.Pressed;
        bool right = ms.RightButton == ButtonState.Pressed;
        bool middle = ms.MiddleButton == ButtonState.Pressed;

        if (_mouseFlightEnabled && !CommandCameraActive)
        {
            int fire = 0;
            // Left = TK_FireWeapon (55): held, continuous like Space.
            if (left)
                fire |= FlightInput.FireContribution(true, _groupFire, _selectedMount);

            // Middle = TK_FireMissile (56): held, throttled like Left Ctrl.
            if (middle)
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

        // Pointer mode (virtual joystick off): clicks pick; no fire.
        HandlePointerPickClick(ms, left, right);
        return 0;
    }

    private short _positionBuoyId = 30000;

    // WinTrek/console.cpp:1940-1972: a visible recipient can receive a
    // waypoint order on empty space; an explicit Build permits tower layers.
    // A click lands on the XY plane; a drag selects native height (:1705-1735).
    private void IssueCommandAtPosition(MouseState mouse)
    {
        List<AutopilotTarget> recipients;
        short sector;
        bool layer;
        lock (_session.Gate)
        {
            var world = _session.World;
            recipients = CommandFanout.Recipients(_commandGroup, _commandee, _commandRecipientColumn >= 4,
                (short)_commandWing, world.MyShipId ?? -1, world.Ships, world.MySideId);
            sector = RenderSector(CurrentOwnSector() ?? -1);
            layer = recipients.Any(r => world.Ships.TryGetValue(r.Id, out var ship) && ShipIsLayer(ship.HullId));
        }
        if (recipients.Count == 0 || sector < 0) return;
        if (LiveComposeState == NativeComposeState.Command && _commandVerb != OrderChange.CidGoto
            && !(_commandVerb == OrderChange.CidBuild && layer)) return;
        if (!_commandCamera.TryPickPosition(new Vector2(_ptrDragStart.X, _ptrDragStart.Y),
            new Vector2(mouse.X, mouse.Y), GraphicsDevice.Viewport, out var point)) return;
        short verb = LiveComposeState == NativeComposeState.Command ? _commandVerb : OrderChange.CidDefault;
        lock (_session.Gate)
            while (_session.World.CommandBuoys.ContainsKey(_positionBuoyId)) _positionBuoyId--;
        var buoy = new DataBuoyIGC([point.X, point.Y, point.Z], sector, DataBuoyIGC.CBuoyWaypoint, _positionBuoyId--, true);
        foreach (var recipient in recipients)
            _session.SendChatBuoy("", Allegiance.Core.Sim.ChatTarget.Individual, recipient.Id, buoy, commandId: verb);
        SetComposeState(NativeComposeState.NotComposing);
        Console.WriteLine($"[monogame] pointer: position order {verb} sector {sector} to {recipients.Count} ships");
    }

    /// <summary>
    /// P587 — build a world→normalized-screen projector for the CURRENT flight
    /// camera framing (mirrors the targeting pass's camera selection so the
    /// pick hits where the pilot sees the model). Returns false when the own
    /// pose cannot be projected (caller aborts the pick).
    /// </summary>
    private bool TryPointerProjection(SimVec simPos, Orientation simOrient, out Func<SimVec, (float Sx, float Sy)?> project)
    {
        project = null!;
        var xnaPos = PoseConverter.ToXna(simPos);
        var rot = PoseConverter.ToXnaRotation(simOrient);
        float aspect = GraphicsDevice.Viewport.AspectRatio;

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
        return true;
    }


}
