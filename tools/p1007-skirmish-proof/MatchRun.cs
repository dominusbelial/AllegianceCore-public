using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.SinglePlayer;
using Srv = Allegiance.Server.Server;

/// <summary>MA-033 — one whole bots-only match on the menu's own host, until it ends or reaches the cap.
/// Observes only: it chains onto the server's callbacks and reads the bots' log. Turning the events
/// into numbers is the job of tools/conquest-baseline.py.</summary>
internal static class MatchRun
{
    // The bot log lines worth keeping. Everything else stays in the copied worker log.
    private static readonly string[] BotLines = ["[strike] ", "[early-strike] ", "[finale] trigger", "[finale] registered"];

    internal static async Task<int> RunAsync(Func<string, string, string> option)
    {
        var output = Path.GetFullPath(option("--output", ".scratch/conquest/match"));
        Directory.CreateDirectory(output);
        double cap = double.Parse(option("--cap-seconds", "2400"), CultureInfo.InvariantCulture);
        if (!double.IsFinite(cap) || cap is < 1 or > 7200) throw new ArgumentException("--cap-seconds must be 1..7200");
        var civs = option("--civs", "25,3").Split(',').Select(c => int.Parse(c, CultureInfo.InvariantCulture)).ToArray();
        if (civs.Length != 2) throw new ArgumentException("--civs needs two civilization ids");
        var options = new SkirmishOptions
        {
            Seed = int.Parse(option("--seed", "1007"), CultureInfo.InvariantCulture),
            Size = Enum.Parse<SkirmishSize>(option("--size", "Small"), true),
            Speed = Enum.Parse<SkirmishSpeed>(option("--speed", "Normal"), true),
            Map = option("--map", new SkirmishOptions().Map),
            PlayerCiv = civs[0], EnemyCiv = civs[1],
            EarlyBotStrikes = option("--early-strikes", "off") == "on",
            StartAsSpectator = true,   // both sides are full bot teams; nobody has to fly
        };

        var progress = Console.Out;
        using var log = new StreamWriter(Path.Combine(output, "server.log")) { AutoFlush = true };
        using var events = new StreamWriter(Path.Combine(output, "events.jsonl")) { AutoFlush = true };
        void Record(object row) { lock (events) events.WriteLine(JsonSerializer.Serialize(row)); }
        var server = default(Srv);
        var watch = new ServerLines(log);
        Console.SetOut(TextWriter.Synchronized(watch));
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(cap * 1.5 + 600));
        SkirmishHost? host = null;
        try
        {
            host = await SkirmishHost.StartAsync(options, driverPath: option("--driver", SkirmishHost.FindDriver()), cancellationToken: deadline.Token);
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            server = (Srv)typeof(SkirmishHost).GetField("_server", fields)!.GetValue(host)!;
            var simGate = typeof(SkirmishHost).GetField("_simGate", fields)!.GetValue(host)!;
            var mission = server.Missions[0];   // game over replaces the list entry; this one keeps the result
            double? started = null;
            double Now() => server.SimNow - (started ?? server.SimNow);

            lock (simGate)
            {
                watch.Reset();   // a commander lost during start-up ends and rebuilds the match before the bots join; that result is not ours
                var site = mission.Site;
                void Hook(string name, Delegate observer)
                {
                    var field = site.GetType().GetField(name) ?? throw new MissingFieldException(site.GetType().Name, name);
                    // Before the server's own handler, which puts the pilot of a killed ship into a pod.
                    field.SetValue(site, Delegate.Combine(observer, (Delegate?)field.GetValue(site)));
                }
                Hook("StationDamaged", (Action<Station, Model?, byte, float>)((station, launcher, type, amount) =>
                {
                    if (launcher is not Ship ship || ship.SideId == station.SideId || amount <= 0) return;
                    // Ordinary guns hit a base for nothing; only damage the armor or shield table lets through is an attack.
                    var table = mission.Core.Constants.DamageConstants[type & 0x1f];
                    if (table[station.Type.DefenseTypeArmor] <= 0 && table[station.Type.DefenseTypeShield] <= 0) return;
                    Record(new { kind = "station-hit", t = Now(), station = station.StationId, name = station.Data.Name, side = station.SideId,
                        attackerSide = ship.SideId, attacker = ship.Id, shield = station.ShieldFraction, armor = station.ArmorFraction });
                }));
                Hook("StationKilled", (Action<Station, Model?>)((station, launcher) =>
                    Record(new { kind = "station-lost", how = "destroyed", t = Now(), station = station.StationId, name = station.Data.Name,
                        side = station.SideId, bySide = (launcher as Ship)?.SideId, restart = station.Type.HasCapability(DataStationTypeIGC.SabmRestart) })));
                Hook("StationCaptured", (Action<Ship, Station>)((ship, station) =>
                    Record(new { kind = "station-lost", how = "captured", t = Now(), station = station.StationId, name = station.Data.Name,
                        side = (short)-1, bySide = ship.SideId, restart = station.Type.HasCapability(DataStationTypeIGC.SabmRestart) })));
                Hook("ShipKilled", (Action<double, IShipIgc, IModelIgc?, float, Vector3, Vector3>)((_, victim, killer, _, _, _) =>
                {
                    if (victim is not Ship ship) return;
                    Record(new { kind = "ship-lost", t = Now(), ship = ship.Id, side = ship.SideId, hull = ship.HullType.Name,
                        pod = ship.HullType.HasCapability(DataHullTypeIGC.HabmLifepod), drone = ship.PilotType < Ship.PilotTypePlayer,
                        bySide = (killer as Ship)?.SideId });
                }));
                Record(new { kind = "config", options.Seed, size = options.TeamSize, speed = options.Speed.ToString(), options.Map, civs, options.EarlyBotStrikes,
                    cap, bots = new[] { options.TeamSize, options.TeamSize }, stations = StationCounts(mission) });
            }

            var tail = new WorkerLogs(host.DirectoryPath);
            var wall = Stopwatch.StartNew();
            double cpuAtStart = 0, wallAtStart = 0, nextSnapshot = 0, decisionCpuMs = 0;
            string? lateReply = null;
            var sight = new SightWatch();
            string end;
            while (true)
            {
                deadline.Token.ThrowIfCancellationRequested();
                // SW1: a late health reply is only a state of the host, not a failure, and long silence can end.
                // A process that is really gone, or a stopped server, ends the measurement; the first late reply is written down.
                if (host.Failure is { } failure)
                {
                    if (failure.StartsWith("Embedded server stopped") || BotProcessGone(host)) throw new IOException(failure);
                }
                if (lateReply is null && host.BotsHealth != Allegiance.Tools.McpSpawner.SkirmishBotsHealth.Running)
                    Record(new { kind = "late-reply", t = Now(), failure = lateReply = host.Failure ?? "late health reply" });
                double t;
                MissionStage stage;
                object? sides = null;
                lock (simGate)
                {
                    stage = mission.Stage;
                    if (stage == MissionStage.Started && started is null)
                    { started = server.SimNow; cpuAtStart = BotCpuSeconds(host); wallAtStart = wall.Elapsed.TotalSeconds; }
                    t = Now();
                    if (started is not null) sight.Sample(mission, t);
                    if (t >= nextSnapshot || stage == MissionStage.Over || t >= cap)
                        sides = mission.Sides.Select(s => new { s.Id, s.Active, s.Kills, s.Deaths, s.Money, stations = StationCounts(mission).GetValueOrDefault(s.Id) }).ToArray();
                }
                foreach (var line in tail.Read())
                    if (BotLines.Any(line.StartsWith)) Record(new { kind = "bot", t, line });
                decisionCpuMs = Math.Max(decisionCpuMs, DecisionCpuMs(host.Stats));
                bool over = stage == MissionStage.Over, capped = started is not null && t >= cap;
                if (sides is not null)
                {
                    nextSnapshot = t + 30;
                    Record(new { kind = over || capped ? "end" : "snapshot", t, wall = wall.Elapsed.TotalSeconds - wallAtStart, sides,
                        botCpuSeconds = BotCpuSeconds(host) - cpuAtStart, decisionCpuMs, botRssMb = BotRssMb(host),
                        serverCpuSeconds = Process.GetCurrentProcess().TotalProcessorTime.TotalSeconds,
                        // A game over with no eliminated side and no expired clock is some other win.
                        how = over ? watch.Eliminated ? "conquest" : watch.Deadline is not null ? "time limit" : "other win" : capped ? "time limit" : null,
                        rule = over ? watch.Eliminated ? "last restart base" : watch.Deadline is not null ? "clock, by " + watch.Deadline : "other" : capped ? "runner cap" : null,
                        gameOver = watch.GameOver, sight = sight.Totals() });
                    progress.WriteLine(FormattableString.Invariant($"{options.Map} seed={options.Seed} {options.Size} t={t:F0} wall={wall.Elapsed.TotalSeconds:F0} stage={stage}"));
                }
                if (over || capped) { end = over ? "over" : "capped"; break; }
                await Task.Delay(500, deadline.Token);
            }
            progress.WriteLine($"{options.Map} seed={options.Seed} {end}");
            return 0;
        }
        catch (Exception ex)
        {
            Record(new { kind = "failed", error = ex.Message });
            progress.WriteLine("match failed: " + ex.Message);
            return 1;
        }
        finally
        {
            if (host is not null)
                foreach (var file in Directory.EnumerateFiles(host.DirectoryPath, "err.worker-*.log"))
                    File.Copy(file, Path.Combine(output, Path.GetFileName(file)), true);
            host?.Dispose();
            Console.SetOut(progress);
        }
    }

    /// <summary>SI1 — contacts (an enemy ship a side did not see and now does), how many enemies are in sight on average,
    /// and stuck ships: flying for a minute without getting 100 m away. Read twice a second under the sim gate.</summary>
    private sealed class SightWatch
    {
        private readonly HashSet<(short Side, short Ship)> _seen = [];
        private readonly Dictionary<short, (Vector3 At, double Since, bool Counted)> _still = [];
        private int _contacts, _stuck, _samples;
        private long _inSight, _enemies;

        public void Sample(Mission mission, double t)
        {
            _samples++;
            foreach (var ship in mission.GetShips())
            {
                bool flying = ship.StationId is null && ship.ParentShip is null && ship.Sector is not null;
                foreach (var side in mission.Sides)
                {
                    if (side.Id < 0 || side.Id == ship.SideId) continue;
                    bool seen = flying && ship.SeenBySide(side.Id);
                    if (flying) _enemies++;
                    if (seen) _inSight++;
                    if (!seen) _seen.Remove((side.Id, ship.Id));
                    else if (_seen.Add((side.Id, ship.Id))) _contacts++;
                }
                if (!flying || ship.HullType.HasCapability(DataHullTypeIGC.HabmLifepod)) { _still.Remove(ship.Id); continue; }
                if (!_still.TryGetValue(ship.Id, out var still) || (ship.Position - still.At).LengthSquared() > 100 * 100)
                    _still[ship.Id] = (ship.Position, t, false);
                else if (!still.Counted && t - still.Since >= 60) { _stuck++; _still[ship.Id] = still with { Counted = true }; }
            }
        }

        public object Totals() => new { contacts = _contacts, stuck = _stuck, samples = _samples,
            inSightShare = _enemies == 0 ? 0 : (double)_inSight / _enemies };
    }

    private static Dictionary<short, int> StationCounts(Mission mission) => mission.Sectors.SelectMany(s => s.StationRuntimes)
        .GroupBy(s => s.SideId).ToDictionary(g => g.Key, g => g.Count());

    private static double BotCpuSeconds(SkirmishHost host) => OverBotProcesses(host, p => p.TotalProcessorTime.TotalSeconds);
    private static double BotRssMb(SkirmishHost host) => OverBotProcesses(host, p => p.WorkingSet64 / 1048576.0);

    private static double OverBotProcesses(SkirmishHost host, Func<Process, double> read)
    {
        double sum = 0;
        foreach (int pid in host.BotProcessIds)
        {
            using var process = Process.GetProcessById(pid);
            sum += read(process);
        }
        return sum;
    }

    private static bool BotProcessGone(SkirmishHost host) => host.BotProcessIds.Any(pid =>
    {
        try { using var process = Process.GetProcessById(pid); return process.HasExited; }
        catch (ArgumentException) { return true; }
    });

    /// <summary>Thread CPU inside the bots' decisions, which a seeded match measures per pilot.</summary>
    private static double DecisionCpuMs(JsonElement stats) =>
        stats.ValueKind == JsonValueKind.Object && stats.TryGetProperty("perBotCpu", out var bots) && bots.ValueKind == JsonValueKind.Array
            ? bots.EnumerateArray().Sum(b => b.TryGetProperty("decisionCpuMs", out var ms) && ms.ValueKind == JsonValueKind.Number ? ms.GetDouble() : 0) : 0;

    /// <summary>The server's console, kept as a file, with the lines that say how the match ended.</summary>
    private sealed class ServerLines(TextWriter inner) : TextWriter
    {
        public override System.Text.Encoding Encoding => inner.Encoding;
        internal volatile bool Eliminated;
        internal volatile string? Deadline, GameOver;
        internal void Reset() { Eliminated = false; Deadline = GameOver = null; }
        public override void Write(char value) => inner.Write(value);
        public override void Write(string? value) => inner.Write(value);
        public override void WriteLine(string? value)
        {
            inner.WriteLine(value);
            if (value is null || GameOver is not null) return;   // the next match on this host is not ours
            if (value.Contains("deactivated (lost last restart station)")) Eliminated = true;
            else if (value.StartsWith("[finale] deadline winner") && value.Split(' ').FirstOrDefault(w => w.StartsWith("by=")) is { } by) Deadline = by[3..];
            else if (value.StartsWith("[gameover] mission")) GameOver = value;
        }
    }

    /// <summary>New complete lines of the bot workers' logs since the previous read.</summary>
    private sealed class WorkerLogs(string directory)
    {
        private readonly Dictionary<string, (long Offset, string Partial)> _files = new();
        internal IEnumerable<string> Read()
        {
            var lines = new List<string>();
            foreach (var path in Directory.EnumerateFiles(directory, "err.worker-*.log"))
            {
                var (offset, partial) = _files.GetValueOrDefault(path, (0, ""));
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                stream.Position = offset;
                var bytes = new byte[stream.Length - offset];
                stream.ReadExactly(bytes);
                var parts = (partial + System.Text.Encoding.Latin1.GetString(bytes)).Split('\n');
                lines.AddRange(parts[..^1]);
                _files[path] = (offset + bytes.Length, parts[^1]);
            }
            return lines;
        }
    }
}
