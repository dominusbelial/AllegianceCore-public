using Allegiance.ClientCore.Session;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.SinglePlayer;
using Allegiance.TestInfra;
using Allegiance.Tools.McpSpawner;
using Xunit.Abstractions;
using View = Allegiance.Tools.McpSpawner.HumanSideCommand.View;

namespace Allegiance.ClientCore.Tests;

/// <summary>P1156b2 — the levels, the options and the small strike; no server.</summary>
[Trait("Tier", "Fast")]
public sealed class P1156B2LevelsTests
{
    private static HumansVsAiMode Parse(params string[] more) =>
        DriverOptions.Parse(["localhost", "6073", "--humans-vs-ai", "0:1", .. more]).HumansVsAi!;
    private static string Refused(params string[] args) =>
        Assert.Throws<ArgumentException>(() => DriverOptions.Parse(["localhost", "6073", .. args])).Message;

    [Fact]
    public void Skirmish_flies_exactly_as_before_and_from_the_same_table()
    {
        (SkirmishDifficulty Menu, BotLevel Level, (float, double, float) Knobs)[] expected =
            [(SkirmishDifficulty.Easy, BotLevel.Easy, (.55f, .4, .75f)), (SkirmishDifficulty.Normal, BotLevel.Normal, (1f, 0, 1f)),
                (SkirmishDifficulty.Hard, BotLevel.Hard, (1.5f, 0, 1.25f))];
        foreach (var (menu, level, knobs) in expected)
        {
            Assert.Equal(knobs, new SkirmishOptions { Difficulty = menu }.Knobs);
            Assert.Equal(knobs, (level.Accuracy, level.ReactionSeconds, level.Aggression));
            Assert.Same(level, BotLevel.All[(int)menu]);
            Assert.Equal(menu.ToString().ToLowerInvariant(), level.Name);
        }
        Assert.Equal(expected.Length, Enum.GetValues<SkirmishDifficulty>().Length);
    }

    [Theory]
    [InlineData("easy")]
    [InlineData("normal")]
    [InlineData("hard")]
    public void A_level_sets_aim_and_team_size_and_a_given_size_wins(string name)
    {
        var level = BotLevel.Parse(name);
        var mode = Parse("--difficulty", name);
        Assert.Equal((level, level.MinAi, level.AiRatio, 3), (mode.Level, mode.MinAi, mode.Ratio, mode.MinHumanSide));
        mode = Parse("--min-ai", "7", "--difficulty", name);
        Assert.Equal((level, 7, level.AiRatio), (mode.Level, mode.MinAi, mode.Ratio));
        mode = Parse("--difficulty", name, "--ai-ratio", "3.5");
        Assert.Equal((level, level.MinAi, 3.5), (mode.Level, mode.MinAi, mode.Ratio));
        using var clean = DriverEnvironment.Activate(new Dictionary<string, string?>
            { ["ALLEGIANCE_BOT_ACCURACY"] = null, ["ALLEGIANCE_BOT_REACTION"] = null, ["ALLEGIANCE_BOT_AGGRESSION"] = null });
        Assert.Equal(new BotDifficulty(level.Accuracy, (float)level.ReactionSeconds, level.Aggression), BotDifficulty.FromEnvironment(level));
    }

    [Fact]
    public void Harder_levels_are_harder_and_a_set_variable_still_wins()
    {
        for (int i = 1; i < BotLevel.All.Count; i++)
        {
            var (easier, harder) = (BotLevel.All[i - 1], BotLevel.All[i]);
            Assert.True(harder.Accuracy > easier.Accuracy && harder.Aggression > easier.Aggression && harder.ReactionSeconds <= easier.ReactionSeconds
                && harder.MinAi > easier.MinAi && harder.AiRatio > easier.AiRatio);
        }
        using var variables = DriverEnvironment.Activate(new Dictionary<string, string?>
            { ["ALLEGIANCE_BOT_ACCURACY"] = "0.7", ["ALLEGIANCE_BOT_REACTION"] = null, ["ALLEGIANCE_BOT_AGGRESSION"] = null });
        Assert.Equal(new BotDifficulty(.7f, 0, 1.25f), BotDifficulty.FromEnvironment(BotLevel.Hard));
    }

