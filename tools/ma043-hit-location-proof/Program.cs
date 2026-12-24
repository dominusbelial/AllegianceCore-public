// MA043 — a real local bot match with the hit log on: the C# server in-process (TickSim at 20 Hz)
// and real MCP bots over loopback TCP, the P1133 pattern. Each side flies the asked hulls; a lost
// one is replaced by a new bot, because a relaunching bot buys its own choice of hull.
//
//   dotnet run --project tools/ma043-hit-location-proof -- --out .scratch/ma043/match.jsonl
//     [--hulls 162:3,124:3,144:2,150:4] [--seconds 240] [--seed 43] [--miners 0]
//   tools/hit-location-table.py .scratch/ma043/match.jsonl
//
//   dotnet run --project tools/ma043-hit-location-proof -- picture OUT.png 162,124,144 [LOG.jsonl ...]
//   dotnet run --project tools/ma043-hit-location-proof -- mirror
//   dotnet run --project tools/ma043-hit-location-proof -- six OUT.png 162 [--marks]     (MA044B: one hull from six sides)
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
if (args is ["six", var sheet, var sheetHull, .. var rest])
{
    PartsPicture.SixSides(sheet, short.Parse(sheetHull, CultureInfo.InvariantCulture), rest.Contains("--marks"));
    return 0;
}
if (args is ["mirror"]) { PartsPicture.Mirror(); return 0; }

