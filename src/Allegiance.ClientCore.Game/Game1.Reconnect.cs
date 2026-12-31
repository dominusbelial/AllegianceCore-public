using Allegiance.ClientCore.MonoGame.Rendering.Screens;
using Allegiance.ClientCore.State;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>MA-018 — a lost connection on the desktop: the frozen picture, the panel over it, and what its buttons do.
/// The session decides (<c>ConnectionSession.Reconnect.cs</c>), the words are shared (<see cref="ReconnectNotice"/>).</summary>
public partial class Game1
{
    private const double ReconnectToastSeconds = 4, ReconnectLoadSeconds = 5;

    private int _reconnectSeen;                 // the session's round this screen has dealt with
    private ReconnectNotice? _reconnectNotice;  // the panel; while it is up no input reaches the game
    private double? _reconnectLoading;          // back in the ship: seconds waited for its first position
    private int _reconnectSelected;
    private bool _reconnectConfirmDown = true, _reconnectBackDown = true, _reconnectMoveDown = true, _reconnectMouseDown = true;
    private int _reconnectPressedOn = -1;
    private KeyboardState _reconnectHeldKeys;   // pressed while the panel was up: ignored until let go
    private string? _reconnectToast;
    private double _reconnectToastLeft;
    private Texture2D? _reconnectPicture;
    private bool _reconnectPictureWanted;

    private bool ReconnectBlocksInput => _reconnectNotice is not null;

    /// <summary>MA-018B — an online join reconnects if, and for as long as, the server's logon answer offers it
    /// (<c>ConnectionSession.OfferedReconnectSeconds</c>). The variable is a test's own number and wins.</summary>
    private void ArmReconnect(bool training)
    {
        CloseReconnect();
        _reconnectSeen = _session.ReconnectRound;
        // These run on this machine and never reconnect.
        if (training || _trainingSession is not null || _embeddedHost is not null || _skirmish is not null || _benchmark is not null)
        { _session.DisableAutoReconnect(); return; }
        if (ReconnectGraceSecondsFromEnvironment() is not { } seconds) { _session.ReconnectWhenOffered(); return; }
        _session.EnableAutoReconnect(seconds);
        _session.ReconnectForPlayer = true;
        Console.WriteLine($"[monogame] reconnect armed: {seconds:0.##} s (needs reconnect.enabled on the server)");
    }

    /// <summary>True: the panel is up and this frame belongs to it.</summary>
    private bool UpdateReconnect(double seconds)
    {
        if (_reconnectToast is not null && (_reconnectToastLeft -= seconds) <= 0) _reconnectToast = null;
        int round = _session.ReconnectRound;
        if (round != _reconnectSeen)
        {
            _reconnectSeen = round;
            // Quick play and the join screens report a loss themselves.
            if (_state is not (ClientState.Flying or ClientState.ReadyCheck or ClientState.SideSelect) || _quickPlay is not null) return false;
            OpenReconnect();
        }
        if (_reconnectNotice is null) return false;

        // Every frame the panel is up, also while the world loads and on the frame that closes it.
        var keys = _reconnectHeldKeys = ReadProofKeyboard();
        bool wasWaiting = _session.ReconnectPending;
        if (wasWaiting) _reconnectNotice = ReconnectNotice.Waiting(_session.ReconnectSecondsLeft);
        else if (_reconnectNotice.Title == ReconnectNotice.WaitingTitle && !FinishReconnect(seconds)) return ReconnectBlocksInput;

        _sound?.UpdateAudioFrame((float)seconds);
        UpdateReconnectInput(keys, Mouse.GetState());
        return ReconnectBlocksInput;
    }

    private void OpenReconnect()
    {
        _reconnectNotice = ReconnectNotice.Waiting(_session.ReconnectSecondsLeft);
        _reconnectSelected = 0;
        _reconnectLoading = null;
        _reconnectToast = null;
        _reconnectPictureWanted = true;
        _reconnectConfirmDown = _reconnectBackDown = _reconnectMoveDown = _reconnectMouseDown = true;
        _voiceCaptions?.Clear();
        SetRewatchVolume(0f);
        Console.WriteLine($"[monogame] {_reconnectNotice.Announcement}");
    }

