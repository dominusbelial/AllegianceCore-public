using System.Reflection;
using System.Runtime.CompilerServices;
using Allegiance.SinglePlayer;
using Allegiance.SinglePlayer.Challenges;
using Command = Allegiance.ClientCore.MonoGame.ChallengeScreenModel.Command;
using View = Allegiance.ClientCore.MonoGame.ChallengeScreenModel.View;

namespace Allegiance.ClientCore.MonoGame.Tests;

/// <summary>MA-037 — the menu row, the challenge screens and the match line, without graphics. The real windows are
/// driven by <c>tools/ma037-challenge-proof</c>, in Classic and Modern.</summary>
public sealed class MA037ChallengeScreensTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ma037-ui-").FullName;
    private string Settings => Path.Combine(_folder, "player.json");
    public void Dispose() => Directory.Delete(_folder, true);

    private static readonly DateTime Utc = new(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);
    private static readonly ChallengeEntry Bad = new("bad.json", null, [new("goal", "missing.", "a goal.")], false);
    private static ChallengeScreenModel Model(params ChallengeEntry[] own)
    {
        var model = new ChallengeScreenModel();
        model.Load([.. ChallengeLibrary.Shipped(Utc), .. own]);
        return model;
    }

    [Fact]
    public void The_menu_row_comes_last_and_only_when_asked_for()
    {
        var with = IntroScreenModel.Entries(true, true, recordings: true, challenges: true);
        Assert.Equal(new IntroEntry("Weekly challenge", IntroCommand.Challenge), with[^1]);
        Assert.Equal(IntroScreenModel.Entries(true, true, recordings: true), with[..^1]);
        foreach (var (w, h) in new[] { (800, 480), (1280, 720), (1920, 1080) })
            Assert.True(IntroLayout.Compute(w, h, with.Length).LastRowBottom <= IntroLayout.PilotField(w, h).Y);
    }

    [Fact]
    public void The_page_opens_on_this_weeks_challenge_with_story_goal_best_and_start()
    {
        var model = Model();
        Assert.Equal((View.Page, "This week's challenge"), (model.Current, model.Subtitle));
        Assert.Equal(model.Challenge!.Name, model.Title);
        var text = model.Lines(null).Select(l => l.Text).ToArray();
        Assert.Contains(model.Challenge.Story, text);
        Assert.Contains("Goal: " + ChallengeGoals.Sentence(model.Challenge), text);
        Assert.Contains("Best result: none yet", text);
        Assert.Contains(ChallengeScreenModel.StartNote, text);
        var best = new Dictionary<string, ChallengeResult> { [model.Challenge.Key] = new("x", true, 700, 3, 1) };
        Assert.Contains("Best result: Reached - 11:40, 3 kills, 1 loss", model.Lines(best).Select(l => l.Text));
        Assert.Equal(Command.Start, model.Activate());
    }

    [Fact]
    public void The_list_opens_the_others_and_a_bad_file_can_be_read_about_but_not_started()
    {
        var model = Model(Bad);
        model.Move(1);
        Assert.Equal(Command.List, model.Activate());
        Assert.Equal((View.List, 5), (model.Current, model.RowCount));
        model.Move(1);
        Assert.Equal(Command.Page, model.Activate());
        Assert.Equal((model.Entries[1].Challenge!.Name, "Weekly challenge"), (model.Title, model.Subtitle));
        model.Open(View.List);
        Assert.Equal(1, model.Selected);
        model.Select(3);
        model.Activate();
        Assert.DoesNotContain(model.Buttons, b => b.Command == Command.Start);
        Assert.Equal("goal: missing. Good: a goal.", Assert.Single(model.Lines(null)).Text);
        Assert.Equal(("bad.json", "Cannot be played"), ChallengeScreenModel.ListRow(Bad, null));
        model.Open(View.List);
        Assert.False(model.Back());
        Assert.True(model.Back());
    }

    [Fact]
    public void The_result_says_reached_or_not_with_time_kills_losses_and_try_again()
    {
        var model = Model();
        var status = new ChallengeStatus(ChallengeOutcome.Missed, "Time is up.", new(605.2) { YourKills = 4, YourLosses = 2 }, 0);
        model.ShowResult(status, ChallengeResult.From(model.Challenge!, status), true, "AAAA-BBBB-CCCC-DDDD");
        Assert.Equal(("Goal not reached", model.Challenge!.Name), (model.Title, model.Subtitle));
        var text = string.Join('\n', model.Lines(null).Select(l => l.Text));
        Assert.Contains("Time is up.", text);
        Assert.Contains("Time 10:05 | Your kills 4 | Your losses 2", text);
        Assert.Contains("best result so far", text);
        Assert.Contains("AAAA-BBBB-CCCC-DDDD", text);
        Assert.Equal("Try again", model.Buttons[0].Label);
        Assert.Equal(Command.Start, model.Activate());
        model.Move(1);
        Assert.Equal(Command.Page, model.Activate());
        Assert.Equal(View.Page, model.Current);
    }

    [Theory]
    [InlineData(800, 480)] [InlineData(1280, 720)] [InlineData(1920, 1080)]
    public void Rows_stay_in_the_window_and_the_pointer_hits_what_is_drawn(int w, int h)
    {
        var model = Model(Enumerable.Repeat(Bad, 32).ToArray());
        foreach (var view in new[] { View.Page, View.List, View.Result })
        {
            model.Open(view);
            for (int step = 0; step < model.RowCount; step++, model.Move(1))
            {
                var (first, count) = model.Window(h);
                Assert.InRange(model.Selected, first, first + count - 1);
                for (int i = 0; i < count; i++)
                {
                    var row = model.Row(i, w, h);
                    Assert.True(row.X >= 0 && row.Right <= w && row.Y >= 110 && row.Bottom <= h - 50, $"{view} row {i}: {row}");
                    Assert.Equal(first + i, model.Hit(row.CenterX, row.CenterY, w, h));
                }
            }
        }
        // Whatever a file or its problems say, the text ends above the buttons.
        model.Open(View.Page);
        for (int lines = 1; lines <= 16; lines++)
        {
            var (step, gap, scale) = model.TextFit(lines, Math.Min(lines, 5), h);
            Assert.True(ChallengeScreenModel.TextTop(h) + lines * step + Math.Min(lines, 5) * gap <= model.ButtonsTop(h));
            Assert.InRange(scale, .5f, 1f);
        }
    }

    [Fact]
    public void The_match_line_shows_goal_progress_and_time()
    {
        var hold = Model().Entries.Single(e => e.Source == "hold-the-line.json").Challenge! with { Goal = new(ChallengeGoalType.HoldBase) { Minutes = 15, YourKills = 2 } };
        var judge = new ChallengeJudge(hold);
        Assert.Equal("Keep your starting base   Your kills 0/2   15:00 left", ChallengeScreenModel.MatchLine(hold, judge.Status));
        judge.Observe(new(60.3) { YourKills = 1 });
        Assert.Equal("Keep your starting base   Your kills 1/2   14:00 left", ChallengeScreenModel.MatchLine(hold, judge.Status));
        judge.Observe(new(900) { YourKills = 2 });
        Assert.Equal("GOAL REACHED - Your starting base still stands.", ChallengeScreenModel.MatchLine(hold, judge.Status));
        var kills = hold with { Goal = new(ChallengeGoalType.Kills) { Count = 9, YourLosses = 3 }, TimeLimitMinutes = null };
        judge = new(kills);
        judge.Observe(new(75) { SideKills = 4, YourLosses = 1 });
        Assert.Equal("Your side destroys 9 ships 4/9   Your losses 1/3   1:15", ChallengeScreenModel.MatchLine(kills, judge.Status));
    }

    [Fact]
    public void The_result_goes_into_the_players_file_and_leaves_the_rest_of_it_alone()
    {
        new IntroPreferences { Pilot = "Ada", Skirmish = new SkirmishPrefs() }.Save(Settings);
        Assert.DoesNotContain("Challenges", File.ReadAllText(Settings));
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        var game = (Game1)RuntimeHelpers.GetUninitializedObject(typeof(Game1));
        void Set(string name, object value) => typeof(Game1).GetField(name, hidden)!.SetValue(game, value);
        var model = Model();
        Set("_challenges", model);
        Set("_playerPrefsPath", Settings);
        void Keep(double seconds) => typeof(Game1).GetMethod("KeepChallengeResult", hidden)!.Invoke(game,
            [model.Challenge, new ChallengeStatus(ChallengeOutcome.Reached, "Done.", new(seconds) { YourKills = 3 }, null), "code"]);
        // Kills decide where the time is the goal, so use a goal where the time decides.
        while (model.Challenge!.Goal.Type == ChallengeGoalType.HoldBase) { model.Open(View.List); model.Move(1); model.Activate(); }
        Keep(700);
        Keep(800);
        var saved = IntroPreferences.Load(Settings);
        Assert.Equal(700, Assert.Single(saved.Challenges!).Value.Seconds);
        Assert.Equal(("Ada", true), (saved.Pilot, saved.Skirmish is not null));
        Keep(600);
        Assert.Equal(600, IntroPreferences.Load(Settings).Challenges![model.Challenge.Key].Seconds);
        Assert.Equal(Path.Combine(_folder, "challenges"), Game1.ChallengesFolder(Settings));
    }
}
