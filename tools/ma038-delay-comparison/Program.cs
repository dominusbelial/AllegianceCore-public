// MA038 — does the smoother timeline (visuals.remoteTimeline) help under delay and loss?
//
//   ma038-delay-comparison compare [--out <dir>] [--flights 12] [--ships 6] [--seconds 40] [--jitter 20] [--threads 6]
//        Every setting, flag off and on, over the same flights: runs.csv, summary.csv and one short table.
//        "arrival" is the default before SC1 and "nativeClock" the default with an exact clock.
//        --uneven compares lines that are slower one way than the other.
//   ma038-delay-comparison cadence              how often the server sends each ship, by the number of ships
//   ma038-delay-comparison clips <dir> ...      the blind clips for the pilots, see Clips.cs
//
// The network is emulated inside this process. Nothing on the machine is changed. Run it from the repository root.
using System.Diagnostics;
using System.Globalization;
using MA038DelayComparison;

CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
string Option(string name, string fallback) => Array.IndexOf(args, name) is >= 0 and var i ? args[i + 1] : fallback;
string mode = args.ElementAtOrDefault(0) ?? "";
if (mode == "clips") return Clips.Make(args);
if (mode == "clip") return Clips.Render(args);        // one clip, started by "clips"
if (mode == "cadence")
{
    var screen = Console.Out;
    foreach (int count in new[] { 2, 6, 10, 16, 24 })
    {
        Console.SetOut(TextWriter.Null);
        var gaps = FlightTape.Record(3800, 20, count).UpdateGaps();
        Console.SetOut(screen);
        string Gaps(IEnumerable<double> g) { var l = g.ToList(); return $"middle {Comparison.Share(l, 0.5):0}, 95 % {Comparison.Share(l, 0.95):0}, longest {l.Max():0}"; }
        Console.WriteLine($"{count,3} ships: ms between updates of the target: {Gaps(gaps[0])}; of the others: {Gaps(gaps.Skip(1).SelectMany(g => g))}");
    }
    return 0;
}
if (mode != "compare")
{
    Console.Error.WriteLine("use: compare | cadence | clips");
    return 2;
}

string output = Path.GetFullPath(Option("--out", ".scratch/ma038/compare"));
int flights = int.Parse(Option("--flights", "12")), ships = int.Parse(Option("--ships", "6")), threads = int.Parse(Option("--threads", "6"));
double seconds = double.Parse(Option("--seconds", "40")), jitter = double.Parse(Option("--jitter", "20")) / 1000;
Directory.CreateDirectory(output);
var clock = Stopwatch.StartNew();
var console = Console.Out;
Console.SetOut(TextWriter.Null);                 // the server talks a lot
var settings = (from transport in new[] { Transport.Tcp, Transport.Udp }
                from delay in new[] { 0, 60, 120, 200 }
                from loss in new[] { 0, 1, 5 }
                select new Setting(delay / 1000d, loss / 100d, jitter, transport)).ToArray();
if (args.Contains("--uneven"))
    settings = [.. from transport in new[] { Transport.Tcp, Transport.Udp }
                   from way in new[] { (60, 60), (30, 90), (90, 30), (40, 160), (160, 40) }
                   select new Setting(way.Item1 / 1000d, 0, jitter, transport, way.Item2 / 1000d)];
var methods = new[] { Method.Off, Method.On, Method.NativeClock, Method.Arrival };
var groups = new[] { "all", "target", "others" };     // the server sends the player's target every tick, the others unevenly
var results = new Result[groups.Length, settings.Length, methods.Length, flights];
int done = 0;
// The server is one at a time, so recording is a line of its own and the players' screens fill the other threads.
int[]?[] members = [null, [0], [.. Enumerable.Range(1, ships - 1)]];
var tapes = new Task<FlightTape>[flights];
for (int i = 0; i < flights; i++)
{
    int flight = i;
    tapes[i] = (i == 0 ? Task.CompletedTask : tapes[i - 1]).ContinueWith(_ => FlightTape.Record(3800 + flight, seconds, ships), TaskScheduler.Default);
}
var work = (from f in Enumerable.Range(0, flights) from s in Enumerable.Range(0, settings.Length) select (Flight: f, Setting: s)).ToArray();
Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(work, loadBalance: true), new ParallelOptions { MaxDegreeOfParallelism = threads }, job =>
{
    var tape = tapes[job.Flight].GetAwaiter().GetResult();
    for (int m = 0; m < methods.Length; m++)
    {
        var (frames, delay) = Comparison.Draw(tape, settings[job.Setting], methods[m], tape.Seed * 100 + job.Setting);
        for (int g = 0; g < groups.Length; g++)
            results[g, job.Setting, m, job.Flight] = Comparison.Measure(tape, frames, members[g]) with
            {
                TimelineDelayMs = delay,
                HitPercent = g == 0 ? Comparison.HitPercent(tape, settings[job.Setting], frames, lastUpdate: methods[m] == Method.Arrival) : double.NaN,
                HitDrawnPercent = g == 0 ? Comparison.HitPercent(tape, settings[job.Setting], frames, lastUpdate: false) : double.NaN,
            };
    }
    Interlocked.Increment(ref done);
});

