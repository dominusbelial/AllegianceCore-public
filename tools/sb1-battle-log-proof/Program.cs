// SB1 — what the battle log costs, and one bot match seen by the server and by a player at the same time.
//
//   dotnet run -c Release --project tools/sb1-battle-log-proof -- cost [--ships 400] [--seconds 40] [--folder DIR]
//   dotnet run -c Release --project tools/sb1-battle-log-proof -- match DIR [--minutes 5] [--size Large]
//   dotnet run -c Release --project tools/sb1-battle-log-proof -- long FILE [--ships 400] [--minutes 45]
//   dotnet run -c Release --project tools/sb1-battle-log-proof -- check LOG EXPORT_DIR
//
// "match" leaves one .albl (server) and one .alrec (player) in DIR; tools/battle-export compares them with --pair.
using System.Diagnostics;
using System.Globalization;
using Allegiance.ClientCore.Replay;
using Allegiance.ClientCore.Session;
using Allegiance.Core.Model;
using Allegiance.Core.Recording;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Allegiance.SinglePlayer;
using Orientation = Allegiance.Core.Sim.Orientation;
using Srv = Allegiance.Server.Server;
using Vector3 = Allegiance.Core.Collision.Vector3;

string Option(string name, string fallback) => Array.IndexOf(args, name) is >= 0 and var i ? args[i + 1] : fallback;
double Number(string name, double fallback) => double.Parse(Option(name, fallback.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
var screen = Console.Out;
switch (args.FirstOrDefault())
{
    case "cost": Cost((int)Number("--ships", 400), Number("--seconds", 40), Option("--folder", Path.GetTempPath())); return 0;
    case "match": return await Match(Path.GetFullPath(args[1]), Number("--minutes", 5), Enum.Parse<SkirmishSize>(Option("--size", "Large")));
    case "long": Cost((int)Number("--ships", 400), Number("--minutes", 45) * 60, "", Path.GetFullPath(args[1])); return 0;
    case "check": return Check(args[1], args[2]);
    default: Console.Error.WriteLine("cost | long FILE | match DIR | check LOG EXPORT_DIR"); return 2;
}

// 400 ships of the stock core on the stock 'm2xspiderw' map, spread over its sectors, each with a new course and throttle
// every second or two, and 300 rounds a second between them. Nobody is connected, so the tick time is the simulation's.
void Cost(int shipCount, double seconds, string folder, string? keep = null)
{
    foreach (bool on in keep is null ? new[] { false, true, false, true } : [true])
    {
        Console.SetOut(TextWriter.Null);
        var random = new Random(1);
        using var server = new Srv { SpawnInitialMinersAtBoot = false, SimulationRandom = new Random(1) };
        server.Boot(new()
        {
            Port = 0, BenchmarkSeed = 1, LiveSettings = new() { TimeDilation = "off", TestHarness = null, TestUnlock = null },
            Games = [new() { Name = "cost", Map = "m2xspiderw.igc", Teams = 2, CivIds = [25, 25], SideNames = ["A", "B"] }],
        });
        var mission = server.Missions[0];
        var hulls = mission.Core.HullTypes.Values.Where(h => h.HitPoints > 0 && h.MaxEnergy > 0).OrderBy(h => h.HullId).Take(12).ToArray();
        var round = mission.Core.ProjectileTypes.Values.OrderBy(p => p.ProjectileTypeId).First(p => p.BlastPower == 0 && p.Lifespan > 0);
        var ships = new List<Ship>();
        short nextShip = 2000;
        Ship NewShip(int i)
        {
            var ship = new Ship(nextShip++, hulls[i % hulls.Length],
                new(random.Next(-3000, 3000), random.Next(-800, 800), random.Next(-3000, 3000)), Vector3.Zero, Orientation.Identity)
            { SideId = (short)(i % 2), Controls = new(0, 0, 0, 1f) };
            mission.PlaceShip(ship, mission.Sectors[i % mission.Sectors.Count]);
            return ship;
        }
        for (int i = 0; i < shipCount; i++) ships.Add(NewShip(i));
        mission.Stage = MissionStage.Started;
        string path = keep ?? Path.Combine(folder, $"sb1-cost-{Environment.ProcessId}.albl");
        BattleRecorder? log = null;
        var copy = new List<double>();
        var whole = new List<double>();
        long allocated = 0;
        int ticks = (int)(seconds * 20), warm = 200;
        for (int tick = 0; tick < ticks + warm; tick++)
        {
            for (int i = 0; i < ships.Count; i++)          // the dead are replaced, so there are always as many
                if (ships[i].Dead || ships[i].Sector is null) ships[i] = NewShip(i);
            foreach (var ship in ships)
                if (random.Next(30) == 0) ship.Controls = new(random.NextSingle() * 2 - 1, random.NextSingle() - .5f, random.NextSingle() - .5f, random.NextSingle());
            for (int n = 0; n < 15; n++)
            {
                var from = ships[random.Next(ships.Count)];
                if (from.Sector is not { } sector) continue;
                var nose = from.Orientation.GetForward();
                sector.Add(new Projectile(mission.NextObjectId(), sector, round, from.Position + nose * 20,
                    from.Velocity + nose * round.Speed, nose, server.SimNow, from));
            }
            long begin = Stopwatch.GetTimestamp();
            server.TickSim();
            double simulated = Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
            if (on && log is null)
            {
                log = new BattleRecorder(mission, map => new BattleLogWriter(() => File.Create(path), map, long.MaxValue, screen.WriteLine,
                    mission.GetShips().Count + 128), new(), () => server.SimNow);
                mission.Battle = log;
            }
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            begin = Stopwatch.GetTimestamp();
            log?.EndTick((uint)tick + 1, 1);
            double copied = Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
            bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
            if (tick < warm) continue;
            whole.Add(simulated); copy.Add(copied); allocated += bytes;
            // Leave the writer about the time a real tick leaves it, only shorter.
            if (keep is null) Thread.Sleep(10);
            else while (log!.Writer.TestWaiting > 40 && !log.Writer.Stopped) Thread.Sleep(1);
        }
        Console.SetOut(screen);
        Console.WriteLine($"log {(on ? "on " : "off")}: {ships.Count} ships ({nextShip - 2000 - ships.Count} replaced), {mission.Sectors.Count} sectors, {ticks} ticks; "
            + $"simulation {whole.Average():0.000} ms a tick (p99 {At(whole, .99):0.000})");
        if (log is null) continue;
        log.Finish(null);
        log.Writer.Wait(20_000);
        long size = new FileInfo(path).Length;
        double length = (ticks + warm) / 20d;
        Console.WriteLine($"        copy {copy.Average():0.0000} ms a tick (median {At(copy, .5):0.0000}, p99 {At(copy, .99):0.0000}, worst {copy.Max():0.000}); "
            + $"{allocated} bytes allocated in {ticks} ticks; {log.Writer.MissedTicks} missed");
        Console.WriteLine($"        file {size / length / 1024:0.0} KB a second = {size / length * 2700 / 1048576:0} MB for 45 minutes");
        if (keep is null) File.Delete(path);
    }
}

static double At(List<double> values, double share) => values.Order().ElementAt((int)(share * (values.Count - 1)));

async Task<int> Match(string folder, double minutes, SkirmishSize size)
{
    Directory.CreateDirectory(folder);
    // Never the player's own settings; the option itself is turned on the way a server owner does in Docker.
    Environment.SetEnvironmentVariable("ALLEGIANCE_PLAYER_SETTINGS", Path.Combine(folder, "player.json"));
    Environment.SetEnvironmentVariable("ALLEGIANCE_BATTLE_LOG", folder);
    using var text = TextWriter.Synchronized(new StreamWriter(Path.Combine(folder, "server.log")) { AutoFlush = true });
    Console.SetOut(text);
    var options = new SkirmishOptions
    {
        Size = size, Seed = 39, StartCountdownSeconds = 3, TechMode = "unlocked", Speed = SkirmishSpeed.Showcase, InProcessBots = true,
        EarlyBotStrikes = true, StartAsSpectator = false, Goals = new MissionGoals { GameLengthSeconds = (float)(minutes * 60) },
    };
    using var host = await SkirmishHost.StartAsync(options);
    var library = new MatchRecordingLibrary(folder);
    using var session = new ConnectionSession();
    var recorder = new MatchRecorder(new()
    {
        Library = library, LimitBytes = 4L << 30, GameVersion = "sb1-proof", Side = () => session.World.MySideId,
        Core = () => session.World.MissionCore, MapName = Path.GetFileNameWithoutExtension(host.Options.Map), Secrets = ["127.0.0.1"],
    });
    session.Recording = recorder;
    session.Connect(host.Port, "Pilot");
    session.SendLogonRequest(new()
    {
        CharacterName = "Pilot", FedsrvVer = LogonRequest.MsgVer, ZoneTicket = [], CDKey = "", MissionPassword = "", Time = 1,
        DwCookie = uint.MaxValue, CrcFileList = -1, SteamAuthTicket = new byte[16], SteamID = 72701,
    });
    session.WaitForAck(10000);
    session.SendPositionReq(0);
    long end = Environment.TickCount64 + (long)((minutes + 3) * 60_000), launch = 0;
    int turn = 0;
    bool began = false;
    while (!(began && recorder.State != MatchRecorderState.Recording) && Environment.TickCount64 < end)
    {
        began |= recorder.State == MatchRecorderState.Recording;
        lock (session.Gate)
        {
            if (session.World.MyShipId is { } me && session.World.Ships.TryGetValue(me, out var ship))
            {
                if (Environment.TickCount64 >= launch)
                {
                    session.SendPlayerReady(true, me);
                    if (ship.StationId >= 0 && session.World.Mission?.Stage == MissionStageMessage.StageStarted)
                        session.SendBuyLoadout(ship.HullId, true, ship.Loadout);
                    launch = Environment.TickCount64 + 2000;
                }
                session.CommandControls(new ControlData(.12f, .04f, 0, 1), ShipControlState.AllWeapons);
                if (turn++ % 40 == 0) session.SendPing();
            }
        }
        await Task.Delay(50);
    }
    string? recording = recorder.LastFile;
    recorder.Finish(MatchResult.Left);
    await host.StopAsync();
    Console.SetOut(screen);
    foreach (string file in Directory.GetFiles(folder).Order()) Console.WriteLine($"{Path.GetFileName(file)}  {new FileInfo(file).Length}");
    if (recording is null || Environment.TickCount64 >= end) { Console.WriteLine("the match did not end in time"); return 1; }
    var log = Directory.GetFiles(folder, "*.albl").Order().First();
    using var read = new BattleLogReader(log);
    var events = new List<BattleLogEvent>();
    foreach (var block in read.Blocks) if (block.Kind == BattleLogBlockKind.Events) read.ReadEvents(block, events);
    Console.WriteLine($"{read.EndMs / 1000:0} s, {read.Status}, {read.MissedTicks} ticks missed, {read.Length / read.EndMs * 1000 / 1024:0.0} KB a second");
    foreach (var kind in events.GroupBy(e => (e.Kind, e.Ending)).OrderBy(g => g.Key)) Console.WriteLine($"  {kind.Key.Kind,-14}{kind.Key.Ending,-14}{kind.Count(),7}");
    return 0;
}

// Counts what the log holds against what the export shows, and that every death has a sector and a place.
int Check(string file, string export)
{
    using var log = new BattleLogReader(file);
    var kinds = new SortedDictionary<string, int>();
    var events = new List<BattleLogEvent>();
    int lost = 0, nowhere = 0, noKiller = 0;
    foreach (var block in log.Blocks.Where(b => b.Kind == BattleLogBlockKind.Events))
    {
        events.Clear();
        log.ReadEvents(block, events);
        foreach (var e in events)
        {
            string name = e.Kind is BattleLogEventKind.ShipLost or BattleLogEventKind.Blast ? $"{e.Kind} {(e.Kind == BattleLogEventKind.Blast ? $"kind {e.Id}" : e.Ending)}" : e.Kind.ToString();
            kinds[name] = kinds.GetValueOrDefault(name) + 1;
            if (args.Contains("--late") && e.TimeMs > log.EndMs - 200) Console.WriteLine($"{e.TimeMs:0.0} {e.Kind} {e.Id} {e.Ending} {e.Other} {e.OtherId} sector {e.Sector} {e.Position} {e.Value}");
            if (e.Kind != BattleLogEventKind.ShipLost || e.Ending == BattleLogEnding.Removed) continue;
            lost++;
            if (e.Sector < 0) nowhere++;
            if (e.Other == BattleLogThing.None) noKiller++;
        }
    }
    Console.WriteLine($"log: {log.Status}, {log.MissedTicks} ticks missed, {log.BytesLost} bytes lost, {log.EndMs / 1000:0.0} s");
    foreach (var (name, count) in kinds) Console.WriteLine($"  {name,-28} {count}");
    Console.WriteLine($"  ships lost {lost}: {nowhere} without a sector, {noKiller} without a killer");
    using var moments = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(Path.Combine(export, "events.json")));
    foreach (var group in moments.RootElement.GetProperty("events").EnumerateArray().GroupBy(e => e.GetProperty("kind").GetString()))
        Console.WriteLine($"export: {group.Key,-20} {group.Count()}, {group.Count(e => e.GetProperty("sector").GetInt32() < 0 || !e.TryGetProperty("position", out var p) || p.ValueKind != System.Text.Json.JsonValueKind.Array)} without a place");
    return nowhere == 0 ? 0 : 1;
}
