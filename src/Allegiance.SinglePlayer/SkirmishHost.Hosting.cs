using Allegiance.Core.Model;
using Allegiance.Server;

namespace Allegiance.SinglePlayer;

/// <summary>HO1 — the game's port, or the one friends find it with, belongs to another program.</summary>
public sealed class HostPortException(string message, Exception? inner = null) : IOException(message, inner);
/// <summary>HO1 — the original game's files are not there.</summary>
public sealed class HostArtworkException(string message) : IOException(message);
/// <summary>HO1 — the lobby does not answer or takes no games of players.</summary>
public sealed class HostLobbyException(string message, Exception? inner = null) : IOException(message, inner);

/// <summary>HO1 — a match that ended while this host was running.</summary>
/// <param name="Winner">The side's name; null for a draw.</param>
public sealed record HostedResult(int Match, string? Winner, double Seconds);

/// <summary>HO1 — what somebody who hosts may know about the running game. Reading only.</summary>
public sealed partial class SkirmishHost
{
    private readonly object _hostedGate = new();
    private int _tickCount;
    private double _tickSum, _tickWorst;
    private volatile HostedResult? _lastResult;

    /// <summary>The newest result; null before the first match has ended.</summary>
    public HostedResult? LastResult => _lastResult;
    /// <summary>What the lobby says about this game; null when it is not on the internet.</summary>
    public string? ListingStatus => _internet?.Status;
    /// <summary>Bytes sent to other computers since the start.</summary>
    public long BytesToOthers => _server.BytesToOthers;

    private static void CheckHostedArtwork(string? root)
    {
        string? missing = string.IsNullOrEmpty(root) || !Directory.Exists(root) ? "" : ServerAssetSet.MissingRequired(root).FirstOrDefault();
        if (missing is null) return;
        throw new HostArtworkException("The game's artwork files are missing" + (missing.Length > 0 ? $" ({missing})" : "") + $". Install the full player package, or set {Core.ExternalPaths.ArtworkEnvVar} to their folder.");
    }

    /// <summary>Between boot and the first tick.</summary>
    private void WatchHosted()
    {
        _server.TickMeasured += ms => { lock (_hostedGate) { _tickCount++; _tickSum += ms; _tickWorst = Math.Max(_tickWorst, ms); } };
        _server.MissionDecided = (mission, winner) =>
            _lastResult = new((_lastResult?.Match ?? 0) + 1, mission.Sides.FirstOrDefault(s => s.Id == winner)?.Name, _server.MatchSeconds(mission));
    }

    /// <summary>The server's work per step since the last call, in milliseconds. A step may take 50.</summary>
    internal (double Mean, double Worst) TakeTickCost()
    {
        lock (_hostedGate)
        {
            var cost = (_tickCount == 0 ? 0 : _tickSum / _tickCount, _tickWorst);
            (_tickCount, _tickSum, _tickWorst) = (0, 0, 0);
            return cost;
        }
    }

    internal HostedMatch DescribeMatch() => OnSimulation(server => server.DescribeHostedMatch());
}
