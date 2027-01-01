namespace Allegiance.ClientCore.MonoGame.StartWindow;

public enum ItemKind { Tab, Section, Stepper, Switch, Slider, Button, Play, Key, Field, Clear, Fixed, Entry }

/// <summary>Something the pointer, the keys and the pad can reach.</summary>
public sealed record LauncherItem(ItemKind Kind, IntroRect Place, StartRow Row, bool Chosen = false)
{
    public string Id => $"{Kind}:{Row.Key ?? Row.Label}";
    /// <summary>LEFT and RIGHT change it instead of going to the next one.</summary>
    public bool Steps => Kind is ItemKind.Stepper or ItemKind.Switch or ItemKind.Slider;
}

public sealed record LauncherPanel(string Title, IntroRect Place);
public sealed record LauncherGroup(string Title, IReadOnlyList<StartRow> Rows);

/// <summary>What the launcher shows, without places. The first page has <paramref name="Play"/>; the settings pages have <paramref name="Back"/>.</summary>
/// <param name="Tabs">Modern and Classic on the first page, Normal and Advanced in the settings.</param>
/// <param name="Field">The search field in the panel's title, and what empties it.</param>
/// <param name="Links">Settings on the first page; what puts settings back on the others.</param>
public sealed record LauncherContent(IReadOnlyList<StartRow> Tabs, int Tab, StartRow? Play, StartRow? Back, IReadOnlyList<StartRow> Links,
    IReadOnlyList<LauncherGroup> Groups, IReadOnlyList<StartRow> Sections, int Section, StartRow? Field = null, StartRow? Clear = null);

/// <summary>LA1 — where everything in the launcher is, in units of a desktop at 100 %. No drawing.</summary>
/// <param name="Note">The quiet line: what will start, or what the row under the pointer means.</param>
/// <param name="Version">Below the name on the first page, in the upper right corner on the others.</param>
public sealed record LauncherLayout(IReadOnlyList<LauncherItem> Items, IReadOnlyList<LauncherPanel> Panels, IntroRect Ship, IntroRect Note, IntroRect Version, IntroRect? Track, IntroRect? Thumb, int RowsShown)
{
    public const float Edge = 24, RowHeight = 34, PanelTitle = 32;
    private const float Head = 72, Gap = 14, FirstLeft = 56, FirstWidth = 300, SideWidth = 230;

    public static LauncherLayout Of(LauncherContent content, float width, float height, int firstRow)
        => content.Play is { } play ? First(content, play, width, height) : Settings(content, width, height, firstRow);

    private static LauncherLayout First(LauncherContent content, StartRow play, float width, float height)
    {
        var note = new IntroRect(FirstLeft, height - 58, width - FirstLeft * 2, 24);
        var items = new List<LauncherItem>();
        float y = note.Y - 26;
        for (int i = content.Links.Count - 1; i >= 0; i--)
            items.Insert(0, new(ItemKind.Button, new(FirstLeft, y -= i == content.Links.Count - 1 ? 44 : 52, FirstWidth, 44), content.Links[i]));
        items.Insert(0, new(ItemKind.Play, new(FirstLeft, y -= 76 + 12, FirstWidth, 76), play));
        y -= 36 + 22;
        for (int i = 0; i < content.Tabs.Count; i++)
            items.Add(new(ItemKind.Tab, new(FirstLeft + i * FirstWidth / content.Tabs.Count, y, FirstWidth / content.Tabs.Count, 36), content.Tabs[i], i == content.Tab));
        // As large as fits between the buttons and the edge of the window at every angle; a little right of the middle where there is room.
        float clear = FirstLeft + FirstWidth + 8, last = width - 18, size = MathF.Min(height * 1.22f, (last - clear) / (2 * LauncherShip.Reach));
        float middle = MathF.Min((clear + width) / 2 + size * 0.05f, last - size * LauncherShip.Reach);
        float level = (height + (LauncherShip.ReachUp - LauncherShip.ReachDown) * size) / 2;   // the same room above and below
        return new(items, [], new(middle - size / 2, level - size / 2, size, size), note, new(FirstLeft, 98, FirstWidth, 22), null, null, 0);
    }

