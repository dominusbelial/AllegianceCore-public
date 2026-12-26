using System.Text.Json;

namespace Allegiance.Tools.McpSpawner;

/// <summary>
/// P1114 — one worker's request dispatch, independent of how the worker is
/// hosted: <see cref="ProcessWorker"/> speaks it over its private JSON-RPC pipe,
/// and <see cref="InProcessWorker"/> calls it directly inside the game process.
/// </summary>
internal static class WorkerServer
{
    internal static async Task<WorkerReply> CallAsync(BotManager manager, SemaphoreSlim tools, string method, JsonElement args, CancellationToken ct)
    {
        switch (method)
        {
            case "__focus": manager.SetFocusSector(args.ValueKind == JsonValueKind.Null ? null : args.GetInt16()); return new(false, JsonSerializer.SerializeToElement(true, BotFocusJson.Default.Boolean));
            case "__human_side": manager.SetHumanCommandSide(args.ValueKind == JsonValueKind.Null ? null : args.GetInt16()); return new(false, JsonSerializer.SerializeToElement(true, BotFocusJson.Default.Boolean));
            case "__player_commands": manager.SetPlayerCommands(args.Deserialize(PlayerCommandJson.Default.PlayerCommand)!); return new(false, JsonSerializer.SerializeToElement(true, BotFocusJson.Default.Boolean));   // AC1
            case "__pause": manager.SetPaused(args.GetBoolean()); return new(false, JsonSerializer.SerializeToElement(true));
            case "__ping": return new(false, JsonSerializer.SerializeToElement(new { pid = Environment.ProcessId }));
            case "__hold": manager.HoldCoordination(args.GetBoolean()); return new(false, JsonSerializer.SerializeToElement(true));
            case "__decisions": manager.SetCoordination(args.Deserialize<CoordinationDecisions>()!); return new(false, JsonSerializer.SerializeToElement(true));
            case "__state":
                return new(false, JsonSerializer.SerializeToElement(manager.WorkerSnapshot(WorkerReply.FromTool(McpTools.Handle("list_active_bots", null, manager)).Data)));
            case "list_active_bots":
                return WorkerReply.FromTool(McpTools.Handle(method, args.Deserialize<Dictionary<string, JsonElement>>(), manager));
            case "__perf":
                var report = WorkerReply.FromTool(McpTools.Handle("get_perf_stats", args.Deserialize<Dictionary<string, JsonElement>>(), manager));
                string? filter = args.TryGetProperty("bot", out var bot) && bot.ValueKind == JsonValueKind.String ? bot.GetString() : null;
                var fleet = manager.ScenarioSlots();
                int active = fleet.Count(s => s.Status == "active");
                return new(report.IsError, JsonSerializer.SerializeToElement(new { Report = report.Data, Cadence = manager.CadenceSamples(filter),
                    Fleet = new { requested = fleet.Length, active, recovering = 0, failed = fleet.Length - active } }));
            default:
                await tools.WaitAsync(ct);
                try
                {
                    manager.PlanOnly = method == "__plan";
                    return WorkerReply.FromTool(McpTools.Handle(manager.PlanOnly ? "spawn_scenario" : method, args.Deserialize<Dictionary<string, JsonElement>>(), manager));
                }
                finally { manager.PlanOnly = false; tools.Release(); }
        }
    }
}

/// <summary>
/// P1114 — the single worker of an in-process driver. It owns one
/// <see cref="BotManager"/> on threads inside the game process; there is no child
/// process, pipe or pid to report, and <see cref="Dispose"/> joins the manager's
/// loops and closes its sockets.
/// </summary>
internal sealed class InProcessWorker : IWorker
{
    private readonly BotManager _manager;
    private readonly SemaphoreSlim _tools = new(1);
    private int _disposed;
    public int Index => 0;
    public int Pid => Environment.ProcessId;
    public bool Alive => Volatile.Read(ref _disposed) == 0;
    public string? Failure => null;

    internal InProcessWorker(BotManager manager)
    {
        ArgumentNullException.ThrowIfNull(manager);
        _manager = manager;
    }

    public Task<WorkerReply> CallAsync(string method, JsonElement parameters, CancellationToken ct)
    {
        if (!Alive) throw new IOException("worker stopped");
        return WorkerServer.CallAsync(_manager, _tools, method, parameters, ct);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _manager.Dispose();
    }
}
