using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// P262 — draws the real game-over result screen: a large, centred,
/// high-contrast panel over the frozen scene announcing the winner and the
/// <em>real</em> reason text from the wire, exactly the "why did everything
/// just stop" answer the mission-end previously hid (before this the client
/// only played a sound and set a flag — <c>Game1</c>).
///
/// Text is supplied already-resolved by <see cref="GameOverPanelInfo.From"/>
/// from the live <c>FM_S_GAME_OVER(62)</c> snapshot — never a hardcoded
/// placeholder. Lay out here, derive there.
///
/// <para>P752 — the panel now carries native's two sortable result tables
/// (<c>gameoverscreen.cpp:840-1009</c>): the per-SIDE totals table and the
/// per-player results table, both built by the pure
/// <see cref="GameOverTablesLayout"/> and both with clickable column headers
/// (first click sorts ascending — low values on top — second click reverses). The header hit
/// rectangles of the last draw are exposed via
/// <see cref="LastSideHeaderRects"/>/<see cref="LastPlayerHeaderRects"/> so
/// Game1's click routing hits exactly what was painted.</para>
/// </summary>
public sealed class GameOverScreenRenderer
{
    private readonly SpriteBatch _sb;
    private readonly Texture2D _white;
    private readonly SpriteFont _smallPort;
    private SpriteFont _small => HudInk.Font(_smallPort);   // CH1
    private readonly SpriteFont _bigPort;
    private SpriteFont _big => HudInk.Font(_bigPort);   // CH1

    // High-contrast palette on the teal HUD-accent family: a very dark backdrop
    // panel edged in bright teal, a gold title banner (gold = the starmap's
    // "you are here" highlight color) so the eye lands on it instantly.
    private static readonly HudInk PanelBg = new(0.008f, 0.018f, 0.026f, 0.965f);
    private static readonly HudInk PanelBorder = new(0.24f, 0.72f, 0.66f);
    private static readonly HudInk TopAccent = new(0.32f, 0.96f, 0.86f);
    private static readonly HudInk TitleVictory = new(1.00f, 0.90f, 0.34f);
    private static readonly HudInk TitleDefeat = new(1.00f, 0.58f, 0.48f);
    private static readonly HudInk TitleDraw = new(0.85f, 0.86f, 0.88f);
    private static readonly HudInk WinnerColor = new(0.40f, 0.94f, 0.88f);
    private static readonly HudInk ReasonColor = new(0.94f, 0.97f, 0.96f);
    private static readonly HudInk SubColor = new(0.60f, 0.76f, 0.74f);
    private static readonly HudInk PositionDim = new(0.66f, 0.70f, 0.69f);
    private static readonly HudInk CommanderColor = new(1.00f, 0.93f, 0.55f);

    /// <summary>The two tables plus their sort states, as built by
    /// <see cref="GameOverTablesLayout"/> from the live wire snapshot.</summary>
    public sealed record Tables(
        IReadOnlyList<GameOverTablesLayout.SideRow> SideRows,
        IReadOnlyList<GameOverTablesLayout.PlayerRow> PlayerRows,
        GameOverTablesLayout.SideSort SideSort,
        GameOverTablesLayout.PlayerSort PlayerSort,
        IReadOnlyDictionary<short, Color> SideColors, string? OwnName = null);

    public GameOverScreenRenderer(SpriteBatch spriteBatch, Texture2D whitePixel,
        SpriteFont small, SpriteFont big)
    {
        _sb = spriteBatch;
        _white = whitePixel;
        _smallPort = small;
        _bigPort = big;
    }

    /// <summary>Column-header hit rectangles recorded by the most recent
    /// <see cref="Draw"/>, in column order — Game1's click routing reads these
    /// so a click always lands where the header was painted (native's
    /// button-bar, gameoverscreen.cpp:840-874,922-956).</summary>
    public IReadOnlyList<(GameOverTablesLayout.SideColumn Column, Rectangle Rect)> LastSideHeaderRects { get; private set; } = [];
    public IReadOnlyList<(GameOverTablesLayout.PlayerColumn Column, Rectangle Rect)> LastPlayerHeaderRects { get; private set; } = [];

