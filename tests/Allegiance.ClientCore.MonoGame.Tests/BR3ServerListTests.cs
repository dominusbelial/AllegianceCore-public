using Allegiance.ClientCore.MonoGame.Rendering;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>BR3 — the server list ends above the text at the bottom, keeps the selected row on the
/// screen, and a tap hits the row drawn there.</summary>
public sealed class BR3ServerListTests
{
    private const string Terms =
        "You do not have the content this server needs: core PCrys001.igc, models PCrys001. "
        + "Your crystal pack was not loaded: manifest is missing.";

    [Fact]
    public void The_list_ends_above_the_text_and_shows_the_selected_row()
    {
        foreach (var (w, h) in BR2ConnectScreenTests.Sizes)
        foreach (float charWidth in BR2ConnectScreenTests.CharWidths)
        foreach (float spacing in BR2ConnectScreenTests.Spacings)
        foreach (bool connect in new[] { false, true })
        foreach (bool pw in new[] { false, true })
        foreach (bool terms in new[] { false, true })
        foreach (bool details in new[] { false, true })
        foreach (int servers in new[] { 1, 4, 9, 40 })
        foreach (int selected in new[] { 0, servers / 2, servers - 1 })
        foreach (int previous in new[] { 0, 3, 100 })
        {
            string ctx = $"{w}x{h} char={charWidth:0.##} spacing={spacing} connect={connect} pw={pw} terms={terms} details={details} {selected}/{servers} from {previous}";
            var band = LobbyBandLayout.Layout(w, h, charWidth, spacing, connect, pw, false,
                BR2ConnectScreenTests.WorstEdit, BR2ConnectScreenTests.WorstRemember);
            float panelLeft = w - MathF.Min(400f, w * 0.34f) - 40f;
            float bottom = band.Top;
            if (terms)
            {
                float blockBottom = LobbyBandLayout.TermsBlockBottom(h, pw, band.Top);
                var lines = LobbyBandLayout.FitTermsLines(BenchmarkMenuLayout.Wrap(Terms,
                    (details ? panelLeft - 10f : w - 30f) - 70f, s => s.Length * charWidth), blockBottom, spacing);
                bottom = blockBottom - lines.Count * spacing - LobbyBandLayout.TermsPadding;
            }
            float right = details ? MathF.Min(50f + w * 0.7f, panelLeft - 12f) : 50f + w * 0.7f;
            var list = ConnectScreenLayout.Window(servers, selected, previous, bottom, right);

            Assert.InRange(selected, list.First, list.First + list.Rows - 1);
            Assert.InRange(list.First, 0, servers - list.Rows);
            var last = list.RowRect(list.First + list.Rows - 1);
            Assert.True(last.Y + last.H <= bottom + 0.001f, $"{ctx}: the list runs under the text");
            Assert.Equal(list.Rows == servers, list.Note is null);
            // Nothing more would fit.
            Assert.True(list.Rows == servers || last.Y + 2 * last.H > bottom, ctx);
            for (int i = list.First; i < list.First + list.Rows; i++)
                Assert.Equal(i, list.RowAt(list.RowRect(i).CenterX, list.RowRect(i).CenterY));
            Assert.Equal(-1, list.RowAt(last.CenterX, last.Y + last.H + 1f));
            Assert.Equal(-1, list.RowAt(right + 1f, last.CenterY));
            // Selecting a row that is on the screen moves nothing.
            Assert.Equal(list, ConnectScreenLayout.Window(servers, list.First, list.First, bottom, right));
        }
    }

    [Fact]
    public void The_note_counts_from_one()
    {
        Assert.Equal("3-5 of 9", ConnectScreenLayout.Window(9, 4, 0, 174f + 95f, 600f).Note);
        Assert.Equal("5 of 9", ConnectScreenLayout.Window(9, 4, 0, 174f, 600f).Note);
        Assert.Equal(0, ConnectScreenLayout.Window(0, 0, 5, 400f, 600f).Rows);
        Assert.Equal(-1, default(ConnectScreenLayout.ListWindow).RowAt(60f, 180f));
    }

    [Fact]
    public void A_sentence_that_leaves_no_room_for_a_row_is_cut()
    {
        string[] lines = ["one two three", "four five six", "seven"];
        Assert.Same(lines, LobbyBandLayout.FitTermsLines(lines, 174f + 30f + 4f + 60f, 20f));
        Assert.Equal(["one two three", "four five..."], LobbyBandLayout.FitTermsLines(lines, 174f + 30f + 4f + 59f, 20f));
    }
}
