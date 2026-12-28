using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>LA1 — the menus follow the window's height (<see cref="MenuZoom"/>). Every page between the launcher and the flight is laid out
/// for <see cref="PageViewport"/>, drawn inside <see cref="PageScale"/>, and asks <see cref="PageMouse"/> or <see cref="PageTaps"/> where
/// it was clicked. The launcher's own window keeps real pixels, and so does everything drawn into a headset's picture.</summary>
public sealed partial class Game1
{
    private bool PagesInHeadset => _vrEyesDrawn || _vrFrame is not null;

    private float PageZoom
    {
        get
        {
            if (PagesInHeadset || _graphics?.GraphicsDevice is not { } device) return 1f;
            return MenuZoom.For(device.Viewport.Width, device.Viewport.Height);
        }
    }

    private Viewport PageViewport => PagesInHeadset ? HudViewport : MenuZoom.Page(GraphicsDevice.Viewport, PageZoom);

    private MenuZoom.Scope PageScale() => MenuZoom.Use(PageZoom);

    private MouseState PageMouse(MouseState mouse) => OnPage(mouse, PageZoom);

    /// <summary>The mouse where the page thinks it is; buttons and wheels as they were.</summary>
    internal static MouseState OnPage(MouseState mouse, float zoom) => zoom <= 1f ? mouse
        : new MouseState((int)MathF.Floor(mouse.X / zoom), (int)MathF.Floor(mouse.Y / zoom), mouse.ScrollWheelValue, mouse.LeftButton,
            mouse.MiddleButton, mouse.RightButton, mouse.XButton1, mouse.XButton2, mouse.HorizontalScrollWheelValue);

    private List<(float X, float Y)> PageTaps()
    {
        var taps = TouchReleasedPointsNow();
        float zoom = PageZoom;
        if (zoom > 1f) for (int i = 0; i < taps.Count; i++) taps[i] = (taps[i].X / zoom, taps[i].Y / zoom);
        return taps;
    }

    /// <summary>The menu fonts in bigger sizes. Without them text is enlarged and soft, but there.</summary>
    private void LoadPageFonts()
    {
        try
        {
            MenuZoom.Register(_hudSmall, Content.Load<SpriteFont>("Fonts/Menu/Small133"), Content.Load<SpriteFont>("Fonts/Menu/Small200"));
            MenuZoom.Register(_hudBig, Content.Load<SpriteFont>("Fonts/Menu/Big133"), Content.Load<SpriteFont>("Fonts/Menu/Big200"));
        }
        catch (ContentLoadException e) { Console.WriteLine($"[menu] no sharp fonts for large windows: {e.Message}"); }
    }
}
