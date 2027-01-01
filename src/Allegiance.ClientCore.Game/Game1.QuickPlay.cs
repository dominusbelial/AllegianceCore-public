using System.Net.Http.Json;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Jet;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core.Wire;
using Allegiance.SinglePlayer;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using XnaKeys = Microsoft.Xna.Framework.Input.Keys;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// MA007 — quick play on the desktop: the entry beside the main menu, its progress screen
/// and the hand-over to flight or to the hangar. The whole attempt runs as an intro
/// sub-view, which owns every key (<see cref="HandleIntroScreenInput"/>), so the normal
/// side-select, ready and docked screens never see a half-finished one.
/// <para>Fields are null-safe: headless tests build Game1 without field initialisers.</para>
/// </summary>
public sealed partial class Game1
{
    private QuickPlayRun? _quickPlay;
    private bool _quickPlayFocused;
    /// <summary>The player came through a quick play link and the menu has not acted on it yet.</summary>
    private bool _quickPlayFromLink;
    private string? _quickPlayServer, _quickPlayRoute;
    private int _quickPlayRow;
    private QuickPlayScreenModel.Command[]? _quickPlayRows;
    /// <summary>The command chosen while the last connection was still closing.</summary>
    private QuickPlayScreenModel.Command? _quickPlayPending;
    private string? _quickPlayNotice;
    private bool _quickPlayMouseDown;
    private Point _quickPlayMouseAt;
    /// <summary>Scripted pointer for headless tests and captures; null = the real one.</summary>
    private MouseState? _quickPlayMouse = null;
    private float _quickPlayMessageHeight;
    /// <summary>The window as last drawn: a click lands on what the player saw. Zero (nothing
    /// drawn yet) means no pointer.</summary>
    private (float W, float H) _quickPlayWindow;
    /// <summary>A match started by quick play or by First Flight is not the player's own skirmish choice.</summary>
    private bool _skirmishNotRemembered;

    // The Quest/Android heads have their own menus (out of scope here).
    private bool QuickPlayOffered => !_offlinePanel && _connectStore is null;

    // ── the main-menu entry ────────────────────────────────────────────────
    /// <summary>RIGHT steps onto the button, LEFT/UP/DOWN step back, ENTER or a click
    /// starts. True when this frame belonged to the button.</summary>
    private bool UpdateQuickPlayEntry(KeyboardState ks, bool up, bool down, bool enter)
    {
        if (!QuickPlayOffered) return false;
        if (_quickPlayFromLink) { _quickPlayFromLink = false; StartQuickPlay(); return true; }
        var (w, h) = _quickPlayWindow;
        var button = w > 0 ? QuickPlayScreenModel.Entry(w, h, IntroEntries) : null;
        if (w > 0 && button is null) { _quickPlayFocused = false; return false; }   // no room beside the column
        var (at, moved, click) = ReadQuickPlayPointer();
        bool over = button is { } rect && Inside(rect, at);
        if (click && over) { StartQuickPlay(); return true; }
        if (moved && over) _quickPlayFocused = true;
        if (ks.IsKeyDown(XnaKeys.Right) && !_iRight) _quickPlayFocused = true;
        else if (ks.IsKeyDown(XnaKeys.Left) && !_iLeft || up && !_iUp || down && !_iDown)
        {
            bool was = _quickPlayFocused;
            _quickPlayFocused = false;
            if (was) return true;   // the first step only returns to the column
        }
        if (!_quickPlayFocused) return false;
        if (enter && !_iEnter) StartQuickPlay();
        return true;
    }

