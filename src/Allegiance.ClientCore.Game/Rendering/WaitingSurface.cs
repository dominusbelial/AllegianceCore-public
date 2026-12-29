using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>BR1 — the plain dark surface of a rock, ship or station on a web page until its picture has come. Without any
/// surface it would be drawn white.</summary>
internal static class WaitingSurface
{
    private static Texture2D? _dark;

    public static Texture2D Of(GraphicsDevice device)
    {
        if (_dark is { IsDisposed: false } dark && dark.GraphicsDevice == device) return dark;
        _dark = new Texture2D(device, 1, 1);
        _dark.SetData([new Color(48, 44, 40)]);
        return _dark;
    }
}
