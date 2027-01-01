using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>The files under <c>Content/</c> that are read as they are: shaders, effect atlases, sounds for the mixer.
/// A page sets another source, because its files come over the network before the game starts.</summary>
public static class ContentFiles
{
    // Called only when a file is opened: programs without the game's library (the bots) use this class, too.
    public static Func<string, Stream> Open { get; set; } = static path => TitleContainer.OpenStream(path);

    /// <summary>Brings a named pack of files; false when there is none of that name. A page sets it: its files come in
    /// packs, the menu's before the game starts.</summary>
    public static Func<string, Task<bool>>? Stage { get; set; }

    public static bool ComesInPacks => Stage is not null;

    /// <summary>For large files that have a stand-in: is it here? On a page the first "no" sends for the file, and the caller
    /// asks again in a later frame. Opening it instead would stop the game until it has come. The path is below Content/.</summary>
    public static Func<string, bool> Here { get; set; } = static _ => true;

    /// <summary>The file has been read and is not needed again soon: a page keeps its bytes no longer. Asked for again, it comes again.</summary>
    public static Action<string> LetGo { get; set; } = static _ => { };
    /// <summary>How much of the new look has come, in percent; 100 takes the page's line away.</summary>
    public static Action<int> ShowNewLook { get; set; } = static _ => { };

    public static bool ArtworkHere(string stem) => !ComesInPacks || Here("Artwork/" + stem + ".mdl");
}