    /// <summary>First row of the player table that is drawn. The table scrolls inside its panel, as native's list pane does;
    /// <see cref="Draw"/> keeps the value inside the list.</summary>
    public int PlayerListFirst { get; set; }

    /// <summary>Rows of the player table the last <see cref="Draw"/> had room for.</summary>
    public int PlayerListVisible { get; internal set; } = 1;

    /// <summary>Where the last <see cref="Draw"/> put the player table; empty without one.</summary>
    public Rectangle LastPlayerListRect { get; private set; }

    /// <summary>P789 — the native Back button's rect from the most recent
    /// <see cref="Draw"/>, exposed so the additive performance panel (and its
    /// layout tests) can prove it never covers a native control.</summary>
    public Rectangle LastBackButtonRect { get; internal set; }

    /// <summary>The server holds after a single match: draw the button that asks for one more.</summary>
    public bool OfferNewMatch { get; set; }
    public Rectangle LastNewMatchButtonRect { get; internal set; }

    /// <summary>Draw the game-over result panel for the current viewport: the
    /// winner/reason header plus the P752 side-totals and player-results
    /// tables from <paramref name="tables"/> (already sorted by
    /// <see cref="GameOverTablesLayout"/>; the active sort column is
    /// underlined with its direction arrow).
    /// <para>P789 — <paramref name="perf"/> is the ADDITIVE, port-only
    /// performance panel: placed strictly outside the native panel by
    /// <see cref="GameOverPerfPanelLayout"/>; when no safe placement exists it
    /// is not drawn at all, so native controls are never moved or covered.</para></summary>
    public void Draw(Viewport viewport, GameOverPanelInfo info, Tables tables, int? nextMatchSeconds = null,
        GameOverPerfPanel? perf = null)
    {
        float w = viewport.Width;
        float h = viewport.Height;

        // Large, centred, unmissable panel — sized to hold both tables.
        float panelW = System.MathF.Min(w * 0.94f, 1240f);
        float panelH = System.MathF.Min(h * 0.94f, 760f);
        float panelX = (w - panelW) / 2f;
        float panelY = (h - panelH) / 2f;
        const float pad = 30f;

        Color titleColor = info.Outcome switch
        {
            GameOverOutcome.Victory => TitleVictory,
            GameOverOutcome.Defeat  => TitleDefeat,
            _                       => TitleDraw,
        };

        string title = info.Title;
        var tsz = _big.MeasureString(title);
        float titleScale = System.MathF.Min(1f, (panelW - 2f * pad) / tsz.X);
        float titleX = panelX + (panelW - tsz.X * titleScale) / 2f;

        _sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend);
        try
        {
            FillRect(panelX, panelY, panelW, panelH, PanelBg);
            OutlineRect(panelX, panelY, panelW, panelH, PanelBorder, 2f);
            FillRect(panelX, panelY, panelW, 4f, TopAccent);   // bright top edge

            float cursorY = panelY + 18f;
            float bigRow = _big.MeasureString("Mg").Y * titleScale;
            DrawBig(title, new Vector2(titleX, cursorY), titleColor, titleScale);
            cursorY += bigRow + 12f;

            // Winner banner (empty on a draw — nothing to crown).
            if (info.WinnerLine.Length > 0)
            {
                var wsz = _small.MeasureString(info.WinnerLine);
                DrawSmall(info.WinnerLine,
                    new Vector2(panelX + (panelW - wsz.X) / 2f, cursorY), WinnerColor, 1.2f);
                cursorY += _small.MeasureString("Mg").Y * 1.2f + 8f;
            }

            // Preset detail lines arrive in the existing GAME_OVER reason string.
            // Shared by Classic and Modern; each line retains the native reason.
            foreach (string line in info.ReasonLines)
            {
                string reason = Clip(line, panelW - 2f * pad);
                var rsz = _small.MeasureString(reason);
                DrawSmall(reason, new Vector2(panelX + (panelW - rsz.X) / 2f, cursorY), ReasonColor, 1f);
                cursorY += rsz.Y + 6f;
            }

            if (nextMatchSeconds is { } seconds)
            {
                string timer = GameOverPanelInfo.NextMatchTimer(seconds);
                var size = _small.MeasureString(timer);
                DrawSmall(timer, new Vector2(panelX + (panelW - size.X) / 2f, cursorY), WinnerColor, 1f);
                cursorY += size.Y + 6f;
            }

            // ── P752: the side-totals table (native SidePainter) ──────────
            float tableX = panelX + pad;
            float tableW = panelW - 2f * pad;
            if (tables.SideRows.Count > 0)
            {
                cursorY += 6f;
                cursorY = DrawSideTable(tableX, cursorY, tableW, tables);
            }

            // ── P752: the player-results table (native PlayerPainter) ──────
            if (tables.PlayerRows.Count > 0)
            {
                cursorY += 12f;
                DrawPlayerTable(tableX, cursorY, tableW, panelY + panelH - 58f, tables);
            }

            // Footer + Back button at the bottom of the panel.
            FillRect(panelX, panelY + panelH - 52f, panelW, 1f,
                PanelBorder * 0.5f);

            // P481 — Back button (native m_pbuttonBack / OnButtonBack,
            // gameoverscreen.cpp:609-625): the only control on the game-over
            // screen. The port is keyboard-driven, so Backspace triggers it;
            // the button is drawn to match native's on-screen affordance.
            float btnW = 220f, btnH = 30f;
            float btnX = panelX + (panelW - btnW) / 2f + (OfferNewMatch ? btnW / 2f + 10f : 0f);
            float btnY = panelY + panelH - 46f;
            FillRect(btnX, btnY, btnW, btnH, PanelBorder * 0.45f);
            OutlineRect(btnX, btnY, btnW, btnH, TopAccent, 2f);
            string backLabel = "BACK  (BACKSPACE)";
            var backSz = _small.MeasureString(backLabel);
            DrawSmall(backLabel, new Vector2(btnX + (btnW - backSz.X) / 2f, btnY + (btnH - backSz.Y) / 2f),
                TitleVictory, 1f);
            LastBackButtonRect = new Rectangle((int)btnX, (int)btnY, (int)btnW, (int)btnH);
            LastNewMatchButtonRect = Rectangle.Empty;
            if (OfferNewMatch)
            {
                float newX = btnX - btnW - 20f;
                FillRect(newX, btnY, btnW, btnH, PanelBorder * 0.45f);
                OutlineRect(newX, btnY, btnW, btnH, TopAccent, 2f);
                const string newLabel = "PLAY ANOTHER MATCH";
                var newSz = _small.MeasureString(newLabel);
                DrawSmall(newLabel, new Vector2(newX + (btnW - newSz.X) / 2f, btnY + (btnH - newSz.Y) / 2f), TitleVictory, 1f);
                LastNewMatchButtonRect = new Rectangle((int)newX, (int)btnY, (int)btnW, (int)btnH);
            }

            // P789 — the additive performance panel, LAST, strictly outside the
            // native panel and every native hit rect. Hidden (not drawn) when
            // no safe placement exists — it never covers native controls.
            if (perf is { } panel)
            {
                var nativeRect = new Rectangle((int)panelX, (int)panelY, (int)panelW, (int)panelH);
                var protectedRects = new List<Rectangle>(LastSideHeaderRects.Count + LastPlayerHeaderRects.Count + 2)
                {
                    nativeRect, LastBackButtonRect, LastNewMatchButtonRect
                };
                foreach (var (_, rect) in LastSideHeaderRects) protectedRects.Add(rect);
                foreach (var (_, rect) in LastPlayerHeaderRects) protectedRects.Add(rect);
                if (GameOverPerfPanelLayout.Compute(viewport.Width, viewport.Height, nativeRect, protectedRects)
                    is { } perfRect)
                    DrawPerfPanel(perfRect, panel);
            }
        }
        finally
        {
            _sb.End();
        }
    }

    /// <summary>CH1 — the performance panel beside the original's own screen, where there is room for it.</summary>
    internal void DrawPerfBeside(Viewport viewport, Rectangle screen, GameOverPerfPanel perf)
    {
        if (GameOverPerfPanelLayout.Compute(viewport.Width, viewport.Height, screen, [screen]) is not { } rect) return;
        _sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend);
        try { DrawPerfPanel(rect, perf); }
        finally { _sb.End(); }
    }

    /// <summary>P789 — draw the additive performance panel inside its
    /// pre-cleared rect (computed by <see cref="GameOverPerfPanelLayout"/>;
    /// never overlaps a native control).</summary>
    private void DrawPerfPanel(Rectangle rect, GameOverPerfPanel panel)
    {
        FillRect(rect.X, rect.Y, rect.Width, rect.Height, PanelBg);
        OutlineRect(rect.X, rect.Y, rect.Width, rect.Height, PanelBorder, 1.5f);
        FillRect(rect.X, rect.Y, rect.Width, 3f, TopAccent);
        float x = rect.X + 10f;
        float y = rect.Y + 8f;
        float maxW = rect.Width - 20f;
        void Line(string text, Color color, float scale = 1f)
        {
            // The HUD fonts' repertoire is limited (native tables scrub through
            // ScoreboardLayout.AsciiSafe, gameoverscreen.cpp's ASCII panels) —
            // scrub every line the same way before measuring.
            text = ScoreboardLayout.AsciiSafe(text);
            float natural = _small.MeasureString(text).X * scale;
            float fit = natural > maxW ? maxW / natural : 1f;
            DrawSmall(text, new Vector2(x, y), color, scale * fit);
            y += _small.MeasureString("Mg").Y * scale * fit + 3f;
        }
        DrawSmall("PERFORMANCE", new Vector2(x, y), TopAccent, 1f);
        y += _small.MeasureString("Mg").Y + 4f;
        Line(panel.ScoreLine, WinnerColor);
        Line($"FPS {panel.FpsAverage:F1}  low-1pct {panel.FpsOnePercentLow:F1}", ReasonColor);
        Line($"frame ms p50/p95/p99 {panel.FrameP50Ms:F1}/{panel.FrameP95Ms:F1}/{panel.FrameP99Ms:F1}  worst {panel.FrameWorstMs:F0}", SubColor, 0.85f);
        string cpuGpu;
        if (panel.CpuMs is { } cpuMs)
            cpuGpu = $"CPU {cpuMs:F1} ms  GPU {(panel.GpuMs?.ToString("F1") ?? "-")} ms";
        else if (panel.GpuMs is { } gpuMs)
            cpuGpu = $"CPU - ms  GPU {gpuMs:F1} ms";
        else cpuGpu = "CPU/GPU timing unavailable";
        Line(cpuGpu, SubColor, 0.85f);
        Line($"time dilation min {panel.TidiMinPercent:F0} mean {panel.TidiMeanPercent:F0}", SubColor, 0.85f);
        Line($"ships in view mean {panel.ShipsInViewMean:F0}  peak {panel.ShipsInViewPeak}", ReasonColor);
        Line($"players {panel.TotalPlayersPeak}  length {TimeSpan.FromSeconds(panel.MatchSeconds):mm\\:ss}" +
             (panel.ServerTickP95Ms is { } tick ? $"  tick p95 {tick:F1} ms" : ""), SubColor, 0.85f);
        if (panel.Bottleneck.Length > 0) Line(panel.Bottleneck, WinnerColor);
        if (panel.SuggestionAvailable) Line("A: apply suggested settings", SubColor, 0.85f);
    }

    private static readonly string[] SideHeaders =
        ["#", "SIDE", "BK", "BC", "FL", "AR", "K", "D"];
    private static readonly GameOverTablesLayout.SideColumn[] SideHeaderColumns =
    [
        GameOverTablesLayout.SideColumn.Position, GameOverTablesLayout.SideColumn.Name,
        GameOverTablesLayout.SideColumn.BaseKills, GameOverTablesLayout.SideColumn.BaseCaptures,
        GameOverTablesLayout.SideColumn.Flags, GameOverTablesLayout.SideColumn.Artifacts,
        GameOverTablesLayout.SideColumn.Kills, GameOverTablesLayout.SideColumn.Deaths,
    ];

    private float DrawSideTable(float x, float y, float maxWidth, Tables tables)
    {
        const float gap = 14f;
        var widths = new float[SideHeaders.Length];
        for (int c = 0; c < SideHeaders.Length; c++)
            widths[c] = _small.MeasureString(SideHeaders[c]).X;
        foreach (var r in tables.SideRows)
        {
            Stretch(ref widths[0], r.Position.ToString(System.Globalization.CultureInfo.InvariantCulture), _small);
            Stretch(ref widths[1], ScoreboardLayout.AsciiSafe(r.Name), _small);
            Stretch(ref widths[2], r.BaseKills.ToString(System.Globalization.CultureInfo.InvariantCulture), _small);
            Stretch(ref widths[3], r.BaseCaptures.ToString(System.Globalization.CultureInfo.InvariantCulture), _small);
            Stretch(ref widths[4], r.Flags.ToString(System.Globalization.CultureInfo.InvariantCulture), _small);
            Stretch(ref widths[5], r.Artifacts.ToString(System.Globalization.CultureInfo.InvariantCulture), _small);
            Stretch(ref widths[6], r.Kills.ToString(System.Globalization.CultureInfo.InvariantCulture), _small);
            Stretch(ref widths[7], r.Deaths.ToString(System.Globalization.CultureInfo.InvariantCulture), _small);
        }

        var headerRects = new List<(GameOverTablesLayout.SideColumn, Rectangle)>();
        float rowH = _small.MeasureString("Mg").Y + 2f;
        float cx = x;
        for (int c = 0; c < SideHeaders.Length; c++)
        {
            bool active = SideHeaderColumns[c] == tables.SideSort.Column
                && SideHeaderColumns[c] != GameOverTablesLayout.SideColumn.Position;
            DrawSmall(SideHeaders[c], new Vector2(cx, y), active ? WinnerColor : TopAccent, 1f);
            if (active)
            {
                // Underline + direction arrow marks the active sort column.
                FillRect(cx, y + rowH - 3f, widths[c], 2f, WinnerColor);
                DrawSmall(tables.SideSort.Reverse ? "v" : "^", new Vector2(cx + widths[c] + 2f, y), WinnerColor, 0.8f);
            }
            headerRects.Add((SideHeaderColumns[c],
                new Rectangle((int)cx, (int)y, (int)(widths[c] + gap), (int)rowH)));
            cx += widths[c] + gap;
        }
        LastSideHeaderRects = headerRects;

        float rowY = y + rowH + 2f;
        foreach (var r in tables.SideRows)
        {
            cx = x;
            DrawSmall(r.Position.ToString(System.Globalization.CultureInfo.InvariantCulture),
                new Vector2(cx, rowY), r.Position > 1 ? PositionDim : ReasonColor, 1f);
            cx += widths[0] + gap;
            // Native paints the side's name in the side's own colour
            // (gameoverscreen.cpp:277-287).
            Color nameColor = tables.SideColors.TryGetValue(r.SideId, out var sideColor) ? sideColor : ReasonColor;
            DrawSmall(ScoreboardLayout.AsciiSafe(r.Name), new Vector2(cx, rowY), nameColor, 1f);
            cx += widths[1] + gap;
            void Cell(int c, string value)
            {
                DrawSmall(value, new Vector2(cx, rowY), ReasonColor, 1f);
                cx += widths[c] + gap;
            }
            Cell(2, r.BaseKills.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Cell(3, r.BaseCaptures.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Cell(4, r.Flags.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Cell(5, r.Artifacts.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Cell(6, r.Kills.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Cell(7, r.Deaths.ToString(System.Globalization.CultureInfo.InvariantCulture));
            rowY += rowH;
        }
        return rowY + 4f;
    }

    private static readonly string[] PlayerHeaders =
        ["#", "NAME", "RANK", "BK", "BC", "SCORE", "AST", "K", "D", "TIME"];
    private static readonly GameOverTablesLayout.PlayerColumn[] PlayerHeaderColumns =
    [
        GameOverTablesLayout.PlayerColumn.Position, GameOverTablesLayout.PlayerColumn.Name,
        GameOverTablesLayout.PlayerColumn.Rank, GameOverTablesLayout.PlayerColumn.BaseKills,
        GameOverTablesLayout.PlayerColumn.BaseCaptures, GameOverTablesLayout.PlayerColumn.Score,
        GameOverTablesLayout.PlayerColumn.Assists, GameOverTablesLayout.PlayerColumn.Kills,
        GameOverTablesLayout.PlayerColumn.Deaths, GameOverTablesLayout.PlayerColumn.TimePlayed,
    ];

    private void DrawPlayerTable(float x, float y, float maxWidth, float bottom, Tables tables)
    {
        const float gap = 14f;
        var widths = new float[PlayerHeaders.Length];
        for (int c = 0; c < PlayerHeaders.Length; c++)
            widths[c] = _small.MeasureString(PlayerHeaders[c]).X;
        foreach (var r in tables.PlayerRows)
        {
            Stretch(ref widths[0], r.Position.ToString(System.Globalization.CultureInfo.InvariantCulture), _small);
            Stretch(ref widths[1], ScoreboardLayout.AsciiSafe(r.Name), _small);
            Stretch(ref widths[2], ScoreboardLayout.AsciiSafe(r.RankName), _small);
            Stretch(ref widths[3], r.BaseKills.ToString(System.Globalization.CultureInfo.InvariantCulture), _small);
            Stretch(ref widths[4], r.BaseCaptures.ToString(System.Globalization.CultureInfo.InvariantCulture), _small);
            Stretch(ref widths[5], r.Score.ToString(System.Globalization.CultureInfo.InvariantCulture), _small);
            Stretch(ref widths[6], r.Assists.ToString(System.Globalization.CultureInfo.InvariantCulture), _small);
            Stretch(ref widths[7], r.Kills.ToString(System.Globalization.CultureInfo.InvariantCulture), _small);
            Stretch(ref widths[8], r.DeathsOrEjections.ToString(System.Globalization.CultureInfo.InvariantCulture), _small);
            Stretch(ref widths[9], r.TimePlayed, _small);
        }

        var headerRects = new List<(GameOverTablesLayout.PlayerColumn, Rectangle)>();
        float rowH = _small.MeasureString("Mg").Y + 2f;
        float cx = x;
        for (int c = 0; c < PlayerHeaders.Length; c++)
        {
            bool active = PlayerHeaderColumns[c] == tables.PlayerSort.Column
                && PlayerHeaderColumns[c] != GameOverTablesLayout.PlayerColumn.Position;
            DrawSmall(PlayerHeaders[c], new Vector2(cx, y), active ? WinnerColor : TopAccent, 1f);
            if (active)
            {
                FillRect(cx, y + rowH - 3f, widths[c], 2f, WinnerColor);
                DrawSmall(tables.PlayerSort.Reverse ? "v" : "^", new Vector2(cx + widths[c] + 2f, y), WinnerColor, 0.8f);
            }
            headerRects.Add((PlayerHeaderColumns[c],
                new Rectangle((int)cx, (int)y, (int)(widths[c] + gap), (int)rowH)));
            cx += widths[c] + gap;
        }
        LastPlayerHeaderRects = headerRects;

        // Only what fits between the header and the footer; the wheel and the page keys move the window. The own row stays in
        // sight: when it lies outside the window it takes the last line.
        float rowY = y + rowH + 2f;
        int total = tables.PlayerRows.Count;
        PlayerListVisible = ListWindow.Fits(bottom - rowY, rowH);
        PlayerListFirst = ListWindow.Clamp(PlayerListFirst, total, PlayerListVisible);
        LastPlayerListRect = new Rectangle((int)x, (int)y, (int)maxWidth, (int)(bottom - y));
        int last = System.Math.Min(total, PlayerListFirst + PlayerListVisible);
        if (total > PlayerListVisible)
        {
            // Beside the Back button, in the footer; without the keys where the panel is narrow.
            string count = $"{PlayerListFirst + 1}-{last} OF {total}", note = count + "   WHEEL / PAGE UP / PAGE DOWN";
            if (_small.MeasureString(note).X > maxWidth / 2f - (OfferNewMatch ? 240f : 120f)) note = count;
            DrawSmall(note, new Vector2(x, bottom + 18f), SubColor, 1f);
            float track = bottom - rowY, thumb = System.MathF.Max(16f, track * PlayerListVisible / total);
            float at = (track - thumb) * PlayerListFirst / (total - PlayerListVisible);
            FillRect(x + maxWidth - 5f, rowY, 5f, track, PanelBorder * 0.18f);
            FillRect(x + maxWidth - 5f, rowY + at, 5f, thumb, PanelBorder);
        }
        int own = tables.OwnName is { Length: > 0 } me ? IndexOf(tables.PlayerRows, me) : -1;
        for (int i = PlayerListFirst; i < last; i++)
        {
            var r = tables.PlayerRows[i];
            if (i == last - 1 && own >= 0 && PlayerListVisible > 2 && (own < PlayerListFirst || own >= last))
            {
                r = tables.PlayerRows[own];
                FillRect(x, rowY - 2f, cx - x, 1f, PanelBorder);
            }
            if (own >= 0 && ReferenceEquals(r, tables.PlayerRows[own]))
                FillRect(x - 6f, rowY, cx - x + 6f, rowH - 1f, PanelBorder * 0.22f);
            float rowEnd = cx;
            cx = x;
            DrawSmall(r.Position.ToString(System.Globalization.CultureInfo.InvariantCulture),
                new Vector2(cx, rowY), r.Position > 1 ? PositionDim : ReasonColor, 1f);
            cx += widths[0] + gap;
            // Native paints the name in the player's side colour, bold for the
            // commander (gameoverscreen.cpp:117-133). The port has no bold
            // variant of the HUD font, so the commander gets the gold accent.
            Color nameColor = tables.SideColors.TryGetValue(r.SideId, out var sideColor) ? sideColor : ReasonColor;
            if (r.Commander) nameColor = CommanderColor;
            DrawSmall(ScoreboardLayout.AsciiSafe(r.Name), new Vector2(cx, rowY), nameColor, 1f);
            cx += widths[1] + gap;
            DrawSmall(ScoreboardLayout.AsciiSafe(r.RankName), new Vector2(cx, rowY), ReasonColor, 1f);
            cx += widths[2] + gap;
            void Cell(int c, string value)
            {
                DrawSmall(value, new Vector2(cx, rowY), ReasonColor, 1f);
                cx += widths[c] + gap;
            }
            Cell(3, r.BaseKills.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Cell(4, r.BaseCaptures.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Cell(5, r.Score.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Cell(6, r.Assists.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Cell(7, r.Kills.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Cell(8, r.DeathsOrEjections.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Cell(9, r.TimePlayed);
            cx = rowEnd;
            rowY += rowH;
        }
    }

    private static int IndexOf(IReadOnlyList<GameOverTablesLayout.PlayerRow> rows, string name)
    {
        for (int i = 0; i < rows.Count; i++) if (rows[i].Name == name) return i;
        return -1;
    }

    private static void Stretch(ref float width, string text, SpriteFont font)
    {
        var sz = font.MeasureString(text);
        if (sz.X > width) width = sz.X;
    }

    private string Clip(string text, float maxWidth)
    {
        string t = ScoreboardLayout.AsciiSafe(text);
        while (t.Length > 1 && _small.MeasureString(t).X > maxWidth)
            t = t[..^1];
        return t.Length == 0 ? " " : t;
    }

    private void DrawSmall(string text, Vector2 pos, Color color, float scale) =>
        _sb.DrawString(_small, text, pos, color, 0f, Vector2.Zero, scale,
            SpriteEffects.None, 0f);

    private void DrawBig(string text, Vector2 pos, Color color, float scale) =>
        _sb.DrawString(_big, text, pos, color, 0f, Vector2.Zero, scale,
            SpriteEffects.None, 0f);

    private void FillRect(float x, float y, float w, float h, Color color) =>
        _sb.Draw(_white, new Rectangle((int)System.MathF.Round(x),
            (int)System.MathF.Round(y), (int)System.MathF.Round(w),
            (int)System.MathF.Round(h)), color);

    private void OutlineRect(float x, float y, float w, float h, Color color, float thick)
    {
        FillRect(x, y, w, thick, color);
        FillRect(x, y + h - thick, w, thick, color);
        FillRect(x, y, thick, h, color);
        FillRect(x + w - thick, y, thick, h, color);
    }
}
