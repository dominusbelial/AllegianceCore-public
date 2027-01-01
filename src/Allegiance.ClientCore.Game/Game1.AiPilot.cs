using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.SinglePlayer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// AP1 — the AI pilot, stage 1: in the offline skirmish the player hands the ship to a bot and takes it back at any moment
/// (AP1D: also on servers that allow it, Game1.AiPilotOnline.cs). Port
/// addition, no native counterpart.
/// <para><see cref="_aiPilot"/> says who flies: a lease means the bot. In a frame exactly one of the two commands exists behind
/// <see cref="AiPilotCommand"/>, the one place where the bot's replaces the player's; everything after it (prediction, poses,
/// the server's checks) does not know the difference. Nothing here is read from or written to the profile.</para>
/// </summary>
/// <remarks>The fields are made on first use, because tests build a <c>Game1</c> without its initialisers.</remarks>
public sealed partial class Game1
{
    private const int FiringBits = ShipControlState.WeaponsMask | ShipControlState.MissileFire | ShipControlState.AfterburnerButton;

    private PilotLease? _aiPilot;
    private AiPilotTakeover? _aiTakeover;
    private Func<string, bool>? _aiKeyDown;
    private KeyboardState _aiKeys;
    private KeyBinding? _aiChord;             // the chord that was just used, until its key is let go
    private (long Mission, long Connection, short? Side) _aiBattle;
    private CameraMode _aiHome;               // the player's own view: cockpit or chase, whichever was used last
    private bool _aiKeyWasDown, _aiPaused;
    private short? _aiTarget;
    private Rectangle _aiPilotBox;

    /// <summary>The bot has the ship.</summary>
    private bool AiPilotFlies => _aiPilot is not null;

    // ---- the key ----

    /// <summary>Alt+P without Alt is another key. After the hand-over the letter means nothing until it is let go, whichever of the
    /// two keys comes up first.</summary>
    private KeyboardState WithoutAiPilotKey(KeyboardState keys)
    {
        if (_aiChord is not { } chord) return keys;
        if (!keys.IsKeyDown(chord.Key)) { _aiChord = null; return keys; }
        return chord.Matches(keys) ? keys : new KeyboardState(keys.GetPressedKeys().Where(k => k != chord.Key).ToArray());
    }

    /// <summary>Before any key of the frame does its work: every press that takes the ship back. The frame
    /// goes on with that press as if the player had flown all along.</summary>
    /// <param name="busy">A menu, a panel or the chat line has the keys.</param>
    /// <returns>The keys for the rest of the frame.</returns>
    private KeyboardState UpdateAiPilotKeys(KeyboardState keys, GameTime gameTime, bool busy)
    {
        if (AiPilotFlies && WhyAiPilotEnds() is { } ended) EndAiPilot(ended);
        StepAiPilotKey(keys);   // done already in this frame, except where only this is called
        if (!AiPilotFlies) return keys;
        keys = WithoutFilmKeys(keys, busy);   // F2H
        // Not ActionDown: during the launch shot native's keys are deaf, but the way back is open there too.
        _aiKeys = keys;
        _aiKeyDown ??= action => action == Booster && _aiBoosterIsModifier ? _aiBoosterMeant : KeyBindingStore.Instance.Map.IsDownMostSpecific(_aiKeys, action);
        var booster = KeyBindingStore.Instance.Map.BindingOf(Booster);
        _aiBoosterIsModifier = IsModifierKey(booster.Key);
        _aiBoosterMeant = _aiBoosterIsModifier && _aiTakeover!.Modifier(keys.IsKeyDown(booster.Key), keys.GetPressedKeys().Any(k => !IsModifierKey(k)), _nowSeconds);
        var hands = AiPilotMouse();
        if (_aiTakeover!.Pressed(keys.GetPressedKeyCount() > 0 ? _aiKeyDown : null, _dockedActive, CurrentJoystickFrame(gameTime).HeldMask, hands, counts: !busy) is { } hand)
            TakeShipBack(hand);
        else if (!busy && keys.GetPressedKeyCount() > 0)
        {
            // The bot aims: another target would be the ship's too.
            var map = KeyBindingStore.Instance.Map;
            Keys[] aims = [.. AiPilotTakeover.TargetActions.Where(_aiKeyDown).Select(a => map.BindingOf(a).Key)];
            if (aims.Length > 0) return new KeyboardState(keys.GetPressedKeys().Except(aims).ToArray());
        }
        else if (!busy && !_dockedActive && TouchAvailable() && TouchSamplesNow().Count > 0) TakeShipBack("touch");
        return keys;
    }