    private static LauncherLayout Settings(LauncherContent content, float width, float height, int firstRow)
    {
        var items = new List<LauncherItem>();
        var panels = new List<LauncherPanel>();
        float left = MathF.Min(860, width - Edge * 2 - SideWidth - 20), bottom = height - 46;
        if (content.Back is { } back) items.Add(new(ItemKind.Button, new(Edge, 20, 130, 34), back));
        for (int i = 0; i < content.Tabs.Count; i++)
            items.Add(new(ItemKind.Tab, new(Edge + left - (content.Tabs.Count - i) * 120, 19, 120, 36), content.Tabs[i], i == content.Tab));

        IntroRect? track = null, thumb = null;
        int shown = 0;
        if (content.Sections.Count == 0)
        {
            // Two columns; a group goes where there is more room.
            float wide = (left - Gap) / 2, step = RowStep(content, bottom - Head);
            var next = new[] { Head, Head };
            foreach (var group in content.Groups)
            {
                int column = next[0] <= next[1] ? 0 : 1;
                float x = Edge + column * (wide + Gap), y = next[column], high = PanelTitle + group.Rows.Count * step + 6;
                panels.Add(new(group.Title, new(x, y, wide, high)));
                for (int i = 0; i < group.Rows.Count; i++)
                    items.Add(Row(group.Rows[i], new(x + 6, y + PanelTitle + i * step, wide - 12, step)));
                next[column] = y + high + Gap;
            }
        }
        else
        {
            const float side = 196;
            float down = MathF.Min(38, (bottom - Head) / content.Sections.Count);
            for (int i = 0; i < content.Sections.Count; i++)
                items.Add(new(ItemKind.Section, new(Edge, Head + i * down, side - 14, down - MathF.Min(4, down * .1f)), content.Sections[i], i == content.Section));
            var group = content.Groups[0];
            var place = new IntroRect(Edge + side, Head, left - side, bottom - Head);
            panels.Add(new(group.Title, place));
            if (content.Field is { } field)
            {
                float wide = MathF.Min(280, place.Width * .5f);
                var box = new IntroRect(place.Right - 12 - wide, place.Y + 4, wide, 25);
                if (content.Clear is { } clear)
                {
                    items.Add(new(ItemKind.Clear, new(box.Right - 28, box.Y, 28, box.Height), clear));
                    box = box with { Width = wide - 28 };
                }
                items.Add(new(ItemKind.Field, box, field));
            }
            shown = Math.Min((int)((place.Height - PanelTitle - 8) / RowHeight), group.Rows.Count);
            firstRow = Math.Clamp(firstRow, 0, group.Rows.Count - shown);
            for (int i = 0; i < shown; i++)
                items.Add(Row(group.Rows[firstRow + i], new(place.X + 6, place.Y + PanelTitle + i * RowHeight, place.Width - 24, RowHeight)));
            if (shown < group.Rows.Count)
            {
                var bar = new IntroRect(place.Right - 12, place.Y + PanelTitle, 6, shown * RowHeight);
                (track, thumb) = (bar, bar with { Y = bar.Y + bar.Height * firstRow / group.Rows.Count, Height = bar.Height * shown / group.Rows.Count });
            }
        }

        float at = bottom;
        for (int i = content.Links.Count - 1; i >= 0; i--)
            items.Add(new(ItemKind.Button, new(width - Edge - SideWidth, at -= i == content.Links.Count - 1 ? 36 : 44, SideWidth, 36), content.Links[i]));
        float beside = Edge + left + 14, room = at - Head;
        float size = MathF.Min(room * 1.05f, (width - beside) * 1.35f);
        return new(items, panels, new(beside, Head + (room - size) / 2 - 10, size, size), new(Edge, height - 34, width - Edge * 2, 22), new(beside, 26, width - Edge - beside, 22), track, thumb, shown);
    }

    /// <summary>34 where there is room; a little less in a low window.</summary>
    private static float RowStep(LauncherContent content, float room)
    {
        var next = new float[2]; var rows = new int[2];
        foreach (var group in content.Groups)
        {
            int column = next[0] <= next[1] ? 0 : 1;
            next[column] += PanelTitle + group.Rows.Count * RowHeight + 6 + Gap;
            rows[column] += group.Rows.Count;
        }
        float step = RowHeight;
        for (int i = 0; i < 2; i++)
            if (rows[i] > 0) step = MathF.Min(step, (room - (next[i] - rows[i] * RowHeight) + Gap) / rows[i]);
        return MathF.Max(24, step);
    }

    private static LauncherItem Row(StartRow row, IntroRect place)
        => new(row.Fixed ? ItemKind.Fixed : row.Entry ? ItemKind.Entry : row.Key is not null ? ItemKind.Key : row.Percent is not null ? ItemKind.Slider : row.On is not null ? ItemKind.Switch : row.Button ? ItemKind.Button : ItemKind.Stepper, place, row);

    // ── the parts of a row ──────────────────────────────────────────────────

    /// <summary>The control at the right of a row.</summary>
    public static IntroRect Control(LauncherItem item)
    {
        var p = item.Place;
        float high = MathF.Min(26, p.Height - 4), wide = item.Kind == ItemKind.Switch ? 44 : item.Kind == ItemKind.Button ? 92 : item.Kind == ItemKind.Key ? 170 : item.Kind == ItemKind.Fixed ? p.Width * .68f : MathF.Min(218, p.Width * 0.56f);
        return new(p.Right - 8 - wide, p.Y + (p.Height - high) / 2, wide, high);
    }

