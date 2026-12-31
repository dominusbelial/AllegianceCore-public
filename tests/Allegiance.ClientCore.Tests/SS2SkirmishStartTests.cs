using System.Reflection;
using System.Runtime.CompilerServices;
using Allegiance.ClientCore.MonoGame;
using Allegiance.SinglePlayer;
using Allegiance.SinglePlayer.Benchmark;
using Allegiance.SinglePlayer.Challenges;
using Allegiance.TestInfra;
using Allegiance.Tools.McpSpawner;

namespace Allegiance.ClientCore.Tests;

/// <summary>SS2 — how a skirmish starts: the drawn side, the race on it, the remembered row and the modes that stay as they were.</summary>
public sealed class SS2SkirmishStartTests
{
    private static SkirmishHost Host(SkirmishOptions options) => (SkirmishHost)Activator.CreateInstance(typeof(SkirmishHost),
        BindingFlags.Instance | BindingFlags.NonPublic, null, [options, "ss2"], null)!;

    [Fact]
    public void Both_sides_come_up_and_a_seed_always_gives_the_same_one()
    {
        var sides = Enumerable.Range(0, 400).Select(SkirmishOptions.SideFor).ToArray();
        Assert.InRange(sides.Count(s => s == 1), 150, 250);
        Assert.All(sides, s => Assert.InRange(s, 0, 1));
        Assert.Equal(sides, Enumerable.Range(0, 400).Select(SkirmishOptions.SideFor));
        foreach (int seed in new[] { 0, 7, 2026, int.MaxValue })
        {
            var drawn = new SkirmishOptions { Start = SkirmishStart.Scout }.OnDrawnSide(seed);
            Assert.Equal((SkirmishOptions.SideFor(seed), (int?)seed), (drawn.PlayerSide, drawn.SideSeed));
        }
        // Without a seed each match draws its own.
        Assert.Equal(2, Enumerable.Range(0, 64).Select(_ => new SkirmishOptions().OnDrawnSide().PlayerSide).Distinct().Count());
    }

