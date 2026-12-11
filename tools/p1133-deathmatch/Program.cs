// P1133 — one real reviewable match per run: the real C# server (in-process,
// TickSim on a background thread) with real MCP bots over loopback TCP, exactly
// the P832f/P660 live pattern. It spawns through the same `spawn_scenario` tool
// call the fleet uses, polls the mission until the kill goal ends it, and writes
// the measured receipt (duration, kills, deaths, miner/constructor purchases,
// idle-bot seconds, relaunches, stuck pilots, game-over reason) as JSON.
//
//   dotnet run --project tools/p1133-deathmatch -- \
//     --map Brawl --kills 40 --bots 5 --seed 1133 --out .scratch/brawl.json
//
// --economy runs the ordinary showcase (economy) regression match instead: the
// map keeps mineable He3 and the preset is "showcase" (mixed fleet + research).
using System.Diagnostics;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.Tools.McpSpawner;
using Srv = Allegiance.Server.Server;

namespace P1133Deathmatch;

internal sealed record Options(string Map, int Kills, int Bots, int Seed, bool Economy, short Lives,
    string OutPath, double MaxMinutes, int[] CivIds)
{
    internal static Options Parse(string[] args)
    {
        string map = "Brawl";
        int kills = 40, bots = 5, seed = 1133;
        bool economy = false;
        short lives = 0x7fff;
        string outPath = Path.Combine(".scratch", "p1133-match.json");
        double maxMinutes = 45;
        int[] civ = [25, 25];
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--map": map = args[++i]; break;
                case "--kills": kills = int.Parse(args[++i]); break;
                case "--bots": bots = int.Parse(args[++i]); break;
                case "--seed": seed = int.Parse(args[++i]); break;
                case "--economy": economy = true; break;
                case "--lives": lives = short.Parse(args[++i]); break;
                case "--out": outPath = args[++i]; break;
                case "--max-minutes": maxMinutes = double.Parse(args[++i]); break;
                case "--civ": civ = args[++i].Split(',').Select(int.Parse).ToArray(); break;
                default: throw new ArgumentException($"unknown option '{args[i]}'");
            }
        }
        if (map is not ("Brawl" or "PinWheel")) throw new ArgumentException("--map must be Brawl or PinWheel");
        return new(map, kills, bots, seed, economy, lives, outPath, maxMinutes, civ);
    }
}

internal static class Program
{
    private static int Main(string[] args)
    {
        Options opt;
        try { opt = Options.Parse(args); }
        catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 2; }

