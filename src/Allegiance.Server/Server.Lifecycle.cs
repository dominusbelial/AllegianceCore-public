using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using Allegiance.Core;
using Allegiance.Core.Content;
using Allegiance.Core.Collision;
using Allegiance.Core.MapGen;
using Allegiance.Core.Model;
using Allegiance.Core.Profiling;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
// Disambiguate the LoadoutChange KIND enum (Sim) from the Allegiance.Core.Wire.LoadoutChange
// codec — both are in scope here; the enum is the natural meaning in the
// gameplay broadcast handler, the wire codec is reached as Allegiance.Core.Wire.LoadoutChange.
using LoadoutChange = Allegiance.Core.Sim.LoadoutChange;

namespace Allegiance.Server;

/// <summary>
/// Boot, tick loop, shutdown and connection-lifecycle members of <see cref="Server"/>
/// (P327 stage-1 split from <c>Server.cs</c>). Partial class — shares the <c>Server</c>
/// type, so private field/method access across the split files is unaffected.
/// </summary>
public sealed partial class Server
{
    // P324 (M4) — a side whose seated-peer set changed (a peer joined) must
    // receive an immediate per-side object sync rather than waiting for the
    // every-10 cadence tick. Populated by the seating path (TryJoinSide).
    private void MarkObjectSyncDirty(short sideId) => _objectSyncDirtySides.Add(sideId);

    // Both orientation axes are needed: a pure roll leaves Forward unchanged.
    internal readonly record struct BroadcastPose(Vector3 Position, Vector3 Forward, Vector3 Up,
        float ShieldFraction, bool Mining, bool EverBroadcast);

    /// <summary>A peer-owned ship: the <see cref="Ship"/>, the
    /// <see cref="Sector"/> it lives in, its last-broadcast position
    /// (the dirtiness watermark for the SINGLE_SHIP_UPDATE broadcast), and
    /// (P193) the peer's in-memory, connection-lifetime-only
    /// <see cref="PlayerScore"/>. A fresh <see cref="PlayerScore"/> is
    /// allocated when the <c>LiveShip</c> is created at logon and discarded
    /// with it on disconnect — the record's lifecycle <em>is</em> the
    /// PlayerScore's lifetime, so non-persistence is structural rather than an
    /// extra bookkeeping rule.</summary>
    internal sealed record LiveShip(Ship Ship, Sector Sector, PlayerScore PlayerScore, PlayerWallet Wallet,
        double ConnectSimTime = 0, uint ResumeToken = 0)
    {
        internal BroadcastPose LastBroadcast { get; set; } = new(Ship.Position, Ship.Orientation.GetForward(),
            Ship.Orientation.GetUp(), Ship.ShieldFraction, Mining: false, EverBroadcast: false);

        // CFSPlayer::m_lastSide survives Reset(false), fsship.h:434-446.
        public short LastSideId { get; set; } = Ship.SideId is >= 0 ? Ship.SideId.Value : SideTeamLobby;
    }

    /// <summary>
    /// Load the config file, then <see cref="Boot(ServerConfig)"/>.
    /// </summary>
    public void Boot(string configPath, IReadOnlyList<(string Key, string Value)> cliOverrides) =>
        Boot(ServerConfigLoader.Load(configPath, cliOverrides));

    /// <summary>
    /// Boot in the strict order dictated by the reference engine (MISSION_INIT.md
    /// §4): static core first, then sides / sectors, then the tick. Stubbed step
    /// 5 logs the deferred core download list; rank and map catalogs load normally.
    /// </summary>
    public void Boot(ServerConfig config)
    {
        _shutdown = false;
        _config = config;
        if (_config.PlayLog is null) throw new InvalidDataException("playLog must be an object");
        _config.PlayLog.Validate();
        InitializeConsole();
        _config.Bots.ApplyEnvironment(Environment.GetEnvironmentVariable("ALLEGIANCE_BOTS_CIV_STRATEGY"));
        Console.WriteLine($"[boot] bots.civStrategy = {_config.Bots.CivStrategy.ToString().ToLowerInvariant()} ({(_config.Bots.CivStrategy ? "commander/fleet experiment" : "observation only")})");
        _config.ApplyDuplicateLogonEnvironment(Environment.GetEnvironmentVariable("ALLEGIANCE_ALWAYS_REFUSE_DUPLICATE_LOGONS"));
        _config.ApplyMinimumClientVersionEnvironment(Environment.GetEnvironmentVariable("ALLEGIANCE_MINIMUM_CLIENT_VERSION"));
        ValidateIdentityConfiguration();
        _config.WebSocket.Validate();
        foreach (var game in _config.Games) { game.ZombieMode?.Validate(); game.ValidateRuleset(listed: _config.Lobby is not null); }
        ValidateHumansVsAi();
        _rand = SimulationRandom ?? (config.BenchmarkSeed is { } seed ? new Random(seed) : new Random());
        _config.ResolveShowcaseMode();
        // Preserve corpus-independent broadcast validation. Its profiler callback
        // only requests a deferred flush; it never reads the not-yet-bound host.
        ResolveBroadcastSnapshot();
        InitUpdateCadence();
        // A mistyped mode fails here, before the artwork check and any transport.
        _ = _config.Sim.CrowdingEnabled;
        // Civ/plan rejection precedes host-reading profiler callbacks and transport.
        ValidatePaths();
        LoadStaticMapCatalog();
        var startupCore = LoadCore();
        ValidateMapRotation(startupCore);
        ResolveZombieMode(startupCore);
        ResolvePartDamage(startupCore);
        ResolveGameTerms(startupCore);
        foreach (var game in _config.Games) PrimeShowcasePlans(startupCore, game);
        Console.WriteLine(FormattableString.Invariant($"[boot] showcase.researchTimeScale = {_config.Showcase.ResearchTimeScale}"));
        Console.WriteLine($"[boot] showcase.techMode = {_config.Showcase.TechMode}; incomeMultiplier={_config.Showcase.IncomeMultiplier}; researchCommander={(_config.Showcase.TechMode == "research" ? "on" : "per-plan")}");
        bool crowdingEnabled = _config.Sim.CrowdingEnabled; // validate before binding/listening
        Console.WriteLine($"[boot] sim.crowdingPenalty = {(crowdingEnabled ? "native" : "off")}");
        _period = _config.UpdatesPerSecond > 0 ? 1.0 / _config.UpdatesPerSecond : 0.05;
        _simNow = 0.0;
        CheckFinalExplosion(_config.LiveSettings);
        var next = _config.LiveSettings?.AutoNextMatch;
        if (next is not null && (!double.IsFinite(next.IntermissionSeconds) || next.IntermissionSeconds < 0
            || next.IntermissionSeconds > 3600))
            throw new InvalidDataException("liveSettings.autoNextMatch.intermissionSeconds must be finite and in [0, 3600]");
        ConsoleLog.Verbose = _config.ConsoleVerbose;   // P318: gate the high-frequency per-tick lines

        // P594 — the P591b/P591c warp re-entry guard is a NON-NATIVE QoL safety
        // net, OPT-IN and OFF by default. Only arm it (and banner LOUDLY) when
        // the operator explicitly opts in via the config flag / CLI switch; a
        // default config (flag absent or false) leaves it off, matching native.
        bool? warpReEntryGuard = _config.WarpReEntryGuard;
        Sector.WarpReEntryGuardEnabled = warpReEntryGuard ?? false;
        if (warpReEntryGuard == true)
            Console.WriteLine("[boot] *** NON-NATIVE WARP RE-ENTRY GUARD ARMED (warpReEntryGuard=true) — P591b/QoL safety net; " +
                              "NOT native behaviour (native relies on its GotoPlan exit push). Off by default ***");

        // P378 — resolve the live-settings lifepod endurance override and log
        // the debug-mode state LOUDLY at boot so it is never silently left on.
        // Coalesce a null section (absent `liveSettings` key — STJ leaves an
        // absent init property null) to an all-defaults section.
        var live = _config.LiveSettings ?? new LiveSettingsConfig();
        _lifepodEnduranceOverrideSeconds = ResolveLifepodEnduranceOverride(live);
        if (live.DebugMode)
            Console.WriteLine("[boot] *** DEBUG MODE ACTIVE (liveSettings.debugMode=true) — lifepod oxygen endurance " +
                              $"= {_lifepodEnduranceOverrideSeconds:0.##}s (30-min testing window; explicit liveSettings.lifepodEnduranceSeconds wins) ***");
        else if (_lifepodEnduranceOverrideSeconds is { } ovr)
            Console.WriteLine($"[boot] liveSettings.lifepodEnduranceSeconds = {ovr:0.##}s — lifepod oxygen endurance overridden (debug mode off)");

        // P612 — resolve the admin-only sim time scale (cinematic slow motion) and
        // log it at boot (the profiler header reprints it each window).
        InitTimeScale();

        // P473 — a test-harness economy grant is a port extension (native has no
        // money/tech cheat) that must never be silently on: banner it LOUDLY at
        // boot so it is visible in the very first lines of a live-test server.
        if (live.TestHarness is { Enabled: true } th)
            Console.WriteLine("[boot] *** TEST-HARNESS ECONOMY GRANT ACTIVE (liveSettings.testHarness.enabled=true) *** "
                              + $"prefix '{th.CharacterNamePrefix}' money={th.Money} ignoreTechGate={th.IgnoreTechGate} "
                              + "— requires matching prefix AND configured bearer (or verified loopback when unset) ***");

        // P509 — the test-unlock grant is a port extension (native has no
        // "unlock all", see TestUnlockConfig) that must never be silently on:
        // banner it LOUDLY at boot. States the buyability-only scope explicitly
        // so nobody mistakes it for a stat-modifying cheat.
        if (live.TestUnlock is { Enabled: true } tu)
            Console.WriteLine("[boot] *** TEST UNLOCK ACTIVE (liveSettings.testUnlock.enabled=true) *** "
                              + $"allTech={tu.AllTech} money={tu.Money} — every side gets the required-tech union + every wallet gets money at seat; "
                              + "buyability ONLY (no development completed, flight/combat stats UNMODIFIED; P470 drone gate + P488 IsObsolete still apply) ***");

        // P554 — the privileged admin-cheat hook is a port extension (native has
        // no teleport/relocate cheat; DoCheatCode's tokens are FedSrv.CPP:2822-
        // 3022) that must never be silently on: banner it LOUDLY at boot. A
        // default config (no adminCheats section) prints nothing and no chat
        // line is ever interpreted as a cheat. P602 — because this server always
        // binds 0.0.0.0 (all interfaces, never loopback-only), enabling admin
        // cheats also appends the loud never-enable-on-a-public-server warning.
        var adminCheatWarning = Server.AdminCheatBootWarning(live.AdminCheats, boundToLoopbackOnly: false);
        if (adminCheatWarning is not null)
            Console.WriteLine(adminCheatWarning);

        // P600 — the per-tick profiler. OFF by default. A `profiler` config
        // section (or the ALLEGIANCE_TICK_PROFILER env var) turns it on; banner
        // it loudly so a measurement run is never mistaken for an uninstrumented
        // one. The env var is a convenience so a live run can profile without
        // editing a config file: "1"/"true" enables (log-only), "0"/"false"
        // forces off, and any other value is treated as the CSV output path.
        ApplyProfilerConfig(config.Profiler);
        // P983 — the broadcast byte/update-age diagnostic (profiler.broadcastBudget,
        // default off). Initialised after the profiler so the boot line can say
        // whether the periodic report will actually run.
        InitBroadcastTelemetry();
        if (TickProfiler.Instance is not null && config.Profiler?.SchedulingMetrics != false)
            _threadPoolTelemetry = new ThreadPoolTelemetry();
        if (TickProfiler.Instance is { } profiler)
            Console.WriteLine("[boot] *** TICK PROFILER ACTIVE (profiler.enabled=true) — per-subsystem + per-sector per-tick timing, "
                              + $"report every {profiler.ReportIntervalSeconds}s"
                              + (profiler.CsvPath is { Length: > 0 } ? $" → CSV {profiler.CsvPath}" : "")
                              + (TickProfiler.SlowTickCaptureActive ? "; slow-tick capture ON" : "")
                              + "; overhead negligible when off ***");

        // P889 — resolve the one sizing decision (cores × expected players ×
        // dedicated/shared host profile) BEFORE the two switchable pool
        // resolvers. It replaces the old independent "cores-1 build, cores
        // send workers" defaults and prints the resolved sizes + why at boot.
        ResolvePoolSizing();

        // P603 — resolve the parallel per-peer broadcast build from config +
        // the ALLEGIANCE_BROADCAST_PARALLEL_BUILD env var (env wins), clamp the
        // degree of parallelism, and PRINT the active value so every server run
        // is labelled (and a measurement run is never mistaken for an
        // uninstrumented one). A default boot takes the P889 sizing resolver
        // (parallel at the rig's player counts, serial for a small game); an
        // explicit false/0 still selects the original serial byte-for-byte path.
        ResolveBroadcastParallelBuild();

        // P991 — resolve broadcast.shipStatusChangeGate (default ON since
        // 2026-11-10) from config + ALLEGIANCE_BROADCAST_SHIP_STATUS_CHANGE_GATE
        // (env wins) and print it, so every rig run is labelled. OFF = the
        // pre-P991 three periodic SHIP_STATUS refreshes, byte-for-byte.
        ResolveShipStatusChangeGate();
        ResolveGunfireBatch();

        // P993 — resolve broadcast.fireAudienceCull (default OFF) from config +
        // ALLEGIANCE_BROADCAST_FIRE_AUDIENCE_CULL (env wins) and print it, so
        // every rig run is labelled. OFF = today's PROJECTILE_INSTANCE(12)
        // audience and dependency, byte-for-byte.
        ResolveFireAudienceCull();

        // P605 — resolve the transport's send-draining mode (pool default since
        // P887, thread-per-peer via an explicit override) from transport.mode
        // config + the ALLEGIANCE_TRANSPORT_MODE env var, print it at boot, and
        // stamp it into the profiler report header.
        ResolveTransportMode();

        // P604 — resolve the ship-state update model ("native" default since
        // P887, "port" via an explicit override) from broadcast.shipUpdateModel
        // config + the ALLEGIANCE_SHIP_UPDATE_MODEL env var, print it at boot,
        // and stamp it into the profiler report header.
        ResolveShipUpdateModel();

        // P813c (EXPERIMENTAL) — resolve the reconnect grace (config
        // `reconnect` section or the CLI switches), validate it and PRINT the
        // active value so every 200v200 A/B run is labelled. Default OFF =
        // native immediate removal, today's behaviour untouched.
        ResolveReconnectGrace();

        // P1022 (R1 F7) — resolve `credentialGuessLimits` (default ON) and print
        // the active guessing limits: 3 failures close the connection, 5 per
        // source address in the window start a doubling back-off. Deliberate
        // port hardening — native answers a wrong password/secret at once.
        ResolveCredentialGuessLimits();

        // P667 — the intra-sector parallel sim (sim.parallelSectorCells) and the
        // P835 spotter-cache flag (sim.visibilitySpotterCache) were REMOVED in
        // P858: the 200v200 rig A/B (2026-10-27) showed no gain over control for
        // either, and the house rule drops experimental flags that don't earn
        // their place. The visibility sweep's last-spotter short-circuit itself
        // stays — unconditional, exactly as native runs it (FedSrv.CPP:10896-10903)
        // — because the recorded spotter identity is wire-observable; see
        // docs/reports/P858_DROP_REJECTED_FLAGS.md.
        ResolveNativeBroadcastOrder();

        // P619 — log the ACTIVE garbage collector (server vs workstation, and
        // concurrent vs batch) so a measurement run is attributable: a server that
        // somehow falls back to workstation GC (e.g. a runtime config or a host
        // env override) is visible in the boot banner, not silently assumed.
        LogGcMode();

        ValidatePaths();
        var core = startupCore;       // checklist item 4
        _core = core;                                // P439: retain for game-over mission rebuild
        StubFileLists();                             // checklist item 5 (core downloads only)
        _rankTable = LoadRankTable();                // P130: real rank list from <artPath>/ranks.txt
        BindHostAndTransport();                      // checklist items 3 & 6
        OpenCaptureIfEnabled();                      // optional --capture (off by default)
        if (_config.PlayLog.Enabled) _playLog = new PlayLogWriter(_config.PlayLog);
        _hitLocationLog = HitLocationLog.Open(_config.HitLocationLog, () => TickIndex);
        OpenMovementReport();
        OpenBattleLog();                             // SB1 — opt-in (off by default)
        var missions = InstantiateGames(core);       // checklist item 8
        _missions = missions;
        // P382 — spawn each side's initial miner drones (docked at home) once
        // _missions is assigned: SpawnNpcShip's ship-id allocator walks
        // _missions (AllocateShipId → IsShipIdLive), which is still null while
        // InstantiateGames is building the batch. NOT gated on debugMode —
        // native spawns initial miners for every mission (fsmission.cpp:2196-
        // 2217). <see cref="SpawnInitialMinersAtBoot"/> is a test-facing opt-out
        // (default ON — real games unaffected): narrowly-scoped live fixtures
        // that spawn their own NPCs into a pristine arena turn it off so a
        // wandering initial miner doesn't perturb their precise assertions.
        // Debug mode's synthetic Omega/Plato garrisons already exist
        // (ApplyDebugTestTopology ran during InstantiateGames), so
        // SpawnInitialMiners' debug-aware home resolution finds them.
        if (SpawnInitialMinersAtBoot)
            foreach (var mission in missions)
                SpawnInitialMiners(mission);
        // P387 — in debug mode, auto-start every mission at boot so the sim
        // runs immediately with NO human player required. The P180/P188
        // ready-up hold leaves a fresh mission NotStarted, and Mission.Update
        // early-returns on NotStarted (Mission.cs:562-566) — the whole sim is
        // frozen. The mission only leaves NotStarted via TryAutoStart, which
        // is called solely from RecomputeSideReady (a player joining/readying,
        // Server.Lobby.cs:324) — so a boot with no player leaves P379/P381/
        // P382's docked-at-boot NPC miners auto-undocked (RunNpcAutoLaunch is
        // NOT stage-gated) but never ticking: no DecideMiningOrSelling, no
        // first warp, for however long the server sits playerless (observed
        // ~26 min, ending only when a peer connected and started the mission,
        // which unblocked BOTH sides' ships ~1 min later). Debug mode's whole
        // purpose is unattended autonomous test runs (P379 synthetic garrisons,
        // P382 spawned-at-boot miners, P381 auto-launch), so start the mission
        // at boot. TryAutoStart passes vacuously with no occupied sides
        // (IsAllOccupiedSidesReady finds no unready occupied side to veto), so
        // the 15 s briefing countdown begins immediately; the sim ticks during
        // Starting too, so the miners decide right away. Production (debugMode
        // off) behavior is untouched — it still awaits player ready-up.
        if (live.DebugMode)
        {
            Console.WriteLine("[boot] DEBUG MODE ACTIVE — auto-starting mission(s) at boot (no player required) so the autonomous NPC miners decide and warp immediately");
            foreach (var mission in missions)
                TryAutoStart(mission);
        }
        RefreshLobbyMissionSnapshot();
        StartLobbyHeartbeat(core);                   // opt-in; no-op when config.Lobby is null
        StartBroadcastPublisher();
        PrintReady();
    }

    /// <summary>
    /// Construct the lobby heartbeat client when config.Lobby is set (fully opt-in),
    /// storing it for teardown in <see cref="Shutdown"/>. The payload's
    /// MissionName/CoreFile/Version are resolved once here:
    /// <list type="bullet">
    ///   <item><b>MissionName</b> — the FIRST configured game's <c>Name</c> (empty string
    ///        when <c>Games</c> is empty). The Lobby's RegisterRequest carries one singular
    ///        MissionName/CoreFile pair, but this port supports multiple concurrent missions
    ///        per process (<c>ServerConfig.Games</c> is a list) — so only the first is
    ///        reported, and the live PlayerCount aggregates across all missions via
    ///        <see cref="LivePlayerCount"/>. Documented simplification.</item>
    ///   <item><b>CoreFile</b> — the server-wide <c>StaticCore</c> (same for every mission).</item>
    ///   <item><b>Version</b> — the static core's version word.</item>
    /// </list>
    /// There is no MaxPlayers/player-cap concept in ServerConfig today, so the client
    /// sends 0 (the directory treats it as unknown/unbounded); no config field is
    /// invented for it here.
    /// </summary>
    private void StartLobbyHeartbeat(StaticCore core)
    {
        if (_config.Lobby is null)
            return;

        var firstGame = _config.Games.FirstOrDefault();
        var listedContent = new GameTerms { Content = _neededContent }.ListContent();
        // P871b test seam (InternalsVisibleTo): a test supplies the heartbeat so
        // it can point it at an in-process lobby (the real one needs a socket).
        if (HeartbeatFactory is { } factory)
        {
            _heartbeat = factory(_config.Lobby);
            _heartbeat.LiveMissions = () => LiveMissions;
            _heartbeat.MaxGames = _config.MaxGames;
            _heartbeat.UdpPort = UdpListenerPort;
            _heartbeat.WebSocketUrl = _config.WebSocket?.AdvertisedUrl;
            _heartbeat.AcceptsGuests = _config.Identity?.AllowAnonymous ?? true;
            _heartbeat.Content = listedContent;
            if (_config.Identity is not null)
                _reservedCallsigns = new RegisteredCallsignCache(_config.Lobby);
            Console.WriteLine($"[lobby] heartbeat enabled (injected) -> {_config.Lobby.Url}, every {_config.Lobby.HeartbeatIntervalSeconds}s");
            return;
        }
        _heartbeat = new LobbyHeartbeat(
            _config.Lobby,
            () => LivePlayerCount,
            firstGame?.ListedName ?? "",
            _config.StaticCore,
            core.Version.ToString(),
            _config.Port,
            // P761 — the directory's player lists (native FIND_PLAYER's data,
            // gamescreen.cpp:1348-1352): the cross-thread-safe pilot-name
            // snapshot paired with LivePlayerCount.
            () => LivePlayerNames,
            // P806 — the first mission's game settings (native MissionInfo:
            // developments/lives/scores/zone/goal bits/rank window/in-progress)
            // for the client's server-list filters and status/skill/settings
            // sort columns. Cross-thread-safe snapshot like the fields above.
            // P866 — plus the thread-safe lobby-dirty version (native
            // m_fLobbyDirty), so a host edit / stage / side / player change
            // publishes on the next throttled tick.
            () => LiveGameParams,
            () => LobbyDirtyVersion,
            // Only claim while below native MaxGames (CreateGameDialog.h:20).
            CanHostPlayerGame,
            // P894 — the enforced minimum client version (top-level config, else
            // the legacy lobby-block field) is the same value the listing
            // advertises, so what a server demands and what it publishes cannot
            // drift apart.
            _config.ResolveMinimumClientVersion());
        _heartbeat.LiveMissions = () => LiveMissions;
        _heartbeat.MaxGames = _config.MaxGames;
        _heartbeat.UdpPort = UdpListenerPort;
        _heartbeat.WebSocketUrl = _config.WebSocket?.AdvertisedUrl;
        _heartbeat.AcceptsGuests = _config.Identity?.AllowAnonymous ?? true;
        _heartbeat.Content = listedContent;
        // Only an identity server refuses reserved names; others never poll the lobby for them.
        if (_config.Identity is not null)
            _reservedCallsigns = new RegisteredCallsignCache(_config.Lobby);
        Console.WriteLine($"[lobby] heartbeat enabled -> {_config.Lobby.Url}, every {_config.Lobby.HeartbeatIntervalSeconds}s");
    }

