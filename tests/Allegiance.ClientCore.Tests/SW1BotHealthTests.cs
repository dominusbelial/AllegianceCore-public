using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Allegiance.SinglePlayer;
using Allegiance.TestInfra;
using Allegiance.Tools.McpSpawner;
using Xunit.Abstractions;

namespace Allegiance.ClientCore.Tests;

/// <summary>SW1 — "slow" and "stopped" are different: the heartbeat over workers a test controls, into the real host.</summary>
public sealed class SW1BotHealthTests
{
    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private sealed class Worker(int index) : IWorker
    {
        private volatile bool _dead;
        private volatile TaskCompletionSource? _hold;
        internal volatile int Shots = 1;
        internal volatile bool ServerLost;
        internal FleetSlot[] Fleet = [];
        internal Task Gate = Task.CompletedTask;
        public int Index => index;
        public int Pid => 900 + index;
        public bool Alive => !_dead;
        public string? Failure => _dead ? "worker exited" : null;
        internal void Hold() => _hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal void Release() { var hold = _hold; _hold = null; hold?.SetResult(); }

        public async Task<WorkerReply> CallAsync(string method, JsonElement parameters, CancellationToken ct)
        {
            if (_dead) throw new IOException("worker exited");
            switch (method)
            {
                case "__perf":
                    if (_hold is { } hold) await hold.Task.WaitAsync(ct);
                    return new(false, Json(new { Report = new { combat = new { shotsFired = Shots, shipHits = 0 } }, Cadence = Array.Empty<BotCadence>() }));
                case "__state":
                    return new(false, Json(new WorkerState(CoordinationState.Empty, Json(Array.Empty<object>()), ProbeLost: ServerLost, Fleet: Fleet)));
                case "__plan":
                    long id = parameters.GetProperty("__fleet_id").GetInt64();
                    Fleet = [new(id, $"a:{index}", 0, $"bot-{index}", "active")];
                    return new(false, Json(new { sideA = Side(0, 1), sideB = Side(1, 0), slots = Fleet }));
                case "spawn_scenario":
                    if (parameters.TryGetProperty("__fleet_slots", out _) && parameters.TryGetProperty("__fleet_id", out var fleet) && Fleet.Length == 0)
                        Fleet = [new(fleet.GetInt64(), $"a:{index}", 0, $"bot-{index}", "active")];
                    return new(false, Json(new { sideA = Side(0, 1), sideB = Side(1, 0), grants = Array.Empty<object>(), failures = Array.Empty<object>() }));
                case "__ping": await Gate.WaitAsync(ct); return new(false, Json(true));
                default: return new(false, Json(true));
            }
        }
        private static object Side(short side, int count) => new { side, requested = count, spawned = count, failed = 0, refilled = 0 };
        public void Dispose() => _dead = true;
    }

    /// <summary>The heartbeat in fast motion, and every state the host was given.</summary>
    private sealed class Watched : IAsyncDisposable, ISkirmishBotsObserver
    {
        private readonly ISkirmishBotsObserver _host;
        private readonly SkirmishBotsHost _bots;
        internal readonly SkirmishHost Host;
        internal readonly ConcurrentQueue<(SkirmishBotsHealth Health, string? Failure, string? Notice)> Beats = new();

        internal Watched(WorkerSupervisor supervisor, double answerLimitSeconds = 60)
        {
            Host = SkirmishHost.ForHealthTests();
            _host = Host;
            _bots = SkirmishBotsHost.Watch(supervisor, this, TimeSpan.FromMilliseconds(100),
                TimeSpan.FromSeconds(answerLimitSeconds), TimeSpan.FromMilliseconds(20));
        }
        public Task ReadyAsync(int[] processIds, JsonElement scenario, CancellationToken ct) => Task.CompletedTask;
        public async Task HealthAsync(SkirmishBotsHealth health, JsonElement stats, int[] processIds, CancellationToken ct)
        {
            await _host.HealthAsync(health, stats, processIds, ct);
            Beats.Enqueue((health, Host.Failure, Host.Notice));
        }
        internal async Task Beat(int count)
        {
            int target = Beats.Count + count;
            await Until(() => Beats.Count >= target);
        }
        /// <summary>-1 until a worker has reported.</summary>
        internal double Shots => Host.Stats.ValueKind == JsonValueKind.Object && Host.Stats.TryGetProperty("combat", out var combat)
            ? combat.GetProperty("shotsFired").GetDouble() : -1;
        public async ValueTask DisposeAsync() { await _bots.DisposeAsync(); Host.Dispose(); }
    }

