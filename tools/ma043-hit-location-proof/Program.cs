// MA043 — a real local bot match with the hit log on: the C# server in-process (TickSim at 20 Hz)
// and real MCP bots over loopback TCP, the P1133 pattern. Each side flies the asked hulls; a lost
// one is replaced by a new bot, because a relaunching bot buys its own choice of hull.
//
//   dotnet run --project tools/ma043-hit-location-proof -- --out .scratch/ma043/match.jsonl
//     [--hulls 162:3,124:3,144:2,150:4] [--seconds 240] [--seed 43]
//   tools/hit-location-table.py .scratch/ma043/match.jsonl
//
//   dotnet run --project tools/ma043-hit-location-proof -- picture OUT.png 162,124,144 [LOG.jsonl ...]
//   dotnet run --project tools/ma043-hit-location-proof -- mirror
//
// --hulls is hullId:count per side, ids as in PCore001.igc.
using System.Diagnostics;
using System.Globalization;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Tools.McpSpawner;
using Srv = Allegiance.Server.Server;

if (args is ["picture", var png, var ids, .. var logs])
{
    PartsPicture.Draw(png, [.. ids.Split(',').Select(id => short.Parse(id, CultureInfo.InvariantCulture))], logs);
    return 0;
}
if (args is ["mirror"]) { PartsPicture.Mirror(); return 0; }

string outPath = Path.Combine(".scratch", "ma043", "match.jsonl");
var hulls = new List<(short Id, int Count)> { (162, 3), (124, 3), (144, 2) };
double seconds = 240;
int seed = 43;
if (args.Length % 2 != 0) { Console.Error.WriteLine("every option needs a value"); return 2; }
for (int i = 0; i < args.Length; i += 2)
{
    string value = args[i + 1];
    switch (args[i])
    {
        case "--out": outPath = value; break;
        case "--seconds": seconds = double.Parse(value, CultureInfo.InvariantCulture); break;
        case "--seed": seed = int.Parse(value, CultureInfo.InvariantCulture); break;
        case "--hulls":
            hulls = value.Split(',').Select(p => p.Split(':'))
                .Select(p => (short.Parse(p[0], CultureInfo.InvariantCulture), int.Parse(p[1], CultureInfo.InvariantCulture))).ToList();
            break;
        default: Console.Error.WriteLine($"unknown option '{args[i]}'"); return 2;
    }
}

