using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core.Content;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// BR2 — the two 800x480 faults BR1 found and left out of scope:
/// (1) on the connect screen the password line (h-66, y 414) lay on the
/// action-button row (y 376-416); (2) details-panel lines other than the
/// address (the PASSWORD and CONNECT sentences) ran wider than the panel.
/// The fixes are the pure ones in <see cref="LobbyBandLayout"/> (the block
/// lift, <see cref="LobbyBandLayout.TermsBlockBottom"/>,
/// <see cref="LobbyBandLayout.WrapDetailsLines"/>) and
/// <see cref="ConnectScreenLayout.ButtonsTop"/>; tested here without a
/// graphics device and WITHOUT pictures (the brief: Claude takes the real
/// ones).
///
/// <para><b>Font widths.</b> The brief measures 11 px per letter in the real
/// client pictures ("the font is baked larger"); BR1 measured 8.43 px from the
/// bundled ttf. Both are swept (11 first, as the brief says; 8.43 second),
/// with the same line spacings BR1/GD1 sweep.</para>
///
/// <para><b>1920x1080.</b> The band keeps its pre-BR2 anchors exactly (the
/// password line sits BELOW the button row there, so the lift never fires)
/// and every panel line that fits stays byte-identical. The PASSWORD and
/// CONNECT sentences are wider than the 400 px panel at BOTH widths (49 and
/// 44 characters; 413/371 px at 8.43, 539/484 px at 11), so they wrap at
/// 1920 too — that is fault (2), which never fit at any size.</para>
/// </summary>
public sealed class BR2ConnectScreenTests
{
    // The brief's measured width in the client (primary) and the bundled
    // ttf's baked width (second), as BR1BrowserLinesTests pins it.
    public const float BriefCharWidth = 11f;
    public const float RealCharWidth = 14f * 1233f / 2048f;   // 8.4287...

    public static float[] CharWidths => [BriefCharWidth, RealCharWidth];
    public static float[] Spacings => [14f, 17f, 18f, 22f, 23f];
    public static (int W, int H)[] Sizes => [(800, 480), (1024, 768), (1280, 720), (1920, 1080)];

    /// <summary>The sizes whose SafeBottom (&lt; 66 px) puts the pre-BR2
    /// password line (h-66) on the button row: h &lt; 66/0.084 ≈ 785.7. At
    /// 1920x1080 the line sits below the buttons, so the lift must NOT fire.</summary>
    public static (int W, int H)[] LiftSizes => [(800, 480), (1024, 768), (1280, 720)];

    // The worst-case password segments and the longest listing, as BR1/GD1.
    public const string WorstEdit =
        "Tab game password: *************** (15/15)_  (Enter join)";
    public const string WorstRemember = "F8 remember password for this server: OFF  (saved)";

    private static ServerListing Longest() => new(
        Id: "br2", Name: "BR2 panel proof", Address: "192.0.2.10", Port: 6073,
        PlayerCount: 27, MaxPlayers: 32, MissionName: "XXV_long.igc", CoreFile: "PCrys001.igc",
        Version: "0.4.6", RegisteredUtc: default, LastSeenUtc: default,
        Game: new GameParams(true, GameParams.UnlimitedLives, true, true, true, true,
            false, false, false, false, false, false, -1, 1000,
            AllowFriendlyFire: true, AllowAlliedViz: true,
            MaxPlayersPerGame: 32, AnySlotsAvailable: true, Rulesets: ["zombie-1"]),
        CurrentGames: 2, MaxGames: 8, Location: "EU North", PercentLoad: 11,
        StartTimeUtc: new DateTimeOffset(2032, 1, 2, 3, 4, 0, TimeSpan.Zero),
        PlayerHosted: true, PasswordRequired: true, AcceptsGuests: true,
        Content:
        [
            new ListedContent((int)ContentKind.Core, "PCrys001.igc", new string('A', 64)),
            new ListedContent((int)ContentKind.Models, "PCrys001", new string('B', 64)),
            new ListedContent((int)ContentKind.Core, "PSecond002.igc", new string('C', 64)),
            new ListedContent((int)ContentKind.Models, "PSecond002", new string('D', 64)),
        ]);

    private static IReadOnlyList<string> LongestLines() =>
        ServerDirectorySearch.DetailsLines(Longest(), _ => "missing");