    private const string Booster = "FireBooster";
    private bool _aiBoosterIsModifier, _aiBoosterMeant;
    private static bool IsModifierKey(Keys key) => key is Keys.LeftShift or Keys.RightShift or Keys.LeftControl or Keys.RightControl or Keys.LeftAlt or Keys.RightAlt;

    private AiPilotTakeover.Mouse AiPilotMouse()
    {
        if (!_proofEnabled && !IsActive) return AiPilotTakeover.Mouse.None;
        var mouse = _dockedActive ? HangarScriptMouse ?? ReadProofMouse() : ReadProofMouse();
        mouse = WithoutFilmButtons(mouse);
        var hands = AiPilotTakeover.Mouse.None;
        bool steers = _mouseFlightEnabled && !_minimapExpanded && !SpectatorCameraActive && !CommandCameraActive;
        if (mouse.LeftButton == ButtonState.Pressed && (_dockedActive || steers)) hands |= AiPilotTakeover.Mouse.Left;
        if (_dockedActive) return hands;
        if (MouseFilms) return AiPilotTakeover.Mouse.None;   // F2H — the camera's
        if (mouse.MiddleButton == ButtonState.Pressed && steers) hands |= AiPilotTakeover.Mouse.Middle;
        if (mouse.RightButton == ButtonState.Pressed && !_minimapExpanded && !SpectatorCameraActive && !CommandCameraActive)
            hands |= AiPilotTakeover.Mouse.Right;
        return hands;
    }

    // ---- hand over and take back ----

    /// <summary>Null when a bot may fly here and now, else what to tell the player.</summary>
    private string? WhyNoAiPilot()
    {
        if (TrainingActive || Rewatching || _benchmark is not null || _skirmish is { HasAiPilot: false } || AiPilotNeedsServer && !_session.Connected)
            return "The AI pilot is only available in the offline skirmish and on servers that allow it.";
        if (VrRequested) return "The AI pilot is not available in VR.";
        lock (_session.Gate)
        {
            var world = _session.World;
            if (AiPilotNeedsServer && !world.AiPilotAllowed) return "This server does not allow the AI pilot.";   // AP1D
            if (world.GameOverResult is not null) return "The battle is over.";
            if (_seatChange is not null || LocalSpectating || _session.Lost || world.MySideId is not >= 0 || world.OwnIsGhost
                || world.Mission?.Stage != MissionStageMessage.StageStarted) return "The AI pilot needs a place in a running battle.";
        }
        return null;
    }

    private void HandShipOver()
    {
        var no = WhyNoAiPilot();
        var pilot = no is null ? PilotForThisGame() : null;
        if (pilot is null) { SayAboutAiPilot(no ?? "The AI pilot does not find the game data of this battle."); _sound?.PlayError(); return; }
        CloseForAiPilot();   // AP1B
        LetPilotFly(pilot.HandOver);
    }

    private void LetPilotFly(Func<ConnectionSession, PilotLease?> handOver)
    {
        // The controls first, so that nothing the player had latched or asked for runs beside the bot.
        _autoPilotEngaged = false;
        _autoPilotHold.Reset();
        _coastToggled = _boosterToggled = false;
        _hangarLaunch.Cancel();
        _scoutStart = null;
        _mouseFlight.Reset();
        _joystickFlight.Reset();
        _gamePadFlight.Reset();
        ThrottleArbiter.Reset();
        _wheelQueue = 0;
        _aiHome = _cameraMode == CameraMode.Chase ? CameraMode.Chase : CameraMode.Cockpit;
        _aiBattle = AiPilotBattle();
        (_aiTarget, _aiPaused) = (null, false);
        (_aiTakeover ??= new()).Begin();

        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        if ((_aiPilot = handOver(_session)) is null) { SayAboutAiPilot("The AI pilot needs a ship in a running battle."); return; }
        TellServerAiFlies();   // AP1D
        BeginAiPilotView();   // AP1B
        WatchAiPilot();
        _sound?.PlayVoice(AiPilotTakeover.HandOverVoice);
        Console.WriteLine($"[ai-pilot] ON ({System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds:F1} ms)");
    }

