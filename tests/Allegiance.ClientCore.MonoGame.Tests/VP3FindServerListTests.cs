using Allegiance.ClientCore.MonoGame.Discovery;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// VP3 — the Find Server list fits the window and its cursor stays on one
/// SERVER. The screen used to draw every found server from y 120 in steps of 26,
/// straight through the password line and the hint, and the cursor was a row
/// number, so a refreshed/sorted list slid another game under it.
///
/// The model under test is <see cref="IntroFindServerWindow"/>: the window is the
/// challenge list's / VP1 options pages' clamp (the selection is never above the
/// window's first row nor below its last), the bottom block it must clear is the
/// real one drawn by <c>DrawIntroFindServer</c> (password line h - 74, F8 checkbox
/// h - 52, hint h - 26, plus the requirement line at h - 104 when the selected
/// server advertises a password), and the cursor follows
/// <see cref="DiscoveredServer.HostPort"/> — the key
/// <see cref="IntroFindServerList.FilterAndSort"/> de-duplicates by.
/// </summary>
public sealed class VP3FindServerListTests
{
    /// <summary>The HUD small font is 14 px (Content/HUD.spritefont), whose line
    /// spacing is ~17 px; 18 is the conservative figure the sign's line is
    /// checked against.</summary>
    private const float HudLineHeight = 18f;

    private static DiscoveredServer Server(string name, int port, bool password = false)
        => new(name, "127.0.0.1", port, DiscoverySource.Lan, 0, name, 1, 8, "1", "", PasswordRequired: password);

    /// <summary>The production list: de-duplicated, max-player filtered and sorted
    /// by name (<see cref="IntroFindServerList.FilterAndSort"/>).</summary>
    private static List<DiscoveredServer> Rows(int count)
        => IntroFindServerList.FilterAndSort(
            Enumerable.Range(0, count).Select(i => Server($"Server {i + 1:00}", 6000 + i)));

    // ── item 1: how many rows fit at each size ──────────────────────────────

    /// <summary>Rows that fit above the bottom block, computed from the drawn
    /// geometry: first row y 120, a row's band from y - 3 and 20 tall (step 26),
    /// 4 px kept clear of the first fixed line. The password line is the
    /// requirement line a protected selection adds at h - 104.</summary>
    [Theory]
    [InlineData(800f, 480f, 11, 10)]
    [InlineData(960f, 540f, 13, 12)]
    [InlineData(1280f, 720f, 20, 19)]
    [InlineData(1920f, 1080f, 34, 33)]
    public void How_many_rows_fit_at_each_size(float width, float height, int open, int passwordLine)
    {
        _ = width;
        Assert.Equal(open, IntroFindServerWindow.Capacity(height, requirementLine: false));
        Assert.Equal(passwordLine, IntroFindServerWindow.Capacity(height, requirementLine: true));
    }

    /// <summary>
    /// Ten servers — the list the brief names — fit at the smallest window with
    /// the password requirement line drawn, and a 60-server list never does.
    /// </summary>
    [Theory]
    [InlineData(800f, 480f)]
    [InlineData(960f, 540f)]
    [InlineData(1280f, 720f)]
    [InlineData(1920f, 1080f)]
    public void Ten_servers_fit_and_sixty_scroll(float width, float height)
    {
        _ = width;
        var ten = Rows(10);
        var win = new IntroFindServerWindow();
        win.Select(ten, 9);
        var small = win.Scroll(ten, height, requirementLine: true);
        Assert.False(small.Scrolls);
        Assert.Equal(10, small.Count);

        var sixty = Rows(60);
        var tall = new IntroFindServerWindow();
        tall.Select(sixty, 30);
        var longList = tall.Scroll(sixty, height, requirementLine: false);
        Assert.True(longList.Scrolls);
        Assert.True(longList.Count < 60);
        Assert.InRange(longList.Selected, longList.First, longList.First + longList.Count - 1);
    }

