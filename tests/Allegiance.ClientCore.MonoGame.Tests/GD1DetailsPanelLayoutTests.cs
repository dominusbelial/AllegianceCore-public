using Allegiance.Core.Wire;
using Xunit;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>
/// GD1 — the GAME DETAILS popup (I on the server browser) must end above the
/// footer band at every window size. The bug: at 800x480 the panel's lower
/// lines were drawn over the password line and the key hints, and the last
/// lines fell off the window (docs/reports/P1191_assets/
/// p1191_details_classic_800x480.png). The fix lives in
/// <see cref="ConnectScreenLayout.DetailsPanel"/> /
/// <see cref="ConnectScreenLayout.DetailsBandTop"/> — pure geometry, measured
/// here with the longest details a listing can carry: a password, a ruleset,
/// TWO content packs (a NEEDS line plus its state line each), player-hosted,
/// location, games/load, start time and the full P806/P856 game block. Text
/// measurement follows MinimapLayoutTests (pure model logic, no graphics
/// device); the line spacing is swept because the real HUD font's spacing is
/// a draw-path input the geometry must survive for any value.
/// </summary>
public sealed class GD1DetailsPanelLayoutTests
{
    /// <summary>The HUD small font is 14px DejaVu Sans Mono (Content/HUD.spritefont);
    /// the sweep brackets its LineSpacing with generous values (MinimapLayoutTests
    /// uses 23 for a deliberately wider font).</summary>
    public static TheoryData<float> Spacings { get; } = new() { 14f, 17f, 18f, 23f };

    private static ServerListing Longest() => new(
        Id: "gd1", Name: "Longest details proof", Address: "192.0.2.10", Port: 6073,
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
            // Two distinct packs: a core and its own models are ONE item
            // (GameTermsCheck.Items, P1191), so two packs need two cores.
            new ListedContent((int)ContentKind.Core, "PCrys001.igc", new string('A', 64)),
            new ListedContent((int)ContentKind.Models, "PCrys001", new string('B', 64)),
            new ListedContent((int)ContentKind.Core, "PSecond002.igc", new string('C', 64)),
            new ListedContent((int)ContentKind.Models, "PSecond002", new string('D', 64)),
        ]);

    private static IReadOnlyList<string> LongestLines() =>
        ServerDirectorySearch.DetailsLines(Longest(), _ => "missing");

    [Fact]
    public void The_longest_listing_carries_the_password_rules_and_two_pack_lines()
    {
        var lines = LongestLines();

        Assert.Contains(lines, l => l.StartsWith("PASSWORD:", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.StartsWith("RULES:", StringComparison.Ordinal));
        Assert.Equal(2, lines.Count(l => l.StartsWith("NEEDS:", StringComparison.Ordinal)));
        Assert.Equal(2, lines.Count(l => l == "         (missing)"));
        // 6 base + password + rules + 2x(NEEDS+state) + hosted + location + games + starts + 7 game lines
        Assert.Equal(23, lines.Count);
    }

    [Theory]
    [InlineData(800, 480)]
    [InlineData(1024, 768)]
    [InlineData(1280, 720)]
    [InlineData(1920, 1080)]
    public void The_panel_ends_above_the_footer_and_inside_the_window(int w, int h)
    {
        var lines = LongestLines();
        foreach (float spacing in Spacings)
        foreach (bool connect in new[] { false, true })
        foreach (bool pw in new[] { false, true })
        {
            var layout = ConnectScreenLayout.DetailsPanel(w, h, lines.Count, spacing, connect, pw, 0);
            string ctx = $"{w}x{h} spacing={spacing} connect={connect} password={pw}";

            // No overlap with the footer band (buttons / password / key hints).
            float band = ConnectScreenLayout.DetailsBandTop(h, connect, pw);
            Assert.True(layout.Rect.Y + layout.Rect.H <= band + 0.001f, $"{ctx}: panel bottom {layout.Rect.Y + layout.Rect.H} over footer top {band}");

            // No line (panel or text) outside the window.
            Assert.True(layout.Rect.X >= 0 && layout.Rect.Y >= 0, $"{ctx}: panel outside the window");
            Assert.True(layout.Rect.X + layout.Rect.W <= w + 0.001f, $"{ctx}: panel right edge off-screen");
            Assert.True(layout.Rect.Y + layout.Rect.H <= h + 0.001f, $"{ctx}: panel bottom off-screen");

            // Every painted body line (content + the indicator) stays inside the panel box.
            Assert.True(32f + layout.PaintedLines * spacing <= layout.Rect.H + 0.001f,
                $"{ctx}: painted lines run past the panel box");
            Assert.Equal(30f + layout.PaintedLines * spacing + 12f, layout.Rect.H, 3);

            // Nothing is dropped silently: paging reaches the first and the last line.
            var first = ConnectScreenLayout.DetailsPanel(w, h, lines.Count, spacing, connect, pw, 0);
            var last = ConnectScreenLayout.DetailsPanel(w, h, lines.Count, spacing, connect, pw, int.MaxValue);
            Assert.Equal(0, first.FirstLine);
            Assert.Equal(lines.Count - 1, last.FirstLine + last.VisibleLines - 1);
            if (lines.Count > first.VisibleLines)
                Assert.True(first.MoreBelow, $"{ctx}: overflow must say there is more below");
        }
    }

    [Fact]
    public void At_800x480_the_longest_panel_really_pages_so_the_bug_is_covered()
    {
        var lines = LongestLines();
        foreach (float spacing in Spacings)
        foreach (bool connect in new[] { false, true })
        {
            var layout = ConnectScreenLayout.DetailsPanel(800, 480, lines.Count, spacing, connect, true, 0);
            Assert.True(layout.VisibleLines < lines.Count, $"800x480 spacing={spacing} connect={connect}: expected the lines not to fit");
            Assert.True(layout.MoreBelow);
            Assert.False(layout.MoreAbove);
        }
    }

    [Fact]
    public void At_1920x1080_the_longest_panel_fits_and_keeps_the_pre_GD1_rectangle()
    {
        var lines = LongestLines();
        foreach (float spacing in Spacings)
        foreach (bool connect in new[] { false, true })
        foreach (bool pw in new[] { false, true })
        {
            var layout = ConnectScreenLayout.DetailsPanel(1920, 1080, lines.Count, spacing, connect, pw, 0);

            // Everything fits: no paging, no indicator — the picture stays the same.
            Assert.False(layout.MoreAbove);
            Assert.False(layout.MoreBelow);
            Assert.Equal(lines.Count, layout.VisibleLines);

            // The pre-GD1 rectangle exactly: right column, ListTop, 30 + n*spacing + 12.
            float bw = MathF.Min(400f, 1920f * 0.34f);
            Assert.Equal(1920f - bw - 40f, layout.Rect.X, 3);
            Assert.Equal(ConnectScreenLayout.ListTop, layout.Rect.Y, 3);
            Assert.Equal(bw, layout.Rect.W, 3);
            Assert.Equal(30f + lines.Count * spacing + 12f, layout.Rect.H, 3);
        }
    }
}