    /// <summary>
    /// P378 — resolve the configured lifepod oxygen-endurance override. The
    /// precedence rule (Domingo's explicit design):
    /// <list type="bullet">
    /// <item>an explicit <c>liveSettings.lifepodEnduranceSeconds</c> ALWAYS wins
    ///      (it is a general-purpose tunable, honoured regardless of debugMode);</item>
    /// <item>otherwise, <c>liveSettings.debugMode=true</c> implies a generous
    ///      testing default (<see cref="LiveSettingsConfig.DebugDefaultLifepodEnduranceSeconds"/>,
    ///      1800 s = 30 min);</item>
    /// <item>otherwise <c>null</c> — no override, so Ship falls back to the
    ///      core's native 300 s exactly as before P378 (byte-for-byte unchanged
    ///      for a normal server run with no config change).</item>
    /// </list>
    /// </summary>
    private static double? ResolveLifepodEnduranceOverride(LiveSettingsConfig? live)
    {
        // Defensive: STJ does not run the `= new()` initializer when the
        // `liveSettings` section is ABSENT (an absent init property stays null),
        // so treat null exactly like an all-defaults section — no override.
        if (live is null)
            return null;
        if (live.LifepodEnduranceSeconds is { } explicitValue)
            return explicitValue;
        if (live.DebugMode)
            return LiveSettingsConfig.DebugDefaultLifepodEnduranceSeconds;
        return null;
    }

    /// <summary>Synth garrison ids — deliberately in the 90000s (wrapping past
    /// short.MaxValue is fine: station ids are only ever compared against other
    /// station ids, and a negative short round-trips exactly through the wire),
    /// so they stay clear of the real corpus ids (4328/4329) and of
    /// <see cref="Mission.GenerateNewStationID"/>'s internal counter (starts at
    /// 9187 and only ever emits small positives), which is also internal to
    /// Allegiance.Core and not callable from Allegiance.Server anyway.</summary>
    private const short OmegaDebugStationId = unchecked((short)90001);
    private const short PlatoDebugStationId = unchecked((short)90002);

    /// <summary>P393 — the two synthetic P379 garrison station ids (side 0 = Omega,
    /// side 1 = Plato). Defined once here and shared by every debug-garrison search
    /// (<see cref="FindDebugGarrisonStation"/>), so the "is this the debug garrison"
    /// match rule is never written twice.</summary>
    private static readonly HashSet<short> _debugGarrisonStationIds =
        [OmegaDebugStationId, PlatoDebugStationId];

    /// <summary>P402 — did <paramref name="mission"/>'s map come from
    /// <c>g.MapGen</c> (procedurally generated) rather than a file? Backs every
    /// debug-station resolver's decision to use the generic path instead of the
    /// P379 synthetic-garrison preference (which only matters on the real
    /// m2xspiderw map, where leftover Ganymede/Organia creates ambiguity).</summary>
    private bool MissionCameFromMapGen(Mission mission) => _mapGenMissions.ContainsKey(mission);

    /// <summary>P393 — the synthetic debug garrison <c>DataStationIGC</c> that a
    /// <see cref="ApplyDebugTestTopology"/> mission attaches for
    /// <paramref name="sideId"/>, if <paramref name="sector"/> hosts it. ONE shared
    /// matching rule backs every caller that wants a debug-garrison-first preference
    /// (P390's <see cref="ResolveSideHomeSector"/> for the join path, P393's
    /// <see cref="FindFriendlyStation"/> for the death/lifepod-respawn + rescue +
    /// briefing paths): a station whose runtime <see cref="DataStationIGC.SideId"/>
    /// equals the side AND whose id is one of <see cref="_debugGarrisonStationIds"/>.
    /// Matching by the station's own SideId — not a hardcoded side→id map — holds for
    /// any arena side count, exactly as P390 established. Returns <c>null</c> when no
    /// such garrison exists here (a normal game, or a sector that is not that side's
    /// arena home), so callers fall back to real-station resolution — which is
    /// byte-for-byte the pre-P393 behavior, since a production mission never attaches
    /// a synthetic garrison.
    /// <para>P402 — <paramref name="fromMapGen"/>: on a MapGen-sourced mission no
    /// synthetic garrison exists at all (the generator placed the real home
    /// stations), so the hardcoded-id preference is meaningless — return <c>null</c>
    /// and let the caller fall through to the generic real-station resolution, the
    /// same path a non-debug game uses (already correct there).</para>
    /// </summary>
    private static DataStationIGC? FindDebugGarrisonStation(Sector sector, short sideId, bool fromMapGen)
    {
        if (fromMapGen) return null;
        foreach (var st in sector.Stations)
            if (st.SideId == sideId && _debugGarrisonStationIds.Contains(st.StationId))
                return st;
        return null;
    }

    /// <summary>
    /// P379 — apply the debug-mode test topology to a freshly-assembled mission.
    /// Runs only when <c>liveSettings.debugMode == true</c> (gated at the boot
    /// call site). Three additive effects, all confined to debug mode and all
    /// reading/writing only real, hardcoded P379 map data (never a generic
    /// configurable N-sector scheme, per Domingo's design):
    /// <list type="number">
    /// <item><b>Inject one real garrison-type station per home base</b> — a
    ///      <c>DataStationIGC</c> of <c>StationTypeId = 15</c> (the exact type
    ///      the real Ganymede/Organia garrisons use) into Omega (side 0) and
    ///      Plato (side 1), each at a real position inside the sector, so the
    ///      full economy loop (dock, buy, bucket-funded research) is testable
    ///      at a genuine, side-owned station. Bucket funding/donation is
    ///      side-scoped (gated on the donor ship's SideId, zero proximity
    ///      check), so the economy works the moment the station exists.</item>
    /// <item><b>Seal the whole 3-sector arena, not just the home bases</b> —
    ///      remove the two non-Alderan warps from Omega (2154→Bug Nebula,
    ///      2156→Tellus) and from Plato (2179→Ganymede, 2190→Rigel), keeping
    ///      Omega→Alderan (2153) and Plato→Alderan (2184). Alderan's own four
    ///      OTHER real warps (2150→Cirrus, 2183→Juniper, 2187→Rigel, 2189→Gaia)
    ///      are removed too, leaving only its two warps back to Omega (2152) and
    ///      Plato (2185) — a live-playtest follow-up to the original pass, which
    ///      left Alderan's warp list untouched and let a ship leave the arena
    ///      entirely through one of those four. Full isolation (a real "mini 3
    ///      stage setup to test the full game cycle") was the actual intent.
    ///      Removal is one-directional (each sector's list is its own), so the
    ///      six kept pairs (Omega↔Alderan, Plato↔Alderan) are never affected by
    ///      trimming the far sectors' own separate warp-back objects.</item>
    /// <item><b>Wire the debug <see cref="Server.ShipSpawner"/> closure</b> — a
    ///      monotonic per-server spawn counter (never derived from peer counts,
    ///      safe across reconnects): side alternates <c>spawnCount % 2</c>
    ///      (side 0 → Omega, side 1 → Plato), hull alternates
    ///      <c>(spawnCount / 2) % 2</c> (each side's first peer → Scout, second
    ///      → Fighter, cycling again for a 5th+ connection instead of erroring —
    ///      handles "any number of clients", not just exactly 4). Ships spawn
    ///      just off their base's station so they can immediately fly in to
    ///      dock/buy, explicitly set <c>Ship.SideId</c> (without it a peer's own
    ///      EXPORT(26) never fires), and are placed via <c>Mission.PlaceShip</c>.</item>
    /// </list>
    /// Everything here goes through the existing <see cref="Server.ShipSpawner"/>
    /// seam, <see cref="Mission.PlaceStation"/> and the new
    /// <see cref="Sector.RemoveWarp"/> — no shared spawn/warp/station code is
    /// modified, so debug-mode-off behavior is untouched.
    /// </summary>
    private void ApplyDebugTestTopology(Mission mission, bool fromMapGen)
    {
        // P402 — a MapGen-sourced mission takes the generated-arena branch: the
        // generator already placed each side's real home station and produced the
        // topology, so there is nothing to inject or seal. We only wire the
        // hull-mix ShipSpawner, resolving each side's home sector generically
        // (the same way HomeSectorForSide does) since there is no leftover real
        // Ganymede/Organia to create the ambiguity the real-map branch exists to
        // disambiguate.
        if (fromMapGen)
        {
            WireGeneratedArenaShipSpawner();
            Console.WriteLine("[boot] DEBUG MODE ACTIVE — generated (MapGen) arena: no synthetic stations, no warp removal; hull-mix ShipSpawner wired via generic HomeSectorForSide resolution");
            return;
        }

        // P379 follow-up (landed together with P382): the topology below is
        // keyed to the real m2xspiderw sectors/warps (1052 Alderan, 1053 Omega,
        // 1060 Plato, and their fixed warp ids 2152-2190). debugMode is itself a
        // general-purpose tunable (P378 — it also raises lifepod endurance), and
        // turning it on must not break a mission on any OTHER map (e.g. the P378
        // endurance test boots debugMode=true on XXV_simple). If the map lacks
        // the expected m2xspiderw sectors (matched by id AND name) AND it did not
        // come from MapGen (already handled above), skip the topology gracefully —
        // debug mode remains active for its other effects.
        if (!(mission.Sectors.Any(s => s.Id == 1053 && s.Name == "Omega")
              && mission.Sectors.Any(s => s.Id == 1060 && s.Name == "Plato")
              && mission.Sectors.Any(s => s.Id == 1052 && s.Name == "Alderan")))
        {
            Console.WriteLine("[boot] DEBUG MODE ACTIVE but this map is neither m2xspiderw (Omega/Plato/Alderan) nor a generated (MapGen) map — skipping the P379 debug test topology; debug tunables (e.g. lifepod endurance) still apply");
            return;
        }

        var core = mission.Core;
        // Fixed real P379 sector ids (verified against m2xspiderw.igc + PCore001.igc).
        var omega = RequireSector(mission, 1053, "Omega");
        var plato = RequireSector(mission, 1060, "Plato");
        var alderan = RequireSector(mission, 1052, "Alderan");

        // 1) Inject one real garrison-type station per home base. Reuse the real
        //    garrison StationTypeId = 15 (inheriting SabmRestart/SabmLand/etc.)
        //    rather than hand-crafting a capability bitmask.
        if (!core.StationTypes.TryGetValue(15, out var garrison))
            throw new InvalidOperationException("P379 debug topology: core has no station type 15 (garrison)");
        mission.PlaceStation(new Station(MakeDebugStation(OmegaDebugStationId, 0, (short)1053, [800f, 990f, 0f], "Omega Debug Garrison"), garrison), omega);
        mission.PlaceStation(new Station(MakeDebugStation(PlatoDebugStationId, 1, (short)1060, [-1060f, -612f, 0f], "Plato Debug Garrison"), garrison), plato);

        // 2) Remove the two non-Alderan warps from each home base, leaving only
        //    the Alderan choke points (2153/2184). Also trim Alderan itself down
        //    to just its two warps back to Omega/Plato (2152/2185) — a follow-up
        //    to the original P379 pass: Domingo flagged live that Alderan's other
        //    four real warps (Cirrus/Juniper/Rigel/Gaia) were still open, letting
        //    a ship leave the 3-sector arena entirely. Full isolation was the
        //    actual intent ("mini 3 stage setup to test the full game cycle").
        RemoveWarps(omega, 2154, 2156);                    // Bug Nebula, Tellus
        RemoveWarps(plato, 2179, 2190);                    // Ganymede, Rigel
        RemoveWarps(alderan, 2150, 2183, 2187, 2189);      // Cirrus, Juniper, Rigel, Gaia

        // 3) Wire the debug ShipSpawner closure. A closure-captured counter that
        //    never derives from _peerShips.Count (mirrors tools/vizfight's
        //    InjectExplorerSpawn pattern).
        var spawned = 0;
        ShipSpawner = (core_, mission_, shipId) =>
        {
            int n = spawned++;
            short sideId = (short)(n % 2);            // side 0 → Omega, side 1 → Plato
            bool fighter = (n / 2) % 2 == 1;          // each side's 1st → Scout, 2nd → Fighter
            var home = sideId == 0 ? omega : plato;
            var hull = fighter ? ResolveDebugHull(core_, "Fighter") : ResolveDebugHull(core_, "Scout");

            var stationPos = home.Stations.First(st => st.SideId == sideId).Position;
            int withinBase = n / 2;                    // ordinal of this peer within its side
            var pos = new Vector3(
                stationPos[0] + 420f + (withinBase % 2) * 45f - 22.5f,
                stationPos[1],
                stationPos[2] + (withinBase / 2) * 45f);

            var ship = new Ship(shipId, hull, pos, Vector3.Zero, Orientation.Identity);
            ship.SideId = sideId;                      // required or a real client skips EXPORT(26)
            mission_.PlaceShip(ship, home);
            Console.WriteLine($"[debugtopology] peer {n + 1} spawned: ship {shipId}, hull {hull.Name}, side {sideId}, sector {home.Id} '{home.Name}'");
            return (ship, home);
        };
        _hangarShipSpawner = ShipSpawner;

        Console.WriteLine("[boot] DEBUG MODE ACTIVE — side 0 home Omega(1053)/side 1 home Plato(1060), single warp each to Alderan(1052), Alderan sealed to just those 2 warps, Scout+Fighter mix");
    }

    /// <summary>
    /// P402 — wire the hull-mix <see cref="Server.ShipSpawner"/> for a
    /// MapGen-sourced debug arena. Keeps the exact hull-mix alternation of the
    /// P379 real-map closure (<c>spawnCount % 2</c> for side, <c>(spawnCount/2) % 2</c>
    /// for hull) and the same slot-grid parking just off the side's home station,
    /// but resolves each side's home sector via the generic
    /// <see cref="HomeSectorForSide"/> instead of hardcoding Omega/Plato — every
    /// generated topology places exactly one real side-owned home station per
    /// side, so the generic answer is already correct (no leftover real
    /// Ganymede/Organia to disambiguate against). Deliberately NOT restricted to
    /// Brawl: any generated topology with a per-side home station + connectable
    /// layout works here (e.g. SingleRing — each side spawns in its own generated
    /// home sector and reaches the enemy through the generated warps).
    /// </summary>
    private void WireGeneratedArenaShipSpawner()
    {
        var spawned = 0;
        ShipSpawner = (core_, mission_, shipId) =>
        {
            int n = spawned++;
            short sideId = (short)(n % 2);            // side alternation, unchanged from P379
            bool fighter = (n / 2) % 2 == 1;          // each side's 1st → Scout, 2nd → Fighter
            var home = HomeSectorForSide(mission_, sideId)
                ?? throw new InvalidOperationException($"debug generated arena: side {sideId} has no resolvable home sector (no generated home station)");
            var hull = fighter ? ResolveDebugHull(core_, "Fighter") : ResolveDebugHull(core_, "Scout");

            DataStationIGC station = default;
            bool found = false;
            foreach (var st in home.Stations)
                if (st.SideId == sideId) { station = st; found = true; break; }
            if (!found)
                throw new InvalidOperationException($"debug generated arena: side {sideId} home sector '{home.Name}' has no station owned by that side");
            int withinBase = n / 2;                   // ordinal of this peer within its side
            var pos = new Vector3(
                station.Position[0] + 420f + (withinBase % 2) * 45f - 22.5f,
                station.Position[1],
                station.Position[2] + (withinBase / 2) * 45f);

            var ship = new Ship(shipId, hull, pos, Vector3.Zero, Orientation.Identity);
            ship.SideId = sideId;                     // required or a real client skips EXPORT(26)
            mission_.PlaceShip(ship, home);
            Console.WriteLine($"[debugtopology] peer {n + 1} spawned: ship {shipId}, hull {hull.Name}, side {sideId}, sector {home.Id} '{home.Name}'");
            return (ship, home);
        };
        _hangarShipSpawner = ShipSpawner;
    }

    private static Sector RequireSector(Mission mission, short id, string name) =>
        mission.Sectors.FirstOrDefault(s => s.Id == id)
        ?? throw new InvalidOperationException($"P379 debug topology: sector {id} '{name}' is not in this mission");

    /// <summary>Build the <see cref="DataStationIGC"/> static record for a P379
    /// synthetic home-base garrison. Up/Forward/Rotation are the standard
    /// identity orientation; BpHull/BpShield mirror the real garrison's 240/240.</summary>
    private static DataStationIGC MakeDebugStation(short stationId, short sideId, short clusterId, float[] position, string name) => new(
        Position: position,
        Up: [0f, 1f, 0f],
        Forward: [1f, 0f, 0f],
        Rotation: [0f, 0f, 0f, 1f],
        ClusterId: clusterId,
        SideId: sideId,
        StationId: stationId,
        StationTypeId: 15,
        BpHull: 240,
        BpShield: 240,
        Name: name);

    private static void RemoveWarps(Sector sector, params short[] warpIds)
    {
        foreach (var id in warpIds)
        {
            var found = sector.Warps.FirstOrDefault(w => w.Warp.WarpId == id)
                ?? throw new InvalidOperationException($"P379 debug topology: sector '{sector.Name}' has no warp id {id} to remove");
            if (!sector.RemoveWarp(found))
                throw new InvalidOperationException($"P379 debug topology: failed to remove warp id {id} from sector '{sector.Name}'");
        }
    }

    private static DataHullTypeIGC ResolveDebugHull(StaticCore core, string nameContains)
    {
        foreach (var h in core.HullTypes.Values)
            if (h.Name.Contains(nameContains, StringComparison.OrdinalIgnoreCase))
                return h;
        throw new InvalidOperationException($"P379 debug topology: core has no hull whose name contains '{nameContains}'");
    }

    /// <summary>
    /// P382 — test-facing opt-out for the boot-time initial-miner spawn. Default
    /// <c>true</c> (every real game spawns its stock miners, per the brief); a
    /// narrowly-scoped live fixture that spawns its own NPCs into a pristine
    /// arena (single-rock mining/contention arbitration, cache-cleanup with
    /// occupant-free home stations) sets this to <c>false</c> before
    /// <see cref="Boot(ServerConfig)"/> so a wandering initial miner can't
    /// perturb its precise assertions. This is a test seam, not a gameplay
    /// toggle — it is deliberately separate from <c>liveSettings.debugMode</c>
    /// and is never read by the per-mission spawn itself.
    /// </summary>
    public bool SpawnInitialMinersAtBoot { get; set; } = true;

    /// <summary>
    /// P382 — spawn each side's initial miner drones docked at its home station
    /// at mission start, the port of the "Create miners for each side in the
    /// sector with their home starbase" block (<c>fsmission.cpp:2196-2217</c>,
    /// which auto-buys <c>nInitialMinersPerTeam</c> copies of the side's
    /// <c>c_ptMiner</c> drone type via <c>CreateStockDrone</c>/<c>CreateDrone</c>
    /// with <c>c_aabmMineHe3</c> orders + unconditional <c>SetAutopilot(true)</c>,
    /// then docks each at the station: <c>SetStation(pstation)</c>). Runs once
    /// per real game (NOT debug-gated) at mission assemble.
    /// <para><b>Drone type from real core data.</b> Resolves the lowest-id
    /// <c>DataDroneTypeIGC</c> whose <c>PilotType == Ship.PilotTypeMiner</c>
    /// from <c>mission.Core.DroneTypes</c> (PCore001 has eleven race-specific
    /// miner drone types, ids 1/7/13/32/33/36/56/332/432/532/632; lowest id 1
    /// wins deterministically). The chosen id is passed straight through
    /// <see cref="SpawnNpcShip"/>'s existing <c>droneTypeId</c> convention
    /// (which sets the ship's real <c>PilotType</c>); note SpawnNpcShip itself
    /// assigns the lowest-HullId hull regardless (a pre-existing documented
    /// simplification — hull 1 'Adv Miner' here, itself a valid miner hull with
    /// the cargo the mining loop needs), so the spawned miner is a functional
    /// miner even though its hull isn't the drone type's exact per-race hull.
    /// A core with no miner drone type spawns none (native would too).</para>
    /// <para><b>Docked at home, then handed to P381.</b> Each spawned ship is
    /// latched docked (<c>StationId = home</c>) and stamped
    /// <c>LastDockTime = _simNow</c> exactly as P381's dock latches do, so the
    /// per-tick <c>RunNpcAutoLaunch</c> pass (P381) undocks it on its own after
    /// the ~10 s cooldown and the existing decision loop begins mining —
    /// precisely the "see them working at start" behaviour Domingo reported was
    /// missing. A docked-from-birth miner must carry a real <c>LastDockTime</c>;
    /// with the P381 default <c>NegativeInfinity</c> the cooldown would read as
    /// elapsed (instant undock) rather than the intended ~10 s pause.
    /// <see cref="ResolveSideHomeStation"/> picks the station; a side with no
    /// home station spawns none (native, iterating the side's station list,
    /// would too — no forced nonzero default).</para>
    /// </summary>
    private void SpawnInitialMiners(Mission mission)
    {
        // Native fsmission.cpp:2196-2205: developments enabled, then the first
        // miner type buyable at this side's home station (not a core-wide pick).
        if (!mission.AllowDevelopments) return;
        foreach (var side in mission.Sides)
        {
            var home = ResolveSideHomeStation(mission, side.Id);
            if (home is null)
            {
                Console.WriteLine($"[initial-miner] side {side.Id} has no home station — spawning no initial miners");
                continue;
            }
            DataStationIGC hs = home.Value;
            var sector = mission.Sectors.FirstOrDefault(s => s.Id == hs.ClusterId);
            if (sector is null)
            {
                Console.WriteLine($"[initial-miner] side {side.Id} home station {hs.StationId} has no resident sector — skipping");
                continue;
            }

            var homeType = mission.Core.StationTypes[hs.StationTypeId];
            var minerType = mission.Core.DroneTypes.Values.OrderBy(d => d.DroneTypeId)
                .Where(d => d.PilotType == Ship.PilotTypeMiner
                    && TechTreeBitMask.RequiredTechsBuyable(d.TtbmRequired, homeType.TtbmLocal, side.Techs))
                .Select(d => (DataDroneTypeIGC?)d).FirstOrDefault();
            if (minerType is null)
            {
                Console.WriteLine($"[initial-miner] side {side.Id} has no buyable miner type — spawning none");
                continue;
            }

            for (int i = 0; i < mission.Research.InitialMinersPerTeam; i++)
            {
                var pos = new Vector3(hs.Position[0], hs.Position[1], hs.Position[2]);
                var ship = SpawnNpcShip(mission, sector, side.Id, pos, minerType.Value.DroneTypeId);
                ship.StationId = hs.StationId;      // docked at home — native SetStation(pstation)
                ship.LastDockTime = _simNow;          // P381: docked-from-birth, so the auto-launch cooldown applies
                Console.WriteLine($"[initial-miner] side {side.Id} spawned initial miner #{i + 1}/{mission.Research.InitialMinersPerTeam} ship {ship.Id} (hull '{ship.HullType.Name}', droneType {minerType.Value.DroneTypeId}) docked at station {hs.StationId} '{hs.Name}' in '{sector.Name}'");
            }
        }
    }