    /// <summary>The orange "missing pack" sentence: the REAL refusal
    /// GameTermsCheck writes for a server whose rules the client has but whose
    /// pack it lacks, plus the crystal-pack clause ExpansionPack.Explain
    /// appends (its own file lookup is not part of the geometry).</summary>
    private static string Sentence()
    {
        var needs = new GameTerms
        {
            Rulesets = [KnownRulesets.Zombie],
            Content =
            [
                new ContentPack(ContentKind.Core, "PCrys001.igc", new string('A', 64)),
                new ContentPack(ContentKind.Models, "PCrys001", new string('B', 64)),
            ],
        };
        var has = new GameTerms { Rulesets = [KnownRulesets.Zombie] };
        string refusal = GameTermsCheck.Refusal(needs, has)
            ?? throw new InvalidOperationException("the fixture must refuse");
        return refusal + " Your crystal pack was not loaded: manifest is missing.";
    }

    /// <summary>The panel's inner text width, exactly as DrawLobby passes it.</summary>
    private static float Inner(float w) => MathF.Min(400f, w * 0.34f) - 28f;

    private readonly record struct Box(float X, float Y, float W, float H);

    /// <summary>Touching edges are not overlaps (the lifted block ends
    /// directly above the button row on purpose).</summary>
    private static bool Overlaps(Box a, Box b)
        => a.X < b.X + b.W - 0.001 && b.X < a.X + a.W - 0.001
        && a.Y < b.Y + b.H - 0.001 && b.Y < a.Y + a.H - 0.001;

    /// <summary>Everything DrawLobby paints in the bottom area, as rects:
    /// the band's lines, the sentence block and the details panel — plus the
    /// button row, the one thing none of them may cover.</summary>
    private sealed record Scene(
        LobbyBand Band, ConnectScreenLayout.DetailsPanelLayout Panel,
        IReadOnlyList<string> DetailsLines, IReadOnlyList<string> SentenceLines,
        Box? Requirement, IReadOnlyList<Box> Texts, IReadOnlyList<Box> Buttons);

    private static Scene Build(float w, float h, float charWidth, float spacing,
        bool connect, bool pw, bool terms)
    {
        var band = LobbyBandLayout.Layout(w, h, charWidth, spacing, connect, pw, false,
            WorstEdit, WorstRemember);
        var detailsLines = LobbyBandLayout.WrapDetailsLines(LongestLines(), charWidth, Inner(w));
        var panel = ConnectScreenLayout.DetailsPanel(w, h, detailsLines.Count, spacing,
            connect, pw, 0, grownBandTop: band.Top);

        var texts = new List<Box>();
        for (int i = 0; i < band.FooterLines.Count; i++)
        {
            float lineW = band.FooterLines[i].Length * charWidth;
            texts.Add(new Box((w - lineW) / 2f, band.FooterLineY(i), lineW, spacing));
        }
        texts.Add(new Box(LobbyBandLayout.PasswordLeft, band.PasswordBottomY,
            WorstEdit.Length * charWidth, spacing));
        // The remember segment shares the edit line (side by side, 40 px
        // after it) while they fit, and takes the line above when they do not.
        float rememberX = band.RememberWrapped
            ? LobbyBandLayout.PasswordLeft
            : LobbyBandLayout.PasswordLeft + WorstEdit.Length * charWidth
              + LobbyBandLayout.PasswordSegmentGap;
        texts.Add(new Box(rememberX, band.RememberLineY,
            WorstRemember.Length * charWidth, spacing));

        Box? requirement = null;
        if (pw)
        {
            float reqW = JoinPasswordPrompt.RequirementLine(true).Length * charWidth;
            requirement = new Box(40f, band.RequirementY, reqW, spacing);
            texts.Add(requirement.Value);
        }

        IReadOnlyList<string> sentenceLines = [];
        if (terms)
        {
            float right = panel.Rect.X - 10f;                    // never over the details
            sentenceLines = BenchmarkMenuLayout.Wrap(Sentence(), right - 70f,
                s => s.Length * charWidth);
            float bottom = LobbyBandLayout.TermsBlockBottom(h, pw, band.Top);
            texts.Add(new Box(40f, bottom - sentenceLines.Count * spacing,
                right - 70f, sentenceLines.Count * spacing));
        }

        texts.Add(new Box(panel.Rect.X, panel.Rect.Y, panel.Rect.W, panel.Rect.H));
        var buttons = connect
            ? ConnectScreenLayout.ComputeButtons(w, h)
                  .Select(b => new Box(b.Rect.X, b.Rect.Y, b.Rect.W, b.Rect.H)).ToList()
            : [];
        return new Scene(band, panel, detailsLines, sentenceLines, requirement, texts, buttons);
    }

