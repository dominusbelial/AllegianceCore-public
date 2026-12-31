using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
namespace Allegiance.ClientCore.MonoGame;
public sealed partial class Game1
{
    /// <summary>HUD-10 — the native CommandPane (dialog.mdl:73-87) at its
    /// SideBottom(-135,-190)→(-135,40) slide anchor (dialog.mdl:5416) while the command view is
    /// up. CB1 — one face of each button, unscaled (<see cref="CommandBarButtons"/>).</summary>
    private void DrawCommandBar()
    {
        if (_hudNativeTextures is not { } art) return;
        float progress = _paneSlides.Progress(SlidingPane.CommandPane, _nowSeconds);
        if (progress <= 0f) return;
        var viewport = GraphicsDevice.Viewport;
        int left = (int)CommandBarLayout.Left(viewport.Width, progress);
        int top = (int)CommandBarLayout.Top(viewport.Height, progress);

        // While a button or the view holds the mouse, no other button sees it (engine/pane.cpp:685-723).
        var mouse = ReadCommandMouse();
        var under = _ptrLeftDown || _ptrRightDown || PointerOverStarmap(mouse) ? default
            : CommandBarHit(mouse, viewport.Width, viewport.Height, progress, out _);
        bool held = _commandBarPressed.Part != CommandBarPart.None;
        (bool Down, bool Inside) State(CommandBarPart part, int column)
        {
            var button = new CommandBarButton(part, column);
            bool inside = under == button && (!held || _commandBarPressed == button);
            return (inside && held, inside);
        }
        void Draw(Texture2D sheet, int x, int y, Rectangle source) =>
            _spriteBatch.Draw(sheet, new Rectangle(left + x + source.X, top + y, source.Width, source.Height), source, Color.White);

        if (art.CommandBackground is { } background)
            Draw(background, 0, 0, new(0, 0, CommandBarLayout.PanelWidth, CommandBarLayout.PanelHeight));
        if (art.RecipientsBar is { } recipients)
            for (int c = 0; c < CommandBarLayout.RecipientColumns.Length; c++)
            {
                var (down, inside) = State(CommandBarPart.Recipient, c);
                Draw(recipients, CommandBarLayout.RecipientsLeft, CommandBarLayout.RecipientsTop,
                    CommandBarButtons.RecipientSource(c, CommandBarButtons.Face(true, down, inside, selected: c == _commandRecipientTab)));
            }
        if (art.VerbsBar is { } verbs)
        {
            int legal = LegalCommandVerbs();
            for (int c = 0; c < CommandBarLayout.VerbColumns.Length; c++)
            {
                var (down, inside) = State(CommandBarPart.Verb, c);
                // The verb bar does not act as tabs (dialog.mdl:45): no verb is drawn as selected.
                Draw(verbs, CommandBarLayout.VerbsLeft, CommandBarLayout.VerbsTop, CommandBarButtons.VerbSource(c,
                    CommandBarButtons.Face((legal & 1 << CommandBarLayout.VerbCommandId(c)) != 0, down, inside, selected: false)));
            }
        }
        if (art.WingCombo is { } wing)
            Draw(wing, CommandBarLayout.WingLeft, CommandBarLayout.WingTop, CommandBarButtons.WingSource(
                State(CommandBarPart.Wing, 0).Inside ? CommandBarButtons.WingInside : CommandBarButtons.WingUp));

        // The order's name in the pill (dialog.mdl:68-77): promptFont, yellowText (:27), centred on a
        // whole pixel and at the box's top (engine/image.cpp:222-260). The names are shorter than the box.
        if (_commandBarHoverState?.Text is { Length: > 0 } order && _nativeFonts is { } fonts)
        {
            var font = fonts.Get(NativeFont.PromptFont, 1f).Font;
            _spriteBatch.DrawString(font, order, new Vector2(
                left + CommandBarHover.TextLeft + (CommandBarHover.TextWidth - (int)font.MeasureString(order).X) / 2,
                top + CommandBarHover.TextTop), PillText);
        }

        string name = CommandBarLayout.WingNames[Math.Clamp(_commandWing, 0, CommandBarLayout.WingNames.Length - 1)];
        var size = _hudSmall.MeasureString(name);
        var (nameX, nameY, scale) = CommandBarLayout.WingCaption(size.X, size.Y);
        _spriteBatch.DrawString(_hudSmall, name, new Vector2(left + nameX, top + nameY), Color.White,
            0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
    }

    private static readonly Color PillText = new(.878f, .573f, 0f);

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
                _spriteBatch.DrawString(_hudSmall, line, new Vector2((GraphicsDevice.Viewport.Width - size.X) / 2, y), HudInk.Cyan);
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
