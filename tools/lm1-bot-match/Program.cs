// LM1 — one bot match on the real server (in-process, real time) with the real bots
// over loopback TCP, and what happened in it: launches, sector crossings, contacts,
// hits, kills, stations lost. Used to compare two trees on the same scenario.
//
//   dotnet run --project tools/lm1-bot-match -- --minutes 10 --out .scratch/match.json
//   ... --kills 100     the same match with a kill goal (the P926 test's kind of game)
//
// Map m2xspiderw under fog, `spawn_scenario` preset "showcase", battle sector Alderan.
using System.Diagnostics;
using System.Text.Json;
using Allegiance.Core.Sim;
using Allegiance.Tools.McpSpawner;
using Srv = Allegiance.Server.Server;

double minutes = 10; int perSide = 15, killGoal = 0, seed = 926; string outPath = ".scratch/lm1-match.json";
for (int i = 0; i + 1 < args.Length; i += 2)
    switch (args[i])
    {
        case "--minutes": minutes = double.Parse(args[i + 1]); break;
        case "--bots": perSide = int.Parse(args[i + 1]); break;
        case "--kills": killGoal = int.Parse(args[i + 1]); break;
        case "--seed": seed = int.Parse(args[i + 1]); break;
        case "--out": outPath = args[i + 1]; break;
        default: Console.Error.WriteLine($"unknown option '{args[i]}'"); return 2;
    }
outPath = Path.GetFullPath(outPath);
Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
string logPath = Path.ChangeExtension(outPath, ".log");
var log = TextWriter.Synchronized(new StreamWriter(logPath) { AutoFlush = true });
Console.SetOut(log);

using var server = new Srv { SpawnInitialMinersAtBoot = true };
server.Boot(new()
{
    Port = 0, BenchmarkSeed = seed, SideSelectAutoSeatSeconds = 30,
    LiveSettings = new() { TimeDilation = "off", TestHarness = null, TestUnlock = null },
    Showcase = new() { TechMode = "research", IncomeMultiplier = 5000, ResearchTimeScale = 16 },
    Games = [new() { Name = "LM1", Map = "m2xspiderw.igc", Teams = 2, CivIds = [25, 25], CivSeed = seed,
        SideNames = ["Alpha", "Bravo"], MaxTeamImbalance = 0x7fff, ShowMap = false, ShowHomeSector = true,
        Goals = new() { TeamKills = (short)killGoal } }],
});
var mission = server.Missions[0];
int battle = mission.Sectors.Single(s => s.Cluster.Name == "Alderan").Id;
long hits = 0, battleHits = 0; int stationsLost = 0;
var hitHook = server.Host.ProjectileHit;
server.Host.ProjectileHit = (p, pos, normal, radius, target, sector, shield) =>
{
    if (p.Launcher is Ship a && mission.Sectors.FirstOrDefault(s => s.Id == sector)?.Models.OfType<Ship>()
            .FirstOrDefault(b => b.Id == target) is { } victim && a.SideId != victim.SideId)
    { Interlocked.Increment(ref hits); if (sector == battle) Interlocked.Increment(ref battleHits); }
    hitHook?.Invoke(p, pos, normal, radius, target, sector, shield);
};
var stationHook = server.Host.StationKilled;
server.Host.StationKilled = (s, by) => { Interlocked.Increment(ref stationsLost); stationHook?.Invoke(s, by); };

var gate = new object(); using var stop = new CancellationTokenSource(); Exception? fault = null;
var ticker = new Thread(() =>
{
    // Real time, 20 steps a second; a slow computer catches up instead of slowing the match.
    var clock = Stopwatch.StartNew(); long tick = 0;
    try
    {
        while (!stop.IsCancellationRequested)
        {
            lock (gate) server.TickSim();
            double ahead = ++tick * 50 - clock.Elapsed.TotalMilliseconds;
            if (ahead > 1) Thread.Sleep((int)ahead); else Thread.Yield();
        }
    }
    catch (Exception ex) { fault = ex; }
}) { IsBackground = true };
ticker.Start();
using (var manager = new BotManager("127.0.0.1", server.BoundPort))
{
    var result = McpTools.Handle("spawn_scenario", JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
        $$"""{"preset":"showcase","count_a":{{perSide}},"count_b":{{perSide}},"target_sector":"Alderan","staging":true,"loadout_mode":"best","finale_after_minutes":0}""")!, manager);
    if (result.IsError ?? false) { Console.Error.WriteLine(JsonSerializer.Serialize(result)); return 3; }

    // A contact is two living enemy ships within 2,500 units, counted once until they part.
    var near = new HashSet<(short, short)>(); int contacts = 0; double firstContact = -1, firstBattle = -1;
    double start = -1; long bothInBattleMs = 0;
    var roles = manager.ActiveBots().GroupBy(b => b.Role).ToDictionary(g => g.Key, g => g.Count());
    while (fault is null && mission.Stage != MissionStage.Over)
    {
        double now;
        lock (gate)
        {
            now = server.SimNow;
            if (start < 0 && mission.Stage == MissionStage.Started) start = now;
            var seen = new HashSet<(short, short)>();
            foreach (var sector in mission.Sectors)
            {
                var ships = sector.Models.OfType<Ship>().Where(s => !s.Dead && s.StationId is null && s.SideId >= 0).ToArray();
                if (sector.Id == battle && ships.Select(s => s.SideId).Distinct().Count() > 1)
                { bothInBattleMs += 200; if (firstBattle < 0) firstBattle = now - start; }
                foreach (var a in ships) foreach (var b in ships)
                    if (a.Id < b.Id && a.SideId != b.SideId && (a.Position - b.Position).Length() < 2500) seen.Add((a.Id, b.Id));
            }
            foreach (var pair in seen) if (!near.Contains(pair)) { contacts++; if (firstContact < 0) firstContact = now - start; }
            near = seen;
        }
        if (start >= 0 && now - start >= minutes * 60) break;
        Thread.Sleep(200);
    }
    log.Flush();
    using var lines = new StreamReader(new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
    int launches = 0, crossings = 0, intoBattle = 0;
    while (lines.ReadLine() is { } line)
    {
        if (line.StartsWith("[undock] ship")) launches++;
        if (line.StartsWith("[warp] ship")) { crossings++; if (line.Contains("to 'Alderan'")) intoBattle++; }
    }
    string json = JsonSerializer.Serialize(new
    {
        killGoal, perSide, seed, matchSeconds = Math.Round(server.SimNow - start), stage = mission.Stage.ToString(), roles,
        launches, crossings, intoBattle, contacts, firstContactSeconds = Math.Round(firstContact), firstBattleSeconds = Math.Round(firstBattle),
        bothInBattleSeconds = bothInBattleMs / 1000, hits, battleHits, botReportedHits = manager.GetCombatSummary().ShipHits,
        kills = mission.Sides.Select(s => s.Kills).ToArray(), stationsLost, stageFailures = server.SimPassStageFailures, fault = fault?.Message,
    }, new JsonSerializerOptions { WriteIndented = true });
    File.WriteAllText(outPath, json);
    Console.Error.WriteLine(json);
}
stop.Cancel(); ticker.Join(5000);
return fault is null ? 0 : 4;
