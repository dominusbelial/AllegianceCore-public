using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Xunit;
using Xunit.Abstractions;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// VP2 — the options menu's long lines are cut in small windows: the name and
/// the state stay whole, the explanation is cut at a word and ends in "...",
/// the key in brackets stays at the end, and the selected row's whole
/// explanation is shown once, wrapped, in the free space at the bottom. The
/// measure is a real <c>SpriteFont.MeasureString</c> (the no-GraphicsDevice
/// font the repo's tests already build, Hud15CommandIconTests.cs:177-181) with
/// the HUD font's own monospace advance — DejaVu Sans Mono at 14 px
/// (Content/HUD.spritefont), 14 * 1233/2048 px per glyph — so a row's width is
/// the font's, not a guess per letter. The screen itself measures with the
/// live <c>_hudSmall</c> (Game1.OptionsMenu.cs, DrawPrivacySettings).
/// </summary>
public sealed class VP2OptionsMenuLinesTests(ITestOutputHelper output)
{
    /// <summary>The HUD font's advance: DejaVu Sans Mono, 2048 units per em,
    /// 1233 units wide, baked at 14 px.</summary>
    private const float Advance = 14f * 1233f / 2048f;   // 8.4326 px, as the HUD font

    private static SpriteFont HudLikeFont()
    {
        var chars = Enumerable.Range(32, 95).Select(c => (char)c).ToList();
        return new SpriteFont(null!,
            chars.Select(_ => new Rectangle(0, 0, 8, 16)).ToList(),
            chars.Select(_ => new Rectangle(0, 0, 8, 16)).ToList(), chars,
            17, 0f, chars.Select(_ => new Vector3(Advance, 0, 0)).ToList(), '?');
    }

    private static readonly SpriteFont Font = HudLikeFont();
    private static readonly System.Func<string, float> Measure = s => Font.MeasureString(s).X;

    /// <summary>The desktop client's state, as VP1's scroll tests use it.</summary>
    private static readonly OptionsMenuModel.OptionsState State = new(
        MusicOn: true, FilterChatsToAll: false, LinearControls: false,
        FlipY: false, VirtualJoystick: false, Deadzone: 0.1f,
        VoiceCaptionsOn: false,
        Antialiasing: Antialiasing.Off,
        SkyTier: "native",
        SunGlare: Rendering.Sky.SunGlare.Normal,
        RecordMatches: true);

    /// <summary>The room a drawn line has: the text anchors at x 72 and the
    /// band ends at width - 60 (OptionsMenuModel.Band).</summary>
    private static float Room(float width) => width - 60f - 72f;

    private static OptionsMenuModel VisualsPage()
    {
        var menu = new OptionsMenuModel();
        var rows = menu.Rows(State);
        menu.Row0 = rows.ToList().FindIndex(r => r.Command == OptionsMenuModel.OptionsCommand.OpenVisualsMenu);
        menu.Activate(State);
        Assert.Equal(OptionsMenuModel.Page.Visuals, menu.Current);
        return menu;
    }

    private static OptionsMenuModel Page(OptionsMenuModel.Page page)
    {
        var menu = new OptionsMenuModel();
        while (menu.Current != page)
        {
            var rows = menu.Rows(State);
            int target = (menu.Current, page) switch
            {
                (OptionsMenuModel.Page.Root, OptionsMenuModel.Page.Sound)
                    => rows.ToList().FindIndex(r => r.Command == OptionsMenuModel.OptionsCommand.OpenSoundMenu),
                (OptionsMenuModel.Page.Root, OptionsMenuModel.Page.Game or OptionsMenuModel.Page.Chat
                    or OptionsMenuModel.Page.Mouse)
                    => rows.ToList().FindIndex(r => r.Command == OptionsMenuModel.OptionsCommand.OpenGameMenu),
                (OptionsMenuModel.Page.Game, OptionsMenuModel.Page.Chat)
                    => rows.ToList().FindIndex(r => r.Command == OptionsMenuModel.OptionsCommand.OpenChatMenu),
                (OptionsMenuModel.Page.Game, OptionsMenuModel.Page.Mouse)
                    => rows.ToList().FindIndex(r => r.Command == OptionsMenuModel.OptionsCommand.OpenMouseMenu),
                _ => -1,
            };
            Assert.True(target >= 0, "the page is reachable from here");
            menu.Row0 = target;
            menu.Activate(State);
        }
        return menu;
    }

