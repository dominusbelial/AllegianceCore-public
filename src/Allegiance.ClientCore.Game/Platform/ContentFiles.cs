using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>The files under <c>Content/</c> that are read as they are: shaders, effect atlases, sounds for the mixer.
/// A page sets another source, because its files come over the network before the game starts.</summary>
public static class ContentFiles
{
    public static Func<string, Stream> Open { get; set; } = TitleContainer.OpenStream;

    /// <summary>Brings a named pack of files; false when there is none of that name. A page sets it: its files come in
    /// packs, the menu's before the game starts.</summary>
    public static Func<string, Task<bool>>? Stage { get; set; }

    public static bool ComesInPacks => Stage is not null;
}
