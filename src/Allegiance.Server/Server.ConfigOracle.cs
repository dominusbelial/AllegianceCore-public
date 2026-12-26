using Allegiance.Core.Transport;

namespace Allegiance.Server;

public sealed partial class Server
{
    // Test-only sizing input. Null retains the production CPU/calibration behavior.
    internal int? ConfigProcessorCountOverride;

    /// <summary>Run the real corpus-independent boot resolvers. The oracle runs in a
    /// disposable process: some legacy resolvers set transport statics and profiler labels.
    /// No assets, timers, publisher, update feed, journal or sockets are opened.</summary>
    internal Dictionary<string, object?> ResolveConfigForOracle(ServerConfig config, int cpus)
    {
        _config = config;
        ConfigProcessorCountOverride = cpus;
        config.Bots.ApplyEnvironment(Environment.GetEnvironmentVariable("ALLEGIANCE_BOTS_CIV_STRATEGY"));
        config.ApplyDuplicateLogonEnvironment(Environment.GetEnvironmentVariable("ALLEGIANCE_ALWAYS_REFUSE_DUPLICATE_LOGONS"));
        config.ApplyMinimumClientVersionEnvironment(Environment.GetEnvironmentVariable("ALLEGIANCE_MINIMUM_CLIENT_VERSION"));
        config.WebSocket.Validate();
        foreach (var game in config.Games) { game.ZombieMode?.Validate(); game.ValidateRuleset(listed: config.Lobby is not null); }
        ValidateHumansVsAi();
        config.ResolveShowcaseMode();
        ResolveBroadcastSnapshot();
        TestUpdateCadenceClock = () => 0;
        InitUpdateCadence();
        _ = config.Sim.CrowdingEnabled;
        var live = config.LiveSettings ?? new LiveSettingsConfig();
        if (live.AutoNextMatch is { } next && (!double.IsFinite(next.IntermissionSeconds) || next.IntermissionSeconds < 0 || next.IntermissionSeconds > 3600))
            throw new InvalidDataException("liveSettings.autoNextMatch.intermissionSeconds must be finite and in [0, 3600]");
        CheckFinalExplosion(live);
        var endurance = ResolveLifepodEnduranceOverride(live);
        InitTimeScale();
        ResolvePoolSizing();
        ResolveBroadcastParallelBuild();
        ResolveShipStatusChangeGate();
        ResolveGunfireBatch();
        ResolveFireAudienceCull();
        ResolveTransportMode();
        ResolveShipUpdateModel();
        ResolveReconnectGrace();
        ResolveCredentialGuessLimits();
        ResolveNativeBroadcastOrder();
        config.Discovery?.Validate();
        config.Updates?.Validate();
        Allegiance.Core.Strategy.CivExecutionPlan.ValidateCoverageShare(config.Bots.CivStrategyCoverageShare);
        var profiler = ResolveProfilerConfig(config.Profiler);
        var (protocol, udpPort) = ResolveTransportProtocol();
        var (journalEnabled, journalPath) = InboundJournal.ResolveSwitch(config.Journal, Environment.GetEnvironmentVariable("ALLEGIANCE_INBOUND_JOURNAL"));
        string? receiveEnv = Environment.GetEnvironmentVariable("ALLEGIANCE_RECEIVE_DECOUPLE");
        bool decouple = !string.IsNullOrWhiteSpace(receiveEnv)
            ? receiveEnv == "1" || receiveEnv.Equals("true", StringComparison.OrdinalIgnoreCase) : config.Receive?.Decouple ?? false;
        var result = new Dictionary<string, object?>
        {
            ["profiler.enabled"] = profiler.Enabled,
            ["profiler.reportIntervalSeconds"] = Math.Max(1, profiler.Interval),
            ["profiler.csvPath"] = profiler.Csv,
            ["profiler.slowTickCapture"] = profiler.SlowCapture,
            ["profiler.slowTickMs"] = profiler.SlowMs,
            ["profiler.broadcastBudget"] = ResolveBroadcastBudgetFlag(config.Profiler?.BroadcastBudget ?? false, Environment.GetEnvironmentVariable("ALLEGIANCE_BROADCAST_TELEMETRY")),
            ["transport.protocol"] = protocol,
            ["transport.udpPort"] = udpPort,
            ["broadcast.minUpdateHz"] = _minUpdateHz,
            ["broadcast.tier1Hz"] = _tier1Hz,
            ["broadcast.tier2Hz"] = _tier2Hz,
            ["broadcast.engagementRange"] = _engagementRange,
            ["broadcast.midDistanceRange"] = _midDistanceRange,
            ["broadcast.parallelBuild"] = _broadcastParallelBuild,
            ["broadcast.maxDegreeOfParallelism"] = _broadcastMaxParallelism,
            ["broadcast.immutableSnapshot"] = _broadcastSnapshotEnabled,
            ["broadcast.encodeOnce"] = _broadcastEncodeOnceEnabled,
            ["broadcast.pendingStreamIndex"] = _broadcastPendingStreamIndex,
            ["broadcast.interestTiers"] = _broadcastInterestTiersEnabled,
            ["broadcast.shipStatusChangeGate"] = _broadcastShipStatusChangeGate,
            ["broadcast.gunfireBatch"] = _broadcastGunfireBatch,
            ["broadcast.fireAudienceCull"] = _broadcastFireAudienceCull,
            ["broadcast.shipUpdateModel"] = _shipUpdateModel,
            ["transport.mode"] = _poolSizing.TransportName,
            ["transport.poolWorkers"] = _transportPoolWorkers,
            ["transport.humanGraceSeconds"] = TcpTransport.HumanGraceTimeout.TotalSeconds,
            ["transport.reliableOneShot"] = _reliableOneShot,
            ["transport.maxConnections"] = TcpTransport.MaxConnections,
            ["transport.maxConnectionsPerIp"] = TcpTransport.MaxConnectionsPerIp,
            ["transport.maxPendingHandshake"] = TcpTransport.MaxPendingHandshake,
            ["transport.maxFrameBytes"] = TcpTransport.ServerInboundMaxFrame,
            ["transport.dataFrameReadTimeoutSeconds"] = TcpTransport.DataFrameReadTimeout.TotalSeconds,
            ["transport.dataLinkIdleTimeoutSeconds"] = TcpTransport.DataLinkIdleTimeout.TotalSeconds,
            ["transport.preLogonTimeoutSeconds"] = _preLogonTimeoutSeconds,
            ["transport.chatBudgetMax"] = _chatBudgetMax,
            ["transport.chatBudgetCost"] = _chatBudgetCost,
            ["transport.chatBudgetRefillPerTick"] = _chatBudgetRefillPerTick,
            ["hostProfile"] = PoolSizing.ProfileName(_poolSizing.Profile),
            ["expectedPlayers"] = _poolSizing.Players,
            ["sizing.cores"] = _poolSizing.Cores,
            ["sizing.reservedCores"] = _poolSizing.ReservedCores,
            ["sim.nativeGotoPlan"] = config.Sim.ResolveNativeGotoPlan(),
            ["sim.nativeBroadcastOrder"] = _nativeBroadcastOrder,
            ["liveSettings.timeScale"] = _timeScale,
            ["liveSettings.lifepodEnduranceSeconds"] = endurance,
            ["minimumClientVersion"] = config.ResolveMinimumClientVersion(),
            ["receive.decouple"] = decouple,
            ["journal.enabled"] = journalEnabled,
            ["journal.path"] = journalPath,
        };
        // Use the selected override rather than the sizing recommendation for transport mode.
        result["transport.mode"] = _transportMode == TransportMode.Pool ? "pool" : "thread-per-peer";
        foreach (var game in config.Games.Select((g, i) => (g, i)))
        {
            result[$"games[{game.i}].resolvedGoals"] = game.g.ResolveGoals(config.Showcase.MapRotation is null);
            _ = game.g.ResolveTechBitOverrides();
            game.g.Treasure.Validate();
        }
        // Nullable enabled sections are resolved with the exact boot fallbacks.
        result["discovery"] = config.Discovery ?? new DiscoveryConfig();
        result["credentialGuessLimits"] = _credentialLimits;
        return result;
    }
}
