using System;
using System.Collections.Generic;
using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// LV1 — when the view from outside begins, what ends it, and which keys wait for it (<c>visuals.launchView</c>). The camera itself is
/// <see cref="LaunchView"/>. Native: <c>ChangeStation</c> (<c>WinTrek/trekigc.cpp:2917-2925</c>) for a station and
/// <c>trekigc.cpp:4238</c> for a carrier; both end only by time (<c>WinTrek/WinTrek.cpp:7673-7678</c>).
/// </summary>
/// <remarks>The fields are made on first use, because tests build a <c>Game1</c> without its initialisers.</remarks>
public sealed partial class Game1
{
    private LaunchView? _launchView;
    private LaunchWalls? _launchWalls;
    private LaunchKeys? _launchKeys;
    private (Vector3 Position, short Station)? _hangarOf;
    private (Vector3 Left, short Carrier, double Until)? _launchPending;
    private CameraMode _launchHome;
    private double _launchBegan, _launchStepped;
    private short _hangarShapesAsked;            // 0 is no station's number
    private (short Sector, Allegiance.Core.Collision.Vector3 Centre, float Range) _launchAround;
    private const float HangarShapesRange = 1500f;
    /// <summary>How long the first pose outside may take. After that the ship has long been flying.</summary>
    private const double PendingSeconds = 3;

    private bool LaunchViewRunning => _launchView is { Running: true };
    private bool LaunchShotRunning => _launchView is { Now: LaunchView.Part.Shot };
    /// <summary>The camera sits in the own ship, so neither its hull nor its own fire and smoke are drawn. The cockpit view, but not
    /// while the camera is still on its way in (<c>WinTrek/WinTrek.cpp:7296-7301</c>).</summary>
    private bool EyeInOwnShip => _cameraMode is CameraMode.Cockpit or CameraMode.GunnerView && !AiPilotFilmed && _launchView is not { Running: true, HullShown: true };
    private float OwnHullOpacity => _launchView is { Running: true } view ? view.HullOpacity : 1f;

    /// <summary>What the camera must keep clear of, over the session's stations and rocks.</summary>
    private sealed class LaunchWalls : ILaunchViewWalls
    {
        public readonly CameraWalls Walls = new();
        public int ShapesVersion;
        public short Carrier = -1;
        public float Clear(Vector3 from, Vector3 to, float radius) => Walls.Clear(new(from.X, from.Y, from.Z), new(to.X, to.Y, to.Z), radius);
    }

    // ---- the start ----

    /// <summary>The hangar is on the screen: remember where it is, because the station may be gone when the ship is out, and have the
    /// shapes around it read, because the camera picks its way in the first picture outside.</summary>
    private void RememberHangar(ClientWorld world, ShipEntity own)
    {
        if (_hangarOf is { } known && known.Station == own.StationId && _hangarShapesAsked == own.StationId) return;
        lock (_session.Gate)
        {
            if (!world.Stations.TryGetValue(own.StationId, out var station) || station.Position is not { Length: 3 } p) return;
            _hangarOf = (new(p[0], p[1], p[2]), own.StationId);
            if (_shopCatalog?.StationTypes is null || LaunchView.Of(_visuals) == LaunchViewLook.Off) return;
            _contactShapes ??= new(ReadCollisionShape);
            FillLaunchWalls(world, station.ClusterId, new(p[0], p[1], p[2]), HangarShapesRange);
            _hangarShapesAsked = own.StationId;
        }
    }

    /// <summary>The hangar is left. The view begins with the first pose outside, <see cref="BeginLaunchView"/>.</summary>
    private void ArmLaunchView(ShipEntity own)
    {
        if (_hangarOf is { } left && own.ParentId < 0) FilmLaunch(left.Position, left.Station, -1);   // AP1B
        if (_hangarOf is { } hangar && own.ParentId < 0 && LaunchViewAllowed()) _launchPending = (hangar.Position, -1, _nowSeconds + PendingSeconds);
        (_hangarOf, _hangarShapesAsked) = (null, 0);
    }