    /// <summary>The desktop's addition to the shared main-menu frame.</summary>
    partial void DecorateIntroMain(ref IntroMainFrame frame)
    {
        _quickPlayWindow = (frame.Width, frame.Height);
        frame = frame with { Arrows = IntroScreenModel.QuickSkirmishArrows(frame.Width, frame.Height, IntroEntries) };
        if (OnQuickSkirmishRow && !_quickPlayFocused)
        {
            string size = frame.Hint + "   LEFT/RIGHT size";
            frame = frame with { Hint = size, HintScale = Math.Min(1f, (frame.Width - 40f) / Math.Max(1f, _hudSmall.MeasureString(size).X)) };
        }
        if (!QuickPlayOffered
            || QuickPlayScreenModel.Entry(frame.Width, frame.Height, IntroEntries) is not { } rect) return;
        string hint = OnQuickSkirmishRow && !_quickPlayFocused ? frame.Hint : frame.Hint + "   RIGHT quick play";
        frame = frame with
        {
            QuickPlay = new IntroSideButton(QuickPlayScreenModel.EntryLabel, rect, _quickPlayFocused),
            Selected = _quickPlayFocused ? -1 : frame.Selected,
            Hint = hint,
            HintScale = Math.Min(1f, (frame.Width - 40f) / Math.Max(1f, _hudSmall.MeasureString(hint).X)),
        };
        AddRemodelOffer(ref frame);   // RP1
    }

    // ── one attempt ────────────────────────────────────────────────────────
    private void StartQuickPlay()
    {
        if (WaitForFlightContent(StartQuickPlay)) return;
        // The attempt owns the window: no pane may stay open over it.
        _helpVisible = _creditsVisible = _keyBindVisible = false;
        _quickPlayNotice = null;
        _quickPlayPending = null;
        _quickPlayRow = 0;
        _quickPlayRows = QuickPlayScreenModel.Progress;
        if (_pilotBuf is { Length: > 0 }) _playerName = _pilotBuf.ToString();
        if (!HostPlatform.HasSockets) _playerName = QuickPlayChoice.VisitorName(_playerName);
        var prefs = IntroPreferences.Load();
        prefs.Pilot = _playerName;
        prefs.Save();
        StopIntroScan();
        _introView = IntroView.QuickPlay;
        _quickPlay = new QuickPlayRun(new QuickPlayHost(this)) { FighterFirst = _watchBattle };   // who comes to watch sees a fighter
        Console.WriteLine($"[quickplay] started as '{_playerName}'");
    }

    private void UpdateQuickPlay(KeyboardState ks)
    {
        bool up = ks.IsKeyDown(XnaKeys.Up), down = ks.IsKeyDown(XnaKeys.Down);
        bool enter = ks.IsKeyDown(XnaKeys.Enter), esc = ks.IsKeyDown(XnaKeys.Escape);
        var run = _quickPlay!;
        // Escape is read before the run advances, so it wins over an answer in the same frame.
        bool escape = esc && !_iEsc;
        if (escape && run.State == QuickPlayRun.Outcome.Running) run.Cancel();
        run.Update();

        var rows = run.State == QuickPlayRun.Outcome.Failed ? QuickPlayScreenModel.Failure : QuickPlayScreenModel.Progress;
        if (!ReferenceEquals(rows, _quickPlayRows)) { _quickPlayRows = rows; _quickPlayRow = 0; }
        if (up && !_iUp) _quickPlayRow = (_quickPlayRow + rows.Length - 1) % rows.Length;
        if (down && !_iDown) _quickPlayRow = (_quickPlayRow + 1) % rows.Length;
        var (at, moved, click) = ReadQuickPlayPointer();
        var (w, h) = _quickPlayWindow;
        int hover = w <= 0 ? -1 : IntroScreenModel.HitRow(QuickPlayScreenModel.Rows(w, h, rows.Length, _quickPlayMessageHeight), at.X, at.Y);
        if (hover >= 0 && (moved || click)) _quickPlayRow = hover;
        bool activate = enter && !_iEnter || click && hover >= 0;
        // Leave every intro latch as the other views do.
        _iUp = up; _iDown = down; _iEnter = enter; _iEsc = esc; _iTab = ks.IsKeyDown(XnaKeys.Tab);
        _iLeft = ks.IsKeyDown(XnaKeys.Left); _iRight = ks.IsKeyDown(XnaKeys.Right);

        switch (run.State)
        {
            case QuickPlayRun.Outcome.Running:
                if (activate) run.Cancel();
                break;
            case QuickPlayRun.Outcome.Cancelled: LeaveQuickPlay(); break;
            case QuickPlayRun.Outcome.NeedsSignIn:
                _identityScreen.Status = run.Reason!;
                LeaveQuickPlay();
                break;
            case QuickPlayRun.Outcome.Failed:
                if (escape) _quickPlayPending = QuickPlayScreenModel.Command.Cancel;
                else if (activate) _quickPlayPending = rows[_quickPlayRow];
                if (_quickPlayPending is { } command && run.Settled) FollowQuickPlayFailure(command);
                break;
            case QuickPlayRun.Outcome.Flight: EnterGameFromQuickPlay(ks); break;
            case QuickPlayRun.Outcome.Hangar:
                _quickPlayNotice = QuickPlayText.HangarNotice(run.Reason);
                EnterGameFromQuickPlay(ks);
                break;
        }
    }

