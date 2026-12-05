using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
namespace Allegiance.ClientCore.MonoGame;
public sealed partial class Game1
{
    /// <summary>HUD-10 — draw the native CommandPane (dialog.mdl:73-87) at its
    /// SideBottom(-135,-190)→(-135,40) slide anchor (dialog.mdl:5416) while the
    /// command view is up. The three real CortUI button-bar bitmaps are drawn
    /// unscaled; the wing combo shows the current native wing name.</summary>
    private void DrawCommandBar()
    {
        if (_hudNativeTextures is not { } art) return;
        float progress = _paneSlides.Progress(Rendering.SlidingPane.CommandPane, _nowSeconds);
        if (progress <= 0f) return;
        float left = Rendering.CommandBarLayout.Left(GraphicsDevice.Viewport.Width, progress);
        float top = Rendering.CommandBarLayout.Top(GraphicsDevice.Viewport.Height, progress);

        if (art.CommandBackground is { } bg)
            _spriteBatch.Draw(bg, new Rectangle((int)left, (int)top,
                Rendering.CommandBarLayout.PanelWidth, Rendering.CommandBarLayout.PanelHeight),
                new Rectangle(0, 0, Rendering.CommandBarLayout.PanelWidth, Rendering.CommandBarLayout.PanelHeight), Color.White);
        if (art.RecipientsBar is { } recipients)
            _spriteBatch.Draw(recipients, new Rectangle(
                (int)left + Rendering.CommandBarLayout.RecipientsLeft,
                (int)top + Rendering.CommandBarLayout.RecipientsTop,
                Rendering.CommandBarLayout.RecipientsWidth, Rendering.CommandBarLayout.RecipientsHeight),
                new Rectangle(0, 0, Rendering.CommandBarLayout.RecipientsWidth, Rendering.CommandBarLayout.RecipientsHeight), Color.White);
        if (art.VerbsBar is { } verbs)
            _spriteBatch.Draw(verbs, new Rectangle(
                (int)left + Rendering.CommandBarLayout.VerbsLeft,
                (int)top + Rendering.CommandBarLayout.VerbsTop,
                Rendering.CommandBarLayout.VerbsWidth, Rendering.CommandBarLayout.VerbsHeight),
                new Rectangle(0, 0, Rendering.CommandBarLayout.VerbsWidth, Rendering.CommandBarLayout.VerbsHeight), Color.White);
        if (art.WingCombo is { } wing)
            _spriteBatch.Draw(wing, new Rectangle(
                (int)left + Rendering.CommandBarLayout.WingLeft,
                (int)top + Rendering.CommandBarLayout.WingTop,
                Rendering.CommandBarLayout.WingWidth, Rendering.CommandBarLayout.WingHeight),
                new Rectangle(0, 0, Rendering.CommandBarLayout.WingWidth, Rendering.CommandBarLayout.WingHeight), Color.White);

        // HUD-11 — the native ImageComboFacePane ignores SetString and shows only
        // the baked "WING ▾" art (effect/combopane.cpp:88-99), so drawing the
        // wing name on the combo overprinted "WING" (HUD-10 shot). Keep the
        // selected wing legible in a caption BELOW the panel instead.
        string name = Rendering.CommandBarLayout.WingNames[Math.Clamp(_commandWing, 0,
            Rendering.CommandBarLayout.WingNames.Length - 1)];
        var size = _hudSmall.MeasureString(name);
        _spriteBatch.DrawString(_hudSmall, name,
            new Vector2(left + Rendering.CommandBarLayout.WingLeft + (Rendering.CommandBarLayout.WingWidth - size.X) / 2f,
                Rendering.CommandBarLayout.WingCaptionTop(top)),
            Color.White);
    }

    private void DrawCommandHud(Rendering.HudModel model, bool classicSummary)
    {
        var lines = model.Context.CommandLines;
        if (!model.Visible) return;
        _spriteBatch.Begin();
        try
        {
            DrawCommandChromeBody(commandBar: true);
            float y = Rendering.ChatPaneLayout.BottomFromTop + 6;
            for (int i = 0; classicSummary && i < lines.Count; i++)
            {
                var line = lines[i];
                var size = _hudSmall.MeasureString(line);
                _spriteBatch.DrawString(_hudSmall, line, new Vector2((GraphicsDevice.Viewport.Width - size.X) / 2, y), Color.Cyan);
                y += size.Y + 4;
            }
        }
        finally { _spriteBatch.End(); }
    }

    /// <summary>
    /// P1040 — the command-camera chrome alone (native NORTH marker + the drag rectangle),
    /// for a skin that draws its own command console. Same drawing as the Classic path; only
    /// the bar art and the port's summary lines are left out because the skin owns them.
    /// </summary>
    internal void DrawCommandChrome(Rendering.HudModel model)
    {
        if (!model.Visible) return;
        _spriteBatch.Begin();
        try { DrawCommandChromeBody(commandBar: false); }
        finally { _spriteBatch.End(); }
    }

    /// <summary>The chrome body, inside the caller's SpriteBatch session.
    /// <paramref name="commandBar"/> is false only for a skin that draws its own command
    /// console (Jet): the native bar art would otherwise double-draw under the vector panel.</summary>
    private void DrawCommandChromeBody(bool commandBar)
    {
        // HUD-10 — the native command bar is a separate CommandPane image,
        // visible only under ofInFlightCommand (dialog.mdl:5416).
        if (commandBar && CommandCameraActive && CommandPaneAllowed) DrawCommandBar();
        if (_cameraMode == CameraMode.Command)
        {
            if (ProjectCommandNorth(out var north))
                _spriteBatch.DrawString(_hudSmall, "NORTH", north, Color.White);
            var mouse = ReadCommandMouse();
            if (_ptrLeftDown)
            {
                int x = (int)MathF.Min(_ptrDragStart.X, mouse.X), y0 = (int)MathF.Min(_ptrDragStart.Y, mouse.Y);
                int w = (int)MathF.Abs(_ptrDragStart.X - mouse.X), h = (int)MathF.Abs(_ptrDragStart.Y - mouse.Y);
                _spriteBatch.Draw(_whitePixel, new Rectangle(x, y0, w, 1), Color.White);
                _spriteBatch.Draw(_whitePixel, new Rectangle(x, y0 + h, w, 1), Color.White);
                _spriteBatch.Draw(_whitePixel, new Rectangle(x, y0, 1, h), Color.White);
                _spriteBatch.Draw(_whitePixel, new Rectangle(x + w, y0, 1, h), Color.White);
            }
        }
    }

}