    // ── the selected row is always drawn ────────────────────────────────────

    [Theory]
    [InlineData(800f, 480f)]
    [InlineData(960f, 540f)]
    [InlineData(1280f, 720f)]
    [InlineData(1920f, 1080f)]
    public void The_selected_row_is_always_inside_the_window(float width, float height)
    {
        _ = width;
        foreach (int count in new[] { 0, 1, 10, 60 })
        {
            var list = Rows(count);
            var win = new IntroFindServerWindow();
            if (count == 0)
            {
                var empty = win.Scroll(list, height, requirementLine: false);
                Assert.Equal(0, empty.Count);
                Assert.False(empty.MoreAbove || empty.MoreBelow);
                Assert.Equal("", IntroFindServerWindow.Sign(empty.MoreAbove, empty.MoreBelow));
                continue;
            }
            for (int row = 0; row < count; row++)
            {
                foreach (bool requirementLine in new[] { false, true })
                {
                    win.Select(list, row);
                    var window = win.Scroll(list, height, requirementLine);
                    // The cursor is on the row it was put on...
                    Assert.Equal(row, window.Selected);
                    // ...and that row is one of the drawn ones.
                    Assert.InRange(window.Selected, window.First, window.First + window.Count - 1);
                    float rowY = window.FirstY + (window.Selected - window.First) * window.RowStep;
                    Assert.True(rowY + IntroFindServerWindow.BandTop + IntroFindServerWindow.BandHeight
                                <= IntroFindServerWindow.RowsBottom(height, requirementLine),
                        $"{count} servers, row {row}, {width:0}x{height:0}: the selected band is above the bottom lines");
                }
            }
        }
    }

    [Theory]
    [InlineData(800f, 480f)]
    [InlineData(960f, 540f)]
    [InlineData(1280f, 720f)]
    [InlineData(1920f, 1080f)]
    public void The_first_and_the_last_row_are_reached_and_the_sign_says_where_to_go(float width, float height)
    {
        _ = width;
        var list = Rows(60);
        var win = new IntroFindServerWindow();
        win.Select(list, 0);
        var top = win.Scroll(list, height, requirementLine: false);
        Assert.Equal(0, top.First);
        Assert.Equal(0, top.Selected);
        Assert.False(top.MoreAbove);
        Assert.True(top.MoreBelow);

        win.Select(list, 59);
        var bottom = win.Scroll(list, height, requirementLine: false);
        Assert.Equal(59, bottom.Selected);
        Assert.Equal(60, bottom.First + bottom.Count);   // the window ends at the last row
        Assert.True(bottom.MoreAbove);
        Assert.False(bottom.MoreBelow);
        Assert.Equal("^ more above", IntroFindServerWindow.Sign(bottom.MoreAbove, bottom.MoreBelow));
        Assert.Equal("v more below", IntroFindServerWindow.Sign(top.MoreAbove, top.MoreBelow));
        Assert.Equal("^ more above   v more below",
            IntroFindServerWindow.Sign(true, true));

        // Back to the top: the window follows, and nothing is above it again.
        win.Select(list, 0);
        var again = win.Scroll(list, height, requirementLine: false);
        Assert.Equal(0, again.First);
        Assert.False(again.MoreAbove);
    }