    /// <summary>The carrier put the ship out again. False: the port's own camera of before LV1 does it.</summary>
    private bool ArmCarrierLaunchView(short carrier, Allegiance.Core.Collision.Vector3 at)
    {
        if (FilmLaunch(PoseConverter.ToXna(at), -1, carrier)) return true;   // AP1B
        if (!LaunchViewAllowed()) return false;
        _launchPending = (PoseConverter.ToXna(at), carrier, _nowSeconds + PendingSeconds);
        return true;
    }

    /// <summary>Native has this view for every launch. Not here: in VR, while observing, in a lesson (its script owns the camera and the
    /// throttle), in a recording or a proof run.</summary>
    private bool LaunchViewAllowed() =>
        LaunchView.Of(_visuals) != LaunchViewLook.Off && _state == ClientState.Flying
        && !(AiPilotFlies && _aiWatchDirector)   // the director has its own, FilmLaunch
        && !VrRequested && !LocalSpectating && !SpectatorCameraActive && !_directorActive && !Rewatching && !TrainingActive
        && _captureSpec is null && _benchmark is null && !_benchmarkApplied && _autoPlan is not { AnyActive: true };

    /// <summary>Under the gate, after the simulation has taken the server's launch pose.</summary>
    private void BeginLaunchView(ClientWorld world, ShipEntity mine)
    {
        if (_launchPending is not { } from) return;
        if (_nowSeconds > from.Until) _launchPending = null;
        if (_launchPending is null || _ownSim.Frozen || !_ownSim.HaveHull) return;
        _launchPending = null;
        if (!LaunchViewAllowed() || mine.IsNotVisible || mine.ParentId >= 0 || mine.StationId != -1) return;

        if (from.Carrier < 0)
        {
            // OverrideThrottle(1.0f) and the coast bit (trekigc.cpp:2922-2924). A stick's throttle counts again when it is moved
            // (WinTrek.cpp:10858-10869).
            _throttle = LaunchThrottle;
            _coastToggled = false;
            _joystickFlight.Reset();
            _gamePadFlight.Reset();
            ThrottleArbiter.Reset();
        }

        float length = HullLength(mine.HullId), radius = length > 0f ? 0.5f * length : Rendering.WarpTransitParticles.ShipRadiusDefault;
        float top = _ownSim.MaxSpeed ?? 100f;
        float push = TryResolveOwnSimulationHull(world, mine) is { } hull && hull.Stats.Mass > 0f ? hull.Stats.Thrust / hull.Stats.Mass : top;
        var walls = _launchWalls ??= new();
        walls.Carrier = from.Carrier;
        walls.Walls.SetShip(null, 0f);
        _contactShapes?.Collect();
        _launchAround = (mine.SectorId, _ownSim.Position, 14f * radius + 5f * top + 200f);
        FillLaunchWalls(world, _launchAround.Sector, _launchAround.Centre, _launchAround.Range);
        if (from.Carrier >= 0 && world.Ships.TryGetValue(from.Carrier, out var carrier)
            && _hullById.TryGetValue(carrier.HullId, out var carrierHull) && _contactShapes is { } shapes)
            walls.Walls.SetShip(shapes.Get(carrierHull.ModelName), 0.5f * carrierHull.Length);
        MoveLaunchWalls(world);

        _launchHome = _cameraMode == CameraMode.Chase ? CameraMode.Chase : CameraMode.Cockpit;
        var velocity = _ownSim.Velocity;
        var start = new LaunchViewStart(PoseConverter.ToXna(_ownSim.Position), PoseConverter.ToXnaRotation(_ownSim.Orientation),
            new(velocity.X, velocity.Y, velocity.Z), radius, from.Left, top, push);
        (_launchView ??= new()).Begin(LaunchView.Of(_visuals), start, _launchHome == CameraMode.Chase, walls);
        (_launchKeys ??= new()).Begin();
        _cameraMode = CameraMode.ExternalOverride;
        _overrideTarget = null;
        _headLookYaw = 0f;
        _launchBegan = _launchStepped = _nowSeconds;
        Console.WriteLine($"[camera] launch view {_launchView.Look} for {LaunchView.ShotSeconds:0} s");
    }