    /// <summary>The player flies from here on, in this frame. Speed, course, throttle, cloak, weapons, target and cargo are the ship's
    /// and stay as they are; the bot's plan ends with its lease.</summary>
    private void TakeShipBack(string by)
    {
        if (_aiPilot is not { } lease) return;
        _watchBattle = false;
        var order = lease.OpenOrder;
        EndAiPilot(null);
        SayOpenOrder(order);   // AP1D
        _autoPilotEngaged = false;
        if (by != "mouse") _mouseFlight.Reset();
        ReturnToOwnView();
        Console.WriteLine($"[ai-pilot] OFF: taken back by {by}");
    }

    /// <summary>Who flies is the player again. <paramref name="why"/>: it ended by itself, so tell.</summary>
    private void EndAiPilot(string? why)
    {
        if (_aiPilot is not { } lease) return;
        _aiPilot = null;
        lease.Revoke();
        TellServerIFly();   // AP1D
        EndAiPilotView();   // AP1B
        _sound?.PlayPositiveClick();   // not the autopilot's own cue: that one belongs to its rule (WinTrek.cpp:8315,10365)
        if (why is null) return;
        SayAboutAiPilot("AI pilot off: " + why);
        Console.WriteLine($"[ai-pilot] OFF: {why}");
    }

    private void SayAboutAiPilot(string line) { lock (_session.Gate) _session.World.PostSystemLine(line); }

    private void ReturnToOwnView()
    {
        bool away = _directorActive || SpectatorCameraActive || _spectatorFollowId != -1 || LaunchViewRunning || _cameraMode != _aiHome;
        if (!away) return;
        LeaveLaunchView(cut: true);
        _directorActive = _freeCamActive = _orbitCamActive = false;
        _spectatorFollowId = -1;
        _cameraMode = _aiHome;
        _headLookYaw = 0f;
        _camSmoothInit = false;   // the next picture is the own view, without a glide
    }

    // ---- every frame ----

    private (long, long, short?) AiPilotBattle() => (_session.World.MissionGeneration, _session.ConnectionGeneration, _session.World.MySideId);

    /// <summary>The battle in which the player switched it on is over, or the player is no longer in it. Death, pod, hangar and relaunch
    /// are part of the battle.</summary>
    private string? WhyAiPilotEnds()
    {
        if (_skirmish is null && !_aiOnline || !ReferenceEquals(_aiPilot!.Session, _session) || !_aiPilot.Valid) return "you left the battle.";
        if (_session.Lost) return "the connection was lost.";
        var world = _session.World;
        lock (_session.Gate)
        {
            if (world.GameOverResult is not null || world.Mission?.Stage != MissionStageMessage.StageStarted) return "the battle is over.";
            if (AiPilotBattle() != _aiBattle) return "a new battle begins.";
            if (_state != ClientState.Flying || LocalSpectating || world.OwnMissionDeparture is not null || world.OwnIsGhost) return "you left the battle.";
            if (WhyServerEndsAiPilot() is { } no) return no;   // AP1D
        }
        return null;
    }

    /// <summary>The end of every update, in every state and behind every early return.</summary>
    private void WatchAiPilot()
    {
        WatchOnlinePilot();   // AP1D
        if (_aiPilot is not { } lease) return;
        if (WhyAiPilotEnds() is { } ended) { EndAiPilot(ended); return; }
        bool paused = _skirmish?.Paused == true;
        if (paused != _aiPaused) _skirmish!.AiPilot?.SetPaused(_aiPaused = paused);
        if (_cameraMode is CameraMode.Cockpit or CameraMode.Chase && !_directorActive && !SpectatorCameraActive) _aiHome = _cameraMode;

        if (_dockedActive || _ownSim.Frozen || !_ownSim.HaveHull || _session.World.MyShipId is not { } me) lease.HidePose();
        else lease.ShowPose(me, _ownSim.Position, _ownSim.Velocity, _ownSim.Orientation);
        KeepAiPilotView();   // AP1B
        lease.ShowTurret(_turretSeeded && IsTurretGunner() ? _turretOrientation : null);
        if (!HostPlatform.HasThreads) (_skirmish?.AiPilot ?? _onlinePilot)?.Think();   // BR1
    }

