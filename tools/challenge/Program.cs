// MA-037 — weekly challenge files without the game window. See docs/CHALLENGES.md.
//   challenge check <file or folder>...      reads files the way the game does and prints every problem
//   challenge start [<file>...]              prints the start code; the same code on two computers is the same start
//            [--full]                        prints the whole start behind the code
//   challenge run <file> --out <folder>      plays the challenge without a window, a bot in every seat of your side
//            [--extra-minutes 5]             goes on this long after the challenge's own time
//   challenge judge <file> <samples.jsonl>   judges a match that "run" recorded once more, after the goal was changed.
//                                            The map and the match settings must still be the same.
// <file> is a path or the name of a shipped challenge, for example hold-the-line.json.
using System.Globalization;
using System.Text.Json;
using Allegiance.SinglePlayer;
using Allegiance.SinglePlayer.Challenges;
using Srv = Allegiance.Server.Server;

const string Usage = "challenge check <file or folder>... | start [<file>...] [--full] | run <file> --out <folder> [--extra-minutes 5] | judge <file> <samples.jsonl>";
var words = new List<string>(args);
string? Take(string flag)
{
    int i = words.IndexOf(flag);
    if (i < 0 || i + 1 >= words.Count) return null;
    string value = words[i + 1];
    words.RemoveRange(i, 2);
    return value;
}
string? output = Take("--out");
double extra = double.Parse(Take("--extra-minutes") ?? "5", CultureInfo.InvariantCulture);
bool full = words.Remove("--full");
if (words.Count == 0) { Console.Error.WriteLine(Usage); return 2; }
string command = words[0];
words.RemoveAt(0);

static ChallengeEntry Open(string file)
{
    if (File.Exists(file) || !ChallengeLibrary.ShippedNames.Contains(file)) return ChallengeLibrary.ReadFile(file);
    var (challenge, problems) = ChallengeFile.Read(ChallengeLibrary.ShippedText(file));
    return new(file, challenge, problems, true);
}
static bool Good(ChallengeEntry entry)
{
    foreach (var problem in entry.Problems) Console.WriteLine($"{entry.Source}: {problem}");
    return entry.Challenge is not null;
}

switch (command)
{
    case "check" when words.Count > 0:
    {
        var entries = words.SelectMany(w => Directory.Exists(w) ? ChallengeLibrary.FromFolder(w) : [Open(w)]).ToArray();
        int bad = 0;
        foreach (var entry in entries)
        {
            if (!Good(entry)) { bad++; continue; }
            Console.WriteLine($"{entry.Source}: good. {entry.Challenge!.Name}: {ChallengeGoals.Sentence(entry.Challenge)}");
        }
        Console.WriteLine($"{entries.Length} file(s), {bad} refused.");
        return bad == 0 ? 0 : 1;
    }
    case "start":
    {
        bool good = true;
        foreach (var entry in (words.Count > 0 ? words.ToArray() : ChallengeLibrary.ShippedNames).Select(Open))
        {
            if (!Good(entry)) { good = false; continue; }
            var console = Console.Out;
            Console.SetOut(TextWriter.Null);   // the server's own start-up lines
            var (text, code) = ChallengeStart.Of(entry.Challenge!);
            Console.SetOut(console);
            Console.WriteLine($"{code}  {entry.Source}  challenge {entry.Challenge!.Key}");
            if (full) Console.WriteLine(text);
        }
        return good ? 0 : 1;
    }
    case "run" when words.Count == 1 && output is not null:
    {
        var entry = Open(words[0]);
        return Good(entry) ? await RunAsync(entry.Challenge!, output, extra) : 1;
    }
    case "judge" when words.Count == 2:
    {
        var entry = Open(words[0]);
        if (!Good(entry)) return 1;
        var judges = new Dictionary<string, ChallengeJudge> { ["(does nothing)"] = new(entry.Challenge!) };
        foreach (string line in File.ReadLines(words[1]))
        {
            using var sample = JsonDocument.Parse(line);
            var facts = sample.RootElement.GetProperty("facts").Deserialize<ChallengeFacts>();
            judges["(does nothing)"].Observe(facts);
            foreach (var pilot in sample.RootElement.GetProperty("pilots").Deserialize<Srv.PilotTally[]>()!)
            {
                if (!judges.TryGetValue(pilot.Name, out var judge)) judges[pilot.Name] = judge = new(entry.Challenge!);
                judge.Observe(facts with { YourKills = pilot.Kills, YourLosses = pilot.Losses, YourMoney = pilot.Money });
            }
        }
        Console.WriteLine($"{entry.Challenge!.Name}: {ChallengeGoals.Sentence(entry.Challenge)}");
        foreach (var (pilot, judge) in judges)
            Console.WriteLine($"  {pilot,-24} {judge.Status.Outcome,-8} {ChallengeResult.Clock(judge.Status.Facts.Seconds)}  kills {judge.Status.Facts.YourKills,2}  losses {judge.Status.Facts.YourLosses,2}  {judge.Status.Reason}");
        return 0;
    }
    default:
        Console.Error.WriteLine(Usage);
        return 2;
}

