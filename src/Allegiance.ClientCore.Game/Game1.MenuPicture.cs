using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>A picture behind the main menu, its pages and the server list. GM2 — the player's own comes first. LA1 — then the one that
/// comes with the game (<c>visuals.menu.picture</c>), then the sky (<c>visuals.menu.sky</c>), or black.</summary>
public sealed partial class Game1
{
    private Texture2D? _menuPicture, _shippedMenuPicture;
    private bool _menuPictureRead, _shippedMenuPictureRead;

    internal static string MenuPicturePath => Environment.GetEnvironmentVariable("ALLEGIANCE_MENU_PICTURE") is { Length: > 0 } path ? path
        : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(IntroPreferences.FilePath))!, "menu.jpg");

    internal static string ShippedMenuPicturePath => Path.Combine(AppContext.BaseDirectory, "Content", "Menu", "menu-background.jpg");

    internal enum MenuBack { OwnPicture, ShippedPicture, Sky }

    /// <summary>What stands behind the menus. The sky decides for itself whether it is on, or black.</summary>
    internal static MenuBack MenuBackOf(bool own, bool shipped, bool shippedOn, bool headset)
        => own ? MenuBack.OwnPicture : shipped && shippedOn && !headset ? MenuBack.ShippedPicture : MenuBack.Sky;

    /// <summary>The picture fills the window and keeps its shape; what does not fit is cut off evenly on both sides.</summary>
    internal static Rectangle MenuPictureCover(int width, int height, int pictureWidth, int pictureHeight)
    {
        float scale = Math.Max(width / (float)pictureWidth, height / (float)pictureHeight);
        int w = (int)MathF.Ceiling(pictureWidth * scale), h = (int)MathF.Ceiling(pictureHeight * scale);
        return new Rectangle((width - w) / 2, (height - h) / 2, w, h);
    }

    private void DrawMenuPicture()
    {
        if (_state is not (ClientState.Intro or ClientState.Lobby or ClientState.Connecting or ClientState.ConnectFailed)) { LeaveMenuSky(); LeaveMenuPicture(); return; }
        if (_state == ClientState.Intro && _introView == IntroView.Start) return;   // LA1
        if (!_menuPictureRead)
        {
            _menuPictureRead = true;
            _menuPicture = ReadMenuPicture(MenuPicturePath);
        }
        bool on = _visuals.IsOn(VisualFlags.MenuPictureKey);
        if (_menuPicture is null && on && !PagesInHeadset && !_shippedMenuPictureRead)
        {
            _shippedMenuPictureRead = true;
            _shippedMenuPicture = ReadMenuPicture(ShippedMenuPicturePath);
        }
        // Full of text everywhere but on the first page: darker there, so that it stays easy to read.
        float light = _state == ClientState.Intro && _introView == IntroView.Main ? .85f : .35f;
        var back = MenuBackOf(_menuPicture is not null, _shippedMenuPicture is not null, on, PagesInHeadset);
        if (back == MenuBack.Sky) { LeaveMenuPicture(); DrawMenuSky(light); return; }
        LeaveMenuSky();
        var picture = back == MenuBack.OwnPicture ? _menuPicture! : _shippedMenuPicture!;
        var view = GraphicsDevice.Viewport;
        _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone);
        _spriteBatch.Draw(picture, MenuPictureCover(view.Width, view.Height, picture.Width, picture.Height), new Color(light, light, light));
        _spriteBatch.End();
    }

    private Texture2D? ReadMenuPicture(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var file = File.OpenRead(path);
            return Texture2D.FromStream(GraphicsDevice, file);
        }
        catch (Exception e) { Console.WriteLine($"[menu] the picture cannot be shown: {e.Message}"); return null; }
    }

    /// <summary>33 MB that only the menus need; read again when they come back.</summary>
    private void LeaveMenuPicture()
    {
        if (_shippedMenuPicture is not { } picture) return;
        picture.Dispose();
        _shippedMenuPicture = null;
        _shippedMenuPictureRead = false;
    }
}