    private static async Task Until(Func<bool> done)
    {
        for (var watch = Stopwatch.StartNew(); !done(); await Task.Delay(10))
            Assert.True(watch.Elapsed.TotalSeconds < 30, "condition timed out");
    }

    [Fact]
    public async Task One_late_reply_is_no_failure_and_keeps_the_last_numbers()
    {
        var worker = new Worker(0) { Shots = 7 };
        await using var watched = new Watched(new WorkerSupervisor([worker], coordinate: false));
        await Until(() => watched.Shots == 7);
        worker.Hold();
        await Until(() => watched.Host.BotsHealth == SkirmishBotsHealth.Slow);
        var command = watched.Host.PendingForHealthTests();
        await watched.Beat(1);
        Assert.Null(watched.Host.Failure);
        Assert.Equal(7, watched.Shots);
        worker.Shots = 9;
        worker.Release();
        await Until(() => watched.Host.BotsHealth == SkirmishBotsHealth.Running && watched.Shots == 9);
        Assert.False(command.IsCompleted);
        Assert.All(watched.Beats, b => Assert.Null(b.Failure ?? b.Notice));
    }

    [Fact]
    public async Task Several_late_replies_then_good_ones_never_show_a_message()
    {
        Worker late = new(0), quick = new(1) { Shots = 5 };
        await using var watched = new Watched(new WorkerSupervisor([late, quick], coordinate: false));
        await Until(() => watched.Shots == 6);
        for (int round = 0; round < 3; round++)
        {
            late.Hold();
            await Until(() => watched.Host.BotsHealth == SkirmishBotsHealth.Slow);
            quick.Shots += 10;                     // the other worker's numbers still move
            await Until(() => watched.Shots == 1 + quick.Shots);
            await watched.Beat(3);
            late.Release();
            await Until(() => watched.Host.BotsHealth == SkirmishBotsHealth.Running);
        }
        Assert.All(watched.Beats, b => Assert.Null(b.Failure ?? b.Notice));
    }

    [Fact]
    public async Task A_dead_worker_is_reported_at_once_and_for_good_even_beside_a_late_one()
    {
        Worker dead = new(0) { Shots = 3 }, late = new(1) { Shots = 4 };
        await using var watched = new Watched(new WorkerSupervisor([dead, late], coordinate: false));
        await Until(() => watched.Shots == 7);
        var command = watched.Host.PendingForHealthTests();
        late.Hold();
        dead.Dispose();
        await Until(() => watched.Host.Failure is not null);
        Assert.Equal("A bot worker stopped. Exit and start a new skirmish.", watched.Host.Failure);
        Assert.Equal(watched.Host.Failure, await command);
        Assert.Equal(7, watched.Shots);
        late.Release();
        await watched.Beat(3);
        Assert.False(watched.Host.BotsAlive);
        Assert.StartsWith("A bot worker stopped", watched.Host.Failure);
    }

    [Fact]
    public async Task A_worker_that_hangs_is_reported_after_the_limit_and_forgiven_if_it_answers()
    {
        var worker = new Worker(0);
        await using var watched = new Watched(new WorkerSupervisor([worker], coordinate: false), answerLimitSeconds: 1);
        await Until(() => watched.Shots == 1);
        worker.Hold();
        var watch = Stopwatch.StartNew();
        await Until(() => watched.Host.Failure is not null);
        Assert.True(watch.Elapsed.TotalSeconds > .5, $"reported after {watch.Elapsed}");
        Assert.Contains("not answering", watched.Host.Failure);
        await watched.Beat(3);
        Assert.Contains("not answering", watched.Host.Failure);
        worker.Release();
        await Until(() => watched.Host.Failure is null);
        Assert.Contains(watched.Beats, b => b.Health == SkirmishBotsHealth.Slow && b.Failure is null);
    }

