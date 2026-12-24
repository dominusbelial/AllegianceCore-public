using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.SinglePlayer;
using Allegiance.SinglePlayer.Challenges;
using Allegiance.TestInfra;
using Allegiance.Tools.McpSpawner;
using Xunit.Abstractions;
using Srv = Allegiance.Server.Server;

namespace Allegiance.ClientCore.Tests;

/// <summary>MA-037 — reading and refusing challenge files, the week rule, the goals and the best result.</summary>
public sealed class MA037ChallengeTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ma037-").FullName;
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private const string Good = """
        { "version": 1, "name": "Test", "story": "A test.", "map": { "type": "Brawl", "seed": 7 },
          "you": { "race": "Iron Coalition", "pilots": 3 }, "enemy": { "race": "Bios", "pilots": 4 },
          "goal": { "type": "win" } }
        """;

    /// <summary>The good file with one change. The path is written with dots; a null value removes the field.</summary>
    private static string With(string path, string? json)
    {
        var root = JsonNode.Parse(Good)!.AsObject();
        var parts = path.Split('.');
        var at = root;
        foreach (string part in parts[..^1]) { if (at[part] is not JsonObject) at[part] = new JsonObject(); at = at[part]!.AsObject(); }
        at.Remove(parts[^1]);
        if (json is not null) at[parts[^1]] = JsonNode.Parse(json);
        return root.ToJsonString();
    }

    internal static Challenge Make(ChallengeGoal goal, double? limit = null) => ChallengeFile.Read(Good).Challenge! with { Goal = goal, TimeLimitMinutes = limit };

    // ── files ───────────────────────────────────────────────────────────────

    [Fact]
    public void A_short_file_is_read_and_the_rest_takes_the_usual_values()
    {
        var (challenge, problems) = ChallengeFile.Read(Good);
        Assert.Empty(problems);
        Assert.Equal((1, "Test", 7, 25, 3, 35, 4), (challenge!.Version, challenge.Name, challenge.Map.Seed, challenge.You.RaceId, challenge.You.Pilots, challenge.Enemy.RaceId, challenge.Enemy.Pilots));
        Assert.Equal((SkirmishDifficulty.Normal, 1d, null, new ChallengeOptions()), (challenge.BotSkill, challenge.StartMoney, challenge.TimeLimitMinutes, challenge.Options));
    }

    [Theory]
    [InlineData("version", null, "version")]
    [InlineData("name", "\"\"", "name")]
    [InlineData("name", "\"12345678901234567890123456789012345678901\"", "name")]
    [InlineData("story", null, "story")]
    [InlineData("map.type", "\"DiamondRing\"", "map.type")]      // needs more than two sides (Igc/mapmakerigc.cpp:1930-1934)
    [InlineData("map.type", "\"../secret.igc\"", "map.type")]
    [InlineData("map.file", "\"other.igc\"", "map.file")]        // no paths
    [InlineData("map.seed", null, "map.seed")]
    [InlineData("map.seed", "1.5", "map.seed")]
    [InlineData("map.neutralRocks", "41", "map.neutralRocks")]
    [InlineData("you.race", "\"Romulans\"", "you.race")]
    [InlineData("you.pilots", "0", "you.pilots")]
    [InlineData("enemy.pilots", "31", "enemy.pilots")]
    [InlineData("enemy.pilots", "\"four\"", "enemy.pilots")]
    [InlineData("botSkill", "\"Godlike\"", "botSkill")]
    [InlineData("startMoney", "10", "startMoney")]               // Igc/igc.h:1424 allows 0 to 9
    [InlineData("options.script", "\"run\"", "options.script")]  // no code
    [InlineData("options.killsToWin", "0", "options.killsToWin")]
    [InlineData("options.botsStrikeEarly", "\"yes\"", "options.botsStrikeEarly")]
    [InlineData("goal.type", "\"flags\"", "goal.type")]
    [InlineData("goal.minutes", "5", "goal.minutes")]            // win has no minutes
    [InlineData("goal.yourKills", "-1", "goal.yourKills")]
    [InlineData("timeLimitMinutes", "0", "timeLimitMinutes")]
    [InlineData("download", "\"http://example.invalid/x\"", "download")]
    public void A_wrong_field_is_refused_and_named(string path, string? json, string where)
    {
        var (challenge, problems) = ChallengeFile.Read(With(path, json));
        Assert.Null(challenge);
        var problem = Assert.Single(problems);
        Assert.Equal(where, problem.Where);
        Assert.NotEmpty(problem.Wrong);
        Assert.NotEmpty(problem.Good);
    }

    [Fact]
    public void Every_problem_is_listed_at_once_and_broken_text_names_its_line()
    {
        var problems = ChallengeFile.Read("""{ "version": 1, "name": "x", "story": "y", "map": { "type": "Cube" }, "goal": { "type": "kills" } }""").Problems;
        Assert.Equal(["enemy", "goal.count", "map.seed", "map.type", "you"], problems.Select(p => p.Where).Order(StringComparer.Ordinal));
        // The advice names every field there is, also the ones this file leaves out.
        Assert.Contains("options, goal, timeLimitMinutes", ChallengeFile.Read(With("script", "1")).Problems.Single().Good);
        Assert.Equal("line 2", Assert.Single(ChallengeFile.Read("{ \"version\": 1,\n  oops }").Problems).Where);
        Assert.NotEmpty(ChallengeFile.Read("[]").Problems);
        Assert.NotEmpty(ChallengeFile.Read("").Problems);
        Assert.NotEmpty(ChallengeFile.Read(Good.Replace("\"version\": 1", "\"version\": 1, \"version\": 2")).Problems);
        Assert.NotEmpty(ChallengeFile.Read(With("goal", """{ "type": "hold-base", "minutes": 5 }""").Replace("\"goal\"", "\"timeLimitMinutes\": 9, \"goal\"")).Problems);
    }

    [Fact]
    public void The_folder_lists_good_and_bad_files_and_opens_no_links()
    {
        Assert.Empty(ChallengeLibrary.FromFolder(Path.Combine(_folder, "missing")));
        Assert.False(Directory.Exists(Path.Combine(_folder, "missing")));
        File.WriteAllText(Path.Combine(_folder, "b.json"), Good);
        File.WriteAllText(Path.Combine(_folder, "a.json"), "{");
        File.WriteAllText(Path.Combine(_folder, "note.txt"), Good);
        File.WriteAllText(Path.Combine(_folder, "large.json"), Good + new string(' ', ChallengeFile.MaxBytes));
        Directory.CreateDirectory(Path.Combine(_folder, "sub"));
        File.WriteAllText(Path.Combine(_folder, "sub", "c.json"), Good);
        if (!OperatingSystem.IsWindows()) File.CreateSymbolicLink(Path.Combine(_folder, "link.json"), Path.Combine(_folder, "b.json"));
        var entries = ChallengeLibrary.FromFolder(_folder);
        Assert.Equal(OperatingSystem.IsWindows() ? ["a.json", "b.json", "large.json"] : ["a.json", "b.json", "large.json", "link.json"], entries.Select(e => e.Source));
        Assert.Equal("b.json", Assert.Single(entries, e => e.Challenge is not null).Source);
        Assert.All(entries, e => Assert.Equal(e.Challenge is null, e.Problems.Count > 0));
    }

    [Fact]
    public void The_three_shipped_challenges_are_valid_different_and_cannot_be_reached_by_doing_nothing()
    {
        var shipped = ChallengeLibrary.ShippedNames.Select(n => ChallengeFile.Read(ChallengeLibrary.ShippedText(n))).ToArray();
        Assert.Equal(3, shipped.Length);
        Assert.All(shipped, s => Assert.Empty(s.Problems));
        var all = shipped.Select(s => s.Challenge!).ToArray();
        Assert.Equal(3, all.Select(c => c.Goal.Type).Distinct().Count());
        Assert.Equal(3, all.Select(c => c.Enemy.Race).Distinct().Count());
        Assert.Equal(3, all.Select(c => c.Map.Seed).Distinct().Count());
        Assert.All(all, c => Assert.True(c.Goal.YourKills > 0));
        Assert.All(all, c => Assert.True(c.TimeLimitMinutes is not null || c.Goal.Type == ChallengeGoalType.HoldBase));
        foreach (var c in all)
        {
            // Everything your side can do, without you.
            var judge = new ChallengeJudge(c);
            for (int second = 0; second <= 60 * 60; second++)
                judge.Observe(new(second) { SideKills = second, EnemyHomeLost = second > 60, EnemyBasesLost = 1, Over = second == 3600, Winner = 0 });
            Assert.Equal(ChallengeOutcome.Missed, judge.Status.Outcome);
        }
    }

    [Fact]
    public void The_key_follows_how_it_plays_and_not_the_story_or_the_language()
    {
        var c = Make(new(ChallengeGoalType.Win), 12.5);
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            string german = c.Key;
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Assert.Equal(german, c.Key);
        }
        finally { CultureInfo.CurrentCulture = before; }
        Assert.Equal(c.Key, (c with { Story = "Other words." }).Key);
        Assert.NotEqual(c.Key, (c with { TimeLimitMinutes = 13 }).Key);
        Assert.NotEqual(c.Key, (c with { Version = 2 }).Key);
        Assert.NotEqual(c.Key, (c with { Map = c.Map with { Seed = 8 } }).Key);
    }

    // ── the week ────────────────────────────────────────────────────────────

    [Fact]
    public void The_week_turns_on_Monday_midnight_utc_and_runs_on_across_new_year()
    {
        static DateTime Utc(int y, int m, int d, int h = 0, int min = 0) => new(y, m, d, h, min, 0, DateTimeKind.Utc);
        Assert.Equal(ChallengeCalendar.WeekNumber(Utc(2026, 1, 11, 23, 59)) + 1, ChallengeCalendar.WeekNumber(Utc(2026, 1, 12)));
        // 2026 has 53 calendar weeks; its last one goes on until Sunday 3 January 2027.
        Assert.Equal(53, ISOWeek.GetWeekOfYear(Utc(2026, 12, 31)));
        int last = ChallengeCalendar.WeekNumber(Utc(2026, 12, 28));
        Assert.Equal(last, ChallengeCalendar.WeekNumber(Utc(2026, 12, 31, 23, 59)));
        Assert.Equal(last, ChallengeCalendar.WeekNumber(Utc(2027, 1, 1)));
        Assert.Equal(last, ChallengeCalendar.WeekNumber(Utc(2027, 1, 3, 23, 59)));
        Assert.Equal(last + 1, ChallengeCalendar.WeekNumber(Utc(2027, 1, 4)));
        Assert.Equal(Utc(2026, 12, 28), ChallengeCalendar.WeekStart(Utc(2027, 1, 2)));
        // Ten years of Mondays: always the next challenge, never the same twice, never one left out.
        for (var monday = Utc(2025, 12, 29); monday.Year < 2036; monday = monday.AddDays(7))
            Assert.Equal((ChallengeCalendar.Index(monday, 3) + 1) % 3, ChallengeCalendar.Index(monday.AddDays(7), 3));
        Assert.Throws<ArgumentException>(() => ChallengeCalendar.WeekNumber(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Local)));
    }

    [Fact]
    public void This_weeks_challenge_is_first_and_the_other_two_follow()
    {
        var utc = new DateTime(2026, 12, 24, 0, 0, 0, DateTimeKind.Utc);
        var now = ChallengeLibrary.Shipped(utc);
        var next = ChallengeLibrary.Shipped(utc.AddDays(7));
        Assert.Equal([true, false, false], now.Select(e => e.ThisWeek));
        Assert.Equal(ChallengeLibrary.ShippedNames.Order(), now.Select(e => e.Source).Order());
        Assert.Equal(now[1].Source, next[0].Source);
    }

    // ── goals ───────────────────────────────────────────────────────────────

    private static ChallengeOutcome Judge(Challenge challenge, params ChallengeFacts[] facts)
    {
        var judge = new ChallengeJudge(challenge);
        foreach (var f in facts) judge.Observe(f);
        Assert.Equal(judge.Status.Decided, judge.Status.Reason.Length > 0);
        return judge.Status.Outcome;
    }

    [Fact]
    public void Win_is_reached_by_the_native_result_and_missed_by_loss_draw_or_time()
    {
        var c = Make(new(ChallengeGoalType.Win), limit: 10);
        Assert.Equal(ChallengeOutcome.Running, Judge(c, new ChallengeFacts(599)));
        Assert.Equal(ChallengeOutcome.Reached, Judge(c, new ChallengeFacts(300) { Over = true, Winner = 0 }));
        Assert.Equal(ChallengeOutcome.Missed, Judge(c, new ChallengeFacts(300) { Over = true, Winner = 1 }));
        Assert.Equal(ChallengeOutcome.Missed, Judge(c, new ChallengeFacts(300) { Over = true }));
        Assert.Equal(ChallengeOutcome.Missed, Judge(c, new ChallengeFacts(600), new ChallengeFacts(700) { Over = true, Winner = 0 }));
    }

    [Fact]
    public void Hold_base_is_reached_by_time_or_victory_and_missed_when_the_base_falls()
    {
        var c = Make(new(ChallengeGoalType.HoldBase) { Minutes = 10 });
        Assert.Equal(ChallengeOutcome.Running, Judge(c, new ChallengeFacts(599)));
        Assert.Equal(ChallengeOutcome.Reached, Judge(c, new ChallengeFacts(600)));
        Assert.Equal(ChallengeOutcome.Reached, Judge(c, new ChallengeFacts(300) { Over = true, Winner = 0 }));
        Assert.Equal(ChallengeOutcome.Missed, Judge(c, new ChallengeFacts(300) { Over = true, Winner = 1 }));
        Assert.Equal(ChallengeOutcome.Missed, Judge(c, new ChallengeFacts(599) { HomeLost = true }, new ChallengeFacts(601)));
        Assert.Equal(ChallengeOutcome.Missed, Judge(c, new ChallengeFacts(600) { HomeLost = true }));
    }

    [Fact]
    public void Destroy_station_tells_the_starting_base_from_any_base()
    {
        var home = Make(new(ChallengeGoalType.DestroyStation) { Station = ChallengeStation.Home }, limit: 10);
        var any = Make(new(ChallengeGoalType.DestroyStation) { Station = ChallengeStation.Any }, limit: 10);
        var outpost = new ChallengeFacts(300) { EnemyBasesLost = 1 };
        Assert.Equal(ChallengeOutcome.Running, Judge(home, outpost));
        Assert.Equal(ChallengeOutcome.Reached, Judge(any, outpost));
        Assert.Equal(ChallengeOutcome.Reached, Judge(home, outpost with { EnemyHomeLost = true }));
        Assert.Equal(ChallengeOutcome.Missed, Judge(home, outpost, new ChallengeFacts(600)));
        Assert.Equal(ChallengeOutcome.Missed, Judge(any, new ChallengeFacts(600)));
    }

    [Fact]
    public void Kills_and_money_are_reached_at_the_number_and_missed_at_the_end()
    {
        var kills = Make(new(ChallengeGoalType.Kills) { Count = 5 }, limit: 10);
        Assert.Equal(ChallengeOutcome.Running, Judge(kills, new ChallengeFacts(1) { SideKills = 4 }));
        Assert.Equal(ChallengeOutcome.Reached, Judge(kills, new ChallengeFacts(1) { SideKills = 5 }));
        Assert.Equal(ChallengeOutcome.Missed, Judge(kills, new ChallengeFacts(600) { SideKills = 4 }));
        var money = Make(new(ChallengeGoalType.Money) { Count = 900 });
        Assert.Equal(ChallengeOutcome.Running, Judge(money, new ChallengeFacts(9000) { YourMoney = 899 }));
        Assert.Equal(ChallengeOutcome.Reached, Judge(money, new ChallengeFacts(1) { YourMoney = 900 }));
        Assert.Equal(ChallengeOutcome.Missed, Judge(money, new ChallengeFacts(1) { Over = true, Winner = 0, YourMoney = 899 }));
    }

    [Fact]
    public void Own_kills_and_own_losses_count_with_every_goal()
    {
        var c = Make(new(ChallengeGoalType.DestroyStation) { YourKills = 2, YourLosses = 1 }, limit: 10);
        var done = new ChallengeFacts(100) { EnemyHomeLost = true };
        Assert.Equal(ChallengeOutcome.Running, Judge(c, done));
        // The base stays destroyed while the second kill is still missing.
        Assert.Equal(ChallengeOutcome.Reached, Judge(c, done, new ChallengeFacts(200) { YourKills = 2, YourLosses = 1 }));
        Assert.Equal(ChallengeOutcome.Missed, Judge(c, done, new ChallengeFacts(600) { YourKills = 1 }));
        Assert.Equal(ChallengeOutcome.Missed, Judge(c, new ChallengeFacts(50) { YourLosses = 2 }, done with { YourKills = 2 }));
        var hold = Make(new(ChallengeGoalType.HoldBase) { Minutes = 10, YourKills = 1 });
        Assert.Equal(ChallengeOutcome.Missed, Judge(hold, new ChallengeFacts(600)));
        Assert.Equal(ChallengeOutcome.Reached, Judge(hold, new ChallengeFacts(600) { YourKills = 1 }));
    }

    [Fact]
    public void Every_goal_has_words_and_a_judge()
    {
        Assert.Equal(Enum.GetValues<ChallengeGoalType>(), ChallengeGoals.All.Select(k => k.Type));
        foreach (var kind in ChallengeGoals.All)
        {
            var c = Make(new(kind.Type) { Minutes = 3, Count = 4, YourKills = 1, YourLosses = 0 });
            Assert.EndsWith(".", ChallengeGoals.Sentence(c));
            Assert.Equal(ChallengeOutcome.Missed, Judge(c, new ChallengeFacts(9) { Over = true, Winner = 1 }));
        }
    }

    // ── the best result ─────────────────────────────────────────────────────

    [Fact]
    public void The_best_result_is_kept_and_a_worse_one_changes_nothing()
    {
        var c = Make(new(ChallengeGoalType.Win));
        var best = new Dictionary<string, ChallengeResult>();
        ChallengeResult R(bool reached, double seconds, int kills = 0, int losses = 0) => new("Test", reached, seconds, kills, losses);
        Assert.True(ChallengeBook.Keep(best, c, R(false, 100)));
        Assert.True(ChallengeBook.Keep(best, c, R(false, 200)));     // missed: longer is better
        Assert.False(ChallengeBook.Keep(best, c, R(false, 150, 9)));
        Assert.True(ChallengeBook.Keep(best, c, R(true, 900, 1, 3)));
        Assert.True(ChallengeBook.Keep(best, c, R(true, 600, 1, 3)));  // reached: faster is better
        Assert.True(ChallengeBook.Keep(best, c, R(true, 600, 1, 2)));
        Assert.True(ChallengeBook.Keep(best, c, R(true, 600, 2, 2)));
        Assert.False(ChallengeBook.Keep(best, c, R(true, 600, 2, 2)));
        Assert.False(ChallengeBook.Keep(best, c, R(true, 601, 9)));
        Assert.False(ChallengeBook.Keep(best, c, R(false, 9000, 9)));
        Assert.Equal(R(true, 600, 2, 2), Assert.Single(best).Value);
        // Another version is another challenge with its own result.
        Assert.True(ChallengeBook.Keep(best, c with { Version = 2 }, R(false, 1)));
        // Holding a base always takes the same time: losses and kills decide.
        var hold = Make(new(ChallengeGoalType.HoldBase) { Minutes = 10 });
        Assert.True(R(true, 600.2, 1, 0).Beats(R(true, 600, 5, 1), hold.Goal.Type));
        Assert.Equal("Reached - 10:00, 2 kills, 1 loss", R(true, 600.9, 2, 1).Line);
    }

    // ── the match a challenge starts ────────────────────────────────────────

    [Fact]
    public void A_challenge_sets_the_match_and_nothing_changes_without_one()
    {
        var c = ChallengeFile.Read(With("startMoney", "2.5")).Challenge!;
        var options = c.ToOptions();
        var game = options.CreateConfig().Games[0];
        Assert.Equal((7, 7, 2.5f), (game.MapGen!.Seed, game.CivSeed, game.StartingMoney));
        Assert.Equal([25, 35], game.CivIds!);
        Assert.Equal([3, 4], options.SideSizes!);
        var usual = new SkirmishOptions().CreateConfig().Games[0];
        Assert.Null(usual.MapGen);
        Assert.Equal(1f, usual.StartingMoney);
        Assert.Throws<ArgumentException>(() => (options with { HostLan = true }).CreateConfig());
        // The bots' process is told the seed only when there is one.
        Assert.DoesNotContain("start_seed", JsonSerializer.Serialize(SkirmishBotsHost.SpawnArguments([4, 5], false, null)));
        Assert.Contains("start_seed", JsonSerializer.Serialize(SkirmishBotsHost.SpawnArguments([4, 5], false, null, 7)));
        Assert.Equal(BotStartRandom.Next(7, 3, 0, 1000), BotStartRandom.Next(7, 3, 0, 1000));
    }

    /// <summary>16000 x (fStartingMoney + the race's bonus), and nothing when that is not above zero
    /// (FedSrv/fsmission.cpp:1999-2002). The bonus of Iron Coalition is -0.125 and that of Gigacorp 0.25.</summary>
    [SkippableTheory]
    [InlineData(1, "Iron Coalition", 14_000)] [InlineData(0, "Iron Coalition", 0)]
    [InlineData(2.5, "Gigacorp", 44_000)] [InlineData(9, "Bios", 144_000)]
    public void Starting_money_follows_the_native_rule(double times, string race, long money)
    {
        Require.Artwork();
        var c = ChallengeFile.Read(With("startMoney", times.ToString(CultureInfo.InvariantCulture)).Replace("Iron Coalition", race)).Challenge!;
        Assert.Contains($"side 0 race={c.You.RaceId} money={money}\n", ChallengeStart.Of(c).Text);
    }
}

