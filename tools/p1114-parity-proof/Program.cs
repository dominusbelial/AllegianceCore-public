// P1114 — in-process versus child-process skirmish parity.
//
// Starts the same embedded server and the same bot fleet (same seed, same
// options, same bot counts) with SkirmishOptions.InProcessBots on and off,
// flies the existing SkirmishSmoke pilot in each run, and records kills, dead
// stations, the moment of the first fired shot, the worst decision-failure
// streak, the server tick p95 and process RSS.
//
// Usage (from the repo root, with the artwork corpus configured):
//   dotnet run -c Release --project tools/p1114-parity-proof -- --out <file.json>

using System.Diagnostics;
using System.Text.Json;
using Allegiance.SinglePlayer;

string? outPath = null;
int[] counts = [2, 4];
int reps = 3, seconds = 150, seed = 1114;
string mode = "both";
for (int i = 0; i < args.Length; ++i)
{
    switch (args[i])
    {
        case "--out": outPath = args[++i]; break;
        case "--bots": counts = args[++i].Split(',').Select(int.Parse).ToArray(); break;
        case "--reps": reps = int.Parse(args[++i]); break;
        case "--seconds": seconds = int.Parse(args[++i]); break;
        case "--seed": seed = int.Parse(args[++i]); break;
        case "--mode": mode = args[++i]; break;
        default: throw new ArgumentException("unknown argument " + args[i]);
    }
}
outPath ??= Path.Combine(AppContext.BaseDirectory, "p1114-parity.json");
await using var output = new StreamWriter(File.Create(outPath)) { AutoFlush = true };
Console.WriteLine($"# P1114 parity: bots={string.Join('/', counts)} reps={reps} seconds={seconds} seed={seed} -> {outPath}");

// Interleaved so both modes see the same machine conditions.
foreach (int bots in counts)
{
    for (int rep = 0; rep < reps; ++rep)
    {
        foreach (string current in mode == "both" ? new[] { "child", "inproc" } : new[] { mode })
        {
            var row = await RunAsync(current, bots, rep);
            await output.WriteLineAsync(JsonSerializer.Serialize(row));
            Console.WriteLine($"{current} {bots}v{bots} #{rep}: kills={row.Kills} stations={row.StationsDestroyed}/{row.InitialStations} "
                + $"firstStrike={row.FirstStrikeMinutes:F2}min decisions={row.DecisionFailures} tickP95={row.TickP95Ms:F2}ms "
                + $"rss={row.GameRssMb:F0}MB driver={row.DriverRssMb:F0}MB");
        }
    }
}

async Task<Run> RunAsync(string current, int bots, int rep)
{
    var options = new SkirmishOptions
    {
        Size = SkirmishSize.Small, Seed = seed, TechMode = "unlocked",
        BotCounts = [bots, bots], StartCountdownSeconds = 1,
        InProcessBots = current == "inproc",
    };
    var clock = Stopwatch.StartNew();
    using var host = await SkirmishHost.StartAsync(options);
    int[] driverPids = host.BotProcessIds;
    int initialStations = host.OnSimulation(server => server.Missions[0].Sectors.Sum(s => s.StationRuntimes.Count));
    bool struck = false;
    double? firstStrike = null;
    host.BeginMeasurement();
    using var stopPoll = new CancellationTokenSource();
    var poll = Task.Run(async () =>
    {
        try
        {
            while (!stopPoll.IsCancellationRequested)
            {
                var stats = host.Stats;
                if (stats.ValueKind == JsonValueKind.Object && stats.TryGetProperty("combat", out var combat)
                    && combat.TryGetProperty("shotsFired", out var fired) && fired.GetDouble() > 0)
                {
                    struck = true;
                    firstStrike ??= host.SimulationSeconds;
                }
                if (!host.BotsAlive) return;
                await Task.Delay(250, stopPoll.Token);
            }
        }
        catch (OperationCanceledException) { }
    });
    var play = await SkirmishSmoke.PlayAsync(host, TimeSpan.FromSeconds(seconds));
    stopPoll.Cancel();
    await poll;
    var stats = host.Stats;
    double Number(string group, string key) => stats.ValueKind == JsonValueKind.Object
        && stats.TryGetProperty(group, out var g) && g.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
    int alive = host.OnSimulation(server => server.Missions[0].Sectors.Sum(s => s.StationRuntimes.Count(st => !st.Dead)));
    int failures = 0;
    if (stats.ValueKind == JsonValueKind.Object && stats.TryGetProperty("decisionFailures", out var failure))
    {
        failures = failure.GetProperty("consecutiveWorkerPasses").GetInt32();
        foreach (var bot in failure.GetProperty("bots").EnumerateArray())
            failures = Math.Max(failures, bot.GetProperty("consecutiveBotPasses").GetInt32());
    }
    double p95 = 0;
    var ticks = host.TickSamples;
    if (ticks.Length > 0)
    {
        var sorted = ticks.Order().ToArray();
        p95 = sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * 0.95))];
    }
    long driverRss = 0;
    foreach (int pid in driverPids)
    {
        try { using var process = Process.GetProcessById(pid); driverRss += process.WorkingSet64; }
        catch (ArgumentException) { }
    }
    long gameRss = Process.GetCurrentProcess().WorkingSet64;
    return new Run(current, bots, rep, seed, (int)Number("combat", "kills"), initialStations - alive, initialStations,
        firstStrike is { } first ? first / 60 : 0, struck, failures, p95, ticks.Length,
        gameRss / 1048576d, driverRss / 1048576d, host.SimulationSeconds, clock.Elapsed.TotalSeconds,
        play.Bots, Number("combat", "shotsFired"), Number("combat", "shipHits"), driverPids.Length,
        Number2(stats, "decisionRateHz"),
        Number2(stats, "fleetDecisionRateHz"), DecisionPassP95(stats), Number("combat", "hitRate"));
}

double Number2(JsonElement stats, string key) => stats.ValueKind == JsonValueKind.Object
    && stats.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;

double DecisionPassP95(JsonElement stats) => stats.ValueKind == JsonValueKind.Object
    && stats.TryGetProperty("decisionPassMs", out var pass) && pass.TryGetProperty("p95", out var p95) ? p95.GetDouble() : 0;

internal sealed record Run(string Mode, int Bots, int Rep, int Seed, int Kills, int StationsDestroyed, int InitialStations,
    double FirstStrikeMinutes, bool Struck, int DecisionFailures, double TickP95Ms, int TickSamples,
    double GameRssMb, double DriverRssMb, double SimSeconds, double WallSeconds, int BotsObserved,
    double Shots, double Hits, int DriverProcesses, double DecisionRateHz, double FleetDecisionRateHz,
    double DecisionPassP95Ms, double HitRate);