    [Fact]
    public async Task A_recovery_shows_that_the_bots_restart_and_never_tells_the_player_to_leave()
    {
        var old = new[] { new Worker(0), new Worker(1) };
        var gate = new TaskCompletionSource();
        var supervisor = new WorkerSupervisor(old, recoveryFactory: i => new Worker(i) { Gate = gate.Task, Shots = 50 });
        await using var watched = new Watched(supervisor);
        var spawned = await supervisor.HandleAsync("spawn_scenario", new Dictionary<string, JsonElement> { ["recover"] = Json(true) }, default);
        Assert.False(WorkerReply.FromTool(spawned).Data.TryGetProperty("error", out _));
        await Until(() => watched.Shots == 2);
        foreach (var worker in old) worker.ServerLost = true;
        await Until(() => watched.Host.Notice is not null);
        Assert.Equal("The bots are restarting. The match goes on.", watched.Host.Notice);
        await Until(() => old.All(w => !w.Alive));   // ended just after the notice, never before it
        await watched.Beat(3);
        Assert.Equal(2, watched.Shots);            // the last numbers stay
        gate.SetResult();
        await Until(() => watched.Host.BotsHealth == SkirmishBotsHealth.Running && watched.Shots == 100);
        Assert.Null(watched.Host.Notice);
        Assert.All(watched.Beats, b => Assert.Null(b.Failure));
    }

    [Fact]
    public async Task One_late_worker_does_not_take_the_others_out_of_the_perf_tool()
    {
        Worker late = new(0), quick = new(1) { Shots = 5 };
        using var supervisor = new WorkerSupervisor([late, quick], coordinate: false);
        late.Hold();
        var reply = WorkerReply.FromTool(await supervisor.HandleAsync("get_perf_stats", null, default));
        Assert.False(reply.IsError);
        Assert.Equal(5, reply.Data.GetProperty("combat").GetProperty("shotsFired").GetDouble());
        Assert.Equal("worker stats timed out", reply.Data.GetProperty("workers")[0].GetProperty("report").GetProperty("error").GetString());
    }