    /// <summary>The attempt is over. False while the panel must stay as it is or is gone already.</summary>
    private bool FinishReconnect(double seconds)
    {
        if (_session.Ending is not { } ending || (_session.Lost && ending is ReconnectEnding.SameShip or ReconnectEnding.BackInLobby or ReconnectEnding.ShipLost))
        {
            // Let back in and then sent away (a kick, content that does not match): the usual screens say so.
            CloseReconnect();
            return false;
        }
        if (ending is ReconnectEnding.SameShip or ReconnectEnding.BackInLobby)
        {
            // The server now repeats the join messages; show the game when our ship is there again.
            _reconnectLoading = (_reconnectLoading ?? 0) + seconds;
            bool ready;
            lock (_session.Gate)
                ready = ending == ReconnectEnding.BackInLobby ? _session.World.SideRoster is not null
                    : _session.World.MyShipId is { } me && _session.World.Ships.TryGetValue(me, out var own)
                        && (own.Latest is not null || own.StationId >= 0);
            if (!ready && _reconnectLoading < ReconnectLoadSeconds) return false;
            var back = ReconnectNotice.Ended(ending);
            CloseReconnect();
            _reconnectToast = back.Message;
            _reconnectToastLeft = ReconnectToastSeconds;
            Console.WriteLine($"[monogame] {back.Announcement}");
            return false;
        }
        _reconnectNotice = ReconnectNotice.Ended(ending, _session.EndingReason);
        _reconnectSelected = 0;
        _reconnectConfirmDown = _reconnectBackDown = _reconnectMoveDown = _reconnectMouseDown = true;
        Console.WriteLine($"[monogame] {_reconnectNotice.Announcement}");
        if (ending == ReconnectEnding.Cancelled) { RunReconnectAction(ReconnectAction.ServerList); return false; }
        if (ending == ReconnectEnding.ShipLost)
        {
            // An ordinary new logon: the server waits for a side.
            _sideSelectFromGameOver = false;
            _sideSelectIndex = 0;
            _dockedActive = _investActive = _teleportActive = _minimapExpanded = false;
            _state = ClientState.SideSelect;
        }
        else
        {
            _disconnectTransitioned = true;
            _state = ClientState.Disconnected;
        }
        return true;
    }

    private void UpdateReconnectInput(KeyboardState keys, MouseState mouse)
    {
        if (_reconnectNotice is not { Actions.Count: > 0 } notice) return;
        var pad = GamePadNavNow();
        bool left = ActionDown(keys, "MenuLeft") || keys.IsKeyDown(Keys.Left) || pad.Left;
        bool right = ActionDown(keys, "MenuRight") || keys.IsKeyDown(Keys.Right) || keys.IsKeyDown(Keys.Tab) || pad.Right;
        // A pilot who was typing chat or firing must not stop the attempt by accident: waiting ends with Esc or a click.
        bool confirm = !_session.ReconnectPending
            && (ActionDown(keys, "MenuConfirm") || keys.IsKeyDown(Keys.Enter) || pad.Accept);
        bool back = ActionDown(keys, "MainMenu") || pad.Back;
        int count = notice.Actions.Count, clicked = -1;
        if (_introProofKeys is not null || IsActive)
        {
            if ((left || right) && !_reconnectMoveDown) _reconnectSelected = (_reconnectSelected + (left ? count - 1 : 1)) % count;
            int under = -1;
            if (_hudSmall is not null && GraphicsDevice is not null)
            {
                var at = PageMouse(mouse);
                under = ReconnectScreenFrames.Hit(ReconnectScreenFrames.Build(PageViewport, _hudSmall, _hudBig, notice, _reconnectSelected), at.X, at.Y);
            }
            bool pressed = mouse.LeftButton == ButtonState.Pressed;
            // On release, so that no held button is left for the screen that follows.
            if (_reconnectMouseDown && !pressed && _reconnectPressedOn >= 0 && under == _reconnectPressedOn) clicked = under;
            if (pressed && !_reconnectMouseDown) _reconnectPressedOn = under;
            if (!pressed) _reconnectPressedOn = -1;
            if (under >= 0 && pressed) _reconnectSelected = under;
            _reconnectMouseDown = pressed;
            if (clicked >= 0) RunReconnectAction(notice.Actions[clicked]);
            else if (confirm && !_reconnectConfirmDown) RunReconnectAction(notice.Actions[_reconnectSelected]);
            else if (back && !_reconnectBackDown) RunReconnectAction(notice.Actions[^1]);   // Stop trying, or the server list
        }
        _reconnectMoveDown = left || right;
        _reconnectConfirmDown = confirm;
        _reconnectBackDown = back;
    }

