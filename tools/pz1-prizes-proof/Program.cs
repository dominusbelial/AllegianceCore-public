// PZ1 — one real skirmish, bots against bots, and what became of the prizes in it, as the server saw it: which appeared, who took them, which were
// declined, how long ships flew with empty guns, kills, and what a decision pass cost. The bots are the game's own driver with its worker programs.
//   ALLEGIANCE_BOT_PRIZES=off dotnet run --project tools/pz1-prizes-proof -- --out .scratch/before.json [--minutes 8] [--size Epic]
//   ALLEGIANCE_BOT_PRIZES=on  dotnet run --project tools/pz1-prizes-proof -- --out .scratch/after.json
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.SinglePlayer;

string Arg(string flag, string fallback) => Array.IndexOf(args, flag) is >= 0 and var i ? args[i + 1] : fallback;
double minutes = double.Parse(Arg("--minutes", "8"), CultureInfo.InvariantCulture);
string outPath = Path.GetFullPath(Arg("--out", ".scratch/pz1.json"));
Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
string logPath = Path.ChangeExtension(outPath, ".server.log");
var log = TextWriter.Synchronized(new StreamWriter(logPath) { AutoFlush = true });
Console.SetOut(log);
var size = Enum.Parse<SkirmishSize>(Arg("--size", "Epic"));
int team = SkirmishOptions.TeamSizeOf(size);
using var host = await SkirmishHost.StartAsync(new SkirmishOptions
{
    TechMode = "unlocked", PlayerCiv = 3, EnemyCiv = 18,   // bombers from the start
    Size = size, Start = SkirmishStart.Watch, BotCounts = [team, team], SideSizes = [team, team],
    StartCountdownSeconds = 15,   // no start seed: with one the match counts as a challenge and its bots get no bomb missions
}, driverPath: SkirmishHost.FindDriver());

var core = host.OnSimulation(s => s.Missions[0].Core);
string Kind(TreasureCode code, short id) => code != TreasureCode.Part ? code.ToString()
    : core.PartTypes.TryGetValue(id, out var p) || core.TryBuildExpendableLauncher(id, out p)
        ? p.Type is DataPartTypeIGC.Pack pack ? pack.PackType == 0 ? "ammo pack" : "fuel pack"
            : p.EquipmentType is EquipmentType.Magazine or EquipmentType.Dispenser or EquipmentType.ChaffLauncher ? "launcher" : p.EquipmentType == EquipmentType.Weapon ? "gun" : "other part"
        : "unknown";
void Count(Dictionary<string, int> to, string kind) => to[kind] = to.GetValueOrDefault(kind) + 1;

var seen = new Dictionary<int, string>();
var appeared = new Dictionary<string, int>();
var emptySince = new Dictionary<short, double>();
var emptyTimes = new List<double>();
double flown = 0, empty = 0, emptyNearEnemy = 0, started = -1, now = 0, last = -1;
int emptyShips = 0;
var passes = new List<double>(); var p95 = new List<double>(); var rates = new List<double>();
var sides = Array.Empty<int>();
var wall = Stopwatch.StartNew();
while (host.Failure is null && wall.Elapsed.TotalMinutes < minutes + 3)
{
    bool over = host.OnSimulation(server =>
    {
        var mission = server.Missions[0];
        now = server.SimNow;
        if (mission.Stage != MissionStage.Started) return started >= 0;
        if (started < 0) (started, last) = (now, now);
        double step = now - last; last = now;
        sides = [.. mission.Sides.Select(s => (int)s.Kills)];
        var flying = new HashSet<short>();
        foreach (var sector in mission.Sectors)
        {
            foreach (var t in sector.Models.OfType<Treasure>())
                if (t.Code != TreasureCode.Flag && seen.TryAdd(t.Id, Kind(t.Code, t.Data.TreasureId))) Count(appeared, seen[t.Id]);
            var ships = sector.Models.OfType<Ship>().Where(s => !s.Dead && s.StationId is null && s.ParentShip is null && s.SideId >= 0).ToArray();
            foreach (var ship in ships)
            {
                var guns = ship.Parts.Where(p => p.Type.Type is DataPartTypeIGC.Weapon && p.MountId < ship.HullType.Hardpoints.Length && ship.HullType.Hardpoints[p.MountId].Fixed)
                    .Select(p => (int)((DataPartTypeIGC.Weapon)p.Type.Type).CAmmoPerShot).ToArray();
                if (guns.Length == 0) continue;
                flown += step;
                if (guns.Any(g => g <= 0) || ship.Ammo >= guns.Min()) continue;
                flying.Add(ship.Id);
                empty += step;
                if (ships.Any(e => e.SideId != ship.SideId && (e.Position - ship.Position).Length() < 2500)) emptyNearEnemy += step;
                if (emptySince.TryAdd(ship.Id, now)) emptyShips++;
            }
        }
        foreach (var (id, since) in emptySince.ToArray()) if (!flying.Contains(id)) { emptyTimes.Add(now - since); emptySince.Remove(id); }
        return now - started >= minutes * 60;
    });
    if (host.Stats is { ValueKind: JsonValueKind.Object } stats && stats.TryGetProperty("decisionPassMs", out var pass) && started >= 0 && now - started > 60)
    {
        passes.Add(pass.GetProperty("mean").GetDouble()); p95.Add(pass.GetProperty("p95").GetDouble());
        if (stats.TryGetProperty("decisionRateHz", out var rate) && rate.ValueKind == JsonValueKind.Number) rates.Add(rate.GetDouble());
    }
    if (over) break;
    await Task.Delay(250);
}
foreach (var since in emptySince.Values) emptyTimes.Add(now - since);
log.Flush();

