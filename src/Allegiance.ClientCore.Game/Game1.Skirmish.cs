using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Diagnostics;
using Allegiance.SinglePlayer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame;

public sealed partial class Game1
{
    private readonly SkirmishScreenModel _skirmishScreen = new();
    /// <summary>P1116 — the extracted filesystem artwork root the embedded server
    /// reads (set from <c>LaunchOptions.ServerArtworkPath</c>).</summary>
    private string? _serverArtworkPath;
    /// <summary>P1116 — the lifecycle's own pause latch: background sets it, foreground
    /// clears it. Using the INTENT (not the host's applied flag) keeps a fast
    /// background→foreground pair ordered even while the pause command is in flight.</summary>
    private bool _skirmishLifecyclePaused;
    private SkirmishHost? _skirmish;
    private Task<SkirmishHost>? _skirmishStart;
    private CancellationTokenSource? _skirmishCancel;
    private Task? _skirmishPause;
    private Task _skirmishStop = Task.CompletedTask;
    private bool _skLeft, _skRight, _skPauseKey, _skExitKey;
    private string _skirmishError = "";
    private bool _skirmishSideRequested;
    private bool _skirmishRememberedApplied, _skirmishSeededByBenchmark;
    private bool _observerProofWaitExit;
    private (long Generation, short Ship) _humanCommanderSeat = (-1, -1);
    private double _humanCommanderRetryAt;

    private void BeginSkirmish(SkirmishOptions options, string pilot = "skirmish-test-pilot")
    {
        if (_skirmish is not null || _skirmishStart is not null) return;
        _quickSkirmish = false;
        // P1116 — a panel run uses the offline profile (in-process bots forced, only
        // the fleets its budget carries); a desktop run is the identity function.
        options = SkirmishProfile.For(_offlinePanel).Apply(options);
        if (options.SideSeed is { } sideSeed)
            Console.WriteLine($"[skirmish] start={options.Start} size={options.Size} side={options.PlayerSide} ({SeatName(options.PlayerSide)}) side-seed={sideSeed} race={options.Core.RaceName(options.PlayerCiv)}");
        _skirmishCancel?.Dispose();
        _skirmishCancel = new();
        var token = _skirmishCancel.Token;
        var previousStop = _skirmishStop;
        _skirmishStart = Task.Run(async () =>
        {
            await previousStop.ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            // P1116 — the embedded server reads artwork from a filesystem path; the
            // Android head extracted its own copy out of the APK for it.
            return await SkirmishHost.StartAsync(options, artwork: _serverArtworkPath,
                cancellationToken: token, commanderPilotName: pilot).ConfigureAwait(false);
        });
    }

    private void PrepareSkirmishScreen()
    {
        // SP-6 — restore the player's remembered local skirmish choices (player.json) once,
        // unless a saved benchmark recommendation already seeded the screen this run.
        if (!_skirmishRememberedApplied)
        {
            _skirmishRememberedApplied = true;
            // P1160b — one search per run of the game, when the screen is first needed.
            _skirmishScreen.Offer(SkirmishCore.Installed(_serverArtworkPath));
            // P1191 — a pack that is there but was refused: say so here, where the player looks for the new race.
            if (Allegiance.Core.Content.ExpansionPack.Installed(_serverArtworkPath ?? ExternalPaths.Resolve(ExternalResourceKind.Artwork)).Problem is { } problem)
                _skirmishError = "The crystal pack was not loaded: " + problem;
            if (!_skirmishSeededByBenchmark && IntroPreferences.Load().Skirmish is { } remembered)
                _skirmishScreen.ApplyRemembered(remembered);
        }
    }

    private void UpdateSkirmishMenu(KeyboardState keys, bool up, bool down, bool enter, bool esc)
    {
        PrepareSkirmishScreen();
        bool left = keys.IsKeyDown(Keys.Left), right = keys.IsKeyDown(Keys.Right);
        if (_skirmishStart is null)
        {
            if (up && !_iUp) _skirmishScreen.Move(-1);
            if (down && !_iDown) _skirmishScreen.Move(1);
            if (left && !_skLeft) _skirmishScreen.Change(-1);
            if (right && !_skRight) _skirmishScreen.Change(1);
            if (enter && !_iEnter) ActivateSkirmishRow();
        }
        if (esc && !_iEsc)
        {
            if (_skirmishStart is not null) _skirmishCancel?.Cancel();
            else { _introView = IntroView.Main; _introIndex = 0; }
        }
        _skLeft = left; _skRight = right;
    }

