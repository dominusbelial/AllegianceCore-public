using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>The files under <c>Content/</c> that are read as they are: shaders, effect atlases, sounds for the mixer.
/// A page sets another source, because its files come over the network before the game starts.</summary>
public static class ContentFiles
{
    public static Func<string, Stream> Open { get; set; } = TitleContainer.OpenStream;
}
