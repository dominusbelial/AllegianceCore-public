using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Chat;
using Microsoft.Xna.Framework.Input;
using XnaKeys = Microsoft.Xna.Framework.Input.Keys;
namespace Allegiance.ClientCore.MonoGame;
public sealed partial class Game1
{
    private bool ChatFlying => _state == ClientState.Flying;
    private bool ChatTrainingActive => TrainingActive;
    private int ChatCommandRecipientColumn => _commandRecipientColumn;
    private void CaptureCommandChatSubjects(List<short> ids)
    {
        foreach (var target in _commandGroup) ids.Add(target.Id);
        if (_commandGroup.Count == 0 && _commandee is { } commandee) ids.Add(commandee.Id);
    }
    private bool ChatInTeamLobby => _state == ClientState.ReadyCheck;
    private bool ChatDocked => _dockedActive;
    private bool ChatTextBlocked => _mainMenuVisible || _menuConsumedFrame || WingMenu.OwnsKeys || ReconnectBlocksInput;
    private bool ChatInputBlocked => _mainMenuVisible || _menuConsumedFrame || _keyBindVisible;
    private bool ChatHelpVisible => _helpVisible;
    private bool ChatBriefingVisible => IsBriefingVisible(out _);
    private void DismissChatBriefing() => DismissBriefing();
    private void PlayChatKeySound() => _sound?.PlayChatKey();
    private string DirectoryLobbyUrl => string.IsNullOrWhiteSpace(_lobbyUrl) ? IntroPreferences.Load().Lobby : _lobbyUrl;
    private System.Net.Http.HttpClient DirectoryHttp => _http;
    private string? DirectoryBearer => _identityClient?.SessionBearer;
    private string? DirectoryOwnAccountId => _identityClient?.Account?.Id;
    private void SaveChatFilterPreference()
    {
        EnsureOptionsPrefs();
        _optionsPrefs.ChatFilterPlayersOnly = _chatPlayerChatsOnly;
        _optionsPrefs.Save();
    }
    private bool HandleChatProfileInput(KeyboardState ks)
    {
        // P761 — the character-sheet profile editor owns Enter (apply) and
        // Backspace (delete) while it is up: run its edges before the chat
        // machine could act on the same keys, and the chat path below is gated
        // off while it is editing. The gate reads the FRAME-START state: an
        // Apply on this very Enter press must not let the same press through to
        // chat (which would open the composer behind the now-closed editor).
        bool profileWasEditing = _pilotProfile.Editing;
        if (profileWasEditing)
        {
            bool pEnter = ActionDown(ks, "StartChat");
            if (pEnter && !_pilotProfileEnterWasDown)
            {
                string? applied = _pilotProfile.Apply();
                if (applied is not null)
                {
                    var prefs = IntroPreferences.Load();
                    prefs.PilotDescription = applied;
                    prefs.Save();
                }
                Console.WriteLine($"[monogame] pilot profile applied ({applied?.Length ?? 0} chars)");
            }
            _pilotProfileEnterWasDown = pEnter;

            // TEXT ENTRY: Backspace edits the draft (the same allow-listed raw
            // key the chat line uses).
            bool pBack = ks.IsKeyDown(XnaKeys.Back);
            if (pBack && !_pilotProfileBackWasDown) _pilotProfile.Backspace();
            _pilotProfileBackWasDown = pBack;
        }
        else
        {
            _pilotProfileEnterWasDown = false;
            _pilotProfileBackWasDown = false;
        }

        return profileWasEditing;
    }
}
