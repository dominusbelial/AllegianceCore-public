using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using Allegiance.Core;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Allegiance.Tools.McpSpawner;


internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        DriverOptions options;
        try { options = DriverOptions.Parse(args); }
        catch (ArgumentException ex) { Console.Error.WriteLine(ex.Message); return 2; }
        // MCP and private worker RPC use raw stdout. All bot diagnostics use stderr.
        Console.SetOut(Console.Error);
        BotLogonIdentity.FilePath = options.LogonFile;
        ConsoleLog.Verbose = Environment.GetEnvironmentVariable("ALLEGIANCE_MCP_VERBOSE") == "1";
        ConsoleLog.Install();
        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
        using var term = OperatingSystem.IsWindows() ? null : PosixSignalRegistration.Create(PosixSignal.SIGTERM, ctx => { ctx.Cancel = true; stop.Cancel(); });
        using var interrupt = OperatingSystem.IsWindows() ? null : PosixSignalRegistration.Create(PosixSignal.SIGINT, ctx => { ctx.Cancel = true; stop.Cancel(); });
        try
        {
            if (options.Parent is { } ownerPid && options.Worker is null)
                ProcessLifetime.WatchOwner(ownerPid, stop.Token);
            if (options.BackfillSeats is not null || options.HumansVsAi is not null)
            {
                if (options.HumansVsAi is not null) BotLogonSecret.RequireBotLogin(Environment.GetEnvironmentVariable);
                using var manager = new BotManager(options.Host, options.Port, backfill: true, clientVersion: options.ClientVersion, transport: options.Transport, humansVsAi: options.HumansVsAi);
                manager.SustainableRaidEnabled = options.SustainableRaid;
                var driver = options.HumansVsAi is { } mode ? new BackfillDriver(manager, mode)
                    : new BackfillDriver(manager, options.BackfillSeats!.Value, options.BotNames);
                await driver.RunAsync(stop.Token);
            }
            else if (options.Skirmish is not null)
            {
                Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.Idle;
                await SkirmishDriver.RunAsync(options, stop.Token);
            }
            else if (options.Worker is { } partition)
            {
                Console.Error.WriteLine($"allegiance-mcp worker {partition.Index + 1}/{partition.Count}: gc = {(GCSettings.IsServerGC ? "server" : "workstation")}; pid = {Environment.ProcessId}");
                if (options.Parent is { } parent)
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            using var owner = Process.GetProcessById(parent);
                            await owner.WaitForExitAsync(stop.Token);
                        }
                        catch (ArgumentException) { } // parent already exited
                        catch (OperationCanceledException) { return; }
                        Process.GetCurrentProcess().Kill();
                    });
                using var manager = new BotManager(options.Host, options.Port, partition, transport: options.Transport);
                await ProcessWorker.ServeAsync(manager, stop.Token);
            }
            else
            {
                using var supervisor = await WorkerSupervisor.StartAsync(options.Host, options.Port, options.Workers, stop.Token, recoveryDeadlineSeconds: options.RecoveryDeadlineSeconds, transport: options.Transport);
                EventHandler exit = (_, _) => supervisor.Dispose();
                AppDomain.CurrentDomain.ProcessExit += exit;
                try
                {
                    Console.Error.WriteLine($"allegiance-mcp supervisor: pid = {Environment.ProcessId}; workers = {options.Workers}; server = {options.Host}:{options.Port}");
                    await ServeMcpAsync(supervisor.HandleAsync, stop.Token, supervisor: true);
                }
                finally { AppDomain.CurrentDomain.ProcessExit -= exit; }
            }
            return 0;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { return 0; }
        catch (Exception ex) { Console.Error.WriteLine($"allegiance-mcp: startup/transport failed: {ex.Message}"); return 1; }
    }

    private static async Task ServeMcpAsync(Func<string, IDictionary<string, System.Text.Json.JsonElement>?, CancellationToken, Task<CallToolResult>> handle, CancellationToken ct, bool supervisor = false)
    {
        var options = new McpServerOptions
        {
            ServerInfo = new() { Name = "allegiance-mcp", Version = "0.1.0" },
            Capabilities = new() { Tools = new() },
            Handlers = new McpServerHandlers
            {
                ListToolsHandler = (_, _) => ValueTask.FromResult(new ListToolsResult { Tools = McpTools.Definitions(supervisor).ToList() }),
                CallToolHandler = async (ctx, token) => await handle(ctx.Params.Name, ctx.Params.Arguments, token),
            },
        };
        await using var server = McpServer.Create(new StdioServerTransport(options, loggerFactory: null), options, loggerFactory: null, serviceProvider: null);
        await server.RunAsync(ct);
    }
}
