using Allegiance.Core;
namespace Allegiance.Server;

internal static partial class ServerMain
{
    private static int Main(string[] args) => RunAsync(args);

    /// <summary>
    /// Entry point: split args into --config and `--key value` / `--key=value`
    /// overrides, load the config, then hand control to <see cref="Server"/>.
    /// All of the heavy lifting lives in <see cref="Allegiance.Server.Server"/>
    /// so it can be driven from tests without spawning a process.
    /// </summary>
    public static int RunAsync(string[] args)
    {
        // P619c — from the first byte of process output, route ALL console
        // writes (including Server.Boot's lifecycle lines) through the bounded,
        // queued non-blocking sink so no log line can ever stall the sim thread
        // even when stdout is a slow Docker json-file consumer. Flushed on the
        // way out in the finally below.
        ConsoleLog.Install();
        try
        {
            if (!ServerConfigArguments.TryParse(args, out var configPath, out var overrides, out var error))
            {
                Console.Error.WriteLine(error);
                return 2;
            }

            try
            {
                // P810 — apply a staged self-update BEFORE the world loads (the
                // apply-on-restart step; a failure just logs and keeps the old
                // build). Never runs mid-match: staging only ever happens at
                // game over (Server.ScheduleServerUpdateCheckAtGameOver).
                Allegiance.Update.UpdateApplier.ApplyPendingIfAny(AppContext.BaseDirectory, Console.Out);
                return new Server().RunAsync(configPath, overrides);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"server failed: {e.Message}");
                return 1;
            }
        }
        finally
        {
            // P619c — drain and flush every line already enqueued so no log line
            // is lost on shutdown, and restore the synchronous console.
            ConsoleLog.Shutdown();
        }
    }
}
