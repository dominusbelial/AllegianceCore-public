using System.Diagnostics;
using Allegiance.Core.Sim;
using Allegiance.Server;

namespace Allegiance.SinglePlayer;

public enum HostPhase { Starting, Running, Stopping, Ended }

/// <summary>HO1 — how hard the computer works for the hosted game: the server and its bots together.</summary>
/// <param name="Cpu">0 to 1 of the whole computer.</param>
/// <param name="StepMs">Mean work of the server per step; a step may take 50 ms.</param>
/// <param name="UploadPerSecond">Bytes to other computers; bots do not count.</param>
public sealed record HostLoad(double Cpu, long MemoryBytes, double StepMs, double WorstStepMs, double UploadPerSecond, double Speed)
{
    public const double StepLimitMs = 50;
    /// <summary>The server slows the game down for everybody before it falls behind.</summary>
    public bool Slowed => Speed is > 0 and < 0.99;
    public string Word => Slowed ? "too much" : StepMs > StepLimitMs * .6 || Cpu > .85 ? "high" : StepMs > StepLimitMs * .3 || Cpu > .5 ? "medium" : "low";
    public string Describe() => FormattableString.Invariant($"{Word}: {Cpu * 100:F0} % of this computer, {MemoryBytes / 1048576.0 / 1024:F1} GB, upload {UploadPerSecond / 1024:F0} KB/s, server step {StepMs:F1} ms (longest {WorstStepMs:F0}) of {StepLimitMs:F0}")
        + (Slowed ? FormattableString.Invariant($", game at {Speed * 100:F0} % speed") : "");
}

/// <summary>HO1 — one moment of a hosted game, for a window or a line of text.</summary>
public sealed record HostStatus(HostPhase Phase, IReadOnlyList<string> Addresses, HostedMatch? Match, HostedResult? LastResult, string? Listing, HostLoad? Load, string? Notice);

/// <summary>HO1 — a game hosted without a player here: started, watched once a second and ended in the background. The start window and
/// <c>--serve</c> both show what <see cref="Status"/> says. After a match the next one starts, as on a dedicated server.</summary>
public sealed class HostedGame
{
    /// <summary>So long the result stays in sight before a host that wants only one match ends.</summary>
    private const double ResultSeconds = 20;
    private readonly CancellationTokenSource _stop = new();
    private readonly bool _stopAfterMatch;
    private volatile HostStatus _status = new(HostPhase.Starting, [], null, null, null, null, null);
    private volatile bool _stopAsked;

    public SkirmishOptions Options { get; }
    public HostStatus Status => _status;
    /// <summary>Ends when everything is closed. Faulted when the game did not start or broke; stopping on request is no fault.</summary>
    public Task Completion { get; }
    public bool StopAsked => _stopAsked;

    private HostedGame(SkirmishOptions options, bool stopAfterMatch, string? artwork)
    {
        if (!options.HostOnly) throw new ArgumentException("This runs games nobody here plays in.", nameof(options));
        (Options, _stopAfterMatch) = (options, stopAfterMatch);
        Completion = Task.Run(() => RunAsync(artwork));
    }

    public static HostedGame Start(SkirmishOptions options, bool stopAfterMatch = false, string? artwork = null) => new(options, stopAfterMatch, artwork);

    /// <summary>Returns at once.</summary>
    public void Stop()
    {
        if (_stopAsked) return;
        _stopAsked = true;
        _stop.Cancel();
    }

    private async Task RunAsync(string? artwork)
    {
        SkirmishHost? host = null;
        try
        {
            host = await SkirmishHost.StartAsync(Options, artwork: artwork, cancellationToken: _stop.Token).ConfigureAwait(false);
            string[] addresses = host.JoinAddresses;
            var load = new LoadMeter(host);
            double resultAt = double.NaN;
            while (!_stop.IsCancellationRequested)
            {
                var match = host.DescribeMatch();
                _status = new(HostPhase.Running, addresses, match, host.LastResult, host.ListingStatus, load.Take(match.Speed), host.Notice);
                if (host.Failure is { } failure)
                {
                    // Ctrl+C in a terminal reaches the bots' program, too, and may reach it first.
                    await Task.Delay(500, CancellationToken.None).ConfigureAwait(false);
                    if (_stopAsked) break;
                    throw new IOException(failure);
                }
                if (_stopAfterMatch && host.LastResult is not null)
                {
                    if (double.IsNaN(resultAt)) resultAt = Environment.TickCount64;
                    else if (Environment.TickCount64 - resultAt > ResultSeconds * 1000) break;
                }
                await Task.Delay(1000, _stop.Token).ConfigureAwait(false);
            }
        }
        catch (Exception) when (_stopAsked) { }   // a start that was called off, too
        finally
        {
            _status = _status with { Phase = HostPhase.Stopping };
            if (host is not null) await host.StopAsync().ConfigureAwait(false);
            _status = _status with { Phase = HostPhase.Ended };
        }
    }

    /// <summary>This program and the bots' programs.</summary>
    private sealed class LoadMeter(SkirmishHost host)
    {
        private readonly Dictionary<int, TimeSpan> _used = [];
        private long _at = Stopwatch.GetTimestamp(), _sent = host.BytesToOthers;
        private bool _first = true;

        public HostLoad Take(double speed)
        {
            double seconds = Math.Max(.001, Stopwatch.GetElapsedTime(_at).TotalSeconds);
            _at = Stopwatch.GetTimestamp();
            double worked = 0;
            long memory = 0;
            foreach (int id in host.BotProcessIds.Append(Environment.ProcessId))
            {
                try
                {
                    using var process = Process.GetProcessById(id);
                    var used = process.TotalProcessorTime;
                    worked += (used - _used.GetValueOrDefault(id, used)).TotalSeconds;
                    _used[id] = used;
                    memory += process.WorkingSet64;
                }
                catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }   // it has just ended
            }
            long sent = host.BytesToOthers;
            var (mean, worst) = host.TakeTickCost();
            var load = new HostLoad(_first ? 0 : Math.Clamp(worked / seconds / Environment.ProcessorCount, 0, 1), memory, mean, worst, _first ? 0 : (sent - _sent) / seconds, speed);
            (_sent, _first) = (sent, false);
            return load;
        }
    }
}