    private void LeaveQuickPlay()
    {
        _quickPlay = null;
        _quickPlayPending = null;
        _introView = IntroView.Main;
        _quickPlayFocused = true;   // back where the player was
    }

    private void FollowQuickPlayFailure(QuickPlayScreenModel.Command command)
    {
        LeaveQuickPlay();
        switch (command)
        {
            case QuickPlayScreenModel.Command.TryAgain: StartQuickPlay(); break;
            case QuickPlayScreenModel.Command.ServerList:
                if (string.IsNullOrEmpty(_lobbyUrl)) _lobbyUrl = ServerListing.LobbyUrlDefault;   // as Play Online does
                _lobbyError = null;
                _enterWasDown = true;   // the ENTER that chose this row must not join the first server
                _state = ClientState.Lobby;
                break;
            case QuickPlayScreenModel.Command.PlayBots:
                // The setup screen shows "Starting local game... ESC cancels" and any error.
                _introView = IntroView.SkirmishSetup;
                _skirmishError = "";
                _skirmishNotRemembered = true;
                BeginSkirmish(new SkirmishOptions { Difficulty = SkirmishDifficulty.Easy, Start = SkirmishStart.Scout }.OnDrawnSide(), _playerName);
                break;
        }
    }

    /// <summary>Hand the live session to the normal screens: straight into flight, or into
    /// the hangar (through the ready screen while the match has not started).</summary>
    private void EnterGameFromQuickPlay(KeyboardState ks)
    {
        bool started;
        lock (_session.Gate) started = QuickPlaySteps.MissionStarted(_session);
        _quickPlay = null;
        _quickPlayFocused = false;
        // As UpdateConnecting does: a later join must not cancel this connection's token.
        _connectOperation = null;
        _connectCancellation?.Dispose();
        _connectCancellation = null;
        _introView = IntroView.Main;
        _sideSelectIndex = 0;
        _sideSelectFromGameOver = false;
        _dockedActive = false;   // the hangar opens fresh, from the server's present state
        _shopModel = null;
        _launchSent = false;
        if (_benchmark is null) ObserveBenchmarkSharingSession();
        _state = started ? ClientState.Flying : ClientState.ReadyCheck;
        if (started) EnterFlightScreen(ks);
        Console.WriteLine($"[quickplay] -> {(_quickPlayNotice is null ? "flight" : "hangar")}");
    }

    // ── the hangar notice ──────────────────────────────────────────────────
    /// <summary>The reason stays up on the ready screen and in the hangar until the player
    /// launches or leaves.</summary>
    private void UpdateQuickPlayNotice()
    {
        if (_quickPlayNotice is null) return;
        bool airborne;
        lock (_session.Gate) airborne = QuickPlaySteps.Airborne(_session);
        if (airborne || _state is not (ClientState.Flying or ClientState.ReadyCheck)) _quickPlayNotice = null;
    }