    private void RunReconnectAction(ReconnectAction action)
    {
        Console.WriteLine($"[monogame] reconnect screen: {ReconnectNotice.Label(action)}");
        switch (action)
        {
            case ReconnectAction.Cancel:
                _session.CancelReconnect();   // the next frame reads how it ended; it may just have succeeded
                break;
            case ReconnectAction.Continue:
                CloseReconnect();
                break;
            case ReconnectAction.JoinAgain:
                bool password = _session.Ending == ReconnectEnding.WrongPassword;
                CloseReconnect();
                if (password) { HandleJoinPasswordRefusal(); break; }
                _returnToLobbyOnFailure = true;   // a failure goes to the server list, not out of the game
                BeginConnect(_connectHost!, _connectPort, _connectMissionCookie, _connectDiscovery,
                    listingTarget: _connectListingTarget, listingLobby: _connectListingLobby, origin: _joinOrigin);
                break;
            default:
                string message = _reconnectNotice?.Failed == true && _session.Ending != ReconnectEnding.Cancelled ? _reconnectNotice.Title + "." : "";
                CloseReconnect();
                _state = ClientState.Lobby;
                _lobbyError = message;
                // ShipLost is a live connection: tell the server that the player leaves.
                var session = _session;
                if (session.Connected) session.SendLogoff();
                session.Dispose();
                break;
        }
    }

    private void CloseReconnect()
    {
        if (_reconnectNotice is not null) SetRewatchVolume(1f);
        _reconnectNotice = null;
        _reconnectLoading = null;
        _reconnectPictureWanted = false;
        _reconnectPicture?.Dispose();
        _reconnectPicture = null;
    }

    /// <summary>Keys that were pressed while the panel was up do nothing until they are let go.</summary>
    private KeyboardState WithoutReconnectKeys(KeyboardState keys)
    {
        if (_reconnectHeldKeys.GetPressedKeyCount() == 0) return keys;
        List<Keys> held = [], kept = [];
        foreach (var key in keys.GetPressedKeys()) (_reconnectHeldKeys.IsKeyDown(key) ? held : kept).Add(key);
        _reconnectHeldKeys = new(held.ToArray());
        return new(kept.ToArray());
    }

    // ── drawing ──────────────────────────────────────────────────────────────

    /// <summary>The frame that was on screen when the connection was lost. The session keeps the world as it was, so
    /// the first frame after the loss is drawn as usual and copied before the panel covers it.</summary>
    private void KeepReconnectPicture()
    {
        if (!_reconnectPictureWanted || _vrEyesDrawn) return;
        _reconnectPictureWanted = false;
        int w = GraphicsDevice.PresentationParameters.BackBufferWidth, h = GraphicsDevice.PresentationParameters.BackBufferHeight;
        var pixels = new Color[w * h];
        GraphicsDevice.GetBackBufferData(pixels);
        for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
        _reconnectPicture = new Texture2D(GraphicsDevice, w, h);
        _reconnectPicture.SetData(pixels);
    }

    /// <summary>True: the whole frame was drawn here.</summary>
    private bool DrawReconnect()
    {
        if (_reconnectNotice is not { } notice || _reconnectPictureWanted) return false;
        var viewport = GraphicsDevice.Viewport;
        if (_reconnectPicture is { } picture)
        {
            _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.Opaque);
            _spriteBatch.Draw(picture, new Rectangle(0, 0, viewport.Width, viewport.Height), new Color(0.42f, 0.42f, 0.42f));
            _spriteBatch.End();
        }
        if (_reconnectLoading is not null) notice = notice with { Message = "The connection is back. Loading the game...", Actions = [] };
        using var page = PageScale();   // LA1
        ActiveScreen.DrawPanel(ReconnectScreenFrames.Build(PageViewport, _hudSmall, _hudBig, notice, _reconnectSelected));
        return true;
    }
}
