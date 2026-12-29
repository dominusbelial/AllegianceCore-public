using Allegiance.ClientCore.State;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using SimVec = Allegiance.Core.Collision.Vector3;
using NumericsVec2 = System.Numerics.Vector2;
namespace Allegiance.ClientCore.MonoGame;
public sealed partial class Game1
{
    /// <summary>
    /// P587 — the pointer pick's hit-test radius, in NORMALIZED screen units
    /// (the screen spans [-1, 1] on each axis). Native hit-tests each visible
    /// model by its OWN screen radius (<c>ThingSite::GetScreenRadius</c>,
    /// console.cpp:1893-1899); this port's candidates carry no model radius, so
    /// it approximates with a fixed fraction of the half-screen. Chosen so a
    /// mid-sized base / ship fills comfortably inside it at typical distances.
    /// </summary>
    internal const float PointerPickRadius = 0.085f;

    /// <summary>P587 — squared pointer drag (in pixel units) above
    /// which a click is treated as a drag and the pick is cancelled — the port
    /// of native's &gt;100 px² drag test (console.cpp:1920-1925).</summary>
    internal const float PointerDragCancelSq = 100f;

    // Per-frame edge latches for the pointer-mode buttons (so a press that
    // straddles two frames still fires exactly once) and the drag tracker.
    private bool _ptrLeftWasDown;
    private bool _ptrRightWasDown;
    private bool _ptrLeftDown;
    private bool _ptrRightDown;
    private NumericsVec2 _ptrDragStart;

    /// <summary>
    /// P587 — the pointer-mode click actions (native <c>console.cpp</c>
    /// <c>Button</c>/<c>PickObject</c>): LEFT on an own-side ship makes it the
    /// command recipient (<c>_commandee</c>); RIGHT on a legal command target
    /// (any non-self ship, station, asteroid or warp — <b>stations included</b>)
    /// sets it as the autopilot target and ENGAGES the autopilot (native's
    /// default command → SetTarget/SetAccepted → the autopilot flies, and
    /// P575's DockApproach docks a friendly dockable station). A drag beyond the
    /// threshold cancels the pick (native &gt;100 px², console.cpp:1931).
    /// </summary>
    private void HandlePointerPickClick(MouseState ms, bool left, bool right)
    {
        if (PointerOverStarmap(ms))
        {
            _commandBarPressed = default;
            LeaveCommandBar();
            _ptrLeftDown = _ptrRightDown = false;
            _ptrLeftWasDown = left; _ptrRightWasDown = right;
            return;
        }
        var world = _session.World;
        if (world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own))
        {
            _ptrLeftDown = false; _ptrRightWasDown = false;
            return;
        }
        if (!TryOwnPose(out var pos, out var orient, out _))
        {
            _ptrLeftDown = false; _ptrRightWasDown = false;
            return;
        }

        // HUD-10 — the command bar owns clicks on its panel: a ship behind it is not picked.
        if (HandleCommandBarMouse(ms, left))
        {
            _ptrLeftDown = false;
            _ptrLeftWasDown = left; _ptrRightWasDown = right;
            return;
        }


        bool leftEdge = left && !_ptrLeftWasDown;
        bool leftReleased = !left && _ptrLeftWasDown;
        bool rightEdge = right && !_ptrRightWasDown;
        bool rightReleased = !right && _ptrRightWasDown;

        // Press: capture the press position (to tell a click from a drag) and
        // latch the edge (native captures on down, acts on release).
        if (leftEdge)
        {
            _ptrLeftDown = true;
            _ptrDragStart = new NumericsVec2(ms.X, ms.Y);
        }
        if (rightEdge)
        {
            _ptrRightDown = true;
            _ptrDragStart = new NumericsVec2(ms.X, ms.Y);
        }

        // Release: act only if the pointer barely moved (a click, not a drag).
        if (leftReleased)
        {
            bool wasClick = _ptrLeftDown && SquaredDrag(ms.X, ms.Y, _ptrDragStart) <= PointerDragCancelSq;
            bool wasDrag = _ptrLeftDown && (MathF.Abs(_ptrDragStart.X - ms.X) > 5 || MathF.Abs(_ptrDragStart.Y - ms.Y) > 5);
            _ptrLeftDown = false;
            if (wasDrag && _cameraMode == CameraMode.Command) SelectCommandRectangle(me, own, pos, orient, ms);

            else
            if (wasClick) ActOnLeftPick(me, own, pos, orient, ms);
        }
        if (rightReleased)
        {
            bool wasDown = _ptrRightDown;
            bool wasClick = wasDown && SquaredDrag(ms.X, ms.Y, _ptrDragStart) <= PointerDragCancelSq;
            _ptrRightDown = false;
            if (wasClick) ActOnRightPick(me, own, pos, orient, ms);
            else if (wasDown && _cameraMode == CameraMode.Command) IssueCommandAtPosition(ms);

        }

