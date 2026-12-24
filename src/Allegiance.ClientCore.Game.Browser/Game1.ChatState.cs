using Allegiance.ClientCore.MonoGame.Chat;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.QuickChat;
using Microsoft.Xna.Framework.Input;
namespace Allegiance.ClientCore.MonoGame;
public sealed partial class Game1
{
    private readonly StationFallbackWarnings _stationFallbackWarnings = new();
    private readonly List<string> _stationNotices = [];
    private readonly ChatWindow _flightChatWindow = new();
    private bool _enterWasDown, _backWasDown, _chatTabKeyWasDown;
    private bool ChatFlying => Flying;
    private static bool ChatInTeamLobby => false;
    private bool ChatDocked => HangarVisible;
    private bool ChatTextBlocked => KeyHelpOpen || WingMenu.OwnsKeys;
    private bool ChatInputBlocked => KeyHelpOpen;
    private bool ChatHelpVisible => KeyHelpOpen;
    private static bool ChatBriefingVisible => false;
    private static bool ChatTrainingActive => false;
    private int ChatCommandRecipientColumn => _commandRecipientColumn;
    private void CaptureCommandChatSubjects(List<short> ids)
    {
        foreach (var member in _commandGroup) ids.Add(member.Id);
        if (_commandGroup.Count == 0 && _commandee is { } target) ids.Add(target.Id);
    }
    private static void DismissChatBriefing() { }
    private Microsoft.Xna.Framework.Audio.SoundEffect? _chatKeySound;
    private void PlayChatKeySound() { if (_menuAudio is not null) _chatKeySound?.Play(); }
    private static bool HandleChatProfileInput(KeyboardState keys) => false;
    private bool IsTeamLobbyLeader() => _session.World.MyShipId is { } id && _session.World.TeamLeaderShipIdFor(_session.World.MySideId ?? -1) == id;
    private void SaveChatFilterPreference()
    {
        var prefs = IntroPreferences.Load(); prefs.ChatFilterPlayersOnly = _chatPlayerChatsOnly; prefs.Save();
    }
    private string _flightDirectoryLobby = "";
    private System.Net.Http.HttpClient? _flightDirectoryHttp;
    private string? _flightDirectoryAccount;
    private string DirectoryLobbyUrl => _flightDirectoryLobby;
    private System.Net.Http.HttpClient DirectoryHttp => _flightDirectoryHttp!;
    private static string? DirectoryBearer => null; // same-origin authenticated browser cookie
    private string? DirectoryOwnAccountId => _flightDirectoryAccount;
    public void ConfigureFlightDirectoryChat(System.Net.Http.HttpClient http, string lobby, string? account)
    {
        _flightDirectoryHttp = http; _flightDirectoryLobby = lobby; _flightDirectoryAccount = account;
    }
    private ChatRenderer? _chatRenderer;
    private void DrawChat(HudModel model) => (_chatRenderer ??= new ChatRenderer(_spriteBatch, _whitePixel, _hudSmall)).Draw(model, GraphicsDevice.Viewport);
    public bool ChatOwnsKeyboard => _chatActive || _qcMenuOpen;
    public void FlightChatText(string text) { foreach (char c in text) OnTextInput(null, new TextInputEventArgs(Keys.None, c)); }
    public bool CloseFlightCompose()
    {
        if (_qcMenuOpen) { BackQuickChat(); return true; }
        if (LiveComposeState == NativeComposeState.NotComposing) return false;
        CancelChatComposition();
        return true;
    }
    private bool _browserChatConsumedFrame;
    private KeyboardState _browserChatPrevious;
    public bool FlightComposeKeys(string[] codes)
    {
        if (_flightSession is null || HangarVisible || KeyHelpOpen) return false;
        var keys = BrowserKeyboard.State(codes);
        // CB2 — the wing menu eats every key, and one pressed on it until it is let go.
        bool menu = WingMenu.IsOpen;
        StepWingMenuKeys(ref keys);
        if (menu || WingMenu.OwnsKeys) { _browserChatPrevious = keys; return true; }
        bool consumed = ChatOwnsKeyboard;
        if (ActionDown(keys, "CancelChat") && !ActionDown(_browserChatPrevious, "CancelChat") && consumed)
            CloseFlightCompose();
        else
        {
            HandleChatCompose(keys);
            bool quick = ActionDown(keys, "QuickChat");
            if (!_chatActive && quick && !_qcRWasDown && !_qcMenuOpen) OpenQuickChat();
            _qcRWasDown = quick;
            consumed |= ChatOwnsKeyboard;
            if (_qcMenuOpen) NavigateQuickChat(keys);
        }
        // DOM compose events consume the flight key stream. History still owns
        // its catalog keys while typing, just as desktop HandleChatHistory does.
        if (consumed) HandleChatHistory(keys);
        _browserChatPrevious = keys;
        _browserChatConsumedFrame |= consumed;
        return consumed;
    }
    private bool UpdateFlightChat(KeyboardState keys)
    {
        bool consumed = _browserChatConsumedFrame || ChatOwnsKeyboard;
        _browserChatConsumedFrame = false;
        HandleChatHistory(consumed ? _browserChatPrevious : keys);
        UpdateDirectoryChat();
        return consumed;
    }
    public bool ChatHistoryVisible => _chatHistoryVisible;
    public void ToggleFlightChatHistory() => ToggleChatHistory();
    public readonly record struct FlightChatRecipient(string Value, string Label);
    public IReadOnlyList<FlightChatRecipient> FlightChatRecipients()
    {
        var recipients = new List<FlightChatRecipient>
        {
            new("Team", "Team"), new("Wing", "Wing"), new("FriendlySector", "Sector"), new("Everyone", "All")
        };
        if (_flightSession is null) return recipients;
        lock (_session.Gate)
            foreach (var ship in _session.World.Ships.Values)
                if (!ship.Unknown && !string.IsNullOrEmpty(ship.CharacterName))
                    recipients.Add(new("ship:" + ship.ShipId, ship.CharacterName));
        return recipients;
    }
    public string FlightChatRecipientValue => _chatTarget == Allegiance.Core.Sim.ChatTarget.Individual
        ? "ship:" + _chatRecipient.IndividualShipId : _chatTarget.ToString();
    public void SelectFlightChatRecipient(string value)
    {
        if (value.StartsWith("ship:") && short.TryParse(value.AsSpan(5), out short ship))
            lock (_session.Gate) _chatRecipient.SetIndividual(ship, _session.World.MyShipId ?? -1,
                id => ShipInMission(_session.World, id));
        else if (Enum.TryParse<Allegiance.Core.Sim.ChatTarget>(value, out var target)) ApplyRecipientButton(target);
    }
}
