using System;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>Which rows of a long list fit into its panel. Pure arithmetic, shared by the result table, the team pane and the
/// ready check: a battle has 400 pilots, and a list must never run out of its panel.</summary>
public static class ListWindow
{
    /// <summary>How many rows of <paramref name="rowHeight"/> fit into <paramref name="height"/>; at least one.</summary>
    public static int Fits(float height, float rowHeight) => rowHeight <= 0f ? 1 : Math.Max(1, (int)MathF.Floor(height / rowHeight + 0.001f));

    /// <summary>The first row to draw, so that the window never leaves the list.</summary>
    public static int Clamp(int first, int total, int visible) => Math.Clamp(first, 0, Math.Max(0, total - Math.Max(1, visible)));

    /// <summary>The first row of a window with <paramref name="wanted"/> about in its middle; the top of the list without one.</summary>
    public static int Around(int wanted, int total, int visible) => wanted < 0 ? 0 : Clamp(wanted - Math.Max(1, visible) / 2, total, visible);

    /// <summary>Columns for a list too long for one: how many, rows in each, and how many entries are shown. When even the
    /// widest arrangement is too small, the last place is left for a line that says how many are missing.</summary>
    public static (int Columns, int PerColumn, int Shown) Columns(int total, int fitsInColumn, int maxColumns)
    {
        fitsInColumn = Math.Max(1, fitsInColumn);
        int columns = Math.Clamp((total + fitsInColumn - 1) / fitsInColumn, 1, Math.Max(1, maxColumns));
        if (columns * fitsInColumn < total) return (columns, fitsInColumn, columns * fitsInColumn - 1);
        return (columns, (total + columns - 1) / columns, total);
    }
}
