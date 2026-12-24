using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Allegiance.SinglePlayer;

// SW1 — what a real skirmish says about its bots while they are late, frozen or killed.
//   measure  only watch (put the machine under load from outside, once "ready" is printed)
//   late     freeze one worker for --freeze seconds, then let it go on (Linux/macOS: SIGSTOP/SIGCONT)
//   hang     freeze one worker for good
//   kill     end one worker process
// Every change of state or message is printed with the seconds since the fault.
string Option(string name, string fallback) => Array.IndexOf(args, name) is var i && i >= 0 ? args[i + 1] : fallback;
string mode = args.FirstOrDefault() ?? "measure";
double seconds = double.Parse(Option("--seconds", "45"), CultureInfo.InvariantCulture);
double freeze = double.Parse(Option("--freeze", "5"), CultureInfo.InvariantCulture);
var size = Enum.Parse<SkirmishSize>(Option("--size", "Small"), true);
var print = Console.Out;
Console.SetOut(TextWriter.Null);   // the embedded server's log
void Say(string line) { print.WriteLine(line); print.Flush(); }
string F(double v) => v.ToString("F1", CultureInfo.InvariantCulture);

using var host = await SkirmishHost.StartAsync(new() { Size = size, StartAsSpectator = true });
// The spawn is over and the first numbers are in.
for (var wait = Stopwatch.StartNew(); host.Stats.ValueKind != JsonValueKind.Object; await Task.Delay(100))
    if (wait.Elapsed.TotalSeconds > 60) throw new TimeoutException("no first heartbeat");
int[] workers = host.BotProcessIds[1..];
Say($"ready size={size} workers={workers.Length} cores={Environment.ProcessorCount}");
if (mode == "measure") await Task.Delay(TimeSpan.FromSeconds(5));   // time to put the load on

double simStart = host.SimulationSeconds;
var watch = Stopwatch.StartNew();
if (mode == "kill") { using var worker = Process.GetProcessById(workers[0]); worker.Kill(); }
if (mode is "late" or "hang") Signal("STOP");
bool frozen = mode is "late" or "hang";
var replies = new List<double>();
double silence = 0;
string state = "";
JsonElement seen = default;
int firstBots = Bots();
while (watch.Elapsed.TotalSeconds < seconds)
{
    double t = watch.Elapsed.TotalSeconds;
    if (mode == "late" && frozen && t >= freeze) { frozen = false; Signal("CONT"); Say($"t={F(t)} worker runs again"); }
    string now = $"state={host.BotsHealth} message={host.Failure ?? "none"}";
    if (now != state) Say($"t={F(t)} {state = now}");
    var stats = host.Stats;
    if (!stats.Equals(seen))
    {
        seen = stats;
        foreach (var worker in stats.GetProperty("workers").EnumerateArray().Select(w => w.GetProperty("status")))
        {
            silence = Math.Max(silence, worker.GetProperty("sinceGoodReplyMs").GetDouble());
            if (!worker.GetProperty("late").GetBoolean()) replies.Add(worker.GetProperty("replyMs").GetDouble());
        }
    }
    await Task.Delay(50);
}
if (frozen) Signal("CONT");
replies.Sort();
double At(double q) => replies.Count == 0 ? double.NaN : replies[(int)((replies.Count - 1) * q)];
Say($"end good replies={replies.Count} over1500ms={replies.Count(r => r > 1500)} ms p50={F(At(.5))} p95={F(At(.95))} max={F(At(1))} " +
    $"longest without a good reply={F(silence / 1000)}s simulated={F(host.SimulationSeconds - simStart)}s bots {firstBots}->{Bots()}");

int Bots() => host.Stats.TryGetProperty("botCount", out var n) ? n.GetInt32() : 0;
void Signal(string name) { using var kill = Process.Start("kill", [$"-{name}", workers[0].ToString(CultureInfo.InvariantCulture)]); kill.WaitForExit(); }