    [Fact]
    public void A_full_sector_hurts_only_in_the_original_look_and_where_others_or_a_result_count()
    {
        static string Rule(SkirmishOptions options, bool original) => options.ForLook(original).CreateConfig("artwork").Sim.CrowdingPenalty;
        Assert.Equal("off", Rule(new(), original: false));
        Assert.Equal("native", Rule(new(), original: true));
        Assert.Equal("native", Rule(new() { HostLan = true }, original: false));
        Assert.Equal("native", Rule(new() { Seed = 7 }, original: false));
        Assert.Equal("native", new SkirmishOptions().CreateConfig("artwork").Sim.CrowdingPenalty);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void The_player_flies_the_chosen_race_on_either_side_with_a_free_place(int side)
    {
        var options = new SkirmishOptions { PlayerCiv = 18, EnemyCiv = 201, PlayerSide = (short)side, Commander = SkirmishCommander.You };
        var game = options.CreateConfig("artwork").Games[0];
        Assert.Equal((18, "Gigacorp"), (game.CivIds![side], game.SideNames![side]));
        Assert.Equal((201, "Rixian"), (game.CivIds[1 - side], game.SideNames[1 - side]));

        var host = Host(options);
        Assert.Equal((short)side, host.PlayerSide);
        Assert.Equal((options.TeamSize - 1, options.TeamSize), (host.DriverCounts[side], host.DriverCounts[1 - side]));
        var driver = host.ToDriverOptions("artwork", "Ada");
        Assert.Equal((short)side, driver.PlayerSide);
        var overlay = driver.Settings!.Overlay();
        Assert.Equal(("Ada", side.ToString()), (overlay["ALLEGIANCE_SKIRMISH_COMMANDER"], overlay[SkirmishBotSettings.CommanderSideEnvVar]));
    }

    [Fact]
    public void A_watcher_has_no_side_and_the_driver_reads_its_argument()
    {
        var watching = Host(new SkirmishOptions { Start = SkirmishStart.Watch }.OnDrawnSide(1));
        Assert.Null(watching.PlayerSide);
        Assert.Null(watching.ToDriverOptions("artwork", "Ada").PlayerSide);
        Assert.Equal("", watching.ToDriverOptions("artwork", "Ada").Settings!.Overlay()[SkirmishBotSettings.CommanderSideEnvVar]);
        Assert.Equal([5, 5], watching.DriverCounts);

        Assert.Equal((short)1, DriverOptions.Parse(["127.0.0.1", "6073", "--skirmish", "5/4", "--player-side", "1"]).PlayerSide);
        Assert.Null(DriverOptions.Parse(["127.0.0.1", "6073", "--skirmish", "4/5"]).PlayerSide);
        Assert.Throws<ArgumentException>(() => DriverOptions.Parse(["127.0.0.1", "6073", "--skirmish", "5/4", "--player-side", "2"]));
        Assert.Throws<ArgumentException>(() => DriverOptions.Parse(["127.0.0.1", "6073", "--player-side", "1"]));
    }

    [Fact]
    public void Human_command_follows_the_seat()
    {
        var manager = (BotManager)RuntimeHelpers.GetUninitializedObject(typeof(BotManager));
        void Set(string name, object value) => typeof(BotManager).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(manager, value);
        foreach (string name in new[] { "_researchGate", "_research", "_researchTactics", "_playerRan" })
        {
            var type = typeof(BotManager).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.FieldType;
            Set(name, Activator.CreateInstance(type)!);
        }
        Set("_humanCommanderName", "Ada");
        Assert.True(manager.HumanCommands(0) && !manager.HumanCommands(1));   // the side it always was, until told otherwise
        manager.SetHumanCommandSide(1);
        Assert.True(manager.HumanCommands(1) && !manager.HumanCommands(0));
        manager.SetHumanCommandSide(null);                                    // watching: both sides run themselves
        Assert.True(!manager.HumanCommands(0) && !manager.HumanCommands(1));
        Set("_humanCommanderName", "");
        manager.SetHumanCommandSide(0);
        Assert.False(manager.HumanCommands(0));                               // commander "AI"
    }

    // ── the row and its memory ─────────────────────────────────────────────
    [Fact]
    public void The_start_row_offers_three_ways_and_flying_is_the_default_for_every_size()
    {
        var menu = new SkirmishScreenModel();
        for (int i = 0; i < menu.Profile.Sizes.Length; i++)
        {
            Assert.Equal(SkirmishStart.Scout, menu.Options.Start);
            Assert.Contains("Start: Flying a scout", menu.Rows);
            menu.Select(2); menu.Change(1);
        }
        menu.Select(7);
        menu.Change(1); Assert.Contains("Start: In the hangar", menu.Rows);
        menu.Change(1); Assert.Contains("Start: Watching", menu.Rows);
        Assert.True(menu.Options.StartAsSpectator);
        menu.Change(1); Assert.Contains("Start: Flying a scout", menu.Rows);
        menu.Change(-1); Assert.Contains("Start: Watching", menu.Rows);
        Assert.DoesNotContain(menu.Rows, r => r.Contains("spectator", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("Start: Flying a scout", new SkirmishScreenModel(SkirmishProfile.Panel).Rows);
    }

    [Fact]
    public void An_old_profile_starts_flying_and_a_new_choice_is_remembered()
    {
        string folder = Directory.CreateTempSubdirectory("ss2-").FullName, file = Path.Combine(folder, "player.json");
        try
        {
            // The shape every earlier version wrote for a Large match nobody chose to watch.
            File.WriteAllText(file, """
                { "Pilot": "Ada", "Skirmish": { "Size": 2, "Difficulty": 2, "Commander": 0, "Speed": 1, "PlayerCiv": 18, "EnemyCiv": 5,
                  "TechMode": "research", "StartAsSpectator": true, "SpectatorDefault": true, "BotGunners": true, "Lives": 32767 } }
                """);
            var old = IntroPreferences.Load(file);
            var menu = new SkirmishScreenModel();
            menu.ApplyRemembered(old.Skirmish!);
            Assert.Equal((SkirmishSize.Large, SkirmishDifficulty.Hard, 18), (menu.Options.Size, menu.Options.Difficulty, menu.Options.PlayerCiv));
            Assert.Equal((SkirmishStart.Scout, false, false), (menu.Options.Start, menu.Options.StartAsSpectator, menu.Options.SpectatorDefault));

            foreach (var start in Enum.GetValues<SkirmishStart>())
            {
                old.Skirmish = SkirmishPrefs.From(menu.Options with { Start = start });
                old.Save(file);
                menu.ApplyRemembered(IntroPreferences.Load(file).Skirmish!);
                Assert.Equal(start, menu.Options.Start);
            }
            Assert.DoesNotContain("StartAsSpectator", File.ReadAllText(file));
            // A value from some later version is not a crash and not the viewer.
            Assert.Equal(SkirmishStart.Scout, new SkirmishPrefs(Start: (SkirmishStart)9).ToOptions().Start);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void A_benchmarks_advice_changes_the_size_and_not_the_start()
    {
        var menu = new SkirmishScreenModel();
        menu.ApplyDefaults(new BenchmarkRecommendation { BattleSize = SkirmishSize.Grand, Speed = SkirmishSpeed.Showcase, SpectatorDefault = true });
        Assert.Equal((SkirmishSize.Grand, SkirmishStart.Scout, false), (menu.Options.Size, menu.Options.Start, menu.Options.SpectatorDefault));
        menu.Select(7); menu.Change(1);
        menu.ApplyDefaults(new BenchmarkRecommendation { BattleSize = SkirmishSize.Small, SpectatorDefault = true });
        Assert.Equal(SkirmishStart.Hangar, menu.Options.Start);
    }

    // ── the modes that must not change ─────────────────────────────────────
    [Fact]
    public void Hosting_benchmarks_and_challenges_keep_side_0_and_their_own_start()
    {
        foreach (var size in Enum.GetValues<SkirmishSize>())   // code that asks for nothing
            Assert.Equal(size is SkirmishSize.Large or SkirmishSize.Epic or SkirmishSize.Grand ? SkirmishStart.Watch : SkirmishStart.Hangar,
                new SkirmishOptions { Size = size }.Start);
        var lan = new HostLanScreenModel().Options;
        Assert.Equal((SkirmishStart.Hangar, (short)0, (int?)null), (lan.Start, lan.PlayerSide, lan.SideSeed));
        Assert.Same(lan, lan.OnDrawnSide(1));
        Assert.Throws<ArgumentException>(() => (lan with { PlayerSide = 1 }).CreateConfig("artwork"));

        var bench = new BenchmarkCommand("skirmish", SkirmishSize.Small, null, 150, "x.json", false, null).Options;
        Assert.Equal((SkirmishStart.Hangar, (short)0), (bench.Start, bench.PlayerSide));

        foreach (var challenge in ChallengeLibrary.ShippedNames.Select(n => ChallengeFile.Read(ChallengeLibrary.ShippedText(n)).Challenge!))
        {
            var options = challenge.ToOptions();
            Assert.Same(options, options.OnDrawnSide(1));
            Assert.Equal((SkirmishStart.Hangar, (short)0), (options.Start, options.PlayerSide));
            Assert.Equal((short)0, Host(options).DriverPlayerSide);
        }
    }
}