    public static IntroRect Bar(LauncherItem item)
    {
        var c = Control(item);
        return new(c.X + 8, c.Y + c.Height / 2 - 2, c.Width - 64, 4);
    }

    public int Hit(float x, float y)
    {
        for (int i = 0; i < Items.Count; i++)
            if (Items[i].Place is var p && x >= p.X && x < p.Right && y >= p.Y && y < p.Bottom) return i;
        return -1;
    }

    /// <summary>-1 on the left arrow of a stepper, 1 elsewhere on it.</summary>
    public static int Side(LauncherItem item, float x) => item.Kind == ItemKind.Stepper && Control(item) is var c && x >= c.X && x < c.X + 34 ? -1 : 1;

    public static int PercentAt(LauncherItem item, float x) => Bar(item) is var bar ? (int)Math.Clamp(MathF.Round((x - bar.X) / bar.Width * 100f), 0, 100) : 0;

    /// <summary>The nearest item in a direction, for the arrow keys and the pad; the same one when there is none.</summary>
    public int Next(int from, int dx, int dy)
    {
        if (from < 0 || from >= Items.Count) return Items.Count - 1;
        var a = Items[from].Place;
        int best = from;
        float least = float.MaxValue;
        for (int i = 0; i < Items.Count; i++)
        {
            var b = Items[i].Place;
            float along = dx != 0 ? (b.CenterX - a.CenterX) * dx : (b.CenterY - a.CenterY) * dy;
            if (i == from || along < 6) continue;
            // What lies straight ahead comes before everything beside the way.
            float aside = dx != 0 ? MathF.Max(0, MathF.Max(a.Y, b.Y) - MathF.Min(a.Bottom, b.Bottom)) : MathF.Max(0, MathF.Max(a.X, b.X) - MathF.Min(a.Right, b.Right));
            float cost = along + (aside > 0 ? 10000 + aside * 4 : 0);
            if (cost < least) (least, best) = (cost, i);
        }
        return best;
    }
}

/// <summary>LA1 — which section of the Advanced tab an option belongs to. An option nobody sorted is under "More", never lost.</summary>
public static class LauncherSections
{
    public static readonly string[] Names = ["Sky and light", "Ships and engines", "Weapons and hits", "Bases and alephs", "Graphics", "Screens and HUD", "Sound", "Controls and chat", "More", "This window"];
    public const int Sky = 0, Ships = 1, Weapons = 2, Bases = 3, Graphics = 4, Screens = 5, Sound = 6, Controls = 7, More = 8, Launcher = 9;

    private static readonly (string Start, int Section)[] Keys =
    [
        ("menu.", Sky), ("space.", Sky), ("sim", Sky), ("starStreaks", Sky), ("subtleDust", Sky), ("viewRange", Sky), ("radialVisibility", Sky), ("asteroids.", Sky),
        ("ships.", Ships), ("engine.", Ships), ("trail.", Ships), ("booster.", Ships), ("modelLights.", Ships), ("remoteTimeline", Ships), ("launchView", Ships),
        ("shots.", Weapons), ("laserCannon.", Weapons), ("shieldHits.", Weapons), ("miningBeam.", Weapons), ("damageFlash.", Weapons), ("hullHits.", Weapons), ("rockHits.", Weapons), ("heavyWeapons.", Weapons),
        ("explosions.", Weapons), ("chaff.", Weapons), ("crystalLance", Weapons),
        ("aleph.", Bases), ("station", Bases), ("constructionHandoff", Bases),
        ("hud.", Screens), ("compactHud", Screens), ("hangar.", Screens), ("cockpit-", Screens), ("contacts.", Screens), ("sectorMap.", Screens), ("factionArt.", Screens), ("finalShot", Screens),
    ];

    public static int OfFlag(string key)
    {
        foreach (var (start, section) in Keys) if (key.StartsWith(start, StringComparison.Ordinal)) return section;
        return More;
    }

    /// <summary>A line of the graphics panel, by its name.</summary>
    public static int OfPanelLine(string name)
        => name.StartsWith("Invert mouse", StringComparison.Ordinal) || name.StartsWith("Mouse", StringComparison.Ordinal) || name.StartsWith("Network", StringComparison.Ordinal) ? Controls
            : name.Contains("HUD", StringComparison.Ordinal) || name.Contains("adar", StringComparison.Ordinal) || name.StartsWith("Target display", StringComparison.Ordinal)
                || name.StartsWith("Joystick marker", StringComparison.Ordinal) || name.StartsWith("Chat", StringComparison.Ordinal) || name.Contains("palette", StringComparison.Ordinal)
                || name.Contains("variant", StringComparison.Ordinal) ? Screens
            : Graphics;
}