/// <summary>MA-037 — the same file gives the same start, and the judge sees the real match.</summary>
public sealed class MA037ChallengeStartTests(ITestOutputHelper output)
{
    /// <summary>What a second computer has to print as well. A wanted change of a shipped challenge, of the map builder
    /// or of the core changes these; put the new ones here.</summary>
    private static readonly Dictionary<string, string> Codes = new()
    {
        ["hold-the-line.json"] = "126A-E59E-6827-269F",
        ["short-fuse.json"] = "48D3-BEA5-7994-886E",
        ["outnumbered.json"] = "2983-2A19-4390-24CD",
    };

    [SkippableTheory]
    [InlineData("hold-the-line.json")] [InlineData("short-fuse.json")] [InlineData("outnumbered.json")]
    public void The_same_file_gives_the_same_map_and_start_twice(string name)
    {
        Require.Artwork();
        var challenge = ChallengeFile.Read(ChallengeLibrary.ShippedText(name)).Challenge!;
        var (first, code) = ChallengeStart.Of(challenge);
        var (second, again) = ChallengeStart.Of(challenge);
        output.WriteLine($"{name}: start code {code}, {first.Split('\n').Length} lines");
        Assert.Equal(first, second);
        Assert.Equal(code, again);
        Assert.Contains("rock ", first);
        Assert.Equal(Codes[name], code);
    }

