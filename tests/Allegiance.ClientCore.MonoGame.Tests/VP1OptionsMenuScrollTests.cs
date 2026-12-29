using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Rendering;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// VP1 — the options pages scroll when they do not fit: the Visuals page at
/// 960x540 used to run its top rows off the screen and over the title. The
/// scroll window is the challenge list's pattern (MA-037,
/// <c>ChallengeScreenModel.Window</c>): the highlight is always in the drawn
/// window, movement still wraps, and a page that fits keeps the pre-VP1
/// layout exactly (<c>OptionsMenuModel.LayoutRows</c>, P982).
/// </summary>
public sealed class VP1OptionsMenuScrollTests
{
    /// <summary>A desktop client's state: the Visuals page carries the sky,
    /// the sun glare and the antialiasing rows on top of the flag table; the
    /// Sound and Game pages carry their desktop-only rows.</summary>
    private static readonly OptionsMenuModel.OptionsState State = new(
        MusicOn: true, FilterChatsToAll: false, LinearControls: false,
        FlipY: false, VirtualJoystick: false, Deadzone: 0.1f,
        VoiceCaptionsOn: false,
        Antialiasing: Antialiasing.Off,
        SkyTier: "native",
        SunGlare: Rendering.Sky.SunGlare.Normal,
        RecordMatches: true);

    /// <summary>Open the production way: root row "Visuals >" activates.</summary>
    private static OptionsMenuModel VisualsPage()
    {
        var menu = new OptionsMenuModel();
        menu.Row0 = IndexOf(menu.Rows(State), r => r.Command == OptionsMenuModel.OptionsCommand.OpenVisualsMenu);
        Assert.Equal(OptionsMenuModel.OptionsCommand.OpenVisualsMenu, menu.Rows(State)[menu.Row0].Command);
        menu.Activate(State);
        Assert.Equal(OptionsMenuModel.Page.Visuals, menu.Current);
        return menu;
    }

    private static int IndexOf(IReadOnlyList<OptionsMenuModel.Row> rows,
        System.Func<OptionsMenuModel.Row, bool> match)
    {
        for (int i = 0; i < rows.Count; i++) if (match(rows[i])) return i;
        return -1;
    }

    private static OptionsMenuModel Page(OptionsMenuModel.Page page)
    {
        var menu = new OptionsMenuModel();
        while (menu.Current != page)
        {
            // Descend level by level (root -> Game -> Chat or Mouse).
            var rows = menu.Rows(State);
            int target = (menu.Current, page) switch
            {
                (OptionsMenuModel.Page.Root, OptionsMenuModel.Page.Sound)
                    => IndexOf(rows, r => r.Command == OptionsMenuModel.OptionsCommand.OpenSoundMenu),
                (OptionsMenuModel.Page.Root, OptionsMenuModel.Page.Game or OptionsMenuModel.Page.Chat
                    or OptionsMenuModel.Page.Mouse)
                    => IndexOf(rows, r => r.Command == OptionsMenuModel.OptionsCommand.OpenGameMenu),
                (OptionsMenuModel.Page.Game, OptionsMenuModel.Page.Chat)
                    => IndexOf(rows, r => r.Command == OptionsMenuModel.OptionsCommand.OpenChatMenu),
                (OptionsMenuModel.Page.Game, OptionsMenuModel.Page.Mouse)
                    => IndexOf(rows, r => r.Command == OptionsMenuModel.OptionsCommand.OpenMouseMenu),
                _ => -1,
            };
            Assert.True(target >= 0, "the page is reachable from here");
            menu.Row0 = target;
            menu.Activate(State);
        }
        return menu;
    }

    [Fact]
    public void A_page_that_fits_does_not_scroll_and_keeps_the_old_layout()
    {
        var menu = new OptionsMenuModel();   // root, five rows
        var rows = menu.Rows(State);
        var win = menu.Scroll(State, 1080f, false);
        Assert.False(win.Scrolls);
        Assert.Equal(0, win.First);
        Assert.Equal(rows.Count, win.Count);
        Assert.False(win.MoreAbove);
        Assert.False(win.MoreBelow);
        // The geometry is LayoutRows' — the pre-VP1 pixels.
        var (firstY, step) = OptionsMenuModel.LayoutRows(1080f, rows.Count);
        Assert.Equal(firstY, win.FirstY);
        Assert.Equal(step, win.RowStep);

        // The Visuals page is too long for 1920x1080 (41 rows at the 24 px step
        // would start at y 42, through the title), so it starts under the title
        // and scrolls; 2000 lines hold all of it (LA1 added the row that no longer fits into 1600).
        var visuals = VisualsPage();
        int count = visuals.Rows(State).Count;
        Assert.True(count > 30, "the Visuals page is the long one");
        var full = visuals.Scroll(State, 1080f, false);
        Assert.True(full.Scrolls);
        Assert.Equal(OptionsMenuModel.ScrollTop, full.FirstY);
        var big = visuals.Scroll(State, 2000f, false);
        Assert.False(big.Scrolls);
        Assert.Equal(0, big.First);
        Assert.Equal(count, big.Count);
        Assert.True(big.FirstY >= OptionsMenuModel.ScrollTop);
    }