    /// <summary>P1116 — activate the setup screen's highlighted row. The keyboard's
    /// ENTER and a pointer tap both land here, so both start/cycle/back identically
    /// (the Android panel has no keyboard).</summary>
    private void ActivateSkirmishRow()
    {
        if (_skirmishScreen.OnStart)
        {
            _skirmishError = "";
            _skirmishNotRemembered = false;
            var choices = _skirmishScreen.Options.OnDrawnSide();   // SS2 — a side of its own for each match
            string pilot = _pilotBuf.Length > 0 ? _pilotBuf.ToString() : _playerName;
            BeginSkirmish(choices, pilot);
        }
        else if (_skirmishScreen.OnBack) _introView = IntroView.Main;
        else _skirmishScreen.Change(1);
    }

    /// <summary>
    /// P1116 — pointer taps on the intro's list screens. A Quest panel has no
    /// touchscreen and no keyboard: the controller is a pointer delivered as
    /// MotionEvents (the P1113 <c>TouchAvailability</c> seam), so the main menu,
    /// the Training/Skirmish chooser and the skirmish setup rows must be
    /// tappable. Hit testing and drawing share <see cref="IntroLayout"/>'s row
    /// rectangles, so a tap always lands on the row the player sees. Returns
    /// true when a tap was consumed.
    /// </summary>
    private bool HandleIntroTaps()
    {
        var taps = PageTaps();
        if (taps.Count == 0) return false;
        var vp = PageViewport;
        foreach (var (x, y) in taps)
        {
            switch (_introView)
            {
                case IntroView.Main:
                {
                    var entries = IntroEntries;
                    int hit = IntroScreenModel.HitRow(IntroScreenModel.MainLayout(vp.Width, vp.Height, entries).Rows, x, y);
                    if (HitQuickSkirmishArrow(x, y, vp.Width, vp.Height)) return true;
                    if (hit < 0) break;
                    _introIndex = hit;
                    Console.WriteLine($"[intro] tapped '{entries[hit].Label}'");
                    ActivateIntroMain();
                    return true;
                }
                case IntroView.SinglePlayer:
                {
                    int hit = IntroScreenModel.HitRow(IntroLayout.Compute(vp.Width, vp.Height, SinglePlayerChooserModel.RowCount).Rows, x, y);
                    if (hit < 0) break;
                    _singlePlayerChooser.Selected = hit;
                    if (_singlePlayerChooser.Activate()) _trainingScreen.SelectRecommendation(IntroPreferences.Load().FinishedTraining);
                    _introView = _singlePlayerChooser.Activate() ? IntroView.Training : IntroView.SkirmishSetup;
                    Console.WriteLine($"[intro] tapped Single Player -> {(_singlePlayerChooser.Activate() ? "Training" : "Skirmish")}");
                    return true;
                }
                case IntroView.TrainingHandoff:
                {
                    int hit = IntroScreenModel.HitRow(IntroLayout.Compute(vp.Width, vp.Height, TrainingHandoffModel.RowCount).Rows, x, y);
                    if (hit < 0) break;
                    _handoff.Selected = hit;
                    ActivateTrainingHandoff();
                    return true;
                }
                case IntroView.QuickSkirmish:
                {
                    if (IntroScreenModel.HitRow(IntroLayout.Compute(vp.Width, vp.Height, 1).Rows, x, y) < 0) break;
                    LeaveQuickSkirmish();
                    return true;
                }
                case IntroView.SkirmishSetup:
                {
                    int hit = IntroScreenModel.HitRow(IntroLayout.Compute(vp.Width, vp.Height, _skirmishScreen.Count).Rows, x, y);
                    if (hit < 0) break;
                    _skirmishScreen.Select(hit);
                    ActivateSkirmishRow();
                    return true;
                }
            }
        }
        return false;
    }

