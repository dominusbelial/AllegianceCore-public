using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// P1042 — a screen skin's re-ink of the native-layout docked shop. Colours only: rows,
/// geometry and transactions are unchanged, and Classic/Modern pass null (the existing
/// constants).
/// </summary>
public readonly record struct DockedScreenPalette(Color PanelBg, Color PanelBorder,
    Color TitleColor, Color SectionColor, Color InfoColor, Color ItemColor,
    Color HighlightColor, Color MutedColor, Color HintColor, Color FitColor, Color NoFitColor);

/// <summary>
/// P268 — draws the docked/hangar loadout screen: a dark fullscreen backdrop
/// with a translucent panel listing the current ship, the buyable shop list and
/// the pending loadout, laid out by <see cref="ShopLayout"/>.
///
/// <para>Conventions mirror <see cref="ScoreboardOverlayRenderer"/> /
/// <see cref="HelpOverlayRenderer"/>: it begins/ends its own
/// <see cref="SpriteBatch"/> session, draws a translucent panel with a coloured
/// border, and every drawn string is pure ASCII (produced by
/// <see cref="ShopLayout"/>). Drawn as the docked replacement view (over the
/// stationary ship's scene).</para>
///
/// <para><b>Scrolling.</b> The full real core offers ~447 hulls + parts, far more
/// than fits a 1080p panel, so the contiguous shop-item run is rendered as a
/// <em>viewport window</em> centred on the cursor row while the fixed rows
/// around it (title, current ship, shop header, pending loadout) stay pinned.
/// This keeps the pending-loadout feedback always visible while navigating a
/// long list.</para>
/// </summary>
public sealed class DockedScreenRenderer
{
    private readonly SpriteBatch _sb;
    private readonly Texture2D _white;
    private readonly SpriteFont _smallPort;
    private SpriteFont _small => HudInk.Font(_smallPort);   // CH1
    private readonly SpriteFont _bigPort;
    private SpriteFont _big => HudInk.Font(_bigPort);   // CH1

    private static readonly HudInk PanelBg = new(0.030f, 0.042f, 0.058f, 0.96f);
    private static readonly HudInk PanelBorder = new(0.90f, 0.62f, 0.22f);
    private static readonly HudInk TitleColor = new(1.00f, 0.85f, 0.45f);
    private static readonly HudInk SectionColor = new(0.55f, 0.85f, 1.00f);
    private static readonly HudInk InfoColor = new(0.95f, 0.97f, 0.98f);
    private static readonly HudInk ItemColor = new(0.88f, 0.93f, 0.92f);
    private static readonly HudInk HighlightColor = new(0.62f, 1.00f, 0.80f);
    private static readonly HudInk MutedColor = new(0.45f, 0.48f, 0.52f);
    private static readonly HudInk HintColor = new(0.62f, 0.66f, 0.70f);
    private static readonly Color FitColor = new(0.42f, 1.00f, 0.55f);
    private static readonly HudInk NoFitColor = new(1.00f, 0.45f, 0.42f);

    /// <summary>P1042 — the Classic/Modern panel inks (unchanged values).</summary>
    public static DockedScreenPalette NativePalette => new(PanelBg, PanelBorder, TitleColor,
        SectionColor, InfoColor, ItemColor, HighlightColor, MutedColor, HintColor, FitColor, NoFitColor);

    /// <summary>The active skin's re-ink; the native palette unless a caller passes one.</summary>
    private DockedScreenPalette _palette = NativePalette;

    private const float Padding = 22f;
    private const float LineGap = 2f;
    private const int MaxVisibleItems = 22;   // viewport window for the shop list

    /// <summary>P495 — the translucent full-screen backdrop alpha used by the
    /// investment pane so the tactical radar's asteroid build-spot highlight
    /// (native <c>SetInvestAsteroid</c>) shows through in the panel margins while
    /// the player browses station-type investments — the faithful-native "see the
    /// build rocks behind the purchases screen" behaviour. The shop and teleport
    /// panes keep the near-opaque default.</summary>
    public const float InvestBackdropAlpha = 0.52f;

