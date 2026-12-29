using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>CH1 — the original's pop-up menu (engine/menu.cpp:60-275, its frame engine/controls.cpp:201-222): the Escape menu and the quick chat
/// menu are made of it. The same look as the wing menu of the command bar (<see cref="CommandBarWingMenu"/>).</summary>
internal static class NativeMenuPane
{
    internal readonly record struct Row(string Text, string Key = "", bool Submenu = false, bool Selected = false, Action? Do = null, bool Dim = false);

    /// <summary>The Escape menu opens at (10, 10) (WinTrek.cpp:4229), the quick chat menu grows from ten pixels above the lower left corner
    /// (WinTrek.cpp:1065-1067).</summary>
    public const int Edge = 10;
    /// <summary>The line under a heading of the Escape menu (WinTrek.cpp:4157).</summary>
    public const string Line = "--------------------------";
    private const int Inset = 11, Space = 2, Arrow = 9, Border = 1;
    // engine/menu.cpp:71.
    private static readonly Color ArrowInk = new(74, 124, 88);

    public static (int Width, int Height) Size(IReadOnlyList<Row> rows, Func<string, float> measure)
    {
        float text = 0f, key = 0f;
        foreach (var row in rows) (text, key) = (MathF.Max(text, measure(row.Text)), MathF.Max(key, measure(row.Key)));
        return ((int)MathF.Ceiling(text) + (int)MathF.Ceiling(key) + Inset + Space + Arrow + 2 * Border
            + CommandBarWingMenu.EdgeNear + CommandBarWingMenu.EdgeFar,
            rows.Count * CommandBarWingMenu.RowHeight + CommandBarWingMenu.EdgeNear + CommandBarWingMenu.EdgeFar);
    }

    public static void Build(NativePane pane, IReadOnlyList<Row> rows)
    {
        int w = pane.Width, h = pane.Height, near = CommandBarWingMenu.EdgeNear, line = CommandBarWingMenu.RowHeight;
        int inner = w - near - CommandBarWingMenu.EdgeFar;
        pane.Fill(0, 0, w, h, new Color(105, 105, 105));
        pane.Fill(0, 0, w - 1, h - 1, new Color(160, 160, 160));
        pane.Fill(0, 0, w - 2, h - 2, Color.White);
        pane.Fill(1, 1, w - 3, h - 3, CommandBarWingMenu.Back);
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            int top = near + i * line;
            if (row.Do is { } act)
            {
                if (row.Selected || pane.Over(near, top, inner, line)) pane.Fill(near, top, inner, line, CommandBarWingMenu.SelectedBack);
                pane.Click(near, top, inner, line, act);
            }
            pane.Write(row.Text, near + Border + Inset, top + Border, row.Dim ? NativePane.Dimmed * 0.7f : CommandBarWingMenu.Ink);
            int right = w - CommandBarWingMenu.EdgeFar - Border - Arrow;
            if (row.Key.Length > 0) pane.Write(row.Key, right - 60, top + Border, CommandBarWingMenu.Ink, w: 60, align: NativePane.Align.Right);
            if (!row.Submenu) continue;
            // PopupSurfaceSite, engine/menu.cpp:114-128.
            foreach (var (x, y0, y1) in new[] { (1, 1, 8), (2, 2, 7), (3, 2, 7), (4, 3, 6), (5, 3, 6), (6, 4, 5) })
                pane.Fill(right + x, top + 2 + y0, 1, y1 - y0, ArrowInk);
        }
    }
}
