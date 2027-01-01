using Allegiance.ClientCore.MonoGame;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core.Sim;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>DH1 — the rules of the director's small HUD; its drawing needs a graphics card.</summary>
public sealed class DH1DirectorHudTests
{
    private const double Dt = 1 / 60.0;

    private static double Run(double from, double seconds, Action<double> step)
    {
        double now = from;
        for (; now < from + seconds; now += Dt) step(now);
        return now;
    }

    [Fact]
    public void The_gauges_rest_and_wake_at_a_loss_and_stay_bright_when_the_hull_is_low()
    {
        var gauge = new DirectorGauge();
        double now = Run(100, 2, t => gauge.Step(t, 1, 1f, 1f, 1f));
        Assert.Equal(1f, gauge.Alpha);
        now = Run(now, 10, t => gauge.Step(t, 1, 1f, 1f, 0.5f));   // fuel alone wakes nobody
        Assert.Equal(0.35f, gauge.Alpha, 3);
        Assert.Equal(0.5f, gauge.Fuel, 2);
        now = Run(now, 1, t => gauge.Step(t, 1, 1f, 0.8f, 0.5f));
        Assert.Equal(1f, gauge.Alpha);
        now = Run(now, 20, t => gauge.Step(t, 1, 0.2f, 0f, 0.5f));
        Assert.Equal(1f, gauge.Alpha);
        Assert.True(gauge.Low);
        Run(now, 2, t => gauge.Step(t, null));
        Assert.Equal(0f, gauge.Alpha);
    }

    [Fact]
    public void Another_target_begins_with_its_own_values()
    {
        var gauge = new DirectorGauge();
        double now = Run(0, 1, t => gauge.Step(t, 1, 0.1f, 0f));
        gauge.Step(now, 2, 0.9f, 0.7f);
        Assert.Equal((0.9f, 0.7f), (gauge.Hull, gauge.Shield));
        gauge.Step(now + Dt, 2, float.NaN, 5f);
        Assert.InRange(gauge.Hull, 0f, 1f);
    }

    private static DirectorSubtitle.Line Said(string text, int rank) => new("Ann", text, Color.White, rank);

    [Fact]
    public void One_message_comes_stays_and_goes()
    {
        var line = new DirectorSubtitle();
        Assert.Null(line.Step(10));
        line.Offer(Said("Affirmative.", 1), 10);
        Assert.Equal(0f, line.Step(10)!.Value.Alpha);
        Assert.Equal(1f, line.Step(12)!.Value.Alpha);
        Assert.InRange(line.Step(15.7)!.Value.Alpha, 0.1f, 0.6f);
        Assert.Null(line.Step(16.1));
    }

    [Fact]
    public void A_message_for_the_player_comes_at_once_and_others_do_not_push_it_away()
    {
        var line = new DirectorSubtitle();
        line.Offer(Said("one", DirectorSubtitle.FromOwnSide), 10);
        line.Step(10);
        line.Offer(Said("two", DirectorSubtitle.FromOwnSide), 10.5);
        Assert.Equal("one", line.Step(10.5)!.Value.Line.Text);   // long enough to be read
        Assert.Equal("two", line.Step(11.9)!.Value.Line.Text);
        line.Offer(Said("mine", DirectorSubtitle.ForThePlayer), 12);
        Assert.Equal("mine", line.Step(12)!.Value.Line.Text);
        line.Offer(Said("three", DirectorSubtitle.FromOwnSide), 12.1);
        Assert.Equal("mine", line.Step(15)!.Value.Line.Text);
        Assert.Null(line.Step(18.1));                            // the other one waited too long: old news
    }

    [Fact]
    public void Who_a_message_is_for()
    {
        Assert.Equal(DirectorSubtitle.ForThePlayer, Game1.DirectorChatRank(ChatTarget.Individual, 7, 7, true));
        Assert.Equal(DirectorSubtitle.FromOwnSide, Game1.DirectorChatRank(ChatTarget.Individual, 8, 7, true));
        Assert.Equal(DirectorSubtitle.ForOwnGroup, Game1.DirectorChatRank(ChatTarget.Wing, 0, 7, true));
        Assert.Equal(DirectorSubtitle.FromOwnSide, Game1.DirectorChatRank(ChatTarget.Everyone, -1, 7, true));
        Assert.Equal(DirectorSubtitle.ForAll, Game1.DirectorChatRank(ChatTarget.Everyone, -1, 7, false));
    }

    private static RouteSector At(short id, float x, float y) => new(id, $"S{id}", new(x, y), Color.White);