        _ptrLeftWasDown = left;
        _ptrRightWasDown = right;
    }

    private static float SquaredDrag(float x1, float y1, NumericsVec2 start)
    {
        float dx = (x1 - start.X), dy = (y1 - start.Y);
        return dx * dx + dy * dy;
    }

    /// <summary>P587 — LEFT pointer pick: resolve the nearest own-side ship
    /// within the pick radius of the cursor and make it the commandee (native
    /// <c>ResolvePick</c> with button==0, console.cpp:1874-1877).</summary>
    private void ActOnLeftPick(short me, ShipEntity own, SimVec pos, Orientation orient, MouseState ms)
    {
        var world = _session.World;
        List<CandidateObject> objs;
        lock (_session.Gate)
            objs = GatherSectorCandidates(world.Ships, world.Warps, world.Stations, world.Asteroids,
                                          me, RenderSector(own.SectorId), ShipRoleBits, StationRoleBits);
        AnchorCommandCandidates(objs);
        if (!TryPointerProjection(pos, orient, out var proj)) return;
        var cursor = NormalizedCursor(ms);
        var picked = ResolvePointerPick(objs, proj, cursor.X, cursor.Y, PointerPickRadius,
                                        world.MySideId, me, leftButton: true);
        if (picked is { } p)
        {
            // P784 — native PickShip (console.cpp:1776-1790): a left pick of a
            // friendly ship STARTS the MouseCommand compose when not composing
            // (the recipient then becomes the picked ship).
            bool wasComposing = LiveComposeState is not (NativeComposeState.NotComposing or NativeComposeState.Shell);
            if (LiveComposeState == NativeComposeState.NotComposing)
                SetComposeState(NativeComposeState.MouseCommand);
            bool shiftAdd = ActionDown(CommandSelectionKeys, "CommandSelectionAdd");
            // P818 — the same pick is native's chat-subject pick: the ship
            // becomes CHAT_INDIVIDUAL, SHIFT toggles it in/out of the group
            // (console.cpp:2155-2185, PickShip/ToggleSubject). Locked because it
            // reads the world roster.
            lock (_session.Gate) ApplyLeftPickSubjects(p, shiftAdd, wasComposing);
            ApplyCommandShipSelection(p, shiftAdd);
            ClearWingRecipient();
            Console.WriteLine($"[monogame] pointer: commandee {p.Name} (ship #{p.Id}) chat recipient {_chatTarget}");
        }
        else
        {
            // P818 — native: a click that picks no ship quits the compose
            // (console.cpp:2183-2187, the trailing QuitComposing in the
            // single-point branch).
            if (LiveComposeState is not (NativeComposeState.NotComposing or NativeComposeState.Shell))
                SetComposeState(NativeComposeState.NotComposing);
            if (_cameraMode == CameraMode.Command) { _commandGroup.Clear(); _commandee = null; ClearWingRecipient(); }

            Console.WriteLine("[monogame] pointer: no own-side ship under the cursor");
        }
    }

    /// <summary>P587 — RIGHT pointer pick: resolve the nearest legal command
    /// target within the pick radius of the cursor and set it as the autopilot
    /// target, ENGAGING the autopilot (native default command → target +
    /// autopilot; a friendly dockable station then docks via P575).</summary>
    private void ActOnRightPick(short me, ShipEntity own, SimVec pos, Orientation orient, MouseState ms)
    {
        var world = _session.World;
        List<CandidateObject> objs;
        lock (_session.Gate)
            objs = GatherSectorCandidates(world.Ships, world.Warps, world.Stations, world.Asteroids,
                                          me, RenderSector(own.SectorId), ShipRoleBits, StationRoleBits);
        AnchorCommandCandidates(objs);
        if (!TryPointerProjection(pos, orient, out var proj, out var area)) return;
        var cursor = NormalizedCursor(ms);
        var picked = ResolvePointerPick(objs, proj, cursor.X, cursor.Y, PointerPickRadius,
                                        world.MySideId, me, leftButton: false,
                                        o => o.Kind == TargetKind.Station ? area(o.Position, StationPickRadius(world, o.Id)) : null);
        ApplyRightPointerPick(picked, ms);
    }

    private void ApplyRightPointerPick(AutopilotTarget? picked, MouseState ms)
    {
        if (picked is { } p)
        {
            // HUD-8b — a pointer pick is native TK_TargetCenter/SetTarget, so it
            // also writes c_cmdCurrent (the red order arrow reads this slot).
            SendCurrentCommandToServer(p);
            if (_cameraMode == CameraMode.Command && _commandee is not null)
            {
                _autoTarget = p;
                TryIssueOrderToCommandee();
            }

            else
                EngageAutopilotToward(p, "pointer:");
            Console.WriteLine($"[monogame] pointer: target {p.Name} ({p.Kind}#{p.Id})");
        }
        else
        {
            if (_cameraMode == CameraMode.Command) IssueCommandAtPosition(ms);

            else
                Console.WriteLine("[monogame] pointer: no command target under the cursor");
        }
    }

    /// <summary>P587 — the cursor as normalized screen coords ([-1,1] on each
    /// axis, origin at screen centre), matching native's
    /// <c>point - rectImage.Center()</c> / halfwidth (console.cpp:1860-1862).</summary>
    private NumericsVec2 NormalizedCursor(MouseState ms)
    {
        int cx = HudViewport.Width / 2;
        int cy = HudViewport.Height / 2;
        float hw = HudViewport.Width * 0.5f;
        float hh = HudViewport.Height * 0.5f;
        float nx = hw <= 0f ? 0f : (ms.X - cx) / hw;
        // WinTrek/console.cpp:1860-1862 uses native y-up image points.
        // SDL's mouse is y-down; match the clip-space projector above.
        float ny = hh <= 0f ? 0f : (cy - ms.Y) / hh;
        return new NumericsVec2(nx, ny);
    }

    /// <summary>
    /// P587 — the pure pointer-pick resolver (the port of native
    /// <c>ResolvePick</c>, console.cpp:1857-1900): over the already-gathered
    /// candidate objects, project each to screen, keep only LEGAL candidates
    /// (LEFT = own-side ships; RIGHT = any non-self commandable kind), hit-test
    /// against the cursor within <paramref name="radius"/> (screen-position ±
    /// screen-radius, nearest to the cursor), and return the NEAREST legal one.
    /// Pure + static for unit testing.
    /// </summary>
    internal static AutopilotTarget? ResolvePointerPick(
        IReadOnlyList<CandidateObject> objs,
        Func<SimVec, (float Sx, float Sy)?> projectToScreen,
        float cursorSx, float cursorSy, float radius,
        short? mySideId, short selfId, bool leftButton,
        Func<CandidateObject, PickArea?>? areaOf = null)
    {
        AutopilotTarget? best = null;
        float bestD = float.MaxValue;
        foreach (var o in objs)
        {
            if (leftButton)
            {
                // Native button!=1 → only own-side ships (console.cpp:1874-1877).
                if (o.Kind != TargetKind.Ship || o.Id == selfId || o.SideId != mySideId) continue;
            }
            else
            {
                // Native button==1 → whatever LegalCommand(default) allows
                // (stations included); never self.
                if (o.Id == selfId) continue;
            }
            // Native: the cursor lies in the square around the object's whole size on screen (console.cpp:1893-1899).
            // The small fixed circle still takes a far object.
            var area = areaOf?.Invoke(o);
            bool inside = area is { } a && MathF.Abs(a.Sx - cursorSx) <= a.HalfWidth && MathF.Abs(a.Sy - cursorSy) <= a.HalfHeight;
            if ((inside ? (area!.Value.Sx, area.Value.Sy) : projectToScreen(o.Position)) is not { } scr) continue;
            float dx = scr.Item1 - cursorSx;
            float dy = scr.Item2 - cursorSy;
            float d = dx * dx + dy * dy;
            if (!inside && d > radius * radius) continue;
            if (d < bestD)
            {
                bestD = d;
                best = new AutopilotTarget(o.Kind, o.Id, o.Name);
            }
        }
        return best;
    }

    /// <summary>An object's place and half size on screen, in the pick's normalized units.</summary>
    internal readonly record struct PickArea(float Sx, float Sy, float HalfWidth, float HalfHeight);

    private float StationPickRadius(ClientWorld world, short id)
    {
        lock (_session.Gate)
            return world.Stations.TryGetValue(id, out var station)
                && _shopCatalog?.StationTypes?.TryGetValue(station.StationTypeId, out var type) == true ? type.Radius : 0f;
    }

    private void ApplyCommandShipSelection(AutopilotTarget p, bool shiftAdd)
    {
            if (_cameraMode == CameraMode.Command && shiftAdd)
            {
                if (_commandGroup.Count == 0 && _commandee is { } previous) _commandGroup.Add(previous);
                if (_commandGroup.Any(t => t.Id == p.Id)) _commandGroup.RemoveAll(t => t.Id == p.Id);
                else _commandGroup.Add(p);
                _commandee = _commandGroup.Count > 0 ? _commandGroup[0] : null;
            }

            else
            { _commandGroup.Clear(); _commandee = p; }
    }

}
