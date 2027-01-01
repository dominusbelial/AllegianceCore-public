using System.Text;
using System.Threading;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Allegiance.ClientCore.MonoGame.Discovery;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Jet;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using static Allegiance.ClientCore.Training.TrainingMissionIds;
using XnaKeys = Microsoft.Xna.Framework.Input.Keys;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// P731  -  the intro screen: "choose single player or multiplayer at start".
/// Faithful port of native's <c>WinTrek/introscreen.cpp</c> layout and flow
/// (each element cites its native source below), using the port's 2D UI idiom.
/// With no command-line arguments the client opens here (P644/P726's desktop
/// shortcut); command-line arguments still bypass it entirely.
/// </summary>
public sealed partial class Game1
{
    /// <summary>Which intro sub-view is showing (native moved between the main
    /// screen and its popups  -  FindServerPopup/CreditsPopup/Options; the port
    /// models each as a view of the same screen). TR-2 splits Single Player into a
    /// Training | Skirmish chooser (native's big single-player button trains,
    /// introscreen.cpp:1221/:1558) plus a first-run training-suggestion dialog.
    /// P785 adds the training slideshow screens (native ScreenIDTrainSlideshow /
    /// ScreenIDPostTrainSlideshow, Treki.h:31-32 — the port uses one view whose
    /// dismiss behaviour follows the slideshow kind).</summary>
    private enum IntroView { Main, FindServer, DirectConnect, SinglePlayer, SkirmishSetup, Training, TrainingSlideshow, TrainingHandoff, TrainingSuggest, Credits, Benchmark, BenchmarkOffer, Settings, Help, Career, CreateGame, HostLan, JoinLink, QuickPlay, Recordings, Challenge, QuickSkirmish, Remodels, Start }

    private IntroView _introView = IntroView.Main;
    private int _introIndex;

    /// <summary>TR-2 — single-player entry point: the Training | Skirmish chooser.</summary>
    private readonly SinglePlayerChooserModel _singlePlayerChooser = new();

    /// <summary>TR-2 — the training mission list (Basic Flight playable in TR-2).</summary>
    private readonly TrainingScreenModel _trainingScreen = new();

    /// <summary>TR-2 — "don't ask me again" tick on the first-run training suggestion.</summary>
    private bool _trainingSuggestDontAsk;
    private bool _trainingSuggestHandled;
    private bool _trainingDebugLaunched;

    /// <summary>Native's main-menu button slots and the port's labels. Citations:
    /// SinglePlayer←trainBigButtonPane (:1221)/OnButtonTraining(:1558);
    /// PlayOnline←playIntButtonPane (:1213)/OnButtonInternet(:1822);
    /// PlayLan←playLanButtonPane (:1212)/OnButtonLAN(:1832);
    /// DirectConnect is a MODERN addition (native had no direct-IP field);
    /// Options←optionsButtonPane (:1223)/OnButtonOptions(:1847);
    /// Credits←creditsButtonPane (:1225)/OnButtonCredits(:1853);
    /// Exit←exitButtonPane (:1227)/OnButtonExit(:1799).
    /// P1116 — the rows a head actually offers come from
    /// <see cref="IntroScreenModel.Entries"/> (see <c>IntroEntries</c>); the full
    /// native list stays <see cref="IntroScreenModel.MainLabels"/> for the browser head.</summary>

    private readonly StringBuilder _pilotBuf = new();
    private readonly StringBuilder _directBuf = new();
    private bool _introEditingPilot = true;   // pilot name is the always-on field
    private bool _introEditingDirect;

    // ── Find Server state ──────────────────────────────────────────────────
    private readonly List<DiscoveredServer> _introFound = new();
    private readonly object _introFoundLock = new();
    private DiscoveryEngine? _introEngine;
    private CancellationTokenSource? _introScanCts;
    private Task? _introScanTask;
    private bool _introScanRunning;
    private string _introFindError = "";
    // VP3 — the cursor is on a SERVER (its HostPort), not on a row number: the
    // list is re-filtered and re-sorted every frame and the scan adds servers
    // while the screen is open, so a number would slide onto another server.
    private readonly IntroFindServerWindow _introFindWindow = new();

    // edge latches (main-thread key state)
    private bool _iUp, _iDown, _iEnter, _iEsc, _iTab;

    // P731  -  one-shot real-window proof for the intro screen: ALLEGIANCE_AUTOSHOT
    // (the same env var the in-flight P559 hook uses) requests one real-backbuffer
    // screenshot this many ms after the intro screen appears, then exits.
    private long _introProofDelayMs = -1;
    private long _introProofStartMs;
    private bool _introProofWaitExit;

    /// <summary>P946 — proof-only synthetic intro keys (tools/p946-intro-keys-proof
    /// sets this by reflection; empty = hardware only). Merged by
    /// <see cref="ReadProofKeyboard"/>; separate from the training autoproof's
    /// <c>_proofKeys</c>, which the training pump resets every frame.</summary>
    private XnaKeys[] _introProofKeys = [];

    // P757 — the splash screen (native WinTrek/splashscreen.cpp). The native
    // constructor arms a timeout that advances to the intro screen — 0.01 s
    // because the released build's `g_bQuickstart || true` REVIEW comment makes
    // the quickstart branch unconditional (else 6.85 s) — and ANY key or click
    // skips straight there (OnKey/OnButton, splashscreen.cpp:34-80).
    private double _splashStartSeconds;

    /// <summary>Native's effective splash timeout in seconds (splashscreen.cpp:36-39:
    /// <c>AddEventTarget(&amp;OnTimeout, GetWindow(), 0.01f)</c> — the quickstart
    /// branch is always taken because of the <c>g_bQuickstart || true</c>
    /// REVIEW).</summary>
    public const double SplashTimeoutSeconds = 0.01;

    /// <summary>Enter the splash state (boot, or the intro menu's Replay Intro —
    /// native <c>ScreenIDSplashScreen</c>).</summary>
    private void BeginSplash()
    {
        _state = ClientState.Splash;
        _splashStartSeconds = _nowSeconds;
        Console.WriteLine("[splash] splash screen (timeout to intro)");
    }

    /// <summary>Native <c>SplashScreen</c>: the timeout (or any key/click)
    /// advances to the intro screen (splashscreen.cpp:34-46, 63-80).</summary>
    private void UpdateSplash(KeyboardState ks)
    {
        bool anyKey = ks.GetPressedKeyCount() > 0;
        bool click = PointerMouse.LeftButton == ButtonState.Pressed;
        if (_startWindowWanted || _nowSeconds - _splashStartSeconds >= SplashTimeoutSeconds || anyKey || click)   // LA1 — the start window comes first
        {
            _state = ClientState.Intro;
            InitIntro();
            Console.WriteLine("[splash] -> intro screen");
        }
    }

    private void DrawSplash()
    {
        using var page = PageScale();
        var vp = PageViewport;
        _spriteBatch.BeginPage(SpriteSortMode.Deferred, BlendState.AlphaBlend);
        try
        {
            var title = _hudBig.MeasureString("ALLEGIANCE");
            _spriteBatch.Text(_hudBig, "ALLEGIANCE", new Vector2((vp.Width - title.X) / 2f, vp.Height * 0.42f),
                HudInk.Of(new Color(0.38f, 0.90f, 0.84f)));
            var sub = _hudSmall.MeasureString("loading...");
            _spriteBatch.Text(_hudSmall, "loading...", new Vector2((vp.Width - sub.X) / 2f, vp.Height * 0.42f + 70f),
                HudInk.Of(new Color(0.58f, 0.74f, 0.72f)));
        }
        finally { _spriteBatch.End(); }
    }

