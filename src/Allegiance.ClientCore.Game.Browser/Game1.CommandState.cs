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
    private AutopilotTarget? _commandee;
    private LeaderBotCommand? _leaderBotCommand;
    private bool _pageDownKeyWasDown, _insertKeyWasDown, _xKeyWasDown;
    private readonly Audio.RipcordCountdownSound _ripcordCountdownSound = new();
    private int CommandRecipientColumn => _commandRecipientColumn;
    private int CommandWing => _commandWing;
    private short CommandVerb => _commandVerb;
    private CockpitCamera CommandCockpitCamera => _browserCockpit;
    private ChaseCamera CommandChaseCamera => _browserChase;
    private static Matrix CommandChaseProjection(Matrix projection, float aspect) =>
        Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(50), aspect, 10, ExternalCameras.FarPlane);
    private bool ProjectCommandNorth(out Vector2 north) => ProjectToScreen(
        new Vector3(0, 3 * CommandGridRenderer.Radius / 4, 0), _targetCamera.View, _targetCamera.Projection, _targetCamera.Eye, out north);
    private KeyboardState CommandSelectionKeys => _flightKeys;
    private bool CommandInputActive => _flightSession is not null;
    private bool CommandDockedActive => CommandViewerDocked;
    private bool CommandStarmapExpanded => StarmapOpen;
    private bool CommandWindowActive => IsActive;
    private bool CommandHudSuppressed => Watching;
    private static bool CommandPaneAllowed => true;
    private static bool CommandBarIsJet => false;   // the browser has Classic and Modern
    private float CommandOwnRadius => HullLength(_session.World.Ships.GetValueOrDefault(_session.World.MyShipId ?? -1)?.HullId ?? -1) / 2;
    // The browser has no VR: its HUD is always laid out in the canvas.
    /// <summary>LA1 — the desktop's menus grow with the window; here they keep their size, for which the browser has fonts.</summary>
    private Microsoft.Xna.Framework.Graphics.Viewport PageViewport => GraphicsDevice.Viewport;
    private Microsoft.Xna.Framework.Graphics.Viewport HudViewport => GraphicsDevice.Viewport;
    private NativeFonts? _nativeFonts;
    private Microsoft.Xna.Framework.Audio.SoundEffect? _commandOverSound;
    internal Audio.IUiSoundSink? _uiSoundOverride;   // the desktop's test seam
    private void PlayCommandBarOver()
    {
        if (_uiSoundOverride is { } sink) sink.PlayMouseOver();
        else if (_menuAudio is not null) _commandOverSound?.Play();
    }
    private void PlayCommandBarClick()
    {
        if (_uiSoundOverride is { } sink) sink.PlayMapClick();
        else _menuAudio?.StartSoundId(Allegiance.Core.Audio.NativeSoundCatalog.IdOf("mouseclickSound"));
    }
    private static (Color Back, Color Ink, Color Marked, Color Light, Color Shadow, Color Dark) WingMenuColours => NativeWingMenuColours;
    // Everybody but the open wing menu reads the mouse here (CB2).
    private MouseState ReadCommandMouse() => WingMenu.Filter(ReadRawMouse());
    private MouseState ReadRawMouse() => new(_flightPointerX, _flightPointerY, 0,
        (_mouseButtons & 1) != 0 ? ButtonState.Pressed : ButtonState.Released, ButtonState.Released,
        (_mouseButtons & 2) != 0 ? ButtonState.Pressed : ButtonState.Released, ButtonState.Released, ButtonState.Released);
    private void StopOtherCommandCameras() => Watch.Stop();
    private void CloseCommandStarmap() { if (StarmapOpen) ToggleStarmap(); }
    private void SetCommandPointerVisibility() => IsMouseVisible = CommandCameraActive || !_mouseFlightEnabled;
    private void ApplyCommandConsoleMode()
    {
        if (LiveComposeState == NativeComposeState.MouseCommand) SetComposeState(NativeComposeState.NotComposing);
        _consolePanes = ConsoleModeRules.Switch(_consolePanes, "ViewCommand");
    }
    private short RenderSector(short ownSector) => _cameraMode == CameraMode.Command && CommandViewerDocked
        ? _session.World.ViewedClusterId ?? ownSector : ownSector;
    private bool _commandGridVisible = CommandGridPreference.Load("console-settings.json");
    private void ToggleCommandGrid()
    {
        _commandGridVisible = !_commandGridVisible;
        CommandGridPreference.Save("console-settings.json", _commandGridVisible);
    }
    private Microsoft.Xna.Framework.Audio.SoundEffect? _commandAcceptedSound, _commandIssuedSound;
    private void PlayCommandAccepted() { if (_menuAudio is not null) _commandAcceptedSound?.Play(); }
    private void PlayOrderIssued() { if (_menuAudio is not null) _commandIssuedSound?.Play(); }
    private static bool CommandOrdersPaused => false;
    private int _flightPointerX = -1, _flightPointerY = -1;
    public void FlightPointer(int x, int y) { _flightPointerX = x; _flightPointerY = y; }
    private void HandleBrowserCommandPointer(bool suppressed)
    {
        var pointer = ReadCommandMouse();
        bool left = pointer.LeftButton == ButtonState.Pressed, right = pointer.RightButton == ButtonState.Pressed;
        if ((_pointerLocked && !CommandCameraActive) || suppressed || _flightPointerX < 0)
        {
            _commandBarPressed = default;
            LeaveCommandBar();
            _ptrLeftDown = _ptrRightDown = false;
            _ptrLeftWasDown = left; _ptrRightWasDown = right;
            return;
        }
        HandlePointerPickClick(pointer, left, right);
    }
    private bool PointerOverStarmap(MouseState mouse)
    {
        if (StarmapOpen) return true;
        if (Watching) return false;
        var (x,y,w,h) = MinimapGeometry.CornerPanel(GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);
        return mouse.X >= x && mouse.X <= x+w && mouse.Y >= y && mouse.Y <= y+h;
    }
    private bool TryPointerProjection(SimVec position, Orientation orientation, out Func<SimVec,(float Sx,float Sy)?> project) =>
        TryPointerProjection(position, orientation, out project, out _);

    private bool TryPointerProjection(SimVec position, Orientation orientation, out Func<SimVec,(float Sx,float Sy)?> project,
        out Func<SimVec,float,PickArea?> area)
    {
        var (view,projection,eye) = TargetingCamera(position,orientation);
        var viewProj = view * projection;
        area = (p, radius) =>
        {
            var rel = PoseConverter.ToXna(p) - eye;
            var clip = Vector4.Transform(new Vector4(rel.X, rel.Y, rel.Z, 1f), viewProj);
            return clip.W <= 1e-6f || radius <= 0f ? null
                : new PickArea(clip.X / clip.W, clip.Y / clip.W, radius * MathF.Abs(projection.M11) / clip.W, radius * MathF.Abs(projection.M22) / clip.W);
        };
        project = p =>
        {
            var rel = PoseConverter.ToXna(p) - eye;
            var clip = Vector4.Transform(new Vector4(rel.X,rel.Y,rel.Z,1),viewProj);
            if (clip.W <= 1e-6f) return null;
            float x=clip.X/clip.W,y=clip.Y/clip.W;
            return MathF.Abs(x)>1 || MathF.Abs(y)>1 ? null : (x,y);
        };
        return _targetHudViewport.Width > 0;
    }
    private CommandGridRenderer? _commandGridRenderer;
    private readonly List<Vector3> _commandGridObjects = new();
    private void DrawCommandGrid(Matrix view, Matrix projection, Vector3 eye)
    {
        if (!CommandGridRenderer.IsVisible(_commandGridVisible, _cameraMode == CameraMode.Command)) return;
        CaptureCommandGridObjects();
        (_commandGridRenderer ??= new(GraphicsDevice)).DrawBuffered(_commandGridObjects, view, projection, eye);
    }

    private void CaptureCommandGridObjects()
    {
        _commandGridObjects.Clear();
        var world = _session.World;
        short sector = RenderSector(CurrentOwnSector() ?? -1);
        foreach (var pose in _poses.Values) _commandGridObjects.Add(PoseConverter.ToXna(pose.Position));
        foreach (var station in ((Dictionary<short, DataStationIGC>)world.Stations).Values)
            if (station.ClusterId == sector) _commandGridObjects.Add(PoseConverter.ToXna(Vec(station.Position)));
        foreach (var asteroid in ((Dictionary<short, DataAsteroidIGC>)world.Asteroids).Values)
            if (asteroid.ClusterId == sector) _commandGridObjects.Add(PoseConverter.ToXna(Vec(asteroid.Position)));
        foreach (var warp in ((Dictionary<short, DataWarpIGC>)world.Warps).Values)
            if (warp.ClusterId == sector) _commandGridObjects.Add(PoseConverter.ToXna(Vec(warp.Position)));
    }

    private short? CurrentOwnSector() => _session.World.MyShipId is { } me && _session.World.Ships.TryGetValue(me, out var own) ? own.SectorId : null;
    private float ResolveStationRadius(DataStationIGC station) => _shopCatalog?.StationTypes?.GetValueOrDefault(station.StationTypeId).Radius is > 0 and var radius
        ? radius : StationRenderer.DefaultFallbackRadius;
    /// <summary>The target's real radius, for any kind of target (WinTrek/WinTrek.cpp:7513).</summary>
    private float TargetRadiusHint()
    {
        var world = _session.World;
        return _autoTarget switch
        {
            { Kind: TargetKind.Ship } t when world.Ships.TryGetValue(t.Id, out var ship) && HullLength(ship.HullId) > 0 => HullLength(ship.HullId) / 2,
            { Kind: TargetKind.Station } t when world.Stations.TryGetValue(t.Id, out var station) => ResolveStationRadius(station),
            { Kind: TargetKind.Asteroid } t when world.Asteroids.TryGetValue(t.Id, out var rock) && rock.Radius > 0 => rock.Radius,
            { Kind: TargetKind.Warp } t when world.Warps.TryGetValue(t.Id, out var warp) && warp.Radius > 0 => warp.Radius,
            _ => 25,
        };
    }
    public bool CommandViewActive => CommandCameraActive;
    // WinTrek.cpp:10469-10488: command wheel uses the same bounded zoom law as desktop.
    public void CommandWheel(float notches)
    {
        if (WingMenu.IsOpen) { WingMenu.StepWheel(_flightPointerX, _flightPointerY); return; }
        if (_cameraMode == CameraMode.Command && !ChatOwnsKeyboard && !KeyHelpOpen && !_ptrLeftDown
            && !ActionDown(_flightKeys, "ZoomIn") && !ActionDown(_flightKeys, "ZoomOut"))
            _commandCamera.ZoomWheel(notches);
    }
    public bool CommandCameraKey(string[] codes)
    {
        var keys = BrowserKeyboard.State(codes);
        return ActionDown(keys, "ViewCommand") || ActionDown(keys, "DroneFollow") || ActionDown(keys, "DroneCockpit");
    }
    public void OpenCommandView()
    {
        ApplyCommandCameraMode("ViewCommand");
        SetCommandPointerVisibility();
    }

    // A newly joined docked/ghost player need not have a flight update yet.
    // The preview's reference is presentation-only; the world/own simulator stay untouched.
    private ServerShipUpdate? _commandDockedPose;
    private short _commandDockedStation = -1;
    private bool TryBrowserRenderPose(ShipEntity own, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ServerShipUpdate? pose)
    {
        if (own.Latest is { } latest) { pose = latest; return true; }
        if (CommandCameraActive && own.StationId >= 0 && _session.World.Stations.TryGetValue(own.StationId, out var station))
        {
            var position = Vec(station.Position);
            if (_commandDockedPose is null || _commandDockedPose.ShipId != own.ShipId
                || _commandDockedStation != own.StationId || _commandDockedPose.Position != position)
            {
                _commandDockedStation = own.StationId;
                _commandDockedPose = ServerShipUpdate.FromValues(own.ShipId, 0, ControlData.Neutral, 0, position,
                    Orientation.Identity, SimVec.Zero, [0, 0, 0], 0, 0, 0, 0, 0, 0, 0);
            }
            pose = _commandDockedPose; return true;
        }
        pose = default; return false;
    }

}
