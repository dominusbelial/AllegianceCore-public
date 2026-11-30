using System.Diagnostics;
using System.Text.Json;
using Allegiance.SinglePlayer;
using Allegiance.TestInfra;
using Xunit.Abstractions;

namespace Allegiance.ClientCore.Tests;

/// <summary>
/// P1114 — the in-process skirmish bot driver: default-off flag, one worker on
/// threads with no child program, clean stop over ten cycles, and the health /
/// degraded-decision reporting shared with the child-process path.
/// </summary>
[Collection("LiveNetwork")]
[Trait("Tier", "Live")]
public sealed class P1114InProcessBotsTests(ITestOutputHelper output)
{
    private static SkirmishOptions InProcess(int bots) => new()
    {
        Size = SkirmishSize.Small, TechMode = "unlocked", InProcessBots = true, BotCounts = [bots, bots],
        StartCountdownSeconds = 1,
    };

    private static string Driver => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
        "../../../../..", "tools/skirmish-proof/bin", new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name, "net10.0/skirmish-proof.dll"));

    [Fact]
    public void Driver_options_use_one_worker_and_the_budgeted_compute_threads()
    {
        var host = (SkirmishHost)Activator.CreateInstance(typeof(SkirmishHost),
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null, [new SkirmishOptions(), "p1114"], null)!;
        var options = host.ToDriverOptions("artwork", "pilot name");
        Assert.NotNull(options.Settings);
        Assert.Equal(1, options.Workers);
        Assert.Equal(Math.Min(2, host.Budget.CoresPerWorker), options.Settings!.ComputeThreads);
        Assert.Equal([host.Options.TeamSize - 1, host.Options.TeamSize], options.SideCounts);
        Assert.Equal("pilot name", options.Settings.LocalPilot);
        Assert.Equal("", options.Settings.CommanderPilot);
        // A measurement override replaces the derivation for parity runs.
        var overrideHost = (SkirmishHost)Activator.CreateInstance(typeof(SkirmishHost),
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null,
            [new SkirmishOptions { BotCounts = [2, 2] }, "p1114"], null)!;
        Assert.Equal([2, 2], overrideHost.ToDriverOptions("artwork", "pilot").SideCounts);
        Assert.Equal([2, 2], overrideHost.DriverCounts);
    }

    [SkippableFact]
    public void Flag_defaults_off_and_the_environment_forces_it_on()
    {
        var previous = Environment.GetEnvironmentVariable(SkirmishOptions.InProcessEnvVar);
        try
        {
            Environment.SetEnvironmentVariable(SkirmishOptions.InProcessEnvVar, null);
            Assert.False(new SkirmishOptions().InProcessBots);
            Assert.False(new SkirmishOptions().UsesInProcessBots);
            Environment.SetEnvironmentVariable(SkirmishOptions.InProcessEnvVar, "1");
            Assert.False(new SkirmishOptions().InProcessBots);
            Assert.True(new SkirmishOptions().UsesInProcessBots);
        }
        finally { Environment.SetEnvironmentVariable(SkirmishOptions.InProcessEnvVar, previous); }
    }

    [SkippableFact]
    public async Task In_process_host_runs_one_worker_and_starts_no_child_program()
    {
        Require.Artwork();
        var children = Children();
        var sockets = SocketCount();
        int port;
        using (var host = await SkirmishHost.StartAsync(InProcess(2)))
        {
            Assert.True(host.InProcessBots);
            Assert.Empty(host.BotProcessIds);
            Assert.True(host.BotsAlive, host.Failure);
            Assert.Equal(4, (await Bots(host)).Count);
            Assert.Equal(children, Children());
            port = host.Port;
            output.WriteLine($"in-process: port={port} bots={await Bots(host)} sockets {sockets} -> {SocketCount()}");
        }
        // The bot sockets and the server listener are gone with the host.
        await Settle(() => SocketCount() <= sockets + 2, () => $"sockets {SocketCount()} vs baseline {sockets}");
        Assert.DoesNotContain(port.ToString(System.Globalization.CultureInfo.InvariantCulture), Listeners());
    }

    [SkippableFact]
    public async Task Ten_start_and_dispose_cycles_leave_no_thread_or_socket()
    {
        Require.Artwork();
        int threads = Threads(), sockets = SocketCount();
        var rows = new List<string>();
        for (int run = 0; run < 10; ++run)
        {
            int port;
            using (var host = await SkirmishHost.StartAsync(InProcess(2)))
            {
                Assert.True(host.BotsAlive, host.Failure);
                Assert.Equal(4, (await Bots(host)).Count);
                port = host.Port;
                Assert.Empty(host.BotProcessIds);
            }
            await Settle(() => Threads() <= threads && SocketCount() <= sockets,
                () => $"cycle {run}: threads {Threads()} (baseline {threads}), sockets {SocketCount()} (baseline {sockets})");
            Assert.DoesNotContain(port.ToString(System.Globalization.CultureInfo.InvariantCulture), Listeners());
            rows.Add($"{run}: threads={Threads()} sockets={SocketCount()}");
        }
        output.WriteLine(string.Join("; ", rows));
        Assert.True(Threads() <= threads, $"threads {Threads()} > baseline {threads}");
        Assert.True(SocketCount() <= sockets, $"sockets {SocketCount()} > baseline {sockets}");
    }

    [SkippableFact]
    public async Task In_process_pause_and_resume_reach_the_worker_and_the_server()
    {
        Require.Artwork();
        using var host = await SkirmishHost.StartAsync(InProcess(2));
        Assert.True(host.BotsAlive, host.Failure);
        await host.SetPausedAsync(true);
        Assert.True(host.Paused);
        double frozen = host.SimulationSeconds;
        await Task.Delay(400);
        Assert.Equal(frozen, host.SimulationSeconds);
        await host.SetPausedAsync(false);
        Assert.False(host.Paused);
        await Settle(() => host.SimulationSeconds > frozen, () => "simulation did not resume");
    }

    [SkippableFact]
    public async Task In_process_health_reaches_the_host_and_a_decision_streak_is_reported()
    {
        Require.Artwork();
        using var host = await SkirmishHost.StartAsync(InProcess(2));
        var bots = await Bots(host);
        Assert.NotEmpty(bots);
        Assert.Null(host.Failure);
        var log = new StringWriter();
        var original = Console.Error;
        Console.SetError(log);
        try
        {
            host.ReadHealth(JsonSerializer.SerializeToElement(new
            {
                healthy = true,
                stats = new { decisionFailures = new { consecutiveWorkerPasses = 3, bots = new[] { new { name = "alpha", consecutiveBotPasses = 3 } } } },
            }));
            host.ReadHealth(JsonSerializer.SerializeToElement(new
            {
                healthy = true,
                stats = new { decisionFailures = new { consecutiveWorkerPasses = 2, bots = Array.Empty<object>() } },
            }));
            Assert.Null(host.Failure);
            Assert.Single(log.ToString().Split(Environment.NewLine), l => l.StartsWith("[skirmish]", StringComparison.Ordinal));
        }
        finally { Console.SetError(original); }
    }

    [SkippableFact]
    public async Task Child_driver_degraded_heartbeat_reaches_the_same_handler()
    {
        Require.Artwork();
        var root = Directory.CreateTempSubdirectory("p1114-");
        try
        {
            string dir = Path.Combine(root.FullName, SkirmishRunFiles.Prefix + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "mode"), "degraded");
            var log = new StringWriter();
            var original = Console.Error;
            Console.SetError(log);
            try
            {
                using var host = await SkirmishHost.StartInDirectoryAsync(new(), dir, Driver);
                await Settle(() => log.ToString().Contains("[skirmish]", StringComparison.Ordinal), () => "no degraded warning");
                Assert.Null(host.Failure);
                Assert.Single(log.ToString().Split(Environment.NewLine), l => l.StartsWith("[skirmish]", StringComparison.Ordinal));
                Assert.Contains("3 consecutive failed passes", log.ToString());
            }
            finally { Console.SetError(original); }
        }
        finally { root.Delete(true); }
    }

    private static async Task<List<string>> Bots(SkirmishHost host)
    {
        var names = new List<string>();
        await Settle(() =>
        {
            var stats = host.Stats;
            names.Clear();
            if (stats.ValueKind != JsonValueKind.Object || !stats.TryGetProperty("combat", out var combat)
                || !combat.TryGetProperty("perBot", out var perBot) || perBot.ValueKind != JsonValueKind.Array) return false;
            names.AddRange(perBot.EnumerateArray().Select(b => b.GetProperty("name").GetString()!));
            return names.Count > 0;
        }, () => "no bot reached the host's heartbeat: " + (host.Failure ?? host.Stats.ToString()));
        return names;
    }

    private static async Task Settle(Func<bool> ready, Func<string> why, int seconds = 30)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed.TotalSeconds < seconds)
        {
            if (ready()) return;
            await Task.Delay(100);
        }
        Assert.Fail(why());
    }

    private static int Threads() => Process.GetCurrentProcess().Threads.Count;

    private static int SocketCount() => SocketFileDescriptors().Count();

    /// <summary>An open socket is one <c>/proc/self/fd</c> entry pointing at <c>socket:[inode]</c>.</summary>
    private static List<string> SocketFileDescriptors()
    {
        var rows = new List<string>();
        foreach (string fd in Directory.EnumerateFileSystemEntries("/proc/self/fd"))
        {
            try
            {
                var target = new FileInfo(fd).LinkTarget;
                if (target is not null && target.StartsWith("socket:[", StringComparison.Ordinal)) rows.Add(target);
            }
            catch (IOException) { } // A descriptor closed during enumeration.
        }
        return rows;
    }

    /// <summary>Listeners on TCP4/6 from <c>/proc/net/tcp*</c> (state 0A), as "host:port".</summary>
    private static List<string> Listeners()
    {
        var rows = new List<string>();
        foreach (string table in new[] { "/proc/net/tcp", "/proc/net/tcp6" })
        {
            if (!File.Exists(table)) continue;
            foreach (string line in File.ReadAllLines(table).Skip(1))
            {
                var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (fields.Length < 4 || fields[3] != "0A") continue;
                rows.Add(Port(fields[1]));
            }
        }
        return rows;
    }

    private static string Port(string hexEndpoint)
    {
        var parts = hexEndpoint.Split(':');
        return int.Parse(parts[1], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture)
            .ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Pids whose parent is this process (Linux /proc), for the "no child" assertion.</summary>
    private static string[] Children()
    {
        var rows = new List<string>();
        int parent = Environment.ProcessId;
        foreach (string dir in Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(Path.GetFileName(dir), out int pid)) continue;
            try
            {
                string stat = File.ReadAllText(Path.Combine(dir, "stat"));
                int end = stat.LastIndexOf(')');
                if (end < 0) continue;
                var fields = stat[(end + 2)..].Split(' ');
                if (fields.Length > 1 && fields[1] == parent.ToString(System.Globalization.CultureInfo.InvariantCulture))
                    rows.Add(pid.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        rows.Sort(StringComparer.Ordinal);
        return [.. rows];
    }
}