    /// <summary>
    /// P382 — resolve a side's home station for the initial-miner spawn,
    /// mirroring native's "home starbase" notion (each side's stock miners dock
    /// at its own station). <b>Debug-aware:</b> when
    /// <c>liveSettings.debugMode</c> is active, P379 has relocated each side's
    /// home to the synthetic Omega/Plato garrisons
    /// (<see cref="OmegaDebugStationId"/> for side 0, <see cref="PlatoDebugStationId"/>
    /// for side 1), and the real Ganymede/Organia garrisons are not the usable
    /// debug home — so this resolves to those exact synthetic stations, never
    /// duplicating P379's logic. Normal mode reuses the established
    /// <see cref="HomeSectorForSide"/> + first-side-owned-station resolution
    /// (the P368/P379 shape) to find the side's real home starbase. Returns
    /// <c>null</c> when the side has no resolvable home station (spawn none —
    /// native iterates the side's own station list, so no station ⇒ no miners).
    /// P402: on a MapGen-sourced debug mission the generator already placed
    /// exactly one real home station per side (no Ganymede/Organia ambiguity),
    /// so the synthetic-garrison preference is skipped and the generic path below
    /// is used — identical to a non-debug game.
    /// </summary>
    private DataStationIGC? ResolveSideHomeStation(Mission mission, short sideId)
    {
        if (_config.LiveSettings?.DebugMode == true && !MissionCameFromMapGen(mission))
        {
            short synthId = sideId == 0 ? OmegaDebugStationId : PlatoDebugStationId;
            foreach (var sector in mission.Sectors)
                foreach (var st in sector.Stations)
                    if (st.StationId == synthId)
                        return st;
            // P379 created these just before this runs; absence is an invariant
            // violation worth logging loudly, then fall through to real stations.
            Console.WriteLine($"[initial-miner] DEBUG MODE: side {sideId} synthetic home station {synthId} not found (debug topology missing?) — falling back to real resolution");
        }

        var home = HomeSectorForSide(mission, sideId);
        if (home is null) return null;
        foreach (var st in home.Stations)
            if (st.SideId == sideId)
                return st;
        return null;
    }


    private void ValidatePaths()
    {
        if (string.IsNullOrWhiteSpace(_config.ArtPath) || !Directory.Exists(_config.ArtPath))
            throw new InvalidDataException(
                $"artPath '{_config.ArtPath}' does not exist. " +
                ExternalPaths.DescribeMissing(ExternalResourceKind.Artwork));
    }

    // RS-H17: resolves the protocol without binding a listener.
    private (string Protocol, ushort UdpPort) ResolveTransportProtocol()
    {
        var protocolOverride = RequireLanListeners ? null : Environment.GetEnvironmentVariable("ALLEGIANCE_TRANSPORT_PROTOCOL");
        var protocol = (string.IsNullOrWhiteSpace(protocolOverride) ? _config.Transport?.Protocol ?? "tcp" : protocolOverride).Trim().ToLowerInvariant();
        if (protocol is not ("tcp" or "udp")) throw new ArgumentException("transport.protocol must be tcp or udp");
        ushort udpPort = _config.Transport?.UdpPort ?? 0;
        if (!RequireLanListeners && Environment.GetEnvironmentVariable("ALLEGIANCE_TRANSPORT_UDP_PORT") is { Length: > 0 } udpValue)
            udpPort = ushort.Parse(udpValue, System.Globalization.CultureInfo.InvariantCulture);
        return (protocol, udpPort);
    }

    private StaticCore LoadCore()
    {
        var corePath = Path.Combine(_config.ArtPath, _config.StaticCore);
        _expansionPack = null;
        string? packProblem = null;
        if (_config.StaticCore == Path.GetFileName(_config.StaticCore) && !StaticCoreCache.Exists(corePath))
        {
            (var pack, packProblem) = ExpansionPack.Installed(_config.ArtPath);
            if (pack?.NameOf(StaticCoreCache.TextDirectory(_config.StaticCore) + ".igc") is { } name)
            {
                _expansionPack = pack;
                corePath = pack.PathOf(name)!;
                Console.WriteLine($"[boot] {pack.Label}: the core and its collision files come from this pack");
            }
        }
        // Native cache lookup precedes file resolution (missionigc.cpp:2393-2406).
        try { _loadedCoreLease = StaticCoreCache.Shared.Load(corePath, corePath, _config.StaticCoreEncrypted); }
        catch (FileNotFoundException e)
        {
            throw new InvalidDataException($"static core '{corePath}' not found under artPath"
                + (packProblem is null ? "" : $", and the crystal pack was not loaded: {packProblem}"), e);
        }
        var core = _loadedCoreLease.Core;
        Console.WriteLine($"[boot] static core '{_config.StaticCore}' loaded: version={core.Version}, " +
                          $"{core.Civilizations.Count} civilizations, {core.HullTypes.Count} hulls, " +
                          $"{core.StationTypes.Count} station types");

        // The config indexes civilizations by id; surface the mapping so a bad
        // id in a game definition is obviously wrong in the logs.
        foreach (var civ in core.Civilizations.OrderBy(kv => kv.Key))
            Console.WriteLine($"[boot]   civ {civ.Key,4}  '{civ.Value.Name}'");
        return core;
    }

    /// <summary>P1191 — the installed pack, when this server's core comes from it; null for every other core, so a stock
    /// game never looks at a pack.</summary>
    private ExpansionPack? _expansionPack;

    /// <summary>A model's collision file: from the artwork folder (<c>&lt;artPath&gt;/&lt;modelName&gt;.cvh</c>), or from the
    /// pack the core came from. Null when neither has it.</summary>
    private CvhFile? LoadHull(string name)
    {
        var path = Path.Combine(_config.ArtPath, name + ".cvh");
        if (File.Exists(path)) return CvhReader.Parse(File.ReadAllText(path));
        return _expansionPack?.NameOf(name + ".cvh") is { } file
            ? CvhReader.Parse(System.Text.Encoding.UTF8.GetString(_expansionPack.Read(file))) : null;
    }

    /// <summary>Only the core-download list remains deferred.</summary>
    private static void StubFileLists() =>
        Console.WriteLine("[boot] cores.txt download list deferred; maps.txt and ranks.txt catalogs loaded");

    /// <summary>
    /// P130 — load the real standalone rank table from
    /// <c>&lt;artPath&gt;/ranks.txt</c>, using the same configured-artwork-root
    /// path-resolution convention the static core, mission maps, and P116's
    /// <c>.cvh</c> corpus use (single configured <c>ArtPath</c>, files flat at
    /// that root — cf. <c>Server.cs:251,344,356</c>). Faithfully ports native's
    /// standalone <c>LoadRankInfo</c> <c>#else</c> branch
    /// (<c>FedSrv.CPP:125-148</c>): count header then <c>&lt;rank&gt;,&lt;name&gt;</c>
    /// lines, every entry <c>civ=-1</c>/<c>requiredRanking=0</c>. Missing file →
    /// empty table (native's <c>g.cRankInfo = 0</c>, FedSrv.CPP:145-146).
    /// </summary>
    private RankInfo LoadRankTable()
    {
        var path = Path.Combine(_config.ArtPath, "ranks.txt");
        var table = RankInfo.FromRanksFile(path);
        Console.WriteLine($"[boot] rank list loaded: {table.Ranks.Length} ranks from '{path}' (standalone: civ=-1, requiredRanking=0)");
        return table;
    }

    private void BindHostAndTransport()
    {
        bool decouple = _config.Receive?.Decouple ?? false;
        string? receiveEnv = Environment.GetEnvironmentVariable("ALLEGIANCE_RECEIVE_DECOUPLE");
        if (!string.IsNullOrWhiteSpace(receiveEnv))
            decouple = receiveEnv == "1" || receiveEnv.Equals("true", StringComparison.OrdinalIgnoreCase);
        // RS-H02 — opt-in tick-input journal (default off). Config property plus
        // ALLEGIANCE_INBOUND_JOURNAL; a tape that cannot be opened leaves the
        // server running with the recorder off rather than failing the boot.
        InboundJournal? journal = null;
        var (journalOn, journalPath) = InboundJournal.ResolveSwitch(
            _config.Journal, Environment.GetEnvironmentVariable("ALLEGIANCE_INBOUND_JOURNAL"));
        if (journalOn)
        {
            try
            {
                var sink = new FileStream(journalPath, FileMode.Create, FileAccess.Write, FileShare.Read,
                    1 << 16, FileOptions.SequentialScan);
                journal = new InboundJournal(sink, InboundJournal.BuildVersion,
                    InboundJournal.Digest(ServerHost.JournalConfig(decouple)), decouple,
                    maxBytes: TestJournalMaxBytes ?? 64L * 1024 * 1024);
                Console.WriteLine($"[boot] inbound journal = on -> '{journalPath}' " +
                    $"(RS-H02; config {Convert.ToHexString(journal.ConfigDigest.AsSpan(0, 8))})");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[boot] inbound journal disabled: cannot open '{journalPath}' ({e.GetType().Name}: {e.Message})");
            }
        }
        // RS-H03 — the same opt-in switch carries the time/RNG tape: every taped draw
        // and clock sample rides this journal (no second switch, no second file).
        if (journal is not null)
        {
            Tape = journal;
            ClockTape = TestClockPlayback ?? new Allegiance.Core.Determinism.RecordingClock(journal);
            if (_rand is not Allegiance.Core.Determinism.TapedSource)
                _rand = new Allegiance.Core.Determinism.RecordingRandom(
                    _rand, Allegiance.Core.Determinism.TapeStreams.Mission, journal);
            Console.WriteLine("[boot] time/RNG tape = on (RS-H03; typed TimeSample/RngDraw records in the journal)");
        }
        _host = new ServerHost
        {
            ReceiveDecouple = decouple,
            InboundTrace = _config.Receive?.Measure == true ? new InboundTrace() : null,
            Journal = journal,
        };
        // RS-H04 — attach the state/offer hash recorder when the journal is on (no
        // second switch: the hashes are typed records in the same tape).
        ResolveTickHashes();
        // P777 — the warp-exit RNG (ServerHost.WarpExitRandom, native's
        // random(2,5)/±error draws, fsship.cpp:96-132). Seeded separately from
        // Server._rand (a different stream: 'WARP' in little-endian) so the
        // benchmark seed makes exits reproducible without shifting any other
        // seeded draw.
        if (SimulationRandom is { } simulationRandom)
            _host.WarpExitRandom = simulationRandom;
        else if (_config.BenchmarkSeed is { } warpSeed)
            _host.WarpExitRandom = new Random(warpSeed ^ 0x57415250);
        // RS-H03 — the warp-exit generator is its own stream ('WARP'); wrapping it
        // draws from the same instance, so a recorder-off run is unchanged.
        if (Tape is { } warpTape && _host.WarpExitRandom is { } warpRandom and not Allegiance.Core.Determinism.TapedSource)
            _host.WarpExitRandom = new Allegiance.Core.Determinism.RecordingRandom(
                warpRandom, Allegiance.Core.Determinism.TapeStreams.Warp, warpTape);
        Console.WriteLine($"[boot] receive.decouple = {decouple.ToString().ToLowerInvariant()} (receive-worker decode; tick-boundary apply)");
        Allegiance.Core.Strategy.CivExecutionPlan.ValidateCoverageShare(_config.Bots.CivStrategyCoverageShare);
        if (_config.Bots.CivStrategy)
        {
            _host.StrategyDamage = RecordStrategyDamage;
            _host.StrategyInventory = RecordStrategyInventory;
            _host.StrategyOreSold = RecordStrategyOre;
            _host.StrategyPayday = RecordStrategyPayday;
        }
        if (_zombieMode) _host.HullDamaged = OnHullDamaged;   // P1166: hull loss to the infection meter, zombie games only
        _host.ShipKilled = BroadcastKillShip;   // wire the site's KillShipEvent to a broadcast
        _host.ShipWarped = OnShipWarped;        // wire the site's HitWarpEvent transit to per-peer routing
        _host.ShipChangedCluster = OnShipChangedCluster; // P760: ChangeCluster -> SDR_LEFTSECTOR
        _host.GainFlagSent = OnGainFlagSent;    // P760: ChangeStation tech recovery -> side group
        _host.TechsRecovered = OnTechsRecovered;// P760: score/achievement hook for tech recovery
        _host.SpotterCredit = OnSpotterCredit;  // P851: first-sight score credits (native ShowObject/UpdateSideVisibility tail)
        _host.CommandChanged = OnCommandChanged;// P760: CommandChangedEvent -> ORDER_CHANGE broadcast
        _host.Payday = OnPayday;                // wire the site's PaydayEvent to the per-side wire payout
        _host.StationConstructed = OnStationConstructed;
        _host.StationBuilt = OnStationBuilt;
        _host.BucketCompletedHook = OnBucketCompleted;  // P119: wire the site's BucketCompleted to the completion recorder (detection only)
        _host.BucketChanged += OnBucketChanged;
        _host.Mine = OnMine;                    // wire the site's MineAsteroidEvent to the host logger
        _host.ShipDocked = OnShipDocked;        // wire the site's DockWithStationEvent to the per-peer docked notify
        _host.AlliedDockRearm = OnAlliedDockRearm;        // SIM-0662/0667: allied-base dock -> rearm + relaunch
        _host.AlliedLifepodDocked = OnAlliedLifepodDocked; // SIM-0667: lifepod at allied base -> re-home redirect
        _host.CarrierLanding = (carrier, lander, _) => PerformRelaunch(lander, carrier);   // P754b: LandOnCarrierEvent performs the native relaunch body itself (FedSrv.CPP:12814-13031)
        _host.RipcordUsed = (ship, _) => PerformRipcordTeleport(ship);                   // P754b: UseRipcord performs the native teleport body itself (FedSrv.CPP:13440-13504)
        _host.RescueDestination = rescuee => FindFriendlyStation(rescuee) is not null;    // P754b: RescueShipEvent's native return (`pstation ? ... : false`, FedSrv.CPP:13073-13075)
        _host.ProjectileCreated = BroadcastProjectileInstance;   // P88: wire the site's ProjectileCreatedEvent to the wire broadcast
        _host.MissileCreated = BroadcastFireMissile;            // P90: wire the site's MissileCreatedEvent to the wire broadcast
        _host.MissileDestroyed = BroadcastMissileDestroyed;     // P90: wire the site's MissileDestroyedEvent to the wire broadcast
        _host.ProjectileHit = BroadcastProjectileHullHit;      // P364: wire the site's ProjectileHitEvent to the wire broadcast
        _host.HullHit = BroadcastHullHit;                       // P762: drilling-builder AddHullHit debris
        _host.VictimDamaged = BroadcastVictimDamaged;          // P623: wire the site's VictimDamagedEvent to the targeted unicast
        _host.ShieldFlared = BroadcastShieldFlare;             // NG2: shield hits, to those who can see the struck ship
        _host.Collision = BroadcastCollision;                  // P463c: wire the site's CollisionEvent to the wire broadcast
        _host.WeaponReadyNotification = BroadcastWeaponReady;
        _host.LoadoutChange = BroadcastLoadoutChange;          // P173: wire the site's LoadoutChangeEvent to the wire broadcast
        _host.AutoReload = BroadcastAutoReload;                // P361: wire the site's AutoReloadTriggered to the wire broadcast
        _host.LauncherDepleted = BroadcastLauncherDepleted;    // P787a: wire the site's LauncherReloadFailed (launcher reload-failure drop) to the wire broadcast
        _host.DroneChat = BroadcastDroneChat;                  // P725: wire the site's DroneChatEvent to the team-chat broadcast
        _host.MineCreated = BroadcastExportMine;                // P94: wire the site's MineCreatedEvent to the wire broadcast
        _host.MineDestroyed = BroadcastMineDestroyed;           // P94: wire the site's MineDestroyedEvent to the wire broadcast
        _host.MineHit = BroadcastMineHit;                       // P574: wire the site's MineHitEvent (per-hit pop at P2) to the wire broadcast
        _host.ExpendableFired = FireMountedExpendable;
        _host.TeleportProbeActivated = p => BroadcastTeleportProbeNotice(p, true);
        _host.TeleportProbeDestroyed = p => BroadcastTeleportProbeNotice(p, false);
        _host.ProbeCreated = BroadcastExportProbe;             // P99: wire the site's ProbeCreatedEvent to the wire broadcast
        _host.ProbeDestroyed = BroadcastProbeDestroyed;        // P99: wire the site's ProbeDestroyedEvent to the wire broadcast
        _host.TreasureGenerated = BroadcastGeneratedTreasure;
        _host.TreasureDestroyed = treasure =>
        {
            BroadcastTreasureDestroyed(treasure);
            // Expiry, unlike pickup, retains the flag payload (FedSrv.CPP:12504-12506).
            // P846 — like the announcement, the respawn sits inside native's
            // STAGE_STARTED block (FedSrv.CPP:12495-12507).
            if (treasure.Code == TreasureCode.Flag && treasure.OwnerMission is { Stage: MissionStage.Started } owner)
                RespawnCarriedFlag(owner, treasure.Data.TreasureId);
        };  // P586: wire the site's TreasureDestroyedEvent (expiry) to the whole-mission DESTROY_TREASURE
        _host.WarpBomb = BroadcastWarpBomb;                   // P101: wire the site's WarpBombEvent to the WHOLE-mission wire broadcast
        _host.WarpBombExploded = BroadcastWarpBombExplosion;  // NG1: the bomb itself, 15 s after the notice above
        _host.BlastRoundExploded = BroadcastBlastRoundExplosion; // NG1: gun rounds with blast power
        _host.StaleAsteroidKilled = BroadcastStaleAsteroidDestroyed;
        _host.AsteroidKilled = BroadcastAsteroidDestroyed;     // P102: wire the site's KillAsteroidEvent to the WHOLE-mission wire broadcast
        _host.StationKilled = BroadcastStationDestroyed;       // P125: wire the site's KillStationEvent to VacateStation + WHOLE-mission STATION_DESTROYED(59)
        _host.StationDamaged = BroadcastStationDamaged;        // P451: wire the site's DamageStationEvent to the defending team's under-attack / critical alert
        _host.ShipDamaged = BroadcastShipDamaged;              // P751: wire the site's DamageShipEvent to NPC under-attack / friendly-fire chat warnings
        _host.StationCaptured = BroadcastStationCapture;       // P126: wire the site's CaptureStationEvent to the WHOLE-mission STATION_CAPTURE(58) broadcast
        _host.VictoryByStationsComputedHook = OnVictoryByStationsComputed;  // P191: wire the site's post-capture/kill recompute to GAME_STATE(155) + P178 GameOver
        _host.SideLostRestartStationHook = (mission, side) => OnSideLostRestartStation(mission, side, captured: false);   // P455: wire the site's restart-station-loss seam to the station-elimination win (DeactivateSide)
        _host.ProsperityArtifactComputedHook = OnProsperityArtifactComputed;  // P302: wire the prosperity/artifact recompute to GAME_STATE(155) + P178 GameOver
        _host.FlagsKillsComputedHook = OnFlagsKillsComputed;  // P303: wire the flags/kills recompute to GAME_STATE(155) + P178 GameOver
        _host.ChatRequested = SendSiteChat;
        _host.Notable = OnNotable;              // wire the site's ReportNotable to the public spectator event
        _host.RequestRipcordReceived = OnNpcRequestRipcord;  // P172: wire the site's IIgcSite.RequestRipcord (NPC) to the ripcord state machine
        var egress = TickProfiler.Instance is not null || Environment.GetEnvironmentVariable("ALLEGIANCE_BENCHMARK_METRICS") == "1" ? new EgressAccounting() : null;
        var reliable = TickProfiler.Instance is not null ? new ReliableTelemetry() : null;
        TcpTransport CreateTcp(ITransportSite site) => new(site, _transportMode, _transportPoolWorkers)
        {
            Egress = egress,
            Reliable = reliable,
            ReliableOneShot = _reliableOneShot,
            TcpBatchWrites = _config.Transport?.TcpBatchWrites == true,
            // P866 — native g.pServerCounters (FedSrv/counters.h) is ALWAYS on in
            // native (the callback guards on NULL but the standalone server
            // allocates it), so the port's named counters are always fed too,
            // independent of the profiler-gated egress lane above.
            ServerCounters = Counters,
        }; // site set; assign the back-ref next
        if (_config.Transport?.TcpBatchWrites == true && _transportMode == TransportMode.Pool)
            Console.WriteLine("[boot] transport tcpBatchWrites=ON (EXPERIMENTAL; pool gather sends, 8 KiB socket buffer retained)");
        if (_reliableOneShot)
            Console.WriteLine("[boot] transport reliableOneShot=PARK-LANE (EXPERIMENTAL; one-shots parked ahead of stream/ordered)");
        else
            Console.WriteLine("[boot] transport reliableOneShot=OFF (one-shots ride the ordered lane)");
        LastEgressWindow = null;
        TickProfiler.WindowReported += EmitEgressWindow;
        var (protocol, udpPort) = ResolveTransportProtocol();
        _udpGameTransport = null;
        _webSocketTransport = null;
        ServerTransportMux? mux = null;
        if (protocol == "udp")
        {
            var dual = new DualTransport(_host, CreateTcp, udpPort, egress, reliable, Counters, _reliableOneShot,
                measureReceiveDelay: _threadPoolTelemetry is not null,
                udpBindAddress: RequireUdpIntroductions ? System.Net.IPAddress.IPv6Any : null,
                requireIntroductions: RequireUdpIntroductions);
            _udpGameTransport = dual.Udp;
            mux = dual;
            _host.Transport = dual;
        }
        else if (_config.WebSocket.Enabled)
        {
            mux = new ServerTransportMux(_host);
            mux.Add(CreateTcp);
            _host.Transport = mux;
        }
        else _host.Transport = CreateTcp(_host);
        if (_config.WebSocket.Enabled)
        {
            // P1116 — built through WebSocketTransportFactory: the lambda's inferred
            // T is IServerTransport, so compiling this method never resolves the
            // ASP.NET-typed transport class (absent from the Android APK). The
            // factory body is compiled only when this branch is taken.
            _webSocketTransport = mux!.Add(site => WebSocketTransportFactory.Create(site, _config.WebSocket, egress, reliable, Counters),
                _config.WebSocket.Port, System.Net.IPAddress.Parse(_config.WebSocket.BindAddress));
        }
        // RS-H05b — a config-boot replay applies every event from the tape through the
        // host seam, so it must not accept a connection. Mark the transport as the
        // server half WITHOUT binding a socket (a stray client would be an untaped
        // input). Default false: the production boot always listens.
        if (TestReplayNoListener && _host.Transport is TcpTransport replayTransport)
        {
            replayTransport.BeginHostWithoutListener();
            Console.WriteLine("[boot] replay host: listener skipped (RS-H05b test seam; every event comes from the tape)");
        }
        else
        {
            _host.Transport.Host((ushort)_config.Port, _config.BindAddress is { } address ? System.Net.IPAddress.Parse(address) : null);
        }
        if (_webSocketTransport is { } ws) Console.WriteLine($"[boot] WebSocket transport listening on {ws.BoundPort}{_config.WebSocket.Path} ({WebSocketConfig.Subprotocol}; TLS proxy or explicit loopback development)");
        if (_host.Transport is IUdpListenerInfo { UdpPort: > 0 } udpListener) Console.WriteLine($"[boot] UDP transport listening on {udpListener.UdpPort} (TCP remains available)");
        if (!TestReplayNoListener)
            Console.WriteLine($"[boot] transport listening on 0.0.0.0:{_host.BoundPort} (all interfaces)");
        if (TestReplayNoListener)
        {
            // No socket, so no discovery responder either (it would advertise a dead port).
            return;
        }

        StartDiscoveryResponder();
    }

