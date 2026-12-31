namespace Allegiance.ClientCore.MonoGame;

/// <summary>BR1 — watch instead of fly: the AI pilot has the ship and the director the camera, from the first moment and in every battle that
/// follows, until the player takes the ship back (any flight control, as always). For the page's <c>?watch=1</c> link and its button; it presses
/// nothing a player could not press (<c>ToggleAiPilot</c>, <c>Director</c>), and the server decides as before whether an AI pilot may fly.</summary>
public sealed partial class Game1
{
    public sealed partial class LaunchOptions
    {
        /// <summary>The watch link: quick play, then the AI pilot and the director camera.</summary>
        public bool WatchBattle;
    }

    /// <summary>A server tells that it allows the AI pilot a little after the seat.</summary>
    private const double WatchPatience = 15;
    private bool _watchBattle;
    private double _watchAskedAt;

    /// <summary>The page shows its way back to the controls while this is true.</summary>
    internal bool WatchesBattle => _watchBattle && AiPilotFlies;

    /// <summary>The page's button: watch, or fly again.</summary>
    internal void ToggleWatchBattle()
    {
        if (_watchBattle && AiPilotFlies) TakeShipBack("the watch button");
        else (_watchBattle, _watchAskedAt) = (true, 0);
    }

    /// <summary>Once per update, before the AI pilot's own work.</summary>
    private void StepWatchBattle()
    {
        if (!_watchBattle || AiPilotFlies) return;
        if (_state != ClientState.Flying) { _watchAskedAt = 0; return; }
        if (WhyNoAiPilot() is { } no)
        {
            bool running;
            lock (_session.Gate) running = _session.World.GameOverResult is null;
            if (!running) { _watchAskedAt = 0; return; }   // the next battle
            if (_watchAskedAt == 0) _watchAskedAt = _nowSeconds;
            if (_nowSeconds - _watchAskedAt < WatchPatience) return;
            _watchBattle = false;
            SayAboutAiPilot(no + " The ship is yours.");
            return;
        }
        HandShipOver();
        if (!AiPilotFlies) { _watchBattle = false; return; }
        _watchAskedAt = 0;
        _directorActive = true;
        _directorSeed = MakeSeed();
        RememberAiPilotView();
        Console.WriteLine($"[watch] the AI pilot flies, the director films, seed={_directorSeed}");
    }
}