    /// <summary>Load remembered values (player.json, P731) into the intro screen.</summary>
    private void InitIntro()
    {
        _introLoaded = true;
        if (long.TryParse(Environment.GetEnvironmentVariable("ALLEGIANCE_AUTOSHOT"),
                System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out var delay) && delay >= 0)
        {
            _introProofDelayMs = delay;
            _introProofStartMs = Environment.TickCount64;
        }
        var prefs = IntroPreferences.Load();
        if (!string.IsNullOrWhiteSpace(prefs.Pilot))
        {
            _pilotBuf.Clear();
            _pilotBuf.Append(prefs.Pilot);
            _playerName = prefs.Pilot;
        }
        // P871b — an explicit --lobby wins over the remembered value (P871 let the
        // preference overwrite it, so the wizard/directory chat talked to the
        // default 127.0.0.1:5000 no matter what the command line said).
        if (prefs.Lobby.Length > 0 && !_lobbyUrlExplicit) _lobbyUrl = prefs.Lobby;
        _directBuf.Clear();
        if (!string.IsNullOrWhiteSpace(prefs.Server))
        {
            _directBuf.Append(IntroScreenModel.DirectAddress(prefs.Server, prefs.Port));
        }
        _introView = _introProofDelayMs >= 0 && Environment.GetEnvironmentVariable("ALLEGIANCE_SKIRMISH_SETUP_PROOF") == "1"
            ? IntroView.SkirmishSetup
            // P1116 — the Android/Quest panel lands on the skirmish setup screen:
            // its offline match IS the local skirmish, and a panel pointer cannot
            // type a pilot name or walk a keyboard menu on a fresh boot.
            : _offlinePanel ? IntroView.SkirmishSetup : IntroView.Main;
        _introIndex = 0;
        // TR-2 — the native first-run training suggestion (introscreen.cpp:1305): shown once
        // until the player trains or ticks "don't ask me again" (Ui.ShowStartupTrainingSuggestion).
        _trainingSuggestDontAsk = false;
        _trainingSuggestHandled = false;
        if (_introView == IntroView.Main && prefs.ShowStartupTrainingSuggestion && HostPlatform.OfflineBattles)
        {
            _introView = IntroView.TrainingSuggest;
            Console.WriteLine("[intro] first-run training suggestion shown (Ui.ShowStartupTrainingSuggestion)");
        }
        if (_startWindowWanted) OpenStartWindow(then: _introView);   // LA1
        StartPendingJoinLink();
        Console.WriteLine($"[intro] remembered pilot '{_playerName}', server '{prefs.Server}:{prefs.Port}'");
    }

    // Native excludes the splash from global Trek keys (WinTrek.cpp:9281);
    // SplashScreen::OnKey owns skipping it (splashscreen.cpp:76-81). Intro
    // subviews supply their own Back action, including the first-run suggestion
    // popup (introscreen.cpp:1305-1324). Root intro still allows MainMenu.
    private bool HandleIntroScreenInput(KeyboardState keys)
    {
        if (_state == ClientState.Splash)
        {
            _escWasDown = ActionDown(keys, "MainMenu");
            UpdateSplash(keys);
            return true;
        }
        if (_state == ClientState.Intro && _introView != IntroView.Main && !_mainMenuVisible
            && !_helpVisible && !_keyBindVisible && !_creditsVisible)
        {
            _menuConsumedFrame = false;
            _escWasDown = ActionDown(keys, "MainMenu");
            UpdateIntro(keys);
            return true;
        }
        return false;
    }

    private void UpdateIntro(KeyboardState ks)
    {
        ReadIntroPointer();   // MA-037
        // Native OpenPopup owns the keyboard over the retained UI screen
        // (engine/popup.cpp:391-411; WinTrek.cpp:4229). Observe held keys so
        // resuming cannot activate a hidden entry with the popup's Enter/arrow press.
        if (_mainMenuVisible || _menuConsumedFrame)
        {
            _iUp = ks.IsKeyDown(XnaKeys.Up); _iDown = ks.IsKeyDown(XnaKeys.Down);
            _iEnter = ks.IsKeyDown(XnaKeys.Enter); _iEsc = ks.IsKeyDown(XnaKeys.Escape);
            _iTab = ks.IsKeyDown(XnaKeys.Tab);
            return;
        }
        // MA007 — before a pending join link: that waits until the attempt has ended.
        if (_introView == IntroView.QuickPlay) { UpdateQuickPlay(ks); return; }
        StartPendingJoinLink();
        if (_introView == IntroView.JoinLink) { UpdateJoinLink(ks); return; }
        // P1116 — pointer taps before keys: a Quest panel's controller is a
        // pointer (P1113), so the intro's list screens act on taps as well.
        if (TouchAvailable() && HandleIntroTaps()) return;
        UpdateIdentity(ks);
        if (_trainingLaunchRequested)
        {
            _trainingLaunchRequested = false;
            StartTrainingMission(Tm10FreeFlight);
            return;
        }
        // Real-window proof hook: ALLEGIANCE_TRAINING_START=<missionId> starts that training
        // mission straight from the intro (one-shot; inert when the var is unset), so the full
        // launch → loopback join → mission script path runs in a real client.
        if (!_trainingStartProofSeeded
            && Environment.GetEnvironmentVariable("ALLEGIANCE_TRAINING_START") is { Length: > 0 } startProof
            && int.TryParse(startProof, out var startProofId))
        {
            _trainingStartProofSeeded = true;
            Console.WriteLine($"[training] proof start of mission {startProofId} (ALLEGIANCE_TRAINING_START)");
            BeginTrainingMission(startProofId);
            return;
        }
        // P871b  -  one-shot proof hook: open the New Game wizard straight from the
        // intro (inert unless ALLEGIANCE_PROOF_CREATE_GAME is set), so real-window
        // evidence can photograph the wizard against the live lobby catalog.
        // ALLEGIANCE_AUTOSHOT (below) then takes the frame.
        if (!_createGameProofSeeded
            && Environment.GetEnvironmentVariable("ALLEGIANCE_PROOF_CREATE_GAME") is { Length: > 0 })
        {
            _createGameProofSeeded = true;
            Console.WriteLine("[create] proof: opening the New Game wizard (ALLEGIANCE_PROOF_CREATE_GAME)");
            EnterCreateGame();
        }
        // P731  -  one-shot proof: schedule the real-backbuffer screenshot after
        // the delay, then exit once the Draw-end flush has written it.
        if (_introProofDelayMs >= 0)
        {
            if (_introProofWaitExit)
            {
                if (!_autoShotScheduled) { Exit(); return; }   // flushed; leave
            }
            else if (_introProofStartMs > 0
                && Environment.TickCount64 - _introProofStartMs >= _introProofDelayMs)
            {
                _autoShotName = _introView == IntroView.SinglePlayer ? "skirmish_setup_proof" : "intro_proof";
                _autoShotScheduled = true;
                _introProofWaitExit = true;
                Console.WriteLine("[intro] ALLEGIANCE_AUTOSHOT: intro proof queued");
            }
        }

        // TR-5 — native Free Flight (Mission 10) has no training-screen button; it is a dev/debug
        // mission launched through the bStartTraining flag (trainingscreen.cpp:105-108, m_iMissionNext
        // set to c_TM_10_Free_Flight). Match that: ALLEGIANCE_TRAIN_MISSION=&lt;id&gt; force-starts that
        // mission once from the intro (keeps Free Flight off the chooser, as native does).
        if (!_trainingDebugLaunched && Environment.GetEnvironmentVariable("ALLEGIANCE_TRAIN_MISSION") is { Length: > 0 } dbg
            && int.TryParse(dbg, out int dbgMission))
        {
            _trainingDebugLaunched = true;
            Console.WriteLine($"[intro] ALLEGIANCE_TRAIN_MISSION={dbgMission} -> starting training mission (native bStartTraining path)");
            StartTrainingMission(dbgMission);
        }

        // Drive the (reused) lobby fetch so the Find Server list can merge the
        // online lobby over the VPN/network too.
        ConsumeLobbyResultIntoIntro();
        if (!_offlinePanel && !_lobbyFetchInFlight && _lobbyUrl.Length > 0 && _nowSeconds - _lastLobbyFetch >= LobbyRefreshSeconds)
        {
            _lastLobbyFetch = _nowSeconds;
            _lobbyFetchInFlight = true;
            _ = FetchServersAsync();
        }

        bool up = ks.IsKeyDown(XnaKeys.Up), down = ks.IsKeyDown(XnaKeys.Down);
        bool enter = ks.IsKeyDown(XnaKeys.Enter), esc = ks.IsKeyDown(XnaKeys.Escape);
        bool tab = ks.IsKeyDown(XnaKeys.Tab);
        // MA-037 — the pad's cross, A and B on the main menu, the challenge screens, (SS2) Quick Skirmish and (SD1) the options. The other views stay as they were.
        if (_introView is IntroView.Main or IntroView.Challenge or IntroView.QuickSkirmish or IntroView.Settings or IntroView.Remodels or IntroView.Start)
        {
            var pad = GamePadNavNow();
            up |= pad.Up; down |= pad.Down; enter |= pad.Accept; esc |= pad.Back;
        }

        if (_introView is IntroView.FindServer or IntroView.DirectConnect)
            if (tab && !_iTab) _editingLanPassword = !_editingLanPassword;
        switch (_introView)
        {
            case IntroView.Main:
            {
                // P946 — Up/Down always move the menu. The pilot-name field never
                // used the arrow keys, so taking them from the menu (the old
                // `&& !_introEditingPilot`) only made the screen feel blocked;
                // typing still goes to the name while the field has focus, and
                // Enter keeps its meaning (activate the highlighted entry). Tab
                // toggles the field only when there is no identity account.
                if (!UpdateRemodelOffer(ks, up, down, enter) && !UpdateQuickSkirmishRow(ks) && !UpdateQuickPlayEntry(ks, up, down, enter) && !ClickIntroMain()) UpdateIntroMainKeys(up, down, enter, tab);
                break;
            }

            case IntroView.FindServer:
            {
                // VP3 — up/down move the cursor over the FILTERED list (the rows
                // that are drawn), wrapping as before, and the cursor keeps its
                // server when the list changes under it.
                if ((up && !_iUp) || (down && !_iDown))
                {
                    List<DiscoveredServer> rows;
                    lock (_introFoundLock) rows = IntroFindServerList.FilterAndSort(_introFound);
                    _introFindWindow.Move(rows, up && !_iUp ? -1 : +1);
                    SyncFindServerPasswordFocus();
                }
                // P970 — the "remember for this server" checkbox (F8; the password
                // box owns typed characters, so the toggle is a function key).
                UpdateRememberToggle(ks);
                // The lobby merge can change the selected row under a still cursor
                // (a new password-protected game appears): re-sync once per target.
                SyncFindServerPasswordFocus();
                if (enter && !_iEnter) JoinIntroFound();
                if (esc && !_iEsc) LeaveIntroFindServer();
                // P871 — native's server list also opened the Create Game wizard
                // (NewGameScreen); N is the port's new-game key. P946 — not while
                // the password field owns typing (a password with an 'n' was
                // silently opening the wizard instead of typing).
                var findFocus = IntroScreenModel.FindServerFocus(_editingLanPassword);
                if (IntroScreenModel.FindServerNewGameKey(findFocus)
                    && ks.IsKeyDown(XnaKeys.N) && !_iN) EnterCreateGame();
                break;
            }

            case IntroView.HostLan:
                UpdateHostLan(ks, up, down, enter, esc);
                break;
            case IntroView.CreateGame:
                UpdateCreateGame(ks, up, down, enter, esc);
                break;

            case IntroView.DirectConnect:
                UpdateRememberToggle(ks);
                if (enter && !_iEnter) ConnectDirectIntro();
                if (esc && !_iEsc) ReturnToIntroMain(IntroCommand.DirectConnect);
                break;

            case IntroView.SinglePlayer:   // TR-2 — the Training | Skirmish chooser
                UpdateSinglePlayerChooser(ks, up, down, enter, esc);
                break;
            case IntroView.SkirmishSetup: // P727 — the skirmish options behind "Skirmish"
                UpdateSkirmishMenu(ks, up, down, enter, esc);
                break;
            case IntroView.Training:      // TR-2 — the native training mission list
                UpdateTrainingScreen(ks, up, down, enter, esc);
                break;
            case IntroView.TrainingSlideshow: // P785 — native ScreenIDTrainSlideshow/PostTrainSlideshow
                UpdateTrainingSlideshow(ks);
                break;
            case IntroView.TrainingHandoff: // MA-008 — after First Flight
                UpdateTrainingHandoff(ks, up, down, enter, esc);
                break;
            case IntroView.TrainingSuggest: // TR-2 — the one-shot first-run suggestion dialog
                UpdateTrainingSuggest(ks, enter, esc);
                break;
            case IntroView.Settings:
                UpdateOptionsMenu(ks);
                break;
            case IntroView.Help:
                // P757 — the manual (native HelpPane: topic nav + Back history +
                // page scroll, effect/help.cpp:225-296).
                if (up && !_iUp) _helpManual.MoveTopicSelection(-1);
                if (down && !_iDown) _helpManual.MoveTopicSelection(+1);
                if (ks.IsKeyDown(XnaKeys.Back) && !_iBack) _helpManual.Back();
                if (ks.IsKeyDown(XnaKeys.PageUp) && !_iPgUp) _helpManual.ScrollBy(-6, 14);
                if (ks.IsKeyDown(XnaKeys.PageDown) && !_iPgDn) _helpManual.ScrollBy(+6, 14);
                if (esc && !_iEsc) ReturnToIntroMain(IntroCommand.Help);
                break;
            case IntroView.Benchmark:
            case IntroView.BenchmarkOffer:
                UpdateBenchmarkMenu(up, down, enter, esc);
                break;
            case IntroView.Credits:
                if (esc && !_iEsc) { _introView = IntroView.Main; _introIndex = 0; }
                break;
            case IntroView.Career:
                UpdateCareerScreen(ks, up, down, enter, esc, tab);
                break;
            case IntroView.Recordings:
                UpdateRecordings(ks, up, down, enter, esc);
                break;
            case IntroView.Challenge:
                UpdateChallenges(ks, up, down, enter, esc);
                break;
            case IntroView.Remodels:   // RP1
                UpdateRemodels(up, down, enter, esc);
                break;
            case IntroView.QuickSkirmish:
                UpdateQuickSkirmish(enter, esc);
                break;
            case IntroView.Start:   // LA1
                UpdateStartWindow(ks, up, down, enter, esc, tab, GamePadNavNow());
                break;
        }

        HandleIntroBackspace(ks);

        _iUp = up; _iDown = down; _iEnter = enter; _iEsc = esc; _iTab = tab;
        _iBack = ks.IsKeyDown(XnaKeys.Back); _iPgUp = ks.IsKeyDown(XnaKeys.PageUp); _iPgDn = ks.IsKeyDown(XnaKeys.PageDown);
        _iN = ks.IsKeyDown(XnaKeys.N); _iLeft = ks.IsKeyDown(XnaKeys.Left); _iRight = ks.IsKeyDown(XnaKeys.Right);
    }

