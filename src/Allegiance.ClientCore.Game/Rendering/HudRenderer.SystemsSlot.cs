using Allegiance.ClientCore.MonoGame.Flight;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

public partial class HudRenderer
{
    /// <summary>
    /// BR1 — in a window lower than this the SYSTEMS list has a fixed place: directly
    /// above the sector map, with tight rows. The full list is placed after all labels
    /// and finds no free place there at 1280x720, so it jumped from side to side and
    /// ended on the AFTERBURNER lines or under the map. Larger windows are as before.
    /// </summary>
    internal const int SystemsSlotBelowHeight = 1000;

    /// <summary>The top right corner (location, bank dial) keeps the rows above this.</summary>
    private const int SystemsSlotTop = 150;

    private Rectangle _systemsSlot;

    /// <summary>Also in large windows. A browser window takes every shape, and in a tall one the list moved with every
    /// asteroid name; the desktop keeps the free placing there.</summary>
    public bool SystemsSlotAlways { get; set; } = OperatingSystem.IsBrowser();

    /// <summary>The place above the map for <paramref name="rows"/> systems, or empty when
    /// the window is large or the rows do not fit.</summary>
    internal static Rectangle SystemsSlot(int rows, int width, int height, float lineSpacing, float scale, bool always = false)
    {
        if (rows <= 0 || height >= SystemsSlotBelowHeight && !always) return Rectangle.Empty;
        float line = MathF.Ceiling(lineSpacing * scale) + 1;
        int panel = (int)MathF.Ceiling(line + rows * SystemsRowHeight(line) + 2);
        float panelW = Math.Min(width * .34f, 380 * Math.Max(1, scale));
        var (_, mapTop, _, _) = MinimapGeometry.CornerPanel(width, height);
        var slot = new Rectangle((int)(width - panelW - 18), (int)mapTop - 8 - panel, (int)panelW, panel);
        return slot.Y < SystemsSlotTop ? Rectangle.Empty : slot;
    }

    // Name, status, then a 3 px bar with 2 px above and 6 px below it.
    private static float SystemsRowHeight(float line) => 2 * line + 11;

    /// <summary>Claimed before any label is placed, so that the labels go around it.</summary>
    protected void ReserveSystemsSlot(HudModel model, Viewport viewport)
    {
        _systemsSlot = Rectangle.Empty;
        if (!model.InstrumentsVisible || model.Telemetry?.WeaponSystems is not { Count: > 0 } rows
            || model.Context.InventoryVisible && model.Context.InventoryPane is { Rows.Count: > 0 }) return;
        var slot = SystemsSlot(rows.Count, viewport.Width, viewport.Height, NativeFontAt(NativeFont.MedVerdana).LineSpacing, TextScale, SystemsSlotAlways);
        if (slot.IsEmpty || !Layout.IsFree(slot)) return;
        Layout.ReserveInstrument(slot);
        _systemsSlot = slot;
    }

    private void DrawSystemsSlot(IReadOnlyList<WeaponStatusRow> rows)
    {
        var font = NativeFontAt(NativeFont.MedVerdana);
        float scale = TextScale, line = MathF.Ceiling(font.LineSpacing * scale) + 1, inner = _systemsSlot.Width - 16;
        float x = _systemsSlot.X + 8, y = _systemsSlot.Y;
        FillRect(_systemsSlot.X, y, _systemsSlot.Width, _systemsSlot.Height, PanelBg);
        DrawMeasuredText(font, "SYSTEMS", new(x, y), TextDim, centerAtScale: false, fixedAnchor: true);
        y += line;
        for (int i = 0; i < rows.Count; i++, y += SystemsRowHeight(line))
        {
            var row = rows[i];
            var (tag, color) = StatusTag(row.Status);
            DrawMeasuredText(font, FitWeaponText(font, HudFormat.Printable(row.Name), inner, scale), new(x, y), TextMain,
                centerAtScale: false, fixedAnchor: true);
            DrawMeasuredText(font, FitWeaponText(font, HudStringCache.WeaponStatus(row.Ammo, row.CapacityAmmo, row.ConsumesAmmo, tag), inner, scale),
                new(x, y + line), color, centerAtScale: false, fixedAnchor: true);
            DrawBar(row.CapacityAmmo > 0 ? (float)row.Ammo / row.CapacityAmmo : 0, x, y + 2 * line + 2, inner, 3);
        }
    }
}