    /// <summary>
    /// P731 — start the UDP discovery responder if enabled (the default). The
    /// snapshot is sampled lazily at reply time, so it reads the live mission
    /// state (<see cref="_missions"/>, assigned AFTER BindHostAndTransport runs
    /// in Boot) even though this starts before the missions exist.
    /// </summary>
    private void StartDiscoveryResponder()
    {
        var disc = _config.Discovery;
        bool enabled = disc?.Enabled ?? true;          // absent section ⇒ enabled
        if (!enabled)
        {
            Console.WriteLine("[discovery] responder DISABLED (server.json discovery.enabled=false)");
            return;
        }
        // A real server always runs on a real port (default 6073). Port 0 means
        // "bind an ephemeral test port" — there is no meaningful discovery port
        // (0 + 1 = 1 is privileged), so skip the responder for ephemeral test
        // hosts rather than breaking boot with a bind failure.
        if (_config.Port <= 0)
        {
            Console.WriteLine("[discovery] responder skipped (ephemeral/test game port; set a real port to advertise)");
            return;
        }
        try
        {
            int port = disc?.Port ?? (_config.Port + 1);
            int rate = Math.Max(0, disc?.RateLimitPerSecond ?? 20);
            string mgroup = string.IsNullOrWhiteSpace(disc?.MulticastGroup)
                ? "239.255.7.31" : disc!.MulticastGroup;

            var firstGame = _config.Games.FirstOrDefault();
            var listedTerms = firstGame is null ? null : TermsOf(firstGame);
            _discoveryResponder = new DiscoveryResponder(
                () =>
                {
                    var game = firstGame;
                    var mission = _missions?.FirstOrDefault();
                    return new DiscoverySnapshot(
                        Name: game?.ListedName ?? "",
                        Map: MissionMapLabel(mission, game?.Map ?? ""),
                        Players: LivePlayerCount,
                        MaxPlayers: 0,
                        Version: _core?.Version.ToString() ?? "",
                        GamePort: BoundPort,
                        UdpPort: UdpListenerPort,
                        Terms: listedTerms);
                },
                port, rate, mgroup);
            _discoveryResponder.Start();
            Console.WriteLine($"[discovery] responder on udp 0.0.0.0:{_discoveryResponder.BoundPort}" +
                              $" (rate {rate}/s, multicast {mgroup}; Find Server broadcast/unicast/multicast)");
        }
        catch (Exception ex)
        {
            if (RequireLanListeners) throw new IOException("LAN discovery port is unavailable. Choose another game port.", ex);
            // A discovery bind failure must never take down the game server.
            Console.WriteLine($"[discovery] responder could not start: {ex.Message}");
            _discoveryResponder?.Dispose();
            _discoveryResponder = null;
        }
    }

    /// <summary>Open the capture file (truncating any prior capture) when
    /// <c>--capture</c> was given; otherwise leave <see cref="_captureStream"/>
    /// null. No other behaviour depends on capture, so when off there is nothing
    /// to undo and no timing impact.</summary>
    private void OpenCaptureIfEnabled()
    {
        var path = _config.CapturePath;
        if (string.IsNullOrEmpty(path)) return;
        _captureStream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
        Console.WriteLine($"[boot] capturing packets to '{path}' (pipe through tools/fedmsgdump)");
    }

    /// <summary>Central send path: optional capture then the actual send. Every
    /// packet the server emits flows through here so capture sees all of TX.</summary>
    private void SendPeer(ConnectionId target, byte[] packet) => SendPeer(target, packet, BroadcastCategory.Other);

    private void SendPeer(ConnectionId target, byte[] packet, BroadcastCategory category)
    {
        if (_shutdown) return;
        if (_broadcastGunfireBatch && ReferenceEquals(packet, _gunfireToken)) { QueueGunfireRecord(target); return; }
        FlushGunfireBeforeBoundary(target, packet);
        if (_broadcastPublisher is null) PublishBytes(target, packet, 0, true, category);
        else QueueEncodedEvent(target, packet, 0, true, category);
    }

    /// <summary>
    /// P606/P608 — central send path for the latest-wins <b>streaming</b> broadcasts
    /// (ship-state / heavy-light / per-side periodic syncs): same capture +
    /// test-seam as <see cref="SendPeer"/>, but routed as non-guaranteed and
    /// coalesced per <paramref name="coalesceKey"/> so a slow peer keeps at most
    /// the newest pending frame per key. Everything that must be ordered/never
    /// dropped (chat, kills, joins, exports, status, events) stays on
    /// <see cref="SendPeer"/>. P608: the OWNER's own-ship SingleShipUpdate passes
    /// <paramref name="guaranteed"/>=true so it is coalesce-keyed (bounded) yet
    /// never shed under capacity — on its own key, never superseded by teammate
    /// traffic (native: own ship SINGLE_SHIP_UPDATE sent FM_GUARANTEED,
    /// fsship.cpp:544).
    /// </summary>
    private void SendPeerCoalescing(ConnectionId target, byte[] packet, int coalesceKey, bool guaranteed = false)
        => SendPeerCoalescing(target, packet, coalesceKey, guaranteed, BroadcastCategory.Other);

    private void SendPeerCoalescing(ConnectionId target, byte[] packet, int coalesceKey, bool guaranteed,
        BroadcastCategory category)
    {
        if (_shutdown) return;
        if (_broadcastPublisher is null) PublishBytes(target, packet, coalesceKey, guaranteed, category);
        else QueueEncodedEvent(target, packet, coalesceKey, guaranteed, category);
    }

    /// <summary>Capture one received packet before it is processed. Called from
    /// the transport event drain (the sim thread) so it is naturally serialized
    /// with <see cref="SendPeer"/>'s lock-guarded writes.</summary>
    private void CaptureReceived(byte[] packet)
    {
        lock (_captureLock)
            _captureStream?.Write(CaptureStream.EncodeFrame(sent: false, packet));
    }

    /// <summary>
    /// P397 — map a per-game <see cref="MapGenConfig"/> onto the Core's
    /// <see cref="MapGenParams"/>, filling absent numeric fields with the
    /// params' native defaults and resolving the topology name against
    /// <see cref="MapGenType"/>. Throws on an unknown topology name so a typo'd
    /// config fails loudly at boot rather than silently falling back to a file.
    /// </summary>
    private static MapGenParams ToCoreParams(MapGenConfig cfg, int teams, int[] civIds, MissionGoals? goals = null, int? seedOverride = null, ResearchSettings? research = null,
        Allegiance.Core.Determinism.ISimTape? tape = null)
    {
        if (!Enum.TryParse<MapGenType>(cfg.Type, ignoreCase: true, out var type))
            throw new InvalidDataException(
                $"map generation type '{cfg.Type}' is not supported "
                + "(expected one of: SingleRing, DoubleRing, BigRing, HiLo, HiHigher, "
                + "InsideOut, LargeSplit, Star, PinWheel, DiamondRing, SnowFlake, "
                + "Grid, EastWest, SplitBase, Brawl)");

        return new MapGenParams
        {
            Type = type,
            // P811 — the config's fixed seed (CLI --map-seed N overlays it); an
            // unseeded game draws a fresh seed per generated map (native
            // srand(iSeed) per run) and logs it, so EVERY generated map — boot
            // and each game-over rotation — is rebuildable with --map-seed N.
            Seed = seedOverride ?? cfg.Seed ?? Allegiance.Core.Determinism.Rng.Next(
                Random.Shared, tape, Allegiance.Core.Determinism.TapeStreams.Map,
                Allegiance.Core.Determinism.TapeSites.MapSeedShared, int.MaxValue),
            Teams = teams,
            CivIds = civIds,
            MapSize = cfg.MapSize ?? 0,
            PlayerSectorMineableAsteroids = (short)(cfg.PlayerSectorMineableAsteroids ?? 10),
            PlayerSectorSpecialAsteroids = (short)(cfg.PlayerSectorSpecialAsteroids ?? 2),
            PlayerSectorAsteroids = (short)(cfg.PlayerSectorAsteroids ?? 10),
            PlayerSectorTreasures = (short)(cfg.PlayerSectorTreasures ?? 0),
            NeutralSectorMineableAsteroids = (short)(cfg.NeutralSectorMineableAsteroids ?? 8),
            NeutralSectorSpecialAsteroids = (short)(cfg.NeutralSectorSpecialAsteroids ?? 2),
            NeutralSectorAsteroids = (short)(cfg.NeutralSectorAsteroids ?? 8),
            NeutralSectorTreasures = (short)(cfg.NeutralSectorTreasures ?? 0),
            He3Density = (float)(cfg.He3Density ?? 1.0),
            // P939 — the game's three research-path switches decide the special
            // asteroid classes of every map, generated included (native
            // MissionParams.bAllow*Path, Igc/igc.h:1130-1132; PopulateCluster at
            // Igc/common.cpp:3052-3058). Same GameConfig source the mission's
            // ResearchSettings comes from, so a generated map and a file map of
            // the same game place the same classes.
            AllowExpansionPath = research?.AllowExpansionPath ?? true,
            AllowTacticalPath = research?.AllowTacticalPath ?? true,
            AllowSupremacyPath = research?.AllowSupremacyPath ?? true,
            FlagsGame = goals?.IsFlagsGame == true || (cfg.FlagsGame ?? false),
            ArtifactsGame = goals?.IsArtifactsGame == true || (cfg.ArtifactsGame ?? false),
        };
    }

    private List<Mission> InstantiateGames(StaticCore core)
    {
        var missions = new List<Mission>();

        // P116 — the production landing-bay resolver/cache, keyed by hull
        // ModelName and shared by every mission this server hosts. Its loader
        // locates each carrier's .cvh under the configured art path (the same
        // asset-root convention the static core and maps use; all corpus .cvh
        // files sit flat at that root), parses it once and caches the
        // reconstructed bay geometry, so the per-tick carrier-landing pass
        // (Sector.ResolveCarrierLandings) never reparses frames.
        var landingBays = new HullLandingBayCache(LoadHull);
        _landingBays = landingBays;   // P439: retain for the game-over mission rebuild

        // P550 — the station landing-bay resolver/cache, keyed by station type
        // model name and shared by every mission this server hosts. Same loader
        // convention as the carrier cache above (<artPath>/<modelName>.cvh); the
        // dock pass (Sector.ResolveDockCollisions) runs the native station
        // InGarage geometric test against this real capgarage data.
        var stationLandingBays = new StationLandingBayCache(LoadHull);
        _stationLandingBays = stationLandingBays;

        // P621 — the production resolver/cache for a model's .cvh collision
        // hull, keyed by model name and shared by every mission this server
        // hosts. Same loader convention as the other caches
        // (<artPath>/<modelName>.cvh; native appends ".cvh" to the model name —
        // Utility.cpp:105-133). Every ship/asteroid/station collider the
        // collision passes build resolves its hull through here once per model
        // name; the parsed file is then shared and its support geometry built
        // once (Collider.SupportCache). A model with no .cvh resolves null and
        // its collider falls back to a sphere, exactly as native
        // HitTest::Create falls back to htsDefault.
        var collisionHulls = new CollisionHullCache(LoadHull);
        _collisionHulls = collisionHulls;
        if (core.StationTypes.Values.All(t => collisionHulls.Resolve(t.ModelName) is null))
            Console.WriteLine("[boot] WARNING: the artwork folder holds no station shapes (.cvh). Every station is a plain ball without bays here, "
                + "and a pilot who steers for the real entrance often cannot land.");

        // P465c — the per-hull weapon-muzzle (hardpoint) offset cache, sharing
        // the landing-bay loader (the same <artPath>/<modelName>.cvh root), so
        // Weapon.FireWeapon spawns each round at its gun. Retained like
        // _landingBays so a game-over rebuild keeps the same cached offsets.
        var weaponMuzzles = new WeaponMuzzleCache(LoadHull);
        _weaponMuzzles = weaponMuzzles;

        if (_config.Games.Count == 0)
        {
            Console.WriteLine("[boot] (config) no games — booting a bare transport, nothing to tick");
            return missions;
        }

        foreach (var g in _config.Games)
        {
            // P439 — the whole per-game assembly (map load-or-MapGen, config
            // validation, Mission.Assemble, _mapGenMissions tagging, P379 debug
            // topology, landing-bay attach, Stage = NotStarted) is factored into
            // AssembleGameMission so a finished mission can be rebuilt at
            // game-over from the SAME inputs, byte-for-byte identical to boot.
            var mission = AssembleGameMission(g, core, landingBays, weaponMuzzles, stationLandingBays, collisionHulls);
            missions.Add(mission);
            Console.WriteLine($"[boot] game '{g.Name}' ready: map={MissionMapLabel(mission, g.Map)}, {mission.Sectors.Count} sectors, " +
                              $"{mission.Sides.Count} sides [{string.Join(", ", mission.Sides.Select(s => s.Name ?? $"side{s.Id}"))}], " +
                              $"{mission.Warps.Count} warps, {mission.Sectors.Sum(s => s.Stations.Count)} stations, " +
                              $"{mission.Sectors.Sum(s => s.Asteroids.Count)} asteroids" +
                              (mission.DanglingWarps.Count > 0 ? $", {mission.DanglingWarps.Count} DANGLING warps" : ""));
        }
        return missions;
    }

    /// <summary>
    /// P765/P825 — cache per game, side and actual civilization, populated before
    /// the simulation starts. Rotation never reads or validates plan files.
    /// </summary>
    private readonly Dictionary<(GameConfig Game, short Side, short Civ), ResearchPlanCatalog.Selection> _showcasePlanSelections = new();
    private readonly HashSet<GameConfig> _primedPlanGames = new();
    private readonly Dictionary<GameConfig, Random> _civSeedStreams = new();
    private readonly Dictionary<Mission, (long Number, int Seed, string Goals, string Homes, string Map, string MapName)> _matchups = new();
    private readonly Dictionary<GameConfig, int> _homeMatches = new();

    /// <summary>P802 — the <see cref="GameConfig"/> each live mission was assembled
    /// from (assigned in <see cref="AssembleGameMission"/> and dropped on the
    /// game-over rotation). A lobby <c>CHANGE_TEAM_CIV</c> uses it to re-select
    /// the side's research plan with the same config inputs the boot-time
    /// selection used (<see cref="ReselectSideResearchPlan"/>).</summary>
    private readonly Dictionary<Mission, GameConfig> _missionConfigs = new();

    /// <summary>The native research settings every plan selection is built
    /// from (<c>SelectShowcasePlans</c> and P802's per-civ re-selection share
    /// them, so the two can never drift).</summary>
    private static ResearchSettings ResearchSettingsFor(GameConfig game) => new()
    {
        AllowDevelopments = game.AllowDevelopments, AllowShipyardPath = game.AllowShipyardPath,
        AllowExpansionPath = game.AllowExpansionPath, AllowTacticalPath = game.AllowTacticalPath,
        AllowSupremacyPath = game.AllowSupremacyPath, InitialMinersPerTeam = game.InitialMinersPerTeam,
    };

    private void PrimeShowcasePlans(StaticCore core, GameConfig game)
    {
        if (_primedPlanGames.Contains(game)) return;
        bool research = _config.Showcase.TechMode == "research";
        MatchCivilizations.Validate(game, core, research || game.ResearchPlanDirectory is not null);
        if (research && game.CivIds.Length != game.Teams)
            throw new InvalidDataException($"game '{game.Name}': research requires one civ ID per side");
        if (research && game.ResearchPlans.Keys.Any(side => side < 0 || side >= game.Teams))
            throw new InvalidDataException($"game '{game.Name}': researchPlans contains an unknown side ID");
        if (research || game.ResearchPlanDirectory is not null)
        {
            var settings = ResearchSettingsFor(game);
            string coreName = Path.GetFileNameWithoutExtension(_config.StaticCore);
            string directory = game.ResearchPlanDirectory ?? Path.Combine(AppContext.BaseDirectory, "showcase-plans");
            var authored = ResearchPlanCatalog.ValidateDirectory(core, coreName, directory);
            for (short side = 0; side < game.Teams; side++)
            {
                bool random = game.CivIds[side] == -1;
                var civs = random ? LegalLobbyCivs(core).Select(c => (int)c.CivilizationId) : [game.CivIds[side]];
                // P938 — P929 rotation hands every configured civilization to every
                // side in turn, so prime a plan for each civ this side can receive.
                // Without it a rotated match found no plan and ran with no research.
                if (game.CivRotation == "alternate")
                    civs = game.CivIds.Take(game.Teams).Any(id => id == -1)
                        ? LegalLobbyCivs(core).Select(c => (int)c.CivilizationId)
                        : game.CivIds.Take(game.Teams).Distinct();
                foreach (int civ in civs)
                    try
                    {
                        // A side's named plan belongs to its configured civ; a rotated-in
                        // civ uses its own default choice.
                        bool foreign = civ != game.CivIds[side];
                        string choice = foreign ? "auto" : game.ResearchPlans.GetValueOrDefault(side, "auto");
                        // A named plan for the old fixed matchup must not prevent
                        // rolling a civ with no authored plan (P702 fallback).
                        if ((random || foreign) && !authored.Any(p => p.CivId == civ)) choice = "generated";
                        var selection = ResearchPlanCatalog.Select(core, coreName, (short)civ, directory, choice, settings);
                        if (research && !selection.Plan.Steps.Any(step => step.Action == "develop"))
                            throw new InvalidDataException("no plan with real developments (this civilization/settings has no research cycle)");
                        _showcasePlanSelections[(game, side, (short)civ)] = selection;
                    }
                    catch (Exception ex) when (ex is InvalidDataException or KeyNotFoundException or ArgumentException)
                    {
                        throw new InvalidDataException($"game '{game.Name}' side {side} civ {civ}: no valid research plan: {ex.Message}", ex);
                    }
            }
        }
        _primedPlanGames.Add(game);
    }

    private Dictionary<short, ResearchPlanCatalog.Selection> SelectShowcasePlans(GameConfig game, int[] civIds)
    {
        var selected = new Dictionary<short, ResearchPlanCatalog.Selection>();
        for (short side = 0; side < game.Teams; side++)
            if (_showcasePlanSelections.TryGetValue((game, side, (short)civIds[side]), out var selection))
                selected.Add(side, selection);
        return selected;
    }

    private int NextCivSeed(GameConfig game)
    {
        if (_civSeedStreams.TryGetValue(game, out var stream))
            return Allegiance.Core.Determinism.Rng.Next(stream, Allegiance.Core.Determinism.TapeSites.CivSeedDraw);
        int seed = game.CivSeed ?? System.Security.Cryptography.RandomNumberGenerator.GetInt32(int.MaxValue);
        _civSeedStreams.Add(game, Tape is { } civTape
            ? new Allegiance.Core.Determinism.RecordingRandom(new Random(seed), Allegiance.Core.Determinism.TapeStreams.Civ, civTape)
            : new Random(seed));
        return seed;
    }

    private readonly Dictionary<GameConfig, (int Match, int Index)> _goalRotations = new();

    private string MissionMapLabel(Mission? mission, string fallback)
    {
        if (mission is null) return fallback;
        // The discovery responder reads this on its UDP thread while the sim
        // publishes/retires missions. Matchup dictionary writes use this lock.
        lock (_matchups)
            return _matchups.TryGetValue(mission, out var match) && match.Map.Length > 0 ? match.MapName : fallback;
    }

    private string MatchupDetails(Mission mission)
    {
        var match = _matchups[mission];
        return $"match={match.Number} seed={match.Seed}{match.Goals} " + string.Join(" ", mission.Sides.Select(side =>
            $"side{side.Id}={side.Civilization.CivilizationId}:{side.Civilization.Name}"
            + $"({(mission.ResearchPlans.TryGetValue(side.Id, out var plan) ? plan.Name : "none")})")) + match.Homes + match.Map
            + FormattableString.Invariant($" cap={ShowcaseMatchCap(mission):0.###}");
    }

    /// <summary>
    /// P439 — assemble ONE game's mission from its <see cref="GameConfig"/>, the
    /// loaded <paramref name="core"/> and the shared hull-landing-bay
    /// <paramref name="landingBays"/> resolver. Extracted verbatim from the
    /// <c>InstantiateGames</c> per-game loop body (which previously inlined it)
    /// so the same pristine assembly can be rerun at game-over to rebuild a
    /// finished mission — the port's collapsed equivalent of native's
    /// <c>ResetMission</c> + <c>GenerateMission</c> pair (which this port cannot
    /// reproduce in place because the world is generated once at
    /// <c>Mission.Assemble</c>, not re-generated on the next start). Covers:
    /// <list type="bullet">
    ///   <item>map load (file) or procedural MapGen (<c>g.MapGen</c>, P397);</item>
    ///   <item>config validation (Teams &gt;= 1, CivIds/SideNames lengths);</item>
    ///   <item><c>Mission.Assemble</c> (site-bound, core-resolved);</item>
    ///   <item>the <see cref="_mapGenMissions"/> tag (P402);</item>
    ///   <item>the P379 debug-mode test topology (<c>ApplyDebugTestTopology</c>);</item>
    ///   <item>the landing-bay resolver attach (P116) and <c>Stage = NotStarted</c> (P180).</item>
    /// </list>
    /// This is a pure refactor of the former loop body with byte-identical boot
    /// behaviour; boot tests must stay green.
    /// </summary>
    /// <param name="playerCreated">P871b — true when this mission is being
    /// assembled for a claimed lobby CREATE_MISSION_REQ: the wizard's own goal
    /// parameters stay authoritative, so the showcase goal rotation is skipped and
    /// the mission is stamped <see cref="Mission.PlayerCreated"/> (SIM-0146).</param>
    private Mission AssembleGameMission(GameConfig g, StaticCore core, HullLandingBayCache landingBays, WeaponMuzzleCache weaponMuzzles, StationLandingBayCache stationLandingBays, CollisionHullCache collisionHulls, bool playerCreated = false)
        => AssembleGameMissionWithOverrides(g, core, landingBays, weaponMuzzles, stationLandingBays, collisionHulls, playerCreated, null);

