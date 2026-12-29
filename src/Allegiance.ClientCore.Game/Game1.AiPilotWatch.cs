using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.Session;
using Allegiance.Core.Collision;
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
    }

    /// <summary>The camera is outside, whatever the player's own view is: the hull is drawn and nothing shakes.</summary>
    private bool AiPilotFilmed => _directorActive && AiPilotFlies;

    private Director? _aiDirector;   // its own: the other one goes on as it was

    private (Matrix View, Matrix Proj, XnaVector3 Eye) AiDirectorPose(XnaVector3 myPos, Allegiance.Core.Sim.Orientation facing, float aspect, float dt)
    {
        short sector = -1;
        bool docked = false;
        XnaVector3? subject = null;
        var moment = _aiPilot!.Moment;
        lock (_session.Gate)
        {
            var world = _session.World;
            if (world.MyShipId is { } me && world.Ships.TryGetValue(me, out var own)) (sector, docked) = (own.SectorId, own.StationId >= 0);
            if ((moment.Ship >= 0 ? moment.Ship : _aiPilot.Target) is { } id && id != world.MyShipId
                && world.Ships.TryGetValue(id, out var ship) && ship.Visible && ship.SectorId == sector && ship.Latest is { } pose)
                subject = PoseConverter.ToXna(pose.Position);
            else if (moment.Station >= 0 && world.Stations.TryGetValue(moment.Station, out var station) && station.ClusterId == sector)
                subject = PoseConverter.ToXna(Vec(station.Position));
        }
        bool changed = sector != _lastDirectorSector || docked != _lastDirectorDocked;
        (_lastDirectorSector, _lastDirectorDocked) = (sector, docked);
        var snap = new DirectorSnapshot([], myPos, changed, docked) { Pilot = new(PoseConverter.ToXna(facing.GetBackward()), subject, moment.Name) };
        var (view, proj, eye, _) = (_aiDirector ??= new Director(MakeSeed())).Update(dt, snap, XnaVector3.Backward, _myRenderRadius, MyHullLength(), aspect);
        return (view, proj, eye);
    }

    // ---- the line ----

    /// <summary>First how to take over; then what the bot is doing. Never longer than the first one, for which the place was made.</summary>
    internal static string AiPilotLine(string key, string doing, double seconds) =>
        doing.Length == 0 || seconds < AiPilotHintSeconds ? AiPilotLine(key) : $"AI PILOT: {doing} ({key})";

    internal const double AiPilotHintSeconds = 6;
}
