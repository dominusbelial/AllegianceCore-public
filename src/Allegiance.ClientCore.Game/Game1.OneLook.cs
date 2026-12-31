using Allegiance.ClientCore.MonoGame.Rendering;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>BR1 — a web page does not carry the parts of the new look (planets, remodelled ships). Its game starts in the original's look as
/// a whole: sky, planet pictures, sun, dust, ships, effects and effect sounds. The computed sky over the original's planet picture would be a mix
/// of both. Not saved: what the player chose before comes back when the page can show it.</summary>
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
    }

    private bool _originalLook, _bestLook;

    /// <summary>After the saved switches are read and before the first renderer reads them.</summary>
    private void StartInOneLook(LaunchOptions options)
    {
        _quickPlayFromLink = options.QuickPlay;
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
        _skyTier = look.Sky;
        Console.WriteLine("[look] this page starts in the original's look");
    }
}