    private void FillLaunchWalls(ClientWorld world, short sector, Allegiance.Core.Collision.Vector3 centre, float range)
    {
        if (_contactShapes is not { } shapes || _shopCatalog?.StationTypes is not { } types) return;
        (_launchWalls ??= new()).ShapesVersion = shapes.Version;
        world.FillCameraWalls(_launchWalls.Walls, sector, centre, range, shapes, types);
    }

    private void MoveLaunchWalls(ClientWorld world)
    {
        if (_launchWalls is not { } walls) return;
        if (_contactShapes is { } shapes && shapes.Version != walls.ShapesVersion)   // a shape has come in late
            FillLaunchWalls(world, _launchAround.Sector, _launchAround.Centre, _launchAround.Range);
        walls.Walls.TurnTo(world.CameraWallClock);
        if (walls.Carrier >= 0 && world.Ships.TryGetValue(walls.Carrier, out var ship) && ship.Latest is { } at)
            walls.Walls.MoveShip(at.Position, at.Orientation);
    }

    // ---- while it runs ----

    /// <summary>Once an update, before any key is read: the time is up, or the ship is not where the view is about.</summary>
    private void UpdateLaunchView()
    {
        if (_launchView is not { Running: true } view) return;
        bool cut = _ownSim.Frozen || _dockedActive || _state != ClientState.Flying || IsTurretGunner() || Rewatching || TrainingActive;
        bool otherCamera = SpectatorCameraActive || _directorActive
            || _cameraMode != (view.Now == LaunchView.Part.Shot ? CameraMode.ExternalOverride : _launchHome);
        double seconds = _nowSeconds - _launchBegan;
        if (cut || otherCamera) LeaveLaunchView(cut);
        // Nobody draws a minimised window; the view ends all the same.
        else if (seconds > LaunchView.ShotSeconds + LaunchView.HomeToChaseSeconds + 1f) LeaveLaunchView(cut: true);
        else if (view.Now == LaunchView.Part.Shot && seconds >= LaunchView.ShotSeconds) SendLaunchViewHome(skipped: false);
        else if (view.Look >= LaunchViewLook.Orbit && view.Now == LaunchView.Part.Shot && _session.World.RipcordActive)
            SendLaunchViewHome(skipped: true);
        else lock (_session.Gate) MoveLaunchWalls(_session.World);
    }

    /// <summary><c>EndOverrideCamera</c> (<c>WinTrek/WinTrek.cpp:6536-6568</c>): the player's own view and HUD are back, the camera is on
    /// its way there.</summary>
    private void SendLaunchViewHome(bool skipped)
    {
        _launchView!.GoHome(skipped);
        _cameraMode = _launchHome;
        _launchKeys?.End();
        _lastFramingKey = CurrentCameraFramingKey();
        Console.WriteLine($"[camera] launch view {(skipped ? "left by the player" : "over")} -> {_launchHome}");
    }

    /// <summary>Drop it now. <paramref name="cut"/>: the next picture is the own view at once; else the camera glides from where it is to
    /// the one the player chose.</summary>
    private void LeaveLaunchView(bool cut)
    {
        _launchPending = null;
        if (_launchView is not { Running: true } view) return;
        view.End();
        _launchKeys?.End();
        if (_cameraMode == CameraMode.ExternalOverride) _cameraMode = _launchHome;
        if (cut) _camSmoothInit = false;
        else _lastFramingKey = "launch";
    }