    /// <summary>Giving up on a request while the pipe is full must not leave half a line in it.</summary>
    [Fact]
    public async Task A_request_abandoned_in_a_full_pipe_still_arrives_whole()
    {
        if (OperatingSystem.IsWindows()) return;
        string file = Path.Combine(Path.GetTempPath(), $"sw1-{Guid.NewGuid():N}");
        var info = new ProcessStartInfo("/bin/sh");
        info.ArgumentList.Add("-c"); info.ArgumentList.Add($"sleep 1; cat > {file}.lines; exit");
        try
        {
            using var worker = new ProcessWorker(info, 0, file + ".log");
            for (int i = 0; i < 3; i++)
            {
                using var giveUp = new CancellationTokenSource(100);
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => worker.CallAsync("big", Json(new string('x', 200_000)), giveUp.Token));
            }
            using (var giveUp = new CancellationTokenSource(3000))
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => worker.CallAsync("last", Json(1), giveUp.Token));
            Assert.True(worker.Alive);
            var lines = await File.ReadAllLinesAsync(file + ".lines");
            Assert.Contains("\"last\"", lines[^1]);
            Assert.All(lines, line => JsonDocument.Parse(line).Dispose());
        }
        finally { File.Delete(file + ".lines"); File.Delete(file + ".log"); }
    }

    // SW2 — a start whose bot lists are late on a busy machine must not read as missing bots.

    /// <summary>The fleet is there; only the list of it is late. The old 2 s limit failed this start.</summary>
    [Fact]
    public async Task A_living_worker_that_lists_its_bots_after_five_seconds_still_spawns_the_fleet()
    {
        var slow = new SpawnStandinWorker(0) { StateDelay = TimeSpan.FromSeconds(5) };
        using var supervisor = new WorkerSupervisor([slow, new SpawnStandinWorker(1)], coordinate: false);
        var watch = Stopwatch.StartNew();
        var result = WorkerReply.FromTool(await supervisor.HandleAsync("spawn_scenario",
            new Dictionary<string, JsonElement> { ["size"] = Json(3) }, default));
        Assert.True(watch.Elapsed.TotalSeconds > 4, $"the start did not wait for the late list ({watch.Elapsed})");
        Assert.False(result.IsError);
        Assert.Equal(2, result.Data.GetProperty("sideA").GetProperty("spawned").GetInt32());
        Assert.Equal(0, result.Data.GetProperty("sideA").GetProperty("failed").GetInt32());
        Assert.Empty(result.Data.GetProperty("failures").EnumerateArray());
        Assert.False(result.Data.TryGetProperty("unanswered", out _));
    }

    /// <summary>A worker whose process ended is lost at once, not after the limit.</summary>
    [Fact]
    public async Task A_worker_whose_process_ended_is_lost_at_once_during_the_spawn()
    {
        var lost = new SpawnStandinWorker(0);
        using var supervisor = new WorkerSupervisor([lost, new SpawnStandinWorker(1)], coordinate: false);
        lost.Dispose();                                  // the process ended before the bot list
        var watch = Stopwatch.StartNew();
        var result = WorkerReply.FromTool(await supervisor.HandleAsync("spawn_scenario",
            new Dictionary<string, JsonElement> { ["size"] = Json(3) }, default));
        Assert.True(watch.Elapsed.TotalSeconds < 3, $"the lost worker held the start for {watch.Elapsed}");
        Assert.Equal(1, result.Data.GetProperty("sideA").GetProperty("spawned").GetInt32());
        Assert.Equal(1, result.Data.GetProperty("sideA").GetProperty("failed").GetInt32());
        Assert.False(result.Data.TryGetProperty("unanswered", out _));
        // The lost worker is named as such; it is never reported as a worker that was only late.
        Assert.Contains("worker exited", result.Data.GetProperty("failures")[0].GetRawText());
    }

    /// <summary>A cancelled start ends at once (the old per-worker timeout swallowed the cancel).</summary>
    [Fact]
    public async Task A_cancelled_start_ends_at_once()
    {
        var silent = new SpawnStandinWorker(0) { StateDelay = TimeSpan.FromSeconds(30) };
        using var supervisor = new WorkerSupervisor([silent, new SpawnStandinWorker(1)], coordinate: false);
        using var cancel = new CancellationTokenSource(200);
        var watch = Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => supervisor.HandleAsync("spawn_scenario",
            new Dictionary<string, JsonElement> { ["size"] = Json(3) }, cancel.Token));
        Assert.True(watch.Elapsed.TotalSeconds < 2, $"the cancelled start took {watch.Elapsed}");
    }

    /// <summary>Other users of the spawn (bots on their own server) keep their speed: no fixed wait.</summary>
    [Fact]
    public async Task A_quick_start_goes_on_as_soon_as_every_worker_has_answered()
    {
        var workers = new[] { new SpawnStandinWorker(0), new SpawnStandinWorker(1) };
        using var supervisor = new WorkerSupervisor(workers, coordinate: false);
        var watch = Stopwatch.StartNew();
        var result = WorkerReply.FromTool(await supervisor.HandleAsync("spawn_scenario",
            new Dictionary<string, JsonElement> { ["size"] = Json(3) }, default));
        Assert.True(watch.Elapsed.TotalSeconds < 3, $"a quick start took {watch.Elapsed}");
        Assert.False(result.IsError);
        Assert.Equal(2, result.Data.GetProperty("sideA").GetProperty("spawned").GetInt32());
        Assert.False(result.Data.TryGetProperty("unanswered", out _));
    }
}

