using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>The way back from the server browser to the main menu: native's Back button on its game list (gamescreen.cpp:731,1293-1297,
/// to the screen the player came from). Escape does the same.</summary>
public sealed partial class Game1
{
    private bool _introLoaded;

    internal static readonly Rectangle LobbyBackButton = new(10, 8, 90, 32);

    /// <summary>The saved-server screen of the phone and panel heads has its own way back.</summary>
    private bool LobbyHasBack => _connectStore is null && !_offlinePanel;

    /// <summary>Closes the topmost thing of the server browser: a popup, the filter, then the browser itself. False when Escape keeps
    /// its general meaning.</summary>
    private bool BackFromLobby()
    {
        if (_filterDialog is { Active: true }) return true;      // reads Escape itself
        if (_findPlayerActive) { _findPlayerActive = false; _findBuffer.Clear(); return true; }
        if (_detailsActive) { _detailsActive = false; return true; }
        if (_filterActive) { ClearFilter(); return true; }
        if (!LobbyHasBack) return false;
        if (!_introLoaded) InitIntro();     // started straight into the browser
        _editingLanPassword = false;
        _lobbyError = null;
        _state = ClientState.Intro;
        ReturnToIntroMain(IntroCommand.Lobby);
        _iEsc = true;       // the same key press must not act on the main menu
        Console.WriteLine("[monogame] server browser -> main menu");
        return true;
    }

    private bool ClickLobbyBack()
    {
        ReadIntroPointer();
        return _introClick && LobbyHasBack && !_mainMenuVisible && _filterDialog is not { Active: true }
            && LobbyBackButton.Contains(_introMouseAt) && BackFromLobby();
    }
}