    // P757 — extra intro edge latches (manual Back/scroll).
    private bool _iBack, _iPgUp, _iPgDn;
    // P871 — the create-game wizard's edge latches (N opens it; LEFT/RIGHT cycle).
    private bool _iN, _iLeft, _iRight;
    // P806 — the native options MENU TREE (root + Sound/Game/Chat submenus,
    // WinTrek.cpp:4429-4442, 4502-4590) and the intro credits' scroll position
    // (native creditsTime, introscreen.cpp:643-653).
    private readonly OptionsMenuModel _optionsMenu = new();
    private float _introCreditsScroll;
    // P757 — the shared manual model (intro Help + the in-flight H overlay).
    private Rendering.HelpManualModel _helpManual = new();

    private void HandleIntroBackspace(KeyboardState ks)
    {
        bool back = ks.IsKeyDown(XnaKeys.Back);
        // Track a hold so holding Back repeats (simple repeat, like native edit).
        if (!back) { _iBackRepeat = 0; return; }
        _iBackRepeat++;
        if (_iBackRepeat == 1 || (_iBackRepeat > 20 && _iBackRepeat % 4 == 0))
        {
            if (_introEditingPilot && _introView == IntroView.Main && _pilotBuf.Length > 0)
                _pilotBuf.Length--;
            else if (_introView is IntroView.FindServer or IntroView.DirectConnect or IntroView.JoinLink && _editingLanPassword && _lanJoinPassword.Length > 0)
                _lanJoinPassword.Length--;
            else if (_introEditingDirect && !_editingLanPassword && _introView == IntroView.DirectConnect && _directBuf.Length > 0)
                _directBuf.Length--;
            else if (_introView == IntroView.Start)
                TypeInStartWindow('\b');
        }
    }
    private int _iBackRepeat;

