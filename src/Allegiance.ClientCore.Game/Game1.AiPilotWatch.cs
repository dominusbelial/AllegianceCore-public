using System;
using System.Collections.Generic;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework.Input;
using Matrix = Microsoft.Xna.Framework.Matrix;
using XnaVector3 = Microsoft.Xna.Framework.Vector3;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>AP1B — the AI pilot, stage 2: the key that works from every place in a battle, the camera while the bot flies, and what the
/// line says. Port addition, no native counterpart. Nothing here runs while the player flies, except that the key is looked at.</summary>
public sealed partial class Game1
{
    private bool _aiWatchDirector, _aiHudWasHidden;
    private double _aiSince;
    private KeyBinding? _aiBoundTo;

    // ---- the key, from everywhere ----

    /// <summary>First thing in a frame of the battle, before any panel, question or pause can keep the key for itself.</summary>
    private void StepAiPilotKey(KeyboardState keys)
    {
        var chord = KeyOf(AiPilotTakeover.Toggle);
        bool down = _state == ClientState.Flying && KeyBindingStore.Instance.Map.IsDownMostSpecific(keys, AiPilotTakeover.Toggle);
        // Just bound to another key in the Controls window: that press chose it.
        bool pressed = down && !_aiKeyWasDown && (_aiBoundTo is null || _aiBoundTo == chord);
        _aiBoundTo = chord;
        _aiKeyWasDown = down;
        if (!pressed || _chatActive && TypesText(chord) || _pilotProfile is { Editing: true } && TypesText(chord)) return;
        _aiChord = chord;
        if (AiPilotFlies) { CloseForAiPilot(); TakeShipBack("the AI pilot key"); }
        else HandShipOver();
    }

    /// <summary>A key that writes a letter is a letter while the player writes.</summary>
    internal static bool TypesText(KeyBinding chord) => (chord.Modifiers & (InputModifiers.Control | InputModifiers.Alt)) == 0
        && chord.Key is Keys.Space or >= Keys.D0 and <= Keys.D9 or >= Keys.A and <= Keys.Z or >= Keys.NumPad0 and <= Keys.Divide
            or >= Keys.OemSemicolon and <= Keys.OemBackslash;

    /// <summary>Whatever waits for an answer or has the keys goes away, unsent and unanswered, and a paused battle goes on. The map, the
    /// loadout screen and the score stay: they keep nobody waiting.</summary>
    private void CloseForAiPilot()
    {
        if (_mainMenuVisible) (_mainMenuVisible, _menuConsumedFrame) = (false, true);   // the pointer follows at the end of the frame
        if (_chatActive || LiveComposeState != NativeComposeState.NotComposing) SetComposeState(NativeComposeState.NotComposing);
        if (_qcMenuOpen) CloseQuickChat();
        if (_keyBindVisible)
        {
            (_keyBindVisible, _joystickPage) = (false, null);
            _keyBindController.Close();
        }
        if (_pilotProfile is { Editing: true }) _pilotProfile.Cancel();
        if (_wingMenuState is { IsOpen: true }) WingMenu.Close();
        _graphicsSettingsVisible = _helpVisible = _creditsVisible = _playerPingsVisible = _hangarQuitConfirm = _investActive = _teleportActive = false;
        if (_skirmish is { } battle && (battle.Paused || _skirmishPause is not null)) QueueSkirmishPause(false);
    }

    // ---- the camera ----

    /// <summary>The player chose a view while the bot flies: it comes back after every launch.</summary>
    private void RememberAiPilotView()
    {
        if (!AiPilotFlies) return;
        _aiWatchDirector = _directorActive;
        _aiDirector?.LetGo();
    }

    /// <summary>Docking and other cameras switch the director off; in space it goes on as the player chose.</summary>
    private void KeepAiPilotView()
    {
        if (_aiLaunch is { Outside: false } && _nowSeconds < _aiLaunchUntil && (_ownSim.Frozen || !_ownSim.HaveHull)) return;   // not out of the door yet
        if (!_aiWatchDirector || _directorActive || _dockedActive || LaunchViewRunning || SpectatorCameraActive || CommandCameraActive || _minimapExpanded) return;
        _directorActive = true;
    }

    private void BeginAiPilotView()
    {
        (_aiWatchDirector, _aiHudWasHidden, _aiSince) = (_directorActive, _hudHidden, _nowSeconds);
        _aiDirector?.Reseed(MakeSeed());
        _aiDirector?.LetGo();
    }