    private void UpdateSkirmish(KeyboardState keys)
    {
        if (!_observerAutoStarted
            && (Environment.GetEnvironmentVariable("ALLEGIANCE_SP5_PROOF") is { Length: > 0 }
                // P789 — the recorder on/off A-B auto-starts an observer skirmish
                // (size via ALLEGIANCE_SKIRMISH_SIZE) WITHOUT the SP-5 proof's
                // self-exit, so the client stays up for a fixed measurement window.
                || Environment.GetEnvironmentVariable("ALLEGIANCE_SKIRMISH_AUTO") is { Length: > 0 }))
        {
            _observerAutoStarted = true;
            // SP-6 — ALLEGIANCE_SKIRMISH_SPEED lets a live proof show a chosen speed's status bar.
            var observerOptions = new SkirmishOptions { StartAsSpectator = true };
            if (Enum.TryParse<SkirmishSpeed>(Environment.GetEnvironmentVariable("ALLEGIANCE_SKIRMISH_SPEED"), ignoreCase: true, out var speed))
                observerOptions = observerOptions with { Speed = speed };
            // P789 — ALLEGIANCE_SKIRMISH_SIZE picks the battle size for the
            // proof (e.g. Epic for the recorder on/off A-B measurement).
            if (Enum.TryParse<SkirmishSize>(Environment.GetEnvironmentVariable("ALLEGIANCE_SKIRMISH_SIZE"), ignoreCase: true, out var proofSize))
                observerOptions = observerOptions with { Size = proofSize };
            BeginSkirmish(observerOptions);
        }
        if (_skirmishStart is { IsCompleted: true } start)
        {
            _skirmishStart = null;
            try
            {
                _skirmish = start.GetAwaiter().GetResult();
                if (_skirmishCancel!.IsCancellationRequested) { StopSkirmish(); return; }
                // P1116 — a panel match keeps the server's per-tick samples so the
                // game-over summary reports a real server tick p95 on the device
                // (one delegate call + one list append per tick; nothing else).
                if (_skirmish.Options.OfflinePanel) _skirmish.BeginMeasurement();
                _skirmishSideRequested = false;
                _humanCommanderSeat = (-1, -1);
                // P789 — every skirmish records its performance; a Showcase-speed
                // battle is a Showcase match, everything else a normal one. The
                // benchmark flow starts its own recorder per measured run.
                if (_benchmark is null && _calibration is null)
                    StartSessionRecording(_skirmish.Options.Speed == SkirmishSpeed.Showcase && _skirmish.Options.Challenge is null
                        ? SessionMatchKind.Showcase : SessionMatchKind.Normal);
                if (_benchmark is not null) _playerName = Allegiance.SinglePlayer.Benchmark.BenchmarkCommand.PilotName;
                else if (_pilotBuf.Length > 0) _playerName = _pilotBuf.ToString();
                var preferences = IntroPreferences.Load();
                if (_benchmark is null && _calibration is null) { preferences.Pilot = _playerName; if (!_skirmish.Options.HostLan && !_skirmishNotRemembered) preferences.Skirmish = SkirmishPrefs.From(_skirmish.Options); preferences.Save(); }
                if (_benchmark is null && _skirmish.Options.StartAsSpectator) { ObserveBenchmarkSharingSession(); StopIntroScan(); EnterLocalSpectator(); return; }
                // Local ports are ephemeral; do not save them as a remembered multiplayer server.
                _returnToIntroOnFailure = true;
                StopIntroScan();
                BeginConnect("127.0.0.1", _skirmish.Port);
                _disconnectTransitioned = false;
                _readyConfirmedShip = null;
                _nextMatchGeneration = _session.World.MissionGeneration;
                _ownReady = true;
                _skirmishSeatAskedAt = 0;
                ArmScoutStart();
                if (_benchmark is null && _skirmish.Options.SpectatorDefault) { _directorActive = true; }
            }
            catch (OperationCanceledException)
            {
                _skirmishError = "Skirmish cancelled.";
                if (_introView == IntroView.QuickSkirmish) LeaveQuickSkirmish();   // nothing to read there: back to the menu
            }
            catch (Exception ex) { _skirmishError = "Could not start skirmish: " + ex.Message; }
        }
        if (_skirmishPause is { IsCompleted: true } pause)
        {
            _skirmishPause = null;
            try { pause.GetAwaiter().GetResult(); }
            catch (Exception ex) { _skirmishError = "Pause failed: " + ex.Message; }
        }
        UpdateChallengeMatch();   // MA-037 — may end the match
        bool ctrl = keys.IsKeyDown(Keys.LeftControl) || keys.IsKeyDown(Keys.RightControl);
        bool exitKey = ctrl && keys.IsKeyDown(Keys.F10);
        if (_skirmish is not null && _benchmark is null && exitKey && !_skExitKey)
        {
            _skExitKey = true;
            StopSkirmish();
            return;
        }
        _skExitKey = exitKey;
        // Keep the human's own payday when taking command (native opt-out,
        // FedSrv/FedSrv.CPP:5535-5544). Workers vote/donate via ordinary AUTODONATE.
        if (_skirmish?.PlayerCommands == true)   // AC1 — as it is now, not as the menu said
            lock (_session.Gate)
                if (_session.World.MyShipId is { } me && _session.World.MySideId == _skirmish.PlayerSide
                    && _humanCommanderSeat != (_session.World.MissionGeneration, me) && _nowSeconds >= _humanCommanderRetryAt)
                {
                    _session.SendAutoDonate(-1);
                    _humanCommanderRetryAt = _nowSeconds + 1;
                    if (_session.World.IsTeamLeader) _humanCommanderSeat = (_session.World.MissionGeneration, me);
                }
        if (_skirmish is not null && !LocalSpectating && _benchmark is null)
            lock (_session.Gate)
                if (_session.World.MyShipId is { } pilot && _session.World.Ships.TryGetValue(pilot, out var ship))
                    _skirmish.SetFocusSector(ship.SectorId);
        UpdateSeatChange();
        if (_skirmish?.Options.HostLan != true) HandleSkirmishSeatKeys(keys);
        bool pauseKey = keys.IsKeyDown(Keys.Pause) || (ctrl && keys.IsKeyDown(Keys.P));
        if (_skirmish is not null && _benchmark is null && pauseKey && !_skPauseKey) ToggleSkirmishPause();
        _skPauseKey = pauseKey;
    }