    /// <summary>P803 — the loadout screen's board-state text (native
    /// BoardTextImage, dialog.mdl:2104-2112 + :5432-5433, ofInLoadout):
    /// SwitchImage over BoardState — 1 draws medVerdana side-coloured
    /// "Observer of <carrier>" (ObserverTextImage, :2086-2093), 2 draws
    /// "Turret of <carrier>" (TurretTextImage, :2096-2103). The companion
    /// InTurretPaneImage (hangarinturretbmp, state 2 only) is drawn as the
    /// port's [IN TURRET] badge — a port presentation of the same state.
    /// BoardState comes from the same client state the flight HUD's
    /// "Turret of:" block reads (console.cpp:797-804). Null = not boarded.</summary>
    public void DrawBoardText(Vector2 centerTop, int boardState, string carrierName, Color sideColor)
    {
        string prefix = boardState == 2 ? "Turret of " : "Observer of ";
        var pos = new Vector2(centerTop.X - _big.MeasureString(prefix + carrierName).X / 2f, centerTop.Y);
        // Its own batch, like every other pass of this renderer (the boarded
        // loadout view crashed: DrawString outside Begin/End).
        _sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend);
        _sb.DrawString(_big, prefix + carrierName, pos, sideColor);
        if (boardState == 2)
        {
            string badge = "[IN TURRET]";
            var bpos = new Vector2(centerTop.X + 120f - _small.MeasureString(badge).X / 2f, centerTop.Y + 4f);
            _sb.DrawString(_small, badge, bpos, new Color(1f, 0.85f, 0.45f));
        }
        _sb.End();
    }

    public DockedScreenRenderer(SpriteBatch spriteBatch, Texture2D whitePixel,
        SpriteFont small, SpriteFont big)
    {
        _sb = spriteBatch;
        _white = whitePixel;
        _smallPort = small;
        _bigPort = big;
    }

    /// <summary>Draw the docked screen for the given <see cref="ShopLayout"/> rows,
    /// plus (when supplied) a right-side detail panel of
    /// <see cref="PartInfoLayout"/> rows for the highlighted shop item. When
    /// <paramref name="money"/> is non-null (P442 — the local player's wallet is
    /// known), a small always-visible "MONEY $X" readout is drawn in the
    /// bottom-left, mirroring the flight HUD's money line.</summary>
    public void Draw(Viewport viewport, IReadOnlyList<ShopLayout.Row> rows,
        IReadOnlyList<ShopLayout.Row>? detailRows = null, int? money = null,
        float backdropAlpha = 0.985f, float footerHeight = 0f, bool splitDetailPanels = false,
        Texture2D? creditBox = null, bool nativeMoneyPanel = false,
        DockedScreenPalette? palette = null)
    {
        _palette = palette ?? NativePalette;
        float w = viewport.Width;
        float h = viewport.Height;

        // Split the contiguous shop-item run (Kind.Item) out so we can viewport it.
        int itemStart = -1, itemEnd = -1;
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i].Kind == ShopLayout.Kind.Item)
            {
                if (itemStart < 0) itemStart = i;
                itemEnd = i;
            }
        }
        int cursorItem = -1;
        if (itemStart >= 0)
        {
            for (int i = itemStart; i <= itemEnd; i++)
                if (rows[i].Highlight) { cursorItem = i; break; }
        }
        int itemCount = itemStart < 0 ? 0 : itemEnd - itemStart + 1;

        float lineH = _small.LineSpacing + LineGap;

        // Height cost of every line at a given item-window size `vis` (items are
        // the only variable part). Used to pick the largest item window that lets
        // the WHOLE panel (title..current ship..shop header..items..pending) fit.
        float HeightFor(int vis)
        {
            float y = 0f;
            for (int i = 0; i < rows.Count; i++)
            {
                if (i >= itemStart && i <= itemEnd) { if (vis-- > 0) y += lineH; }
                else y += rows[i].Kind == ShopLayout.Kind.Blank ? LineGap : lineH;
            }
            return 2f * Padding + y - LineGap;
        }

        int vis = Math.Min(MaxVisibleItems, itemCount);
        float maxHeight = (h - footerHeight) * 0.94f;
        while (vis > 0 && HeightFor(vis) > maxHeight) vis--;
        vis = Math.Max(1, vis);

        // Centre the window on the cursor row (or the first item if no cursor).
        int from = itemStart < 0 ? 0 : itemStart;
        int to = itemEnd < 0 ? -1 : itemEnd;
        if (itemStart >= 0)
        {
            int baseIdx = cursorItem >= 0 ? cursorItem : itemStart;
            from = Math.Clamp(baseIdx - vis / 2, itemStart, Math.Max(itemStart, itemEnd - vis + 1));
            to = from + vis - 1;
        }

        // Panel width fits the widest row; height fits the visible lines exactly.
        float maxLine = 0f;
        foreach (var r in rows)
            if (r.Kind != ShopLayout.Kind.Blank)
                maxLine = MathF.Max(maxLine, _small.MeasureString(r.Text).X);
        float panelW = MathF.Min(maxLine + 2f * Padding, w * (splitDetailPanels && detailRows is { Count: > 0 } ? 0.62f : 0.96f));
        float panelH = HeightFor(vis);

        float panelX = 26f;
        float panelY = MathF.Max(12f, (h - footerHeight - panelH) / 2f);

        _sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend);
        try
        {
            // P495 — the investment pane draws a translucent backdrop
            // (backdropAlpha &lt; 1) so the radar's asteroid build-spot highlight
            // shows through in the panel margins; other panes keep the near-opaque
            // default (Backdrop).
            var backdrop = new Color(0.010f, 0.014f, 0.019f, Math.Clamp(backdropAlpha, 0f, 1f));
            FillRect(0, 0, w, h, backdrop);
            FillRect(panelX, panelY, panelW, panelH, _palette.PanelBg);
            OutlineRect(panelX, panelY, panelW, panelH, _palette.PanelBorder);
            FillRect(panelX, panelY, panelW, 3f, _palette.PanelBorder);   // top accent edge

            float y = panelY + Padding;
            for (int i = 0; i < rows.Count; i++)
            {
                // Skip rows outside the item viewport.
                if (i >= itemStart && i <= itemEnd && (i < from || i > to)) continue;
                var r = rows[i];
                if (r.Kind == ShopLayout.Kind.Blank) { y += LineGap; continue; }
                Color c = ColorFor(r);
                Draw(r.Text, new Vector2(panelX + Padding, y), c,
                    MathF.Min(1f, (panelW - 2f * Padding) / MathF.Max(1, _small.MeasureString(r.Text).X)));
                y += lineH;
            }

            if (detailRows is { Count: > 0 })
                DrawDetailPanel(w, h - footerHeight, panelX, panelY, panelW, panelH, detailRows, splitDetailPanels);

            // HUD-10 — the investment pane draws the native creditbox art
            // (<c>moneyPane</c>, dialog.mdl:1885-1908) at the
            // MergedInvestmentsPaneImage anchor (SideRight(-490,-265) + (33,0),
            // dialog.mdl:5368,5200). The P442 bottom-left text readout remains
            // for the shop/teleport panes, where native has no moneyPane.
            if (nativeMoneyPanel && money is { } credit)
            {
                int mx = MoneyCreditsLayout.Left((int)w), my = MoneyCreditsLayout.Top((int)h);
                if (creditBox is not null)
                    _sb.Draw(creditBox, new Rectangle(mx, my,
                        MoneyCreditsLayout.ArtWidth, MoneyCreditsLayout.ArtHeight), Color.White);
                else
                {
                    FillRect(mx, my, MoneyCreditsLayout.ArtWidth, MoneyCreditsLayout.ArtHeight, _palette.PanelBg);
                    OutlineRect(mx, my, MoneyCreditsLayout.ArtWidth, MoneyCreditsLayout.ArtHeight, _palette.PanelBorder);
                }
                string value = MoneyCreditsLayout.Value(credit);
                var asz = _small.MeasureString(value);
                Draw(value, new Vector2(mx + MoneyCreditsLayout.ValueLeft
                        + (MoneyCreditsLayout.ValueWidth - asz.X) / 2f,
                        my + MoneyCreditsLayout.ValueTop), Color.White);
                var lsz = _small.MeasureString(MoneyCreditsLayout.Label);
                Draw(MoneyCreditsLayout.Label, new Vector2(mx + MoneyCreditsLayout.LabelLeft
                        + (MoneyCreditsLayout.LabelWidth - lsz.X) / 2f,
                        my + MoneyCreditsLayout.LabelTop), Color.White);
            }
            else if (money is { } m)
            {
                string val = HudFormat.FormatMoney(m);
                var vsz = _small.MeasureString(val);
                float mx = 26f, my = h - footerHeight - vsz.Y - 18f;
                Draw("MONEY", new Vector2(mx, my - _small.MeasureString("MONEY").Y - 2f), _palette.MutedColor);
                Draw(val, new Vector2(mx, my), _palette.InfoColor);
            }
        }
        finally
        {
            _sb.End();
        }
    }

    /// <summary>Draw a P276 part-info/connector-compat panel to the right of the
    /// main shop panel, sharing the caller's SpriteBatch session.</summary>
    private void DrawDetailPanel(float w, float h,
        float panelX, float panelY, float panelW, float panelH,
        IReadOnlyList<ShopLayout.Row> rows, bool splitDetailPanels)
    {
        float lineH = _small.LineSpacing + LineGap;

        // Panel sized to its own rows (width = widest line, height = all lines).
        float maxLine = 0f, totalH = 0f;
        foreach (var r in rows)
        {
            if (r.Kind == ShopLayout.Kind.Blank) { totalH += LineGap; continue; }
            totalH += lineH;
            maxLine = MathF.Max(maxLine, _small.MeasureString(r.Text).X);
        }
        if (totalH <= 0f) return;
        float dw = MathF.Min(maxLine + 2f * Padding, splitDetailPanels ? MathF.Max(100f, w * 0.985f - panelX - panelW - 18f) : w * 0.94f);
        float dh = MathF.Min(totalH + 2f * Padding - LineGap, h * 0.94f);

        // To the right of the main panel, shifted left if it would run off-screen.
        float dx = panelX + panelW + 18f;
        if (dx + dw > w * 0.985f) dx = MathF.Max(panelX, w * 0.985f - dw);
        float dy = MathF.Max(12f, (h - dh) / 2f);

        FillRect(dx, dy, dw, dh, _palette.PanelBg);
        OutlineRect(dx, dy, dw, dh, _palette.PanelBorder);
        FillRect(dx, dy, dw, 3f, _palette.PanelBorder);

        float y = dy + Padding;
        foreach (var r in rows)
        {
            if (r.Kind == ShopLayout.Kind.Blank) { y += LineGap; continue; }
            Draw(r.Text, new Vector2(dx + Padding, y), ColorFor(r),
                MathF.Min(1f, (dw - 2f * Padding) / MathF.Max(1, _small.MeasureString(r.Text).X)));
            y += lineH;
        }
    }

    private Color ColorFor(ShopLayout.Row r) => r.Kind switch
    {
        ShopLayout.Kind.Title => _palette.TitleColor,
        ShopLayout.Kind.Hint => _palette.HintColor,
        ShopLayout.Kind.Section => _palette.SectionColor,
        ShopLayout.Kind.Item => r.Greyed ? _palette.MutedColor : r.Highlight ? _palette.HighlightColor : _palette.ItemColor,
        ShopLayout.Kind.Muted => _palette.MutedColor,
        ShopLayout.Kind.HighlightFit => _palette.FitColor,
        ShopLayout.Kind.HighlightNoFit => _palette.NoFitColor,
        _ => _palette.InfoColor,
    };

    private void Draw(string text, Vector2 pos, Color color, float scale = 1f) =>
        _sb.DrawString(_small, text, pos, color, 0f, Vector2.Zero, scale,
            SpriteEffects.None, 0f);

    private void FillRect(float x, float y, float w, float h, Color color) =>
        _sb.Draw(_white, new Rectangle((int)MathF.Round(x),
            (int)MathF.Round(y), (int)MathF.Round(w), (int)MathF.Round(h)), color);

    private void OutlineRect(float x, float y, float w, float h, Color color)
    {
        FillRect(x, y, w, 1f, color);
        FillRect(x, y + h - 1f, w, 1f, color);
        FillRect(x, y, 1f, h, color);
        FillRect(x + w - 1f, y, 1f, h, color);
    }
}