    // ── (1) the connect screen's password block ────────────────────────────

    [Fact]
    public void The_button_row_never_moves()
    {
        foreach (var (w, h) in Sizes)
        foreach (var (kind, rect) in ConnectScreenLayout.ComputeButtons(w, h))
        {
            // The pre-BR2 row: anchored above the safe-area inset, 40 px tall.
            Assert.Equal(h - ConnectScreenLayout.SafeBottom(h) - 40f, rect.Y, 3);
            Assert.Equal(40f, rect.H, 3);
            Assert.Equal(ConnectScreenLayout.ButtonsTop(h), rect.Y, 3);
        }
    }

    [Fact]
    public void On_the_connect_screen_the_password_block_ends_above_the_button_row()
    {
        foreach (float charWidth in CharWidths)
        foreach (float spacing in Spacings)
        foreach (var (w, h) in LiftSizes)
        foreach (bool pw in new[] { false, true })
        foreach (bool terms in new[] { false, true })
        {
            var scene = Build(w, h, charWidth, spacing, connect: true, pw, terms);
            string ctx = $"{w}x{h} char={charWidth:0.##} spacing={spacing} pw={pw} terms={terms}";
            float buttonsTop = ConnectScreenLayout.ButtonsTop(h);

            // The edit line ends directly above the row (touching is allowed,
            // covering is not), and the whole block is on the right side.
            Assert.True(scene.Band.PasswordBottomY + spacing <= buttonsTop + 0.001,
                $"{ctx}: password line over the button row");
            Assert.True(scene.Band.PasswordBottomY >= 0, $"{ctx}: password block above the window");
            Assert.True(scene.Band.RememberLineY >= 0, $"{ctx}: remember line above the window");
            // The band's top — what the panel and the sentence stack above —
            // ends above the row too.
            Assert.True(scene.Band.Top <= buttonsTop + 0.001, $"{ctx}: band top over the button row");

            // The requirement line stays above the password block, in turn.
            if (pw)
            {
                float passwordTop = scene.Band.PasswordBottomY
                    - (scene.Band.RememberWrapped ? spacing : 0f);
                Assert.False(float.IsNaN(scene.Band.RequirementY), ctx);
                Assert.True(scene.Band.RequirementY + spacing <= passwordTop + 0.001,
                    $"{ctx}: requirement line over the password block");
                Assert.True(scene.Band.RequirementY + spacing <= buttonsTop + 0.001,
                    $"{ctx}: requirement line over the button row");
            }

            // The orange sentence ends above the band's top, hence above the
            // row, and inside the window.
            if (terms)
            {
                float bottom = LobbyBandLayout.TermsBlockBottom(h, pw, scene.Band.Top);
                Assert.True(bottom <= scene.Band.Top - LobbyBandLayout.TermsBandGap + 0.001,
                    $"{ctx}: sentence over the band");
                Assert.True(bottom - scene.SentenceLines.Count * spacing >= 0,
                    $"{ctx}: sentence above the window");
            }

            // The details panel ends above the grown band top and the row.
            Assert.True(scene.Panel.Rect.Y + scene.Panel.Rect.H <= scene.Band.Top + 0.001,
                $"{ctx}: panel over the grown band");
            Assert.True(scene.Panel.Rect.Y + scene.Panel.Rect.H <= buttonsTop + 0.001,
                $"{ctx}: panel over the button row");
        }
    }

    [Fact]
    public void At_1920x1080_the_connect_band_keeps_its_pre_BR2_anchors()
    {
        foreach (float charWidth in CharWidths)
        foreach (float spacing in Spacings)
        foreach (bool pw in new[] { false, true })
        {
            const float w = 1920f, h = 1080f;
            var band = LobbyBandLayout.Layout(w, h, charWidth, spacing, connect: true,
                pw, false, WorstEdit, WorstRemember);
            string ctx = $"char={charWidth:0.##} spacing={spacing} pw={pw}";

            // The lift must NOT fire: the pre-BR2 line sits below the button
            // row at this height, and 1920x1080 stays exactly the same.
            Assert.Equal(h - 66f, band.PasswordBottomY, 3);
            Assert.True(band.PasswordBottomY >= ConnectScreenLayout.ButtonsTop(h) + 40f - 0.001,
                $"{ctx}: the password line was lifted although the row is clear below it");
            if (pw) Assert.Equal(h - 96f, band.RequirementY, 3);
            else Assert.True(float.IsNaN(band.RequirementY), ctx);
            Assert.Equal(h - ConnectScreenLayout.SafeBottom(h) + 6f, band.FooterBottomY, 3);

            // The grown top never changes the effective band top here.
            Assert.Equal(ConnectScreenLayout.DetailsBandTop(h, true, pw),
                ConnectScreenLayout.DetailsBandTop(h, true, pw, band.Top), 3);
        }
    }

