using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.MonoGame.Rendering.Jet;
using Allegiance.ClientCore.Replay;
using Allegiance.ClientCore.Session;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// MA-039 — "Watch a recording": the list on the intro screen and the playback. Playback feeds an offline session and,
/// like the local spectator (<see cref="UpdateLocalSpectator"/>), runs its own short update instead of the flight
/// update, so no key can act on a match that is over.
/// </summary>
public sealed partial class Game1
{
    private readonly RecordingsScreenModel _recordings = new();
    private Task<IReadOnlyList<MatchRecordingEntry>>? _recordingsList;
    private Task<MatchReplay>? _rewatchOpening;
    private MatchReplay? _rewatch;
    private RewatchControls _rewatchControls = new();
    private double _rewatchMicroseconds;
    private TimeSpan _rewatchFrameTime;
    private string _rewatchMap = "";
    private bool _rewatchDocked;
    private bool _rewatchOwnPrediction;
    private KeyboardState _rewatchKeys;
    private MouseState _rewatchMouse;

    internal bool Rewatching => _rewatch is not null;

    // ── the list ────────────────────────────────────────────────────────────

    private void EnterRecordings()
    {
        _introView = IntroView.Recordings;
        _recordings.Message = "";
        _rewatchKeys = Keyboard.GetState();
        _rewatchMouse = Mouse.GetState();
        RefreshRecordings();
    }

    private void RefreshRecordings()
    {
        _optionsPrefsLoaded = false;
        EnsureOptionsPrefs();
        var library = RecordingLibrary;
        _recordingsList = Task.Run(() => library.List(InstalledClientVersion));
    }

    private void UpdateRecordings(KeyboardState ks, bool up, bool down, bool enter, bool esc)
    {
        if (_recordingsList is { IsCompleted: true } list)
        {
            _recordingsList = null;
            if (list.IsCompletedSuccessfully) _recordings.Load(list.Result);
            else _recordings.Message = "The recordings folder cannot be read.";
        }
        var mouse = Mouse.GetState();
        var last = _rewatchMouse;
        _rewatchMouse = mouse;
        if (_rewatchOpening is { } opening)
        {
            if (esc && !_iEsc) { CancelRewatchOpening(); _recordings.Message = ""; return; }
            if (!opening.IsCompleted) return;
            _rewatchOpening = null;
            if (opening.IsCompletedSuccessfully) StartRewatch(opening.Result);
            else _recordings.Message = opening.Exception?.InnerException is MatchRecordingRefusedException refused
                ? refused.Message : "This recording cannot be opened.";
            return;
        }
        for (int digit = 0; digit <= 9; digit++)   // SD1 — where to start
            if (Typed(Keys.D0 + digit) || Typed(Keys.NumPad0 + digit)) _recordings.TypeStart((char)('0' + digit));
        if (Typed(Keys.Back)) _recordings.EraseStart();
        _rewatchKeys = ks;
        bool Typed(Keys key) => ks.IsKeyDown(key) && !_rewatchKeys.IsKeyDown(key);
        if (up && !_iUp) _recordings.Move(-1);
        if (down && !_iDown) _recordings.Move(1);
        int page = RecordingsScreenModel.VisibleRows(HudViewport.Height);
        if (ks.IsKeyDown(Keys.PageUp) && !_iPgUp) _recordings.Step(-page);
        if (ks.IsKeyDown(Keys.PageDown) && !_iPgDn) _recordings.Step(page);
        int wheel = Math.Sign(mouse.ScrollWheelValue - last.ScrollWheelValue);
        if (wheel != 0) _recordings.Step(-wheel);

        bool open = enter && !_iEnter;
        int hit = _recordings.Hit(mouse.X, mouse.Y, HudViewport.Width, HudViewport.Height);
        if (hit >= 0 && mouse.Position != last.Position) _recordings.Select(hit);
        if (hit >= 0 && IsActive && mouse.LeftButton == ButtonState.Pressed && last.LeftButton == ButtonState.Released)
        {
            _recordings.Select(hit);
            open = true;
        }
        if ((esc && !_iEsc) || (open && _recordings.BackSelected))
        {
            _introView = IntroView.Main;
            _introIndex = Math.Max(0, Array.FindIndex(IntroEntries, e => e.Command == IntroCommand.WatchRecording));
            return;
        }
        if (open) OpenRecording(_recordings.Entries[_recordings.Selected].Path);
    }