    /// <summary>Looks A and B end when the player takes the controls; native's view has no way out. After the command is complete, with
    /// every device in it.</summary>
    private void WatchLaunchControls(in FlightCommand cmd, MouseState mouse)
    {
        if (_launchView is not { Now: LaunchView.Part.Shot, Look: >= LaunchViewLook.Orbit } || _launchKeys is not { } keys) return;
        if (keys.TookOver(cmd, _mouseFlightEnabled && mouse.MiddleButton == ButtonState.Pressed)) SendLaunchViewHome(skipped: true);
    }

    /// <summary>The camera of this picture while the view runs. Once a picture; everything else reads <see cref="LaunchView.Pose"/>.</summary>
    private bool TryStepLaunchView(Vector3 ship, in Matrix rotation, float aspect, float dt, out (Matrix View, Matrix Proj, Vector3 Eye) camera)
    {
        camera = default;
        if (_launchView is not { Running: true } view) return false;
        Matrix homeView, homeProj; Vector3 homeEye;
        if (_launchHome == CameraMode.Chase)
            (homeView, homeProj) = _chaseCamera.Matrices(ship, rotation, aspect, dt, out homeEye, _myRenderRadius, _headLookYaw);
        else
            (homeView, homeProj) = _cockpitCamera.Matrices(ship, rotation, aspect, out homeEye, _headLookYaw);
        view.Step((float)Math.Max(0, _nowSeconds - _launchStepped), ship, rotation, CameraPose.FromViewProjection(homeView, homeProj, homeEye), _launchWalls);
        _launchStepped = _nowSeconds;
        _camDisplay = view.Pose;
        _camSmoothInit = true;
        _camTransActive = false;
        camera = LaunchCamera(view, aspect);
        return true;
    }

    private static (Matrix View, Matrix Proj, Vector3 Eye) LaunchCamera(LaunchView view, float aspect)
        => (view.Pose.RelativeView(), view.Pose.Projection(aspect, view.Near, ExternalCameras.FarPlane), view.Pose.Eye);

    /// <summary>A key of the action map as the game may see it during the shot. Typing a line is not flying.</summary>
    private bool HeardAtLaunch(string action, bool down)
        => down && _launchKeys is null || _launchKeys is { } keys && keys.LetsThrough(action, down, LaunchShotRunning && !_chatActive ? _launchView!.Look : LaunchViewLook.Off) && down;
}

/// <summary>LV1 — the player's hands during the shot: which keys native does not hear, and what counts as taking over in looks A and B.</summary>
internal sealed class LaunchKeys
{
    /// <summary>How far a stick has to move from where it was at the launch.</summary>
    internal const float StickMove = 0.2f;
    private const int FireBits = ShipControlState.WeaponsMask | ShipControlState.MissileFire;

    private readonly HashSet<string> _held = new(64, StringComparer.Ordinal);
    private ControlData _stick;
    private int _fire;
    private bool _first, _known, _viewKey;

    public void Begin()
    {
        _held.Clear();
        (_first, _known, _viewKey) = (true, false, false);
    }

    public void End() => _viewKey = false;

    /// <summary>Looks A and B: the player steers, fires or pressed a view key, and was not already doing so at the launch.</summary>
    public bool TookOver(in FlightCommand cmd, bool missileButton)
    {
        var now = cmd.Controls;
        int fire = (cmd.StateM & FireBits) | (missileButton ? ShipControlState.MissileFire : 0);
        if (!_known) (_known, _first, _stick, _fire) = (true, false, now, fire);
        int fresh = fire & ~_fire;
        _fire &= fire;                                   // released: the next press counts
        return _viewKey || fresh != 0 || MathF.Abs(now.Yaw - _stick.Yaw) > StickMove || MathF.Abs(now.Pitch - _stick.Pitch) > StickMove
            || MathF.Abs(now.Roll - _stick.Roll) > StickMove;
    }

