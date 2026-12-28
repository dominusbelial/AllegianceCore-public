using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame;

public sealed partial class Game1
{
    private readonly CommandCamera _commandCamera = new();
    private readonly HashSet<string> _commandHeld = new();
    // HUD-10 — the native command bar's selected verb/recipient/wing
    // (console.cpp:742-760,1134-1278). The verb overrides the resolver's default
    // for the next order; recipients/wing are stored for the bar display.
    private short _commandVerb;
    private int _commandRecipientColumn;

    /// <summary>A ship pick or drag selection replaces the recipient, as native
    /// does (SetRecipient CHAT_INDIVIDUAL / CHAT_GROUP / CHAT_NOSELECTION,
    /// console.cpp:1809,2146,2151,2166,2176): an earlier wing pick on the
    /// command bar must not keep fanning orders out to the whole wing.</summary>
    private void ClearWingRecipient()
    {
        if (_commandRecipientColumn >= 4) _commandRecipientColumn = -1;
    }
    private int _commandWing;
    private bool _commandCentered;
    private long _commandViewVersion;
    private bool CommandCameraActive => _cameraMode is CameraMode.Command or CameraMode.DroneFollow or CameraMode.DroneCockpit;

    private static readonly string[] CommandCameraActions = ["ViewCommand", "ToggleCommand", "TrackCommandView", "DroneFollow", "DroneCockpit"];

    // WinTrek.cpp:9894-9953. Use the live action map for edges AND held controls.
    private void HandleCommandKeys(KeyboardState keys, bool composing, float dt)
    {
        if (HandleCommandTransitions(keys, composing)) SetCommandPointerVisibility();
        if (_cameraMode != CameraMode.Command || composing || _ptrLeftDown) return;
        StepCommandCamera(keys, composing, dt, ReadCommandMouse(), HudViewport, CommandWindowActive);
    }

    private bool HandleCommandTransitions(KeyboardState keys, bool composing)
    {
        bool changed = false;
        foreach (var action in CommandCameraActions)
        {
            bool down = ActionDown(keys, action);
            bool fresh = down && !_commandHeld.Contains(action);
            if (down) _commandHeld.Add(action); else _commandHeld.Remove(action);
            if (!fresh || composing || !CommandInputActive) continue;
            if (action == "ToggleCommand")
            {
                _commandCamera.TopDown = !_commandCamera.TopDown;
                _commandCentered = false;
            }
            else if (action == "TrackCommandView")
            {
                _commandCamera.Tracking = !_commandCamera.Tracking;
                lock (_session.Gate) _session.World.PostSystemLine(_commandCamera.Tracking
                    ? "Command view tracking enabled" : "Command view tracking disabled");
            }
            else
            {
                changed |= ApplyCommandCameraMode(action);
            }
        }
        return changed;
    }

    private bool ApplyCommandCameraMode(string action)
    {
        var mode = action == "ViewCommand" ? CameraMode.Command
            : action == "DroneFollow" ? CameraMode.DroneFollow : CameraMode.DroneCockpit;
        if (mode != CameraMode.Command)
        {
            if (_commandee is null) SelectCommandee(false);
            if (!TryCommandedPose(out _, out _, out _)) return false;
        }
        ApplyCommandConsoleMode();
        _cameraMode = CommandCameraActive && mode == CameraMode.Command || _cameraMode == mode ? CameraMode.Cockpit : mode;
        StopOtherCommandCameras();
        CloseCommandStarmap();
        _commandCentered = false;
        if (_cameraMode == CameraMode.Command && CommandDockedActive)
        {
            lock (_session.Gate)
                if (_session.World.MyShipId is { } me && _session.World.Ships.TryGetValue(me, out var ship))
                    _session.SendViewClusterRequest(ship.SectorId);
        }
        return true;
    }

