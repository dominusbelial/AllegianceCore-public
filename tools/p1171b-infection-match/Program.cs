using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Server;
using Allegiance.Tools.McpSpawner;

// P1171b — one unattended match on loopback: this process is the server, the bot driver is a child process, so an older
// driver can be measured too. In a zombie match the scripted humans are ordinary bot pilots flown from here that log in
// WITHOUT the bot secret: to the server and to the hive they are people. They dock when half infected.
//
//   dotnet <this>.dll --driver <allegiance-mcp.dll> --out DIR [--humans 1] [--infection on|off] [--seed N] [--minutes 10]
//                     [--infecting 1010] [--accuracy X --reaction S] [--normal]
//
// --normal is a stock five-a-side without zombie rules. Zombie matches need the crystal core: point
// ALLEGIANCE_ARTWORK_PATH at the overlay of tools/build-crystal-core.sh.
var given = new Dictionary<string, string>();
for (int i = 0; i < args.Length; i++) given[args[i]] = args[i] == "--normal" ? "" : args[++i];
string Option(string name, string fallback) => given.GetValueOrDefault(name, fallback);
bool normal = given.ContainsKey("--normal");
int humans = normal ? 0 : int.Parse(Option("--humans", "1")), seed = int.Parse(Option("--seed", "1171"));
double seconds = double.Parse(Option("--minutes", "10"), CultureInfo.InvariantCulture) * 60;
string driverDll = Path.GetFullPath(given["--driver"]), dir = Directory.CreateDirectory(given["--out"]).FullName;
string infection = Option("--infection", "on") == "on" ? "1" : "0", core = normal ? "PCore001.igc" : "PCrys001.igc";
short[] infecting = [.. Option("--infecting", "1010").Split(',').Select(short.Parse)];
const string secret = "p1171b-loopback-only-secret";

var clock = Stopwatch.StartNew();
using var file = new StreamWriter(Path.Combine(dir, "match.log")) { AutoFlush = true };
var lines = new List<(double At, string Text)>();
void Log(string? line)
{
    if (line is null) return;
    lock (lines) { lines.Add((clock.Elapsed.TotalSeconds, line)); file.WriteLine(FormattableString.Invariant($"{clock.Elapsed.TotalSeconds,7:F1} {line}")); }
}
var console = Console.Out;
Console.SetOut(new LineWriter(Log));
Environment.SetEnvironmentVariable("ALLEGIANCE_BOT_STATIC_CORE", core);

using var server = new Server();
server.SpawnInitialMinersAtBoot = true;
var game = new GameConfig
{
    Name = "P1171b", Teams = 2, CivIds = normal ? [35, 25] : [35, 150], SideNames = ["Humans", "Hive"], AutoStart = true, StartCountdownSeconds = 5,
    MapGen = new() { Type = "SingleRing", Seed = seed }, MaxPlayersPerTeam = 32, MaxTeamImbalance = 0x7fff, AllowDevelopments = true, InitialMinersPerTeam = 1,
};
if (!normal)
{
    game.HumansVsAi = new() { HumanSide = 0, AiSide = 1 };
    game.ZombieMode = new() { Enabled = true, InfectingPartIds = infecting };
}
server.Boot(new()
{
    Port = 0, StaticCore = core, UpdatesPerSecond = 20, BotAuthenticationSecret = normal ? "" : secret, Games = [game],
    LiveSettings = new() { TimeDilation = "off" },
    Showcase = new() { TechMode = "research", IncomeMultiplier = 5000, ResearchTimeScale = 8 },
});
var gate = new object();
bool running = true;
double worstTick = 0;
var ticker = new Thread(() =>
{
    var last = clock.Elapsed;
    while (running)
    {
        lock (gate) server.TickSim();
        worstTick = Math.Max(worstTick, (clock.Elapsed - last).TotalSeconds);
        last = clock.Elapsed;
        Thread.Sleep(50);
    }
}) { IsBackground = true };
ticker.Start();