    /// <summary>Nothing the list draws — a row's band or the "there is more" line —
    /// lands on the password edit line, the F8 checkbox line, the hint, or the
    /// requirement line above them.</summary>
    [Theory]
    [InlineData(800f, 480f)]
    [InlineData(960f, 540f)]
    [InlineData(1280f, 720f)]
    [InlineData(1920f, 1080f)]
    public void Nothing_is_drawn_over_the_lines_at_the_bottom(float width, float height)
    {
        _ = width;
        var list = Rows(60);
        foreach (bool requirementLine in new[] { false, true })
        {
            for (int row = 0; row < 60; row++)
            {
                var win = new IntroFindServerWindow();
                win.Select(list, row);
                var window = win.Scroll(list, height, requirementLine);
                float lastBottom = window.FirstY + (window.Count - 1) * window.RowStep
                                   + IntroFindServerWindow.BandTop + IntroFindServerWindow.BandHeight;
                Assert.True(lastBottom <= height - IntroFindServerWindow.PasswordLineTop - 4f ||
                            lastBottom <= height - IntroFindServerWindow.RequirementLineTop - 4f,
                    $"row {row}: the last band ends at {lastBottom}, over the bottom lines");
                Assert.True(lastBottom < height - 74f, "the password line is at h - 74");
                Assert.True(lastBottom < height - 52f, "the checkbox line is at h - 52");
                Assert.True(lastBottom < height - 26f, "the hint is at h - 26");
                if (!window.Scrolls) continue;
                // The sign is one text line right under the last drawn row.
                Assert.True(window.SignY + HudLineHeight <= height - IntroFindServerWindow.PasswordLineTop,
                    $"row {row}: the sign ends at {window.SignY + HudLineHeight}, over the password line");
                Assert.True(window.SignY > window.FirstY + (window.Count - 1) * window.RowStep,
                    "the sign sits under the last drawn row");
            }
        }
    }

    /// <summary>The ruleset warning (MA-042, drawn upward from h - 82 / h - 110)
    /// and the join refusal line (P970, h - 132) are above the password block, so
    /// the rows must clear them too: the window gives up that room.</summary>
    [Theory]
    [InlineData(800f, 480f)]
    [InlineData(960f, 540f)]
    [InlineData(1280f, 720f)]
    [InlineData(1920f, 1080f)]
    public void The_lines_above_the_password_block_take_their_room_from_the_window(float width, float height)
    {
        _ = width;
        var list = Rows(60);
        var win = new IntroFindServerWindow();
        win.Select(list, 30);
        var plain = win.Scroll(list, height, requirementLine: false);
        // The refusal line sits at h - 132; the password line at h - 74.
        const float RefusalRoom = 132f - 74f;
        var refused = win.Scroll(list, height, requirementLine: false, extraRoom: RefusalRoom);
        Assert.True(refused.Count < plain.Count, "the refusal line costs the window at least a row");
        Assert.InRange(refused.Selected, refused.First, refused.First + refused.Count - 1);
        float lastBottom = refused.FirstY + (refused.Count - 1) * refused.RowStep
                           + IntroFindServerWindow.BandTop + IntroFindServerWindow.BandHeight;
        Assert.True(lastBottom <= height - 132f - IntroFindServerWindow.BottomGap,
            "the last row is above the refusal line");

        // A three-line ruleset warning: 3 lines above the h - 82 start, which is
        // 8 px over the password line's own top.
        var warned = win.Scroll(list, height, requirementLine: false, extraRoom: 3f * HudLineHeight - 8f);
        Assert.True(warned.Count < plain.Count);
        Assert.InRange(warned.Selected, warned.First, warned.First + warned.Count - 1);

        // Ten servers fit at the smallest window — unless the refusal line is up.
        var ten = Rows(10);
        var tenWin = new IntroFindServerWindow();
        tenWin.Select(ten, 9);
        Assert.False(tenWin.Scroll(ten, height, requirementLine: true, extraRoom: 0f).Scrolls);
        if (height <= 480f)
            Assert.True(tenWin.Scroll(ten, height, requirementLine: true, extraRoom: RefusalRoom).Scrolls);
    }

    // ── item 5: a list that fits looks as it did ────────────────────────────

