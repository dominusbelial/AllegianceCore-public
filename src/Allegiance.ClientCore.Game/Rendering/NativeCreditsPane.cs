using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>CH1 — the credits as the original made them: Artwork/creditspane.mdl. The text is the port's; it is moved with the keys, the wheel
/// and the bar instead of running by itself, because it holds the notices of licences.</summary>
internal static class NativeCreditsPane
{
    public const int Width = 503, Height = 325, Line = 14;
    public const string Back = "creditspanebmp";

    public static void Build(NativePane pane, IReadOnlyList<string> lines, NativeListWindow list, Action close)
    {
        pane.Picture(Back, 0, 0, Width, Height, keyed: false);
        pane.Fill(20, 38, 475, 254, Color.Black);
        pane.List(list, 20, 38, 460, 252, Line, lines.Count, -1, (i, y) =>
            pane.Write(lines[i], 26, y + 1, i == 0 || lines[i].StartsWith("---", StringComparison.Ordinal) ? HudInk.DialogYellow : Color.White), _ => { });
        pane.ScrollBar(482, 38, 254, list);
        pane.Button("btnclosepanebmp", 475, 10, 16, 16, close);
    }
}