var taken = new Dictionary<string, int>(); var declined = new Dictionary<string, int>(); var where = new Dictionary<string, int>();
int offers = 0, answers = 0, refused = 0, hacks = 0;
using (var reader = new StreamReader(new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)))
    while (reader.ReadLine() is { } line)
    {
        if (line.StartsWith("[traphack]")) hacks++;
        if (line.Contains("picked cash treasure")) Count(taken, "Cash");
        else if (line.Contains("picked powerup treasure")) Count(taken, "Powerup");
        else if (line.StartsWith("[treasure]") && line.Contains("ACQUIRE_TREASURE(162)") && Regex.IsMatch(line, @"\bpart\b", RegexOptions.IgnoreCase)) offers++;
        else if (line.StartsWith("[treasureack]") && Regex.Match(line, @"(merged|mounted fresh|declined) part (\d+).*?(?:mount (-?\d+))?") is { Success: true } m)
        {
            answers++;
            string kind = Kind(TreasureCode.Part, short.Parse(m.Groups[2].Value));
            Count(m.Groups[1].Value == "declined" ? declined : taken, kind);
            if (m.Groups[1].Value != "declined") Count(where, Regex.Match(line, @"mount (-?\d+)") is { Success: true } at && int.Parse(at.Groups[1].Value) is < 0 or >= 128 ? "cargo" : "mount");
        }
        else if (line.StartsWith("[treasureack]") && (line.Contains("cannot mount") || line.Contains("REFUSED"))) refused++;
    }
// A declined part comes back as a new treasure: it did not appear twice.
foreach (var (kind, n) in declined) appeared[kind] = Math.Max(0, appeared.GetValueOrDefault(kind) - n);
// The bots' own words, from all their programs: for how long two pilots of one side flew for the same prize at once.
var flights = new List<(string Prize, string Ship, double From, double To)>();
var open = new Dictionary<string, (string Prize, double From)>();
var ends = new Dictionary<string, int>();
foreach (string file in Directory.GetFiles(host.DirectoryPath, "err.worker-*.log"))
{
    using var words = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
    while (words.ReadLine() is { } line)
    {
        if (Regex.Match(line, @"^\[prize\] (\S+) side=(\d+) ship=(\d+) (goes for )?.*?treasure=(-?\d+) ?(.*)") is not { Success: true } m) continue;
        double at = TimeSpan.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture).TotalSeconds;
        string ship = m.Groups[3].Value;
        if (m.Groups[4].Success) open[ship] = (m.Groups[2].Value + "/" + m.Groups[5].Value, at);
        else if (open.Remove(ship, out var begun)) { flights.Add((begun.Prize, ship, begun.From, at)); Count(ends, m.Groups[6].Value); }
    }
}
var both = (from a in flights from b in flights where a.Prize == b.Prize && string.CompareOrdinal(a.Ship, b.Ship) < 0
            let time = Math.Min(a.To, b.To) - Math.Max(a.From, b.From) where time > 0 select Math.Round(time, 2)).OrderDescending().ToArray();
double Middle(List<double> v) => v.Count == 0 ? 0 : Math.Round(v.Order().ElementAt(v.Count / 2), 2);
string json = JsonSerializer.Serialize(new
{
    prizes = Environment.GetEnvironmentVariable("ALLEGIANCE_BOT_PRIZES") ?? "(as the skirmish says)", size = size.ToString(), matchSeconds = Math.Round(now - started), failure = host.Failure,
    appeared, taken, declined, takenInto = where, offers, answers, silentlyLost = offers - answers - refused, refused, hacks,
    shipHoursFlown = Math.Round(flown / 3600, 2), emptyShips, emptySeconds = Math.Round(empty), emptyShare = Math.Round(empty / Math.Max(1, flown), 4), emptySecondsNearEnemy = Math.Round(emptyNearEnemy),
    emptyMiddleSeconds = Middle(emptyTimes), emptyLongestSeconds = Math.Round(emptyTimes.DefaultIfEmpty().Max()), kills = sides, approaches = flights.Count, approachesEnded = ends, twoForOnePrizeSeconds = both,
    decisionPassMsMean = Middle(passes), decisionPassMsP95 = Middle(p95), decisionRateHz = Middle(rates),
}, new JsonSerializerOptions { WriteIndented = true });
File.WriteAllText(outPath, json);
foreach (string file in Directory.GetFiles(host.DirectoryPath, "*.log")) 
{
    using var from = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);   // the driver still writes to it
    using var to = File.Create(Path.ChangeExtension(outPath, "." + Path.GetFileName(file)));
    from.CopyTo(to);
}
Console.Error.WriteLine(json);
return host.Failure is null ? 0 : 1;