    private static readonly OptionsMenuModel.Page[] Pages =
    [
        OptionsMenuModel.Page.Root, OptionsMenuModel.Page.Sound, OptionsMenuModel.Page.Game,
        OptionsMenuModel.Page.Chat, OptionsMenuModel.Page.Mouse, OptionsMenuModel.Page.Visuals,
    ];

    /// <summary>Every row of one page drawn at one width; the selection is row 0.</summary>
    private static List<OptionsMenuModel.DrawnLine> Drawn(OptionsMenuModel menu, float width)
    {
        var rows = menu.Rows(State);
        var drawn = new List<OptionsMenuModel.DrawnLine>(rows.Count);
        for (int i = 0; i < rows.Count; i++)
            drawn.Add(OptionsMenuModel.ClipLine(i == menu.Row0 ? "> " : "  ",
                rows[i].Label, rows[i].Detail, rows[i].Hotkey, Room(width), Measure));
        return drawn;
    }

    [Fact]
    public void Nothing_is_cut_in_a_1920_wide_window()
    {
        foreach (OptionsMenuModel.Page page in Pages)
        {
            var menu = page == OptionsMenuModel.Page.Visuals ? VisualsPage() : Page(page);
            var drawn = Drawn(menu, 1920f);
            for (int i = 0; i < drawn.Count; i++)
                Assert.False(drawn[i].Cut, $"{page} row {i} \"{menu.Rows(State)[i].Label}\" is cut at 1920 wide");
        }
    }

    [Fact]
    public void At_1280_only_the_longest_note_line_is_cut()
    {
        // The one line whose whole text (name, state, explanation AND the
        // "inactive" note) outruns the 1148 px the band leaves at 1280 wide.
        var menu = VisualsPage();
        var drawn = Drawn(menu, 1280f);
        var rows = menu.Rows(State);
        var cut = new List<string>();
        for (int i = 0; i < drawn.Count; i++) if (drawn[i].Cut) cut.Add(rows[i].Label);
        Assert.Equal(["Cockpit display: off - your gauges and weapon on the cabin's console (only while the cabin is drawn) (inactive: needs Cockpit interior)"], cut);
    }

    [Theory]
    [InlineData(800f)]
    [InlineData(960f)]
    public void The_visuals_page_is_cut_in_a_small_window(float width)
    {
        var menu = VisualsPage();
        var drawn = Drawn(menu, width);
        var rows = menu.Rows(State);
        var cut = new List<string>();
        for (int i = 0; i < drawn.Count; i++) if (drawn[i].Cut) cut.Add(rows[i].Label);
        foreach (string label in cut) output.WriteLine($"cut at {width:0}: {label}");
        Assert.NotEmpty(cut);
        if (width == 800f)
            // The brief's own example: the thrust-key row runs out of the window.
            Assert.Contains(cut, l => l.StartsWith("Engine glow follows thrust"));
    }

