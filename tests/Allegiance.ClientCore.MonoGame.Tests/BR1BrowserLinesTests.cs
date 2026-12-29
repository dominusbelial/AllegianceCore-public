using System.Text;
using Allegiance.ClientCore.MonoGame;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// BR1 — the server browser's three long lines (the sort-header bar, the
/// password/remember line and the bottom key hints) plus the GAME DETAILS
/// panel's address line must survive a small window: no text outside the
/// window, no two lines on top of each other, and at 1920x1080 nothing moves
/// and nothing wraps. The decisions live in <see cref="LobbyBandLayout"/>
/// (pure, like GD1's <c>DetailsPanel</c>), so they are tested here without a
/// graphics device — and NO pictures are taken (the brief: Claude takes the
/// real ones).
///
/// <para><b>Font metrics.</b> The small HUD font is 14 px DejaVu Sans Mono
/// (Content/HUD.spritefont); its advance is 1233/2048 em = <b>8.43 px per
/// glyph</b> — measured from the bundled ttf in
/// <see cref="The_bundled_mono_font_bakes_8_43_px_per_glyph"/>. The brief's
/// "11 px per letter" is the deliberately wider MinimapLayoutTests face, not
/// the real one; both widths are swept here so the wrap holds either way.
/// The line spacing is swept like GD1's, because the real face's spacing is
/// a draw-path input the geometry must survive.</para>
/// </summary>
public sealed class BR1BrowserLinesTests
{
    // The real face: DejaVu Sans Mono, 14 px, advance 1233/2048 em.
    public const float RealCharWidth = 14f * 1233f / 2048f;   // 8.4287...
    // The brief's claimed width (the wide MinimapLayoutTests test face).
    public const float WideCharWidth = 11f;

    public static float[] CharWidths => [RealCharWidth, WideCharWidth];
    public static float[] Spacings => [14f, 17f, 18f, 22f, 23f];

    public static (int W, int H)[] Sizes => [(800, 480), (1024, 768), (1280, 720), (1920, 1080)];

    // The pre-BR1 footer strings, byte-for-byte (Game1.Session.cs DrawLobby).
    public const string DefaultFooter =
        "UP/DOWN   ENTER join   F find   L filters   P player   I details   C reset   ARROWS+SPACE sort   R refresh   ESC back";
    public const string FilterFooter =
        "TYPE to filter   BACKSPACE delete   UP/DOWN select   ENTER join   ESC clear";
    public const string ConnectFooter =
        "TAP a row or BUTTON   A/CONNECT join   Y ADD   X EDIT   B back";

    // The worst-case password segments: a fully typed, focused edit line with
    // the join-key suffix (KeyBinding labels "Tab"/"Enter"), and a saved
    // remember line.
    public const string WorstEdit =
        "Tab game password: *************** (15/15)_  (Enter join)";
    public const string WorstRemember = "F8 remember password for this server: OFF  (saved)";