    /// <summary>The player needs the instruments: hidden for watching, they come back with the ship.</summary>
    private void EndAiPilotView()
    {
        if (_hudHidden && !_aiHudWasHidden) _hudHidden = false;
        _aiWatchDirector = false;
        _aiLaunch = null;
        _afterMe = null;
        _chaser?.Forget();
    }

    /// <summary>The camera is outside, whatever the player's own view is: the hull is drawn and nothing shakes.</summary>
    private bool AiPilotFilmed => _directorActive && AiPilotFlies;

    private (int Number, XnaVector3 Left, float Size, short Carrier, bool Outside)? _aiLaunch;
    private int _aiLaunches;
    private double _aiLaunchUntil;

    /// <summary>The bot takes the ship out while the player watches through the director: the director films it, in place of the launch
    /// view. False: nobody watches, and all is as without the AI pilot.</summary>
    private bool FilmLaunch(XnaVector3 left, short station, short carrier)
    {
        if (!AiPilotFlies || !_aiWatchDirector || SpectatorCameraActive || Rewatching) return false;
        float size = 0f;
        lock (_session.Gate)
        {
            var world = _session.World;
            if (carrier >= 0) size = world.Ships.TryGetValue(carrier, out var ship) ? 0.5f * HullLength(ship.HullId) : 0f;
            else if (world.Stations.TryGetValue(station, out var from) && _shopCatalog?.StationTypes is { } types && types.TryGetValue(from.StationTypeId, out var type)) size = type.Radius;
        }
        _aiLaunch = (++_aiLaunches, left, size > 0f ? size : 100f, carrier, false);
        _aiLaunchUntil = _nowSeconds + Director.LaunchSeconds + PendingSeconds;
        return true;
    }

    /// <summary>Under the gate: the launch as the director needs it, with the walls around it and the sector's planet.</summary>
    private PilotLaunch? LaunchFilmed(Allegiance.ClientCore.State.ClientWorld world, short sector)
    {
        if (_aiLaunch is not { } launch) return null;
        if (_nowSeconds > _aiLaunchUntil) { _aiLaunch = null; return null; }
        if (_ownSim.Frozen || !_ownSim.HaveHull) return null;
        if (!launch.Outside)
        {
            _aiLaunch = launch = launch with { Outside = true };
            var walls = _launchWalls ??= new();
            walls.Carrier = launch.Carrier;
            walls.Walls.SetShip(null, 0f);
            _contactShapes?.Collect();
            _launchAround = (sector, _ownSim.Position, HangarShapesRange);
            FillLaunchWalls(world, sector, _launchAround.Centre, _launchAround.Range);
            if (launch.Carrier >= 0 && world.Ships.TryGetValue(launch.Carrier, out var carrier) && _hullById.TryGetValue(carrier.HullId, out var hull) && _contactShapes is { } shapes)
                walls.Walls.SetShip(shapes.Get(hull.ModelName), 0.5f * hull.Length);
            Console.WriteLine("[camera] the director films the launch");
        }
        MoveLaunchWalls(world);
        XnaVector3? planet = null;
        if (world.Clusters.TryGetValue(sector, out var sky) && sky.PlanetRadius > 0)
        {
            var d = NativeSkyMath.PlanetDirection(sky.PlanetSinLatitude, sky.PlanetLongitude);
            planet = new(d.X, d.Y, d.Z);
        }
        return new(launch.Number, launch.Left, launch.Size, planet, _launchWalls);
    }

    private Chaser? _chaser;
    private List<Chaser.Enemy>? _enemiesNear;
    private HashSet<int>? _firingAtMe;
    private int? _afterMe;
    private double _afterMeLooked = double.NegativeInfinity;

