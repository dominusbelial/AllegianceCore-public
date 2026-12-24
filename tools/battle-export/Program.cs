// TR4A/TR4B/SB1 — a recorded match as plain data for a trailer and for the music, with no window and no graphics.
//
//   battle-export <file.alrec | file.albl> <out folder> [--from s] [--to s] [--sector id] [--rate 30]
//   battle-export --pair <server's file.albl> <player's file.alrec>
//
// An .alrec is a player's recording (what one player saw), an .albl a server's battle log (the whole battle,
// docs/BATTLE_LOG.md). --pair prints where a moment of the one lies in the other, and how well they agree.
//
// It writes battle.json (the places of the match), ships.ndjson.gz (one line per ship and life, with a pose at the
// fixed rate), shots.ndjson.gz, missiles.ndjson.gz, explosions.ndjson.gz and events.json (the battle's events, for a
// composer). Never commit any of them: a recording holds what real players did. The format is docs/BATTLE_EXPORT.md.
using System.Globalization;
using System.Text.Json;
using Allegiance.ClientCore.Replay;
using Allegiance.Core.Recording;
using Allegiance.Update;

double Number(string name, string fallback)
{
    int at = Array.IndexOf(args, name);
    if (at < 0) return double.Parse(fallback, CultureInfo.InvariantCulture);
    if (at + 1 >= args.Length) throw new ArgumentException($"'{name}' needs a number after it.");
    return double.Parse(args[at + 1], CultureInfo.InvariantCulture);
}

if (args.Length == 3 && args[0] == "--pair") return Pair(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]));
if (args.Length < 2 || args[0].StartsWith("--", StringComparison.Ordinal))
{
    Console.Error.WriteLine("usage: battle-export <file.alrec | file.albl> <out folder> [--from s] [--to s] [--sector id] [--rate 30]");
    Console.Error.WriteLine("       battle-export --pair <file.albl> <file.alrec>");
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
catch (Exception problem) when (problem is InvalidDataException or IOException)
{
    Console.Error.WriteLine("battle-export: " + problem.Message);
    return 1;
}

static int Pair(string log, string recording)
{
    if (!BattleLogReader.IsBattleLog(log)) (log, recording) = (recording, log);
    try
    {
        var pair = BattlePair.Compare(log, recording, UpdateState.ResolveInstalledVersion(AppContext.BaseDirectory));
        void Line(FormattableString text) => Console.WriteLine(text.ToString(CultureInfo.InvariantCulture));
        Line($"battle-export --pair: {pair.Updates} ship updates of the recording found in the battle log");
        Line($"  time in the battle log = time in the recording {(pair.OffsetMs < 0 ? "-" : "+")} {Math.Abs(pair.OffsetMs) / 1000:0.000} s");
        Line($"  that is the middle of the match; nine of ten updates lie within {pair.LowMs:+0;-0;0} and {pair.HighMs:+0;-0;0} ms of the table below, read straight between its lines");
        Line($"  the picture on the player's screen shows the battle log {pair.DrawnDelayMs:0} ms behind that (best fit)");
        Line($"  time in the recording, what to add to it (it changes where the match clock and the real clock ran apart):");
        foreach (var piece in pair.Pieces)
            Line($"    {piece.RecordingSeconds,7:0.0} s  {piece.OffsetMs / 1000,9:+0.000;-0.000} s  {piece.Updates} updates");
        void Agree(string what, BattlePair.Distances d) =>
            Line($"  {what}: typical {d.Median:0.00}, 95 % {d.P95:0.00}, 99 % {d.P99:0.00}, worst {d.Worst:0.0} units ({d.Count} places)");
        Agree("place in the update against the log, same tick", pair.AtTick);
        Agree("place on the screen against the log, same moment", pair.Drawn);
        Agree("  the same, ships in steady flight", pair.DrawnSteady);
        if (pair.AtTick.Median > 50) { Console.Error.WriteLine("battle-export: the ships do not agree. Are these two files of the same match?"); return 1; }
        return 0;
    }
    catch (Exception problem) when (problem is MatchRecordingRefusedException or InvalidDataException or IOException)
    {
        Console.Error.WriteLine("battle-export: " + problem.Message);
        return 1;
    }
}