    /// <summary>One key of the action map. A key that was pressed in vain stays unheard until it is released.</summary>
    /// <param name="shot">The look whose shot runs, or <see cref="LaunchViewLook.Off"/>.</param>
    public bool LetsThrough(string action, bool down, LaunchViewLook shot)
    {
        bool swallow = shot == LaunchViewLook.Classic ? NativeIsDeaf(action) : shot != LaunchViewLook.Off && IsView(action);
        if (!swallow)
        {
            if (_held.Count == 0 || !_held.Contains(action)) return true;
            if (down && !IsHeldControl(action)) return false;
            _held.Remove(action);
            return true;
        }
        if (!down) _held.Remove(action);
        else if (_held.Add(action) && !_first && shot != LaunchViewLook.Classic) _viewKey = true;
        return false;
    }

    /// <summary>Steering and looking go on by themselves when the view ends: native samples these keys, they are no commands.</summary>
    private static bool IsHeldControl(string action) => IsSteering(action) || IsLook(action);

    private static bool IsSteering(string action) => action is "PitchUp" or "PitchDown" or "YawLeft" or "YawRight" or "RollLeft" or "RollRight" or "RollModifier";

    private static bool IsLook(string action) => action is "ViewRear" or "ViewFrontLeft" or "ViewFrontRight" or "ViewLeft" or "ViewRight" or "ViewRearLeft" or "ViewRearRight";

    /// <summary>The keys that ask for a camera. In looks A and B the first press ends the view and does nothing else.</summary>
    internal static bool IsView(string action) => IsLook(action) || action is "CycleView" or "ViewExternal" or "ViewMissile" or "ViewChase" or "ViewTurret"
        or "ViewExternalOrbit" or "ViewFlyby" or "ViewTarget" or "ViewBase" or "ViewExternalStation";

    /// <summary>
    /// What native does not hear in <c>vmOverride</c>. Its keyboard steers only without camera control, which
    /// <c>cmExternalOverride</c> has not (<c>WinTrek/Treki.h:140-143</c>, <c>WinTrek/WinTrek.cpp:10893-10936</c>), and
    /// <c>OnTrekKey</c> is not reached from a key (<c>WinTrek/WinTrek.cpp:8757-8762</c>) but for chat, help, the mouse switch, the
    /// picture and chat pages (<c>:9279-9345</c>). Fire, booster, thrusters, the throttle presets and match speed are sampled and stay
    /// (<c>:8253-8370</c>, <c>:10939-10975</c>). Port keys native does not have stay too.
    /// </summary>
    internal static bool NativeIsDeaf(string action)
    {
        if (IsSteering(action) || IsView(action)) return true;
        if (action.StartsWith("Target", StringComparison.Ordinal) || action.StartsWith("Swap", StringComparison.Ordinal)
            || action.StartsWith("ConMode", StringComparison.Ordinal) || action.StartsWith("ToggleWeapon", StringComparison.Ordinal)
            || action.StartsWith("PromoteTurret", StringComparison.Ordinal)) return true;
        return action is "ThrottleUp" or "ThrottleDown" or "LockVector" or "ToggleCloak" or "ToggleAutopilot" or "ToggleGroupFire"
            or "PrevWeapon" or "NextWeapon" or "Ripcord" or "Suicide" or "MountPart" or "UnmountPart" or "ReplacePart" or "DropPart"
            or "NextCargo" or "DropCargo" or "Reload" or "PrevPart" or "NextPart" or "ExecuteCommand" or "AcceptCommand"
            or "RejectCommand" or "ClearCommand" or "QuickChat" or "CycleRadar" or "ToggleBooster" or "ViewCommand" or "ToggleCommand"
            or "OccupyNextTurret" or "ToggleTeleportPane" or "ToggleInvestmentPane" or "TeamPane" or "VoteYes" or "VoteNo"
            or "ToggleStarmap" or "ToggleGrid";
    }
}