    /// <summary>A list that fits is drawn by the same loop at the old geometry:
    /// first row y 120, step 26, every row, no sign. <c>DrawIntroFindServer</c>
    /// takes its first row and step from these constants, so equal numbers mean
    /// the same pixels for anything that fits.</summary>
    [Theory]
    [InlineData(800f, 480f, 10)]
    [InlineData(960f, 540f, 10)]
    [InlineData(1280f, 720f, 10)]
    [InlineData(1920f, 1080f, 10)]
    [InlineData(1920f, 2160f, 60)]
    public void A_list_that_fits_draws_every_row_at_the_old_geometry(float width, float height, int count)
    {
        _ = width;
        var list = Rows(count);
        var win = new IntroFindServerWindow();
        win.Select(list, count - 1);
        foreach (bool requirementLine in new[] { false, true })
        {
            var window = win.Scroll(list, height, requirementLine);
            Assert.False(window.Scrolls);
            Assert.Equal(0, window.First);
            Assert.Equal(count, window.Count);
            Assert.Equal(120f, window.FirstY);
            Assert.Equal(26f, window.RowStep);
            Assert.False(window.MoreAbove);
            Assert.False(window.MoreBelow);
        }
    }

    // ── item 3: the cursor follows its server, not a row number ─────────────

    /// <summary>A new server sorting above the cursor takes a row before it: the
    /// cursor's server keeps its highlight (a plain index would now sit on the
    /// newcomer).</summary>
    [Fact]
    public void The_cursor_follows_its_server_when_another_appears_above_it()
    {
        var list = Rows(3);                       // Server 01, 02, 03
        var win = new IntroFindServerWindow();
        win.Select(list, 1);                      // Server 02
        string key = win.SelectedKey!;
        Assert.Equal(list[1].HostPort, key);

        var grown = IntroFindServerList.FilterAndSort(list.Append(Server("Server 00", 5999)));
        var window = win.Scroll(grown, 1080f, requirementLine: false);
        Assert.Equal(key, win.SelectedKey);
        Assert.Equal("Server 02", grown[window.Selected].Name);
        Assert.Equal(2, window.Selected);         // it moved down a row
        Assert.InRange(window.Selected, window.First, window.First + window.Count - 1);
    }

    /// <summary>More servers below the cursor do not move it, and a server added
    /// after the cursor's own row keeps the row it had.</summary>
    [Fact]
    public void The_cursor_keeps_its_row_when_servers_appear_below_or_after()
    {
        var list = Rows(60);
        var win = new IntroFindServerWindow();
        win.Select(list, 20);
        string key = win.SelectedKey!;
        var before = win.Scroll(list, 720f, requirementLine: false);

        var grown = IntroFindServerList.FilterAndSort(list.Append(Server("Server 99", 6099)));
        var after = win.Scroll(grown, 720f, requirementLine: false);
        Assert.Equal(key, win.SelectedKey);
        Assert.Equal(20, after.Selected);
        Assert.Equal(before.First, after.First);
    }

    /// <summary>"Change order": the same servers handed over sorted differently —
    /// the cursor goes where its server went.</summary>
    [Fact]
    public void The_cursor_follows_its_server_when_the_order_changes()
    {
        var list = Rows(4);                       // 01, 02, 03, 04
        var win = new IntroFindServerWindow();
        win.Select(list, 0);                      // Server 01
        string key = win.SelectedKey!;

        var reversed = Enumerable.Reverse(list).ToList();
        var window = win.Scroll(reversed, 1080f, requirementLine: false);
        Assert.Equal(key, win.SelectedKey);
        Assert.Equal(3, window.Selected);
        Assert.Equal("Server 01", reversed[window.Selected].Name);
    }