    // ── the whole bottom area: no overlaps, nothing outside ────────────────

    [Fact]
    public void No_two_texts_overlap_and_no_text_covers_a_button()
    {
        foreach (float charWidth in CharWidths)
        foreach (float spacing in Spacings)
        foreach (var (w, h) in Sizes)
        foreach (bool connect in new[] { false, true })
        foreach (bool pw in new[] { false, true })
        foreach (bool terms in new[] { false, true })
        {
            var scene = Build(w, h, charWidth, spacing, connect, pw, terms);
            string ctx = $"{w}x{h} char={charWidth:0.##} spacing={spacing} connect={connect} pw={pw} terms={terms}";

            // No two texts on top of each other, and no text on a button.
            // The exceptions are pre-existing anchor collisions on the
            // connect screen at 1920x1080, frozen by "1920x1080 unchanged"
            // (every anchor — h-96, h-66, h-SafeBottom+6, the button row —
            // is the pre-BR1 one, asserted in the other tests): the
            // requirement line over the footer and over the button row, the
            // sentence over the button row, and the footer over the password
            // lines when the line spacing is wide.
            bool frozen1920 = connect && h == 1080;
            int footerCount = scene.Band.FooterLines.Count;
            bool isFooter(int i) => i < footerCount;
            bool isPasswordLine(int i) => i == footerCount || i == footerCount + 1;
            bool isRequirement(int i) => frozen1920 && scene.Requirement is { } rq && scene.Texts[i] == rq;
            bool isSentence(int i) => terms && i == scene.Texts.Count - 2;

            for (int i = 0; i < scene.Texts.Count; i++)
            for (int j = i + 1; j < scene.Texts.Count; j++)
            {
                bool frozenPair = frozen1920
                    && ((isRequirement(i) && isFooter(j)) || (isRequirement(j) && isFooter(i))
                        || ((isFooter(i) && isPasswordLine(j)) || (isFooter(j) && isPasswordLine(i))));
                if (frozenPair) continue;
                Assert.False(Overlaps(scene.Texts[i], scene.Texts[j]),
                    $"{ctx}: text {i} {scene.Texts[i]} over text {j} {scene.Texts[j]}");
            }

            for (int i = 0; i < scene.Texts.Count; i++)
            {
                if (frozen1920 && (isRequirement(i) || isSentence(i))) continue;
                foreach (Box button in scene.Buttons)
                    Assert.False(Overlaps(scene.Texts[i], button),
                        $"{ctx}: text {i} {scene.Texts[i]} over button {button}");
            }
        }
    }

    [Fact]
    public void Nothing_is_outside_the_window_or_the_panel()
    {
        foreach (float charWidth in CharWidths)
        foreach (float spacing in Spacings)
        foreach (var (w, h) in Sizes)
        foreach (bool connect in new[] { false, true })
        foreach (bool pw in new[] { false, true })
        foreach (bool terms in new[] { false, true })
        {
            var scene = Build(w, h, charWidth, spacing, connect, pw, terms);
            string ctx = $"{w}x{h} char={charWidth:0.##} spacing={spacing} connect={connect} pw={pw} terms={terms}";

            foreach (Box box in scene.Texts)
            {
                Assert.True(box.X >= -0.001 && box.Y >= -0.001, $"{ctx}: text at {box} leaves the window");
                Assert.True(box.X + box.W <= w + 0.001 && box.Y + box.H <= h + 0.001,
                    $"{ctx}: text at {box} leaves the window");
            }
            Assert.True(scene.Panel.Rect.X >= 0 && scene.Panel.Rect.Y >= 0
                && scene.Panel.Rect.X + scene.Panel.Rect.W <= w + 0.001
                && scene.Panel.Rect.Y + scene.Panel.Rect.H <= h + 0.001,
                $"{ctx}: the panel leaves the window");

            // Every wrapped panel line fits the panel's inner width.
            int avail = (int)(Inner(w) / charWidth);
            foreach (string line in scene.DetailsLines)
                Assert.True(line.Length <= avail,
                    $"{ctx}: panel line too wide ({line.Length} > {avail}): '{line}'");
        }
    }