// One whole match. Both sides are full bot teams, so every pilot of your side can be judged as if it were you. The
// challenge's own judge looks for a pilot who never flies: that is the player who does nothing.
static async Task<int> RunAsync(Challenge challenge, string output, double extraMinutes)
{
    Directory.CreateDirectory(output);
    double own = challenge.Goal.Type == ChallengeGoalType.HoldBase ? challenge.Goal.Minutes : challenge.TimeLimitMinutes ?? 60;
    double cap = (own + extraMinutes) * 60;
    var console = Console.Out;
    using var log = new StreamWriter(Path.Combine(output, "server.log")) { AutoFlush = true };
    using var samples = new StreamWriter(Path.Combine(output, "samples.jsonl"));
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(cap * 2 + 600));
    var over = new TaskCompletionSource<ChallengeFacts>(TaskCreationOptions.RunContinuationsAsynchronously);
    var judges = new Dictionary<string, ChallengeJudge>();
    double written = double.NegativeInfinity;
    ChallengeFacts last = default;

    void Sample(ChallengeFacts facts, Srv.PilotTally[] pilots)
    {
        last = facts;
        foreach (var pilot in pilots)
        {
            if (!judges.TryGetValue(pilot.Name, out var judge)) judges[pilot.Name] = judge = new(challenge);
            judge.Observe(facts with { YourKills = pilot.Kills, YourLosses = pilot.Losses, YourMoney = pilot.Money });
        }
        if (facts.Over || facts.Seconds >= cap) over.TrySetResult(facts);
        if (!facts.Over && facts.Seconds - written < 5) return;
        written = facts.Seconds;
        samples.WriteLine(JsonSerializer.Serialize(new { facts, pilots = pilots.Select(p => new { p.Name, p.Kills, p.Losses, p.Money }) }));
        samples.Flush();
    }

    Console.SetOut(TextWriter.Synchronized(log));
    SkirmishHost? host = null;
    try
    {
        host = await SkirmishHost.StartAsync(challenge.ToOptions() with { StartAsSpectator = true }, driverPath: SkirmishHost.FindDriver(), cancellationToken: deadline.Token);
        host.ChallengeMatch!.Sampled = Sample;
        console.WriteLine($"[challenge] {challenge.Name}: start code {host.ChallengeStartCode}");
        while (!over.Task.IsCompleted)
        {
            await Task.WhenAny(over.Task, Task.Delay(1000, deadline.Token));
            deadline.Token.ThrowIfCancellationRequested();
            if (host.Failure is { } failure && failure.StartsWith("Embedded server stopped", StringComparison.Ordinal)) throw new IOException(failure);
        }
        var idle = host.ChallengeStatus!;
        var row = new
        {
            challenge.Name, challenge.Key, startCode = host.ChallengeStartCode, end = over.Task.Result,
            idle = new { outcome = idle.Outcome.ToString(), idle.Reason, seconds = idle.Facts.Seconds },
            pilots = judges.OrderBy(j => j.Key, StringComparer.Ordinal).Select(j => new { pilot = j.Key, outcome = j.Value.Status.Outcome.ToString(), j.Value.Status.Reason,
                seconds = j.Value.Status.Facts.Seconds, j.Value.Status.Facts.YourKills, j.Value.Status.Facts.YourLosses }),
        };
        string json = JsonSerializer.Serialize(row, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(Path.Combine(output, "result.json"), json);
        console.WriteLine(json);
        return 0;
    }
    finally
    {
        console.WriteLine($"[challenge] stopped at {ChallengeResult.Clock(last.Seconds)}");
        if (host is not null)
        {
            // The bots' own logs say why a strike did or did not happen.
            foreach (string file in Directory.GetFiles(host.DirectoryPath, "*.log"))
            {
                using var from = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);   // still being written
                using var to = File.Create(Path.Combine(output, "bots-" + Path.GetFileName(file)));
                from.CopyTo(to);
            }
            host.Dispose();
        }
        Console.SetOut(console);
    }
}