    private void DrawQuickPlayNotice()
    {
        _quickPlayNoticeBox = Rectangle.Empty;
        if ((_quickPlayNotice ?? _reconnectToast ?? ScoutStartLine ?? RemodelWaitLine()) is not { } text || _state is not (ClientState.Flying or ClientState.ReadyCheck)) return;
        // In flight it is one of the HUD's lines, which have a size of their own.
        if (_state == ClientState.ReadyCheck) BeginPagesBelowBar();
        using var page = MenuZoom.Use(_state == ClientState.ReadyCheck ? PageZoom : 1f);
        var vp = _state == ClientState.ReadyCheck ? PageViewport : GraphicsDevice.Viewport;
        var lines = WrapText(text, vp.Width - 72f);
        float y = _belowBar ? 36f : MathF.Max(36f, _pageTop + 6f);   // CH1
        _spriteBatch.BeginPage(SpriteSortMode.Deferred, BlendState.AlphaBlend);
        _quickPlayNoticeBox = new Rectangle(16, (int)y - 6, vp.Width - 32, lines.Count * 22 + 12);
        _spriteBatch.Draw(_whitePixel, _quickPlayNoticeBox, HudInk.Of(new Color(12, 30, 40, 235)));
        foreach (string line in lines)
        {
            string safe = FontText.Safe(_hudSmall, line);
            _spriteBatch.Text(_hudSmall, safe, new Vector2((vp.Width - _hudSmall.MeasureString(safe).X) / 2f, y), Color.Orange);
            y += 22f;
        }
        _spriteBatch.End();
        EndPagesBelowBar();
    }

    // ── drawing (every screen skin, through the shared sub-view frame) ─────
    private void DrawIntroQuickPlay(float w, float h, Color titleCol, Color dimCol, Color textCol)
    {
        if (_quickPlay is not { } run) return;
        _quickPlayWindow = (w, h);
        bool failed = run.State == QuickPlayRun.Outcome.Failed;
        var lines = new List<ScreenTextRun>();
        float y = QuickPlayScreenModel.MessageY(h);
        void Centred(string text, float at, ScreenInkRole role, Color ink)
        {
            text = FontText.Safe(_hudSmall, text);
            var size = _hudSmall.MeasureString(text);
            float scale = Math.Min(1f, (w - 40f) / Math.Max(1f, size.X));
            lines.Add(new(text, new Vector2((w - size.X * scale) / 2f, at), scale, role, ink));
        }
        foreach (string line in WrapText(failed ? run.Reason ?? "" : run.StepText, w - 80f))
        {
            Centred(line, y, failed ? ScreenInkRole.Warning : ScreenInkRole.Body, failed ? Color.Orange : textCol);
            y += 24f;
        }
        _quickPlayMessageHeight = y - QuickPlayScreenModel.MessageY(h);

        var commands = failed ? QuickPlayScreenModel.Failure : QuickPlayScreenModel.Progress;
        var rects = QuickPlayScreenModel.Rows(w, h, commands.Length, _quickPlayMessageHeight);
        var rows = new List<ScreenRow>();
        var plates = new List<ScreenPlate>();
        for (int i = 0; i < commands.Length; i++)
        {
            string label = QuickPlayScreenModel.Label(commands[i]);
            bool selected = i == Math.Min(_quickPlayRow, commands.Length - 1);
            var band = new RectangleF(rects[i].X, rects[i].Y, rects[i].Width, rects[i].Height);
            var size = _hudSmall.MeasureString(label);
            rows.Add(new(label, label, new Vector2((w - size.X) / 2f, band.Y + (band.Height - size.Y) / 2f), band, 1f, selected,
                selected ? ScreenInkRole.Title : ScreenInkRole.Body, selected ? titleCol : textCol));
            if (selected) plates.Add(new(band, ScreenPlateRole.Selection, HudInk.Of(new Color(0.08f, 0.35f, 0.33f, 0.55f))));
        }
        Centred(failed ? _quickPlayPending is null ? "UP/DOWN choose   ENTER select   ESC main menu" : "Leaving the server..."
            : "ESC cancel", h - 40f, ScreenInkRole.Dim, dimCol);
        string subtitle = failed ? "Quick play did not get you into a match"
            : $"Step {run.StepNumber} of {QuickPlayRun.Steps}";
        DrawIntroSubView(BuildViewFrame("quickplay", "Quick Play", subtitle, rows, lines, plates, titleCol, dimCol, textCol));
    }