    /// <summary>Under the gate, five times a second: the enemy that fires at the own ship or follows it.</summary>
    private int? WhoIsAfterMe(Allegiance.ClientCore.State.ClientWorld world, short sector, bool docked, XnaVector3 myPos)
    {
        var watch = _chaser ??= new();
        if (docked || world.MyShipId is not { } me || world.MySideId is not { } mine) { watch.Forget(); return _afterMe = null; }
        if (_nowSeconds - _afterMeLooked < 0.2 && _nowSeconds >= _afterMeLooked) return _afterMe;
        _afterMeLooked = _nowSeconds;
        var firing = _firingAtMe ??= [];
        var near = _enemiesNear ??= [];
        firing.Clear();
        near.Clear();
        foreach (var missile in world.Missiles.Values)
            if (missile.TargetType == Allegiance.Core.IgcObjectType.Ship && missile.TargetId == me && missile.ClusterId == sector) firing.Add(missile.LauncherId);
        long now = Environment.TickCount64;
        var velocity = new XnaVector3(_ownSim.Velocity.X, _ownSim.Velocity.Y, _ownSim.Velocity.Z);
        foreach (var shot in world.Projectiles)
            if (shot.LauncherType == Allegiance.Core.IgcObjectType.Ship && shot.LauncherId != me && !firing.Contains(shot.LauncherId)
                && Chaser.ComesClose(PoseConverter.ToXna(shot.PositionAt(now)), PoseConverter.ToXna(shot.Velocity), myPos, velocity, 3f * _myRenderRadius))
                firing.Add(shot.LauncherId);
        foreach (var ship in world.Ships.Values)
            if (ship.ShipId != me && ship.SectorId == sector && ship.Visible && ship.SideId != mine && !world.AreAllied(mine, ship.SideId) && ship.Latest is { } pose)
                near.Add(new(ship.ShipId, PoseConverter.ToXna(pose.Position), PoseConverter.ToXna(pose.Orientation.GetForward()), firing.Contains(ship.ShipId)));
        return _afterMe = watch.Watch(_nowSeconds, myPos, near);
    }

    /// <summary>A target nearer than this is a fight, a farther one a way to go.</summary>
    private const float FightReach = 2500f;
    private Director? _aiDirector;   // its own: the other one goes on as it was

    private (Matrix View, Matrix Proj, XnaVector3 Eye) AiDirectorPose(XnaVector3 myPos, Allegiance.Core.Sim.Orientation facing, float aspect, float dt)
    {
        short sector = -1;
        bool docked = false, fight = false;
        XnaVector3? subject = null, chaser = null;
        PilotLaunch? launch;
        var moment = _aiPilot!.Moment;
        lock (_session.Gate)
        {
            var world = _session.World;
            if (world.MyShipId is { } me && world.Ships.TryGetValue(me, out var own)) (sector, docked) = (own.SectorId, own.StationId >= 0);
            // What it fires at comes first: on escort the moment is the bomber, but the fight is with somebody else.
            if (_aiPilot.Target is { } enemy && Seen(enemy) is { } foe && (foe - myPos).Length() < FightReach) (subject, fight) = (foe, true);
            else if ((moment.Ship >= 0 ? moment.Ship : _aiPilot.Target) is { } id && Seen(id) is { } at) subject = at;
            else if (moment.Station >= 0 && world.Stations.TryGetValue(moment.Station, out var station) && station.ClusterId == sector)
                subject = PoseConverter.ToXna(Vec(station.Position));
            if (WhoIsAfterMe(world, sector, docked, myPos) is { } after) chaser = Seen(after);
            launch = LaunchFilmed(world, sector);

            XnaVector3? Seen(int id) => id != world.MyShipId && world.Ships.TryGetValue((short)id, out var ship) && ship.Visible && ship.SectorId == sector
                && ship.Latest is { } pose ? PoseConverter.ToXna(WhereDrawn((short)id, pose.Position)) : null;
        }
        bool changed = sector != _lastDirectorSector || docked != _lastDirectorDocked;
        (_lastDirectorSector, _lastDirectorDocked) = (sector, docked);
        var snap = new DirectorSnapshot([], myPos, changed, docked) { Pilot = new(PoseConverter.ToXna(facing.GetBackward()), subject, moment.Name, PoseConverter.ToXna(facing.GetUp())) { Launch = launch, Fight = fight, Chaser = chaser } };
        var (view, proj, eye, _) = (_aiDirector ??= new Director(MakeSeed())).Update(dt, snap, XnaVector3.Backward, _myRenderRadius, MyHullLength(), aspect);
        return (view, proj, eye);
    }

    // ---- the line ----

    /// <summary>First how to take over; then what the bot is doing. Never longer than the first one, for which the place was made.</summary>
    internal static string AiPilotLine(string key, string doing, double seconds) =>
        doing.Length == 0 || seconds < AiPilotHintSeconds ? AiPilotLine(key) : $"AI PILOT: {doing} ({key})";

    internal const double AiPilotHintSeconds = 6;
}