var start = new ProcessStartInfo(Environment.ProcessPath!) { RedirectStandardError = true, RedirectStandardOutput = true };
if (Path.GetFileNameWithoutExtension(start.FileName) != "dotnet") start.FileName = "dotnet";
foreach (string a in new[] { driverDll, "127.0.0.1", server.BoundPort.ToString() }.Concat(normal ? ["--backfill-seats", "5"] : ["--humans-vs-ai", "0:1"])) start.ArgumentList.Add(a);
start.Environment["ALLEGIANCE_BOT_INFECTION"] = infection;
start.Environment["ALLEGIANCE_BOT_INFECTING_PARTS"] = string.Join(',', infecting);
start.Environment["ALLEGIANCE_MCP_VERBOSE"] = "0";
if (!normal) start.Environment["ALLEGIANCE_BOT_SECRET"] = secret;
if (given.TryGetValue("--accuracy", out var accuracy)) start.Environment["ALLEGIANCE_BOT_ACCURACY"] = accuracy;
if (given.TryGetValue("--reaction", out var reaction)) start.Environment["ALLEGIANCE_BOT_REACTION"] = reaction;
using var driver = Process.Start(start)!;
driver.OutputDataReceived += (_, e) => Log(e.Data);
driver.ErrorDataReceived += (_, e) => Log(e.Data);
driver.BeginOutputReadLine();
driver.BeginErrorReadLine();

BotManager? people = null;
var kills = new Dictionary<short, int>();
var streaks = new Dictionary<short, (double Since, double Longest)>();
var infectionOf = typeof(Server).GetMethod("InfectionOf", BindingFlags.Instance | BindingFlags.NonPublic)!;
double startedAt = -1;
string ending = "time";
try
{
    if (humans > 0)
    {
        // The commander of the human side is the driver's, so that it runs the economy as in a real game.
        while (clock.Elapsed.TotalSeconds < 60) { lock (lines) if (lines.Any(l => l.Text.StartsWith("[humans-vs-ai]") && !l.Text.EndsWith("filler 0") && !l.Text.Contains("filler 0 "))) break; Thread.Sleep(100); }
        people = new BotManager("127.0.0.1", server.BoundPort, new WorkerPartition(1, 2));   // the second worker has no research commanders
        people.ConfigureMeetingEngagement(true);
        var hull = Showcase.RepresentativeHullOfRole(Catalog.RepresentativeCore(), Showcase.HullRole.Fighter)!.Value;
        // Left alone, so few pilots wait at home for ever. People go out: these hold the first sector without a base.
        short middle;
        lock (gate) middle = server.Missions[0].Sectors.Where(s => !s.StationRuntimes.Any()).Min(s => s.Id);
        people.ConfigureScenarioTarget(middle);
        for (int i = 0; i < humans; i++)
            people.SpawnBot(hull.HullId, hull.Name, 0, Catalog.NativePreferredLoadout(hull.HullId, hull.Name, 0).Parts, "combat", middle, role: "Fighter");
        Log($"[match] {humans} scripted humans seated, bound for sector {middle}");
    }
    double nextAway = 0, nextTruth = 0;
    while (startedAt < 0 ? clock.Elapsed.TotalSeconds < 120 : clock.Elapsed.TotalSeconds - startedAt < seconds)
    {
        Thread.Sleep(100);
        double now = clock.Elapsed.TotalSeconds;
        if (driver.HasExited) { ending = "driver exited"; break; }
        // The probe that scripts the humans is no player: away, as somebody at the lobby screen is.
        if (people?.Probe is { World.MyShipId: { } probe } session && now >= nextAway) { nextAway = now + 2; session.SendPlayerReady(false, probe); }
        lock (gate)
        {
            var mission = server.Missions[0];
            if (startedAt < 0) { if (mission.Stage == MissionStage.Started) { startedAt = now; Log("[match] started"); } continue; }
            if (mission.Stage != MissionStage.Started) { ending = "match over"; break; }
            foreach (var side in mission.Sides) kills[side.Id] = side.Kills;
            foreach (var ship in mission.Sectors.SelectMany(s => s.Models).OfType<Ship>())
            {
                if (ship.IsNpc) continue;
                bool still = ship.StationId is null && !ship.Dead && ship.Velocity.Length() < 1;
                var (since, longest) = streaks.GetValueOrDefault(ship.Id, (now, 0));
                streaks[ship.Id] = still ? (since, Math.Max(longest, now - since)) : (now, longest);
            }
            if (normal || now < nextTruth) continue;
            nextTruth = now + .5;
            foreach (var ship in mission.Sectors.SelectMany(s => s.Models).OfType<Ship>())
            {
                var level = infectionOf.Invoke(server, [ship])!;
                double value = (double)level.GetType().GetProperty("Level")!.GetValue(level)!;
                if (value > 0) Log(FormattableString.Invariant($"[truth] ship {ship.Id} side {ship.SideId} {value:P0}"));
            }
        }
    }
}
finally
{
    people?.Dispose();
    if (!driver.HasExited) driver.Kill();
    driver.WaitForExit();
    running = false;
    ticker.Join();
    Console.SetOut(console);
}