    private void ToggleSkirmishPause()
    {
        if (_skirmish is not null && !_skirmish.Options.HostLan && _skirmishPause is null)
            QueueSkirmishPause(!_skirmish.Paused);
    }

    /// <summary>
    /// P1116 — pause/resume commands are serialized: a fast background →
    /// foreground pair (headset off/on) must not have the resume overtake the
    /// pause, which would leave the sim paused although the app is foreground.
    /// Each command awaits the previous one first; the UI observes the chain's
    /// completion exactly as before.
    /// </summary>
    private void QueueSkirmishPause(bool paused)
    {
        if (_skirmish is not { } host) return;
        var previous = _skirmishPause;
        var token = _skirmishCancel?.Token ?? default;
        _skirmishPause = Task.Run(async () =>
        {
            if (previous is not null)
            {
                try { await previous.ConfigureAwait(false); }
                catch (Exception) { /* the matched command reported it before the observation point */ }
            }
            await host.SetPausedAsync(paused, token).ConfigureAwait(false);
        });
    }

    private void StopSkirmish()
    {
        // P789 — leaving a Showcase (or any match) early still latches the
        // recorder's summary once, off the frame path.
        if (_skirmish is null && _skirmishStart is null) return;
        bool wasLanHost = _skirmish?.Options.HostLan == true;
        bool wasChallenge = _skirmish?.Options.Challenge is not null;
        _skirmishLifecyclePaused = false;
        CaptureSessionPerformance();
        RetireSkirmish();
        _localSpectating = false;
        _observation = null;
        _mainMenuVisible = false;
        _state = ClientState.Intro;
        _introView = wasLanHost ? IntroView.HostLan : wasChallenge ? IntroView.Challenge : _quickSkirmish ? IntroView.Main : IntroView.SinglePlayer;
        if (wasChallenge) _challenges.Open(ChallengeScreenModel.View.Page);
        _skirmishError = "";
    }

    // The UI drops every reference that could act on the retiring match.
    // All start paths await this exact completion, including LAN port reuse.
    private void RetireSkirmish(bool replaceSession = true)
    {
        EndAiPilot("you left the battle.");   // AP1
        EndOnlinePilot();   // AP1D — its bot settings make room for the next battle's
        var previousStop = _skirmishStop;
        var session = _session;
        var recording = _benchRecording;
        _benchRecording = null;
        session.Recording = null;
        var host = _skirmish;
        var start = _skirmishStart;
        var cancel = _skirmishCancel;
        var pause = _skirmishPause;
        var seat = _seatChange;
        _skirmish = null;
        _scoutStart = null;
        _skirmishStart = null;
        _skirmishCancel = null;
        _skirmishPause = null;
        _seatChange = null;
        _requestedSeat = null;
        if (replaceSession)
        {
            _session = NewSession();
            WireSession(_session);
        }
        _skirmishStop = Task.Run(async () =>
        {
            using (cancel)
            {
                cancel?.Cancel();
                if (start is not null)
                {
                    try { host = await start.ConfigureAwait(false); }
                    catch (Exception) when (start.IsCanceled || start.IsFaulted)
                    { /* StartAsync finishes partial-host cleanup before reporting its failure. */ }
                }
                var stop = host?.StopAsync() ?? Task.CompletedTask;
                try
                {
                    try { session.Dispose(); }
                    finally { recording?.Dispose(); }
                    try { await Task.WhenAll(pause ?? Task.CompletedTask, seat ?? Task.CompletedTask).ConfigureAwait(false); }
                    catch (Exception) { /* Observe commands whose match has ended. */ }
                }
                finally { await Task.WhenAll(previousStop, stop).ConfigureAwait(false); }
            }
        });
    }

