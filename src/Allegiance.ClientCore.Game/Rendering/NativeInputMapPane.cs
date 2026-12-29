using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>CH1 — the page with the keys as the original made it: Artwork/inputmappane.mdl, its list WinTrek/trekinput.cpp:2142-2240.</summary>
internal static class NativeInputMapPane
{
    /// <summary>One line; a heading of the port's groups has no command.</summary>
    internal readonly record struct Row(string Text, string Key, int Command);
    internal sealed record Actions(Action<int> Choose, Action Ok, Action Cancel, Action Restore);

    /// <summary>The picture is 282 high; the port writes what the chosen command does and its further keys below.</summary>
    public const int Width = 550, PictureHeight = 282, Height = PictureHeight + 36;
    public const string Back = "inputmappingbkbmp";
    private const int MappingX = 196, RowH = 14;
    private static readonly Color NoKey = new(0.5f, 0.5f, 0.5f);

    public static void Build(NativePane pane, IReadOnlyList<Row> rows, int cursor, NativeListWindow list, string message, string about, string keys, Actions act)
    {
        pane.Picture(Back, 0, 0, Width, PictureHeight, keyed: false);
        pane.Write(message, 33, 14, Color.White, NativeFont.MedVerdana, 480);
        pane.List(list, 36, 38, 434, 182, RowH, rows.Count, cursor, (i, y) =>
        {
            var row = rows[i];
            if (row.Command < 0)
            {
                pane.Write(row.Text, 36, y, HudInk.DialogYellow, NativeFont.SmallBoldFont);
                return;
            }
            if (i == cursor) pane.Fill(36, y, 434, RowH, NativePane.Chosen);
            var ink = row.Key.Length == 0 && i != cursor ? NoKey : Color.White;
            pane.Write(row.Text, 38, y, ink, NativeFont.SmallFont, MappingX + 120);
            pane.Write(row.Key.Length == 0 ? "no key" : row.Key, 36 + MappingX + 126, y, ink, NativeFont.SmallFont, 434 - MappingX - 128);
        }, i => { if (rows[i].Command >= 0) act.Choose(rows[i].Command); });
        pane.ScrollBar(492, 40, 185, list);
        pane.Button("btninputokbmp", 93, 240, 90, 32, act.Ok);
        pane.Button("btninputcancelbmp", 213, 240, 90, 32, act.Cancel);
        pane.Button("btninputrestorebmp", 333, 240, 90, 32, act.Restore);
        pane.Fill(0, PictureHeight, Width, Height - PictureHeight, Color.Black * 0.8f);
        pane.Write(about, 8, PictureHeight + 3, Color.White, w: Width - 16);
        pane.Write(keys, 8, PictureHeight + 18, HudInk.CortText, w: Width - 16);
    }
}
