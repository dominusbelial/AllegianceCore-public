using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// CH1 — one pane of the original as its layout script and its painter made it: pictures, texts and places to click, in the pane's own
/// pixels from its upper left corner. No graphics device: <see cref="NativePanePainter"/> draws it, the tests read it.
/// </summary>
internal sealed class NativePane(int width, int height, Point? pointer = null, bool pressed = false)
{
    internal enum Align { Left, Center, Right }

    /// <summary>One thing to draw. Without <paramref name="Art"/> and <paramref name="Text"/> it is a filled box.</summary>
    internal readonly record struct Mark(Rectangle Box, Color Ink, string? Art = null, int Face = 0, int Faces = 1, bool Keyed = true,
        string? Text = null, NativeFont Font = NativeFont.SmallFont, Align Align = Align.Left, bool Shadow = false, int Wrap = 0, int From = 0, float Size = 1f);

    internal readonly record struct Hit(Rectangle Box, Action Do);

    // engine/button.h:77-80: the faces of a button picture from top to bottom; four more follow for a button that is switched on.
    internal const int Up = 0, Down = 1, Inside = 2, Disabled = 3, Checked = 4;

    /// <summary><c>Color::Red()</c>, the bar behind the chosen row (teleportpane.cpp:87, teampane.cpp:1790).</summary>
    internal static readonly Color Chosen = new(255, 0, 0);
    internal static readonly Color Dimmed = new(0.75f, 0.75f, 0.75f);
    // loadout.cpp:277.
    internal static readonly Color TextShadow = new(0, 0, 33);

    public int Width => width;
    public int Height => height;
    public List<Mark> Marks { get; } = [];
    public List<Hit> Hits { get; } = [];
    /// <summary>What the wheel turns while the mouse is over it.</summary>
    public List<(Rectangle Box, NativeListWindow List)> Wheels { get; } = [];
    public Point? Pointer => pointer;

    public void Picture(string art, int x, int y, int w = 0, int h = 0, int face = 0, int faces = 1, bool keyed = true) =>
        Marks.Add(new(new Rectangle(x, y, w, h), Color.White, art, face, faces, keyed));

    public void Fill(int x, int y, int w, int h, Color ink)
    {
        if (w > 0 && h > 0) Marks.Add(new(new Rectangle(x, y, w, h), ink));
    }

    /// <summary>A line of text; with a width it ends there, as the original's clip rectangle ends it.</summary>
    public void Write(string text, int x, int y, Color ink, NativeFont font = NativeFont.SmallFont, int w = 0, Align align = Align.Left,
        bool shadow = false, float size = 1f)
    {
        if (text.Length > 0) Marks.Add(new(new Rectangle(x, y, w, 0), ink, Text: Plain(text), Font: font, Align: align, Shadow: shadow, Size: size));
    }

    /// <summary>A text over several lines.</summary>
    public void Paragraph(string text, int x, int y, int w, int h, int line, Color ink, NativeFont font = NativeFont.SmallFont,
        Align align = Align.Left)
    {
        if (text.Length > 0) Marks.Add(new(new Rectangle(x, y, w, h), ink, Text: Plain(text), Font: font, Align: align, Wrap: line));
    }

    /// <summary>The fonts hold printable ASCII only.</summary>
    internal static string Plain(string text) => string.Join('\n', text.Replace("\r", "").Split('\n').Select(ScoreboardLayout.AsciiSafe));

    public bool Over(int x, int y, int w, int h) => pointer is { } p && new Rectangle(x, y, w, h).Contains(p);

    /// <summary>A button. One that stays in shows the pressed face (engine/button.cpp, ButtonFaceDown), and a picture with eight faces has
    /// faces of its own for that.</summary>
    public void Button(string art, int x, int y, int w, int h, Action act, bool enabled = true, bool on = false, int faces = 4)
    {
        bool over = Over(x, y, w, h);
        int face = !enabled ? Disabled : over && pressed ? Down : over && faces > 2 ? Inside : Up;   // with two faces: a combo box
        if (on) face = faces == 8 ? face + Checked : enabled ? Down : Disabled;
        Picture(art, x, y, w, h, face, faces);
        if (enabled) Hits.Add(new(new Rectangle(x, y, w, h), act));
    }

    /// <summary>A click place without a picture of its own.</summary>
    public void Click(int x, int y, int w, int h, Action act) => Hits.Add(new(new Rectangle(x, y, w, h), act));

    /// <summary>The heading of a list, a row of buttons cut from one picture (engine/button.cpp, ButtonBarPane): a column shows the face of its
    /// own state. <paramref name="state"/>: 0 not chosen, 1 chosen, 2 chosen and the other way round. A picture with four faces shows the
    /// pressed one for a chosen column; with eight and twelve every state has its own four.</summary>
    public void Header(string art, int x, int y, int h, int faces, IReadOnlyList<int> columns, Func<int, int> state, Action<int>? choose)
    {
        int left = 0;
        for (int i = 0; i < columns.Count; i++)
        {
            int column = i, w = columns[i] - left, on = state(i);
            if (w <= 0) continue;
            bool over = choose is not null && Over(x + left, y, w, h);
            int face = over && pressed ? Down : over ? Inside : Up;
            if (on > 0) face = faces == 4 ? Down : face + 4 * Math.Min(on, faces / 4 - 1);
            Marks.Add(new(new Rectangle(x + left, y, w, h), Color.White, art, face, faces, From: left));
            if (choose is not null) Click(x + left, y, w, h, () => choose(column));
            left = columns[i];
        }
    }