/// <summary>
/// SW2 — a stand-in bot worker for a start: alive, quick to plan and spawn, and late (or silent)
/// only at the <c>__state</c> list that follows the spawn. Its one bot is a real fleet slot, so the
/// merged counts are the real ones.
/// </summary>
internal sealed class SpawnStandinWorker(int index) : IWorker
{
    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);
    private volatile bool _dead;
    private FleetSlot[] _fleet = [];
    /// <summary>How long the bot list takes: a busy machine, bots at idle priority.</summary>
    internal TimeSpan StateDelay { get; set; }
    public int Index => index;
    public int Pid => 810 + index;
    public bool Alive => !_dead;
    public string? Failure => _dead ? "worker exited" : null;

    public async Task<WorkerReply> CallAsync(string method, JsonElement parameters, CancellationToken ct)
    {
        if (_dead) throw new IOException("worker exited");
        switch (method)
        {
            case "__plan":
                long id = parameters.GetProperty("__fleet_id").GetInt64();
                _fleet = [new FleetSlot(id, $"a:{index}", 0, $"bot-{index}", "active")];
                return new(false, Json(new { sideA = Side(0, 1, 0), sideB = Side(1, 0, 0), slots = _fleet,
                    totals = new[] { new { side = 0, requested = 1 }, new { side = 1, requested = 0 } } }));
            case "spawn_scenario":
                return new(false, Json(new { sideA = Side(0, 1, 1), sideB = Side(1, 0, 0),
                    grants = new[] { new { name = $"bot-{index}", side = 0 } }, failures = Array.Empty<object>() }));
            case "__state":
                if (StateDelay > TimeSpan.Zero) await Task.Delay(StateDelay, ct);
                return new(false, Json(new WorkerState(CoordinationState.Empty,
                    Json(_fleet.Select(s => new { name = s.Name, side = s.Side, status = s.Status, shipId = 7 })), Fleet: _fleet)));
            default: return new(false, Json(true));
        }
    }
    private static object Side(short side, int requested, int spawned) =>
        new { side, requested, spawned, failed = requested - spawned, refilled = 0 };
    public void Dispose() => _dead = true;
}

[Collection("LiveNetwork")]
[Trait("Tier", "Live")]   // whole local matches with real worker processes
public sealed class SW1BotHealthLiveTests(ITestOutputHelper output)
{
    /// <summary>The process is stopped and continued, so the late health reply is a real one.</summary>
    [SkippableFact]
    public async Task A_frozen_worker_is_late_without_a_message_and_a_killed_one_is_reported()
    {
        Require.Artwork();
        Skip.If(OperatingSystem.IsWindows(), "SIGSTOP");
        using var host = await SkirmishHost.StartAsync(new() { TechMode = "unlocked" });
        for (var wait = Stopwatch.StartNew(); host.Stats.ValueKind != JsonValueKind.Object; await Task.Delay(50))
            Assert.True(wait.Elapsed.TotalSeconds < 60);
        int pid = host.BotProcessIds[1];
        double sim = host.SimulationSeconds;
        Signal("STOP");
        try
        {
            for (var watch = Stopwatch.StartNew(); watch.Elapsed.TotalSeconds < 6; await Task.Delay(50))
                Assert.Null(host.Failure);
        }
        finally { Signal("CONT"); }
        for (var watch = Stopwatch.StartNew(); watch.Elapsed.TotalSeconds < 6; await Task.Delay(50))
            Assert.Null(host.Failure);
        Assert.True(host.BotsAlive);
        Assert.True(host.SimulationSeconds > sim + 5);

        using var worker = Process.GetProcessById(pid);
        var killed = Stopwatch.StartNew();
        worker.Kill();
        while (host.Failure is null && killed.Elapsed.TotalSeconds < 30) await Task.Delay(20);
        output.WriteLine($"death reported after {killed.Elapsed.TotalSeconds:F2} s");
        Assert.Equal("A bot worker stopped. Exit and start a new skirmish.", host.Failure);

        void Signal(string name) { using var kill = Process.Start("kill", [$"-{name}", pid.ToString()]); kill.WaitForExit(); }
    }
}