    [Fact]
    public void Name_state_and_key_stay_whole_and_the_key_ends_the_line()
    {
        foreach (float width in new[] { 800f, 960f, 1280f, 1920f })
        foreach (OptionsMenuModel.Page page in Pages)
        {
            var menu = page == OptionsMenuModel.Page.Visuals ? VisualsPage() : Page(page);
            var rows = menu.Rows(State);
            var drawn = Drawn(menu, width);
            for (int i = 0; i < rows.Count; i++)
            {
                var line = drawn[i];
                if (!line.Cut) continue;
                string prefix = i == menu.Row0 ? "> " : "  ";
                // The name and the state: everything before the " - " the explanation hangs on.
                int split = rows[i].Label.Length - rows[i].Detail!.Length;
                string head = rows[i].Label[..(split - 3)];
                Assert.StartsWith(prefix + head + " - ", line.Text);
                string hot = rows[i].Hotkey == '\0' ? "" : $"  ({rows[i].Hotkey})";
                // The explanation ends in "..." and the key in brackets stays at
                // the very end of the line.
                string body = hot.Length > 0 ? line.Text[..^hot.Length] : line.Text;
                Assert.EndsWith("...", body);
                if (hot.Length > 0) Assert.EndsWith(hot, line.Text);   // the key stays at the end
                Assert.True(Measure(line.Text) <= Room(width), $"the cut line still overflows at {width:0}: {line.Text}");
                // The kept explanation is a whole-word prefix of the original.
                string kept = body[(prefix + head + " - ").Length..^"...".Length];
                if (kept.Length > 0)
                    Assert.StartsWith(kept + " ", rows[i].Detail + " ") ;
            }
        }
    }

    [Fact]
    public void The_wrapped_explanation_stays_inside_the_window()
    {
        foreach (float width in new[] { 800f, 960f })
        foreach (OptionsMenuModel.Page page in Pages)
        {
            var menu = page == OptionsMenuModel.Page.Visuals ? VisualsPage() : Page(page);
            var rows = menu.Rows(State);
            var drawn = Drawn(menu, width);
            for (int i = 0; i < rows.Count; i++)
            {
                if (!drawn[i].Cut) continue;
                var lines = OptionsMenuModel.WrapWords(drawn[i].Detail!, Room(width), Measure);
                Assert.NotEmpty(lines);
                foreach (string wrapped in lines)
                    Assert.True(Measure(wrapped) <= Room(width),
                        $"wrapped line overflows at {width:0}: {wrapped}");
                // Nothing is lost: the wrapped lines carry every word once.
                string rejoined = string.Join(' ', lines);
                Assert.Equal(rows[i].Detail, rejoined);
            }
        }
    }

    [Fact]
    public void The_scroll_window_reserves_the_detail_room_only_where_something_was_cut()
    {
        var menu = VisualsPage();
        const float room = 58f;
        var without = menu.Scroll(State, 540f, false);
        var with = menu.Scroll(State, 540f, false, room);
        Assert.True(with.Scrolls);
        Assert.True(with.Count < without.Count, "the wrapped detail takes its room from the scroll window");
        Assert.InRange(menu.Row0, with.First, with.First + with.Count - 1);

        // A page where nothing was cut (room 0) keeps the pre-VP1 geometry exactly.
        var root = new OptionsMenuModel();
        var plain = root.Scroll(State, 540f, false);
        var same = root.Scroll(State, 540f, false, 0f);
        Assert.Equal(plain.FirstY, same.FirstY);
        Assert.Equal(plain.RowStep, same.RowStep);
        Assert.Equal(plain.Count, same.Count);
    }

    /// <summary>VP2 item 5 — on the Sound page 'M' IS the Music row's hotkey
    /// (native idmToggleMusic, WinTrek.cpp:4492). The same press used to act
    /// twice — the row toggled the music and the global M key toggled it back
    /// (SD1, SOUND_LARGE_BATTLES_SD1.md:224). The global toggle now yields to
    /// the row's hotkey.</summary>
    [Fact]
    public void The_music_letter_is_not_acted_twice_on_the_sound_page()
    {
        // The row carries the hotkey and issues the toggle...
        var sound = Page(OptionsMenuModel.Page.Sound);
        Assert.Equal(OptionsMenuModel.OptionsCommand.ToggleMusic, sound.CommandForHotkey('M', State));
        // ...and the screen skips the global music toggle when the page used the
        // letter as a row hotkey (the one-line fix in Game1.OptionsMenu.cs).
        string? root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "src", "Allegiance.ClientCore.Game", "Game1.cs")))
            root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        string source = File.ReadAllText(Path.Combine(root!, "src", "Allegiance.ClientCore.Game", "Game1.OptionsMenu.cs"));
        Assert.Contains("Press(Keys.M) && !hotkeyRan && OptionsMusic is not null", source);
    }
}
