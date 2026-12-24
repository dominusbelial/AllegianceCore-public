using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Allegiance.Tools.McpSpawner;

/// <summary>SW1 — what one look at the bots found. Only <see cref="Stopped"/> is final.</summary>
public enum SkirmishBotsHealth
{
    /// <summary>Every worker answered this time.</summary>
    Running,
    /// <summary>A living worker is late. Not a failure; the last known numbers stand in for it.</summary>
    Slow,
    /// <summary>The supervisor is replacing the workers after it lost the server.</summary>
    Recovering,
    /// <summary>A living worker gave no good answer for <see cref="SkirmishBotsHost.AnswerLimit"/>.</summary>
    NotAnswering,
    /// <summary>A worker process, or the driver's own watch over them, has ended.</summary>
    Stopped,
}

internal sealed partial class WorkerSupervisor
{
    /// <summary>One worker's question and its last good answer. A late question stays open: its answer
    /// still counts when it comes, so a machine that needs 5 s for every answer is slow, never silent.</summary>
    private sealed class HealthProbe(IWorker worker)
    {
        internal readonly IWorker Worker = worker;
        internal readonly Stopwatch SinceGoodReply = Stopwatch.StartNew();
        internal readonly Stopwatch Asked = new();
        internal Task<WorkerReply>? Open;
        internal WorkerReply? Last;
        internal double ReplyMs;
        internal bool Late;
    }
    private HealthProbe[] _probes = [];

    /// <summary>Asks every worker for its numbers and waits at most <paramref name="patience"/>.
    /// One caller at a time (the skirmish heartbeat).</summary>
    internal async Task<(SkirmishBotsHealth Health, JsonElement Stats)> ReadHealthAsync(TimeSpan patience, TimeSpan answerLimit, CancellationToken ct)
    {
        // A recovery replaces workers: a new process starts with a new clock.
        var probes = _probes = _workers.Select(w => _probes.FirstOrDefault(p => ReferenceEquals(p.Worker, w)) ?? new(w)).ToArray();
        foreach (var probe in probes)
        {
            if (probe.Open is not null) continue;
            probe.Asked.Restart();
            // An in-process worker answers on the calling thread; the heartbeat must not wait inside it.
            probe.Open = Task.Run(() => SafeCall(probe.Worker, "__perf", EmptyArgs, _stop.Token), CancellationToken.None);
        }
        try { await Task.WhenAll(probes.Select(p => p.Open!)).WaitAsync(patience, ct); }
        catch (TimeoutException) { }
        foreach (var probe in probes)
        {
            probe.Late = true;
            if (!probe.Open!.IsCompleted) continue;
            var reply = await probe.Open;
            probe.Open = null;
            if (reply.IsError) continue;
            (probe.Last, probe.Late, probe.ReplyMs) = (reply, false, probe.Asked.Elapsed.TotalMilliseconds);
            probe.SinceGoodReply.Restart();
        }

        SkirmishBotsHealth health;
        // Under the gate: a recovery sets its flag here before it ends the old processes.
        lock (_gate)
            health = _recovering ? SkirmishBotsHealth.Recovering
                : !Healthy ? SkirmishBotsHealth.Stopped
                : probes.Any(p => p.SinceGoodReply.Elapsed > answerLimit) ? SkirmishBotsHealth.NotAnswering
                : probes.Any(p => p.Late) ? SkirmishBotsHealth.Slow : SkirmishBotsHealth.Running;
        var status = probes.Select(p => (object)new { worker = p.Worker.Index + 1, pid = p.Worker.Pid, status = p.Worker.Alive ? "running" : "lost",
            error = p.Worker.Failure, fleet = WorkerFleetStatus(p.Worker.Index), late = p.Late, replyMs = Math.Round(p.ReplyMs),
            sinceGoodReplyMs = p.SinceGoodReply.ElapsedMilliseconds }).ToArray();
        return (health, PerfReport(probes.Select(p => p.Last ?? new(true, JsonSerializer.SerializeToElement(
            new { error = "worker has not reported yet", worker = p.Worker.Index + 1 }))).ToArray(), status));
    }

    private JsonElement PerfReport(WorkerReply[] replies, object[] status)
    {
        var report = JsonNode.Parse(SupervisorResults.MergePerf(replies, status, LostBots()).GetRawText())!.AsObject();
        report["fleet"] = JsonSerializer.SerializeToNode(FleetStatus());
        return JsonSerializer.SerializeToElement(report);
    }
}
