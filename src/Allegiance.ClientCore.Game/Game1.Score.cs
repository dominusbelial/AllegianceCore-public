using Allegiance.ClientCore.MonoGame.Audio;
using Allegiance.ClientCore.MonoGame.Rendering;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>GM1 — the music of the main menu and of the offline skirmish.</summary>
public sealed partial class Game1
{
    private void UpdateScore(float seconds) => _music?.UpdateScore(PlaceForScore(), ScoreThreat(), _nowSeconds, seconds);

    private ScorePlace PlaceForScore()
    {
        if (_benchmark is not null || _rewatch is not null) return ScorePlace.None;
        if (_state is ClientState.Splash or ClientState.Intro or ClientState.Lobby or ClientState.Connecting or ClientState.ConnectFailed || _skirmishStart is not null) return ScorePlace.Menu;
        if (_skirmish is null) return ScorePlace.None;
        if (LocalSpectating) return ScorePlace.Patrol;
        return _state == ClientState.Flying && !_dockedActive ? ScorePlace.Patrol : ScorePlace.Hangar;
    }

    /// <summary>What the radar shows, no more: an enemy the player cannot see does not give itself away.</summary>
    private bool ScoreThreat()
    {
        if (_skirmish is null || _state != ClientState.Flying) return false;
        foreach (var contact in _drawRadarContacts)
            if (contact is { Kind: HudContactKind.Ship, IsEnemy: true, IsSelf: false } && contact.CameraDistance < ScoreMix.BattleDistance) return true;
        return false;
    }
}
