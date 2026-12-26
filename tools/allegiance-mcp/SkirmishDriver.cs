using System.Text.Json;

namespace Allegiance.Tools.McpSpawner;

/// <summary>Game-owned headless supervisor. Stdout is a small private protocol; no MCP client required.</summary>
internal static class SkirmishDriver
{
    internal static async Task RunAsync(DriverOptions options, CancellationToken ct)
    {
        if (await Console.In.ReadLineAsync(ct) != "start") throw new IOException("Game ownership handshake missing");
        var counts = options.Skirmish!.Split('/').Select(int.Parse).ToArray();
        using var output = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        using var writes = new SemaphoreSlim(1);
        var observer = new StdioObserver(output, writes);
        // P1114 — the same driver the game can host in-process; this executable
        // keeps its arguments, its stdio protocol and its worker processes.
        await using var host = await SkirmishBotsHost.StartAsync(new SkirmishDriverOptions
        {
            Host = options.Host, Port = options.Port, Workers = options.Workers,
            SideCounts = counts, PaceHome = options.PaceHome, EarlyStrikeDeadline = options.EarlyStrikeDeadline, StartSeed = options.StartSeed, PlayerSide = options.PlayerSide, Transport = options.Transport
        }, observer, focus: null, ct);
        try
        {
            while (await Console.In.ReadLineAsync(ct) is { } line)
            {
                using var message = JsonDocument.Parse(line);
                var root = message.RootElement;
                string? error = null;
                try
                {
                    switch (root.GetProperty("command").GetString())
                    {
                        case "focus": await host.SetFocusAsync(root.GetProperty("sector").ValueKind == JsonValueKind.Null ? null : root.GetProperty("sector").GetInt16(), ct); break;
                        case "pause": await host.PauseAsync(root.GetProperty("paused").GetBoolean(), ct); break;
                        case "seat": await host.ExchangeAsync(root.GetProperty("side").ValueKind == JsonValueKind.Null ? null : root.GetProperty("side").GetInt16(), ct); break;
                        case "command": await host.SetPlayerCommandsAsync(root.GetProperty("value").Deserialize(PlayerCommandJson.Default.PlayerCommand)!, ct); break;   // AC1
                        default: throw new ArgumentException("Unknown command");
                    }
                }
                catch (Exception ex) { error = ex.Message; }
                await observer.SendAsync(new { type = "reply", id = root.GetProperty("id").GetInt64(), error }, ct);
            }
        }
        finally
        {
            // DisposeAsync below releases the worker processes and the pipes.
        }
    }

    /// <summary>The private one-way protocol the game reads on the child's stdout.</summary>
    private sealed class StdioObserver(StreamWriter output, SemaphoreSlim writes) : ISkirmishBotsObserver
    {
        internal async Task SendAsync(object message, CancellationToken ct = default)
        {
            await writes.WaitAsync(ct);
            try { await output.WriteLineAsync(JsonSerializer.Serialize(message)); }
            finally { writes.Release(); }
        }

        public Task ReadyAsync(int[] processIds, JsonElement scenario, CancellationToken ct) =>
            SendAsync(new { type = "ready", pids = processIds, scenario }, ct);

        public Task HealthAsync(SkirmishBotsHealth health, JsonElement stats, int[] processIds, CancellationToken ct) =>
            SendAsync(new { type = "health", healthy = health is SkirmishBotsHealth.Running or SkirmishBotsHealth.Slow,
                state = health.ToString(), stats, pids = processIds }, ct);
    }
}
