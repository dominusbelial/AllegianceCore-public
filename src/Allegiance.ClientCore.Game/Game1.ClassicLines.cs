using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>CH1 — the port's own lines in the Classic HUD. The original has none of them, so they are written like its own: smallFont in
/// cortText over the view, small, without a panel, and where the original leaves room.</summary>
public sealed partial class Game1
{
    /// <summary>The ink of the port's lines outside Modern: grey-violet in Classic; amber in a player's skin, as before CH1.</summary>
    private static Color PortLineInk => HudInk.Classic ? HudInk.CortBright : new Color(255, 200, 60);
    private static Color PortLinePlate(Color plate) => HudInk.Classic ? Color.Black * 0.45f : plate;

    private Rectangle _classicFootBox;
    private readonly Dictionary<(string Text, float Width, SpriteFont Font), string[]> _classicWraps = [];

    [System.Text.RegularExpressions.GeneratedRegex(" {2,}")] private static partial System.Text.RegularExpressions.Regex WideGap();

    private (SpriteFont Font, float Scale, float Line) ClassicLineFont(Viewport view)
    {
        var (font, scale) = _nativeFonts!.Get(NativeFont.SmallFont, Math.Clamp(view.Height / 1080f, 1f, 2f));
        return (font, scale, font.LineSpacing * scale);
    }

    /// <summary>The words of a line in rows of that width. The same text comes in every frame.</summary>
    private string[] ClassicWrap(string text, float width, SpriteFont font, float scale)
    {
        var key = (text, width, font);
        if (_classicWraps.TryGetValue(key, out var known)) return known;
        if (_classicWraps.Count > 64) _classicWraps.Clear();
        var rows = new List<string>();
        string row = "";
        foreach (string word in WideGap().Replace(FontText.Safe(font, text).Trim(), " | ").Split(' '))
        {
            string longer = row.Length == 0 ? word : row + " " + word;
            if (row.Length > 0 && font.MeasureString(longer).X * scale > width) { rows.Add(row); row = word; }
            else row = longer;
        }
        if (row.Length > 0) rows.Add(row);
        return _classicWraps[key] = [.. rows];
    }

    /// <summary>Where the room above the small map begins to be used up from below.</summary>
    private static float ClassicFootTop(Viewport view) => MinimapGeometry.CornerPanel(view.Width, view.Height).Y - 6f;

    /// <summary>What is mounted and what is in the hold: over the small map, which stands at the foot on the left. The original says it in the
    /// inventory pane (F4) alone.</summary>
    private void DrawClassicFootLines(HudModel model)
    {
        _classicFootBox = Rectangle.Empty;
        if (!model.Visible || !model.Context.FootLinesVisible || _nativeFonts is null) return;
        var view = GraphicsDevice.Viewport;
        var (font, scale, line) = ClassicLineFont(view);
        var (x, _, panel, _) = MinimapGeometry.CornerPanel(view.Width, view.Height);
        float width = panel * 1.35f, bottom = ClassicFootTop(view), top = bottom;
        _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend);
        try
        {
            foreach (string? text in new[] { model.Context.CargoLine, model.Context.FlightPartsLine })
            {
                if (text is null) continue;
                string[] rows = ClassicWrap(text, width, font, scale);
                for (int i = rows.Length - 1; i >= 0; i--)
                {
                    top -= line;
                    ClassicText(font, rows[i], new(x, top), HudInk.CortText, scale);
                }
                top -= line * 0.3f;
            }
        }
        finally { _spriteBatch.End(); }
        if (top < bottom) _classicFootBox = new((int)x - 4, (int)top - 4, (int)width + 8, (int)(bottom - top) + 8);
    }

    /// <summary>In the corner over the orders, beside the chat: the original's top edge is the chat's.</summary>
    private void DrawClassicSkirmishStatus(string text, bool failed)
    {
        var view = GraphicsDevice.Viewport;
        var (font, scale, line) = ClassicLineFont(view);
        string[] rows = ClassicWrap(text, ChatPaneLayout.Left(view.Width) - 24f, font, scale);
        _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend);
        for (int i = 0; i < rows.Length; i++) ClassicText(font, rows[i], new(12f, 4f + i * line), failed ? Color.Red : HudInk.CortText, scale);
        _spriteBatch.End();
    }

    /// <summary>With a dark edge below it: there is no panel, and the view behind can be bright.</summary>
    private void ClassicText(SpriteFont font, string text, Vector2 at, Color ink, float scale)
    {
        at = new(MathF.Round(at.X), MathF.Round(at.Y));
        _spriteBatch.DrawString(font, text, at + Vector2.One, Color.Black * 0.8f, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        _spriteBatch.DrawString(font, text, at, ink, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
    }
}