    [Fact]
    public void After_an_aleph_the_next_sector_glides_into_the_place_of_the_first()
    {
        var route = new DirectorRoute();
        double now = Run(0, 2, t => route.Step(t, At(1, 0, 0), At(2, 0, -5)));
        Assert.Equal((1f, 1f), (route.Alpha, route.WayAlpha));
        Assert.Equal(Vector2.Zero, route.Rest(now));
        route.Step(now, At(2, 0, -5), At(3, 4, -5));
        Assert.Equal(new Vector2(0, -1), route.Rest(now));
        Assert.Equal(Vector2.Zero, route.Rest(now + 1));
        Assert.Equal((short)3, route.Next!.Value.Id);
        // No way any more: the second sector goes, the first rests.
        now = Run(now, 12, t => route.Step(t, At(2, 0, -5), null));
        Assert.Null(route.Next);
        Assert.Equal(0.45f, route.Alpha, 3);
    }

    [Fact]
    public void Two_sectors_at_one_place_still_have_a_direction() =>
        Assert.Equal(Vector2.UnitX, DirectorRoute.Direction(new(3, 3), new(3, 3)));

    [Fact]
    public void The_lines_at_the_top_leave_the_directors_picture_and_come_back_when_they_change()
    {
        var notice = new DirectorNotice();
        Assert.Equal(1f, notice.Step(0, film: false, 1));
        double now = Run(1, 2, t => notice.Step(t, true, 1));
        Assert.Equal(1f, notice.Step(now, true, 1));
        now = Run(now, 6, t => notice.Step(t, true, 1));
        Assert.Equal(0f, notice.Step(now, true, 1));
        now = Run(now, 1, t => notice.Step(t, true, 2));
        Assert.Equal(1f, notice.Step(now, true, 2));
        now = Run(now, 20, t => notice.Step(t, true, 2, must: true));
        Assert.Equal(1f, notice.Step(now, true, 2, must: true));
        Assert.Equal(1f, notice.Step(now, film: false, 2));
        Assert.Equal(DirectorNotice.KeyOf("Race 0:59 left"), DirectorNotice.KeyOf("Race 0:58 left"));
        Assert.NotEqual(DirectorNotice.KeyOf("PAUSED"), DirectorNotice.KeyOf("Skirmish"));
    }

    [Fact]
    public void The_petals_close_while_a_missile_locks()
    {
        var marks = new DirectorMarks();
        double now = Run(0, 1, t => marks.Step(t, 5, 0f));
        Assert.Equal((1f, 0f, false), (marks.Age, marks.Petals, marks.Locked));
        now = Run(now, 1, t => marks.Step(t, 5, 0.5f));
        Assert.Equal(0.5f, marks.Gap, 2);
        Assert.Equal(1f, marks.Petals);
        marks.Step(now, 5, 1f);
        Assert.Equal((true, 1f), (marks.Locked, marks.Lit));
        now = Run(now, 1, t => marks.Step(t, 5, 1f));
        Assert.Equal(0f, marks.Lit);
        Assert.Equal(0f, marks.Gap, 2);
        marks.Step(now, 6, 0f);                                 // another target: no lock on it
        Assert.Equal((false, 0f), (marks.Locked, marks.Petals));
    }

    [Fact]
    public void The_square_is_never_tiny_and_leaves_a_target_that_fills_the_picture()
    {
        Assert.Equal((15f, 1f), DirectorMarks.Square(0f, 1080f));
        Assert.Equal(30f, DirectorMarks.Square(0f, 2160f).Half);
        Assert.Equal(0f, DirectorMarks.Square(600f, 1080f).Alpha);
    }

    [Fact]
    public void The_key_goes_round_and_the_choice_is_kept()
    {
        var level = DirectorHudLevel.Full;
        foreach (var next in new[] { DirectorHudLevel.Marks, DirectorHudLevel.Off, DirectorHudLevel.Full })
            Assert.Equal(next, level = DirectorHud.Next(level));
        string path = Path.Combine(Path.GetTempPath(), $"dh1-{Guid.NewGuid():N}.json");
        try
        {
            new HudSettings { Director = DirectorHudLevel.Off }.Save(path);
            Assert.Equal(DirectorHudLevel.Off, HudSettings.Load(path, existingPlayer: false).Director);
            File.WriteAllText(path, "{ \"Skin\": \"modern\" }");
            Assert.Equal(DirectorHudLevel.Full, HudSettings.Load(path, existingPlayer: false).Director);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Distances_are_short()
    {
        Assert.Equal("850 m", DirectorHud.Distance(847f));
        Assert.Equal("1.2 km", DirectorHud.Distance(1234f));
    }

    /// <summary>A phone held upright is narrower than the shortest line: cutting a tenth and adding three dots never got shorter, and
    /// the page stood still.</summary>
    [Theory, InlineData(0), InlineData(6), InlineData(12), InlineData(27), InlineData(200)]
    public async Task A_line_is_shortened_on_any_width(int room)
    {
        const string line = "through the first aleph, then on to the enemy base";
        string cut = await Task.Run(() => DirectorHudView.Shortened(line, t => t.Length <= room)).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(cut.Length <= Math.Max(room, 8), cut);
        Assert.Equal(room >= line.Length, cut == line);
        Assert.StartsWith(cut.TrimEnd('.'), line);
    }
}