string outPath = Path.Combine(".scratch", "ma043", "match.jsonl");
var hulls = new List<(short Id, int Count)> { (162, 3), (124, 3), (144, 2) };
double seconds = 240;
int seed = 43, miners = 0;                                       // HS1: miners per side, with rocks to mine
if (args.Length % 2 != 0) { Console.Error.WriteLine("every option needs a value"); return 2; }
for (int i = 0; i < args.Length; i += 2)
{
    string value = args[i + 1];
    switch (args[i])
    {
        case "--out": outPath = value; break;
        case "--seconds": seconds = double.Parse(value, CultureInfo.InvariantCulture); break;
        case "--miners": miners = int.Parse(value, CultureInfo.InvariantCulture); break;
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
int spawned = 0, failed = 0, docks = 0, launches = 0, stuck = 0, minerDocks = 0;
int enemyWall = 0, ownWall = 0, wallTested = 0, wallDrawn = 0, approaches = 0;   // HS1
double mined = 0;
var tickMs = new List<double>(8192);                            // P1171: match health, to compare two builds
double simSeconds;
Dictionary<short, (short Kills, short Deaths)> score = [];
try
{
    using var server = new Srv { SpawnInitialMinersAtBoot = miners > 0 };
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
                    PlayerSectorAsteroids = 8, PlayerSectorMineableAsteroids = miners > 0 ? 4 : 0, PlayerSectorSpecialAsteroids = 0,
                    NeutralSectorAsteroids = 8, NeutralSectorMineableAsteroids = miners > 0 ? 4 : 0, NeutralSectorSpecialAsteroids = 0,
                },
                Teams = 2, CivIds = [25, 25], SideNames = ["Alpha", "Bravo"], MaxTeamImbalance = 0x7fff,
                Goals = new() { TeamKills = 10000 }, Lives = 0x7fff, InitialMinersPerTeam = miners, StartCountdownSeconds = 1,
            },
        ],
    });
    var mission = server.Missions[0];
    using var stop = new CancellationTokenSource();
    var gate = new object();
    var ore = new Dictionary<Asteroid, float>();
    var approach = new Dictionary<short, (bool Tested, bool Drawn)>();
    // HS1: a ship thrown back by a station (a rock reports itself the same way, so the nearer surface decides).
    var host = typeof(Srv).GetField("_host", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(server)!;
    var hook = host.GetType().GetField("Collision")!;
    var broadcast = (Action<Ship, Ship?, short, Allegiance.Core.Collision.Vector3, float, float>?)hook.GetValue(host);
    Action<Ship, Ship?, short, Allegiance.Core.Collision.Vector3, float, float> watched = (one, two, cluster, impact, jiggle1, jiggle2) =>
    {
        broadcast?.Invoke(one, two, cluster, impact, jiggle1, jiggle2);
        if (two is not null || one.Sector is not { } sector) return;
        var station = sector.StationRuntimes.MinBy(s => (s.Center - one.Position).Length() / s.Radius);
        if (station is null || (station.Center - one.Position).Length() > 1.2f * station.Radius + one.HullType.Length) return;
        if (station.SideId == one.SideId) ownWall++; else enemyWall++;
    };
    hook.SetValue(host, watched);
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
                    WatchTick();
                }
                Thread.Sleep(50);
            }
        }
        catch (Exception e) { tickError = e; }
    }) { IsBackground = true };
    ticker.Start();
    // HS1, every tick: ore taken out of the rocks, and own ships on their way in to dock that are inside the wall
    // of their own station before its door takes them. The port never bounces a ship off its own station, so this
    // counts what a player sees: the wall as the server tests it, and as it is drawn.
    void WatchTick()
    {
        foreach (var sector in mission.Sectors)
        {
            foreach (var rock in sector.Mineable)
            {
                if (ore.TryGetValue(rock, out float before) && rock.OreRemaining < before) mined += before - rock.OreRemaining;
                ore[rock] = rock.OreRemaining;
            }
            foreach (var ship in sector.Models.OfType<Ship>())
            {
                if (ship.Dead || ship.StationId is not null || server.SimNow - ship.LastLaunchTime < 5) { approach.Remove(ship.Id); continue; }
                var station = sector.StationRuntimes.FirstOrDefault(s => s.SideId == ship.SideId && (s.Center - ship.Position).Length() < s.Radius + ship.HullType.Length / 2);
                if (station is null) { approach.Remove(ship.Id); continue; }
                if (approach.TryAdd(ship.Id, default)) approaches++;
                if (ship.Velocity * (station.Center - ship.Position) <= 0 || sector.StationLandingBays?.Bay(station.Type) is not { } bay
                    || station.InGarage(ship, ship.Position, bay)) continue;
                var seen = approach[ship.Id];
                if (!seen.Drawn && Inside(station.Orientation)) { wallDrawn++; seen.Drawn = true; }
#if HS1_BEFORE
                if (!seen.Tested && Inside(Orientation.Identity)) { wallTested++; seen.Tested = true; }
#else
                if (seen.Drawn && !seen.Tested) { wallTested++; seen.Tested = true; }
#endif
                approach[ship.Id] = seen;

                bool Inside(Orientation facing)
                {
                    var body = new Allegiance.Core.Collision.Collider(null, ship.Position, default, ship.Orientation,
                        sector.CollisionHulls?.Resolve(ship.HullType.ModelName), ship.HullType.Length / 2, false);
                    var wall = new Allegiance.Core.Collision.Collider(null, station.Center, default, facing,
                        sector.CollisionHulls?.Resolve(station.Type.ModelName), station.Radius, true);
                    body.SetStep(0, 1e-3f); wall.SetStep(0, 1e-3f);
                    return Allegiance.Core.Collision.NarrowPhase.TestPair(body, wall, 1e-3f).Found;
                }
            }
        }
    }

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
                bool known = docked.TryGetValue(ship.Id, out bool before);
                if (known && inside && !before) { docks++; if (ship.PilotType == Ship.PilotTypeMiner) minerDocks++; }
                if (known && !inside && before) launches++;
                docked[ship.Id] = inside;
                if (inside || ship.Dead || !still.TryGetValue(ship.Id, out var rest) || (ship.Position - rest.At).Length() > 10f)
                    still[ship.Id] = (ship.Position, at, false);
                else if (!rest.Counted && at - rest.Since > 15)
                {
                    stuck++;
                    still[ship.Id] = rest with { Counted = true };
                    var station = mission.Sectors.SelectMany(s => s.StationRuntimes).MinBy(s => (s.Center - ship.Position).Length());
                    runLog.WriteLine($"[p1171] stuck t={at:F0} ship={ship.Id} side={ship.SideId} hull={ship.HullType.Name} speed={ship.Velocity.Length():F1} "
                        + $"throttle={ship.Controls.Throttle:F2} pilot={ship.PilotType} mining={ship.IsMining} sector={ship.Sector?.Id} at={ship.Position} station={station?.Type.ModelName} side={station?.SideId} "
                        + $"distance/radius={(station is null ? 0 : (station.Center - ship.Position).Length() / station.Radius):F2} "
                        + $"rock distance/radius={(ship.Sector?.Mineable.Count > 0 ? ship.Sector.Mineable.Min(a => (new Allegiance.Core.Collision.Vector3(a.Data.Position[0], a.Data.Position[1], a.Data.Position[2]) - ship.Position).Length() / a.Radius) : 0):F2}");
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
    + $"docks={docks} (miners {minerDocks}) launches={launches} stuck={stuck} mined={mined:F0} "
    + $"station bounces own={ownWall} enemy={enemyWall}; ways in={approaches}, inside the wall before the door: as tested {wallTested}, as drawn {wallDrawn}; "
    + $"ticks={tickMs.Count} tickMs(p50/p95/mean)={Percentile(0.5):F2}/{Percentile(0.95):F2}/{tickMs.Average():F2} hits={File.ReadLines(outPath).Count()} log={Path.GetFileName(outPath)}");
return 0;

double Percentile(double p) { var sorted = tickMs.Order().ToArray(); return sorted[(int)(p * (sorted.Length - 1))]; }
