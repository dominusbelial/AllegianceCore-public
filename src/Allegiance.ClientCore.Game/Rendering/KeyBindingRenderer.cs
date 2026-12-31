using System;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// P625 - renders the in-game rebind popup (native's InputMapPopup,
/// WinTrek/trekinput.cpp:1631+, cleaned/native-styled: the command list with
/// each command's current key, a selection cursor, a "press a new key" capture
/// banner, a conflict warning with a swap offer, and a reset-to-defaults
/// prompt). The popup reads the LIVE <see cref="ActionMap"/>, so every change
/// made here is immediately reflected in the help overlay.
///
/// Rendering conventions mirror <see cref="HelpOverlayRenderer"/> (own
/// SpriteBatch session, translucent panel + teal border, ASCII-only strings).
/// </summary>
public sealed class KeyBindingRenderer
{
    private readonly SpriteBatch _sb;
    private readonly Texture2D _white;
    private readonly SpriteFont _smallPort;
    private SpriteFont _small => HudInk.Font(_smallPort);   // CH1
    private readonly KeyBindingController _ctl;

    private static readonly HudInk PanelBg = new(0.012f, 0.028f, 0.038f, 0.96f);
    private static readonly HudInk PanelBorder = new(0.16f, 0.42f, 0.40f);
    private static readonly HudInk HeaderColor = new(0.42f, 0.94f, 0.88f);
    private static readonly HudInk GroupTitleColor = new(0.50f, 0.90f, 0.78f);
    private static readonly HudInk KeyColor = new(1.00f, 0.90f, 0.55f);
    private static readonly HudInk DescColor = new(0.85f, 0.93f, 0.92f);
    private static readonly HudInk SelBg = new(0.06f, 0.30f, 0.28f, 0.55f);
    private static readonly HudInk WarnColor = new(1.00f, 0.62f, 0.30f);
    private static readonly HudInk NoteColor = new(0.58f, 0.74f, 0.72f);

    public const float RowHeight = 20f;
    private const float Padding = 18f;

    public KeyBindingRenderer(SpriteBatch spriteBatch, Texture2D whitePixel,
        SpriteFont small, KeyBindingController ctl)
    {
        _sb = spriteBatch;
        _white = whitePixel;
        _smallPort = small;
        _ctl = ctl;
    }

    /// <summary>Draw the rebind popup for the current viewport.</summary>
    public void Draw(Viewport viewport)
    {
        float w = viewport.Width;
        float h = viewport.Height;
        float panelW = w * 0.72f;
        float panelH = h * 0.90f;
        float panelX = (w - panelW) / 2f;
        float panelY = (h - panelH) / 2f;
        float innerX = panelX + Padding;
        float innerTop = panelY + 52f;
        float innerBottom = panelY + panelH - 46f;

        _sb.BeginPage(SpriteSortMode.Deferred, BlendState.AlphaBlend);
        try
        {
            FillRect(panelX, panelY, panelW, panelH, PanelBg);
            OutlineRect(panelX, panelY, panelW, panelH, PanelBorder);
            FillRect(panelX, panelY, panelW, 2f, PanelBorder);

            // Header: title + contextual instruction, then the P941/P949 layout
            // preset on its own line. P949 — the native preset's honest name
            // ("Classic Allegiance (stock map: mouse/joystick steering)") is long
            // enough that appending it to the phase title would overflow a
            // 800x480 window, so it gets its own centred line here.
            string title = PhaseHeader();
            var hs = _small.MeasureString(title);
            Draw(title, new Vector2((w - hs.X) / 2f, panelY + 8f), HeaderColor, 1f);
            string preset = "PRESET: " + _ctl.LayoutName.ToUpperInvariant();
            var ps = _small.MeasureString(preset);
            Draw(preset, new Vector2((w - ps.X) / 2f, panelY + 28f), HeaderColor, 1f);

            // -- scrollable command list ------------------------------------
            // Precompute display rows: a category header row per category change,
            // then one row per action. This keeps header/scroll accounting exact.
            var rows = new System.Collections.Generic.List<(bool Header, string? Action)>();
            string? lastCategory = null;
            foreach (var action in _ctl.Actions)
            {
                string cat = _ctl.DefinitionOf(action).Category;
                if (cat != lastCategory) { rows.Add((true, cat)); lastCategory = cat; }
                rows.Add((false, action));
            }
            int selRow = -1;
            for (int i = 0; i < rows.Count; i++)
                if (!rows[i].Header && rows[i].Action == _ctl.CurrentAction) { selRow = i; break; }

            float column = KeyColumn(_small, _ctl);
            int visRows = Math.Max(1, (int)MathF.Floor((innerBottom - innerTop) / RowHeight));
            int firstRow = Math.Max(0, selRow - visRows / 2);
            for (int i = firstRow; i < Math.Min(firstRow + visRows, rows.Count); i++)
            {
                float ry = innerTop + (i - firstRow) * RowHeight;
                if (rows[i].Header)
                {
                    Draw(rows[i].Action!, new Vector2(innerX, ry), GroupTitleColor, 1f);
                    continue;
                }
                string action = rows[i].Action!;
                if (i == selRow)
                    FillRect(innerX - 4f, ry, panelW - 2f * Padding + 8f, RowHeight - 2f, SelBg);
                Draw(_ctl.TitleOf(action), new Vector2(innerX, ry), DescColor, 1f);
                // P941 — the label carries the mouse/wheel binding too
                // (native mouseButtonCommandMap, defaultinputmap.mdl:109-116).
                var label = _ctl.Map.LabelOf(action);
                var kl = _small.MeasureString(label);
                Draw(label, new Vector2(innerX + column, ry), KeyColor, 1f);
                Draw(Description(_small, _ctl.ExplanationOf(action), panelX + panelW - Padding - (innerX + column + kl.X + 16f)),
                    new Vector2(innerX + column + kl.X + 16f, ry), NoteColor, 0.82f);
            }

            // Footer: phase message + nav hint.
            DrawFooter(panelX, panelY, panelH, w);
        }
        finally
        {
            _sb.End();
        }
    }