var columns = new (string Name, Func<Result, double> Of)[]
{
    ("errorMedianM", r => r.ErrorMedian), ("errorP95M", r => r.ErrorP95), ("largestStepM", r => r.LargestStep),
    ("jumpsPerShipMinute", r => r.JumpsPerMinute), ("turnLateMedianMs", r => r.TurnLateMedian), ("turnLateP95Ms", r => r.TurnLateP95),
    ("turnsSeen", r => r.TurnsSeen), ("turnsMissed", r => r.TurnsMissed), ("behindMs", r => r.BehindMs),
    ("offPathMedianM", r => r.OffPathMedian), ("offPathP95M", r => r.OffPathP95),
    ("timelinePercent", r => r.TimelinePercent), ("timelineDelayMs", r => r.TimelineDelayMs), ("hiddenPercent", r => r.HiddenPercent),
    ("hitPercent", r => r.HitPercent), ("hitDrawnPercent", r => r.HitDrawnPercent),
};
string Key(int s) => $"{settings[s].Transport},{settings[s].Delay * 1000:0},{settings[s].UpDelay * 1000:0},{settings[s].Loss * 100:0.#},{jitter * 1000:0}";
double[] Values(int g, int s, int m, Func<Result, double> of) => [.. Enumerable.Range(0, flights).Select(f => of(results[g, s, m, f]))];
double Middle(double[] v) { var o = v.Where(double.IsFinite).Order().ToArray(); return o.Length == 0 ? double.NaN : (o[(o.Length - 1) / 2] + o[o.Length / 2]) / 2; }

var runs = new List<string> { "transport,delayOneWayMs,delayUpMs,lossPercent,jitterMs,ships,flightSeed,method," + string.Join(',', columns.Select(c => c.Name)) };
var summary = new List<string> { "transport,delayOneWayMs,delayUpMs,lossPercent,jitterMs,ships,measure,offMedian,offMin,offMax,onMedian,onMin,onMax,nativeClockMedian,nativeClockMin,nativeClockMax,arrivalMedian,arrivalMin,arrivalMax,onMinusOffMedian,onMinusOffMin,onMinusOffMax,flightsWhereOnIsLower" };
for (int s = 0; s < settings.Length; s++)
    for (int g = 0; g < groups.Length; g++)
    {
        for (int f = 0; f < flights; f++)
            for (int m = 0; m < methods.Length; m++)
                runs.Add($"{Key(s)},{groups[g]},{3800 + f},{methods[m]}," + string.Join(',', columns.Select(c => c.Of(results[g, s, m, f]).ToString("0.###"))));
        foreach (var (name, of) in columns)
        {
            var arms = methods.Select((_, m) => Values(g, s, m, of)).ToArray();
            var change = arms[1].Zip(arms[0], (on, off) => on - off).ToArray();
            summary.Add($"{Key(s)},{groups[g]},{name}," + string.Join(',', arms.Append(change).SelectMany(v => new[] { Middle(v), v.Min(), v.Max() }).Select(v => v.ToString("0.###")))
                + $",{change.Count(c => c < 0)}/{flights}");
        }
    }
File.WriteAllLines(Path.Combine(output, "runs.csv"), runs);
File.WriteAllLines(Path.Combine(output, "summary.csv"), summary);

// The middle flight, and the lowest and highest of all flights.
string Cell(int g, int s, int m, Func<Result, double> of, string format)
{
    var v = Values(g, s, m, of);
    return $"{Middle(v).ToString(format)} ({v.Min().ToString(format)}-{v.Max().ToString(format)})";
}
string[] Table(int g) =>
[
    "| Line | Error, median m: off | on | Error, 95 % m: off | on | Largest step m: off | on | Turn seen late ms: off | on |",
    "|---|---|---|---|---|---|---|---|---|",
    .. settings.Select((setting, s) => $"| {setting} | " + string.Join(" | ", new[] { (columns[0].Of, "0.0"), (columns[1].Of, "0.0"), (columns[2].Of, "0.0"), (columns[4].Of, "0") }
        .SelectMany(c => new[] { Cell(g, s, 0, c.Item1, c.Item2), Cell(g, s, 1, c.Item1, c.Item2) })) + " |"),
];
for (int g = 0; g < groups.Length; g++) File.WriteAllLines(Path.Combine(output, $"table-{groups[g]}.md"), Table(g));
Console.SetOut(console);
foreach (string line in Table(0)) Console.WriteLine(line);
Console.WriteLine();
string[] clockTable =
[
    "| Line | Error, median m: arrival | now | exact clock | Error, 95 % m: arrival | now | Largest step m: arrival | now | Hits %: arrival | now | exact clock |",
    "|---|---|---|---|---|---|---|---|---|---|---|",
    .. settings.Select((setting, s) => $"| {setting} | " + string.Join(" | ",
        Cell(0, s, 3, r => r.ErrorMedian, "0.0"), Cell(0, s, 0, r => r.ErrorMedian, "0.0"), Cell(0, s, 2, r => r.ErrorMedian, "0.0"),
        Cell(0, s, 3, r => r.ErrorP95, "0.0"), Cell(0, s, 0, r => r.ErrorP95, "0.0"),
        Cell(0, s, 3, r => r.LargestStep, "0.0"), Cell(0, s, 0, r => r.LargestStep, "0.0"),
        Cell(0, s, 3, r => r.HitPercent, "0"), Cell(0, s, 0, r => r.HitPercent, "0"), Cell(0, s, 2, r => r.HitPercent, "0")) + " |"),
];
File.WriteAllLines(Path.Combine(output, "table-clock.md"), clockTable);
foreach (string line in clockTable) Console.WriteLine(line);
Console.WriteLine();
Console.WriteLine($"{flights} flights of {seconds:0} s with {ships} ships, {Values(0, 0, 0, r => r.TurnsSeen).Sum():0} turns timed, jitter up to {jitter * 1000:0} ms, "
    + $"{done * methods.Length} runs in {clock.Elapsed.TotalSeconds:0} s. In {output}: runs.csv, summary.csv, table-*.md.");
return 0;