(double At, string Text)[] all;
lock (lines) all = [.. lines.Where(l => startedAt >= 0 && l.At >= startedAt)];
int Count(string pattern) => all.Count(l => Regex.IsMatch(l.Text, pattern));
double[] full = [.. all.Select(l => Regex.Match(l.Text, @"infection meter full ([\d.]+)s")).Where(m => m.Success)
    .Select(m => double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).Order()];
// How each infection ended. A full meter is also logged as cleared when the ship explodes, and a hive ship's meter is a cure.
int faded = 0, docked = 0, died = 0, otherEnd = 0;
var sideOf = new Dictionary<string, string>();
var filledAt = new Dictionary<string, double>();
foreach (var (at, text) in all)
{
    if (Regex.Match(text, @"^\[truth\] ship (\d+) side (\d+)") is { Success: true } level) sideOf[level.Groups[1].Value] = level.Groups[2].Value;
    if (Regex.Match(text, @"^\[infection\] ship (\d+) side \d: \w+ meter full") is { Success: true } filled) filledAt[filled.Groups[1].Value] = at;
    if (Regex.Match(text, @"^\[infection\] ship (\d+): meter cleared .*\((\w+)\)") is not { Success: true } end) continue;
    string id = end.Groups[1].Value;
    if (sideOf.GetValueOrDefault(id) == "1" || filledAt.TryGetValue(id, out double when) && at - when < .3) continue;
    _ = end.Groups[2].Value switch { "docked" => docked++, "faded" => faded++, "death" => died++, _ => otherEnd++ };
}
// The driver's own bots only: the scripted humans (mcp-w2-…) play the same way in every match, converted or not.
var result = new
{
    humans, infection = normal ? "no zombie game" : infection == "1" ? "on" : "off", seed, minutes = Math.Round((clock.Elapsed.TotalSeconds - startedAt) / 60, 1), ending,
    begun = full.Length + docked + faded + died + otherEnd, filled = full.Length, curedByDocking = docked,
    faded, diedBeforeFull = died,
    converted = Count(@"^\[infection\].*: converted,"), medianSecondsToFull = full.Length == 0 ? (double?)null : full[full.Length / 2], secondsToFull = full,
    humanSideKills = kills.GetValueOrDefault((short)0), hiveKills = kills.GetValueOrDefault((short)1),
    brokeOff = Count(@"infection-bot\] side \d (?!mcp-w2-).*broke off"), botsCured = Count(@"infection-bot\] side \d (?!mcp-w2-).*cured by docking"), diedOnTheWay = Count(@"infection-bot\] side \d (?!mcp-w2-).*died on the way"),
    chases = Count(@"infection-bot\] side \d (?!mcp-w2-).*chase begun"), chasesFilled = Count(@"infection-bot\] side \d (?!mcp-w2-).*\) filled"), chasesGivenUp = Count(@"infection-bot\] side \d (?!mcp-w2-).*given up"),
    stoppedOver30Seconds = streaks.Values.Count(s => s.Longest >= 30), longestStop = Math.Round(streaks.Values.Select(s => s.Longest).DefaultIfEmpty().Max(), 1),
    worstServerTickSeconds = Math.Round(worstTick, 2),
};
string json = JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
File.WriteAllText(Path.Combine(dir, "result.json"), json);
Console.WriteLine(json);
return ending is "time" or "match over" ? 0 : 1;

internal sealed class LineWriter(Action<string> line) : TextWriter
{
    private readonly System.Text.StringBuilder _part = new();
    public override System.Text.Encoding Encoding => System.Text.Encoding.UTF8;
    public override void Write(char value)
    {
        lock (_part)
        {
            if (value != '\n') { if (value != '\r') _part.Append(value); return; }
            line(_part.ToString());
            _part.Clear();
        }
    }
    public override void WriteLine(string? value) { foreach (string text in (value ?? "").Split('\n')) line(text); }
}