    // ── pointer ────────────────────────────────────────────────────────────
    private (Point At, bool Moved, bool Click) ReadQuickPlayPointer()
    {
        if (_quickPlayWindow.W <= 0) return (Point.Zero, false, false);
        var mouse = PageMouse(_quickPlayMouse ?? PointerMouse);
        bool down = mouse.LeftButton == ButtonState.Pressed;
        var at = new Point(mouse.X, mouse.Y);
        bool moved = at != _quickPlayMouseAt, click = down && !_quickPlayMouseDown;
        _quickPlayMouseDown = down;
        _quickPlayMouseAt = at;
        return (at, moved, click);
    }

    private static bool Inside(IntroRect r, Point p) => p.X >= r.X && p.X < r.Right && p.Y >= r.Y && p.Y < r.Bottom;

    // ── what the run needs from this client ────────────────────────────────
    private sealed class QuickPlayHost(Game1 game) : IQuickPlayHost
    {
        public long NowMilliseconds => Environment.TickCount64;
        public string? InstalledVersion => InstalledClientVersion;
        public bool SignedIn => game._identityScreen.Account is not null;
        public ConnectionSession Session => game._session;

        /// <summary>The last Find Server scan's answer time, when that scan saw this server.</summary>
        public int? DelayMilliseconds(ServerListing server)
        {
            lock (game._introFoundLock)
                foreach (var found in game._introFound)
                    if (found.Port == server.Port && found.PingMs > 0
                        && string.Equals(found.Address, server.Address, StringComparison.OrdinalIgnoreCase)) return (int)found.PingMs;
            return null;
        }

        public bool LacksContent(ServerListing server) => _termsStatus.Problem(server.Terms) is not null;

        public async Task<IReadOnlyList<ServerListing>> FetchServersAsync(CancellationToken cancellation)
        {
            var servers = await game._http.GetFromJsonAsync<List<ServerListing>>("/api/servers", ServerListing.JsonOptions, cancellation)
                .ConfigureAwait(false) ?? throw new System.Text.Json.JsonException("Expected a server list.");
            _termsStatus.Refresh();
            await _termsStatus.PrepareAsync(ServerListing.ExpandMissions(servers).Select(s => s.Terms).OfType<Allegiance.Core.Wire.GameTerms>()
                .Take(32), cancellation).ConfigureAwait(false);
            return QuickPlayChoice.Only(servers, game._quickPlayServer, game._quickPlayRoute);
        }

        public Task<DelPositionReq?> Join(ServerListing server)
        {
            // A quick-play game is open: never offer it a password typed for another one.
            game._lanJoinPassword.Clear();
            game._returnToIntroOnFailure = true;
            game.BeginConnect(server.Address, (ushort)server.Port, server.MissionCookie, listingTarget: server);
            // This run owns the connection, not the Connecting / Connect Failed screens.
            game._state = ClientState.Intro;
            return game._connectOperation
                ?? Task.FromException<DelPositionReq?>(new InvalidOperationException(game._connectFailureReason ?? "the join did not start"));
        }

        public ShopModel? DockedShop() => game.DockedShopNow();

        public Task LeaveAsync()
        {
            var session = game._session;
            var join = game._connectOperation;
            var cancellation = game._connectCancellation;
            game._connectOperation = null;
            game._connectCancellation = null;
            game._sessionRecording = false;   // nothing was played; the next match starts its own record
            game._session = NewSession();
            game.WireSession(game._session);
            return Task.Run(async () =>
            {
                try
                {
                    // LOGOFF first: it frees the seat at once, where a bare disconnect may
                    // hold it for a reconnect (FedSrv/FedSrv.CPP:5787-5802).
                    await session.LeaveAsync().ConfigureAwait(false);
                    cancellation?.Cancel();
                    if (join is not null)
                        try { await join.ConfigureAwait(false); }
                        catch (Exception) { /* the run already reported or cancelled it */ }
                }
                finally
                {
                    session.Dispose();
                    cancellation?.Dispose();
                }
            });
        }
    }
}
