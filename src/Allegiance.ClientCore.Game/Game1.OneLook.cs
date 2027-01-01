using Allegiance.ClientCore.MonoGame.Rendering;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>BR1 — the look a web page starts in, from its address. Without one it is the player's own, as on the desktop: the original's
/// ships and sky stand in until the new ones have come (<see cref="ShipLook"/> per ship, <see cref="StepNewSky"/> for the sky). There is no
/// loading screen: the world changes over around the player. With <c>?look=original</c> all of the original's look, not saved.</summary>
public sealed partial class Game1
{
    public sealed partial class LaunchOptions
    {
        /// <summary>Start in <see cref="WholeLook.Original"/>, whatever is saved. The HUD skin and the sound mix stay as they are.</summary>
        public bool OriginalLook;
        /// <summary>Start in <see cref="WholeLook.Best"/>, whatever is saved, with its HUD and sounds (<see cref="LoadWholeLook"/>).</summary>
        public bool BestLook;
        /// <summary>The quick play link (<c>?play=1</c>): the main menu presses its own QUICK PLAY once.</summary>
        public bool QuickPlay;
        /// <summary>Quick play looks only among servers with this in their name. Empty: among all.</summary>
        public string? QuickPlayServer;
        /// <summary>The WebSocket address of <see cref="QuickPlayServer"/>, from the page's own publisher. Empty: the one the lobby lists.</summary>
        public string? QuickPlayRoute;
    }

    private bool _originalLook, _bestLook;

    /// <summary>After the saved switches are read and before the first renderer reads them.</summary>
    private void StartInOneLook(LaunchOptions options)
    {
        _quickPlayFromLink = options.QuickPlay || options.WatchBattle;
        _watchBattle = options.WatchBattle;
        _quickPlayServer = options.QuickPlayServer;
        _quickPlayRoute = options.QuickPlayRoute;
        SkyWaits(ref _skyTier);
        if (options.BestLook)
        {
            _bestLook = true;
            WholeLooks.Copy(WholeLooks.Of(WholeLook.Best).Visuals, _visuals);
            Console.WriteLine("[look] this page starts in the best look");
            return;
        }
        if (!options.OriginalLook) return;
        _originalLook = true;
        var look = WholeLooks.Of(WholeLook.Original);
        WholeLooks.Copy(look.Visuals, _visuals);
        (_skyTier, _newSkyComing) = (look.Sky, false);
        Console.WriteLine("[look] this page starts in the original's look");
    }
}
