using System.Diagnostics;
using System.Text.Json;
using Allegiance.Core.Sim;
using Allegiance.TestInfra;
using Allegiance.Tools.McpSpawner;
using Xunit.Abstractions;
using Srv = Allegiance.Server.Server;

namespace Allegiance.ClientCore.Tests;

/// <summary>
/// P1133 — wiring proof on a real server: the <c>kills</c> preset spawns on a
/// Brawl deathmatch with NO mineable He3 (P832f's economy deathmatch keeps 4
/// mineable rocks per sector and keeps today's miners/research — that test is
/// deliberately left alone). Here every pilot must be a fighter, no
/// miner/constructor drone may be bought, and the kill goal must end the match.
/// </summary>
[Collection("LiveNetwork")]
[Trait("Tier", "Live")]
public sealed class P1133DeathmatchLiveTests(ITestOutputHelper output)
{
    [SkippableFact]
    public void Brawl_economy_free_deathmatch_ends_by_the_kill_goal_with_no_economy_purchases()
    {
        Require.Artwork();
        string logPath = Path.Combine(Path.GetTempPath(), $"p1133-{Guid.NewGuid():N}.log");
        using var log = TextWriter.Synchronized(new StreamWriter(logPath) { AutoFlush = true });
        var saved = Console.Out; Console.SetOut(log);
        try
        {
            using var server = new Srv();
            server.SpawnInitialMinersAtBoot = false;
            server.Boot(new Allegiance.Server.ServerConfig
            {
                Port = 0,
                UpdatesPerSecond = 20,
                LiveSettings = new() { TimeDilation = "off", TestHarness = null, TestUnlock = null },
                Showcase = new() { TechMode = "research", IncomeMultiplier = 5000, ResearchTimeScale = 8, MatchCapSeconds = 0 },
                Games = [new()
                {
                    Name = "P1133 Brawl deathmatch",
                    MapGen = new() { Type = "Brawl", Seed = 1133,
                        PlayerSectorAsteroids = 8, PlayerSectorMineableAsteroids = 0, PlayerSectorSpecialAsteroids = 8,
                        NeutralSectorAsteroids = 8, NeutralSectorMineableAsteroids = 0, NeutralSectorSpecialAsteroids = 8 },
                    Teams = 2, CivIds = [25, 25], SideNames = ["Alpha", "Bravo"],
                    MaxTeamImbalance = 0x7fff,
                    Goals = new() { TeamKills = 3 },
                    InitialMinersPerTeam = 0,
                    StartCountdownSeconds = 5,
                }],
            });
            var mission = server.Missions[0];
            using var stop = new CancellationTokenSource();
            var gate = new object();
            Exception? tickerError = null;
            var ticker = new Thread(() =>
            {
                try { while (!stop.IsCancellationRequested) { lock (gate) server.TickSim(); Thread.Sleep(50); } }
                catch (Exception ex) { tickerError = ex; }
            }) { IsBackground = true };
            ticker.Start();
            try
            {
                using var manager = new BotManager("127.0.0.1", server.BoundPort);
                var args = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
                    """{"preset":"kills","count_a":5,"count_b":5,"loadout_mode":"best","staging":false}""")!;
                var result = McpTools.Handle("spawn_scenario", args, manager);
                Assert.False(result.IsError ?? false, JsonSerializer.Serialize(result));

                var miners = new HashSet<short>();
                var builders = new HashSet<short>();
                var roles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var watch = Stopwatch.StartNew();
                while (watch.Elapsed.TotalSeconds < 300 && mission.Stage != MissionStage.Over)
                {
                    lock (gate)
                        foreach (var ship in mission.Sectors.SelectMany(s => s.Models).OfType<Ship>())
                        {
                            if (!ship.IsNpc) continue;
                            if (ship.PilotType == Ship.PilotTypeMiner) miners.Add(ship.Id);
                            if (ship.PilotType == Ship.PilotTypeBuilder) builders.Add(ship.Id);
                        }
                    Assert.Null(tickerError);
                    Thread.Sleep(100);
                }
                // Final role snapshot: every pilot after the mode has had time to
                // correct its seat (the observation is per-bot, 1 Hz).
                foreach (var bot in manager.ActiveBots()) roles.Add(bot.Role);
                var receipt = Stopwatch.StartNew();
                while (manager.Probe.World.GameOverResult is null && receipt.Elapsed.TotalSeconds < 10) Thread.Sleep(20);
                var over = manager.Probe.World.GameOverResult;
                output.WriteLine(JsonSerializer.Serialize(new
                {
                    wallSeconds = watch.Elapsed.TotalSeconds, miners = miners.Count, builders = builders.Count,
                    roles = roles.ToArray(), winner = over?.SideWinner, reason = over?.GameoverMessage, logPath,
                }));
                Assert.Equal(MissionStage.Over, mission.Stage);
                Assert.NotNull(over);
                var winner = mission.Sides.Single(s => s.Id == over.SideWinner);
                Assert.Equal(3, winner.Kills);
                Assert.StartsWith($"{winner.Name} won by killing enough of their opponents", over.GameoverMessage);
                Assert.Empty(miners);
                Assert.Empty(builders);
                Assert.Equal(new[] { "Fighter" }, roles.ToArray());
                Assert.Equal(0, server.SimPassStageFailures);
                log.Flush();
                Assert.Contains("[deathmatch] economy-free mode detected", File.ReadAllText(logPath));
            }
            finally { stop.Cancel(); Assert.True(ticker.Join(5000)); }
        }
        finally { Console.SetOut(saved); }
    }
}
