using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>CH1 — the teleport pane as the original made it: Artwork/teleportpane.mdl, painted by WinTrek/teleportpane.cpp:33-140.</summary>
internal static class NativeTeleportPane
{
    /// <summary>One destination. <paramref name="Here"/>: the player is in it now; <paramref name="KeepsShip"/>: the ship can come along
    /// (teleportpane.cpp:97-119).</summary>
    internal readonly record struct Row(string Name, string Hull, string Sector, string Turrets, bool Here, bool KeepsShip = true);

    public const int Width = 342, Height = 217;
    /// <summary><c>SideLeft(36,-100)</c>, dialog.mdl:5365-5371.</summary>
    public const int X = 36, Y = -100;
    public const string Back = "teleportpanebmp";
    private const string Heading = "teleportpaneheaderbmp";
    private static readonly int[] Columns = [90, 176, 268, 324];

    public static NativePlace Place(float viewW, float viewH) => NativePlace.Side(false, X, Y, Width, Height, viewW, viewH);

    public static void Build(NativePane pane, IReadOnlyList<Row> rows, int cursor, NativeListWindow list, Action<int> choose, Action go, Action close)
    {
        pane.Picture(Back, 0, 0, Width, Height, keyed: false);
        // The port sorts by name, the original's first order (teleportpane.cpp:27-30).
        pane.Header(Heading, 2, 23, 16, 8, Columns, i => i == 0 ? 1 : 0, null);
        if (rows.Count == 0) pane.Write("No ship with a free turret and no other base", 3, 41, NativePane.Dimmed);
        pane.List(list, 3, 39, 324, 145, 14, rows.Count, cursor, (i, y) =>
        {
            var row = rows[i];
            if (i == cursor) pane.Fill(3, y, 324, 14, NativePane.Chosen);
            var font = row.Here ? NativeFont.SmallBoldFont : NativeFont.SmallFont;
            var ink = row.KeepsShip ? Color.White : NativePane.Dimmed;
            pane.Write(row.Name, 3, y, ink, font, Columns[0] - 2);
            pane.Write(row.Hull, 3 + Columns[0], y, ink, font, Columns[1] - Columns[0] - 1);
            pane.Write(row.Sector, 3 + Columns[1] + 2, y, ink, font, Columns[2] - Columns[1] - 3);
            pane.Write(row.Turrets, 3 + Columns[2] + 2, y, ink, font);
        }, choose);
        pane.ScrollBar(327, 39, 145, list);
        pane.Button("btnteleportbmp", 12, 184, 238, 32, go, enabled: rows.Count > 0);
        pane.Button("btnclosepanebmp", 312, 3, 16, 16, close);
    }
}
