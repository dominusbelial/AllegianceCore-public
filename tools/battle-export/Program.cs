// TR4A/TR4B — a recorded match as plain data for a trailer and for the music, with no window and no graphics.
//
//   battle-export <file.alrec> <out folder> [--from s] [--to s] [--sector id] [--rate 30]
//
// It writes battle.json (the places of the match), ships.ndjson.gz (one line per ship and life, with a pose at the
// fixed rate), shots.ndjson.gz, missiles.ndjson.gz, explosions.ndjson.gz and events.json (the battle's events, for a
// composer). Never commit any of them: a recording holds what real players did. The format is docs/BATTLE_EXPORT.md.
using System.Globalization;
using System.Text.Json;
using Allegiance.ClientCore.Replay;
using Allegiance.Update;

double Number(string name, string fallback)
{
    int at = Array.IndexOf(args, name);
    if (at < 0) return double.Parse(fallback, CultureInfo.InvariantCulture);
    if (at + 1 >= args.Length) throw new ArgumentException($"'{name}' needs a number after it.");
    return double.Parse(args[at + 1], CultureInfo.InvariantCulture);
}

if (args.Length < 2 || args[0].StartsWith("--", StringComparison.Ordinal))
{
    Console.Error.WriteLine("usage: battle-export <file.alrec> <out folder> [--from s] [--to s] [--sector id] [--rate 30]");
    return 2;
}

string source = Path.GetFullPath(args[0]);
string folder = Path.GetFullPath(args[1]);
double from = Number("--from", "0");
int rate = (int)Number("--rate", "30");
double? to = Array.IndexOf(args, "--to") >= 0 ? Number("--to", "0") : null;
short? sector = Array.IndexOf(args, "--sector") >= 0 ? (short)Number("--sector", "0") : null;

var clock = System.Diagnostics.Stopwatch.StartNew();
try
{
    var result = BattleExport.Write(new BattleExport.Options
    {
        Source = source,
        OutputFolder = folder,
        FromSeconds = from,
        ToSeconds = to,
        SectorId = sector,
        Rate = rate,
        GameVersion = UpdateState.ResolveInstalledVersion(AppContext.BaseDirectory),
    });
    Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
        $"battle-export: {result.Seconds:0.0} s of match at {result.Rate} Hz, {result.Frames} frames, " +
        $"{result.Ships} ships in {result.Lives} lives, {result.Samples} samples, longest gap {result.LongestGapSeconds:0.00} s"));
    Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
        $"  shots {result.Shots} ({result.ShotsAlreadyFlying} already flying at --from), missiles {result.Missiles}, " +
        $"explosions {result.Blasts}, message events {result.Events}"));
    foreach (string file in new[] { result.BattleJson, result.ShipsFile, result.ShotsFile, result.MissilesFile, result.BlastsFile, result.EventsFile })
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {Path.GetFileName(file)} {new FileInfo(file).Length} B"));
    Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
        $"  {result.Bytes / 1e6:0.0} MB in all, at most {result.PeakMemoryBytes / 1e6:0.0} MB of memory, in {clock.Elapsed.TotalSeconds:0.0} s"));
    // The loudest seconds: the sum of the strengths of the events that begin in each second.
    using var document = JsonDocument.Parse(File.ReadAllBytes(result.EventsFile));
    var loudness = new Dictionary<int, (double Sum, int Count)>();
    foreach (var item in document.RootElement.GetProperty("events").EnumerateArray())
    {
        int second = item.GetProperty("timeMs").GetInt32() / 1000;
        var (sum, count) = loudness.GetValueOrDefault(second);
        loudness[second] = (sum + item.GetProperty("strength").GetDouble(), count + 1);
    }
    Console.WriteLine("  the ten loudest seconds (second, strength, events):");
    foreach (var (second, entry) in loudness.OrderByDescending(kv => kv.Value.Sum).ThenBy(kv => kv.Key).Take(10))
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"    {second} s  {entry.Sum:0.00}  {entry.Count}"));
    return 0;
}
catch (MatchRecordingRefusedException refused)
{
    Console.Error.WriteLine("battle-export: " + refused.Message);
    return 1;
}