    private void StepCommandCamera(KeyboardState keys, bool composing, float dt, MouseState mouse,
        Microsoft.Xna.Framework.Graphics.Viewport vp, bool active)
    {
        if (_cameraMode != CameraMode.Command || composing || _ptrLeftDown) return;
        float Axis(string positive, string negative) => (ActionDown(keys, positive) ? 1 : 0) - (ActionDown(keys, negative) ? 1 : 0);
        float right = Axis("YawRight", "YawLeft") + .5f * Axis("ThrustRight", "ThrustLeft");
        float downAxis = Axis("PitchDown", "PitchUp") + .5f * Axis("ThrustDown", "ThrustUp");
        // Native 8px gutter / 12px divisor; suppress pan while selecting (8469).
        if (active && mouse.LeftButton != ButtonState.Pressed && mouse.RightButton != ButtonState.Pressed
            && mouse.X >= 0 && mouse.Y >= 0 && mouse.X < vp.Width && mouse.Y < vp.Height && !CommandStarmapExpanded)
        {
            right += CommandEdgePan(mouse.X, vp.Width);
            downAxis += CommandEdgePan(mouse.Y, vp.Height);
        }
        _commandCamera.Step(dt, right, downAxis, Axis("ZoomOut", "ZoomIn"), Axis("RollRight", "RollLeft"));
    }
    internal static float CommandEdgePan(int cursor, int extent) => cursor < 8 ? (cursor - 8) / 12f
        : extent - cursor < 8 ? (8 - (extent - cursor)) / 12f : 0;

    private void UpdateCommandFraming(Vector3 ownPosition)
    {
        lock (_session.Gate)
        {
            var world = _session.World;
            if (!_commandCentered)
            {
                Vector3 center = ownPosition;
                float radius = CommandOwnRadius;
                bool stationAnchor = false;
                if (world.MyShipId is { } me && world.Ships.TryGetValue(me, out var own)
                    && own.StationId >= 0 && world.Stations.TryGetValue(own.StationId, out var station))
                { center = new Vector3(station.Position[0], station.Position[1], station.Position[2]); radius = ResolveStationRadius(station); stationAnchor = true; }
                _commandCamera.Center(center, radius, stationAnchor: stationAnchor);
                _commandCentered = true;
            }
            if (world.ViewClusterVersion != _commandViewVersion && CommandViewerDocked)
            {
                _commandViewVersion = world.ViewClusterVersion;
                _commandCamera.Center(world.ViewedClusterPosition is { } position ? PoseConverter.ToXna(position) : Vector3.Zero,
                    0, explicitPosition: true);
            }
            if (!_ptrLeftDown && _commandCamera.Tracking && _autoTarget is { } target)
            {
                short sector = RenderSector(CurrentOwnSector() ?? -1);
                if (target.Kind == TargetKind.Ship)
                {
                    var tracked = CommandCamera.FollowSubject(world, target.Id, sector, sameSideOnly: false);
                    if (tracked?.Latest is { } pose)
                        _commandCamera.Follow(_poses.TryGetValue(tracked.ShipId, out var rendered)
                            ? PoseConverter.ToXna(rendered.Position) : PoseConverter.ToXna(pose.Position), HullLength(tracked.HullId) / 2);
                }
                else
                {
                    short targetSector = target.Kind switch
                    {
                        TargetKind.Station when world.Stations.TryGetValue(target.Id, out var stationTarget) => stationTarget.ClusterId,
                        TargetKind.Asteroid when world.Asteroids.TryGetValue(target.Id, out var asteroid) => asteroid.ClusterId,
                        TargetKind.Warp when world.Warps.TryGetValue(target.Id, out var warp) => warp.ClusterId,
                        TargetKind.Probe when world.Probes.TryGetValue(target.Id, out var probe) => probe.ClusterId,
                        TargetKind.Treasure when world.Treasures.TryGetValue(target.Id, out var treasure) => treasure.ClusterId,
                        _ => -1,
                    };
                    if (targetSector == sector && ResolveTargetPosition(target, out var position))
                        _commandCamera.Follow(PoseConverter.ToXna(position), TargetRadiusHint());
                }
            }
        }
    }