    private Mission AssembleGameMissionWithOverrides(GameConfig g, StaticCore core, HullLandingBayCache landingBays,
        WeaponMuzzleCache weaponMuzzles, StationLandingBayCache stationLandingBays, CollisionHullCache collisionHulls,
        bool playerCreated, TechBitOverrides? techOverrides)
    {
        // P802 — remember the config that produced this mission; the lobby civ
        // picker re-selects research plans through it (see Server.TeamCiv.cs).
        // Recorded here so boot AND the game-over rotation both register the
        // fresh mission.
        // P397 — procedurally generate this game's map instead of loading a
        // file when g.MapGen is set. The generator path is a pure addition:
        // with MapGen null (every existing config), the byte-for-byte
        // file-load path below runs unchanged.
        var goals = g.ResolveGoals(playerCreated || _config.Showcase.MapRotation is null);
        bool isShowcasePreset = !playerCreated && !RequireLanListeners &&
            (g.SkirmishPreset || _config.Showcase.TechMode == "research" || _config.Showcase.GoalRotation is not null);
        int homeMatch = _homeMatches.GetValueOrDefault(g) + 1;
        bool swapHomes = HomeAssignments.Swapped(g, homeMatch, _config.LiveSettings?.DebugMode == true);
        int civSeed = NextCivSeed(g);
        string goalDescription = "";
        // P871b — a player-created mission keeps the goals the player chose; the
        // operator's showcase rotation only applies to the configured worlds.
        if (!playerCreated && _config.Showcase.GoalRotation is { } rotation)
        {
            var previous = _goalRotations.GetValueOrDefault(g, (Match: 0, Index: -1));
            int index = rotation.Select(previous.Match, civSeed, previous.Index);
            goals = g.ValidateGoals(rotation.Entries[index].Goals with { }, _config.Showcase.MapRotation is null);
            goalDescription = $" goals={rotation.Entries[index].Name}({GoalRotationConfig.Describe(goals)})"
                + $" goalIndex={index} goalMatch={previous.Match + 1} previousGoalIndex={previous.Index}";
            _goalRotations[g] = (previous.Match + 1, index);
        }
        // P930 preset policy uses the native dtGameLength clock and expiry ranking
        // (Igc/igc.h:1162,1526-1528; FedSrv/fsmission.cpp:2337-2504).
        // Apply after goal selection, before map/world assembly, on boot and every
        // P439 rebuild. The cloned goals leave creator/rotation configuration intact.
        if (isShowcasePreset && _config.Showcase.MatchCapSeconds > 0)
            goals.GameLengthSeconds = (float)(goals.IsCountdownGame
                ? Math.Min(goals.GameLengthSeconds, _config.Showcase.MatchCapSeconds)
                : _config.Showcase.MatchCapSeconds);
        var civIds = MatchCivilizations.Rotate(g, MatchCivilizations.Resolve(g, core, civSeed, Tape), homeMatch);
        MissionMap map;
        var selectedMap = !playerCreated && _config.Showcase.MapRotation is not null ? NextMap(g) : ((MapRotationEntry Entry, int Seed, string Receipt)?)null;
        MapGenConfig? mg = selectedMap is { } selected ? selected.Entry.MapGen : g.MapGen;
        bool fromMapGen = mg is not null;
        int? strategyMapSeed = selectedMap?.Seed;
        // WP1 — one stream for everything a file map draws, in native's order: warps, then asteroids.
        MapGenParams? filePopulation = null;
        IMapRandom? fileRandom = null;
        MapGenParams? generatedFrom = null;
        if (fromMapGen)
        {
            // Generated station types must belong to the receiving civilization.
            var pmp = ToCoreParams(mg!, g.Teams, swapHomes ? civIds.Reverse().ToArray() : civIds, goals, selectedMap?.Seed ?? mg!.Seed ?? (SimulationRandom is { } mapSeedStream
                ? Allegiance.Core.Determinism.Rng.Next(mapSeedStream, Allegiance.Core.Determinism.TapeSites.MapSeedFromMission)
                : (int?)null), ResearchSettingsFor(g), Tape);
            strategyMapSeed = pmp.Seed;
            generatedFrom = pmp;
            map = MissionMapGenerator.Generate(pmp, core, _simNow, Tape);
            // P811 — one reproducible line per generated map: the topology,
            // the seed actually used (configured or freshly drawn) and the
            // resulting object counts, so `--map-seed N` rebuilds it exactly.
            Console.WriteLine($"[boot] game '{g.Name}' generating map: topology={mg!.Type}"
                + $" seed={pmp.Seed}" + (mg.Seed is null ? " (drawn)" : "")
                + $" ({map.Clusters.Count} sectors / {map.Warps.Count} warps / "
                + $"{map.Stations.Count} stations / {map.Asteroids.Count} asteroids)");
        }
        else if (selectedMap is { } fileSelection)
            map = _rotationFileMaps[fileSelection.Entry];
        else
        {
            var mapPath = Path.Combine(_config.ArtPath, ResolveCatalogMap(g));
            if (!File.Exists(mapPath)) throw new InvalidDataException($"map '{mapPath}' not found under artPath");
            var mapFile = IgcReader.ParseFile(mapPath);
            if (mapFile.Wrapper != IgcWrapper.DataSize)
                throw new InvalidDataException($"'{g.Map}' is not a map (wrapper {mapFile.Wrapper})");
            map = MissionMap.Load(mapFile);
        }
        if (!fromMapGen)
        {
            int fileSeed = selectedMap?.Seed ?? g.MapSeed ?? (SimulationRandom is { } fileSeedStream
                ? Allegiance.Core.Determinism.Rng.Next(fileSeedStream, Allegiance.Core.Determinism.TapeSites.MapSeedFromMission)
                : Allegiance.Core.Determinism.Rng.Next(Random.Shared, Tape, Allegiance.Core.Determinism.TapeStreams.Map,
                    Allegiance.Core.Determinism.TapeSites.MapSeedShared, int.MaxValue));
            filePopulation = MapGenParams.FileMapDefaults(g.Teams, fileSeed);
            fileRandom = MapRandomFactory.FromSeed(fileSeed, Tape);
            // Native lessons load their map without GenerateMission, so their warps stay
            // (training/trainingmission.cpp:781-782). Every other game moves them (Igc/missionigc.cpp:3913-3971).
            if (!LocalTraining) map = WarpPlacement.MoveFileWarps(map, core, fileRandom);
            // The rotation receipt already names its seed.
            if (selectedMap is null)
                Console.WriteLine($"[boot] game '{g.Name}' map file seed={fileSeed}" + (g.MapSeed is null ? " (drawn)" : ""));
        }

        if (g.Teams < 1)
            throw new InvalidDataException($"game '{g.Name}': teams must be >= 1, got {g.Teams}");
        if (g.CivIds.Length < g.Teams)
            throw new InvalidDataException($"game '{g.Name}': {g.Teams} teams but {g.CivIds.Length} civ ids");
        if (g.SideNames.Length < g.Teams)
            throw new InvalidDataException($"game '{g.Name}': {g.Teams} teams but {g.SideNames.Length} side names");
        // P799 — iLives must be a count or the unlimited sentinel (igc.h:1185,1007);
        // a negative value is a config error, not "extra lives".
        if (g.Lives < 0)
            throw new InvalidDataException($"game '{g.Name}': lives must be >= 0 (or {Allegiance.Core.Wire.MissionDef.UnlimitedLives} = unlimited), got {g.Lives}");

        if (g.StartingMoney is not (>= 0 and <= 9))   // igc.h:1424; also refuses NaN
            throw new InvalidDataException($"game '{g.Name}': startingMoney must be between 0 and 9, got {g.StartingMoney}");

        var sides = new SideSpec[g.Teams];
        for (int t = 0; t < g.Teams; t++)
            sides[t] = new SideSpec((short)t, g.SideNames[t], (short)civIds[t]);

        var researchPlans = SelectShowcasePlans(g, civIds);
        if (_config.Showcase.TechMode == "research" && !playerCreated && researchPlans.Count != g.Teams)
            Console.WriteLine($"[research-plan] WARNING game '{g.Name}': side(s) without a research plan: "
                + string.Join(",", Enumerable.Range(0, g.Teams).Where(t => !researchPlans.ContainsKey((short)t)).Select(t => $"{t}(civ {civIds[t]})")));
        map = HomeAssignments.Apply(map, swapHomes);
        string homeDescription = HomeAssignments.Describe(g, homeMatch, swapHomes, map) + MatchCivilizations.Describe(g, homeMatch);
        if (_config.Showcase.TechMode == "research") map = PrepareResearchMap(core, map, researchPlans, selectedMap?.Seed);
        var mission = Mission.Assemble(core, map, sides, _host, _simNow, new ResearchSettings
        {
            AllowDevelopments = g.AllowDevelopments,
            AllowShipyardPath = g.AllowShipyardPath, AllowExpansionPath = g.AllowExpansionPath,
            AllowTacticalPath = g.AllowTacticalPath, AllowSupremacyPath = g.AllowSupremacyPath,
            InitialMinersPerTeam = g.InitialMinersPerTeam,
        }, goals, techOverrides ?? g.ResolveTechBitOverrides(), SimulationRandom);
        // Research/rotating showcase and offline skirmish are authored presets.
        // A lobby-created world or LAN host keeps ordinary native deadline policy.
        mission.IsShowcasePreset = isShowcasePreset;
        mission.Cookie = ++_nextMissionCookie; // P883: unique for this server lifetime; never NA.
        mission.Skills = new SkillTelemetry(++_skillMatchNumber, mission.Sides.Select(s => s.Id));
        foreach (var (side, selection) in researchPlans)
        {
            mission.ResearchPlans[side] = selection.Plan;
            Console.WriteLine($"[research-plan] side {side}: {selection.Message}");
        }
        _homeMatches[g] = homeMatch;
        string mapName = selectedMap is { } choice
            ? choice.Entry.Map ?? $"gen:{Enum.Parse<MapGenType>(choice.Entry.MapGen!.Type, true)}" : g.Map;
        lock (_matchups) _matchups.Add(mission, (_skillMatchNumber, civSeed, goalDescription, homeDescription, selectedMap?.Receipt ?? "", mapName));
        BeginPlayMatch(mission);
        Console.WriteLine($"[matchup] mission #{_config.Games.IndexOf(g)} {MatchupDetails(mission)}");
        InitializeCivStrategy(mission, civSeed, fromMapGen ? $"gen:{mg!.Type}" : mapName, strategyMapSeed, swapHomes);
        mission.ShowcaseResearchTimeScale = _config.Showcase.TechMode == "research" ? _config.Showcase.ResearchTimeScale : 1;
        mission.ShowcaseIncomeMultiplier = _config.Showcase.IncomeMultiplier;
        mission.AllowDevelopments = g.AllowDevelopments;
        mission.AllowAlliedRip = g.AllowAlliedRip;
        // P856 — the two native create-game mission options, default off
        // (MissionParams::Reset zeroes bAllowFriendlyFire, igc.h:1246; sets
        // bAllowAlliedViz false, igc.h:1243). Same post-assembly wiring as
        // ShowMap/AllowAlliedRip: the flags are mission policy, not map data.
        mission.AllowFriendlyFire = g.AllowFriendlyFire;
        mission.AllowAlliedViz = g.AllowAlliedViz;
        // Native logs the option at mission generation (missionigc.cpp:4116
        // "Allow Friendly Fire: %s"); both options are logged here so an
        // operator can see what the advertised MISSIONDEF bits carry.
        Console.WriteLine($"[boot] game '{g.Name}' options: Allow Friendly Fire: {(g.AllowFriendlyFire ? "yes" : "no")}"
            + $", Allow Allied Viz: {(g.AllowAlliedViz ? "yes" : "no")}");
        mission.NpcWingmanAmmoResupply = g.NpcWingmanAmmoResupply;   // P767 / SIM-0100
        // P797 — the native mission options that reveal the map. Both default
        // false (igc.h:1244 bShowMap, igc.h:1313 bShowHomeSector), i.e. the port
        // now starts fogged exactly like native: a side knows its own stations
        // and whatever its scanners cover, nothing else.
        mission.ShowMap = g.ShowMap;
        mission.ShowHomeSector = g.ShowHomeSector;
        // P820c — bSquadGame (igc.h:1142): only a squad game derives a side's
        // squad / boots non-members / relays SET_TEAM_INFO (default false).
        mission.SquadGame = g.SquadGame;
        // P854 — private game by invitation. The port's config source is already in
        // memory, so the lists load here synchronously (native's async SQL window,
        // FedSrv.CPP:1307-1318, is normally nil here); the gates are nonetheless safe
        // if a future source defers LoadInvitations (empty lists ⇒ refuse, as native).
        mission.RequiresInvitation = g.SideInvitations.Values.Any(l => l is { Count: > 0 });
        mission.LoadInvitations(g.SideInvitations.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<string>)kv.Value));
        // P853 / SIM-0491 close-out — native CFSSide::AddInvitation renames a
        // squad-game side to the invited squad (SetSideName, fsside.cpp:78); the
        // model rename happens inside Mission.AddInvitation. No SET_TEAM_INFO
        // relay happens here: at assembly the mission is not yet registered
        // (GameSettings(mission) needs the live slot) and no peer is seated.
        // Every joining peer is seeded with the renamed side via SendSideRoster's
        // squad relay (Server.Lobby.cs — SET_TEAM_INFO carries the renamed
        // SideName, the same relay SetSideName's broadcast feeds).
        // P799 — MissionParams::iLives (igc.h:1185): the real per-player life
        // budget, defaulting to the unlimited sentinel. Sent verbatim in the
        // MISSIONDEF(38) slot the lives badge reads (console.cpp:812-817) and the
        // standard the server's own ghost gates compare deaths against.
        mission.Lives = g.Lives;
        mission.StartingMoneyMultiplier = g.StartingMoney;   // MA-037 — fStartingMoney, igc.h:1184
        mission.CrowdingPenaltyEnabled = _config.Sim.CrowdingEnabled;
        mission.HitLocations = _hitLocationLog?.Recorder();     // MA043 developer log; null = off
        mission.PartDamage = HasPartDamage(g) && _hullParts is { } parts ? new(parts) : null;   // MA-045, ruleset modern-1
        mission.NativeShipPhasesEnabled = _config.Sim.NativeShipPhases;
        mission.NativeCollisionQueueEnabled = _config.Sim.NativeCollisionQueue;
        Console.WriteLine($"[boot] sim.nativeShipPhases={mission.NativeShipPhasesEnabled} sim.nativeCollisionQueue={mission.NativeCollisionQueueEnabled} (P906 experimental; default off)");
        mission.NativeGotoPlanEnabled = _config.Sim.ResolveNativeGotoPlan();
        mission.SeenWarpRoutingEnabled = _config.LiveSettings?.SeenWarpRouting == true;
        Console.WriteLine($"[boot] liveSettings.seenWarpRouting = {mission.SeenWarpRoutingEnabled.ToString().ToLowerInvariant()} (P923; default off)");
        Console.WriteLine($"[boot] sim.nativeGotoPlan = {mission.NativeGotoPlanEnabled.ToString().ToLowerInvariant()} (native NPC travel; false = legacy port steering)");
        g.Treasure.Validate();
        mission.TreasureParameters = g.Treasure;
        if (fromMapGen) mission.PopulateGoalObjects(_simNow);
        else mission.PopulateFileMap(_simNow, filePopulation!, Tape, fileRandom);

        if (mg is not null)
        {
            mission.PopulateTreasures(_simNow, mg.PlayerSectorTreasures ?? 0,
                mg.NeutralSectorTreasures ?? 0, !goals.IsArtifactsGame && (mg.ArtifactsGame ?? false));
        }  // site bound; core resolved
        // P1142 E-03 — record the goal-object placement state so a pregame
        // mission-params goal edit can regenerate flags/artifacts at countdown
        // start (native's StartCountdown → GenerateMission, fsmission.cpp:1948-
        // 1953). The bits are the goal-type bits the placement followed; a flip
        // of either through MISSIONPARAMS triggers the in-place regeneration.
        _goalObjectPlacement[mission] = (mission.Goals.IsFlagsGame, mission.Goals.IsArtifactsGame);
        // P402 — remember whether this mission's map came from MapGen so the
        // debug-topology machinery below (and the join/death/respawn paths that
        // share its station helpers) can tell a generated arena from the real
        // m2xspiderw map. MISSIONDEF also advertises its ore counts (LM1).
        if (generatedFrom is not null) _mapGenMissions.Add(mission, generatedFrom);
        // P379 — DEBUG-MODE TEST TOPOLOGY. Gate the entire mini-map (spawn
        // placement, home-base station injection, and warp isolation) on the
        // single reusable liveSettings.debugMode flag (P378). When OFF the
        // production server behavior is byte-for-byte unchanged — nothing in
        // this block runs and no shared spawn/warp/station path is touched.
        // P402 — a MapGen-sourced mission (fromMapGen) takes the generated-arena
        // branch instead.
        if (_config.LiveSettings?.DebugMode == true)
            ApplyDebugTestTopology(mission, fromMapGen);
        // P509 — TEST-UNLOCK TECH GRANT. Applied at assembly (which both boot
        // and the P439/P480 game-over rotation call), so every side's
        // DevelopmentTechs already carries the required-tech union before ANY
        // joiner seats — thus CREATE_BUCKETS at join carries the full mask and
        // the docked shop's P468 filter + the investment screen (P487) agree
        // with the server's buy-gate from the very first tick. No-op (byte-
        // identical) unless liveSettings.testUnlock.enabled.
        ApplyTestUnlock(mission);
        // P180 — a real team-lobby/pre-game phase: the mission is born
        // NotStarted (the stage's genuine default) and only transitions to
        // Started when every side with at least one connected player has
        // readied (see the ready-up recompute + auto-start in the PLAYER_READY
        // handler).
        mission.Stage = MissionStage.NotStarted;                // pre-game hold until every side is ready
        // P116 — attach the landing-bay resolver to every sector so the
        // per-tick carrier-landing pass has real .cvh geometry to test.
        foreach (var sec in mission.Sectors) sec.LandingBays = landingBays;
        // P550 — attach the station landing-bay resolver so the dock pass runs
        // the real capgarage geometric test (native CstationIGC::InGarage).
        foreach (var sec in mission.Sectors) sec.StationLandingBays = stationLandingBays;
        // P621 — attach the collision-hull resolver so the ship↔ship/asteroid/
        // station passes collide against real .cvh hulls (native LoadCVH), with
        // a sphere fallback for a model with no .cvh.
        foreach (var sec in mission.Sectors) sec.CollisionHulls = collisionHulls;
        // P465c — attach the weapon-muzzle cache so Weapon.FireWeapon spawns
        // each round at its hardpoint frame (the server's real muzzle geometry).
        mission.WeaponMuzzles = weaponMuzzles;
        // P872/SIM-0146/0751 — creation stamps: the sim-time age CheckForNoShows
        // uses, the wall-clock moment GetContextName renders, and the mission id
        // (native m_missionID — boot order, one per configured game).
        mission.CreatedAt = _simNow;
        mission.CreatedWallTime = ClockTape is null
            ? DateTimeOffset.UtcNow
            : new DateTimeOffset(ClockTape.Read(Allegiance.Core.Determinism.TimeSources.UtcTicks,
                Allegiance.Core.Determinism.TapeSites.MissionCreatedWallTime), TimeSpan.Zero);
        mission.MissionId = (short)(_config.Games.IndexOf(g) + 1);   // native mission ids start at 1 (imission 0 is the NA sentinel)
        // P903 / SIM-0750: native GenerateMission marks the initial generation
        // before counting subsequent reuses (Igc/missionigc.cpp:3846-3857).
        // Rotation transfers the old generation state and advances it again.
        mission.BeginReplay();
        _missionConfigs[mission] = g;   // P802 — for a lobby civ's research-plan re-selection
        // P871b / SIM-0146 — the lobby-directed lifecycle (native's
        // "created before its players arrive", FedSrv.CPP:7867-7869): only these
        // missions are reaped when still empty after ten seconds. Configured,
        // admin, showcase and skirmish worlds keep the persistent default.
        mission.PlayerCreated = playerCreated;
        return mission;
    }

    private void PrintReady() =>
        Console.WriteLine($"[boot] server ready: {_missions.Count} mission(s), {_config.UpdatesPerSecond} upd/s " +
                          $"(period {_period * 1000:0.###} ms). Ctrl-C to stop.");

    /// <summary>
    /// P509 — the <c>testUnlock</c> tech grant for one assembled mission. No-op
    /// (byte-identical to P441/P444/P468/P488) unless
    /// <c>liveSettings.testUnlock.enabled</c>.
    /// <para>When enabled and <see cref="TestUnlockConfig.AllTech"/>, ORs the
    /// core's required-tech union (<see cref="StaticCore.ComputeRequiredTechUnion"/>)
    /// into every side's <see cref="Side.DevelopmentTechs"/> — the SAME bit OR
    /// native <c>ApplyDevelopmentTechs</c> performs on research (sideigc.h:194-210),
    /// so clients receive <c>SIDE_TECH_CHANGE(75)</c> through the real tech path.
    /// It does <b>not</b> mark any development completed: no <c>DEV_COMPLETED</c>,
    /// no global-attribute delta (<c>ApplyGlobalAttributeSet</c> is never invoked),
    /// so flight/combat stats stay unmodified — the buyability-only default the
    /// task specifies. P470's <c>GroupId &gt;= 0</c> drone-hull gate and P488's
    /// <c>IsObsolete</c> rule are untouched (they run downstream in the shop and
    /// the BUY_LOADOUT gate). Idempotent: re-ORing an already-granted mask
    /// changes nothing, so calling it again after a P480 migration (to announce
    /// the mask to now-connected peers) is safe and adds no spurious new-tech
    /// log lines. Runs on the sim/main thread; the side-group broadcast
    /// (<see cref="BroadcastSideTechChange"/>) fires for each side whenever it
    /// has connected peers in this mission.</summary>
    private void ApplyTestUnlock(Mission mission)
    {
        var tu = _config.LiveSettings?.TestUnlock;
        if (tu is not { Enabled: true }) return;

        var union = mission.Core.ComputeRequiredTechUnion();
        foreach (var hull in mission.Core.HullTypes.Values)
            if (tu.KeepShips.Contains(hull.ModelName, StringComparer.OrdinalIgnoreCase))
            {
                // Every later stage: a base that sells the third stage does not sell the first either.
                var next = hull;
                for (int stage = 0; stage < 16 && mission.Core.HullTypes.TryGetValue(next.SuccessorHullId, out next!); stage++)
                    union = Without(union, next.TtbmRequired, hull.TtbmRequired);
            }
        foreach (var side in mission.Sides)
        {
            var before = side.DevelopmentTechs;
            if (tu.AllTech)
                side.DevelopmentTechs = before.Or(union);
            bool changed = !union.IsSubsetOf(before);
            if (changed)
                Console.WriteLine($"[testunlock] side {side.Id} '{side.Name}': GRANTED all {union.PopCount} required-tech bits (dev mask {before.PopCount} -> {side.DevelopmentTechs.PopCount})");
            // Announce to the side's connected peers via SIDE_TECH_CHANGE (the
            // real tech path) whenever any are present — an already-connected
            // client (e.g. a P480-migrated player) must see the mask even
            // though it did not arrive via CREATE_BUCKETS at join.
            if (_peerShips.Any(kv => ReferenceEquals(kv.Value.Ship.Mission, mission) && kv.Value.Ship.SideId == side.Id))
                BroadcastSideTechChange(mission, side);
        }
    }

    /// <returns>The techs without those that <paramref name="next"/> needs and <paramref name="kept"/> does not.</returns>
    private static TechTreeBitMask Without(TechTreeBitMask techs, byte[] next, byte[] kept)
    {
        var bits = techs.ToBytes();
        for (int i = 0; i < bits.Length; i++) bits[i] &= (byte)~(next[i] & ~kept[i]);
        return new(bits);
    }

    /// <summary>Simulation work milliseconds, excluding cadence sleep.</summary>
    public event Action<double>? TickMeasured;

    /// <summary>
    /// One pass: pump transport events, advance the simulation clock by exactly
    /// one period and tick every mission, then sleep the real remainder to hold
    /// cadence. Measures the real pass cost with a Stopwatch and logs a tick
    /// that overran the period (never silently skips or accumulates — the sim
    /// clock is independent of real wall time).
    /// </summary>
    public void Tick() => TickCadence(TickWork());

    /// <summary>The work half of <see cref="Tick"/>: the simulation pass, its
    /// measurement and the time-dilation feed, with no cadence sleep. Returns the
    /// pass cost in seconds for <see cref="TickCadence"/>. In-process hosts call
    /// this under their simulation lock and sleep the cadence outside it, so the
    /// client's render thread is never blocked for the idle part of a tick.</summary>
    public double TickWork()
    {
        if (_shutdown) return 0;
        var sw = Stopwatch.StartNew();
        SimPass();
        sw.Stop();
        double cost = sw.Elapsed.TotalSeconds;
        TickMeasured?.Invoke(cost * 1000);
        // P618 — feed the measured tick cost to the load-driven time-dilation
        // controller (rate-limited; applies the new sim time scale from the next
        // tick and rebroadcasts to clients on change). Wall delta is consumed
        // here so the controller's rate limiting tracks real time even under an
        // overrun (no cadence sleep).
        ObserveTimeDilation(cost, ConsumeTidiWallDelta());
        return cost;
    }

    /// <summary>The cadence half of <see cref="Tick"/>: sleep the real remainder
    /// of the period after a pass that cost <paramref name="cost"/> seconds.</summary>
    public void TickCadence(double cost)
    {
        if (!_shutdown) SyncCadence(cost);
    }

    /// <summary>The simulation half of a tick, with no cadence sleep and no
    /// overrun accounting: pump + advance sim + tick every mission. Deterministic
    /// and fast, so tests can drive many ticks without wall-clock dependency.</summary>
    public void TickSim() { if (!_shutdown) SimPass(); }

    /// <summary>P600 — resolve the per-tick profiler from config + the
    /// <c>ALLEGIANCE_TICK_PROFILER</c> env var (env wins), and configure the
    /// static <see cref="TickProfiler"/> singleton. The env var is a
    /// one-string switch so a live run can profile without touching a config
    /// file: "1"/"true" enables log-only, "0"/"false" forces off, any other
    /// value is treated as the CSV output path. Interval comes from config, or
    /// the <c>ALLEGIANCE_TICK_PROFILER_INTERVAL</c> env var when present.</summary>
    /// <summary>
    /// P619 — print the ACTIVE garbage-collector mode at boot so a measurement
    /// run is attributable: <c>server</c> vs <c>workstation</c> (from
    /// <see cref="GCSettings.IsServerGC"/>, reflecting the runtime's actual GC,
    /// which the server csproj pins to server via <c>&lt;ServerGarbageCollection&gt;</c>)
    /// and <c>concurrent</c> vs <c>batch</c> (concurrent is the modern default and
    /// what <c>&lt;ConcurrentGarbageCollection&gt;</c> requests; it is OFF in
    /// <see cref="GCLatencyMode.Batch"/>). Matches the task's <c>[boot] gc =
    /// server/concurrent</c> contract.
    /// </summary>
    private static void LogGcMode()
    {
        string mode = GCSettings.IsServerGC ? "server" : "workstation";
        string concurrent = GCSettings.LatencyMode == GCLatencyMode.Batch ? "non-concurrent" : "concurrent";
        Console.WriteLine($"[boot] gc = {mode}/{concurrent}" +
            (GCSettings.IsServerGC ? " (server GC: multi-heap, scales with cores; recommended for 300+ players)" : ""));
    }

    private static void ApplyProfilerConfig(ProfilerConfig? cfg)
    {
        var resolved = ResolveProfilerConfig(cfg);
        TickProfiler.Configure(resolved.Enabled, resolved.Interval, resolved.Csv, resolved.SlowMs, resolved.SlowCapture);
    }

    // RS-H17: pure resolution seam; ApplyProfilerConfig still owns all side effects.
    internal static (bool Enabled, int Interval, string? Csv, double SlowMs, bool SlowCapture) ResolveProfilerConfig(ProfilerConfig? cfg)
    {
        bool enabled = cfg?.Enabled == true || Environment.GetEnvironmentVariable("ALLEGIANCE_BENCHMARK_METRICS") == "1";
        int interval = cfg?.ReportIntervalSeconds ?? 5;
        string? csv = cfg?.CsvPath;
        bool slowCapture = cfg?.SlowTickCapture ?? false;
        double slowMs = cfg?.SlowTickMs ?? 250;

        string? env = Environment.GetEnvironmentVariable("ALLEGIANCE_TICK_PROFILER");
        if (!string.IsNullOrEmpty(env))
        {
            if (env is "0" or "false" or "off") { enabled = false; }
            else if (env is "1" or "true" or "on") { enabled = true; csv = null; }
            else { enabled = true; csv = env; }        // a path → enabled with CSV
        }
        string? envInt = Environment.GetEnvironmentVariable("ALLEGIANCE_TICK_PROFILER_INTERVAL");
        if (!string.IsNullOrEmpty(envInt) && int.TryParse(envInt, out var iv) && iv > 0)
            interval = iv;
        // P619 — slow-tick capture: the env var arms it (even without the config
        // flag) and overrides the threshold, so a live attribution run on a busy
        // box needs only ONE env var, no config edit.
        string? envSlow = Environment.GetEnvironmentVariable("ALLEGIANCE_SLOW_TICK_MS");
        if (!string.IsNullOrEmpty(envSlow) && double.TryParse(envSlow, System.Globalization.CultureInfo.InvariantCulture, out var sm) && sm > 0)
        {
            slowCapture = true;
            slowMs = sm;
        }

        return (enabled, interval, csv, slowMs, slowCapture);
    }

    /// <summary>
    /// P889 — compute and print the one worker-pool sizing decision. Explicit
    /// config/env is applied by the two resolvers that follow; this method only
    /// states what the machine/profile/player count implies and why.
    /// </summary>
    private void ResolvePoolSizing()
    {
        _poolSizing = PoolSizingResolver.ResolveConfig(_config, processorCount: ConfigProcessorCountOverride);
        Console.WriteLine(_poolSizing.BootLine());
    }

    /// <summary>
    /// P603 — resolve the parallel per-peer broadcast build from config +
    /// the <c>ALLEGIANCE_BROADCAST_PARALLEL_BUILD</c> env var (env wins), clamp
    /// the degree of parallelism to <c>[1, ProcessorCount-1]</c>, print the
    /// active value at boot, and stamp it into the profiler's report header so
    /// every measurement is labelled. Since P889 the default comes from the
    /// sizing resolver (parallel, with a player-count-scaled worker cap, at the
    /// rig's player counts; serial for a small game); an explicit true/false or
    /// env value still wins, and false/0 selects the original serial broadcast
    /// path byte-for-byte.
    /// </summary>
    private void ResolveBroadcastParallelBuild()
    {
        var bc = _config.Broadcast;
        // P889 — the resolver is the default (P887's parallel at large player
        // counts); an explicit config value still wins.
        // An explicit maxDegreeOfParallelism presupposes the parallel build (it
        // had no meaning while the default was parallel); honour it as an
        // explicit selection, exactly as pre-P889 config did.
        bool enabled = bc?.ParallelBuild
            ?? (bc?.MaxDegreeOfParallelism is { } explicitDegree && explicitDegree > 0
                ? true : _poolSizing.ParallelBuild);
        string source = bc?.ParallelBuild is not null || bc?.MaxDegreeOfParallelism is > 0
            ? "config" : _poolSizing.Source;

        string? env = Environment.GetEnvironmentVariable("ALLEGIANCE_BROADCAST_PARALLEL_BUILD");
        if (!string.IsNullOrEmpty(env))
        {
            enabled = env is not ("0" or "false" or "off" or "");
            source = "env";
        }

        _broadcastParallelBuild = enabled;

        int ncpu = Math.Max(2, ConfigProcessorCountOverride ?? Environment.ProcessorCount);
        int resolvedWorkers = enabled && _poolSizing.BuildWorkers > 1 ? _poolSizing.BuildWorkers : ncpu - 1;
        int maxPar = bc?.MaxDegreeOfParallelism is { } m && m > 0 ? m : resolvedWorkers;
        // P889 — env override for the build degree (the scalar sibling of the
        // existing ALLEGIANCE_BROADCAST_PARALLEL_BUILD switch), so a measurement
        // can pin the P887 "cores-1" build without editing a config file.
        string? envWorkers = Environment.GetEnvironmentVariable("ALLEGIANCE_BROADCAST_MAX_PARALLELISM");
        if (!string.IsNullOrEmpty(envWorkers) && int.TryParse(envWorkers, out var envMax) && envMax > 0)
        {
            maxPar = envMax;
            source = "env";
        }
        _broadcastMaxParallelism = Math.Clamp(maxPar, 1, Math.Max(1, ncpu - 1));

        Console.WriteLine(enabled
            ? $"[boot] broadcast.parallelBuild = true — per-peer broadcast building runs in parallel (max {_broadcastMaxParallelism} workers, {source}); "
              + "payloads are byte-identical to serial mode; see P603."
            : $"[boot] broadcast.parallelBuild = false — serial broadcast building ({source}; payloads identical to parallel)");

        // Stamp the active value into the profiler report header so a parallel
        // measurement run can never be mistaken for a serial one.
        TickProfiler.SetLabel(enabled
            ? $"broadcast.parallelBuild=true (maxPar={_broadcastMaxParallelism})"
            : "broadcast.parallelBuild=false");
    }

    /// <summary>
    /// P605 — resolve the transport's send-draining mode from config +
    /// the <c>ALLEGIANCE_TRANSPORT_MODE</c> env var (env wins), plus the pool
    /// worker count from <c>transport.poolWorkers</c> /
    /// <c>ALLEGIANCE_TRANSPORT_POOL_WORKERS</c> (default about the core count).
    /// Prints the active mode at boot (so every server run is labelled) and
    /// stamps it into the profiler report header together with the broadcast
    /// flag. Default pool since P887 (the rig baseline). An unrecognized mode
    /// fails loudly (catches typos) rather than silently picking a path the
    /// operator didn't ask for.
    /// </summary>
    private void ResolveTransportMode()
    {
        var tc = _config.Transport;

        // P889 — a default boot takes the sizing resolver's mode; an explicit
        // transport.mode still wins, and the env override still beats both.
        string? envMode = Environment.GetEnvironmentVariable("ALLEGIANCE_TRANSPORT_MODE");
        string source = tc?.Mode is { Length: > 0 } ? "config" : _poolSizing.Source;
        string modeStr = tc?.Mode is { Length: > 0 } m
            ? m
            : _poolSizing.TransportMode == TransportMode.Pool ? "pool" : "thread-per-peer";
        if (!string.IsNullOrEmpty(envMode)) { modeStr = envMode; source = "env"; }

        _transportMode = ParseTransportMode(modeStr);

        int ncpu = Math.Max(1, ConfigProcessorCountOverride ?? Environment.ProcessorCount);
        int workers = tc?.PoolWorkers is { } w && w > 0
            ? w
            : _transportMode == TransportMode.Pool && _poolSizing.TransportWorkers > 0
                ? _poolSizing.TransportWorkers
                : ncpu;
        string? env;
        string? envW = Environment.GetEnvironmentVariable("ALLEGIANCE_TRANSPORT_POOL_WORKERS");
        if (!string.IsNullOrEmpty(envW) && int.TryParse(envW, out var ew) && ew > 0)
        {
            workers = ew;
            source = "env";
        }
        _transportPoolWorkers = workers;

        // P619c — bind the human liveness grace (transport layer) from config +
        // env (env wins). Default 60 s; the MCP bots keep the strict 30 s.
        int humanGrace = tc?.HumanGraceSeconds is { } hg && hg > 0 ? hg : 60;
        string? envHg = Environment.GetEnvironmentVariable("ALLEGIANCE_TRANSPORT_HUMAN_GRACE_SECONDS");
        if (!string.IsNullOrEmpty(envHg) && int.TryParse(envHg, out var ehg) && ehg > 0)
            humanGrace = ehg;
        TcpTransport.HumanGraceTimeout = TimeSpan.FromSeconds(humanGrace);

        // P813d — EXPERIMENTAL reliable-one-shot park lane. Default OFF (today's
        // behaviour unchanged); enabled only by an explicit
        // transport.reliableOneShot=true or ALLEGIANCE_TRANSPORT_RELIABLE_ONESHOT=1.
        bool reliableOneShot = tc?.ReliableOneShot == true;
        string? envRos = Environment.GetEnvironmentVariable("ALLEGIANCE_TRANSPORT_RELIABLE_ONESHOT");
        if (envRos is { Length: > 0 })
            reliableOneShot = envRos is "1" or "true" or "TRUE";
        _reliableOneShot = reliableOneShot;

        // P654 (H-15/H-02) — bind the connection/resource caps + frame cap +
        // data-phase read deadline from config (env wins). Defaults keep the
        // historical behaviour and accommodate the 200v200 rig only where the
        // rig's recommended config raises them (the per-IP cap in particular —
        // ~390 bots come from one Mac host).
        int maxConn = tc?.MaxConnections is { } mc && mc > 0 ? mc : 1024;
        int perIp = tc?.MaxConnectionsPerIp is { } pI && pI > 0 ? pI : 64;
        int pendHs = tc?.MaxPendingHandshake is { } ph && ph > 0 ? ph : 256;
        uint maxFrame = tc?.MaxFrameBytes is { } mf && mf > 0 ? (uint)mf : 64u * 1024;
        int dataFrameTo = tc?.DataFrameReadTimeoutSeconds is { } dt && dt > 0 ? dt : 30;
        // P1023 (R1-F6 lead) — the pre-logon deadline. Explicitly 0 disables it;
        // absent → 60 s. (Parsed as >= 0 so the "off" switch is honoured while an
        // absent/negative value falls back to the default.)
        int preLogonTo = tc?.PreLogonTimeoutSeconds is { } plt && plt >= 0 ? plt : 60;
        // P671 — the separate IDLE timeout (silence between frames), default 30 s
        // (native g_sDeadTime, clintlib.cpp:2047). A healthy client never hits it
        // because the shared client session keep-alive pings every 6 s.
        int idleTo = tc?.DataLinkIdleTimeoutSeconds is { } il && il > 0 ? il : 30;
        env = Environment.GetEnvironmentVariable("ALLEGIANCE_TRANSPORT_MAX_CONNECTIONS");
        if (!string.IsNullOrEmpty(env) && int.TryParse(env, out var emc) && emc > 0) maxConn = emc;
        env = Environment.GetEnvironmentVariable("ALLEGIANCE_TRANSPORT_MAX_PER_IP");
        if (!string.IsNullOrEmpty(env) && int.TryParse(env, out var epi) && epi > 0) perIp = epi;
        env = Environment.GetEnvironmentVariable("ALLEGIANCE_TRANSPORT_MAX_PENDING_HANDSHAKE");
        if (!string.IsNullOrEmpty(env) && int.TryParse(env, out var eph) && eph > 0) pendHs = eph;
        env = Environment.GetEnvironmentVariable("ALLEGIANCE_TRANSPORT_MAX_FRAME_BYTES");
        if (!string.IsNullOrEmpty(env) && int.TryParse(env, out var emf) && emf > 0) maxFrame = (uint)emf;
        env = Environment.GetEnvironmentVariable("ALLEGIANCE_TRANSPORT_DATA_FRAME_TIMEOUT_SECONDS");
        if (!string.IsNullOrEmpty(env) && int.TryParse(env, out var edt) && edt > 0) dataFrameTo = edt;
        env = Environment.GetEnvironmentVariable("ALLEGIANCE_TRANSPORT_IDLE_TIMEOUT_SECONDS");
        if (!string.IsNullOrEmpty(env) && int.TryParse(env, out var eil) && eil > 0) idleTo = eil;
        env = Environment.GetEnvironmentVariable("ALLEGIANCE_TRANSPORT_PRELOGON_TIMEOUT_SECONDS");
        if (!string.IsNullOrEmpty(env) && int.TryParse(env, out var eplt) && eplt >= 0) preLogonTo = eplt;
        TcpTransport.MaxConnections = maxConn;
        TcpTransport.MaxConnectionsPerIp = perIp;
        TcpTransport.MaxConnectionsLoopback = tc?.MaxConnectionsLoopback is { } own && own > 0 ? own : null;   // HO1
        TcpTransport.MaxPendingHandshake = pendHs;
        TcpTransport.ServerInboundMaxFrame = maxFrame;
        TcpTransport.DataFrameReadTimeout = TimeSpan.FromSeconds(dataFrameTo);
        TcpTransport.DataLinkIdleTimeout = TimeSpan.FromSeconds(idleTo);
        _preLogonTimeoutSeconds = preLogonTo;   // P1023 — 0 disables the pre-logon deadline

        // P654 (H-24) — bind the per-peer message/chat token-bucket (native's
        // chat budget) from config (env wins). Cited: c_chatBudgetMax=100 /
        // c_chatBudgetCost=20 (fsship.h:24-25); refill +1/tick (FedSrv.CPP:8287).
        // P762 / SIM-0145 — the native profile (100/20/+1) is selectable; the
        // default remains P654's dedicated-server 1000/20/+5.
        string cbProfile = tc?.ChatBudgetProfile ?? "dedicated";
        env = Environment.GetEnvironmentVariable("ALLEGIANCE_TRANSPORT_CHAT_BUDGET_PROFILE");
        if (!string.IsNullOrEmpty(env)) cbProfile = env;
        bool nativeChatBudget = string.Equals(cbProfile, "native", StringComparison.OrdinalIgnoreCase);
        int cbMax = nativeChatBudget ? 100 : 1000;
        int cbCost = 20;
        int cbRefill = nativeChatBudget ? 1 : 5;
        if (tc?.ChatBudgetMax is { } cm && cm > 0) cbMax = cm;
        if (tc?.ChatBudgetCost is { } cc && cc > 0) cbCost = cc;
        if (tc?.ChatBudgetRefillPerTick is { } cr && cr > 0) cbRefill = cr;
        env = Environment.GetEnvironmentVariable("ALLEGIANCE_TRANSPORT_CHAT_BUDGET_MAX");
        if (!string.IsNullOrEmpty(env) && int.TryParse(env, out var ecm) && ecm > 0) cbMax = ecm;
        env = Environment.GetEnvironmentVariable("ALLEGIANCE_TRANSPORT_CHAT_BUDGET_COST");
        if (!string.IsNullOrEmpty(env) && int.TryParse(env, out var ecc) && ecc > 0) cbCost = ecc;
        env = Environment.GetEnvironmentVariable("ALLEGIANCE_TRANSPORT_CHAT_BUDGET_REFILL");
        if (!string.IsNullOrEmpty(env) && int.TryParse(env, out var ecr) && ecr > 0) cbRefill = ecr;
        _chatBudgetMax = cbMax;
        _chatBudgetCost = cbCost;
        _chatBudgetRefillPerTick = cbRefill;

        Console.WriteLine(_transportMode == TransportMode.Pool
            ? $"[boot] transport mode = pool ({_transportPoolWorkers} workers) [{source}]"
            : $"[boot] transport mode = thread-per-peer [{source}]");

        // Compose a single report-header label covering both switchable modes
        // (P603 broadcast + P605 transport), so no measurement is ambiguous.
        string bcast = _broadcastParallelBuild
            ? $"broadcast.parallelBuild=true (maxPar={_broadcastMaxParallelism})"
            : "broadcast.parallelBuild=false";
        string trans = _transportMode == TransportMode.Pool
            ? $"transport=pool ({_transportPoolWorkers} workers)"
            : "transport=thread-per-peer";
        TickProfiler.SetLabel($"{bcast}; {trans}");
    }

    private static TransportMode ParseTransportMode(string modeStr)
        => modeStr.Trim().ToLowerInvariant() switch
        {
            "thread-per-peer" or "threadperpeer" or "thread" or "tpp" => TransportMode.ThreadPerPeer,
            "pool" or "workerpool" or "default" => TransportMode.Pool,
            _ => throw new InvalidDataException(
                $"unknown transport.mode '{modeStr}' (expected 'thread-per-peer' or 'pool'); "
                + "set it in server.json transport.mode or $ALLEGIANCE_TRANSPORT_MODE"),
        };

    /// <summary>
    /// P604 — resolve the per-peer ship-state update model from
    /// <c>broadcast.shipUpdateModel</c> config + the
    /// <c>ALLEGIANCE_SHIP_UPDATE_MODEL</c> env var (env wins), print it at
    /// boot, and stamp it into the profiler report header together with the
    /// P603 broadcast / P605 transport labels so every measurement is
    /// unambiguous. Default <c>"native"</c> since P887 (the rig baseline):
    /// the per-tick teammate <c>posBatch</c> stream is suppressed and remote-
    /// ship positions ride the native deviation-ranked HEAVY/LIGHT_SHIPS_UPDATE
    /// budget (P604). An explicit <c>"port"</c> selects the per-tick teammate
    /// <c>posBatch</c> stream. An unrecognized value fails
    /// loudly rather than silently picking a path the operator didn't ask for.
    /// </summary>
    private void ResolveShipUpdateModel()
    {
        var bc = _config.Broadcast;

        string model = bc?.ShipUpdateModel is { Length: > 0 } m ? m : "native";
        string? env = Environment.GetEnvironmentVariable("ALLEGIANCE_SHIP_UPDATE_MODEL");
        if (!string.IsNullOrEmpty(env)) model = env;

        _shipUpdateModel = ParseShipUpdateModel(model);
        _nativeShipUpdates = _shipUpdateModel == "native";

        Console.WriteLine($"[boot] broadcast.shipUpdateModel = {_shipUpdateModel} — "
            + (_nativeShipUpdates
                ? "native deviation-ranked HEAVY/LIGHT ship-update budget (no per-tick teammate SingleShipUpdate posBatch); see P604."
                : "port per-tick teammate SingleShipUpdate posBatch stream (selected explicitly)"));

        // Compose a single report-header label covering every switchable mode
        // (P603 broadcast + P605 transport + P604 ship-update model).
        string bcast = _broadcastParallelBuild
            ? $"broadcast.parallelBuild=true (maxPar={_broadcastMaxParallelism})"
            : "broadcast.parallelBuild=false";
        string trans = _transportMode == TransportMode.Pool
            ? $"transport=pool ({_transportPoolWorkers} workers)"
            : "transport=thread-per-peer";
        TickProfiler.SetLabel($"{bcast}; {trans}; shipUpdateModel={_shipUpdateModel}; broadcast.immutableSnapshot={_broadcastSnapshotEnabled}; broadcast.encodeOnce={_broadcastEncodeOnceEnabled}; broadcast.interestTiers={_broadcastInterestTiersEnabled}; sim.nativeShipPhases={_config.Sim.NativeShipPhases}; sim.nativeCollisionQueue={_config.Sim.NativeCollisionQueue}; sim.timeScale={_timeScale:R}");   // P612 — P604 label + sim time scale
    }

    private static string ParseShipUpdateModel(string modelStr)
        => modelStr.Trim().ToLowerInvariant() switch
        {
            "port" or "ports" => "port",
            "native" or "nat" or "default" => "native",
            _ => throw new InvalidDataException(
                $"unknown broadcast.shipUpdateModel '{modelStr}' (expected 'port' or 'native'); "
                + "set it in server.json broadcast.shipUpdateModel or $ALLEGIANCE_SHIP_UPDATE_MODEL"),
        };

    /// <summary>P600 — close the profiler's CSV handle at shutdown so the file is
    /// flushed and released cleanly (best-effort).</summary>
    private void ShutdownProfiler() => TickProfiler.Shutdown();

    /// <summary>
    /// P314 — run one <see cref="SimPass"/> stage inside an exception barrier.
    /// The per-tick broadcast/drain/post-update section historically had no
    /// exception containment: any escape — a misbehaving <see cref="Notable"/>
    /// subscriber, an over-limit <c>ExportShip.Encode</c>, a corrupt part —
    /// propagated all the way to the server's top-level catch and terminated the
    /// process (a single bad tick took the whole server down). A bad tick must
    /// instead degrade gracefully: log the failing stage with enough context to
    /// diagnose it, skip that stage for this tick, and keep simulating.
    /// <para>Returns <c>false</c> when the stage threw, so a caller that needs
    /// to sequence dependent work can observe the failure; every stage is
    /// independently barriered so one failure can't cascade into siblings.</para>
    /// </summary>
    private bool Step(string stage, Action action)
    {
        try
        {
            // P600 — per-stage bucket timing. The "step:"+stage string is built
            // only when the profiler is on, so the disabled path stays a plain
            // call with no per-tick allocation.
            if (TickProfiler.Instance is not null)
            {
                using (TickProfiler.Enter("step:" + stage))
                    action();
            }
            else
            {
                action();
            }
            return true;
        }
        catch (Exception e)
        {
            Console.WriteLine($"[simpass] stage '{stage}' threw {e.GetType().Name}: {e.Message}");
            Console.WriteLine(e.ToString());
            lock (_statsLock) _simPassStageFailures++;
            return false;
        }
    }

    /// <summary>
    /// P314 — the sole raiser of the public <see cref="Notable"/> spectator
    /// event, run through an exception barrier. A subscriber (e.g. the vizfight
    /// event feed) must never be able to stall or kill the server: one bad
    /// subscriber is logged and skipped, the rest of the tick continues.
    /// All <c>Notify(...)</c> call sites route through here.
    /// </summary>
    private void Notify(string text)
    {
        try
        {
            Notable?.Invoke(text);
        }
        catch (Exception e)
        {
            Console.WriteLine($"[notable] spectator subscriber threw on '{text}': {e.GetType().Name}: {e.Message}");
            Console.WriteLine(e.ToString());
        }
    }

    /// <summary>Standard loop body: tick until cancelled.</summary>
    public void Loop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            Tick();
            if (ct.IsCancellationRequested) break; // observe cancellation promptly after sleeping
        }
    }

    /// <summary>Run the loop for a bounded duration; returns total ticks.</summary>
    public long RunFor(TimeSpan duration, CancellationToken external = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(external);
        cts.CancelAfter(duration);
        Loop(cts.Token);
        return LoopIterations;
    }

    // P1023 (R1-F6 lead) — a peer that completed the transport greeting but has
    // not yet sent a VALIDATED logon is a pre-logon connection. The data-link
    // idle bound (TcpTransport.DataLinkIdleTimeout, 30 s) drops a peer that goes
    // silent, but a peer that keeps a trickle of VALID frames flowing (one every
    // ~29 s) restarts that bound forever: nothing in the port ever required a
    // logon, so such a connection holds a connection slot, a reader/pool slot, a
    // per-IP slot and per-peer state indefinitely without playing (verified by
    // P1023PreLogonTimeoutTests). Native keeps such a connection too —
    // FedSrvSiteBase::OnNewConnection is a debug log and "we don't do anything
    // until they login" (FedSrv.CPP:4536-4544), its only liveness bound being the
    // CLIENT-side ping watchdog g_sDeadTime = 30 (clintlib.cpp:2047,2063-2064),
    // which a non-client never honours — so this deadline is deliberate PORT
    // HARDENING, not parity. Default 60 s: a modern client (or MCP bot) logs on
    // within milliseconds of connecting, so 60 s never cuts a legitimate join;
    // it is twice native's link-dead tolerance, consistent with the existing
    // HumanGrace default. `transport.preLogonTimeoutSeconds: 0`
    // disables it. Owned by the simulation thread (set on the drain's
    // PeerJoinedEvt, cleared on a validated LOGONREQ / peer release).
    private readonly Dictionary<ConnectionId, long> _preLogonSinceMs = [];
    private int _preLogonTimeoutSeconds = 60;
    /// <summary>P1023 test seam — greeted peers still waiting for their first
    /// validated logon.</summary>
    internal int PreLogonPendingCount => _preLogonSinceMs.Count;
    /// <summary>P1023 — the effective pre-logon deadline in seconds (0 = off).</summary>
    internal int PreLogonTimeoutSeconds => _preLogonTimeoutSeconds;

    /// <summary>P1023 — drop every greeted peer that has not logged on within
    /// <see cref="_preLogonTimeoutSeconds"/>. Bounded by the live connection
    /// count (the accept path caps it), allocation-free when nothing expired.</summary>
    private void SweepPreLogonConnections()
    {
        if (_preLogonTimeoutSeconds <= 0 || _preLogonSinceMs.Count == 0) return;
        long now = Environment.TickCount64;
        long deadlineMs = _preLogonTimeoutSeconds * 1000L;
        List<ConnectionId>? expired = null;
        foreach (var (peer, since) in _preLogonSinceMs)
            if (now - since >= deadlineMs) (expired ??= []).Add(peer);
        if (expired is null) return;
        foreach (var peer in expired)
        {
            _preLogonSinceMs.Remove(peer);
            _host.Journal?.AdmissionTimeout(peer, _preLogonTimeoutSeconds);
            Console.WriteLine($"[conn] peer {peer} greeted but never logged on within {_preLogonTimeoutSeconds}s — dropping (P1023 pre-logon deadline; native keeps it: FedSrv.CPP:4536-4544)");
            _host.Transport?.ClosePeer(peer, DisconnectReason.PreLogonTimeout);
        }
    }

    private void HandleTransportEvent(ITransportEvent evt)
    {
        switch (evt)
        {
            case PeerJoinedEvt j:
                _consoleConnections.Add(j.Id);
                _preLogonSinceMs[j.Id] = Environment.TickCount64;   // P1023 — start its logon clock
                Console.WriteLine($"[conn] peer {j.Id} '{ConsoleText(j.Name)}' joined");
                lock (_statsLock) _connectionsJoined++;
                break;
            case PeerLeftEvt l:
                _consoleConnections.Remove(l.Id);
                _preLogonSinceMs.Remove(l.Id);   // P1023 — the logon clock dies with the peer
                // A disconnected peer can no longer command its ship, so it is
                // released from the broadcast set. P128: its ship is then
                // retired from the sector (SDR_LOGGEDOFF + removed) so it no
                // longer keeps flying under Mission.Update — the same cleanup
                // the graceful LOGOFF path runs through this same ReleasePeer.
                ReleasePeer(l.Id);
                Console.WriteLine($"[conn] peer {l.Id} left");
                break;
            case SessionLostEvt:
                Console.WriteLine("[conn] session lost");
                break;
            case ReceivedEvt r:
                CaptureReceived(r.Data);
                ProcessInboundPacket(r.From, r.Prepared ?? InboundPacket.Prepare(r.Data, decode: false));
                break;
        }
    }

    /// <summary>The connection-cleanup path for a departed peer — reused by
    /// both an abrupt transport drop (<see cref="PeerLeftEvt"/>) and a
    /// graceful <c>FM_CS_LOGOFF</c> (P127). Releasing the peer means dropping
    /// it from the broadcast/command sets (<c>_peerShips</c>,
    /// <c>_peerNames</c>) <b>and</b> (P128) retiring the ship it left behind:
    /// broadcasting <c>SHIP_DELETE(20, SDR_LOGGEDOFF)</c> to its sector peers
    /// and removing it from the sector so it no longer flies under
    /// <c>Mission.Update</c> — the port's analogue of native's
    /// <c>CFSShip::~CFSShip</c> → <c>AnnounceExit(NULL, SDR_LOGGEDOFF)</c> +
    /// <c>m_pShip->Terminate()</c> (fsship.cpp:58-68). Callers that fired
    /// because of LOGOFF also hold the original frame for its guaranteed echo
    /// before releasing. Idempotent: a second call (LOGOFF, then the
    /// transport's own OnPeerLeft) is a no-op.</summary>
    private void ReleasePeer(ConnectionId id) => ReleasePeerWithReason(id, QuitSideReason.LinkDead);

    /// <summary>P813c — release a peer whose departure the client requested (a
    /// graceful <c>FM_CS_LOGOFF</c>), which native treats as an immediate
    /// delete: <c>FedSrv.CPP:5801</c> deletes the player in the LOGOFF handler
    /// itself "so we can tell when we get there whether it was a dropped
    /// connection" (the <see cref="ReleasePeer"/> path,
    /// <c>FedSrv.CPP:4549-4566</c>). Reconnect grace therefore never holds a
    /// voluntary quit.</summary>
    private void ReleasePeerOnRequest(ConnectionId id) =>
        ReleasePeerWithReason(id, QuitSideReason.Quit, requested: true);

    /// <summary>P803 — a pilot leaving with gunners aboard hands the ship to the
    /// first turret gunner, the port of native <c>RemovePlayerFromSide</c>'s
    /// "They are leaving their team ... promote" (<c>fsmission.cpp:895-913</c>:
    /// <c>pship->Promote()</c> + <c>FM_S_PROMOTE</c> to the sector, or the side
    /// group when docked). The departing pilot, demoted into the vacated seat by
    /// <see cref="Ship.Promote"/>, is then unseated so its retirement deletes only
    /// its own (now empty) ship. Before this the gunner was simply detached and the
    /// carrier vanished from under it.</summary>
    private void PromoteHeirOnPilotExit(LiveShip live)
    {
        var ship = live.Ship;
        if (ship.ParentShip is not null) return;   // a gunner leaving: nothing to hand over
        var heir = ship.ChildShips.FirstOrDefault(c => c.TurretId is not null);
        if (heir is null) return;                  // observers only: the detach path below handles them
        var sector = ship.Sector;
        short? sideId = ship.SideId;
        _loadoutCommandDepth++;
        try { heir.Promote(); }
        finally { _loadoutCommandDepth--; }
        // Unseat the departing pilot (now a child of the heir) — it no longer
        // owns the hull, so it must not take the heir's ship down with it.
        if (ship.ParentShip is { } newCarrier)
        {
            if (ship.TurretId is { } seat)
                newCarrier.Weapons.FirstOrDefault(w => w.MountId == seat)?.SetGunner(null);
            newCarrier.RemoveChildShip(ship);
            ship.ParentShip = null;
            ship.TurretId = null;
        }
        var packet = new Promote { ShipidPromoted = heir.Id }.Encode();
        if (sector is not null)
            SendSectorWide(sector, packet);
        else
            foreach (var peer in _peerShips)
                if (peer.Value.Ship.SideId == sideId && ReferenceEquals(peer.Value.Ship.Mission, ship.Mission))
                    SendPeer(peer.Key, FedPacket.Pack([packet]));
        Console.WriteLine($"[promote] pilot ship {ship.Id} left — gunner {heir.Id} promoted to pilot -> PROMOTE(189) "
            + $"{(sector is not null ? $"sector {sector.Id} wide" : "side-wide (docked)")} (fsmission.cpp:895-913)");
    }

    private void ReleasePeerWithReason(ConnectionId id, QuitSideReason reason, bool requested = false, string message = "")
    {
        ForgetAiPilot(id);   // AP1D — before the play log takes its last look at the score
        EndPlaySession(id);
        // P281 — a pending side-select peer (logged on, not yet spawned) is
        // released the same way: drop it from the pending hold.
        _pendingSideSelect.Remove(id);
        // P646 (review finding M2) — finally remove this peer's buffered-byte
        // accounting entry NOW, on the sim thread, draining AFTER its queued
        // receives (the lane ordering guarantees every receive that preceded the
        // PeerLeftEvt/LOGOFF has already been released). Removing here (instead
        // of on the transport thread's OnPeerLeft) closes the race where a
        // receive queued just before the leave re-created the entry. Idempotent:
        // a second release (LOGOFF then OnPeerLeft) is a harmless no-op.
        _host.RemovePeerAccounting(id);
        _preLogonSinceMs.Remove(id);   // P1023 — retire the peer's logon clock on every release path
        // P315 — drop this peer's unsupported-fmid log-gate state so the
        // rate-limit table stays bounded by the live peer set.
        _unsupportedLog.Remove(id.Value);
        _turretLog.Remove(id.Value);
        _duplicateLogonLog.Remove(id.Value);   // P646 — trim with the peer (same rationale)
        _termsLog.Remove(id.Value);
        // M1 — release every remaining connection-scoped cache keyed by this
        // peer. The original ReleasePeer only freed _pendingSideSelect /
        // _peerShips / _peerNames / _playerReady / _pendingJoinRequests; the
        // status/cluster/ping trackers below were never freed, so a
        // long-uptime server with connection churn accumulated dead entries
        // indefinitely. Placed before the idempotent early-return so a second
        // release is also a no-op here.
        _lastStatusSector.Remove(id);
        _lastStatusTick.Remove(id);
        _lastClusterInfoTick.Remove(id);
        _lastPingQuery.Remove(id);
        bool computerPilot = _zombieMode && NoteInfectedDeparture(id);   // P1168b: while the login is still known
        var parkedIdentity = _peerIdentities.GetValueOrDefault(id);   // P813c — a resumed seat keeps its verified account
        _peerIdentities.Remove(id);
        _peerRequests.Remove(id);   // P480 — forget the retained LogonRequest with the peer
        RetireViewerUpdateCadence(id);
        bool botLogin = _botAuthenticated.Remove(id);
        _peerStandaloneIds.Remove(id);
        _adminAuthenticated.Remove(id);
        _harnessAuthenticated.Remove(id);
        _spectateSector.Remove(id);
        _peerShipUpdate.Remove(id); // P507 — release the per-peer ship-update cookie/counters with the peer
        // P967 (P963-07) — the P654 (H-24) chat-token budget is connection-scoped
        // state and native retires it with the player object (the budget lives on
        // CFSPlayer, fsship.cpp:950-978). It was removed only by the graceful
        // LOGOFF handler, so every abruptly disconnected peer that had chatted
        // left one permanent entry per historical connection id. Remove it here,
        // before the parked/early-return branches, so EVERY release path (drop,
        // LOGOFF, reconnect-grace park, second idempotent release) retires it
        // exactly once.
        RemoveChatBudget(id);
        // P1022 (R1 F7) — the credential-guessing counter is connection-scoped
        // state as well; retire it on every release path so the table stays
        // bounded by the live peer set (the per-address entries expire on their
        // own, see CredentialGuessGuard).
        _credentialGuesses.ForgetPeer(id);
        _missileLockPeers.Remove(id);
        if (!_peerShips.Remove(id, out var live))
        {
            // Idempotent second release (LOGOFF followed by the transport's own
            // OnPeerLeft) — the peer is already gone and its ship already retired.
            _peerNames.Remove(id);
            _playerReady.Remove(id);
            return;
        }

        // P866 / SIM-0580 — native OnDestroyConnection's counter bump
        // (FedSrv.CPP:4558-4562): a DROPPED connection that still had a player
        // attached increments cTimeouts (+ its per-second twin, drained from the
        // same window). A voluntary LOGOFF is not a timeout: native deletes the
        // player inside the LOGOFF handler first, so GetPlayerFromConnection
        // returns null and the block is skipped — mirrored by `requested`.
        // P866 — a player left the mission: native RemovePlayerFromMission's tail
        // marks the lobby dirty (fsmission.cpp:519-524) because the player counts
        // and slot availability changed.
        MarkLobbyDirty("player-left");
        if (!requested)
        {
            Counters.RecordTimeout();
            Console.WriteLine($"[conn] peer {id} ({ConsoleText(_peerNames.GetValueOrDefault(id) ?? "?")}) dropped without a logoff → cTimeouts={Counters.CTimeouts} (FedSrv.CPP:4558-4562)");
        }

        // M1 — the departing connection also keys the teammate-scoped caches
        // (the subject-ship dimension of the composite (recipient, ship)
        // keys), and the departing ship id keys the per-subject loadout
        // snapshot cache. Free every entry where the departing peer is the
        // recipient OR the departing ship is the subject; otherwise these
        // grow monotonically with connection churn.
        short departedShipId = live.Ship.Id;
        _teammateExportSent.RemoveWhere(e => e.Recipient == id || e.ShipId == departedShipId);
        _stationIdentitySent.RemoveWhere(e => e.Recipient == id);
        _playerInfoSent.RemoveWhere(e => e.Recipient == id || e.ShipId == departedShipId);
        // P884 — the P332 teammate-position latch is the same (recipient, ship)
        // shape as _teammateExportSent and had NO release path at all: every peer
        // that ever left (or every match that ever ended) left its pairs behind
        // for good. Free them with the peer exactly like the sibling latches.
        _teammatePositionSent.RemoveWhere(e => e.Recipient == id || e.ShipId == departedShipId);
        // P349 — the cross-side export latch gets the exact same treatment: free
        // every entry where the departing peer was the recipient OR the departing
        // ship was the subject, else it grows monotonically with connection churn.
        _crossSideExportSent.RemoveWhere(e => e.Recipient == id || e.ShipId == departedShipId);
        // P453 — the cross-side MINE export latch gets the same treatment: free
        // every entry where the departing peer was the recipient (the mine-id
        // subject dimension is not ship-linked — a mine's id is unrelated to any
        // ship id, so only the recipient dimension is released here).
        _crossSideMineExportSent.RemoveWhere(e => e.Recipient == id);
        // P797 — the static-object discovery latches follow the same rule (the
        // object-id dimension is not ship-linked, so only the recipient frees).
        _crossSideDiscoverySent.RemovePeer(id);
        _buildingEffectExportSent.RemoveWhere(e => e.Recipient == id);
        // P366 — the same-side NPC latches get the same treatment as their
        // teammates: free every entry where the departing peer was the recipient
        // OR the departing ship was the subject, else they grow monotonically
        // with connection churn (an NPC dying mid-mission frees its subjects).
        _sameSideNpcExportSent.RemoveWhere(e => e.Recipient == id || e.ShipId == departedShipId);
        foreach (var k in _lastSameSideNpcStatusTick
                     .Where(kv => kv.Key.Recipient == id || kv.Key.ShipId == departedShipId)
                     .Select(kv => kv.Key).ToList())
            _lastSameSideNpcStatusTick.Remove(k);
        foreach (var k in _teammateLoadoutVersionSent
                     .Where(kv => kv.Key.Recipient == id || kv.Key.ShipId == departedShipId)
                     .Select(kv => kv.Key).ToList())
            _teammateLoadoutVersionSent.Remove(k);
        _teammateLoadoutCache.Remove(departedShipId);
        foreach (var k in _lastTeammateStatusTick
                     .Where(kv => kv.Key.Item1 == id || kv.Key.Item2 == departedShipId)
                     .Select(kv => kv.Key).ToList())
            _lastTeammateStatusTick.Remove(k);
        // P604b — per-recipient teammate-refresh phase is recipient-scoped only
        // (the subject dimension is covered by _lastTeammateStatusTick above):
        // free the departing recipient's entry so it can't leak across churn.
        _nextTeammateRefreshTick.Remove(id);

        // P493 — the cross-side SHIP_STATUS latches get the same treatment: free
        // every entry where the departing peer is the recipient OR the departing
        // ship is the subject (the (recipient, ship) refresh tick), and every
        // (seeing-side, ship) visibility edge whose subject is the departing
        // ship — else they grow monotonically with connection churn.
        _statusSweepRemovalVersion++;
        foreach (var k in _crossSideShipStatusTick
                     .Where(kv => kv.Key.Item1 == id || kv.Key.Item2 == departedShipId)
                     .Select(kv => kv.Key).ToList())
            _crossSideShipStatusTick.Remove(k);
        foreach (var k in _crossSideShipStatusSeen
                     .Where(kv => kv.Key.ShipId == departedShipId)
                     .Select(kv => kv.Key).ToList())
            _crossSideShipStatusSeen.Remove(k);
        // P991 — the change gate's per-(side, subject) copies about the departing
        // ship. The recipient dimension needs nothing extra: every per-pair status
        // latch this peer owns is freed just above, and the gate's own copy of the
        // subject is the (side, ship) entry dropped here.
        DropShipStatusContent(departedShipId);
        // HUD-17 — free the departing ship's own-side Detected baseline (keyed by
        // subject ship id, so a departing peer's ship entry would otherwise leak
        // across connection churn / mission rotation id reuse).
        _shipDetected.Remove(departedShipId);

        // P813c (EXPERIMENTAL) — an UNREQUESTED drop first tries the reconnect
        // grace: the LiveShip is parked for the configured window and the native
        // removal below (the expiry behaviour) is deferred. A requested quit
        // (LOGOFF) never parks, and with the flag off this is a plain false, so
        // the path is the pre-P813c one byte-for-byte.
        // MA-018 — a kick (admin, moderator, owner, rank limits) names its own reason and is no lost connection.
        if (!requested && reason == QuitSideReason.LinkDead && TryParkLiveShip(id, live, reason, parkedIdentity, computerPilot, botLogin))
        {
            _peerNames.Remove(id);   // the RESUME re-registers both; the parked
            _playerReady.Remove(id); // lobby state comes back with the join burst
            return;
        }

        RetireDepartedPeer(live, reason, _peerNames.GetValueOrDefault(id), message);

        _peerNames.Remove(id);                     // P62: release the remembered name with the peer
        _playerReady.Remove(id);                   // P180: release the peer's lobby-ready flag with it
    }

    /// <summary>
    /// P813c — the native departure half of <see cref="ReleasePeerWithReason"/>,
    /// factored out so the reconnect-grace expiry runs the EXACT same code an
    /// immediate drop does: retire the ship (P128's port of
    /// <c>CFSShip::~CFSShip</c> → <c>AnnounceExit(NULL, SDR_LOGGEDOFF)</c> +
    /// <c>m_pShip-&gt;Terminate()</c>, <c>fsship.cpp:58-68</c>) and then announce the
    /// departure (leader succession, pending-join rejects, QUIT_MISSION, the
    /// win-by-inactive-sides check) — native's
    /// <c>RemovePlayerFromMission(QSR_LinkDead)</c>, <c>fsship.cpp:995</c>,
    /// reached from <c>OnDestroyConnection</c>, <c>FedSrv.CPP:4549-4566</c>.
    /// Called on the sim thread by both callers.</summary>
    private void RetireDepartedPeer(LiveShip live, QuitSideReason reason, string? playerName = null, string message = "")
    {
        var departureMission = live.Ship.Mission as Mission;
        short? departedSideId = live.Ship.SideId;
        if (departureMission is not null && departedSideId is not null)
            DropFlagOnSideDeparture(departureMission, live, departedSideId.Value);

        RetireShipOnDisconnect(live);

        // P178 — win-by-elimination (native fsmission.cpp:5371-5427 →
        // CheckForVictoryByInactiveSides). A peer just left (its ship retired),
        // which is the one moment a side can go empty of players; re-evaluate
        // whether this mission has reached its endgame state. Only on this real
        // departure path — never on the idempotent early-return above. Runs LAST
        // in this block (after succession + QUIT_MISSION, below) so those
        // announcements reach the still-original-mission peers BEFORE the win
        // check — which, when it declares an end, triggers the P439 rotation and
        // P480 migration that re-seat the surviving peers into a FRESH mission
        // (a peer already migrated is no longer an audience member of the old
        // mission). This matches native, where RemovePlayerFromSide (succession)
        // and the QUIT_MISSION send happen during removal and the
        // win-by-inactive-sides check runs later in the sim loop.
        if (departureMission is not null && departedSideId is not null)
        {
            var mission = departureMission;
            short departedSide = departedSideId.Value;
            // P183 — the RemovePlayerFromSide port's leader-succession
            // (fsmission.cpp:848-1099): if the departing ship was its side's
            // leader, promote a successor (or clear the role), broadcasting
            // SET_TEAM_LEADER / SET_MISSION_OWNER as needed. Runs BEFORE the
            // victory check so the surviving peers hear it while they still
            // belong to the original mission.
            // P864 / SIM-0504 — the departing leader's ship is ALREADY out of
            // _peerShips (removed in ReleasePeerWithReason), so the succession's
            // TransferCommandTime cannot resolve its PlayerScore to StopCommand
            // it. Fold the open command stint here, from the retained live ship,
            // so the departing commander's TimeCommanded is complete before the
            // successor is elected (native folds command time on Disconnect,
            // igc.h:5609-5611). A no-op for a non-leader (not commanding).
            // P1142 E-05 — native RemovePlayerFromMission's Disconnect
            // (fsmission.cpp:468-470) folds BOTH the played and the command
            // stints; DisconnectScore is the port of that pair (and the score
            // object's Connect window runs from game start / mid-game join,
            // never from lobby seat time).
            live.PlayerScore.DisconnectScore(_simNow);
            HandleLeaderSuccession(live.Ship);

            // P184 — a departing player's pending side-join request(s), if any,
            // must be cleared and each broadcast as DELPOSITIONREQ(DPR_Rejected)
            // (native RemovePlayerFromMission → RemoveJoinRequest(pfsPlayer, NULL),
            // fsmission.cpp:460-525 / 4938-4960). Usually at most one per ship in
            // this port.
            foreach (var pend in _pendingJoinRequests
                         .Where(kv => kv.Value.ShipId == live.Ship.Id).ToList())
            {
                _pendingJoinRequests.Remove(pend.Key);
                BroadcastDelPositionReq(mission, pend.Value.ShipId, pend.Value.SideId, DelPositionReqReason.Rejected);
            }

            // P183 — broadcast QUIT_MISSION(124) to the whole mission. This
            // disconnect path previously sent nothing telling remaining peers
            // "ship X quit the mission" — a real, live gap now closed.
            BroadcastQuitMission(mission, live.Ship.Id, reason, message);

            // P841 — the remaining RemovePlayerFromSide departure effects,
            // which native applies after its succession block:
            // donation re-pointing (fsmission.cpp:1046-1057) needs the
            // promoted leader, and the payday-to-treasury + old-player save
            // (fsmission.cpp:1042-1063, 2624-2680) round the body out.
            // P847 — the donation leg is stage-gated inside the helper, matching
            // native's `if (STAGE_STARTED || STAGE_STARTING)` wrapper.
            // P844 — these run BEFORE the deactivation below, exactly as
            // native: SaveAsOldPlayer is called in RemovePlayerFromMission
            // (fsmission.cpp:467-471) and GiveSideMoney in RemovePlayerFromSide
            // (fsmission.cpp:1141) BEFORE the fDeactivate → DeactivateSide call
            // (fsmission.cpp:1147-1149), so the old-player cache (and its
            // stamped time played) is already in place when DeactivateSide's
            // victory check ends the game and builds the game-over roster
            // (fsmission.cpp:3123-3135 walks m_oldPlayers).
            RePointDonationsAfterDeparture(mission, live, departedSide);
            ApplyDeparturePaydayAndOldPlayer(mission, live, departedSide, playerName);

            // P178 — win-by-elimination (native fsmission.cpp:5371-5427 →
            // CheckForVictoryByInactiveSides). P548 gates it with native's
            // peer-departure deactivation condition (fsmission.cpp:1147-1149):
            // a side is deactivated — which is what leads to the victory check —
            // ONLY when the mission has STARTED (stage != NotStarted) AND the
            // departing player's side just lost its last player
            // (HasPlayers(psideOld, false)). In a NotStarted lobby a drop must
            // never deactivate/end the mission; in Starting/Started it
            // deactivates only a side left empty.
            bool departingSideEmpty = !SideHasNonGhostPlayers(mission, departedSide);
            if (mission.Stage != MissionStage.NotStarted && departingSideEmpty)
                DeactivateSideForPeerDeparture(mission, mission.Sides.FirstOrDefault(s => s.Id == departedSide));
        }
    }

    /// <summary>P841 — the flag-drop half of native
    /// <c>CFSMission::RemovePlayerFromSide</c> (fsmission.cpp:875-893), run
    /// while the departing ship is still a live sector member: a departing
    /// flag carrier either respawns the flag at its home base (when outside
    /// the universe radius) or jettisons it as a <c>c_tcFlag</c> treasure at
    /// the ship's position; either way the carrier stops carrying it and the
    /// whole mission hears <c>GAIN_FLAG(NA, ship)</c>.</summary>
    private void DropFlagOnSideDeparture(Mission mission, LiveShip live, short departedSideId)
    {
        var ship = live.Ship;
        if (ship.Flag is not { } sidFlag) return;
        ship.Flag = null;   // pship->SetFlag(NA), FedSrv.CPP:11735
        if (ship.Sector is { } sector)
        {
            if (IsOutsideUniverse(mission, ship.Position))
                RespawnCarriedFlag(mission, sidFlag);
            else
            {
                var ft = ship.CreateFlagTreasure(sidFlag, SimNow, (uint)(SimNow * 1000));
                SendTreasureSpawnSectorWide(sector, ft);
            }
        }
        else
            RespawnCarriedFlag(mission, sidFlag);   // docked/unplaced: cannot jettison, return it home
        BroadcastGainFlag(mission, GainFlag.NA, ship.Id, bIsTreasureDocked: false, parttypeidDocked: 0);
        Console.WriteLine($"[depart] ship {ship.Id} left carrying flag of side {sidFlag} — flag returned/dropped (fsmission.cpp:875-893)");
    }

    /// <summary>P841 — the payday + old-player half of native
    /// <c>CFSMission::RemovePlayerFromSide</c>, applied after succession:
    /// <list type="number">
    /// <item><b>Payday-to-treasury</b> (fsmission.cpp:1042-1063): when the
    /// mission has started, the leaver's personal money plus their ship's
    /// full hardware value (<c>IshipIGC::GetValue</c>, shipIGC.h:396-406)
    /// goes to the old side's treasury (<c>GiveSideMoney</c>,
    /// fsmission.cpp:1777-1787), and the leaver's wallet is zeroed regardless
    /// of stage (<c>fsmission.cpp:1068</c>); the immediate
    /// <c>DoPayday</c> redistribution runs when the side still has peers to
    /// receive it.</item>
    /// <item><b>Old-player save</b> (fsmission.cpp:2624-2680
    /// SaveAsOldPlayer): the departed peer's score object is cached under
    /// (mission, name) so a same-name rejoin restores it
    /// (fsmission.cpp:378-401).</item>
    /// </list>
    /// </summary>
    private void ApplyDeparturePaydayAndOldPlayer(Mission mission, LiveShip live, short departedSideId, string? playerName)
    {
        // Old-player save (fsmission.cpp:2624). Native copies the live
        // PlayerScoreObject — whose TimePlayed the Connect/Disconnect pairs
        // keep current (igc.h:5602-5613). P1142 E-05 — the release path has
        // already run DisconnectScore (fsmission.cpp:468-470's Disconnect),
        // folding the open stint (from the score object's game-start-based
        // Connect window, never seat time) into the baseline, so the cached
        // score carries a truthful time played as-is (P844/SIM-0527: the
        // game-over roster's TimePlayed != 0 gate, fsmission.cpp:3124, must
        // pass). A departure after FinalizeMissionScores (game over, before
        // rotation) needs no fold either: the finalize ran the same
        // Disconnect (fsmission.cpp:3233) and DisconnectScore is idempotent.
        if (playerName is { Length: > 0 } name)
        {
            _oldPlayerScores[(mission, name)] = live.PlayerScore;
            _oldPlayerSideIds[(mission, name)] = departedSideId;   // P844/SIM-0527 — OldPlayerInfo.sideID
            _oldPlayerLastSideIds[(mission, name)] = live.LastSideId; // fsmission.cpp:2643
        }

        var ship = live.Ship;
        long payday = 0;
        if (mission.Stage is MissionStage.Started or MissionStage.Starting)
            payday = Math.Max(0, (long)live.Wallet.Money) + ShipFullValue(ship);
        live.Wallet.Money = 0;   // pfsPlayer->SetMoney(0), fsmission.cpp:1068 (unconditional)
        if (payday > 0 && mission.Sides.FirstOrDefault(s => s.Id == departedSideId) is { } side)
        {
            // GiveSideMoney(psideOld, payday), fsmission.cpp:1777-1787 — accrual plus
            // the immediate DoPayday split to the peers still on the side.
            GiveSideMoney(side, payday);
            Console.WriteLine($"[depart] ship {ship.Id}: payday {payday} -> side {departedSideId} treasury, paid out now (fsmission.cpp:1042-1063,1145,1777-1787)");
        }
    }

    /// <summary>The ship's full hardware value — hull price plus every
    /// mounted and cargo part at FULL price — the port of
    /// <c>IshipIGC::GetValue</c> (shipIGC.h:396-406). Unlike the docking
    /// refund (<c>RefundableShipValue</c>), free-spawn hardware counts at its
    /// full price: native's GetValue prices every part the ship carries,
    /// regardless of who paid for it.</summary>
    private long ShipFullValue(Ship ship)
    {
        // Native boarded ships have no base hull or parts (shipIGC.cpp:3619-3633).
        if (ship.ParentShip is not null) return 0;
        long value = ship.HullType.Price;
        foreach (var p in ship.Parts) value += PartValue(p.Type, p.Amount);
        foreach (var p in ship.CargoHold) if (p is { } part) value += PartValue(part.Type, part.Amount);
        return value;
    }

    /// <summary>P841 — re-point (or clear) every same-side auto-donate
    /// relationship that targeted the departing ship, the port of
    /// fsmission.cpp:1046-1057.
    /// <para><b>P847 — the native target is <c>pfsNewLeader</c>, which is NULL
    /// unless the LEAVER was the side's leader</b> (<c>CFSPlayer* pfsNewLeader</c>
    /// is only ever assigned inside the <c>rgShipIDLeaders[sideidOld] == shipid</c>
    /// succession block, fsmission.cpp:918-990). So every non-leader departure
    /// reaches this loop with <c>pfsNewLeader == NULL</c> and the native call is
    /// <c>SetAutoDonate(NULL, 0, false)</c> — the donors simply stop donating,
    /// they are NOT handed to the current leader. The leader case is already
    /// handled by <see cref="RetargetDonorsOffLeaver"/> inside
    /// <see cref="HandleLeaderSuccession"/>, so anything left here is a
    /// non-leader departure and must be cleared. The whole leg is inside
    /// native's stage gate (fsmission.cpp:1103), reproduced here.</para>
    /// Silent (<c>bSend:false</c>), matching native.</summary>
    private void RePointDonationsAfterDeparture(Mission mission, LiveShip departed, short departedSideId)
    {
        if (mission.Stage is not (MissionStage.Started or MissionStage.Starting)) return;   // fsmission.cpp:1103
        // Native's pfsNewLeader is non-null only when the LEAVER was the leader,
        // and that case is resolved by HandleLeaderSuccession before this runs —
        // so a donor still pointing at the departed ship is a non-leader case and
        // native clears it (SetAutoDonate(pfsNewLeader == NULL, 0, false)).
        foreach (var kv in _peerShips)
        {
            if (!ReferenceEquals(kv.Value.Ship.Mission, mission) || kv.Value.Ship.SideId != departedSideId) continue;
            if (!ReferenceEquals(kv.Value.Wallet.AutoDonateTarget, departed.Ship)) continue;
            SetAutoDonate(kv.Value, null, 0, bSend: false);
            Console.WriteLine($"[depart] ship {kv.Value.Ship.Id}: auto-donate to the departing non-leader cleared (fsmission.cpp:1046-1057, pfsNewLeader == NULL)");
        }
    }

    /// <summary>
    /// P128 — retire the zombie ship a departing peer leaves in the sector.
    /// The port's analogue of native's <c>CFSShip::~CFSShip</c>
    /// (fsship.cpp:58-68), which on destruction announces
    /// <c>SHIP_DELETE(NULL, SDR_LOGGEDOFF)</c> (<i>"client is gone, so waste
    /// their ship and everything about it"</i>, Messages.h:191) and then
    /// <c>m_pShip->Terminate()</c>. Three steps:
    /// <list type="number">
    /// <item><b>Detach any boarded children</b> — native Terminate "blows away
    /// the children" by setting each <c>SetParentShip(NULL)</c>
    /// (shipIGC.cpp:243-250), which ejects the child as an independent ship,
    /// not destroys it (shipIGC.cpp:3671-3700). This port's existing detach
    /// helper is <see cref="PerformLeave"/> — valid here because a boarded
    /// carrier is always docked (board gates on carrier <c>StationId != null</c>,
    /// Server.cs:2660-2662), so its docked gate passes; the same reuse the
    /// teleport bNewHull boot makes (Server.cs:3981-3982).</item>
    /// <item><b>Broadcast <c>SHIP_DELETE(20, SDR_LOGGEDOFF)</c></b> to the peers
    /// who can see the ship — the same sector-scoped audience the kill path
    /// uses for SDR_KILLED (P103; native instead addresses the whole mission
    /// group, fsship.cpp:213-219 — noted, matching this port's SHIP_DELETE
    /// convention).</item>
    /// <item><b>Remove the ship from its sector</b> via the same
    /// <c>_models.Remove</c> the death contract uses (Sector.cs:1082/1499), so
    /// it stops flying under Mission.Update — reusing the mechanism, not a
    /// second one.</item>
    /// </list>
    /// Runs on the server thread (called from <see cref="ReleasePeer"/>), same
    /// as the kill broadcasts. A ship with no sector (e.g. a peer that never
    /// got a validated logon) has nothing to retire.</summary>
    private void RetireShipOnDisconnect(LiveShip live)
    {
        PromoteHeirOnPilotExit(live);
        var ship = live.Ship;
        if (ship.Sector is not { } sector)
        {
            Console.WriteLine($"[logoff] ship {ship.Id} has no sector — nothing to retire");
            return;
        }

        // 1. Native "blow away the children": detach every boarded child
        //    (shipIGC.cpp:243-250) via the port's existing detach helper.
        foreach (var kid in ship.ChildShips.ToArray())
            PerformLeave(kid, ship);

        // 2. Broadcast SHIP_DELETE(20, SDR_LOGGEDOFF) to the sector audience.
        //    The departing peer is already out of _peerShips, so it is not a
        //    target — consistent with the kill path's audience construction.
        var targets = _peerShips
            .Where(kv => kv.Value.Ship.Sector == ship.Sector)
            .Select(kv => kv.Key)
            .ToArray();
        if (targets.Length > 0)
        {
            var delete = ShipDelete.ForLoggedOffShip(ship.Id);
            byte[] packet = FedPacket.Pack(new[] { delete.Encode() });
            foreach (var t in targets)
                SendPeer(t, packet);
        }
        Console.WriteLine($"[logoff] ship {ship.Id} — SHIP_DELETE(20) SDR_LOGGEDOFF -> {targets.Length} peer(s)");

        // 3. Remove the ship from its sector (the same _models.Remove the
        //    death contract uses, Sector.cs:1082/1499) so Mission.Update stops
        //    flying it. Nulling Sector mirrors native Terminate's
        //    GetCluster() → NULL.
        sector.Terminate(ship);                 // P754b: real termination (CmodelIGC::Terminate, modelIGC.cpp:55-61)
        ship.Sector = null;
    }

    /// <summary>Tear down in reverse of boot: stop the transport (joining its
    /// background threads), then drop the host. Idempotent.</summary>
    public void Shutdown()
    {
        if (_shutdown) return;
        _shutdown = true;
        _threadPoolTelemetry?.Dispose();
        _threadPoolTelemetry = null;
        TickProfiler.WindowReported -= EmitEgressWindow;
        ShutdownBroadcastTelemetry();
        // Heartbeat constructed last in Boot → torn down first, so its best-effort
        // deregister DELETE fires before the process tears down. Independent of the
        // transport shutdown (either order is fine) — kept first for reverse-of-boot clarity.
        _heartbeat?.Dispose();
        _heartbeat = null;
        _reservedCallsigns?.Dispose();
        _reservedCallsigns = null;
        _discoveryResponder?.Dispose();
        _discoveryResponder = null;
        CompleteBroadcastSnapshot();
        _broadcastPublisher?.Dispose();
        _broadcastPublisher = null;
        _host?.Transport?.Shutdown();
        _tickHashes?.Flush();        // RS-H04 — the opt-in full-offer-bytes side file
        _host?.Journal?.Dispose();   // RS-H02 — final flush + close of the tick-input tape
        ShutdownPlayLog();
        ShutdownMovementReport();
        ShutdownBattleLogs();
        _hitLocationLog?.Dispose();
        _hitLocationLog = null;
        if (_missions is not null) foreach (var mission in _missions) mission.Dispose();
        _missions?.Clear();
        DisposeRetiredMissions();
        foreach (var tail in _pendingRotations) tail.Old.Dispose();
        _pendingRotations.Clear();
        _loadedCoreLease?.Dispose();
        _loadedCoreLease = null;
        lock (_captureLock)
        {
            _captureStream?.Flush();
            _captureStream?.Dispose();
            _captureStream = null;
        }
        Console.WriteLine($"[shutdown] clean: {LoopIterations} ticks, {Overruns} overruns");
        // P600 — flush + release the profiler's CSV handle (best-effort).
        ShutdownUpdateCadence();
        ShutdownProfiler();
    }

    /// <summary>Dispose = <see cref="Shutdown"/>, so <c>using</c> guarantees the
    /// transport is torn down (no orphan threads) even when an assertion fails.</summary>
    public void Dispose() => Shutdown();

    /// <summary>Boot, then tick until SIGINT/SIGTERM, then shut down cleanly.
    /// Returns 0.</summary>
    public int RunAsync(string configPath, IReadOnlyList<(string Key, string Value)> cliOverrides)
    {
        Boot(configPath, cliOverrides);
        using var cts = new CancellationTokenSource();
        _ = Task.Run(() => ReadConsoleInput(Console.In, cts.Token));

        // On Linux use PosixSignalRegistration to intercept SIGINT (Ctrl-C) and
        // SIGTERM and cancel the loop, letting the loop break and teardown run.
        // Skip Console.CancelKeyPress there — it hooks the same signal and
        // doubling up invites ambiguity; it is the fallback for other platforms.
        if (OperatingSystem.IsLinux())
        {
            // PosixSignalContext.Cancel defaults to FALSE: .NET runs the callback
            // then lets the signal's default disposition terminate the process
            // unless we suppress it. Without ctx.Cancel = true a SIGTERM/SIGINT
            // would kill the server mid-loop and teardown would never run.
            using var sigint = PosixSignalRegistration.Create(PosixSignal.SIGINT, ctx => { cts.Cancel(); ctx.Cancel = true; });
            using var sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, ctx => { cts.Cancel(); ctx.Cancel = true; });
            Loop(cts.Token);
        }
        else
        {
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
            Loop(cts.Token);
        }

        Shutdown();
        return 0;
    }
}
