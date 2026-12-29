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
    }

    private bool _originalLook;

    /// <summary>After the saved switches are read and before the first renderer reads them.</summary>
    private void StartInOneLook(LaunchOptions options)
    {
        if (!options.OriginalLook) return;
        _originalLook = true;
        var look = WholeLooks.Of(WholeLook.Original);
        WholeLooks.Copy(look.Visuals, _visuals);
        _skyTier = look.Sky;
        Console.WriteLine("[look] this page starts in the original's look");
    }
}