    [Fact]
    public void Wrong_values_are_refused_and_name_the_right_ones()
    {
        foreach (string wrong in new[] { "", "Hard", "insane", "2" })
            Assert.Contains("easy, normal, hard", Refused("--humans-vs-ai", "0:1", "--difficulty", wrong));
        foreach (string wrong in new[] { "", "yes", "AUTO" })
            Assert.Contains("auto, on or off", Refused("--humans-vs-ai", "0:1", "--ai-commander", wrong));
        Assert.Contains("--humans-vs-ai", Refused("--difficulty", "easy"));
        Assert.Contains("--humans-vs-ai", Refused("--backfill-seats", "5", "--difficulty", "easy"));
        Assert.Contains("--humans-vs-ai", Refused("--ai-commander", "off"));
        Assert.Contains("missing value", Refused("--humans-vs-ai", "0:1", "--difficulty"));
        Assert.Equal((AiCommander.Auto, AiCommander.On, AiCommander.Off), (Parse().Commander, Parse("--ai-commander", "on").Commander, Parse("--ai-commander", "off").Commander));
    }

    [Fact]
    public void A_small_side_sends_what_it_has_and_comes_again()
    {
        var settings = ShowcaseFinale.HumansVsAi;
        settings.Validate();
        Assert.True(settings.RepeatedRuns);
        Assert.False(new ShowcaseFinale.Settings(EarlyStrikes: true).RepeatedRuns);     // skirmish keeps MA-034's rules
        StrikeVolley.Requirement need = new(6, 5, 9, 20, 50, 5000, 5000, 1, CanKill: true);
        Assert.Equal(3, EarlyStrikePolicy.OneRun(need, 3).KillBombers);                  // four pilots, a base that needs five
        Assert.Equal(5, EarlyStrikePolicy.OneRun(need, 10).KillBombers);
        Assert.False(EarlyStrikePolicy.ShouldLaunch(true, 3, need, 3, 0, 0));
        Assert.True(EarlyStrikePolicy.ShouldLaunch(true, 3, EarlyStrikePolicy.OneRun(need, 3), 3, 0, 0));
        Assert.Equal((1, 0, 1, 3), (EarlyStrikePolicy.Escorts(4, 3), EarlyStrikePolicy.Escorts(3, 3), EarlyStrikePolicy.Escorts(8, 6), EarlyStrikePolicy.Escorts(9, 5)));
    }
}

/// <summary>P1156b2 — who commands the humans' side; no server.</summary>
[Trait("Tier", "Fast")]
public sealed class P1156B2HumanSideCommandTests
{
    private const short Ann = 1, Ben = 2, Bot = 10, Wingman = 11;
    private static View Side(short? leader, bool delegated = false, params short[] humans) =>
        new(leader, humans.ToDictionary(h => h, h => h == Ann ? "Ann" : "Ben"), Bot, delegated);

    [Fact]
    public void Auto_steps_aside_for_a_human_and_returns_after_the_grace()
    {
        var command = new HumanSideCommand(AiCommander.Auto);
        Assert.Null(command.Update(Side(Bot, false, Ann), 0));
        Assert.False(command.HumanCommands);
        Assert.Null(command.Update(Side(Ann, false, Ann), 1));
        Assert.True(command.HumanCommands);
        Assert.Null(command.Update(Side(null), 2));                     // between two matches
        Assert.True(command.HumanCommands);
        command.Update(Side(Bot), 10);
        Assert.True(command.HumanCommands);                             // Ann may be back in a moment
        command.Update(Side(Bot), 10 + HumanSideCommand.ReturnSeconds);
        Assert.False(command.HumanCommands);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(500)]
    public void Auto_gives_command_back_to_the_human_commander_who_returns(double away)
    {
        var command = new HumanSideCommand(AiCommander.Auto);
        command.Update(Side(Ann, false, Ann, Ben), 0);
        Assert.Null(command.Update(Side(Bot, false, Ben), 10));
        Assert.Equal(Ann, command.Update(Side(Bot, false, Ann, Ben), 10 + away));
        Assert.True(command.HumanCommands);                             // nothing is spent while the server answers
        Assert.Equal(Ann, command.Update(Side(Bot, false, Ann, Ben), 14 + away));
        Assert.Null(command.Update(Side(Ann, false, Ann, Ben), 15 + away));
    }

