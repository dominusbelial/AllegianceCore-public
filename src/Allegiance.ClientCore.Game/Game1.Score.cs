using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.MonoGame.Audio;
using Allegiance.ClientCore.MonoGame.Rendering;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>GM1 — the music of the main menu, the offline skirmish and, when the player wants it, online matches.</summary>
public sealed partial class Game1
{
    private bool _onlineMusic;

    /// <summary>GM3 — the menu row. Heard at once and saved.</summary>
    private void ToggleOnlineMusic()
    {
        _onlineMusic = !_onlineMusic;
        ChangeSoundPreferences(p => p.OnlineMusic = _onlineMusic);
        Console.WriteLine($"[music] in online matches -> {(_onlineMusic ? "on" : "off")} (saved)");
    }

    /// <summary>Every connection of the game shows bots under pilot names.</summary>
    private static ConnectionSession NewSession() => new() { World = { ShowBotPilotNames = true } };

    private bool _botChatter = true;

    /// <summary>The menu row for the voice lines of the bots. Works at once and is saved.</summary>
    private void ToggleBotChatter()
    {
        _botChatter = !_botChatter;
        ChangeSoundPreferences(p => p.BotChatter = _botChatter);
        Console.WriteLine($"[sound] bot chatter -> {(_botChatter ? "on" : "off")} (saved)");
    }

    private bool MatchHasScore => ScoreMix.InMatch(_skirmish is not null, TrainingActive, _onlineMusic);

    private void UpdateScore(float seconds)
    {
        _sound?.StepMixer();   // BR1
        _music?.UpdateScore(PlaceForScore(), ScoreThreat(), _nowSeconds, seconds);
        UpdateBackground();
    }

    private ScorePlace PlaceForScore()
    {
        if (_benchmark is not null || _rewatch is not null) return ScorePlace.None;
        if (_state is ClientState.Splash or ClientState.Intro or ClientState.Lobby or ClientState.Connecting or ClientState.ConnectFailed || _skirmishStart is not null) return ScorePlace.Menu;
        if (!MatchHasScore) return ScorePlace.None;
        if (LocalSpectating) return ScorePlace.Patrol;
        return _state == ClientState.Flying && !_dockedActive ? ScorePlace.Patrol : ScorePlace.Hangar;
    }

    /// <summary>What the radar shows, no more: an enemy the player cannot see does not give itself away.</summary>
    private bool ScoreThreat()
    {
        if (!MatchHasScore || _state != ClientState.Flying) return false;
        foreach (var contact in _drawRadarContacts)
            if (contact is { Kind: HudContactKind.Ship, IsEnemy: true, IsSelf: false } && contact.CameraDistance < ScoreMix.BattleDistance) return true;
        return false;
    }
}
