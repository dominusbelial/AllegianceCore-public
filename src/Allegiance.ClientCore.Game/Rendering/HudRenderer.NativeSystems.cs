using Allegiance.ClientCore.MonoGame.Flight;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

public partial class HudRenderer
{
    // ── CH1: the SYSTEMS list of the Classic HUD ────────────────────────────
    // The original has no such list in view: it shows weapons, their keys and their state in the inventory pane (F4,
    // SideBottomRight(-36,40), dialog.mdl:5387). While that pane is closed, the port's list stands in its place, in its art and font. The
    // pane itself takes the place over, as it takes over the port's list in the other skins.

    private bool NativeSystemsShown(HudModel model) => HudInk.NativePlaces && _inventoryTextures is { AllLoaded: true }
        && model.InstrumentsVisible && model.Telemetry?.WeaponSystems is { Count: > 0 }
        && !(model.Context.InventoryVisible && model.Context.InventoryPane is { Rows.Count: > 0 });

    private void ReserveNativeSystems(HudModel model, Viewport viewport)
    {
        if (NativeSystemsShown(model))
            Layout.Reserve(InventoryPaneLayout.ReserveRect(model.Telemetry!.Value.WeaponSystems!.Count, viewport.Width, viewport.Height));
    }

    /// <summary>False when the art or the place is not there; then the port's list draws, in classic colours.</summary>
    private bool DrawNativeSystems(IReadOnlyList<WeaponStatusRow> rows, Viewport viewport)
    {
        if (!HudInk.NativePlaces || _inventoryTextures is not { AllLoaded: true } art) return false;
        float s = InventoryPaneLayout.Scale(viewport.Height);
        float left = InventoryPaneLayout.LeftX(viewport.Width, viewport.Height), top = InventoryPaneLayout.TopY(rows.Count, viewport.Width, viewport.Height);
        float width = InventoryPaneLayout.LineWidth * s, cap = InventoryPaneLayout.CapHeight * s, line = InventoryPaneLayout.RowHeight * s;
        // Whole pixels from one row to the next, so that no line shows between them.
        Rectangle Part(float from, float to) => new((int)MathF.Round(left), (int)MathF.Round(from), (int)MathF.Round(width),
            (int)MathF.Round(to) - (int)MathF.Round(from));
        float y = top + cap;
        _sb.Draw(art.Top!, Part(top, y), Color.White);
        foreach (var _ in rows) { _sb.Draw(art.Line!, Part(y, y + line), Color.White); y += line; }
        _sb.Draw(art.Bottom!, Part(y, y + cap), Color.White);

        var (font, scale) = HudFont(NativeFont.SmallFont, s);
        float text = font.LineSpacing * scale;
        y = top + cap;
        for (int i = 0; i < rows.Count; i++, y += line)
        {
            var row = rows[i];
            if (art.WeaponIcon is { } icon)
                _sb.Draw(icon, new Vector2(left + InventoryPaneLayout.IconX * s, y + (line - icon.Height * s) / 2f), null, Color.White, 0f,
                    Vector2.Zero, s, SpriteEffects.None, 0f);
            float at = y + (line - text) / 2f;
            float nameRoom = (InventoryPaneLayout.StatsX - InventoryPaneLayout.KeyX - 4f) * s;
            RenderText(font, FitText(font, HudFormat.Printable(row.Name), nameRoom, scale), new(left + InventoryPaneLayout.KeyX * s, at),
                Color.White, scale);
            var (tag, color) = StatusTag(row.Status);
            string status = row.ConsumesAmmo ? HudStringCache.WeaponStatus(row.Ammo, row.CapacityAmmo, true, tag) : tag;
            float room = (InventoryPaneLayout.LineWidth - InventoryPaneLayout.StatsX - 5f) * s;
            // Full strength is in the AMMO gauge and the pane too; what is left must stay readable.
            if (row.ConsumesAmmo && InventoryPaneLayout.FitFontScale(status, room, font, scale) < 0.8f)
                status = HudStringCache.WeaponAmmo(row.Ammo, tag);
            RenderText(font, status, new(left + InventoryPaneLayout.StatsX * s, at), color,
                scale * InventoryPaneLayout.FitFontScale(status, room, font, scale));
        }
        return true;
    }
}