    [Fact]
    public void Nobody_takes_command_from_a_human()
    {
        foreach (var option in Enum.GetValues<AiCommander>())
        {
            var command = new HumanSideCommand(option);
            command.Update(Side(Ann, false, Ann, Ben), 0);
            command.Update(Side(Bot, false, Ben), 1);
            Assert.Null(command.Update(Side(Ben, false, Ann, Ben), 40));      // Ben took over: Ann's return changes nothing
            Assert.True(command.HumanCommands);
            Assert.False(command.AgreesToMutiny(Side(Ben, false, Ann, Ben), Ann));
        }
    }

    [Fact]
    public void A_human_can_hand_the_economy_to_the_bot()
    {
        var command = new HumanSideCommand(AiCommander.Auto);
        command.Update(Side(Ann, false, Ann), 0);
        command.Update(Side(Ann, true, Ann), 1);                        // donates everything to the bot
        Assert.False(command.HumanCommands);
        command.Update(Side(Ann, false, Ann), 2);
        Assert.True(command.HumanCommands);
        // Leadership itself went to the bot while Ann was there all the time.
        command.Update(Side(Bot, false, Ann), 3);
        Assert.Null(command.Update(Side(Bot, false, Ann), 3 + HumanSideCommand.SettleSeconds));
        Assert.False(command.HumanCommands);
        Assert.Null(command.Update(Side(Bot), 60));
        Assert.Null(command.Update(Side(Bot, false, Ann), 70));
    }

    [Fact]
    public void On_keeps_command_after_a_human_left_and_off_gives_it_to_any_human()
    {
        var on = new HumanSideCommand(AiCommander.On);
        on.Update(Side(Ann, false, Ann), 0);
        Assert.True(on.HumanCommands);                                  // but never beside a human commander
        on.Update(Side(Bot), 1);
        Assert.False(on.HumanCommands);
        Assert.Null(on.Update(Side(Bot, false, Ann), 50));
        Assert.False(on.AgreesToMutiny(Side(Bot, false, Ann), Ann));

        var off = new HumanSideCommand(AiCommander.Off);
        Assert.Null(off.Update(Side(Wingman) with { BotCommander = null }, 0));
        Assert.Equal(Ann, off.Update(Side(Wingman, false, Ben, Ann) with { BotCommander = null }, 1));
    }

    [Fact]
    public void Wingmen_pass_command_on_and_only_a_lone_human_gets_the_bots_votes()
    {
        var command = new HumanSideCommand(AiCommander.Auto);
        Assert.Equal(Bot, command.Update(Side(Wingman, false, Ann), 0));
        Assert.True(command.AgreesToMutiny(Side(Bot, false, Ann), Ann));
        Assert.False(command.AgreesToMutiny(Side(Bot, false, Ann, Ben), Ann));    // the humans decide
        Assert.False(command.AgreesToMutiny(Side(Bot, false, Ann), Wingman));
    }
}