    private static string Root()
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !Directory.Exists(Path.Combine(root, "src", "Allegiance.ClientCore.Game")))
            root = Path.GetDirectoryName(root);
        return root ?? throw new InvalidOperationException("repository root not found");
    }

    /// <summary>BR1 — the brief asks for "the letter widths of the real font
    /// (14 px DejaVu Sans Mono, 11 px per letter at the screen's size; check
    /// it)". Checked: the bundled face bakes 1233/2048 em = 8.43 px per glyph
    /// at 14 px — 11 px is the wide test face, not the real one. The wrap is
    /// swept at both widths anyway.</summary>
    [Fact]
    public void The_bundled_mono_font_bakes_8_43_px_per_glyph()
    {
        string ttf = Path.Combine(Root(), "src", "Allegiance.ClientCore.MonoGame",
            "Content", "Fonts", "DejaVuSansMono.ttf");
        byte[] font = File.ReadAllBytes(ttf);

        int Find(string tag)
        {
            int count = (font[4] << 8) | font[5];
            for (int i = 0; i < count; i++)
            {
                int off = 12 + 16 * i;
                if (Encoding.ASCII.GetString(font, off, 4) == tag)
                    return (font[off + 8] << 24) | (font[off + 9] << 16) | (font[off + 10] << 8) | font[off + 11];
            }
            throw new InvalidOperationException("table missing: " + tag);
        }

        int head = Find("head");
        int upem = (font[head + 18] << 8) | font[head + 19];
        int hhea = Find("hhea");
        int metrics = (font[hhea + 34] << 8) | font[hhea + 35];
        int hmtx = Find("hmtx");
        int first = (font[hmtx] << 8) | font[hmtx + 1];
        int last = (font[hmtx + 4 * (metrics - 1)] << 8) | font[hmtx + 4 * (metrics - 1) + 1];

        Assert.Equal(2048, upem);
        Assert.Equal(1233, first);
        Assert.Equal(first, last);                       // monospace: every glyph the same
        Assert.Equal(RealCharWidth, 14f * first / upem, 3);
        Assert.True(Math.Abs(14f * first / upem - 8.43f) < 0.01f);
        Assert.NotEqual(WideCharWidth, 14f * first / upem);   // the brief's 11 px is NOT the real face
    }

    /// <summary>The default sort state's header cells (cursor on STATUS, the
    /// reset stack marks PLAYERS reversed — LobbyGameSort.ResetFilters).</summary>
    private static IReadOnlyList<string> HeaderCells()
    {
        var sort = new LobbyGameSort();
        sort.ResetFilters();
        return sort.HeaderCells();
    }

    private static string FullHeader(IReadOnlyList<string> cells)
        => string.Join(" ", cells) + "   " + LobbyBandLayout.HeaderSuffix;

    // ── The key-hint footer ────────────────────────────────────────────────

    [Fact]
    public void Footer_fits_or_wraps_between_hints_and_stays_inside_the_window()
    {
        foreach (float charWidth in CharWidths)
        foreach (var (w, h) in Sizes)
        foreach (bool connect in new[] { false, true })
        foreach (bool filterActive in new[] { false, true })
        {
            var lines = LobbyBandLayout.WrapFooter(connect, filterActive, charWidth, w);
            string ctx = $"{w}x{h} char={charWidth:0.##} connect={connect} filter={filterActive}";
            var hints = LobbyBandLayout.FooterHints(connect, filterActive);
            var hintList = hints.ToList();

            Assert.InRange(lines.Count, 1, LobbyBandLayout.MaxLines);
            foreach (string line in lines)
            {
                // No text outside the window: the line keeps the side margin.
                Assert.True(line.Length * charWidth <= w - 2 * LobbyBandLayout.SideMargin + 0.001f,
                    $"{ctx}: line too wide: '{line}'");
                // Never inside a hint: the line is whole hints joined by the
                // three-space separator, in order.
                var tokens = line.Split("   ", StringSplitOptions.None);
                foreach (string token in tokens)
                    Assert.True(hintList.Contains(token), $"{ctx}: broken hint: '{token}'");
                var order = tokens.Select(t => hintList.IndexOf(t)).ToList();
                Assert.Equal(order, order.Order());                       // order preserved
            }
            // Every hint appears exactly once across the lines (nothing lost).
            var all = lines.SelectMany(l => l.Split("   ")).ToList();
            Assert.Equal(hints, all);

            // When it fits, nothing changes: the single line is the pre-BR1
            // string byte-for-byte.
            string original = connect ? ConnectFooter : filterActive ? FilterFooter : DefaultFooter;
            if (lines.Count == 1)
                Assert.Equal(original, lines[0]);
        }
    }

    [Fact]
    public void At_800x480_the_footer_wraps_and_at_1920x1080_it_is_unchanged()
    {
        foreach (float charWidth in CharWidths)
        {
            // The reported bug: the default key hints lose text at 800 — they
            // wrap to two lines at BOTH the real and the wide width.
            var small = LobbyBandLayout.WrapFooter(connect: false, filterActive: false, charWidth, 800f);
            Assert.Equal(2, small.Count);
            var big = LobbyBandLayout.WrapFooter(connect: false, filterActive: false, charWidth, 1920f);
            Assert.Single(big);
            Assert.Equal(DefaultFooter, big[0]);

            // The filter footer is shorter: it wraps at 800 only on the wide
            // face; the connect footer fits everywhere (it is the shortest).
            var filterSmall = LobbyBandLayout.WrapFooter(connect: false, filterActive: true, charWidth, 800f);
            Assert.Equal(FilterFooter.Length * charWidth <= 800f - 2 * LobbyBandLayout.SideMargin ? 1 : 2,
                filterSmall.Count);
            var connectSmall = LobbyBandLayout.WrapFooter(connect: true, filterActive: false, charWidth, 800f);
            Assert.Single(connectSmall);
            Assert.Equal(ConnectFooter, connectSmall[0]);
        }
    }

    [Theory]
    [InlineData(RealCharWidth)]
    [InlineData(WideCharWidth)]
    public void When_two_lines_are_not_enough_the_least_important_hints_go_first_but_the_key_hints_stay(
        float charWidth)
    {
        // A 400 px window: the full footer (112 chars) cannot fit two lines at
        // either width, so hints must drop — the kept four always survive.
        var lines = LobbyBandLayout.WrapFooter(connect: false, filterActive: false, charWidth, 400f);
        string joined = string.Join("   ", lines);

        Assert.InRange(lines.Count, 1, LobbyBandLayout.MaxLines);
        Assert.Contains("ENTER join", joined);
        Assert.Contains("F find", joined);
        Assert.Contains("I details", joined);
        Assert.Contains("ESC", joined);
        // The documented drop order: R refresh is the first to go.
        Assert.DoesNotContain("R refresh", joined);
        foreach (string line in lines)
            Assert.True(line.Length * charWidth <= 400f - 2 * LobbyBandLayout.SideMargin + 0.001f,
                $"dropped-line still too wide: '{line}'");
    }

    // ── The sort-header bar ────────────────────────────────────────────────

    [Fact]
    public void Header_breaks_between_cells_and_the_suffix_and_never_outside_the_window()
    {
        var cells = HeaderCells();
        string full = FullHeader(cells);
        foreach (float charWidth in CharWidths)
        foreach (bool allowSecondLine in new[] { true, false })
        foreach (var (w, h) in Sizes)
        {
            var lines = LobbyBandLayout.WrapHeader(cells, charWidth, w, allowSecondLine);
            string ctx = $"{w}x{h} char={charWidth:0.##} second={allowSecondLine}";
            int maxLines = allowSecondLine ? 2 : 1;

            Assert.InRange(lines.Count, 1, maxLines);
            foreach (string line in lines)
            {
                // The bar is drawn at x=56; no text outside the window.
                Assert.True(56f + line.Length * charWidth <= w - LobbyBandLayout.SideMargin + 0.001f,
                    $"{ctx}: header line too wide: '{line}'");
            }

            if (lines.Count == 1)
            {
                // It fits (or the drop path emptied it): byte-identical to the
                // pre-BR1 HeaderText(), except when a drop was forced.
                bool forcedDrop = full.Length > (int)((w - LobbyBandLayout.HeaderX - LobbyBandLayout.SideMargin) / charWidth);
                if (!forcedDrop)
                    Assert.Equal(full, lines[0]);
                else if (allowSecondLine)
                    Assert.Fail($"{ctx}: the header should have wrapped instead of dropping");
                else
                    Assert.DoesNotContain(LobbyBandLayout.HeaderSuffix, lines[0]);
            }
            else
            {
                Assert.Equal(2, lines.Count);
                // The break is between hints, never inside one: every cell and
                // the suffix stay whole, and the two lines re-join to the
                // original string with the separator the break lost.
                string firstOfSecond = lines[1].Split("   ")[0];
                string sep = cells.Contains(firstOfSecond) ? " " : "   ";
                Assert.Equal(full, lines[0] + sep + lines[1]);
                foreach (string cell in cells)
                    Assert.True(lines[0].Contains(cell) || lines[1].Contains(cell), $"{ctx}: cell lost: {cell}");
                Assert.True(lines[1].Contains(LobbyBandLayout.HeaderSuffix) || lines[0].Contains(LobbyBandLayout.HeaderSuffix),
                    $"{ctx}: the suffix was dropped although a second line was allowed");
            }
        }
    }

    [Fact]
    public void HeaderText_is_unchanged_by_the_part_split()
    {
        var sort = new LobbyGameSort();
        sort.ResetFilters();
        Assert.Equal(FullHeader(sort.HeaderCells()), sort.HeaderText());
        // The pre-BR1 string, byte-for-byte (Game1.Session.cs, P761).
        Assert.Equal(
            "[STATUS] GAME RUNNING SKILL SERVER CORE PLAYERS v SETTINGS   (LEFT/RIGHT choose, SPACE sort)",
            sort.HeaderText());
    }

    // ── The bottom band: password / requirement / key hints ───────────────

    [Fact]
    public void Band_lines_never_overlap_and_stay_inside_the_window()
    {
        foreach (float charWidth in CharWidths)
        foreach (float spacing in Spacings)
        foreach (var (w, h) in Sizes)
        foreach (bool connect in new[] { false, true })
        foreach (bool passwordRequired in new[] { false, true })
        foreach (bool filterActive in new[] { false, true })
        {
            var band = LobbyBandLayout.Layout(w, h, charWidth, spacing, connect, passwordRequired,
                filterActive, WorstEdit, WorstRemember);
            string ctx = $"{w}x{h} char={charWidth:0.##} spacing={spacing} connect={connect} pw={passwordRequired} filter={filterActive}";

            // The footer's bottom line keeps its pre-BR1 anchor.
            float anchor = connect ? h - ConnectScreenLayout.SafeBottom(h) + 6f : h - 40f;
            Assert.Equal(anchor, band.FooterBottomY, 3);
            for (int i = 0; i < band.FooterLines.Count; i++)
            {
                float y = band.FooterLineY(i);
                Assert.True(y >= 0 && y + spacing <= h + 0.001f, $"{ctx}: footer line {i} outside the window");
                if (i + 1 < band.FooterLines.Count)
                    Assert.Equal(spacing, band.FooterLineY(i + 1) - y, 3);   // stacked, never overlapping
            }

            // The password block never overlaps the footer block.
            if (band.FooterLines.Count > 1)
                Assert.True(band.PasswordBottomY + spacing <= band.FooterTopY + 0.001f,
                    $"{ctx}: password line over the wrapped footer");

            // The remember segment: on the line above the edit one when
            // wrapped, never below (the band grows upwards).
            if (band.RememberWrapped)
                Assert.Equal(band.PasswordBottomY - spacing, band.RememberLineY, 3);
            else
                Assert.Equal(band.PasswordBottomY, band.RememberLineY, 3);
            Assert.True(band.RememberLineY >= 0, $"{ctx}: remember line above the window");

            // The requirement line clears the password block.
            if (passwordRequired)
            {
                float passwordTop = band.PasswordBottomY - (band.RememberWrapped ? spacing : 0f);
                Assert.False(float.IsNaN(band.RequirementY), ctx);
                Assert.True(band.RequirementY + spacing <= passwordTop + 0.001f,
                    $"{ctx}: requirement line over the password block");
                Assert.True(band.RequirementY >= 0, $"{ctx}: requirement line above the window");
            }
            else
            {
                Assert.True(float.IsNaN(band.RequirementY), ctx);
            }

            // The band top is the highest painted line, and the details panel
            // ends above it (and above the pre-BR1 band top, which the button
            // row can still win on the connect screen).
            float top = Math.Min(band.FooterTopY, band.RememberLineY);
            if (passwordRequired) top = Math.Min(top, band.RequirementY);
            Assert.Equal(top, band.Top, 3);
            // The effective band top is the grown top or the pre-BR1 formula,
            // whichever is higher (on the connect screen the button row can
            // still win even when nothing grew).
            float effectiveTop = Math.Min(ConnectScreenLayout.DetailsBandTop(h, connect, passwordRequired), band.Top);
            Assert.Equal(effectiveTop, ConnectScreenLayout.DetailsBandTop(h, connect, passwordRequired, band.Top), 3);

            var panel = ConnectScreenLayout.DetailsPanel(w, h, 23, spacing, connect, passwordRequired, 0,
                grownBandTop: band.Top);
            Assert.True(panel.Rect.Y + panel.Rect.H <= band.Top + 0.001f,
                $"{ctx}: details panel over the grown band");
            Assert.True(panel.Rect.Y + panel.Rect.H
                    <= ConnectScreenLayout.DetailsBandTop(h, connect, passwordRequired, band.Top) + 0.001f,
                $"{ctx}: details panel over the footer band");
        }
    }

    [Fact]
    public void At_1920x1080_the_band_is_byte_identical_and_every_position_is_the_pre_BR1_one()
    {
        foreach (float charWidth in CharWidths)
        foreach (float spacing in Spacings)
        foreach (bool connect in new[] { false, true })
        foreach (bool pw in new[] { false, true })
        foreach (bool filter in new[] { false, true })
        {
            const float w = 1920f, h = 1080f;
            var band = LobbyBandLayout.Layout(w, h, charWidth, spacing, connect, pw, filter,
                WorstEdit, WorstRemember);
            string ctx = $"connect={connect} pw={pw} filter={filter} spacing={spacing}";

            // Nothing wraps at 1920: the footer is the pre-BR1 string on its
            // pre-BR1 anchor, the password segments share the h-66 line, and
            // the requirement line stays at h-96.
            Assert.Single(band.FooterLines);
            Assert.Equal(connect ? ConnectFooter : filter ? FilterFooter : DefaultFooter, band.FooterLines[0]);
            Assert.Equal(connect ? h - ConnectScreenLayout.SafeBottom(h) + 6f : h - 40f, band.FooterBottomY, 3);
            Assert.False(band.RememberWrapped, ctx);
            // BR3 — on the connect screen both stand above the button row instead.
            float password = connect ? ConnectScreenLayout.ButtonsTop(h) - spacing : h - 66f;
            Assert.Equal(password, band.PasswordBottomY, 3);
            if (pw) Assert.Equal(Math.Min(h - 96f, password - spacing), band.RequirementY, 3);
            else Assert.True(float.IsNaN(band.RequirementY), ctx);

            // The grown top never changes the desktop's band top at 1920 (the
            // pre-BR1 formula already wins wherever it is higher).
            if (!connect) Assert.Equal(ConnectScreenLayout.DetailsBandTop(h, connect, pw),
                ConnectScreenLayout.DetailsBandTop(h, connect, pw, band.Top), 3);

            // The header is one line, byte-identical.
            var header = LobbyBandLayout.WrapHeader(HeaderCells(), charWidth, w, allowSecondLine: true);
            Assert.Single(header);
            Assert.Equal(FullHeader(HeaderCells()), header[0]);

            // The details panel rectangle is exactly the pre-BR1 one.
            var grown = ConnectScreenLayout.DetailsPanel(w, h, 23, spacing, connect, pw, 0, grownBandTop: band.Top);
            var preBr1 = ConnectScreenLayout.DetailsPanel(w, h, 23, spacing, connect, pw, 0);
            Assert.Equal(preBr1.Rect, grown.Rect);
        }
    }

    [Fact]
    public void At_800x480_the_worst_case_password_line_wraps_above_the_edit_line()
    {
        foreach (float charWidth in CharWidths)
        foreach (float spacing in Spacings)
        {
            var band = LobbyBandLayout.Layout(800f, 480f, charWidth, spacing, connect: false,
                passwordRequired: false, filterActive: false, WorstEdit, WorstRemember);
            // The worst-case segments do not share 800-80 px at either width.
            Assert.True(band.RememberWrapped);
            // The remember line is directly above the edit one, the edit line
            // never below its h-66 anchor, and the block clears the wrapped
            // footer (the band grows upwards, never downwards).
            Assert.Equal(band.PasswordBottomY - spacing, band.RememberLineY, 3);
            Assert.True(band.PasswordBottomY <= 480f - 66f + 0.001f);
            Assert.True(band.PasswordBottomY + spacing <= band.FooterTopY + 0.001f);
            Assert.True(band.RememberLineY >= 0);
        }
    }

    // ── The details panel's address line ───────────────────────────────────

    [Fact]
    public void An_address_that_fits_is_untouched_at_every_size()
    {
        var lines = new[] { "GAME:  x.igc", "ADDRESS: 192.0.2.10:6073", "CORE:  y.igc" };
        // The pre-BR1 panel widths: 272 px at 800, 400 px at 1920 (inner = w-28).
        Assert.Same(lines, LobbyBandLayout.FitAddressLines(lines, RealCharWidth, 272f - 28f));
        Assert.Same(lines, LobbyBandLayout.FitAddressLines(lines, WideCharWidth, 400f - 28f));
    }

    [Theory]
    [InlineData(RealCharWidth)]
    [InlineData(WideCharWidth)]
    public void ALong_address_gets_its_own_line_and_then_an_ellipsis_like_the_list(float charWidth)
    {
        float inner = 272f - 28f;   // the 800x480 panel: 244 px of text
        int avail = (int)(inner / charWidth);

        // Combined too wide, value alone still fits: the address takes a line
        // of its own (label above, indented value below).
        string value = new string('a', avail - 11) + ".eu:60737";          // fits alone
        Assert.True(("ADDRESS: " + value).Length > avail);
        Assert.True(("  " + value).Length <= avail);
        var split = LobbyBandLayout.FitAddressLines(["ADDRESS: " + value], charWidth, inner);
        Assert.Equal(2, split.Count);
        Assert.Equal("ADDRESS:", split[0]);
        Assert.Equal("  " + value, split[1]);

        // Value alone still too wide: shortened with "..." (the list's Fit).
        string longValue = new string('b', 60);
        var fitted = LobbyBandLayout.FitAddressLines(["ADDRESS: " + longValue], charWidth, inner);
        Assert.Equal(2, fitted.Count);
        Assert.True(fitted[1].EndsWith("..."), fitted[1]);
        Assert.True(fitted[1].Length * charWidth <= inner + 0.001f, fitted[1]);

        // Other lines are never touched, and the address keeps its place.
        var all = LobbyBandLayout.FitAddressLines(
            ["GAME:  x.igc", "ADDRESS: " + longValue, "CORE:  y.igc"], charWidth, inner);
        Assert.Equal("GAME:  x.igc", all[0]);
        Assert.Equal("ADDRESS:", all[1]);
        Assert.Equal("CORE:  y.igc", all[all.Count - 1]);
    }
}