    /// <summary>Its own server vanishes: the cursor lands on the neighbour that
    /// took its row (the next one), and on the last row when it was the last one.</summary>
    [Fact]
    public void The_cursor_goes_to_a_neighbour_when_its_server_vanishes()
    {
        var list = Rows(4);                       // 01 .. 04
        var win = new IntroFindServerWindow();
        win.Select(list, 1);                      // Server 02
        var without = list.Where(s => s.Name != "Server 02").ToList();
        var window = win.Scroll(without, 1080f, requirementLine: false);
        Assert.Equal("Server 03", without[window.Selected].Name);   // the row that moved up
        Assert.Equal(without[window.Selected].HostPort, win.SelectedKey);

        win.Select(list, 3);                      // Server 04, the last row
        var withoutLast = list.Where(s => s.Name != "Server 04").ToList();
        var last = win.Scroll(withoutLast, 1080f, requirementLine: false);
        Assert.Equal("Server 03", withoutLast[last.Selected].Name);  // the previous neighbour
        Assert.InRange(last.Selected, 0, withoutLast.Count - 1);

        // Every server gone: no cursor, an empty window, no sign.
        var none = win.Scroll(new List<DiscoveredServer>(), 1080f, requirementLine: false);
        Assert.Equal(0, none.Count);
        Assert.Null(win.SelectedKey);
        Assert.False(none.Scrolls);

        // One comes back: the cursor takes it rather than pointing at nothing.
        var back = win.Scroll(Rows(1), 1080f, requirementLine: false);
        Assert.Equal(1, back.Count);
        Assert.Equal(0, back.Selected);
        Assert.NotNull(win.SelectedKey);
    }

    /// <summary>Sixty servers with five appearing above the cursor: it keeps its
    /// server, its row moved by five, and it is still drawn.</summary>
    [Theory]
    [InlineData(800f, 480f)]
    [InlineData(960f, 540f)]
    [InlineData(1280f, 720f)]
    [InlineData(1920f, 1080f)]
    public void A_changing_long_list_keeps_the_cursor_on_its_server_and_in_view(float width, float height)
    {
        _ = width;
        var list = Rows(60);
        var win = new IntroFindServerWindow();
        win.Select(list, 40);
        string key = win.SelectedKey!;
        var first = win.Scroll(list, height, requirementLine: false);
        Assert.InRange(first.Selected, first.First, first.First + first.Count - 1);

        // Five servers that sort above every existing one change every index.
        var grown = IntroFindServerList.FilterAndSort(list.Concat(
            Enumerable.Range(0, 5).Select(i => Server($"Another 0{i}", 7000 + i))));
        var second = win.Scroll(grown, height, requirementLine: false);
        Assert.Equal(key, win.SelectedKey);
        Assert.Equal("Server 41", grown[second.Selected].Name);
        Assert.Equal(45, second.Selected);
        Assert.InRange(second.Selected, second.First, second.First + second.Count - 1);

        // And the server the cursor is on then vanishes: the neighbour takes over.
        var shrunk = grown.Where(s => s.Name != "Server 41").ToList();
        var third = win.Scroll(shrunk, height, requirementLine: false);
        Assert.Equal("Server 42", shrunk[third.Selected].Name);
        Assert.InRange(third.Selected, third.First, third.First + third.Count - 1);
    }

    /// <summary>Up/down still wrap at both ends (the screen's own rule) and the
    /// wrap sets the cursor's server.</summary>
    [Fact]
    public void Moving_wraps_and_takes_the_new_server()
    {
        var list = Rows(3);
        var win = new IntroFindServerWindow();
        win.Move(list, -1);
        Assert.Equal("Server 03", list[win.Selected].Name);      // wraps to the last
        win.Move(list, +1);
        Assert.Equal("Server 01", list[win.Selected].Name);      // and past the end
        Assert.Equal(list[win.Selected].HostPort, win.SelectedKey);
    }

    /// <summary>The window does not move under a still cursor: two frames with the
    /// same list give the same window.</summary>
    [Fact]
    public void The_window_is_stable_between_frames()
    {
        var list = Rows(60);
        var win = new IntroFindServerWindow();
        win.Select(list, 30);
        var first = win.Scroll(list, 540f, requirementLine: false);
        var second = win.Scroll(list, 540f, requirementLine: false);
        Assert.Equal(first.First, second.First);
        Assert.Equal(first.Count, second.Count);
        Assert.Equal(first.SignY, second.SignY);
    }
}