/// <summary>P1156b2 — the real driver, a real Humans vs AI server and a human who takes command, in real time.</summary>
[Collection("LiveNetwork"), Trait("Tier", "Live"), Trait("Requires", "Artwork")]
public sealed class P1156B2CommanderLiveTests(ITestOutputHelper output)
{
    private sealed class Table(P1156BHumansVsAiDriverTests.Match match)
    {
        internal short? Leader() { lock (match.Rig.Gate) return Side().LeaderShipId; }
        internal long Invested() { lock (match.Rig.Gate) return Side().Buckets.Sum(b => (long)b.InvestedMoney); }
        internal string LeaderName() { lock (match.Rig.Gate) return match.Rig.Server.Ships.FirstOrDefault(s => s.Ship.Id == Side().LeaderShipId)?.Ship.Name ?? ""; }
        private Allegiance.Core.Model.Side Side() => match.Rig.Server.Ships.First(s => s.Ship.Mission is not null).Ship.Mission!.Sides.Single(s => s.Id == 0);
        internal async Task Until(string what, Func<bool> done, double seconds)
        {
            for (long end = Environment.TickCount64 + (long)(seconds * 1000); Environment.TickCount64 < end; await Task.Delay(50)) if (done()) return;
            Assert.Fail($"{what}; leader '{LeaderName()}', invested {Invested()}");
        }
        /// <summary>One donation may already be on its way when command changes hands.</summary>
        internal async Task NothingIsSpent(double seconds)
        {
            await Task.Delay(1500);
            Rose();
            for (long end = Environment.TickCount64 + (long)(seconds * 1000); Environment.TickCount64 < end; await Task.Delay(50))
                Assert.False(Rose(), "money was spent beside a human commander");
        }
        /// <summary>Since the last look. A finished item falls back to zero, so only a rise is a payment.</summary>
        internal bool Rose() { long now = Invested(), before = _seen; _seen = now; return now > before; }
        private long _seen = long.MaxValue;
    }

    [SkippableFact]
    public async Task Auto_hands_command_over_and_back()
    {
        Require.Artwork();
        await using var match = new P1156BHumansVsAiDriverTests.Match(new(0, 1));
        var table = new Table(match);
        await match.Until((0, 3, 5));                 // the first on a side leads it: that must not be Ann
        await match.Join("Ann");
        await match.Until((1, 2, 5));
        await table.Until("the bot runs the economy", () => table.Invested() > 0 && table.LeaderName().StartsWith("mcp-cmd"), 60);

        match.Humans["Ann"].SendChat("#mutiny", ChatTarget.Team);
        await table.Until("a lone human need not wait for the vote to end", () => table.LeaderName() == "Ann", 10);
        await table.NothingIsSpent(8);
        Assert.True(match.Manager.HumanSideCommanded);
        var ann = match.Humans["Ann"];
        lock (ann.Gate) Assert.Contains(ann.World.Events.Chats, c => c.Message.StartsWith("You are in command"));

        match.Leave("Ann");
        await table.Until("a bot leads", () => table.LeaderName().StartsWith("mcp-"), 10);
        await table.NothingIsSpent(5);
        await match.Join("Ann");
        await table.Until("the returning commander commands again", () => table.LeaderName() == "Ann", 10);
        await table.NothingIsSpent(5);

        match.Leave("Ann");
        await table.Until("a bot leads", () => table.LeaderName().StartsWith("mcp-"), 10);
        await table.NothingIsSpent(5);
        await table.Until("the bot runs the economy again", () => table.Rose() && !match.Manager.HumanSideCommanded, 75);
        Assert.Equal(0, match.Rig.Server.SimPassStageFailures);
        output.WriteLine($"leader at the end: {table.LeaderName()}");
    }

    [SkippableFact]
    public async Task Off_seats_no_commander_and_leaves_command_to_the_first_human()
    {
        Require.Artwork();
        await using var match = new P1156BHumansVsAiDriverTests.Match(new HumansVsAiMode(0, 1) { Commander = AiCommander.Off });
        var table = new Table(match);
        await match.Until((0, 3, 5));
        Assert.StartsWith("mcp-", table.LeaderName());
        Assert.DoesNotContain("cmd", table.LeaderName());
        await match.Join("Ann");
        await table.Until("the wingman makes way", () => table.LeaderName() == "Ann", 15);
        await match.Until((1, 2, 5));
        await table.NothingIsSpent(5);
        Assert.Equal(0, table.Invested());
    }
}