    /// <summary>The one place where the two hands meet. The player's own command is complete: either it takes the ship back, and then it
    /// is this frame's command, or the bot's stands in its place, whole.</summary>
    /// <param name="keys">The command as keyboard and mouse gave it, before the sticks.</param>
    private FlightCommand AiPilotCommand(in FlightCommand mine, in ControlData keys, bool throttleMoved, bool busy)
    {
        if (_aiPilot is not { } lease) return mine;
        if (!busy)
        {
            var all = mine.Controls;
            var sticks = new ControlData(all.Yaw != keys.Yaw ? all.Yaw : 0f, all.Pitch != keys.Pitch ? all.Pitch : 0f,
                all.Roll != keys.Roll ? all.Roll : 0f, 0f);
            bool mouse = _mouseFlightEnabled && _mouseFlight.DeflectionMovedPast(default, AiPilotMouseMove(_mouseFlight.Deadzone));
            if (_aiTakeover!.Moved(sticks, _aiTakeover.ModifierHeld ? mine.StateM & ~ShipControlState.AfterburnerButton : mine.StateM, throttleMoved, mouse) is { } hand) { TakeShipBack(hand); return mine; }
        }
        _autoPilotEngaged = false;   // the game's own way home for a pod; the bot flies there itself

        FlightCommand its;
        if (lease.TryRead(Environment.TickCount64, out var controls, out int stateM)) its = new(controls, stateM);
        else its = new(new ControlData(0f, 0f, 0f, _throttle), _cloakToggled ? ShipControlState.CloakActive : 0);
        // What the player finds at the controls when it ends.
        _throttle = its.Controls.Throttle;
        _cloakToggled = (its.StateM & ShipControlState.CloakActive) != 0;
        ShowAiPilotTarget(lease);
        return its;
    }

    /// <summary>Past the threshold of native's autopilot, and always so far that the mouse then steers.</summary>
    internal static float AiPilotMouseMove(float deadzone) => MathF.Max(MouseFlightController.AutopilotDisengageThreshold, deadzone + 0.05f);

    /// <summary>The bot has told the server its target already; the player's display and keys follow.</summary>
    private void ShowAiPilotTarget(PilotLease lease)
    {
        if (lease.Target == _aiTarget) return;
        _aiTarget = lease.Target;
        if (_aiTarget is not { } id) return;
        string? name = null;
        lock (_session.Gate) if (_session.World.Ships.TryGetValue(id, out var ship)) name = ship.CharacterName ?? $"ship {id}";
        if (name is null) return;
        _autoTarget = new AutopilotTarget(TargetKind.Ship, id, name);
        RefreshTargetTitle();
    }

    // ---- the line on the HUD ----

    internal static string AiPilotLine(string key) => $"AI PILOT - fly or fire to take over ({key})";

    /// <summary>Over the flight HUD and the hangar, in the colours of the HUD that is on.</summary>
    private void DrawAiPilotLine()
    {
        _aiPilotBox = Rectangle.Empty;
        if (AiLinesAlpha <= 0f || !AiPilotFlies || _state != ClientState.Flying || _hudHidden || _frame.Result is not null || PageFillsWindow) return;
        bool modern = ActiveHud.Id == HudSkinIds.Modern;
        var ink = modern ? new Color(120, 220, 255) : PortLineInk;
        if (FilmLine() is { Length: 0 }) return;
        string text = HudFormat.Printable(FilmLine() ?? AiPilotLine(KeyOf(AiPilotTakeover.Toggle).Label, _aiPilot!.Moment.Doing, _nowSeconds - _aiSince));
        var vp = GraphicsDevice.Viewport;
        const float scale = 0.8f;
        var size = _hudSmall.MeasureString(text) * scale;
        int width = (int)size.X + 32, height = (int)size.Y + 6;
        // On the left between native's badges for lives and kills, which stand at the same height in every window
        // (HudConsoleFormat: 97 and 143). The foot of the screen belongs to the target, the head to the chat.
        _aiPilotBox = new Rectangle(12, 108, width, height);
        _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend);
        _spriteBatch.Draw(_whitePixel, _aiPilotBox, PortLinePlate(new Color(8, 12, 18, 210)) * AiLinesAlpha);
        if (!HudInk.Classic) _spriteBatch.Draw(_whitePixel, new Rectangle(_aiPilotBox.X, _aiPilotBox.Y, width, 1), ink * AiLinesAlpha);
        _spriteBatch.Draw(_whitePixel, new Rectangle(_aiPilotBox.X + 9, _aiPilotBox.Y + height / 2 - 4, 8, 8), ink * AiLinesAlpha);
        _spriteBatch.DrawString(_hudSmall, text, new Vector2(_aiPilotBox.X + 24, _aiPilotBox.Y + 3), (modern ? Color.White : ink) * AiLinesAlpha, 0f,
            Vector2.Zero, scale, SpriteEffects.None, 0f);
        _spriteBatch.End();
    }
}