    private void ActivateIntroMain()
    {
        switch (IntroScreenModel.Activate(IntroEntries, _introIndex))
        {
            case IntroCommand.HostLan:
                RememberHostChoices();   // HO1
                _hostLanScreen.UseInternetLobby(null);
                _introView = IntroView.HostLan;
                _skirmishError = "";
                break;
            case IntroCommand.HostInternet:
                // P947 — the resolved _lobbyUrl + the built-in default fallback.
                RememberHostChoices();
                _hostLanScreen.UseInternetLobby(LobbyUrl.EffectiveUrl(_lobbyUrl));
                _introView = IntroView.HostLan;
                _skirmishError = "";
                break;
            case IntroCommand.SinglePlayer:   // → skirmish entry hook (P727 implements the skirmish).
                _introView = IntroView.SinglePlayer;
                break;
            case IntroCommand.Lobby:          // Play Online → the port's lobby server browser.
                if (string.IsNullOrEmpty(_lobbyUrl)) _lobbyUrl = ServerListing.LobbyUrlDefault;
                _state = ClientState.Lobby;
                Console.WriteLine("[intro] Play Online -> lobby server browser");
                break;
            case IntroCommand.FindServer:     // Play LAN / Find Server → merged discovery list.
                EnterIntroFindServer();
                break;
            case IntroCommand.DirectConnect:  // modern addition.
                _introView = IntroView.DirectConnect;
                _introEditingDirect = true;
                // P970 — prefill a remembered password for the address already in
                // the box (player.json remembers the last server).
                SeedJoinPassword(IntroScreenModel.TryParseDirect(_directBuf.ToString(), 6073, out var dcHost, out var dcPort)
                    ? SavedGamePasswords.HostKey(dcHost, dcPort) : null);
                break;
            case IntroCommand.Options:        // native OnButtonOptions → ShowOptionsMenu (introscreen.cpp:1847-1851): the four-group options menu.
                _introView = IntroView.Settings;
                _optionsMenu.Reset();
                _optionsPrefsLoaded = false;   // re-read player.json once on open (P757b)
                EnsureOptionsPrefs();
                break;
            case IntroCommand.Benchmark:
                _introView = IntroView.Benchmark;
                break;
            case IntroCommand.Credits:
                _introView = IntroView.Credits;
                _introCreditsScroll = 0f;      // native creditsTime resets on open (introscreen.cpp:653)
                break;
            case IntroCommand.ReplayIntro:    // native OnButtonIntro → ScreenIDSplashScreen (introscreen.cpp:1865-1876).
                BeginSplash();
                break;
            case IntroCommand.Help:           // native OnButtonHelp → GetWindow()->OnHelp(true) (introscreen.cpp:1806-1810).
                _introView = IntroView.Help;
                _helpManual = new Rendering.HelpManualModel();
                Console.WriteLine("[intro] Help -> manual (hlpStart)");
                break;
            case IntroCommand.Exit:           // native OnButtonExit: GetWindow()->StartClose(), :1799.
                Exit();
                break;
            case IntroCommand.Career:         // P808c — career screens (port's lobby portal).
                EnterCareerScreen();
                break;
            case IntroCommand.WatchRecording: // MA-039 — port addition.
                EnterRecordings();
                break;
            case IntroCommand.QuickSkirmish:  // SS2 — port addition.
                StartQuickSkirmish();
                break;
            case IntroCommand.Challenge:      // MA-037 — port addition.
                EnterChallenges();
                break;
        }
    }

    // ── TR-2 — Single Player: Training | Skirmish chooser ──────────────────
    private void UpdateSinglePlayerChooser(KeyboardState ks, bool up, bool down, bool enter, bool esc)
    {
        if (up && !_iUp) _singlePlayerChooser.Move(-1);
        if (down && !_iDown) _singlePlayerChooser.Move(1);
        if (enter && !_iEnter)
        {
            if (_singlePlayerChooser.Activate()) _trainingScreen.SelectRecommendation(IntroPreferences.Load().FinishedTraining);
            _introView = _singlePlayerChooser.Activate() ? IntroView.Training : IntroView.SkirmishSetup;
            Console.WriteLine($"[intro] Single Player -> {(_singlePlayerChooser.Activate() ? "Training" : "Skirmish")}");
        }
        if (esc && !_iEsc) { _introView = IntroView.Main; _introIndex = 0; }
    }

    // ── TR-2 — the training mission list (every mission playable; P785 adds TM1) ──
    private void UpdateTrainingScreen(KeyboardState ks, bool up, bool down, bool enter, bool esc)
    {
        if (up && !_iUp) _trainingScreen.Move(-1);
        if (down && !_iDown) _trainingScreen.Move(1);
        if (enter && !_iEnter)
        {
            if (_trainingScreen.CanStart)
                StartTrainingMission(_trainingScreen.Selected.MissionId);
            else
                Console.WriteLine($"[training] mission {_trainingScreen.Selected.MissionId} locked (coming soon)");
        }
        if (esc && !_iEsc)
        {
            // P785 — native OnButtonBack (trainingscreen.cpp:160-164): the back button
            // goes to ScreenIDIntroScreen (the main menu), NOT the chooser.
            _introView = IntroView.Main;
            _introIndex = 0;
        }
    }

    /// <summary>
    /// TR-2 — begin a native training mission on the embedded single-player host
    /// (training host mode, P727 + TR-1). P785: missions 2-8 first show the native
    /// pre-mission slideshow (trainingscreen.cpp:187-198 → ScreenIDTrainSlideshow; its
    /// Dismiss starts the mission, TrainingSlideshow.cpp:30-50); TM1 is the Introduction
    /// slideshow; Free Flight (10) skips it (trainingscreen.cpp:198-206).
    /// </summary>
    private void StartTrainingMission(int missionId)
    {
        // trainingscreen.cpp:168-179: even Introduction or a cancelled prelude
        // counts as a launch; replaying earlier lessons does not advance the recommendation.
        _trainingScreen.RecommendNext(missionId);
        var prefs = IntroPreferences.Load();
        prefs.ShowStartupTrainingSuggestion = false;
        prefs.Save();
        if (missionId == Tm1Introduction)
            BeginTrainingMission(missionId);   // routes to the tm_1_introduction (post) slideshow
        else if (missionId is Tm10FreeFlight or PortFirstFlight)
            BeginTrainingMission(missionId);   // native skips the slideshow for Free Flight; First Flight has none
        else
        {
            var name = TrainingScreenModel.NameOf(missionId);
            BeginTrainingSlideshow(TrainingSlides.PreMission(missionId, name, _assets), isPost: false, missionId);
        }
    }

    // ── TR-2 — the one-shot first-run training suggestion dialog ───────────
    private void UpdateTrainingSuggest(KeyboardState ks, bool enter, bool esc)
    {
        // Tab toggles the "don't ask me again" checkbox; Enter accepts (begin training);
        // Esc declines (clear the flag, go to the main menu).
        bool tab = ks.IsKeyDown(XnaKeys.Tab);
        if (tab && !_iTab && _identityScreen.Account is null) _trainingSuggestDontAsk = !_trainingSuggestDontAsk;
        if ((enter || esc) && !_trainingSuggestHandled)
        {
            _trainingSuggestHandled = true;
            ClearTrainingSuggestionFlag();
            if (enter)
            {
                _introView = IntroView.SinglePlayer;      // jump into training
                _singlePlayerChooser.Selected = 0;        // Training highlighted
            }
            else
            {
                _introView = IntroView.Main;
                _introIndex = 0;
            }
            Console.WriteLine($"[intro] training suggestion dismissed (begin={enter}, dontAsk={_trainingSuggestDontAsk})");
        }
    }

    /// <summary>Clear the first-run training-suggestion flag (native introscreen.cpp:1055).</summary>
    private void ClearTrainingSuggestionFlag()
    {
        var prefs = IntroPreferences.Load();
        prefs.ShowStartupTrainingSuggestion = false;
        prefs.Save();
    }

    private void EnterIntroFindServer()
    {
        _introView = IntroView.FindServer;
        _introFindError = "";
        _joinPasswordError = "";
        _findPasswordFocusTarget = null;   // P970 — re-sync the password focus on entry
        lock (_introFoundLock) _introFound.Clear();
        _introFindWindow.Reset();          // VP3 — a fresh scan starts with no server chosen
        _introEngine?.Dispose();
        _introEngine = new DiscoveryEngine();
        _introScanRunning = true;
        _introScanCts = new CancellationTokenSource();
        var ct = _introScanCts.Token;
        _introScanTask = Task.Run(() => IntroScanLoop(ct));
        Console.WriteLine("[intro] Find Server: discovery scan started (LAN broadcast/multicast, Tailscale, subnet, favorites, lobby)");
    }

    private void LeaveIntroFindServer()
    {
        StopIntroScan();
        ReturnToIntroMain(IntroCommand.FindServer);
    }