    // ── (2) the panel lines wrap between words ─────────────────────────────

    /// <summary>The value column of a "LABEL:   value" line — where its
    /// value starts; the continuation indent BR2 mirrors.</summary>
    private static int ValueColumn(string line)
    {
        int colon = line.IndexOf(':');
        int at = colon < 0 ? 0 : colon + 1;
        while (at < line.Length && line[at] == ' ') at++;
        return at;
    }

    [Fact]
    public void Every_too_wide_panel_line_wraps_between_words_indented_like_its_value()
    {
        foreach (float charWidth in CharWidths)
        foreach (var (w, h) in Sizes)
        {
            int avail = (int)(Inner(w) / charWidth);
            foreach (string line in LongestLines())
            {
                string ctx = $"{w}x{h} char={charWidth:0.##} line='{line}'";
                var input = new[] { line };
                var wrapped = LobbyBandLayout.WrapDetailsLines(input, charWidth, Inner(w));

                if (line.Length <= avail)
                {
                    // Fits: byte-identical, the very same list.
                    Assert.Same(input, wrapped);
                    continue;
                }

                Assert.NotEmpty(wrapped);
                var originalTokens = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                foreach (string outLine in wrapped)
                {
                    Assert.True(outLine.Length <= avail, $"{ctx}: '{outLine}' still too wide");
                    // Whole words only: every token is a token of the original
                    // (no line is broken inside a word); the ellipsis fallback
                    // never fires on the standard lines at these sizes.
                    foreach (string token in outLine.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    {
                        Assert.True(originalTokens.Contains(token), $"{ctx}: broken word '{token}'");
                        Assert.False(token.EndsWith("...", StringComparison.Ordinal),
                            $"{ctx}: standard line must not need the ellipsis: '{token}'");
                    }
                }
                // No content lost or split: the lines re-join to the original.
                Assert.Equal(line.Replace(" ", ""),
                    string.Concat(wrapped).Replace(" ", ""), ignoreCase: false);
                // Continuations are indented like the value: the value column,
                // or the 2-space fallback when the column cannot hold the
                // longest word. Never mid-word, never outside the panel.
                int column = ValueColumn(line);
                for (int i = 1; i < wrapped.Count; i++)
                {
                    int indent = wrapped[i].Length - wrapped[i].TrimStart(' ').Length;
                    Assert.True(indent == column || indent == LobbyBandLayout.WrappedValueMinIndent,
                        $"{ctx}: continuation indent {indent} (column {column}): '{wrapped[i]}'");
                }
            }
        }
    }

    [Fact]
    public void The_address_line_keeps_BR1s_own_line_and_ellipsis_rule()
    {
        foreach (float charWidth in CharWidths)
        foreach (var (w, h) in Sizes)
        {
            float inner = Inner(w);
            string longValue = new string('a', 60);
            var address = LobbyBandLayout.WrapDetailsLines(["ADDRESS: " + longValue], charWidth, inner);
            // Exactly BR1's FitAddressLines output: label alone, then the
            // indented value shortened with "...".
            Assert.Equal(LobbyBandLayout.FitAddressLines(["ADDRESS: " + longValue], charWidth, inner), address);
            Assert.Equal("ADDRESS:", address[0]);
            Assert.StartsWith("  ", address[1]);
            Assert.EndsWith("...", address[1]);
        }
    }

    [Fact]
    public void At_1920x1080_every_panel_line_that_fits_stays_byte_identical()
    {
        foreach (float charWidth in CharWidths)
        {
            float inner = Inner(1920f);
            int avail = (int)(inner / charWidth);
            foreach (string line in LongestLines())
            {
                bool tooWide = line.Length > avail;
                var wrapped = LobbyBandLayout.WrapDetailsLines([line], charWidth, inner);
                if (!tooWide)
                    Assert.Equal(line, Assert.Single(wrapped));   // byte-identical
                else
                    // The PASSWORD and CONNECT sentences are wider than the
                    // 400 px panel at BOTH widths (49 and 44 characters), so
                    // they wrap at 1920 too — fault (2), which never fit.
                    Assert.True(wrapped.Count > 1, $"'{line}' must wrap");
            }
            // The panel rectangle for content that fits is unchanged: the
            // pre-BR1 formula and the grown band top give the same rect.
            var grown = ConnectScreenLayout.DetailsPanel(1920f, 1080f, 23, 17f, connect: true,
                passwordRequired: true, 0, grownBandTop: 984f);
            var preBr1 = ConnectScreenLayout.DetailsPanel(1920f, 1080f, 23, 17f, connect: true,
                passwordRequired: true, 0);
            Assert.Equal(preBr1.Rect, grown.Rect);
        }
    }

    [Fact]
    public void The_page_count_counts_the_wrapped_lines()
    {
        foreach (float charWidth in CharWidths)
        foreach (float spacing in Spacings)
        foreach (bool connect in new[] { false, true })
        foreach (var (w, h) in Sizes)
        {
            var lines = LongestLines();
            var wrapped = LobbyBandLayout.WrapDetailsLines(lines, charWidth, Inner(w));
            string ctx = $"{w}x{h} char={charWidth:0.##} spacing={spacing} connect={connect}";

            // The PASSWORD sentence (49 characters) is wider than the panel at
            // every tested size and width, so the wrapped count always grew,
            // and the panel pages over the WRAPPED count.
            Assert.True(wrapped.Count > lines.Count, ctx);
            var band = LobbyBandLayout.Layout(w, h, charWidth, spacing, connect,
                passwordRequired: true, false, WorstEdit, WorstRemember);
            var layout = ConnectScreenLayout.DetailsPanel(w, h, wrapped.Count, spacing,
                connect, true, 0, grownBandTop: band.Top);
            Assert.Equal(wrapped.Count, layout.TotalLines);
            Assert.True(layout.Rect.Y + layout.Rect.H <= band.Top + 0.001,
                $"{ctx}: panel over the band");

            if (layout.MoreBelow || layout.MoreAbove)
            {
                // The indicator counts the wrapped lines ("1-6 of N PageDown").
                string more = $"{layout.FirstLine + 1}-{layout.FirstLine + layout.VisibleLines} of {layout.TotalLines}";
                Assert.Contains($"of {wrapped.Count}", more);
                var last = ConnectScreenLayout.DetailsPanel(w, h, wrapped.Count, spacing,
                    connect, true, int.MaxValue, grownBandTop: band.Top);
                Assert.Equal(wrapped.Count - 1, last.FirstLine + last.VisibleLines - 1);
                // The last painted line is a real wrapped line, inside the panel.
                Assert.True(wrapped[last.FirstLine + last.VisibleLines - 1].Length
                    <= (int)(Inner(w) / charWidth), ctx);
            }
        }
    }

    [Fact]
    public void When_everything_fits_nothing_changes()
    {
        var shortLines = new[] { "GAME:    x.igc", "SERVER:  Short", "PLAYERS: 3/8" };
        foreach (float charWidth in CharWidths)
        foreach (var (w, h) in Sizes)
        {
            // Every line fits the narrowest panel: the very same list comes
            // back.
            Assert.Same(shortLines, LobbyBandLayout.WrapDetailsLines(shortLines, charWidth, Inner(w)));

            // The desktop band keeps its BR1 geometry: the password line at
            // h-66 unless the wrapped footer lifted it, never the other way.
            var desktop = LobbyBandLayout.Layout(w, h, charWidth, 17f, connect: false,
                passwordRequired: true, false, WorstEdit, WorstRemember);
            Assert.True(desktop.PasswordBottomY <= h - 66f + 0.001, "desktop password below its anchor");
            if (desktop.FooterLines.Count == 1)
                Assert.Equal(h - 66f, desktop.PasswordBottomY, 3);
            float passwordTop = desktop.PasswordBottomY
                - (desktop.RememberWrapped ? 17f : 0f);
            Assert.Equal(Math.Min(h - 96f, passwordTop - 17f), desktop.RequirementY, 3);
        }
        foreach (float charWidth in CharWidths)
        {
            // At 1920x1080 nothing wraps anywhere: every anchor is the
            // pre-BR2 one, on the desktop and on the connect screen.
            var d = LobbyBandLayout.Layout(1920f, 1080f, charWidth, 17f, connect: false,
                passwordRequired: true, false, WorstEdit, WorstRemember);
            Assert.Equal(1080f - 66f, d.PasswordBottomY, 3);
            Assert.Equal(1080f - 96f, d.RequirementY, 3);
            var c = LobbyBandLayout.Layout(1920f, 1080f, charWidth, 17f, connect: true,
                passwordRequired: true, false, WorstEdit, WorstRemember);
            Assert.Equal(1080f - 66f, c.PasswordBottomY, 3);
            Assert.Equal(1080f - 96f, c.RequirementY, 3);
        }
    }
}