    [SkippableFact]
    public void Another_seed_gives_another_start()
    {
        Require.Artwork();
        var challenge = ChallengeFile.Read(ChallengeLibrary.ShippedText("hold-the-line.json")).Challenge!;
        Assert.NotEqual(Codes["hold-the-line.json"], ChallengeStart.Of(challenge with { Map = challenge.Map with { Seed = challenge.Map.Seed + 1 } }).Code);
    }

    [SkippableFact]
    public void The_judge_reads_the_real_match_and_changes_nothing()
    {
        Require.Artwork();
        var challenge = MA037ChallengeTests.Make(new(ChallengeGoalType.DestroyStation) { Station = ChallengeStation.Home });
        Mission Play(bool watched, out ChallengeStatus? status, out string end)
        {
            using var server = new Srv { SimulationRandom = new Random(7) };
            server.Boot(challenge.ToOptions().CreateConfig());
            var mission = server.Missions[0];
            var match = watched ? new ChallengeMatch(challenge, "me", "code") : null;
            if (match is not null) server.MissionDecided = (m, w) => match.Decided(server, m, w);
            mission.Stage = MissionStage.Started;
            void Tick() { server.TickWork(); match?.AfterTick(server); }
            for (int i = 0; i < 5; i++) Tick();
            Assert.NotEqual(true, match?.Status.Decided);
            var home = mission.Sectors.SelectMany(s => s.StationRuntimes).Single(s => s.SideId == 1);
            // A weapon that counts against this base's shield and armor.
            var table = mission.Core.Constants.DamageConstants;
            byte type = (byte)Enumerable.Range(0, 20).First(t => table[t][home.Type.DefenseTypeShield] > 0 && table[t][home.Type.DefenseTypeArmor] > 0);
            for (int i = 0; i < 100 && !home.Dead; i++) home.ReceiveDamage(type, 1e9f, mission.LastUpdate, default, default, null);
            Assert.True(home.Dead);
            mission.Sectors.Single(x => x.StationRuntimes.Contains(home)).RemoveStation(home);   // as the sector does with a killed base
            mission.NotifyStationVictory(home, null);
            for (int i = 0; i < 20; i++) Tick();
            status = match?.Status;
            end = string.Join('|', mission.Sides.Select(s => $"{s.Id} {s.Money} {s.Kills} {s.Deaths} {s.Active}")) + $"|{mission.Stage}|{home.Dead}";
            return mission;
        }
        Play(false, out _, out string native);
        Play(true, out var judged, out string watchedEnd);
        output.WriteLine($"{watchedEnd} {judged}");
        Assert.Equal(native, watchedEnd);
        Assert.Equal(ChallengeOutcome.Reached, judged!.Outcome);
        Assert.True(judged.Facts.EnemyHomeLost);
        Assert.False(judged.Facts.HomeLost);
    }
}