    private bool TryCommandedPose(out Vector3 position, out Matrix rotation, out float radius)
    {
        position = default; rotation = Matrix.Identity; radius = 10;
        lock (_session.Gate)
        {
            var world = _session.World;
            if (_commandee is not { } target || world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own)) return false;
            var ship = CommandCamera.FollowSubject(world, target.Id, RenderSector(own.SectorId));
            if (ship?.Latest is not { } update) return false;
            position = _poses.TryGetValue(ship.ShipId, out var rendered) ? PoseConverter.ToXna(rendered.Position) : PoseConverter.ToXna(update.Position);
            rotation = PoseConverter.ToXnaRotation(_poses.TryGetValue(ship.ShipId, out var posed) ? posed.Orientation : update.Orientation);
            if (_shopCatalog is { } catalog)
                for (int i = 0; i < catalog.Hulls.Count; i++)
                    if (catalog.Hulls[i].HullId == ship.HullId) { radius = catalog.Hulls[i].Length / 2; break; }
            return true;
        }
    }

    // training/mission5.cpp:95-105: docked command view has no hangar UI.
    // Use the actual ship station, including ghosts and training, for previews.
    private bool CommandViewerDocked => _session.World.MyShipId is { } me
        && _session.World.Ships.TryGetValue(me, out var own) && own.StationId >= 0;

    // Native console.cpp:2081-2178: select visible friendly ships in a drag
    // rectangle; Shift-click toggles individual recipients. The port uses its
    // existing screen-pick radius for overlap, and its existing order path per ship.
    internal static List<AutopilotTarget> ResolveCommandRectangle(IReadOnlyList<CandidateObject> candidates,
        Func<Allegiance.Core.Collision.Vector3, (float Sx, float Sy)?> project, Vector2 start, Vector2 stop,
        short? side, short self)
    {
        var selected = new List<AutopilotTarget>();
        float minX = MathF.Min(start.X, stop.X) - PointerPickRadius, maxX = MathF.Max(start.X, stop.X) + PointerPickRadius;
        float minY = MathF.Min(start.Y, stop.Y) - PointerPickRadius, maxY = MathF.Max(start.Y, stop.Y) + PointerPickRadius;
        foreach (var ship in candidates)
            if (ship.Kind == TargetKind.Ship && ship.SideId == side && ship.Id != self
                && project(ship.Position) is { } screen && screen.Sx >= minX && screen.Sx <= maxX && screen.Sy >= minY && screen.Sy <= maxY)
                selected.Add(new AutopilotTarget(ship.Kind, ship.Id, ship.Name));
        return selected;
    }

    private void SelectCommandRectangle(short me, Allegiance.ClientCore.State.ShipEntity own,
        Allegiance.Core.Collision.Vector3 position, Allegiance.Core.Sim.Orientation orientation, MouseState mouse)
    {
        if (!TryPointerProjection(position, orientation, out var project)) return;
        List<CandidateObject> candidates;
        lock (_session.Gate)
            candidates = GatherSectorCandidates(_session.World.Ships, _session.World.Warps, _session.World.Stations,
                _session.World.Asteroids, me, RenderSector(own.SectorId), ShipRoleBits, StationRoleBits);
        AnchorCommandCandidates(candidates);
        var vp = HudViewport;
        var start = new Vector2(_ptrDragStart.X / vp.Width * 2 - 1, 1 - _ptrDragStart.Y / vp.Height * 2);
        var end = new Vector2(mouse.X / (float)vp.Width * 2 - 1, 1 - mouse.Y / (float)vp.Height * 2);
        ApplyCommandRectangle(ResolveCommandRectangle(candidates, project, start, end, _session.World.MySideId, me));
    }

    private void ApplyCommandRectangle(List<AutopilotTarget> selected)
    {
        _commandGroup.Clear();
        _commandGroup.AddRange(selected);
        _commandee = _commandGroup.Count > 0 ? _commandGroup[0] : null;
        ClearWingRecipient();
        // P818 — native's drag rectangle sets CHAT_GROUP over the ships it
        // caught (console.cpp:2130-2147).
        if (_commandGroup.Count > 0)
            lock (_session.Gate) ApplyGroupSubjects(_commandGroup);
        // P784 — native Button's left-drag rectangle (console.cpp:2128-2138): a
        // non-empty selection STARTS the MouseCommand compose and sets the
        // Group recipient; an empty rectangle quits composing.
        if (_commandGroup.Count > 0)
        {
            if (LiveComposeState == NativeComposeState.NotComposing)
                SetComposeState(NativeComposeState.MouseCommand);
        }
        else if (LiveComposeState == NativeComposeState.MouseCommand)
            SetComposeState(NativeComposeState.NotComposing);
    }

    private readonly List<string> _commandHudLines = new();
    private readonly List<string?> _commandHudMarkNames = new();
    private readonly List<short> _commandHudMarks = new();
    private string? _commandHudCamera, _commandHudRecipients;
    private CameraMode _commandHudMode;
    private bool _commandHudTopDown, _commandHudActive;
    private string? _commandHudName;
    private int _commandHudRecipientCount = -1;
    private IReadOnlyList<string> BuildCommandHudLines()
    {
        if (CommandHudSuppressed) return Array.Empty<string>();
        lock (_session.Gate)
        {
            var world = _session.World;
            bool active = CommandCameraActive;
            string? name = _commandee?.Name;
            int count = Math.Max(_commandGroup.Count, _commandee is null ? 0 : 1);
            bool changed = _commandHudActive != active || _commandHudMode != _cameraMode
                || _commandHudTopDown != _commandCamera.TopDown || _commandHudName != name || _commandHudRecipientCount != count;
            if (changed)
            {
                _commandHudActive = active; _commandHudMode = _cameraMode; _commandHudTopDown = _commandCamera.TopDown;
                _commandHudName = name; _commandHudRecipientCount = count;
                _commandHudCamera = _cameraMode == CameraMode.Command ? (_commandCamera.TopDown ? "COMMAND: TOP DOWN" : "COMMAND: THREE QUARTER")
                    : $"COMMAND: {_cameraMode} - {_commandee?.Name}";
                _commandHudRecipients = $"RECIPIENTS: {count} | LEFT SELECT / DRAG | RIGHT ORDER";
            }
            bool marksChanged = _commandHudMarks.Count != world.HighlightedClusters.Count;
            if (!marksChanged)
                foreach (short id in _commandHudMarks)
                    if (!world.HighlightedClusters.Contains(id)) { marksChanged = true; break; }
            if (marksChanged)
            { _commandHudMarks.Clear(); _commandHudMarks.AddRange(world.HighlightedClusters); _commandHudMarks.Sort(); }
            bool labelsChanged = _commandHudMarkNames.Count != _commandHudMarks.Count;
            if (!labelsChanged)
                for (int i = 0; i < _commandHudMarks.Count; i++)
                    if (_commandHudMarkNames[i] != (world.Clusters.TryGetValue(_commandHudMarks[i], out var marked) ? marked.Name : null))
                    { labelsChanged = true; break; }
            // Sector labels can arrive after the highlight; retain that dependency too.
            int expected = active ? (_cameraMode == CameraMode.Command ? 2 : 1) : 0;
            foreach (short id in _commandHudMarks) if (world.Clusters.ContainsKey(id)) expected++;
            if (changed || marksChanged || labelsChanged || _commandHudLines.Count != expected)
            {
                _commandHudLines.Clear();
                if (active)
                {
                    _commandHudLines.Add(_commandHudCamera!);
                    if (_cameraMode == CameraMode.Command) _commandHudLines.Add(_commandHudRecipients!);
                }
                _commandHudMarkNames.Clear();
                foreach (short id in _commandHudMarks)
                {
                    _commandHudMarkNames.Add(world.Clusters.TryGetValue(id, out var sector) ? sector.Name : null);
                    if (sector.Name is { } sectorName) _commandHudLines.Add($"COMMANDER MARK: {sectorName}");
                }
            }
            return _commandHudLines;
        }
    }

    // The recipient button drawn as selected. Native's bar acts as tabs: the first one starts
    // selected (engine/button.cpp:966-970) and only a click on another moves it (:899-908).
    // A wing or a ship picked in the view leaves it where it was: console.cpp uses the bar for
    // its click event and nothing else (:748-750).
    private int _commandRecipientTab;

    // The button that holds the mouse from press to release (engine/button.cpp:705,727,731-744).
    private Rendering.CommandBarButton _commandBarPressed;

    /// <summary>The command bar's button under the mouse. Drawing, hover and clicks all ask here.</summary>
    private Rendering.CommandBarButton CommandBarHit(MouseState mouse, int width, int height, float progress, out bool onPanel)
    {
        onPanel = false;
        if (_cameraMode != CameraMode.Command || !CommandPaneAllowed || progress < 0.9f) return default;
        int x = mouse.X - (int)Rendering.CommandBarLayout.Left(width, progress);
        int y = mouse.Y - (int)Rendering.CommandBarLayout.Top(height, progress);
        if (CommandBarIsJet)
        {
            var jet = Rendering.Jet.JetCommandConsole.HitTest(x, y);
            onPanel = !jet.IsNone;
            return jet.Kind switch
            {
                Rendering.Jet.JetCommandControlKind.Wing => new(Rendering.CommandBarPart.Wing, 0),
                Rendering.Jet.JetCommandControlKind.Verb => new(Rendering.CommandBarPart.Verb, jet.Index),
                Rendering.Jet.JetCommandControlKind.Recipient => new(Rendering.CommandBarPart.Recipient, jet.Index),
                _ => default,
            };
        }
        onPanel = Rendering.CommandBarLayout.InPanel(x, y);
        return Rendering.CommandBarLayout.HitTest(x, y);
    }

    /// <summary>The bar's share of the left mouse button; true when the view must not see it.
    /// A recipient or verb acts when the button is let go on it (engine/button.cpp:731-744); the
    /// wing button opens its menu when it goes down (effect/combopane.cpp:359-365).</summary>
    private bool HandleCommandBarMouse(MouseState mouse, bool left)
        => HandleCommandBarMouseAt(mouse, left, HudViewport.Width, HudViewport.Height,
            _paneSlides.Progress(Rendering.SlidingPane.CommandPane, _nowSeconds));

    private bool HandleCommandBarMouseAt(MouseState mouse, bool left, int width, int height, float progress)
    {
        TrackCommandBar(mouse, width, height, progress);
        if (_commandBarPressed.Part != Rendering.CommandBarPart.None)
        {
            if (left) return true;
            var pressed = _commandBarPressed;
            _commandBarPressed = default;
            if (CommandBarHit(mouse, width, height, progress, out _) == pressed)
                TryCommandBarPickAt(mouse, width, height, progress, PlayCommandBarVerb);
            return true;
        }
        if (!left || _ptrLeftWasDown) return false;
        var button = CommandBarHit(mouse, width, height, progress, out bool onPanel);
        if (CommandBarIsJet || button.Part == Rendering.CommandBarPart.Wing)
            return TryCommandBarPickAt(mouse, width, height, progress, PlayCommandBarVerb);
        _commandBarPressed = button;
        return onPanel;
    }

    /// <summary>The verbs the current recipients accept, one bit per CommandID. Native
    /// <c>AdjustVerbs</c> (console.cpp:1628-1635) enables a verb when any one of them does
    /// (:159-173). A chat being written has its own recipients (:1284); everything else uses
    /// the command's, which start as the player's own ship (:1015-1016).</summary>
    private int LegalCommandVerbs()
    {
        lock (_session.Gate)
        {
            var world = _session.World;
            short me = world.MyShipId ?? -1;
            // This runs every frame: over the interface the loops below would box an enumerator (CB2).
            var ships = (Dictionary<short, Allegiance.ClientCore.State.ShipEntity>)world.Ships;
            static int Of(Allegiance.ClientCore.State.ShipEntity ship, short me) =>
                ship.ShipId == me ? Rendering.CommandBarButtons.LegalVerbs(PlayerInfo.PilotTypePlayer)
                : ship.Player is { } pilot ? Rendering.CommandBarButtons.LegalVerbs(pilot.PilotType)
                : Rendering.CommandBarButtons.AllVerbs;
            static int One(Allegiance.ClientCore.State.ClientWorld world, short id, short me) =>
                world.Ships.TryGetValue(id, out var ship) ? Of(ship, me) : 0;

            int verbs = 0;
            if (_commandGroup.Count == 0 && _commandRecipientColumn >= 4)
            {
                foreach (var ship in ships.Values)
                    if (ship.SideId == world.MySideId && ship.WingId == _commandWing) verbs |= Of(ship, me);
                return verbs;
            }
            if (LiveComposeState is NativeComposeState.Chat or NativeComposeState.Shell or NativeComposeState.Quick)
            {
                if (_chatRecipient.Count > 0)
                {
                    foreach (short id in _chatRecipient.Ships) verbs |= One(world, id, me);
                    return verbs;
                }
                var channel = _chatRecipient.Target;
                world.Ships.TryGetValue(me, out var own);
                foreach (var ship in ships.Values)
                    if (channel switch
                    {
                        ChatTarget.Everyone => true,
                        ChatTarget.FriendlySector => ship.SideId == world.MySideId && ship.SectorId == own?.SectorId,
                        ChatTarget.Wing => ship.SideId == world.MySideId && ship.WingId == own?.WingId,
                        _ => ship.SideId == world.MySideId,
                    }) verbs |= Of(ship, me);
                return verbs;
            }
            foreach (var target in _commandGroup) verbs |= One(world, target.Id, me);
            if (_commandGroup.Count == 0)
                verbs = _commandee is { } commandee ? One(world, commandee.Id, me) : Rendering.CommandBarButtons.LegalVerbs(PlayerInfo.PilotTypePlayer);
            return verbs;
        }
    }

    private void PlayCommandBarVerb()
    {
        if (ChatKeySound.OnVerb(LiveComposeState))
#if SMALLGAME
            PlayChatKeySound();
#else
            _sound?.PlayChatKey();
#endif
    }

    private bool TryCommandBarPickAt(MouseState mouse, int width, int height, float progress, Action? playVerb)
    {
        var button = CommandBarHit(mouse, width, height, progress, out _);
        if (button.Part == Rendering.CommandBarPart.Wing)
        {
            // A right-button drag in the view has the mouse (engine/pane.cpp:685-723).
            if (_ptrRightDown) return true;
            WingMenu.Open(mouse, width, height);
            _commandBarInside = default;
            return true;
        }
        if (button.Part == Rendering.CommandBarPart.Verb)
        {
            int verb = button.Column;
            // A disabled button takes the click and does nothing (engine/button.cpp:736).
            if (!CommandBarIsJet && (LegalCommandVerbs() & 1 << Rendering.CommandBarLayout.VerbCommandId(verb)) == 0) return true;
            // Every button of the bar clicks (WinTrek/trekmdl.cpp:662-663), and the verb adds its own cue.
            PlayCommandBarClick();
            // SIM-0317 — native OnVerbButton plays chatKeySound only away from
            // the shell state (console.cpp:1266), then arms the selected verb.
            playVerb?.Invoke();
            // P784 — native OnVerbButton then starts (from NotComposing) or
            // force-moves the compose to the COMMAND state
            // (console.cpp:1270-1273); Shell swallows the press (:1266).
            SetComposeState(ComposeMachine.Next(LiveComposeState, ComposeMachine.Trigger.VerbButton));
            _commandVerb = Rendering.CommandBarLayout.VerbCommandId(verb);
            Console.WriteLine($"[monogame] command verb -> {OrderLabel(_commandVerb)}");
            return true;
        }
        if (button.Part == Rendering.CommandBarPart.Recipient)
        {
            int recipient = button.Column;
            PlayCommandBarClick();
            _commandRecipientTab = recipient;
            // P784/P818 — native OnRecipientButton (console.cpp:1134-1192): Shell
            // swallows the press; from NotComposing it STARTS a chat compose;
            // from a composing state it only retargets. The column maps to the
            // native chat targets (console.cpp:13-18,1140-1187): 0 = Me
            // (Individual, the player's OWN ship), 1 = Sector (FriendlySector),
            // 2 = Team, 3 = All (Everyone), ≥4 = Wing (the wing combo's index).
            SetComposeState(ComposeMachine.Next(LiveComposeState, ComposeMachine.Trigger.RecipientButton));
            _commandRecipientColumn = recipient;
            _commandWing = recipient >= 4 ? recipient - 4 : _commandWing;
            if (LiveComposeState == NativeComposeState.Chat)
                ApplyRecipientButton(Rendering.CommandBarLayout.RecipientChatTarget(recipient));
            Console.WriteLine($"[monogame] command recipient -> column {recipient}");
            return true;
        }
        return false;
    }


    private short _positionBuoyId = 30000;

    // P1147 — the ONE per-client allocator for provisional buoy ids. Native
    // gives every buoy a fresh id from the client mission's own counter:
    // DataBuoyIGC.buoyID defaults to NA (Igc/igc.h:1921), so
    // CreateObject(OT_buoy, …) consumes GenerateNewBuoyID() = m_nextBuoyID++
    // (Igc/buoyigc.cpp:58, Igc/missionigc.h:852-855), and the id rides the
    // FM_CS_CHATBUOY export (clintlib/clintlib.cpp:2434-2440). The port
    // stands in with a per-client counter counting DOWN from 30000 (independent
    // client missions cannot share native's mission-wide counter — P1137),
    // skipping ids already claimed in the shared command-buoy table. Position
    // orders (below) AND both starmap cluster-goto call sites
    // (Game1.StarmapClick.cs RunConsolePickCluster, Game1.Panes.cs
    // IssueStarmapGoto) draw from THIS one allocator — never a second counter —
    // so two consecutive gotos from one client can never collide in a
    // receiver's (sender, id) provenance table (ClientWorld.Orders.cs
    // _senderBuoys).
    private short NextProvisionalBuoyId()
    {
        lock (_session.Gate)
            while (_session.World.CommandBuoys.ContainsKey(_positionBuoyId)) _positionBuoyId--;
        return _positionBuoyId--;
    }

    // WinTrek/console.cpp:1940-1972: a visible recipient can receive a
    // waypoint order on empty space; an explicit Build permits tower layers.
    // A click lands on the XY plane; a drag selects native height (:1705-1735).
    private void IssueCommandAtPosition(MouseState mouse) => IssueCommandAtPositionInViewport(mouse, HudViewport);

    private void IssueCommandAtPositionInViewport(MouseState mouse, Microsoft.Xna.Framework.Graphics.Viewport viewport)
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
            new Vector2(mouse.X, mouse.Y), viewport, out var point)) return;
        short verb = LiveComposeState == NativeComposeState.Command ? _commandVerb : OrderChange.CidDefault;
        // P1147 — the shared per-client allocator (NextProvisionalBuoyId), the
        // same one both starmap cluster-goto call sites draw from.
        var buoy = new DataBuoyIGC([point.X, point.Y, point.Z], sector, DataBuoyIGC.CBuoyWaypoint, NextProvisionalBuoyId(), true);
        foreach (var recipient in recipients) PlayerOrders(recipient.Id, verb);   // AC1
        foreach (var recipient in recipients)
            _session.SendChatBuoy("", Allegiance.Core.Sim.ChatTarget.Individual, recipient.Id, buoy, commandId: verb);
        SetComposeState(NativeComposeState.NotComposing);
        Console.WriteLine($"[monogame] pointer: position order {verb} sector {sector} to {recipients.Count} ships");
    }


    // WinTrek.cpp:7424-7544: shared tactical and source-ship camera numbers.
    private bool TryComputeCommandCamera(Vector3 ownPosition, float aspect, float dt,
        out (Matrix View, Matrix Projection, Vector3 Eye) camera)
    {
        if (_cameraMode == CameraMode.Command)
        { UpdateCommandFraming(ownPosition); camera = _commandCamera.Matrices(aspect); return true; }
        if (_cameraMode is CameraMode.DroneFollow or CameraMode.DroneCockpit)
        {
            if (TryCommandedPose(out var position, out var rotation, out var radius))
            {
                Vector3 eye; Matrix view, projection;
                if (_cameraMode == CameraMode.DroneCockpit)
                    (view, projection) = CommandCockpitCamera.Matrices(position, rotation, aspect, out eye);
                else
                    (view, projection) = CommandChaseCamera.Matrices(position, rotation, aspect, dt, out eye, radius);
                camera = (view, _cameraMode == CameraMode.DroneFollow ? CommandChaseProjection(projection, aspect) : projection, eye); return true;
            }
            _cameraMode = CameraMode.Chase;
        }
        camera = default; return false;
    }

}