    private void DisposeSkirmish()
    {
        if (_skirmish is not null || _skirmishStart is not null || _skirmishCancel is not null || _benchRecording is not null)
            RetireSkirmish(replaceSession: false);
        _skirmishStop.GetAwaiter().GetResult();
    }

    private void DrawSkirmishStatus()
    {
        if (_skirmish is null || _finalShot is not null || _benchmark is not null || (LocalSpectating && (_helpVisible || _keyBindVisible || _creditsVisible))) return;
        string status = _skirmish.Failure ?? _skirmish.Notice ?? (_skirmish.Paused ? "PAUSED"
            : $"Skirmish [{_skirmish.Options.Speed} speed] - " + (_skirmish.PlayerCommands   // AC1
                ? "You command | I invest | F3 command view" : "AI commander active"));
        string? challenge = _skirmish.Failure is null && _skirmish.Notice is null && !_skirmish.Paused ? ChallengeMatchLine() : null;
        if (_seatChange is not null) status = "Changing seat (waiting for a playable match)...";
        if (_skirmishError.Length > 0) status = _skirmishError;
        if (_skirmish.Options.HostLan) status = _skirmish.Failure ?? _skirmish.Notice ?? _skirmish.LanStatus;
        else if (challenge is not null && _skirmishError.Length == 0) status = challenge;
        else status += LocalSpectating
            ? "   Ctrl+1 Join Alpha   Ctrl+2 Join Bravo   Ctrl+P Pause   Ctrl+F10 End"
            : (_skirmish.Options.Challenge is null ? "   Esc menu: change seat" : "") + "   Ctrl+P Pause   Ctrl+F10 End";
        if (HudInk.NativePlaces && !LocalSpectating && _nativeFonts is not null) { DrawClassicSkirmishStatus(status, _skirmish.Failure is not null); return; }   // CH1
        _spriteBatch.Begin();
        _spriteBatch.Draw(_whitePixel, new Rectangle(0, 0, GraphicsDevice.Viewport.Width, LocalSpectating ? 126 : 30), new Color(0, 0, 0, 210));
        float scale = Math.Min(1f, (GraphicsDevice.Viewport.Width - 24) / _hudSmall.MeasureString(status).X);
        _spriteBatch.DrawString(_hudSmall, status, new Vector2(12, 6), _skirmish.Failure is null ? HudInk.Cyan : Color.OrangeRed, 0, Vector2.Zero, scale, SpriteEffects.None, 0);
        if (LocalSpectating && _observation is { } frame)
        {
            _spriteBatch.DrawString(_hudSmall, $"SPECTATING  {_skirmishCamera.Mode}  {TimeSpan.FromSeconds(frame.Seconds):hh\\:mm\\:ss}  {frame.Stage}  | V camera, PgUp/PgDn subject, F8 free, F9 action, F1 help", new Vector2(12, 30), Color.White);
            for (int i = 0; i < frame.Sides.Length; i++)
            {
                var side = frame.Sides[i];
                string research = side.Research.Length > 0 ? side.Research : "No active research";
                string line = $"{(side.Id == 0 ? "Alpha" : "Bravo")} ({side.Name})   Kills {side.Kills} / Deaths {side.Deaths}   {research}";
                if (line.Length > 155) line = line[..155];
                _spriteBatch.DrawString(_hudSmall, line, new Vector2(12, 52 + i * 22), i == 0 ? HudInk.Cyan : Color.Orange);
            }
            string skill = SkirmishSkillCounters(_skirmish.Stats);
            if (skill.Length > 0) _spriteBatch.DrawString(_hudSmall, skill, new Vector2(12, 98), HudInk.Of(Color.LightGreen));
        }
        _spriteBatch.End();
    }
}
