using Allegiance.ClientCore.MonoGame.Rendering.Jet;
using Allegiance.ClientCore.MonoGame.Rendering.Skins;
using Allegiance.ClientCore.State;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering.Screens;

/// <summary>MA-018 — the reconnect panel for every screen skin: a title, the message and one button per action.
/// A clickable button is a row with <see cref="PanelTextRow.Control"/> set, in the order of the notice's actions.</summary>
public static class ReconnectScreenFrames
{
    public const string Family = "reconnect";

    private static readonly HudInk Plate = new(0.012f, 0.028f, 0.038f, 0.965f);
    private static readonly HudInk Calm = new(0.42f, 0.94f, 0.88f);
    private static readonly HudInk Alarm = new(1.00f, 0.55f, 0.24f);
    private static readonly HudInk Body = new(0.94f, 0.97f, 0.96f);
    private static readonly HudInk Muted = new(0.72f, 0.78f, 0.76f);
    private static readonly HudInk Selected = new(0.06f, 0.30f, 0.28f, 1f);
    private static readonly HudInk Button = new(0.03f, 0.09f, 0.10f, 1f);

    public static ScreenPanelFrame Build(Viewport viewport, SpriteFont small, SpriteFont big, ReconnectNotice notice, int selected)
    {
        float w = viewport.Width, h = viewport.Height;
        float k = Math.Clamp(h / 900f, 0.85f, 1.35f);
        float pad = 28f * k, gap = 12f * k;
        float panelW = MathF.Min(w - 32f, 760f * k), inner = panelW - 2f * pad;
        float x = (w - panelW) / 2f;
        float textScale = 1.1f * k;

        var title = big.MeasureString(notice.Title);
        float titleScale = MathF.Min(k, inner / title.X), titleH = title.Y * titleScale;
        var lines = BenchmarkMenuLayout.Wrap(notice.Message, inner, s => small.MeasureString(s).X * textScale).ToArray();
        float lineH = small.LineSpacing * textScale + 4f;
        float buttonH = small.LineSpacing * textScale + 16f * k;
        bool buttons = notice.Actions.Count > 0;
        float panelH = 2f * pad + titleH + gap + lines.Length * lineH + (buttons ? 2f * gap + buttonH + small.LineSpacing * k + gap : 0f);
        float y = (h - panelH) / 2f;
        var accent = notice.Failed ? Alarm : Calm;

        var fills = new List<ScreenFill>
        {
            new(new RectangleF(x, y, panelW, panelH), Plate, "panel"),
            new(new RectangleF(x, y, panelW, 3f), accent, "border.top"),
            new(new RectangleF(x, y + panelH - 1f, panelW, 1f), accent, "border.bottom"),
            new(new RectangleF(x, y, 1f, panelH), accent, "border.left"),
            new(new RectangleF(x + panelW - 1f, y, 1f, panelH), accent, "border.right"),
        };
        var rows = new List<PanelTextRow>();
        void Text(string id, string text, float at, bool large, float scale, Color ink, ScreenInkRole role)
        {
            var size = (large ? big : small).MeasureString(text) * scale;
            var position = new Vector2(MathF.Round((w - size.X) / 2f), MathF.Round(at));
            rows.Add(new(id, text, position, new RectangleF(position.X, position.Y, size.X, size.Y), large, scale, ink, role, false, false));
        }

        float cursor = y + pad;
        Text("reconnect.title", notice.Title, cursor, true, titleScale, accent, notice.Failed ? ScreenInkRole.Warning : ScreenInkRole.Title);
        cursor += titleH + gap;
        foreach (string line in lines)
        {
            Text("reconnect.message", line, cursor, false, textScale, Body, ScreenInkRole.Body);
            cursor += lineH;
        }
        if (buttons)
        {
            cursor += gap;
            int count = notice.Actions.Count;
            float buttonW = MathF.Min(230f * k, (inner - (count - 1) * gap) / count);
            float left = (w - (count * buttonW + (count - 1) * gap)) / 2f;
            for (int i = 0; i < count; i++)
            {
                string label = ReconnectNotice.Label(notice.Actions[i]);
                var box = new RectangleF(MathF.Round(left + i * (buttonW + gap)), MathF.Round(cursor), MathF.Round(buttonW), MathF.Round(buttonH));
                var size = small.MeasureString(label);
                float scale = MathF.Min(textScale, (buttonW - 12f) / size.X);
                bool on = i == selected;
                fills.Add(new(box, on ? Selected : Button, "button"));
                fills.Add(new(new RectangleF(box.X, box.Y + box.Height - 2f, box.Width, 2f), on ? accent : Muted, "button.edge"));
                rows.Add(new($"reconnect.{notice.Actions[i]}", label,
                    new Vector2(MathF.Round(box.X + (box.Width - size.X * scale) / 2f), MathF.Round(box.Y + (box.Height - size.Y * scale) / 2f)),
                    box, false, scale, on ? Color.White : Body, ScreenInkRole.Body, on, true));
            }
            cursor += buttonH + gap;
            Text("reconnect.hint", count > 1 ? "Left / Right to choose, Enter to confirm" : "Esc", cursor, false, k, Muted, ScreenInkRole.Dim);
        }
        return new ScreenPanelFrame(viewport, Family, new RectangleF(x, y, panelW, panelH), fills, rows,
            new ScreenInks(accent, Body, Muted, Alarm));
    }

    /// <summary>The action under a point, or -1.</summary>
    public static int Hit(in ScreenPanelFrame frame, float x, float y)
    {
        int index = 0;
        foreach (var row in frame.Rows)
        {
            if (!row.Control) continue;
            if (x >= row.Rect.X && x < row.Rect.X + row.Rect.Width && y >= row.Rect.Y && y < row.Rect.Y + row.Rect.Height) return index;
            index++;
        }
        return -1;
    }
}