    private string PhaseHeader() => _ctl.Phase switch
    {
        KeyBindPhase.Browse =>
            "CONTROLS - pick a command, press Enter to rebind (Esc closes)",
        KeyBindPhase.Capture =>
            $"REBIND {_ctl.TitleOf(_ctl.CapturingAction!)} - press the new key (Esc cancels)",
        KeyBindPhase.Conflict => "CONFLICT - that key is taken",
        KeyBindPhase.ConfirmReset => "RESET KEY BINDINGS",
        _ => "CONTROLS",
    };

    /// <summary>What the keys do, in fewer words where the long line would leave the panel.</summary>
    public static string Hint(SpriteFont small, float room)
    {
        string[] lines =
        [
            "Up/Down = move   Enter = pick   P = layout preset   R = reset to defaults   Space = OK (save)   Esc = cancel (discard)",
            "Up/Down = move   Enter = pick   P = preset   R = reset   Space = OK   Esc = cancel",
            "Enter = pick  P = preset  R = reset  Space = OK  Esc = cancel",
        ];
        // Both screens centre the line at its full width and draw it at 0.9.
        return Array.Find(lines, line => small.MeasureString(line).X <= room) ?? lines[^1];
    }

    /// <summary>LA1 — where the keys stand: right of the longest name, so that no name runs into its key.</summary>
    public static float KeyColumn(SpriteFont small, KeyBindingController ctl)
    {
        float column = 330f;
        foreach (string action in ctl.Actions) column = MathF.Max(column, small.MeasureString(ctl.TitleOf(action)).X + 14f);
        return column;
    }

    /// <summary>An explanation as far as it fits into the panel; it is drawn at <see cref="DescriptionScale"/>.</summary>
    public static string Description(SpriteFont small, string text, float room)
        => ChatLineTruncationCache.FitToWidth(text, room, t => small.MeasureString(t).X * DescriptionScale);

    public const float DescriptionScale = 0.82f;

    private void DrawFooter(float panelX, float panelY, float panelH, float w)
    {
        string msg = _ctl.Message;
        float my = panelY + panelH - 20f;
        var sz = _small.MeasureString(msg);
        // Centre the message; color it amber when it is a warning/prompt.
        bool warn = _ctl.Phase is KeyBindPhase.Conflict or KeyBindPhase.ConfirmReset;
        Draw(msg, new Vector2((w - sz.X) / 2f, my), warn ? WarnColor : NoteColor, 1f);

        string hint = Hint(_small, w * 0.72f - 2f * Padding);
        var hz = _small.MeasureString(hint);
        Draw(hint, new Vector2((w - hz.X) / 2f, panelY + panelH - 40f), NoteColor, 0.9f);
    }

    private void Draw(string text, Vector2 pos, Color color, float scale) =>
        _sb.Text(_small, text, pos, color, 0f, Vector2.Zero, scale,
            SpriteEffects.None, 0f);

    private void FillRect(float x, float y, float w, float h, Color color) =>
        _sb.Draw(_white, new Rectangle((int)MathF.Round(x), (int)MathF.Round(y),
            (int)MathF.Round(w), (int)MathF.Round(h)), color);

    private void OutlineRect(float x, float y, float w, float h, Color color)
    {
        FillRect(x, y, w, 1f, color);
        FillRect(x, y + h - 1f, w, 1f, color);
        FillRect(x, y, 1f, h, color);
        FillRect(x + w - 1f, y, 1f, h, color);
    }
}
