using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>GM2 — a picture behind the main menu, its pages and the server list, from the player's own folder. Without the
/// file the sky is there (LA1, <c>visuals.menu.sky</c>), or black.</summary>
public sealed partial class Game1
{
    private Texture2D? _menuPicture;
    private bool _menuPictureRead;

    internal static string MenuPicturePath => Environment.GetEnvironmentVariable("ALLEGIANCE_MENU_PICTURE") is { Length: > 0 } path ? path
        : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(IntroPreferences.FilePath))!, "menu.jpg");

    /// <summary>The picture fills the window and keeps its shape; what does not fit is cut off evenly on both sides.</summary>
    internal static Rectangle MenuPictureCover(int width, int height, int pictureWidth, int pictureHeight)
    {
        float scale = Math.Max(width / (float)pictureWidth, height / (float)pictureHeight);
        int w = (int)MathF.Ceiling(pictureWidth * scale), h = (int)MathF.Ceiling(pictureHeight * scale);
        return new Rectangle((width - w) / 2, (height - h) / 2, w, h);
    }

    private void DrawMenuPicture()
    {
        if (_state is not (ClientState.Intro or ClientState.Lobby or ClientState.Connecting or ClientState.ConnectFailed)) { LeaveMenuSky(); return; }
        if (_state == ClientState.Intro && _introView == IntroView.Start) return;   // LA1
        if (!_menuPictureRead)
        {
            _menuPictureRead = true;
            string path = MenuPicturePath;
            try
            {
                if (File.Exists(path))
                {
                    using var file = File.OpenRead(path);
                    _menuPicture = Texture2D.FromStream(GraphicsDevice, file);
                }
            }
            catch (Exception e) { Console.WriteLine($"[menu] the picture cannot be shown: {e.Message}"); }
        }
        // Full of text everywhere but on the first page: darker there, so that it stays easy to read.
        float light = _state == ClientState.Intro && _introView == IntroView.Main ? .85f : .35f;
        if (_menuPicture is not { } picture) { DrawMenuSky(light); return; }
        var view = GraphicsDevice.Viewport;
        _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone);
        _spriteBatch.Draw(picture, MenuPictureCover(view.Width, view.Height, picture.Width, picture.Height), new Color(light, light, light));
        _spriteBatch.End();
    }
}
