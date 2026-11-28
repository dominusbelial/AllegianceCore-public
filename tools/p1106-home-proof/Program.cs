using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.SinglePlayer;
using Srv = Allegiance.Server.Server;

// p1106-home-proof <built driver> <output directory> <pilots per side> <seconds> <match seed> [--pace-home]
string driver = Path.GetFullPath(args[0]), output = Path.GetFullPath(args[1]);
int count = int.Parse(args[2]), seconds = int.Parse(args[3]);
Directory.CreateDirectory(output);
var options = new SkirmishOptions
{
    Size = count >= 30 ? SkirmishSize.Grand : SkirmishSize.Medium,
    StartAsSpectator = true, Seed = 959, Speed = SkirmishSpeed.Showcase, PaceHomeDepartures = args.Contains("--pace-home"),
    StationKillsDecideDeadline = true, Goals = new() { GameLengthSeconds = seconds }
};
var config = options.CreateConfig();
// The authored map has no procedural seed. Skirmish Seed alone does not pin
// the server's matchup receipt when goal rotation is disabled.
config.Games[0].CivSeed = int.Parse(args[4]);
config.LiveSettings.AutoNextMatch.Enabled = false;
var budget = SkirmishBudget.ForOptions(options, Environment.ProcessorCount);
using var server = new Srv();
server.Boot(config);
var mission = server.Missions.Single();
var homes = mission.Sectors.SelectMany(s => s.StationRuntimes.Where(st => st.Type.ClassId == 0)
    .Select(st => (st.SideId, s.Id))).ToDictionary(x => x.SideId, x => x.Id);
var seen = mission.Sides.ToDictionary(s => s.Id, s => new SideSample());
mission.ObserveIncomingDamage = (ship, kind, amount) =>
{
    if (ship.SideId is not { } side || ship.Sector?.Id != homes.GetValueOrDefault(side) || !Pilot(ship)) return;
    var hits = seen[side].Damage;
    hits[kind.ToString()] = hits.GetValueOrDefault(kind.ToString()) + amount;
};
var start = new ProcessStartInfo(driver)
{
    WorkingDirectory = output, UseShellExecute = false,
    RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
};
foreach (string arg in new[] { IPAddress.Loopback.ToString(), server.BoundPort.ToString(),
    "--workers", budget.Workers.ToString(), "--parent", Environment.ProcessId.ToString(),
    "--skirmish", $"{count}/{count}" }) start.ArgumentList.Add(arg);
if (options.PaceHomeDepartures) start.ArgumentList.Add("--pace-home");
start.Environment["DOTNET_PROCESSOR_COUNT"] = budget.CoresPerWorker.ToString();
start.Environment["DOTNET_gcServer"] = "0";
start.Environment["ALLEGIANCE_BOT_COMPUTE_THREADS"] = Math.Min(2, budget.CoresPerWorker).ToString();
start.Environment["ALLEGIANCE_BOT_LOD"] = "off";
start.Environment["ALLEGIANCE_BENCHMARK_METRICS"] = "1";
start.Environment["ALLEGIANCE_GUNNERS"] = "on";
using var process = Process.Start(start)!;
using var stdout = File.Create(Path.Combine(output, "driver.jsonl"));
using var stderr = File.Create(Path.Combine(output, "driver.log"));
var drained = Task.WhenAll(process.StandardOutput.BaseStream.CopyToAsync(stdout), process.StandardError.BaseStream.CopyToAsync(stderr));
using var samples = new StreamWriter(Path.Combine(output, "samples.jsonl")) { AutoFlush = true };
var wall = Stopwatch.StartNew();
try
{
    await process.StandardInput.WriteLineAsync("start");
    double next = 0;
    while (mission.Stage != MissionStage.Over)
    {
        if (process.HasExited || wall.Elapsed.TotalSeconds > seconds * 5 + 180)
            throw new InvalidOperationException("Opening did not finish with a live driver");
        double cost = server.TickWork();
        if (mission.Stage is MissionStage.Started or MissionStage.Over)
        {
            double time = server.SimNow - mission.CountdownStart;
            bool publish = time >= next || mission.Stage == MissionStage.Over;
            foreach (var side in mission.Sides)
            {
                var sample = seen[side.Id];
                int home = 0, beyond = 0, homePods = 0;
                foreach (var sector in mission.Sectors)
                {
                    bool friendlyPilot = false, hostile = false;
                    foreach (var model in sector.Models)
                    {
                        if (model is not Ship ship || ship.Dead || ship.StationId is not null) continue;
                        if (ship.SideId != side.Id)
                        {
                            hostile |= ship.SideId >= 0 && ship.GetCurrentEye(side.Id);
                            continue;
                        }
                        if (!Pilot(ship)) continue;
                        sample.Launched.Add(ship.Id);
                        bool pod = ship.HullType.HasCapability(Allegiance.Core.DataHullTypeIGC.HabmLifepod);
                        if (sector.Id == homes[side.Id])
                        {
                            home++;
                            if (pod) homePods++;
                        }
                        else
                        {
                            sample.Crossed.Add(ship.Id);
                            if (!pod) beyond++;
                        }
                        friendlyPilot |= !pod;
                    }
                    if (friendlyPilot && hostile) sample.Contact ??= time;
                }
                if (publish) samples.WriteLine(JsonSerializer.Serialize(new { time, wall = wall.Elapsed.TotalSeconds,
                    side = side.Id, homeSector = homes[side.Id], launched = sample.Launched.Count, home, homePods,
                    past = sample.Crossed.Count, beyond, contact = sample.Contact, side.Kills, side.Deaths, side.Ejections,
                    stationKills = mission.StationKills(side.Id), damage = sample.Damage, stage = mission.Stage.ToString() }));
            }
            if (publish) next += 30;
        }
        server.TickCadence(cost);
    }
}
finally
{
    process.StandardInput.Close();
    if (!process.WaitForExit(15000)) process.Kill(entireProcessTree: true);
    await process.WaitForExitAsync();
    await drained;
}
static bool Pilot(Ship ship) => ship.PilotType >= Ship.PilotTypePlayer &&
    (ship.Name.StartsWith("mcp-w", StringComparison.Ordinal) || ship.Name.StartsWith("mcp-b", StringComparison.Ordinal));
sealed class SideSample
{
    internal readonly HashSet<short> Launched = [], Crossed = [];
    internal readonly Dictionary<string, double> Damage = [];
    internal double? Contact;
}
