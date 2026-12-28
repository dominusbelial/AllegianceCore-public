namespace Allegiance.ClientCore.MonoGame.StartWindow;

/// <summary>One line of the start window. <paramref name="Change"/> gets -1 or 1 from LEFT and RIGHT, 0 from ENTER or a click.</summary>
/// <param name="Percent">The filled part of a bar; null has none.</param>
/// <param name="SetPercent">A click on the bar or a drag along it.</param>
/// <param name="Button">It does something and has no value to step through.</param>
public sealed record StartRow(string Label, string? Value, string? Detail, Action<int> Change,
    int? Percent = null, Action<int>? SetPercent = null, bool Button = false)
{
    /// <summary>A line of the options menu or the graphics panel, whose text is "name: value - explanation" in one piece.</summary>
    public static StartRow FromMenu(string text, string? detail, Action<int> change)
    {
        if (detail is { Length: > 0 } && text.EndsWith(" - " + detail, StringComparison.Ordinal)) text = text[..^(detail.Length + 3)];
        int colon = text.IndexOf(": ", StringComparison.Ordinal);
        return colon < 0 ? new(text, null, detail, change, Button: true) : new(text[..colon], text[(colon + 2)..], detail, change);
    }
}

/// <summary>LA1 — the start window without its drawing: tabs, selection, scrolling, places and the question after a new window. All places are
/// in units of a 720 lines high picture; <see cref="Scale"/> makes them as large as the window allows.</summary>
public sealed class StartWindowModel
{
    public enum Page { Normal, Advanced }
    public enum Section { Pictures, Graphics, Sound, Game }

    public const int KeepSeconds = 15;
    private const float RowsTop = 120, RowStep = 28, Below = 88, TabWidth = 170, TabHeight = 30;

    public Page Tab { get; private set; }
    public Section Part { get; private set; }
    public int Selected { get; private set; }
    public int First { get; private set; }

    /// <summary>The window before the one that is being tried, and when it comes back by itself.</summary>
    public WindowChoice? Before { get; private set; }
    public bool ThenPlay { get; private set; }
    private double _until;

    /// <summary>1 up to 720 lines, and larger with the window; the width counts too, for windows that are tall and narrow.</summary>
    public static float Scale(float width, float height) => MathF.Max(1f, MathF.Min(width / 1280f, height / 720f));

    public void Show(Page tab) => (Tab, Selected, First) = (tab, 0, 0);
    public void OtherTab() => Show(Tab == Page.Normal ? Page.Advanced : Page.Normal);
    public void StepPart(int direction)
    {
        int count = Enum.GetValues<Section>().Length;
        Part = (Section)(((int)Part + (direction < 0 ? -1 : 1) + count) % count);
        First = 0;
    }

    public void Move(int by, int count) => Selected = count == 0 ? 0 : ((Selected + by) % count + count) % count;
    public void Select(int row, int count) => Selected = Math.Clamp(row, 0, Math.Max(0, count - 1));

    // ── the question ────────────────────────────────────────────────────────

    public bool Asking => Before is not null;
    public void Ask(WindowChoice before, bool thenPlay, double now) => (Before, ThenPlay, _until, Selected, First) = (before, thenPlay, now + KeepSeconds, 1, 0);
    public int SecondsLeft(double now) => Math.Max(0, (int)Math.Ceiling(_until - now));
    public bool Expired(double now) => Asking && now >= _until;
    public void Answered() => (Before, Selected, First) = (null, 0, 0);

    // ── places ──────────────────────────────────────────────────────────────

    public static IntroRect TabPlace(int tab, float width) => new(width / 2f + (tab - 1) * (TabWidth + 8) + 4, 82, TabWidth, TabHeight);

    /// <summary>The row the list starts with and how many are shown, the selected one among them.</summary>
    public (int First, int Count) Window(int count, float height)
    {
        int room = Math.Max(1, (int)((height - RowsTop - Below) / RowStep));
        Selected = Math.Clamp(Selected, 0, Math.Max(0, count - 1));
        First = Math.Clamp(First, Math.Max(0, Selected - room + 1), Math.Max(0, Selected));
        First = Math.Clamp(First, 0, Math.Max(0, count - room));
        return (First, Math.Min(room, count));
    }

    public static IntroRect RowPlace(int shown, float width)
    {
        float wide = MathF.Min(width - 60, 900);
        return new((width - wide) / 2f, RowsTop + shown * RowStep, wide, RowStep - 3);
    }

    /// <summary>Where the values begin, and the bar of a volume.</summary>
    public static float ValueX(float width) => RowPlace(0, width) is var row ? row.X + row.Width * 0.42f : 0;
    public static IntroRect Bar(int shown, float width)
    {
        var row = RowPlace(shown, width);
        float x = ValueX(width) + 70;
        return new(x, row.Y + 7, row.Right - 12 - x, 11);
    }

    public int Hit(float x, float y, int count, float width, float height)
    {
        var (first, shown) = Window(count, height);
        for (int i = 0; i < shown; i++)
            if (RowPlace(i, width) is var row && x >= row.X && x < row.Right && y >= row.Y && y < row.Bottom) return first + i;
        return -1;
    }

    public static int HitTab(float x, float y, float width)
    {
        for (int i = 0; i < 2; i++)
            if (TabPlace(i, width) is var tab && x >= tab.X && x < tab.Right && y >= tab.Y && y < tab.Bottom) return i;
        return -1;
    }

    /// <summary>Null when the pointer is left of the bar, over the name.</summary>
    public static int? PercentAt(float x, float width, bool dragging)
    {
        var bar = Bar(0, width);
        return !dragging && x < bar.X - 8 ? null : (int)Math.Clamp(MathF.Round((x - bar.X) / bar.Width * 100f), 0, 100);
    }

    public static string Name(Section part) => part switch
    {
        Section.Pictures => "Pictures and effects", Section.Graphics => "Graphics and HUD", Section.Sound => "Sound", _ => "Game and chat",
    };
}