outPath = Path.GetFullPath(outPath);
Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
File.Delete(outPath);                                           // the log appends; a proof run starts clean
var (savedOut, savedError) = (Console.Out, Console.Error);
using var runLog = TextWriter.Synchronized(new StreamWriter(Path.ChangeExtension(outPath, ".log")) { AutoFlush = true });
Console.SetOut(runLog);
Console.SetError(runLog);
int spawned = 0, failed = 0, docks = 0, stuck = 0;
var tickMs = new List<double>(8192);                            // P1171: match health, to compare two builds
double simSeconds;
Dictionary<short, (short Kills, short Deaths)> score = [];
try
{
    using var server = new Srv { SpawnInitialMinersAtBoot = false };
    server.Boot(new()
    {
        Port = 0,
        UpdatesPerSecond = 20,
        HitLocationLog = outPath,
        LiveSettings = new()
        {
            TimeDilation = "off", TestUnlock = null,
            TestHarness = new() { Enabled = true, Money = 1_000_000, IgnoreTechGate = true },
        },
        Games =
        [
            new()
            {
                Name = "MA043 hit locations",
                MapGen = new()
                {
                    Type = "Brawl", Seed = seed,
                    PlayerSectorAsteroids = 8, PlayerSectorMineableAsteroids = 0, PlayerSectorSpecialAsteroids = 0,
                    NeutralSectorAsteroids = 8, NeutralSectorMineableAsteroids = 0, NeutralSectorSpecialAsteroids = 0,
                },
                Teams = 2, CivIds = [25, 25], SideNames = ["Alpha", "Bravo"], MaxTeamImbalance = 0x7fff,
                Goals = new() { TeamKills = 10000 }, Lives = 0x7fff, InitialMinersPerTeam = 0, StartCountdownSeconds = 1,
            },
        ],
    });
    var mission = server.Missions[0];
    using var stop = new CancellationTokenSource();
    var gate = new object();
    Exception? tickError = null;
    var ticker = new Thread(() =>
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                lock (gate)
                {
                    long started = Stopwatch.GetTimestamp();
                    server.TickSim();
                    tickMs.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                }
                Thread.Sleep(50);
            }
        }
        catch (Exception e) { tickError = e; }
    }) { IsBackground = true };
    ticker.Start();
    try
    {
        using var manager = new BotManager("127.0.0.1", server.BoundPort);
        int total = 2 * hulls.Sum(h => h.Count);
        var watch = Stopwatch.StartNew();
        var docked = new Dictionary<short, bool>();
        var still = new Dictionary<short, (Allegiance.Core.Collision.Vector3 At, double Since, bool Counted)>();
        while (watch.Elapsed.TotalSeconds < seconds)
        {
            if (tickError is not null) throw new InvalidOperationException("server tick failed", tickError);
            Ship[] flying;
            lock (gate)
            {
                flying = mission.Sectors.SelectMany(s => s.Models).OfType<Ship>().Where(s => !s.Dead).ToArray();
                Watch(mission.GetShips());
            }
            foreach (short side in (short[])[0, 1])
                foreach (var (hullId, count) in hulls)
                {
                    int missing = count - flying.Count(s => s.SideId == side && s.HullType.HullId == hullId);
                    // Total bots stay bounded: the pilots who lost their ship fight on in fighters.
                    if (missing <= 0 || manager.ActiveBots().Count() >= total + 24) continue;
                    string name = mission.Core.HullTypes[hullId].Name;
                    try
                    {
                        manager.SpawnBot(hullId, name, side, Catalog.NativePreferredLoadout(hullId, name, 0).Parts, "combat");
                        spawned++;
                    }
                    catch (InvalidOperationException e) { failed++; Console.WriteLine("[ma043] spawn failed: " + e.Message); }
                }
            Thread.Sleep(500);
        }
        lock (gate) score = mission.Sides.ToDictionary(s => s.Id, s => (s.Kills, s.Deaths));

        // A dock is a flying ship that is in a station at the next look. Stuck is a ship in flight that
        // stays within 10 units for 15 seconds; each such stay counts once.
        void Watch(IEnumerable<Ship> ships)
        {
            double at = server.SimNow;
            foreach (var ship in ships)
            {
                bool inside = ship.StationId is not null;
                if (inside && docked.TryGetValue(ship.Id, out bool before) && !before) docks++;
                docked[ship.Id] = inside;
                if (inside || ship.Dead || !still.TryGetValue(ship.Id, out var rest) || (ship.Position - rest.At).Length() > 10f)
                    still[ship.Id] = (ship.Position, at, false);
                else if (!rest.Counted && at - rest.Since > 15)
                {
                    stuck++;
                    still[ship.Id] = rest with { Counted = true };
                    var station = mission.Sectors.SelectMany(s => s.StationRuntimes).MinBy(s => (s.Center - ship.Position).Length());
                    runLog.WriteLine($"[p1171] stuck t={at:F0} ship={ship.Id} side={ship.SideId} hull={ship.HullType.Name} speed={ship.Velocity.Length():F1} "
                        + $"throttle={ship.Controls.Throttle:F2} at={ship.Position} station={station?.Type.ModelName} side={station?.SideId} "
                        + $"distance/radius={(station is null ? 0 : (station.Center - ship.Position).Length() / station.Radius):F2}");
                }
            }
        }
        simSeconds = server.SimNow;
    }
    finally { stop.Cancel(); ticker.Join(5000); }
}
finally { Console.SetOut(savedOut); Console.SetError(savedError); }

Console.WriteLine($"[ma043] seed={seed} sim={simSeconds:F0}s spawned={spawned} failed={failed} "
    + $"kills={string.Join(",", score.Select(k => $"{k.Key}:{k.Value.Kills}"))} losses={string.Join(",", score.Select(k => $"{k.Key}:{k.Value.Deaths}"))} "
    + $"docks={docks} stuck={stuck} ticks={tickMs.Count} tickMs(p50/p95/mean)={Percentile(0.5):F2}/{Percentile(0.95):F2}/{tickMs.Average():F2} hits={File.ReadLines(outPath).Count()} log={Path.GetFileName(outPath)}");
return 0;

double Percentile(double p) { var sorted = tickMs.Order().ToArray(); return sorted[(int)(p * (sorted.Length - 1))]; }
