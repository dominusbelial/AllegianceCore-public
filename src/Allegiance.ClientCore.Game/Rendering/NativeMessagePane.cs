using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>CH1 — the original's message box: MessageBoxImpl, effect/efpopup.cpp:41-135. The line with the keys is the port's.</summary>
internal static class NativeMessagePane
{
    public const int Width = 503, Height = 251, Line = 17;
    public const string Back = "dialogbkgndbmp";

    public static void Build(NativePane pane, string text, string keys, Action? ok = null, Action? cancel = null)
    {
        pane.Picture(Back, 0, 0, Width, Height);
        var shade = new Color(1f / 16f, 1f / 16f, 1f / 16f);
        pane.Paragraph(text, 51, 51, 403, 112, Line, shade, NativeFont.LargeFont);
        pane.Paragraph(text, 50, 50, 403, 112, Line, Color.White, NativeFont.LargeFont);
        if (ok is not null) pane.Button("btnokbmp", cancel is null ? 140 : 110, 170, 68, 25, ok);
        if (cancel is not null) pane.Button("btnabortbmp", 290, 170, 79, 26, cancel);
        pane.Write(keys, 50, 212, HudInk.CortText, w: 403);
    }

    /// <summary>A page of text in the same frame: MMLPopup, Artwork/mmlpane.mdl:27-39. The original shows the connections of the players in it
    /// (ShowPlayerPings, WinTrek.cpp:6007-6126).</summary>
    public static void Page(NativePane pane, string title, IReadOnlyList<string> lines, NativeListWindow list, string keys, Action close)
    {
        pane.Picture(Back, 0, 0, Width, Height);
        pane.Write(title, 20, 15, HudInk.DialogYellow, NativeFont.MedBoldVerdana, 440);
        pane.List(list, 20, 34, 450, 192, 12, lines.Count, -1, (i, y) => pane.Write(lines[i], 20, y, Color.White, w: 450), _ => { });
        pane.ScrollBar(472, 34, 192, list);
        pane.Button("btnclosepanebmp", 470, 10, 16, 16, close);
        pane.Write(keys, 20, 230, HudInk.CortText, w: 450);
    }
}