    [Fact]
    public void Scrolling_to_the_last_row_keeps_it_in_view_and_says_more_above()
    {
        var menu = VisualsPage();
        int count = menu.Rows(State).Count;
        menu.Row0 = count - 1;
        var win = menu.Scroll(State, 540f, false);
        Assert.True(win.Scrolls);
        Assert.Equal(OptionsMenuModel.ScrollTop, win.FirstY);
        Assert.InRange(menu.Row0, win.First, win.First + win.Count - 1);
        Assert.Equal(count, win.First + win.Count);   // the window ends at the last row
        Assert.True(win.MoreAbove);
        Assert.False(win.MoreBelow);
    }

    [Fact]
    public void Wrap_around_still_wraps_and_the_window_follows_to_the_top()
    {
        var menu = VisualsPage();
        int count = menu.Rows(State).Count;
        menu.Row0 = count - 1;
        menu.Move(1, State);
        Assert.Equal(0, menu.Row0);                   // today's wrap, unchanged
        var win = menu.Scroll(State, 540f, false);
        Assert.Equal(0, win.First);
        Assert.False(win.MoreAbove);
        Assert.True(win.MoreBelow);
        menu.Move(-1, State);                         // and back over the end
        Assert.Equal(count - 1, menu.Row0);
        win = menu.Scroll(State, 540f, false);
        Assert.Equal(count, win.First + win.Count);
        Assert.True(win.MoreAbove);
    }

    [Fact]
    public void A_click_hits_the_row_drawn_there_when_scrolled()
    {
        var menu = VisualsPage();
        int count = menu.Rows(State).Count;
        menu.Row0 = count - 1;                        // scrolled to the bottom
        var win = menu.Scroll(State, 540f, false);
        float bandTop = win.FirstY + (win.Count - 1) * win.RowStep - 4f;
        // A point inside the last DRAWN band hits the page's last row.
        Assert.Equal(count - 1, menu.HitRow(960f, 540f, 480f, bandTop + 10f, State, false));
        // Above the window (over the title band) there is no row to hit.
        Assert.Equal(-1, menu.HitRow(960f, 540f, 480f, win.FirstY - 10f, State, false));
        // Outside the band column there is no row to hit.
        Assert.Equal(-1, menu.HitRow(960f, 540f, 10f, bandTop + 10f, State, false));
    }

    [Theory]
    [InlineData(480f)]
    [InlineData(540f)]
    [InlineData(720f)]
    public void The_selected_row_is_always_in_view(float height)
    {
        var menu = VisualsPage();
        int count = menu.Rows(State).Count;
        for (int row = 0; row < count; row++)
        {
            menu.Row0 = row;
            var win = menu.Scroll(State, height, false);
            Assert.True(win.Scrolls, "the Visuals page is longer than these windows");
            Assert.InRange(row, win.First, win.First + win.Count - 1);
            Assert.True(win.Count <= Math.Max(1, (int)((height - 48f - OptionsMenuModel.ScrollTop) / win.RowStep)));
        }
    }

    /// <summary>VP1 item 4 — which pages fit and which scroll at the three
    /// window sizes, with a desktop client's state. Only the Visuals page is
    /// longer than a small window; every other page keeps its old layout.</summary>
    [Theory]
    [InlineData(800f, 480f)]
    [InlineData(960f, 540f)]
    [InlineData(1280f, 720f)]
    public void Only_the_visuals_page_overflows_a_small_window(float width, float height)
    {
        foreach (OptionsMenuModel.Page page in new[]
        {
            OptionsMenuModel.Page.Root, OptionsMenuModel.Page.Sound, OptionsMenuModel.Page.Game,
            OptionsMenuModel.Page.Chat, OptionsMenuModel.Page.Mouse,
        })
        {
            var menu = Page(page);
            var win = menu.Scroll(State, height, false);
            Assert.False(win.Scrolls, $"{page} fits at {width:0}x{height:0}");
            Assert.Equal(0, win.First);
            Assert.Equal(menu.Rows(State).Count, win.Count);
        }
        var visuals = VisualsPage();
        Assert.True(visuals.Scroll(State, height, false).Scrolls, $"Visuals scrolls at {width:0}x{height:0}");
    }
}