        string outFull = Path.GetFullPath(opt.OutPath);
        Directory.CreateDirectory(Path.GetDirectoryName(outFull)!);
        string logPath = Path.ChangeExtension(outFull, ".log");
        using var log = TextWriter.Synchronized(new StreamWriter(logPath) { AutoFlush = true });
        var savedOut = Console.Out;
        Console.SetOut(log);   // every server/bot line goes to the receipt log
        try
        {
            using var server = new Srv();
            // The deathmatch config itself seeds no economy (initialMinersPerTeam 0);
            // the economy REGRESSION match keeps the server's ordinary initial miners
            // so its receipt shows the economy still runs.
            server.SpawnInitialMinersAtBoot = opt.Economy;
            var config = BuildConfig(opt);
            server.Boot(config);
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
                var spawnArgs = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(SpawnArguments(opt))!;
                var result = McpTools.Handle("spawn_scenario", spawnArgs, manager);
                if (result.IsError ?? false)
                {
                    Console.Error.WriteLine($"spawn_scenario failed: {JsonSerializer.Serialize(result)}");
                    File.WriteAllText(outFull, JsonSerializer.Serialize(new { error = "spawn failed", result }, new JsonSerializerOptions { WriteIndented = true }));
                    return 3;
                }
                var receipt = RunMatch(server, mission, manager, opt, gate, () => tickerError, logPath);
                File.WriteAllText(outFull, JsonSerializer.Serialize(receipt, new JsonSerializerOptions { WriteIndented = true }));
                Console.Error.WriteLine(receipt.Summary);
                return receipt.Ending == "kill-goal" && receipt.GameOverReason.Contains("won by killing enough") ? 0 : 4;
            }
            finally { stop.Cancel(); ticker.Join(5000); }
        }
        finally { Console.SetOut(savedOut); }
    }

    private static Allegiance.Server.ServerConfig BuildConfig(Options opt)
    {
        int rocks = 8;
        int mineable = opt.Economy ? 4 : 0;
        return new()
        {
            Port = 0,
            UpdatesPerSecond = 20,
            LiveSettings = new() { TimeDilation = "off", TestHarness = null, TestUnlock = null },
            Showcase = new()
            {
                // Research mode is ON so the economy engine exists and would buy
                // miners/constructors: the match proves the deathmatch mode stops it.
                TechMode = "research",
                IncomeMultiplier = 5000,
                ResearchTimeScale = 8,
                // No countdown win: the ONLY end is the kill goal.
                MatchCapSeconds = 0,
            },
            Games = [new()
            {
                Name = $"P1133 {opt.Map} {(opt.Economy ? "economy showcase" : "economy-free deathmatch")}",
                MapGen = new()
                {
                    Type = opt.Map, Seed = opt.Seed,
                    PlayerSectorAsteroids = rocks, PlayerSectorMineableAsteroids = mineable,
                    PlayerSectorSpecialAsteroids = rocks,
                    NeutralSectorAsteroids = rocks, NeutralSectorMineableAsteroids = mineable,
                    NeutralSectorSpecialAsteroids = rocks,
                },
                Teams = 2, CivIds = opt.CivIds, SideNames = ["Alpha", "Bravo"],
                MaxTeamImbalance = 0x7fff,
                Goals = new() { TeamKills = (short)opt.Kills },
                Lives = opt.Lives,
                // Native seeds no economy in this mode: no starting miner drones.
                InitialMinersPerTeam = opt.Economy ? 1 : 0,
                AllowDevelopments = true,
                StartCountdownSeconds = 5,
            }],
        };
    }

    private static string SpawnArguments(Options opt) => opt.Economy
        ? $$"""{"preset":"showcase","count_a":{{opt.Bots}},"count_b":{{opt.Bots}},"loadout_mode":"best","staging":false}"""
        : $$"""{"preset":"kills","count_a":{{opt.Bots}},"count_b":{{opt.Bots}},"loadout_mode":"best","staging":false}""";

    private sealed record Receipt(
        string Map, bool Economy, int Seed, int Bots, int TeamKillsGoal, short Lives,
        double WallSeconds, double SimSeconds, double StartedAfterSeconds,
        Dictionary<short, int> Kills, Dictionary<short, int> Deaths,
        int MinerShipIds, int ConstructorShipIds, int MaxMinersAlive, int MaxConstructorsAlive,
        double IdleBotSeconds, Dictionary<string, double> IdleSecondsByBot, List<string> StuckBots,
        double MaxIdleStreakSeconds, double DockedSeconds,
        double EnemyHomeCampSeconds, double EnemyHomeSeparation, int StandoffWithdrawals,
        int GhostRelaunchStops, int DockedExhaustions,
        int Relaunches, Dictionary<string, int> RelaunchesByBot, int PodsObserved, int PodSamples,
        Dictionary<string, string> FinalHulls, Dictionary<string, int> FinalRoles,
        Dictionary<string, double> NonFighterRoleSeconds,
        short SideWinner, string GameOverReason, string Ending, long SimPassStageFailures, string LogPath,
        string SpawnHulls)
    {
        internal string Summary =>
            $"[p1133] {Map} economy={Economy} wall={WallSeconds:F0}s sim={SimSeconds:F0}s kills=[{string.Join(",", Kills.Select(kv => $"{kv.Key}:{kv.Value}"))}] "
            + $"deaths=[{string.Join(",", Deaths.Select(kv => $"{kv.Key}:{kv.Value}"))}] miners={MinerShipIds} constructors={ConstructorShipIds} "
            + $"idleBotSec={IdleBotSeconds:F1} maxIdleStreak={MaxIdleStreakSeconds:F0}s stuck={StuckBots.Count} dockedSec={DockedSeconds:F0} "
            + $"pods={PodsObserved} relaunches={Relaunches} campSec={EnemyHomeCampSeconds:F0} withdrawals={StandoffWithdrawals} "
            + $"homeSep={EnemyHomeSeparation:F0}u ending={Ending} winner={SideWinner} reason=\"{GameOverReason}\" log={LogPath}";
    }

    private static Receipt RunMatch(Srv server, Mission mission, BotManager manager, Options opt,
        object gate, Func<Exception?> tickerError, string logPath)
    {
        var kills = new Dictionary<short, int>();
        var deaths = new Dictionary<short, int>();
        var workers = new Dictionary<string, WorkerState>();
        var minerIds = new HashSet<short>();
        var constructorIds = new HashSet<short>();
        int maxMiners = 0, maxConstructors = 0;
        var spawnHulls = new Dictionary<string, int>();
        var watch = Stopwatch.StartNew();
        double startedAt = -1, last = 0, homeSeparation = 0;
        int podsObserved = 0, podSamples = 0;
        GameOver? over = null;
        while (watch.Elapsed.TotalSeconds < opt.MaxMinutes * 60)
        {
            Ship[] ships;
            Station[] stations;
            lock (gate)
            {
                ships = mission.Sectors.SelectMany(s => s.Models).OfType<Ship>().ToArray();
                stations = mission.Sectors.SelectMany(s => s.StationRuntimes).ToArray();
                foreach (var side in mission.Sides)
                {
                    kills[side.Id] = side.Kills;
                    deaths[side.Id] = side.Deaths;
                }
            }
            var byId = ships.ToDictionary(s => s.Id);
            foreach (var ship in ships)
            {
                if (!ship.IsNpc) continue;
                if (ship.PilotType == Ship.PilotTypeMiner) minerIds.Add(ship.Id);
                else if (ship.PilotType == Ship.PilotTypeBuilder) constructorIds.Add(ship.Id);
            }
            maxMiners = Math.Max(maxMiners, ships.Count(s => s.IsNpc && !s.Dead && s.PilotType == Ship.PilotTypeMiner));
            maxConstructors = Math.Max(maxConstructors, ships.Count(s => s.IsNpc && !s.Dead && s.PilotType == Ship.PilotTypeBuilder));
            // Distance between the two sides' home stations: the "shared sector, homes
            // ~5 km apart" geometry the standoff policy is sized against.
            var homes = stations.Where(s => s.SideId >= 0).ToArray();
            if (homes.Length > 1)
                homeSeparation = homes.SelectMany(a => homes.Where(b => b.SideId != a.SideId)
                        .Select(b => (a.Center - b.Center).Length()))
                    .DefaultIfEmpty(0f).Min();

            double now = watch.Elapsed.TotalSeconds;
            double dt = Math.Max(0, now - last);
            last = now;
            if (mission.Stage == MissionStage.Started && startedAt < 0) startedAt = now;
            var bots = manager.ActiveBots();
            foreach (var bot in bots)
            {
                if (!workers.TryGetValue(bot.Name, out var row))
                    workers[bot.Name] = row = new WorkerState { FirstHull = bot.Hull, LastShip = bot.ShipId };
                row.Hull = bot.Hull;
                row.Role = bot.Role;
                if (bot.Pod) podSamples++;
                // The live view's Pod flag is the death/relaunch signal the bots
                // themselves see: false→true is the eject, true→false the fresh hull.
                if (bot.Pod && !row.WasPod) podsObserved++;
                else if (!bot.Pod && row.WasPod) row.Relaunches++;
                row.WasPod = bot.Pod;
                row.LastShip = bot.ShipId;
                if (startedAt < 0) continue;
                if (!bot.Role.Equals("fighter", StringComparison.OrdinalIgnoreCase)) row.NonFighterSeconds += dt;
                // Idle/camp are measured from the SERVER ship (truth): a hangar dock is
                // not idle, a pod is not idle, and only a flying non-moving pilot counts.
                if (!byId.TryGetValue(bot.ShipId, out var ship) || ship.Dead) continue;
                bool docked = ship.StationId is not null;
                bool pod = ship.HullType.HasCapability(DataHullTypeIGC.HabmLifepod);
                if (docked)
                {
                    row.DockedSeconds += dt;
                    row.Streak = 0;
                    row.LastMotion = now;
                    continue;
                }
                if (pod) { row.Streak = 0; row.LastMotion = now; continue; }
                if (ship.Velocity.Length() >= 1f) { row.Streak = 0; row.LastMotion = now; }
                else if (now - row.LastMotion > 5)
                {
                    row.Idle += dt;
                    row.Streak += dt;
                    row.MaxStreak = Math.Max(row.MaxStreak, row.Streak);
                }
                else row.Streak = 0;
                // Spawn-camp metric: flying (not docked/pod) inside an enemy home
                // station's 2000 u envelope with no engagement target.
                if (bot.Target is null && ship.Sector is { } ownSector && bot.Position is { Length: 3 } p)
                {
                    // Sector-local station coordinates: only a station in the SAME
                    // sector is the enemy's respawn envelope (multi-sector maps keep
                    // their stations in different sectors).
                    var mine = new Vector3((float)p[0], (float)p[1], (float)p[2]);
                    if (stations.Any(st => st.SideId >= 0 && st.SideId != bot.Side && st.ClusterId == ownSector.Id
                        && (mine - st.Center).Length() < 2000f)) row.CampSeconds += dt;
                }
            }

            over = manager.Probe.World.GameOverResult;
            var err = tickerError();
            if (err is not null) throw new InvalidOperationException($"server ticker failed: {err.Message}", err);
            if (mission.Stage == MissionStage.Over) break;
            Thread.Sleep(200);
        }
        if (mission.Stage == MissionStage.Over && over is null)
            for (int i = 0; i < 50 && over is null; i++) { Thread.Sleep(20); over = manager.Probe.World.GameOverResult; }

        foreach (var row in workers.Values)
        {
            string firstHull = row.FirstHull ?? "?";
            spawnHulls[firstHull] = spawnHulls.GetValueOrDefault(firstHull) + 1;
        }
        var stuck = workers.Where(kv => kv.Value.MaxStreak >= 30).Select(kv => kv.Key).OrderBy(n => n).ToList();
        string ending = mission.Stage == MissionStage.Over
            ? (over is null ? "over-without-client-receipt" : "kill-goal")
            : "timeout";
        var killsOrdered = kills.OrderBy(kv => kv.Key).ToDictionary(kv => kv.Key, kv => kv.Value);
        var deathsOrdered = deaths.OrderBy(kv => kv.Key).ToDictionary(kv => kv.Key, kv => kv.Value);
        var roles = workers.Values.GroupBy(w => w.Role ?? "?").OrderBy(g => g.Key).ToDictionary(g => g.Key, g => g.Count());
        return new Receipt(opt.Map, opt.Economy, opt.Seed, opt.Bots, opt.Kills, opt.Lives,
            watch.Elapsed.TotalSeconds, server.SimNow, startedAt,
            killsOrdered, deathsOrdered, minerIds.Count, constructorIds.Count, maxMiners, maxConstructors,
            workers.Values.Sum(w => w.Idle),
            workers.OrderBy(kv => kv.Key).ToDictionary(kv => kv.Key, kv => Math.Round(kv.Value.Idle, 1)),
            stuck, workers.Values.Select(w => w.MaxStreak).DefaultIfEmpty(0).Max(),
            workers.Values.Sum(w => w.DockedSeconds),
            workers.Values.Sum(w => w.CampSeconds), homeSeparation, LogWithdrawals(logPath),
            LogCount(logPath, "is a ghost", "cannot launch"), LogCount(logPath, "remains docked after 3 BUY_LOADOUT"),
            workers.Values.Sum(w => w.Relaunches),
            workers.OrderBy(kv => kv.Key).ToDictionary(kv => kv.Key, kv => kv.Value.Relaunches),
            podsObserved, podSamples,
            workers.OrderBy(kv => kv.Key).ToDictionary(kv => kv.Key, kv => kv.Value.Hull ?? "?"),
            roles,
            workers.OrderBy(kv => kv.Key).ToDictionary(kv => kv.Key, kv => Math.Round(kv.Value.NonFighterSeconds, 1)),
            over?.SideWinner ?? -1, over?.GameoverMessage ?? "", ending, server.SimPassStageFailures, logPath,
            string.Join(",", spawnHulls.Select(kv => $"{kv.Key}:{kv.Value}")));
    }

    private static int LogWithdrawals(string logPath) => LogCount(logPath, "leaving enemy home envelope");

    private static int LogCount(string logPath, params string[] needles) => File.Exists(logPath)
        ? File.ReadLines(logPath).Count(l => needles.All(n => l.Contains(n, StringComparison.Ordinal)))
        : 0;

    private sealed class WorkerState
    {
        internal short LastShip;
        internal bool WasPod;
        internal double Idle, Streak, MaxStreak, LastMotion, NonFighterSeconds, CampSeconds, DockedSeconds;
        internal int Relaunches;
        internal string? FirstHull, Hull, Role;
    }
}