    /// <summary>The whole file is checked first, off the game thread.</summary>
    private void OpenRecording(string path)
    {
        _recordings.Message = "Checking the recording...";
        _rewatchOpening = Task.Run(() => new MatchReplay(path, InstalledClientVersion));
    }

    private void CancelRewatchOpening()
    {
        _rewatchOpening?.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result.Dispose(); else _ = t.Exception; }, TaskScheduler.Default);
        _rewatchOpening = null;
    }

    private void DrawRecordings(float w, float h, Color title, Color dim, Color text)
    {
        var rows = new List<ScreenRow>();
        var lines = new List<ScreenTextRun>();
        var plates = new List<ScreenPlate>();
        void Cell(string value, int column, float y, float scale, ScreenInkRole role, Color ink)
        {
            var band = RecordingsScreenModel.Band(0, w);
            float left = column == 0 ? band.X + 4 : band.X + band.Width * RecordingsScreenModel.Columns[column];
            float right = column + 1 < RecordingsScreenModel.Columns.Length
                ? band.X + band.Width * RecordingsScreenModel.Columns[column + 1] - 8 : band.Right;
            lines.Add(new(TeamPaneRenderer.Fit(value, _hudSmall, right - left), new Vector2(left, y), scale, role, ink));
        }
        for (int c = 0; c < RecordingsScreenModel.HeaderCells.Length; c++)
            Cell((c == 0 ? "  " : "") + RecordingsScreenModel.HeaderCells[c], c, RecordingsScreenModel.FirstRowY - RecordingsScreenModel.RowStep, 1f, ScreenInkRole.Dim, dim);

        var (first, count) = _recordings.Window(h);
        for (int i = 0; i < count; i++)
        {
            int index = first + i;
            bool selected = index == _recordings.Selected;
            var at = RecordingsScreenModel.Band(i, w);
            var band = new RectangleF(at.X, at.Y, at.Width, at.Height);
            if (selected) plates.Add(new(band, ScreenPlateRole.Selection, HudInk.Of(new Color(0.08f, 0.35f, 0.33f, 0.55f))));
            float y = at.Y + 3;
            var role = selected ? ScreenInkRole.Title : ScreenInkRole.Body;
            var ink = selected ? title : text;
            bool back = index == _recordings.Entries.Count;
            // The row carries its first column; the others are text runs over the same band.
            var cells = back ? [RecordingsScreenModel.BackLabel] : RecordingsScreenModel.Cells(_recordings.Entries[index]);
            rows.Add(BandedRow(back ? cells[0] : RecordingsScreenModel.Label(_recordings.Entries[index]), (selected ? "> " : "  ") + cells[0],
                band.X + 4, y, band, selected, role, ink));
            if (!back && _recordings.Entries[index].Problem is not null) { role = ScreenInkRole.Dim; ink = dim; }
            if (!back)
                cells[3] = RecordingsScreenModel.ResultCell(_recordings.Entries[index], t => _hudSmall.MeasureString(t).X,
                    band.Width * (1 - RecordingsScreenModel.Columns[3]));
            for (int c = 1; c < cells.Length; c++) Cell(cells[c], c, y, 1f, role, ink);
        }
        void Footer(string value, float up, ScreenInkRole role, Color ink)
        {
            float scale = Math.Min(1f, (w - 80f) / Math.Max(1f, _hudSmall.MeasureString(value).X));
            lines.Add(new(value, new Vector2(44, h - up), scale, role, ink));
        }
        string message = _recordings.Message.Length > 0 ? _recordings.Message
            : _recordingsList is not null ? "Reading the folder..."
            : _recordings.Entries.Count == 0 ? "There are no recordings yet."
            : !_recordings.BackSelected && _recordings.Entries[_recordings.Selected].Problem is { } problem ? problem : "";
        if (message.Length == 0 && !_recordings.BackSelected)
            Footer(RecordingsScreenModel.VersionNote(_recordings.Entries[_recordings.Selected]), 112, ScreenInkRole.Body, text);
        // A name inside the sentence comes from the file.
        else Footer(RecordingsScreenModel.Ascii(message), 112, ScreenInkRole.Warning, new Color(1f, 0.6f, 0.4f));
        Footer(_recordings.StartLine is { Length: > 0 } start ? start
            : RecordingsScreenModel.StateLine(_optionsPrefs.RecordMatches, _optionsPrefs.RecordingLimitMb), 86, ScreenInkRole.Body, text);
        Footer(RecordingsScreenModel.ChatLine, 62, ScreenInkRole.Body, text);
        Footer(RecordingsScreenModel.Hint, 30, ScreenInkRole.Dim, dim);
        DrawIntroSubView(BuildViewFrame("recordings", "Watch a recording", "Your own matches", rows, lines, plates, title, dim, text));
    }

    // ── playback ────────────────────────────────────────────────────────────

    /// <summary>MA-039b: the core is looked up here, on the game thread, where the loader keeps its cache.</summary>
    private void StartRewatch(MatchReplay replay)
    {
        try { BeginRewatch(replay, replay.CheckCore(ResolveAssetMissionCore)); }
        catch (MatchRecordingRefusedException refused)
        {
            replay.Dispose();
            _recordings.Message = refused.Message;
        }
    }

    private void BeginRewatch(MatchReplay replay, Allegiance.Core.Model.StaticCore? core)
    {
        // Playback has its own update and never reaches UpdateMissionCatalog, and the second match of a connection does
        // not name its core again. Without this the match would be drawn with the core of the last one played.
        if (core is not null) UseMissionCore(core);
        FinishMatchRecording();
        StartRewatchSession();
        _rewatch = replay;
        _rewatchControls = new();
        _rewatchMicroseconds = 0;
        _rewatchMap = RecordingsScreenModel.Ascii(replay.Header.Map);
        _rewatchOwnPrediction = _ownShipPrediction;
        _ownShipPrediction = false;
        _sessionRecording = false;
        _perfPanel = null;
        _briefingDismissed = true;
        _dockedActive = _investActive = _teleportActive = _minimapExpanded = false;
        _scoreboardVisible = _teamPaneVisible = _pilotInfoVisible = false;
        _freeCamActive = _orbitCamActive = _directorActive = false;
        _spectatorFollowId = -1;
        _cameraMode = CameraMode.Cockpit;
        _camSmoothInit = false;
        _autoTarget = null;
        _autoPilotEngaged = false;
        _disconnectTransitioned = false;
        _rewatchKeys = Keyboard.GetState();
        _rewatchMouse = Mouse.GetState();
        _state = ClientState.Flying;
        Console.WriteLine($"[recording] watching {_rewatchMap}, {replay.DurationMicroseconds / 1_000_000d:0} s");
        if (_recordings.StartSecond > 0) JumpRewatch(_recordings.StartSecond * 1e6);
    }

    private void StartRewatchSession()
    {
        _session.Dispose();
        _session = NewSession();
        WireSession(_session);
        // The own shots of a live flight are drawn when the trigger is pulled and the server's copy is dropped
        // (EnsureOwnEchoHook). Here the server's copy is the only one.
        _session.World.OwnEchoDropPredicate = static (_, _, _, _) => false;
        _session.World.ReckonOwnShip = true;
        _missionCountdownSound.Reset();
        _gameOverCuePlayed = false;
        _rewatchShotMs = -1;
    }

    /// <summary>SD1 — go to a moment. Forward it plays on, back it starts over; either way without a picture or a sound,
    /// in steps, so that no queue of the world overflows. False: the file broke, and playback has ended.</summary>
    private bool JumpRewatch(double microseconds)
    {
        if (_rewatch is not { } replay) return false;
        microseconds = Math.Clamp(microseconds, 0, replay.DurationMicroseconds);
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        SilenceWorldAmbientLoops();
        try
        {
            if (microseconds < replay.PositionMicroseconds)
            {
                replay.Rewind();
                StartRewatchSession();
            }
            for (long at = replay.PositionMicroseconds; at < (long)microseconds && !_session.Lost;)
            {
                at = Math.Min(at + 500_000, (long)microseconds);
                replay.AdvanceTo(_session, at);
                lock (_session.Gate) ForgetRewatchEvents(_session.World, at / 1000);
            }
        }
        catch (MatchRecordingRefusedException refused) { StopRewatch(refused.Message); return false; }
        if (_session.Lost) { StopRewatch("This recording is damaged and cannot be played."); return false; }
        _rewatchMicroseconds = microseconds;
        _camSmoothInit = false;
        Console.WriteLine($"[recording] at {microseconds / 1e6:0} s after {System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds:0} ms");
        return true;
    }

    /// <summary>What the skipped time wanted to show or play once.</summary>
    private static void ForgetRewatchEvents(Allegiance.ClientCore.State.ClientWorld world, long nowMs)
    {
        world.PruneExpiredProjectiles(nowMs);
        world.TakeHitSoundEvents();
        world.TakeExplosionSoundEvents();
        world.TakeCollisionEvents();
        world.TakeSoundEvents();
        world.TakeClusterWarningCues();
        world.TakeNewContactCues();
        world.TakeFeedbackLines();
        world.TakeCameraOverrideRequests();
        world.ShipWarnings.TakeRisingEdges();
    }

    private void StopRewatch(string message = "")
    {
        if (_rewatch is not { } replay) return;
        _rewatch = null;
        replay.Dispose();
        SilenceWorldAmbientLoops();
        SetRewatchVolume(1f);
        _ownShipPrediction = _rewatchOwnPrediction;
        _directorActive = false;
        _briefingDismissed = false;
        _session.Dispose();
        _session = NewSession();
        WireSession(_session);
        _nextMatchGeneration = _session.World.MissionGeneration;
        // The keys held to close must not act on the list.
        _iEsc = _iEnter = true;
        _state = ClientState.Intro;
        EnterRecordings();
        _recordings.Message = message;
    }

    private void SetRewatchVolume(float volume) { if (_sound is { } sound) sound.MasterVolume = volume; }

    /// <summary>True: a recording is playing and this frame belongs to it.</summary>
    private bool UpdateRewatch(ref GameTime gameTime)
    {
        if (_rewatch is not { } replay) return false;
        var keys = Keyboard.GetState();
        var mouse = Mouse.GetState();
        bool Pressed(Keys key) => IsActive && keys.IsKeyDown(key) && !_rewatchKeys.IsKeyDown(key);
        // The result screen names Backspace, so it works there too.
        var button = Pressed(Keys.Escape) || (Pressed(Keys.Back) && _session.World.GameOverResult is not null) ? RewatchButton.Close
            : Pressed(Keys.Space) || Pressed(Keys.Pause) ? RewatchButton.Pause
            : Pressed(Keys.F) ? RewatchButton.Speed
            : Pressed(Keys.V) ? RewatchButton.View
            : Pressed(Keys.R) ? RewatchButton.Again
            // Alt+M is the same switch by its flight key, and goes through UpdateSoundMixInput.
            : Pressed(Keys.M) && !keys.IsKeyDown(Keys.LeftAlt) && !keys.IsKeyDown(Keys.RightAlt) ? RewatchButton.Mix
            : IsActive && mouse.LeftButton == ButtonState.Pressed && _rewatchMouse.LeftButton == ButtonState.Released
                ? RewatchControls.Hit(mouse.X, mouse.Y, HudViewport.Width) : RewatchButton.None;
        _rewatchKeys = keys;
        _rewatchMouse = mouse;
        if (KeyOf("Quit").Matches(keys)) { Exit(); return true; }
        if (button == RewatchButton.Close) { StopRewatch(); return true; }
        _rewatchControls.Press(button);
        if (button == RewatchButton.Mix) SwitchSoundMix();
        if (button == RewatchButton.Again && !JumpRewatch(_rewatchMicroseconds - RewatchControls.AgainSeconds * 1e6)) return true;

        double seconds = gameTime.ElapsedGameTime.TotalSeconds * _rewatchControls.Rate;
        _rewatchMicroseconds = Math.Min(replay.DurationMicroseconds, _rewatchMicroseconds + seconds * 1e6);
        if (replay.Finished) seconds = 0;
        try { replay.AdvanceTo(_session, (long)_rewatchMicroseconds); }
        catch (MatchRecordingRefusedException refused) { StopRewatch(refused.Message); return true; }
        if (_session.Lost) { StopRewatch("This recording is damaged and cannot be played."); return true; }

        // What the pilot saw in the hangar was never sent, so a docked pilot is shown from outside.
        PlayRewatchFrame(ref gameTime, seconds, gameTime.ElapsedGameTime.TotalSeconds, () => _directorActive = _rewatchControls.Director || _rewatchDocked);
        PlayOwnMatchCues(_session.World);
        return true;
    }

    /// <summary>The picture and the sounds of the match <paramref name="seconds"/> further on, <paramref name="elapsed"/> real seconds later.</summary>
    private void PlayRewatchFrame(ref GameTime gameTime, double seconds, double elapsed, Action? view = null)
    {
        _rewatchFrameTime = TimeSpan.FromSeconds(seconds);
        gameTime = new GameTime(TimeSpan.FromSeconds(_rewatchMicroseconds / 1e6), _rewatchFrameTime);
        _nowSeconds += seconds;
        _gameSeconds += seconds * Math.Clamp(_session.World.TimeScale, 0, 1);

        ServerShipUpdate? own = null;
        List<Allegiance.ClientCore.State.FeedbackLine> feedback;
        lock (_session.Gate)
        {
            var world = _session.World;
            _rewatchDocked = false;
            if (world.MyShipId is { } me && world.Ships.TryGetValue(me, out var ship))
            {
                own = ship.Latest;
                _rewatchDocked = ship.StationId >= 0;
            }
            // Camera swings answer live input and have no place here; empty the queue. Of the tips only the sound stays.
            feedback = world.TakeFeedbackLines();
            world.TakeCameraOverrideRequests();
            _sound?.UpdateShipWarnings(world.ShipWarnings.Mask, world.ShipWarnings.TakeRisingEdges());
        }
        if (own is not null) _throttle = own.Controls.Throttle;
        view?.Invoke();

        SetRewatchVolume(_finalShot is not null || _rewatchControls.Rate == 1 && seconds > 0 ? 1f : 0f);
        _sound?.UpdateAudioFrame((float)elapsed);
        UpdateSoundEvents();
        foreach (var line in feedback) PlayFeedbackCue(line);
        UpdateMissionCountdownSound(_session.World);
        GatherRenderPoses(gameTime);
        UpdateSectorLoad();
        _motionTrail.PruneUntouched();
        UpdateProjectileSounds();
        UpdateMissileSounds();
        UpdateMissileWarning();
        UpdateProbeSounds();
        UpdateWarpSounds();
        UpdateStationSounds();
        UpdateAsteroidSounds();
        UpdateConstructionSounds();
        UpdateShipStatusAlarms();
        UpdateHitSounds();
        UpdateCollisionSounds();
        UpdateExplosionSounds();
    }

    private void DrawRewatchBar()
    {
        if (_finalShot is { } shot) { DrawFinalShotLine(shot); return; }
        if (_rewatch is not { } replay) return;
        float window = GraphicsDevice.Viewport.Width, w = RewatchControls.BarWidth(window);
        _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);
        try
        {
            var teal = HudInk.Of(new Color(HudColor.TealAccent.R, HudColor.TealAccent.G, HudColor.TealAccent.B));
            _spriteBatch.Draw(_whitePixel, new Rectangle(0, 0, (int)w, (int)RewatchControls.BarHeight), new Color(0, 0, 0, 200));
            double share = replay.DurationMicroseconds > 0 ? _rewatchMicroseconds / replay.DurationMicroseconds : 1;
            _spriteBatch.Draw(_whitePixel, new Rectangle(0, (int)RewatchControls.BarHeight - 2, (int)(w * share), 2), teal);
            string line = $"RECORDING  {_rewatchMap}  {RecordingsScreenModel.Clock(TimeSpan.FromMicroseconds(_rewatchMicroseconds))} / "
                + RecordingsScreenModel.Clock(TimeSpan.FromMicroseconds(replay.DurationMicroseconds))
                + (replay.Finished ? "  " + RecordingsScreenModel.ResultText(replay.Header.Result)
                    : _rewatchDocked ? "  You are docked" : "") + "   Chat is not included";
            float scale = Math.Min(1f, (w - 24f) / Math.Max(1f, _hudSmall.MeasureString(line).X));
            _spriteBatch.DrawString(_hudSmall, line, new Vector2(12, 5), Color.White, 0, Vector2.Zero, scale, SpriteEffects.None, 0);
            foreach (var button in RewatchControls.Buttons)
            {
                var r = RewatchControls.Rect(button, window);
                string label = _rewatchControls.Label(button, replay.Finished, Audio.SoundManager.NewMixSupported ? NewSoundMix : null);
                var size = _hudSmall.MeasureString(label);
                float fit = Math.Min(1f, (r.Width - 12) / Math.Max(1f, size.X));
                _spriteBatch.Draw(_whitePixel, new Rectangle((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height), HudInk.Of(new Color(25, 70, 80, 220)));
                _spriteBatch.DrawString(_hudSmall, label, new Vector2(r.CenterX - size.X * fit / 2, r.CenterY - size.Y * fit / 2), teal,
                    0, Vector2.Zero, fit, SpriteEffects.None, 0);
            }
        }
        finally { _spriteBatch.End(); }
    }
}