    /// <summary>Background scan loop: run a full multi-source scan, publish
    /// incrementally, then re-scan on native's LAN poll cadence (1.0 s, native
    /// introscreen.cpp:824) while the view is open.</summary>
    private async Task IntroScanLoop(CancellationToken ct)
    {
        var coord = new DiscoveryCoordinator(_introEngine!);
        var opts = new DiscoveryScanOptions
        {
            Favorites = IntroPreferences.Load().Recent,
            OnFound = s =>
            {
                lock (_introFoundLock)
                {
                    // de-dupe against what's already shown
                    if (_introFound.All(e => e.HostPort != s.HostPort))
                        _introFound.Add(s);
                }
            },
        };
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (HostPlatform.HasSockets) coord.Scan(opts, ct);
                _termsStatus.Refresh();
                // Merge lobby listings (Play Online's directory) as Lobby entries.
                MergeIntroLobby();
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                _introFindError = ex.Message;
                break;
            }
            try { await Task.Delay((int)(DiscoveryDefaults.LanRefreshSeconds * 1000), ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }

    private void MergeIntroLobby()
    {
        List<ServerListing> servers;
        lock (_introLobbyLock)
        {
            servers = new List<ServerListing>(_servers);
        }
        lock (_introFoundLock)
        {
            foreach (var s in servers)
            {
                var id = s.MissionCookie == uint.MaxValue ? $"{s.Address}:{s.Port}" : $"{s.Address}:{s.Port}/{s.MissionCookie}";
                if (_introFound.All(e => e.HostPort != id))
                    _introFound.Add(new DiscoveredServer(
                        Name: s.Name, Address: s.Address, Port: s.Port,
                        Source: DiscoverySource.Lobby, PingMs: 0,
                        Map: s.MissionName, Players: s.PlayerCount, MaxPlayers: s.MaxPlayers,
                        Version: s.Version, DisplayName: "", Verified: s.Verified, IdentityServerId: s.IdentityServerId, MissionCookie: s.MissionCookie, UdpPort: s.UdpPort,
                        // P970 — carry the advertised password requirement so the
                        // Find Server row shows its lock and the join asks up front.
                        PasswordRequired: s.PasswordRequired, Terms: s.Terms));
            }
        }
    }

    private void ConsumeLobbyResultIntoIntro()
    {
        if (!_lobbyResultPending) return;
        _lobbyResultPending = false;
        _lobbyResultError = null;
        if (_lobbyResultData is { } data)
        {
            lock (_introLobbyLock)
            {
                // P894 — same browse-time version gate as the lobby screen: an
                // unjoinable listing is not offered, and the Find Server footer
                // says why (with the updater pointer).
                var (visible, hiddenOld) = ServerListing.FilterForClient(data, InstalledClientVersion);
                _servers.Clear();
                _servers.AddRange(ServerListing.ExpandMissions(visible));
                if (hiddenOld > 0 && _introFindError.Length == 0)
                    _introFindError = $"{hiddenOld} server(s) require a newer client - update from the lobby's update feed";
            }
        }
        _lobbyResultData = null;
    }

    /// <summary>P970 — when the Find Server cursor lands on a game that advertises a
    /// password, the password field takes focus with a saved password prefilled
    /// (one sync per target, so a manual TAB toggle is never fought).</summary>
    private string? _findPasswordFocusTarget;

    private void SyncFindServerPasswordFocus()
    {
        DiscoveredServer? target;
        lock (_introFoundLock)
        {
            // VP3 — follow the chosen SERVER (HostPort) through the new list.
            var list = IntroFindServerList.FilterAndSort(_introFound);
            target = _introFindWindow.Server(list);
        }
        if (target is null) return;
        string key = SavedGamePasswords.HostKey(target.Address, target.Port);
        if (key == _findPasswordFocusTarget) return;
        _findPasswordFocusTarget = key;
        // A different server never inherits the previous one's typed password;
        // LAN/multicast discovery cannot advertise the requirement, so an open
        // row simply leaves the field to TAB.
        _lanJoinPassword.Clear();
        _editingLanPassword = target.PasswordRequired;
        SeedJoinPassword(key);
        if (target.PasswordRequired) Console.WriteLine($"[join] '{target.Name}' requires a password - field focused");
    }

    private void JoinIntroFound()
    {
        DiscoveredServer? target;
        lock (_introFoundLock)
        {
            // P757 — join what the filtered, sorted list shows at this cursor.
            // VP3 — the cursor is the SERVER it was on, whatever row it now has.
            var list = IntroFindServerList.FilterAndSort(_introFound);
            if (list.Count == 0) return;
            target = _introFindWindow.Server(list);
        }
        if (target is null) return;
        JoinFromIntro(target.Address, target.Port, target.MissionCookie, target);
    }

    /// <summary>Common join path for every intro route: remember in player.json,
    /// stamp the pilot name, then connect.</summary>
    private void JoinFromIntro(string host, int port, uint missionCookie = uint.MaxValue, DiscoveredServer? discovered = null)
    {
        if (port <= 0) { _introFindError = "Server advertises no valid port."; return; }
        if (_pilotBuf.Length > 0) _playerName = _pilotBuf.ToString();
        var prefs = IntroPreferences.Load();
        prefs.Pilot = _playerName;
        prefs.Lobby = _lobbyUrl;
        prefs.Remember(host, port);
        prefs.Save();
        StopIntroScan();
        _returnToIntroOnFailure = true;   // failed joins come back to the intro
        Console.WriteLine($"[intro] joining {host}:{port} as '{_playerName}'");
        BeginConnect(host, (ushort)port, missionCookie, discovered);
    }

    /// <summary>Cancel + join the background Find Server scan (called when the
    /// player joins a server or leaves the view).</summary>
    private void StopIntroScan()
    {
        _introScanRunning = false;
        _introScanCts?.Cancel();
        try { if (HostPlatform.HasThreads) _introScanTask?.Wait(200); } catch { /* ignore */ }
        _introScanTask = null;
        _introScanCts?.Dispose();
        _introScanCts = null;
        _introEngine?.Dispose();
        _introEngine = null;
    }

    private void ConnectDirectIntro()
    {
        if (!IntroScreenModel.TryParseDirect(_directBuf.ToString(), 6073, out var host, out var port))
            return;
        JoinFromIntro(host, port);
    }

    // ── Drawing ─────────────────────────────────────────────────────────────
    private void DrawIntro()
    {
        if (_introView == IntroView.Start) { DrawStartWindow(); return; }   // LA1 — a look of its own
        using var page = PageScale();
        var vp = PageViewport;
        float w = vp.Width, h = vp.Height;
        if (_introView == IntroView.Help && Rendering.HelpManualModel.IsControlsTopic(_helpManual.CurrentTopic))
        {
            _helpOverlayRenderer.Draw(vp, _helpManual);
            DrawHangarQuitConfirmation();
            return;
        }
        _spriteBatch.BeginPage(_introView is IntroView.Benchmark or IntroView.BenchmarkOffer ? SpriteSortMode.Immediate : SpriteSortMode.Deferred,
            BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);
        try
        {
            var titleCol = HudInk.Of(new Color(HudColor.TealAccent.R, HudColor.TealAccent.G, HudColor.TealAccent.B));
            var dimCol = HudInk.Of(new Color(0.48f, 0.64f, 0.62f));
            var textCol = HudInk.Of(new Color(0.88f, 0.96f, 0.95f));

            switch (_introView)
            {
                case IntroView.QuickPlay: DrawIntroQuickPlay(w, h, titleCol, dimCol, textCol); break;
                case IntroView.JoinLink: DrawJoinLink(w, h, titleCol, dimCol, textCol); break;
                case IntroView.Settings: DrawPrivacySettings(w, h, titleCol, dimCol); break;
                case IntroView.Benchmark:
                case IntroView.BenchmarkOffer: DrawBenchmarkMenu(w, h, titleCol, dimCol, textCol); break;
                case IntroView.Main: DrawIntroMain(w, h, titleCol, dimCol, textCol); break;
                case IntroView.FindServer: DrawIntroFindServer(w, h, titleCol, dimCol, textCol); break;
                case IntroView.DirectConnect: DrawIntroDirect(w, h, titleCol, dimCol, textCol); break;
                case IntroView.SinglePlayer: DrawIntroChooser(w, h, titleCol, dimCol, textCol); break;
                case IntroView.HostLan: DrawIntroHostLan(w, h, titleCol, dimCol, textCol); break;
                case IntroView.SkirmishSetup: DrawIntroSkirmishSetup(w, h, titleCol, dimCol, textCol); break;
                case IntroView.Training: DrawIntroTraining(w, h, titleCol, dimCol, textCol); break;
                case IntroView.TrainingSlideshow: DrawIntroSlideshow(w, h, titleCol, dimCol, textCol); break;
                case IntroView.TrainingHandoff: DrawTrainingHandoff(w, h, titleCol, dimCol, textCol); break;
                case IntroView.TrainingSuggest: DrawIntroTrainingSuggest(w, h, titleCol, dimCol, textCol); break;
                case IntroView.Credits: DrawIntroCredits(w, h, titleCol, dimCol, textCol); break;
                case IntroView.Help: DrawIntroHelp(w, h, titleCol, dimCol, textCol); break;
                case IntroView.Career: DrawCareerScreen(w, h, titleCol, dimCol, textCol); break;
                case IntroView.CreateGame: DrawCreateGame(w, h, titleCol, dimCol, textCol); break;
                case IntroView.Recordings: DrawRecordings(w, h, titleCol, dimCol, textCol); break;
                case IntroView.Challenge: DrawChallenges(w, h, titleCol, dimCol, textCol); break;
                case IntroView.Remodels: DrawRemodels(w, h, titleCol, dimCol, textCol); break;   // RP1
                case IntroView.QuickSkirmish: DrawQuickSkirmish(w, h, titleCol, dimCol, textCol); break;
            }
        }
        finally
        {
            _spriteBatch.End();
        }
        DrawHangarQuitConfirmation();
    }

    private void DrawIntroFindServer(float w, float h, Color titleCol, Color dimCol, Color textCol)
    {
        bool scanning;
        List<DiscoveredServer> list;
        lock (_introFoundLock)
        {
            scanning = _introScanRunning;
            // P757 — native FindGames post-processing on every display pass:
            // dedup + the max-player rule + sorted by game name
            // (introscreen.cpp:903-995).
            list = IntroFindServerList.FilterAndSort(_introFound);
        }

        // P946 — the password field's focus is visible (highlight + caret) and
        // the hint names it, so neither the list keys nor the typed text is a
        // surprise. Up/Down stay on the server list while it is open.
        // P970 — the selected game's advertised requirement is said plainly, the
        // edit line carries the character count, and the opt-in checkbox is shown.
        // VP3 — the cursor is the SERVER it was put on (HostPort), so a refreshed
        // or re-sorted list cannot slide another game under it; and the
        // requirement line's own row decides how much room the list has.
        bool passwordFocused = IntroScreenModel.FindServerFocus(_editingLanPassword) == IntroScreenModel.TextField.ServerPassword;
        DiscoveredServer? selected = _introFindWindow.Server(list);
        bool selectedRequiresPassword = selected?.PasswordRequired == true;
        // MA-042 — the ruleset warning (wrapped, growing up from h - 82 / h - 110)
        // and P970's refusal line (h - 132) draw ABOVE the password block, so the
        // rows take their room out of the window as well (the way VP1's detail
        // block takes its own room, Game1.OptionsMenu.cs).
        float blockTop = h - (selectedRequiresPassword ? IntroFindServerWindow.RequirementLineTop
                                                       : IntroFindServerWindow.PasswordLineTop);
        string? lackingTerms = _joinPasswordError.Length == 0 ? _termsStatus.Problem(selected?.Terms) : null;
        IReadOnlyList<string> termsSentence = lackingTerms is null or { Length: 0 }
            ? Array.Empty<string>() : Wrapped(lackingTerms, w - 100f);
        float bottomRoom = 0f;
        if (termsSentence.Count > 0)
            bottomRoom = MathF.Max(bottomRoom, blockTop - (h - (selectedRequiresPassword ? 110 : 82) - termsSentence.Count * _hudSmall.LineSpacing));
        if (_joinPasswordError.Length > 0)
            bottomRoom = MathF.Max(bottomRoom, blockTop - (h - 132));
        var window = _introFindWindow.Scroll(list, h, selectedRequiresPassword, MathF.Max(0f, bottomRoom));

        var rows = new List<ScreenRow>();
        var lines = new List<ScreenTextRun>();
        var plates = new List<ScreenPlate>();
        if (list.Count == 0)
        {
            string msg = scanning ? "Searching..." : "No servers found.";
            var sz = _hudSmall.MeasureString(msg);
            lines.Add(new(msg, new Vector2((w - sz.X) / 2f, h * 0.4f), 1f, ScreenInkRole.Warning,
                new Color(1f, 0.6f, 0.4f)));
        }
        else
        {
            // VP3 — only the rows that fit above the password block are drawn.
            // A list that fits is drawn by this same loop at the old geometry
            // (first row y 120, step 26, every row), so it looks as it did.
            float y = window.FirstY;
            for (int i = window.First; i < window.First + window.Count; i++)
            {
                var s = list[i];
                bool sel = i == window.Selected;
                // P970 — fit the row to the viewport (a long name + the password
                // marker used to run past the right edge, and a wrapped row would
                // collide with the next one).
                string text = Rendering.TeamPaneRenderer.Fit((sel ? "> " : "  ") + s.FormatRow(), _hudSmall, w - 100f);
                var band = new RectangleF(IntroFindServerWindow.Margin, y + IntroFindServerWindow.BandTop,
                    w - 2f * IntroFindServerWindow.Margin, IntroFindServerWindow.BandHeight);
                rows.Add(new(s.FormatRow(), text, new Vector2(50f, y), band, 1f, sel,
                    sel ? ScreenInkRole.Title : ScreenInkRole.Body, sel ? titleCol : textCol));
                if (sel)
                    plates.Add(new(band, ScreenPlateRole.Selection, HudInk.Of(new Color(0.08f, 0.35f, 0.33f, 0.55f))));
                y += window.RowStep;
            }
            if (window.Scrolls && (window.MoreAbove || window.MoreBelow))
                lines.Add(new(IntroFindServerWindow.Sign(window.MoreAbove, window.MoreBelow),
                    new Vector2(50f, window.SignY), 1f, ScreenInkRole.Dim, dimCol));
        }

        if (_introFindError.Length > 0)
            lines.Add(new(_introFindError, new Vector2(50f, 96f), 1f, ScreenInkRole.Warning,
                new Color(1f, 0.45f, 0.35f)));

        if (selectedRequiresPassword)
            lines.Add(new(Rendering.JoinPasswordPrompt.RequirementLine(true),
                new Vector2(50, h - IntroFindServerWindow.RequirementLineTop), 1f, ScreenInkRole.Warning, new Color(1f, 0.62f, 0.35f)));
        // MA-042 — said before joining, in the words the server would use.
        if (termsSentence.Count > 0)
        {
            float top = h - (selectedRequiresPassword ? 110 : 82) - termsSentence.Count * _hudSmall.LineSpacing;
            for (int i = 0; i < termsSentence.Count; i++)
                lines.Add(new(termsSentence[i], new Vector2(50, top + i * _hudSmall.LineSpacing), 1f, ScreenInkRole.Warning, new Color(1f, 0.62f, 0.35f)));
        }
        string rememberKey = selected is null ? "" : SavedGamePasswords.HostKey(selected.Address, selected.Port);
        lines.Add(new(Rendering.JoinPasswordPrompt.RememberLine(_rememberGamePassword, rememberKey.Length > 0 && SavedPasswords.Has(rememberKey)),
            new Vector2(50, h - 52), 1f, ScreenInkRole.Dim, dimCol));
        string passwordLabel = Rendering.JoinPasswordPrompt.EditLine(selectedRequiresPassword,
            passwordFocused ? "Password" : "TAB password", _lanJoinPassword.Length, passwordFocused);
        var pwSize = _hudSmall.MeasureString(passwordLabel);
        if (passwordFocused)
            plates.Add(new(new RectangleF(44, (h - 74) - 4, pwSize.X + 20, 24), ScreenPlateRole.Focus,
                HudInk.Of(new Color(0.10f, 0.42f, 0.39f, 0.65f))));
        lines.Add(new(passwordLabel, new Vector2(50, h - 74), 1f,
            passwordFocused ? ScreenInkRole.Title : ScreenInkRole.Dim,
            passwordFocused ? titleCol : dimCol));

        string hint = IntroScreenModel.FindServerHint(passwordFocused, selectedRequiresPassword);
        var fsz = _hudSmall.MeasureString(hint);
        float hintScale = Math.Min(1f, (w - 40f) / Math.Max(1f, fsz.X));
        lines.Add(new(hint, new Vector2((w - fsz.X * hintScale) / 2f, h - 26f), hintScale, ScreenInkRole.Dim, dimCol));
        if (_joinPasswordError.Length > 0)
            lines.Add(new(_joinPasswordError, new Vector2(50, h - 132), 1f, ScreenInkRole.Warning,
                new Color(1f, 0.45f, 0.35f)));

        DrawIntroSubView(BuildViewFrame("findserver", "Find Server",
            "LAN / Tailscale / VPN subnet / favorites / lobby  -  select to join",
            rows, lines, plates, titleCol, dimCol, textCol));
    }

    private void DrawIntroDirect(float w, float h, Color titleCol, Color dimCol, Color textCol)
    {
        // P946 — whichever field owns typed text is highlighted and carries the
        // caret; Tab moves typing between the address and the password.
        var focus = IntroScreenModel.DirectConnectFocus(_introEditingDirect, _editingLanPassword);
        bool addressFocused = focus == IntroScreenModel.TextField.DirectAddress;
        bool passwordFocused = focus == IntroScreenModel.TextField.ServerPassword;

        var lines = new List<ScreenTextRun>();
        var plates = new List<ScreenPlate>();

        var label = "Address: " + _directBuf.ToString() + (addressFocused ? "_" : "");
        var lsz = _hudSmall.MeasureString(label);
        if (addressFocused)
        {
            float boxW = MathF.Min(w - 40f, MathF.Max(340f, lsz.X + 28f));
            plates.Add(new(new RectangleF(w / 2f - boxW / 2f, h * 0.42f - 4, boxW, 24),
                ScreenPlateRole.Focus, HudInk.Of(new Color(0.10f, 0.42f, 0.39f, 0.65f))));
        }
        lines.Add(new(label, new Vector2((w - lsz.X) / 2f, h * 0.42f), 1f,
            addressFocused ? ScreenInkRole.Title : ScreenInkRole.Body,
            addressFocused ? titleCol : textCol));
        plates.Add(new(new RectangleF(w / 2f - 170, h * 0.42f + 14, 340, 2),
            addressFocused ? ScreenPlateRole.UnderlineActive : ScreenPlateRole.UnderlineIdle,
            addressFocused ? titleCol : HudInk.Of(new Color(0.25f, 0.5f, 0.5f, 0.8f))));

        // P970 — the counted edit line and the opt-in checkbox (Direct Connect
        // cannot know in advance that the target needs a password: the refusal
        // path is what tells it, and it returns here with the field focused).
        string passwordLabel = Rendering.JoinPasswordPrompt.EditLine(false,
            passwordFocused ? "Password" : "TAB password", _lanJoinPassword.Length, passwordFocused);
        var pwSize = _hudSmall.MeasureString(passwordLabel);
        if (passwordFocused)
            plates.Add(new(new RectangleF(44, h * 0.53f - 4, pwSize.X + 20, 24),
                ScreenPlateRole.Focus, HudInk.Of(new Color(0.10f, 0.42f, 0.39f, 0.65f))));
        lines.Add(new(passwordLabel, new Vector2(50, h * 0.53f), 1f,
            passwordFocused ? ScreenInkRole.Title : ScreenInkRole.Dim,
            passwordFocused ? titleCol : dimCol));

        string dcKey = IntroScreenModel.TryParseDirect(_directBuf.ToString(), 6073, out var dcHost, out var dcPort)
            ? SavedGamePasswords.HostKey(dcHost, dcPort) : "";
        lines.Add(new(Rendering.JoinPasswordPrompt.RememberLine(_rememberGamePassword, dcKey.Length > 0 && SavedPasswords.Has(dcKey)),
            new Vector2(50, h * 0.53f + 30f), 1f, ScreenInkRole.Dim, dimCol));
        if (_joinPasswordError.Length > 0)
            lines.Add(new(_joinPasswordError, new Vector2(50, h * 0.53f + 60f), 1f,
                ScreenInkRole.Warning, new Color(1f, 0.45f, 0.35f)));

        string hint = IntroScreenModel.DirectConnectHint(passwordFocused);
        var fsz = _hudSmall.MeasureString(hint);
        float hintScale = Math.Min(1f, (w - 40f) / Math.Max(1f, fsz.X));
        lines.Add(new(hint, new Vector2((w - fsz.X * hintScale) / 2f, h - 26f), hintScale,
            ScreenInkRole.Dim, dimCol));

        DrawIntroSubView(BuildViewFrame("directconnect", "Direct Connect",
            "Type an address[:port]  -  a hostname, IPv4/IPv6, or a MagicDNS name",
            new List<ScreenRow>(), lines, plates, titleCol, dimCol, textCol));
    }

    private void DrawIntroSkirmishSetup(float w, float h, Color titleCol, Color dimCol, Color textCol)
    {
        var entries = _skirmishScreen.Rows;
        var layout = IntroLayout.Compute(w, h, entries.Length);
        var rows = new List<ScreenRow>();
        for (int i = 0; i < entries.Length; i++)
            rows.Add(CenteredListRow(w, entries[i], i == _skirmishScreen.Selected, layout, i, 1f,
                titleCol, textCol));

        string message = _skirmishStart is not null ? "Starting local game... ESC cancels" : _skirmishError;
        if (message.Length == 0) message = _skirmishScreen.Options.Warning;
        if (message.Length == 0) message = _skirmishScreen.Options.Commander == Allegiance.SinglePlayer.SkirmishCommander.You
            ? "You command your side. I: invest. F3: command view. Right-click: orders."
            : _skirmishScreen.Options.StartAsSpectator ? "You watch the battle. Ctrl+1 or Ctrl+2 joins a side. AI commanders manage both teams."
            : "You fly your race on a side drawn for each match. AI commanders manage both teams.";
        // P1191 — a refused pack takes a sentence or two. Every other message fits one line and stands where it did.
        // On a short window it shrinks until it fits between the last row and the footer.
        var wrapped = Wrapped(message, w - 48f);
        float size = 1f, messageY = layout.PilotY;
        if (wrapped.Count > 1)
        {
            float top = layout.Rows[^1].Y + 4f + _hudSmall.LineSpacing;   // a row's words are taller than its box here
            while (size > 0.6f && top + wrapped.Count * _hudSmall.LineSpacing * size > layout.FooterY)
                wrapped = Wrapped(message, (w - 48f) / (size -= 0.05f));
            messageY = Math.Max(top, Math.Min(layout.PilotY, layout.FooterY - 4f - wrapped.Count * _hudSmall.LineSpacing * size));
        }
        var lines = new List<ScreenTextRun>
        {
            new("UP/DOWN select   LEFT/RIGHT change   ENTER choose   ESC back",
                new Vector2(24, layout.FooterY), 1f, ScreenInkRole.Dim, dimCol),
        };
        for (int i = 0; i < wrapped.Count; i++)
            lines.Insert(i, new(wrapped[i], new Vector2(24, messageY + i * _hudSmall.LineSpacing * size), size, ScreenInkRole.Warning, Color.Orange));
        DrawIntroSubView(BuildViewFrame("skirmish", "Single Player", "Skirmish",
            rows, lines, new List<ScreenPlate>(), titleCol, dimCol, textCol));
    }

    // ── TR-2 — the Single Player chooser (Training | Skirmish) ─────────────
    // ── TR-2 — the training screen (native training mission list) ──────────
    private void DrawIntroTraining(float w, float h, Color titleCol, Color dimCol, Color textCol)
    {
        var entries = _trainingScreen.Rows();
        var layout = IntroLayout.Compute(w, h, entries.Length);
        var rows = new List<ScreenRow>();
        for (int i = 0; i < entries.Length; i++)
            rows.Add(CenteredListRow(w, entries[i], i == _trainingScreen.Index, layout, i, 1f,
                titleCol, textCol));
        // Show the selected mission's description (native missionInfoImage art; port text).
        string desc = _trainingScreen.Selected.Description;
        var dsz = _hudSmall.MeasureString(desc);
        const string hint = "UP/DOWN select   ENTER start   ESC back";
        var fsz = _hudSmall.MeasureString(hint);
        var lines = new List<ScreenTextRun>
        {
            new(desc, new Vector2((w - dsz.X) / 2f, layout.PilotY), 1f,
                _trainingScreen.CanStart ? ScreenInkRole.Warning : ScreenInkRole.Dim,
                _trainingScreen.CanStart ? Color.Orange : dimCol),
            new(hint, new Vector2((w - fsz.X) / 2f, layout.FooterY), 1f, ScreenInkRole.Dim, dimCol),
        };
        DrawIntroSubView(BuildViewFrame("training", "Training", "Choose a mission",
            rows, lines, new List<ScreenPlate>(), titleCol, dimCol, textCol));
    }

    // ── P785 — the training slideshow (native Slideshow/TrainingSlideshow/PostTrainingSlideshow).
    // P943 — native fills the screen with each slide's full-screen image expression; the port
    // draws that parsed expression at the native 800×600 layout (DrawSlideArt). A slide whose
    // art is absent falls back to its native narration caption, and an empty caption to the
    // slideshow title, so no slide is ever blank.
    private void DrawIntroSlideshow(float w, float h, Color titleCol, Color dimCol, Color textCol)
    {
        if (_trainingSlideshow is { } slideshow && slideshow.Current is { } s)
        {
            bool drewArt = s.Art is not null && DrawSlideArt(s.Art, w, h);
            if (!drewArt)
                DrawSlideCaption(s.Caption.Length > 0 ? s.Caption : slideshow.Title, w, h, titleCol);
        }
        var hint = $"{_trainingSlideshow?.Title}   {( (_trainingSlideshow?.Index ?? 0) + 1)}/{_trainingSlideshow?.Count ?? 0}   any key: next";
        var hsz = _hudSmall.MeasureString(hint);
        var lines = new List<ScreenTextRun>
        {
            new(hint, new Vector2((w - hsz.X) / 2f, h * 0.92f), 1f, ScreenInkRole.Dim, dimCol),
        };
        DrawIntroSubView(BuildViewFrame("slideshow", "", "", new List<ScreenRow>(), lines,
            new List<ScreenPlate>(), titleCol, dimCol, textCol));
    }

    // ── P808c — the career screens (character info + leaderboard) ─────────
    private void DrawCareerScreen(float w, float h, Color titleCol, Color dimCol, Color textCol)
    {
        // P1042b — the career/squads/events screen goes through the screen-chrome
        // boundary: Classic/Modern forward the untouched P808c composition, Jet re-inks
        // it and frames the tabs/panel. No model, cursor or command is in the frame.
        ActiveScreen.DrawCareer(new CareerScreenFrame(PageViewport,
            _characterInfo, _leaderboard, _squads, _events,
            _careerMode == CareerMode.Leaderboard, _careerMode == CareerMode.Squads,
            _careerMode == CareerMode.Events, _careerCursor, _careerEditingDesc,
            _careerDescBuf.ToString(), _careerStatus, _careerViewAccount, _hudSettings.Style,
            new ScreenInks(titleCol, textCol, dimCol, Color.Orange)));
    }

    /// <summary>Greedy word wrap to the pixel width (the intro slideshow's caption
    /// stand-in; native wraps via StringImage(JustifyLeft, 500, …), tm_1_introduction.mdl).</summary>
    private List<string> WrapText(string text, float maxWidth)
    {
        var lines = new List<string>();
        foreach (var paragraph in text.Split('\n'))
        {
            var words = paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var current = "";
            foreach (var word in words)
            {
                var candidate = current.Length == 0 ? word : current + " " + word;
                if (_hudSmall.MeasureString(candidate).X > maxWidth && current.Length > 0)
                {
                    lines.Add(current);
                    current = word;
                }
                else current = candidate;
            }
            if (current.Length > 0 || words.Length == 0) lines.Add(current);
        }
        return lines;
    }

    // ── TR-2 — the one-shot first-run training suggestion dialog ───────────
    private void DrawIntroTrainingSuggest(float w, float h, Color titleCol, Color dimCol, Color textCol)
    {
        string[] entries =
        {
            "ALLEGIANCE is a team-based massively-multiplayer space combat game,",
            "in which your goal is to conquer the universe.",
            "",
            "Training is strongly recommended before going online, and will take",
            "approximately 30 minutes. Press ENTER to begin training now.",
            "",
            ( _trainingSuggestDontAsk ? "[x]" : "[ ]" ) + " Don't ask me again",
        };
        var lines = new List<ScreenTextRun>();
        float y = h * 0.36f;
        foreach (var ln in entries)
        {
            var sz = _hudSmall.MeasureString(ln);
            bool ask = ln.Contains("Don't ask");
            lines.Add(new(ln, new Vector2((w - sz.X) / 2f, y), 1f,
                ask ? ( _trainingSuggestDontAsk ? ScreenInkRole.Title : ScreenInkRole.Dim ) : ScreenInkRole.Body,
                ask ? ( _trainingSuggestDontAsk ? titleCol : dimCol ) : textCol));
            y += 30f;
        }
        const string hint = "ENTER begin training   TAB don't-ask-again   ESC dismiss";
        var fsz = _hudSmall.MeasureString(hint);
        lines.Add(new(hint, new Vector2((w - fsz.X) / 2f, h - 40f), 1f, ScreenInkRole.Dim, dimCol));
        DrawIntroSubView(BuildViewFrame("trainingsuggest", "Welcome to Allegiance",
            "Training is strongly recommended before going online.",
            new List<ScreenRow>(), lines, new List<ScreenPlate>(), titleCol, dimCol, textCol));
    }

    private void DrawIntroCredits(float w, float h, Color titleCol, Color dimCol, Color textCol)
    {
        // P757 — native CreditsPopup scrolls its content over time (the
        // creditsTime number drives the pane's animation, introscreen.cpp:643-653).
        _introCreditsScroll += 0.35f;   // px/frame at 60 fps ≈ 21 px/s — a slow roll
        string[] entries =
        {
            "Original game: Microsoft Research / Allegiance team.",
            "Community: FreeAllegiance.",
            "This port: AllegianceCore (P-series).",
            "",
            "Main menu picture: rendered for this project with a remodelled ship.",
            "Sky: NGC 6357 / Pismis 24, NASA, ESA and Jesus Maiz Apellaniz",
            "(Instituto de Astrofisica de Andalucia, Spain).",
            "Acknowledgement: Davide De Martin (ESA/Hubble), CC BY 4.0, modified,",
            "https://esahubble.org/images/heic0619a/",
            "",
            "Press ESC to return to the main menu.",
        };
        var lines = new List<ScreenTextRun>();
        float y = h * 0.4f - (_introCreditsScroll % (entries.Length * 30f + h * 0.3f));
        foreach (var ln in entries)
        {
            if (y > h * 0.24f && y < h * 0.9f)
            {
                var sz = _hudSmall.MeasureString(ln);
                lines.Add(new(ln, new Vector2((w - sz.X) / 2f, y), 1f, ScreenInkRole.Body, textCol));
            }
            y += 30f;
        }
        DrawIntroSubView(BuildViewFrame("credits", "Credits", "Allegiance  -  a 20-year labour of love",
            new List<ScreenRow>(), lines, new List<ScreenPlate>(), titleCol, dimCol, textCol));
    }

    /// <summary>P757 — the intro's Help view: the manual's topic bar + the
    /// current page, with the native navigation (topic Up/Down, Back history,
    /// page scroll — effect/help.cpp:225-296).</summary>
    private void DrawIntroHelp(float w, float h, Color titleCol, Color dimCol, Color textCol)
    {
        var lines = new List<ScreenTextRun>();
        // Topic bar (native nav pane).
        float navWidth = Rendering.HelpManualModel.Topics.Sum(t => _hudSmall.MeasureString(t.Title).X + 34f);
        float navScale = MathF.Min(1f, (w - 80f) / navWidth);
        float tx = 40f;
        foreach (var t in Rendering.HelpManualModel.Topics)
        {
            bool cur = t.Id == _helpManual.CurrentTopic;
            var label = (cur ? "[" : " ") + t.Title + (cur ? "]" : " ");
            lines.Add(new(label, new Vector2(tx, 112f), navScale,
                cur ? ScreenInkRole.Title : ScreenInkRole.Dim, cur ? titleCol : dimCol));
            tx += (_hudSmall.MeasureString(t.Title).X + 34f) * navScale;
        }

        // Current page (native main page + scroll).
        var topic = _helpManual.Current;
        float y = 160f;
        int skip = _helpManual.Scroll;
        for (int i = 0; i < topic.Lines.Count; i++)
        {
            if (i < skip) continue;
            if (y > h - 60f) break;
            lines.Add(new(topic.Lines[i], new Vector2(60f, y), 1f, ScreenInkRole.Body, textCol));
            y += 26f;
        }
        if (_helpManual.HistoryDepth > 1)
            lines.Add(new("BACKSPACE: back", new Vector2(60f, h - 46f), 1f, ScreenInkRole.Dim, dimCol));
        DrawIntroSubView(BuildViewFrame("help", "Help",
            "The manual - UP/DOWN topics   BACKSPACE back   PGUP/PGDN scroll   ESC close",
            new List<ScreenRow>(), lines, new List<ScreenPlate>(), titleCol, dimCol, textCol));
    }

    // Guards the shared lobby list (_servers) between the main thread
    // (ConsumeLobbyResultIntoIntro) and the background Find Server scan thread
    // (MergeIntroLobby).
    private readonly object _introLobbyLock = new();
}