    /// <summary>The scroll bar at the right of a list (effect/efpane.cpp:175-330): arrows of 12 by 6 and a thumb of at least 8 pixels. It is
    /// only there when the list is longer than its window.</summary>
    public void ScrollBar(int x, int y, int h, NativeListWindow list)
    {
        const int w = 12, arrow = 6;
        if (list.Count <= list.Visible) return;
        Picture(Over(x, y, w, arrow) ? "scrollupselbmp" : "scrollupbmp", x, y);
        Picture(Over(x, y + h - arrow, w, arrow) ? "scrolldownselbmp" : "scrolldownbmp", x, y + h - arrow);
        int track = h - 2 * arrow, thumb = Math.Max(8, track * list.Visible / list.Count);
        int at = y + arrow + (track - thumb) * list.First / (list.Count - list.Visible);
        Marks.Add(new(new Rectangle(x, at, w, thumb), Color.White, "scrollthumbbmp", Face: -1));
        Click(x, y, w, arrow, () => list.Scroll(-1));
        Click(x, y + h - arrow, w, arrow, () => list.Scroll(1));
        Click(x, y + arrow, w, at - y - arrow, () => list.Scroll(-list.Visible));
        Click(x, at + thumb, w, y + h - arrow - at - thumb, () => list.Scroll(list.Visible));
    }

    /// <summary>The rows of a list that are in its window. The window follows the cursor when that moves; the wheel moves the window alone.</summary>
    public void List(NativeListWindow list, int x, int y, int w, int h, int row, int count, int cursor, Action<int, int> draw, Action<int> choose)
    {
        list.Fit(count, Math.Max(1, h / row), cursor);
        Wheels.Add((new Rectangle(x, y, w + 14, h), list));
        for (int i = list.First; i < Math.Min(count, list.First + list.Visible); i++)
        {
            int index = i, top = y + (i - list.First) * row;
            Click(x, top, w, row, () => choose(index));
            draw(i, top);
        }
    }
}

/// <summary>CH1 — which rows of a list stand in its window.</summary>
internal sealed class NativeListWindow
{
    private int _cursor = -1;
    public int First { get; private set; }
    public int Visible { get; private set; } = 1;
    public int Count { get; private set; }

    public void Fit(int count, int visible, int cursor)
    {
        (Count, Visible) = (count, visible);
        if (cursor != _cursor && cursor >= 0)
        {
            if (cursor < First) First = cursor;
            else if (cursor >= First + visible) First = cursor - visible + 1;
        }
        _cursor = cursor;
        Scroll(0);
    }

    /// <summary>For a list whose window somebody else moves.</summary>
    public void Show(int first) => First = first;

    public void Scroll(int rows) => First = Math.Clamp(First + rows, 0, Math.Max(0, Count - Visible));
}

/// <summary>CH1 — where a pane of the original stands on the screen: its scale and its upper left corner.</summary>
internal readonly record struct NativePlace(float Scale, float X, float Y)
{
    /// <summary>A pane over the flight view. Its corner hangs from the middle of a side of the screen, measured upwards (dialog.mdl:5365-5371),
    /// and it grows with the other panes of the HUD.</summary>
    public static NativePlace Side(bool right, int x, int y, int w, int h, float viewW, float viewH)
    {
        float s = MathF.Min(InventoryPaneLayout.Scale(viewH), MathF.Min(viewW / (w + 8f), viewH / (h + 8f)));
        float left = (right ? viewW : 0f) + x * s, top = viewH / 2f - y * s - h * s;
        return new(s, MathF.Round(Math.Clamp(left, 0f, MathF.Max(0f, viewW - w * s))),
            MathF.Round(Math.Clamp(top, 0f, MathF.Max(0f, viewH - h * s))));
    }

    /// <summary>A pane of 800 by 600 that is the whole screen.</summary>
    public static NativePlace Screen(int viewW, int viewH)
    {
        var at = HangarScreen.ScreenTransform.For(viewW, viewH);
        return new(at.Scale, at.OffsetX, at.OffsetY);
    }

    /// <summary>A pop-up in the middle.</summary>
    public static NativePlace Middle(int w, int h, float viewW, float viewH)
    {
        float s = MathF.Min(InventoryPaneLayout.Scale(viewH), MathF.Min(viewW / (w + 8f), viewH / (h + 8f)));
        return new(s, MathF.Round((viewW - w * s) / 2f), MathF.Round((viewH - h * s) / 2f));
    }

    public Point In(float x, float y) => new((int)MathF.Floor((x - X) / Scale), (int)MathF.Floor((y - Y) / Scale));

    public Rectangle Out(Rectangle box)
    {
        int left = (int)MathF.Round(X + box.X * Scale), top = (int)MathF.Round(Y + box.Y * Scale);
        return new(left, top, Math.Max(1, (int)MathF.Round(X + box.Right * Scale) - left), Math.Max(1, (int)MathF.Round(Y + box.Bottom * Scale) - top));
    }
}
