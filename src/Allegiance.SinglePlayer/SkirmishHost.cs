using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Tools.McpSpawner;
using Srv = Allegiance.Server.Server;

namespace Allegiance.SinglePlayer;

/// <summary>Owns the embedded sim and its bot supervisor for one local game.</summary>
public sealed partial class SkirmishHost : IDisposable, ISkirmishBotsObserver
{
    private readonly Srv _server;
    private readonly CancellationTokenSource _stop = new();
    private readonly object _simGate = new();
    private readonly ProcessLifetime _ownership = new();
    private readonly SemaphoreSlim _writes = new(1);
    private readonly ConcurrentDictionary<long, TaskCompletionSource<string?>> _pending = new();
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly bool _inProcess;
    private Process? _driver;
    private SkirmishBotsHost? _inProcessBots;
    private Thread? _ticker;
    private Task? _reader, _stderr;
    private InternetHostPublisher? _internet;
    private long _request, _heartbeat;
    private int _disposed;
    private readonly object _stopGate = new();
    private Task? _stopping;
    private Action[] _workerExits = [];
    private string? _failure;
    private int[] _workerIds = [];
    private int _focusSector = -1;
    public void SetFocusSector(short? sector) => Volatile.Write(ref _focusSector, sector ?? -1);
    private short? FocusSector { get { int sector = Volatile.Read(ref _focusSector); return sector < 0 ? null : (short)sector; } }
    private JsonElement _stats;
    private bool _decisionWarning;
    private readonly object _statsGate = new();
    private readonly List<double> _benchmarkTicks = [];
    private bool _measureTicks;
    public void BeginMeasurement() { lock (_benchmarkTicks) { _benchmarkTicks.Clear(); _measureTicks = true; } }
    public double[] TickSamples { get { lock (_benchmarkTicks) return _benchmarkTicks.ToArray(); } }
    public SkirmishOptions Options { get; }
    public SkirmishBudget Budget { get; }
    public ushort Port => _server.BoundPort;
    public bool Paused => _server.SinglePlayerPaused;
    public double SimulationSeconds => _server.SimNow;
    public string DirectoryPath { get; }
    /// <summary>The state in the newest heartbeat. SW1: <see cref="SkirmishBotsHealth.Slow"/> is not a failure.</summary>
    public SkirmishBotsHealth BotsHealth => (SkirmishBotsHealth)Volatile.Read(ref _botsHealth);
    private int _botsHealth;
    /// <summary>What the player is told is broken. A stop is final; silence ends with the next good answer.</summary>
    public string? Failure => Volatile.Read(ref _failure)
        ?? (BotsHealth == SkirmishBotsHealth.NotAnswering || _ready.Task.IsCompletedSuccessfully
            && Environment.TickCount64 - Interlocked.Read(ref _heartbeat) > SkirmishBotsHost.AnswerLimit.TotalMilliseconds
            ? "The bots are not answering. If this message stays, exit and start a new skirmish." : null);
    /// <summary>SW1 — something the player should know that needs nothing from them.</summary>
    public string? Notice => BotsHealth == SkirmishBotsHealth.Recovering ? "The bots are restarting. The match goes on." : null;
    public bool BotsAlive => _ready.Task.IsCompletedSuccessfully && _disposed == 0 && Failure is null;
    /// <summary>P1114 — the game's own process hosts the bots; no pid is reported.
    /// Latched at construction so a later environment change cannot split the mode.</summary>
    public bool InProcessBots => _inProcess;
    public int[] BotProcessIds => InProcessBots
        ? [] : _driver is { } driver ? new[] { driver.Id }.Concat(_workerIds).ToArray() : [];
    public JsonElement Stats { get { lock (_statsGate) return _stats; } }
    internal Srv Server => _server;
    internal T OnSimulation<T>(Func<Srv, T> action) { lock (_simGate) return action(_server); }

    private SkirmishHost(SkirmishOptions options, string directory)
    {
        // P1116 — the run's profile latches here: a panel run forces in-process
        // bots, refuses LAN/internet hosting and clamps the fleet to the sizes the
        // profile's budget can carry; a desktop run is the identity function.
        Options = options.Profile.Apply(options);
        _inProcess = Options.UsesInProcessBots;
        _server = new() { AllowSinglePlayerPause = !Options.HostLan, RequireLanListeners = Options.HostLan, RequireUdpIntroductions = Options.HostInternet,
            // MA-037 — null keeps the server's own random numbers.
            SimulationRandom = Options.StartSeed is { } seed ? new Random(seed) : null };
        PlayerSide = Options.StartAsSpectator ? null : Options.PlayerSide;
        // P889 — size the bot driver from the same shared-machine budget the
        // server resolver uses (client + bot reserve), not a flat "cores - 2".
        Budget = SkirmishBudget.ForOptions(Options, Environment.ProcessorCount);
        DirectoryPath = directory;
    }

    /// <summary>SW1 — a host with bots reported ready and no server loop, for tests that send their own heartbeats.</summary>
    internal static SkirmishHost ForHealthTests()
    {
        var host = new SkirmishHost(new() { InProcessBots = true }, Path.Combine(Path.GetTempPath(), SkirmishRunFiles.Prefix + Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(host.DirectoryPath);
        Interlocked.Exchange(ref host._heartbeat, Environment.TickCount64);
        host._ready.TrySetResult();
        return host;
    }
    /// <summary>SW1 — a command that waits for the driver's reply.</summary>
    internal Task<string?> PendingForHealthTests()
    {
        var pending = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[Interlocked.Increment(ref _request)] = pending;
        return pending.Task;
    }

    public static Task<SkirmishHost> StartAsync(SkirmishOptions options, string? driverPath = null,
        string? artwork = null, CancellationToken cancellationToken = default, string commanderPilotName = "skirmish-test-pilot")
        => StartInDirectoryAsync(options, Path.Combine(Path.GetTempPath(), SkirmishRunFiles.Prefix + Guid.NewGuid().ToString("N")),
            driverPath, artwork, cancellationToken, commanderPilotName);

    internal static async Task<SkirmishHost> StartInDirectoryAsync(SkirmishOptions options, string directory,
        string? driverPath = null, string? artwork = null, CancellationToken cancellationToken = default,
        string commanderPilotName = "skirmish-test-pilot")
    {
        var host = new SkirmishHost(options, directory);
        // P1116 — everything below reads the profile-applied options (a panel run's
        // clamped fleet and forced in-process bots), never the raw request.
        var o = host.Options;
        try
        {
            if (OperatingSystem.IsWindows()) Directory.CreateDirectory(directory);
            else Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var config = o.CreateConfig(artwork);
            if (o.HostLan) CheckHostedArtwork(config.ArtPath);
            if (o.HostInternet) await InternetHostPublisher.CheckLobbyAsync(o.InternetLobbyUrl, cancellationToken);   // before the long part of the start
            o.Core.RequireFiles(config.ArtPath);
            // A LAN game's password never reaches the temp folder; Boot takes the config below.
            if (!o.HostLan)
                await File.WriteAllTextAsync(Path.Combine(host.DirectoryPath, "server.json"), JsonSerializer.Serialize(config, Benchmark.BenchmarkJson.Default.ServerConfig), cancellationToken);
            host._server.TickMeasured += ms => { lock (host._benchmarkTicks) if (host._measureTicks && host._benchmarkTicks.Count < 100000) host._benchmarkTicks.Add(ms); };
            try { host._server.Boot(config); }
            catch (System.Net.Sockets.SocketException ex) when (o.HostLan)
            { throw new HostPortException($"LAN game port {o.HostPort} (TCP/UDP) is unavailable. Close the other host or choose another port.", ex); }
            catch (IOException ex) when (o.HostLan && ex.InnerException is System.Net.Sockets.SocketException)
            { throw new HostPortException($"Port {o.HostPort + 1} (UDP), with which friends find the game, is unavailable. Close the other host or choose another game port.", ex); }
            if (o.HostLan) host.WatchHosted();   // HO1
            host.WatchChallenge(commanderPilotName);
            (host._botArtwork, host._botPilot) = (config.ArtPath, commanderPilotName);   // AP1
            host._ticker = new Thread(host.Tick) { IsBackground = true, Name = "skirmish-server", Priority = ThreadPriority.BelowNormal };
            host._ticker.Start();
            if (host.InProcessBots)
            {
                // P1114 — the same bot code on threads in this process. Same
                // server, same loopback wire; the configuration that crossed the
                // process boundary as arguments and ~40 environment variables
                // arrives as one options object.
                host._inProcessBots = await SkirmishBotsHost.StartAsync(host.ToDriverOptions(config.ArtPath, commanderPilotName),
                    host, () => host.FocusSector, cancellationToken).WaitAsync(TimeSpan.FromMinutes(3), cancellationToken);
            }
            else
            {
                var start = new ProcessStartInfo(driverPath ?? FindDriver())
                {
                    UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
                    RedirectStandardError = true, WorkingDirectory = host.DirectoryPath, CreateNoWindow = true
                };
                if (start.FileName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                {
                    string dll = start.FileName;
                    start.FileName = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";
                    start.ArgumentList.Add(dll);
                }
                foreach (var arg in new[] { "127.0.0.1", host.Port.ToString(CultureInfo.InvariantCulture),
                    "--workers", host.Budget.Workers.ToString(CultureInfo.InvariantCulture), "--parent", Environment.ProcessId.ToString(CultureInfo.InvariantCulture),
                    "--skirmish", string.Join('/', host.DriverCounts) }) start.ArgumentList.Add(arg);
                if (o.PaceHomeDepartures) start.ArgumentList.Add("--pace-home");
                if (o.EarlyStrikeDeadline is { } finaleSeconds)
                { start.ArgumentList.Add("--early-strikes"); start.ArgumentList.Add(finaleSeconds.ToString(CultureInfo.InvariantCulture)); }
                if (o.StartSeed is { } startSeed)
                { start.ArgumentList.Add("--start-seed"); start.ArgumentList.Add(startSeed.ToString(CultureInfo.InvariantCulture)); }
                if (host.DriverPlayerSide is { } playerSide)
                { start.ArgumentList.Add("--player-side"); start.ArgumentList.Add(playerSide.ToString(CultureInfo.InvariantCulture)); }
                // Inherited by all workers: bound the runtime's compute concurrency and GC heaps.
                start.Environment["DOTNET_PROCESSOR_COUNT"] = host.Budget.CoresPerWorker.ToString(CultureInfo.InvariantCulture);
                start.Environment["DOTNET_gcServer"] = "0";
                // The two sides have two live-world gates. More preparation threads
                // contend for those gates; leave the runtime budget available to I/O.
                start.Environment["ALLEGIANCE_BOT_COMPUTE_THREADS"] = host.Budget.ComputeThreads.ToString(CultureInfo.InvariantCulture);
                start.Environment["ALLEGIANCE_ARTWORK_PATH"] = config.ArtPath;
                // P1160b — the bots plan with the core this server runs. Never inherited: a stock match has no value.
                if (o.Core.IsStock) start.Environment.Remove(SkirmishBotSettings.StaticCoreEnvVar);
                else
                {
                    start.Environment[SkirmishBotSettings.StaticCoreEnvVar] = o.Core.FileName;
                    // P1191 — and the pack it may come from: the child runs in another folder, so it may find no local.env.
                    if (Allegiance.Core.ExternalPaths.Resolve(Allegiance.Core.ExternalResourceKind.CrystalPack) is { Length: > 0 } pack)
                        start.Environment[Allegiance.Core.ExternalPaths.CrystalPackEnvVar] = Path.GetFullPath(pack);
                }
                start.Environment["ALLEGIANCE_BOT_LOD"] = Environment.GetEnvironmentVariable("ALLEGIANCE_BOT_LOD") ?? "on";
                start.Environment["ALLEGIANCE_LOCAL_PILOT"] = WirePilotName(commanderPilotName);
                // Private child environment: never inherited from another local match.
                start.Environment["ALLEGIANCE_SKIRMISH_COMMANDER"] = o.Commander == SkirmishCommander.You ? WirePilotName(commanderPilotName) : "";
                start.Environment[SkirmishBotSettings.CommanderSideEnvVar] = SkirmishBotSettings.SideValue(host.PlayerSide);
                if (o.HostLan)
                {
                    // Child-only configuration: never grant privilege from an inherited developer shell.
                    start.Environment.Remove("ALLEGIANCE_PRIVILEGE_SECRET");
                    start.Environment.Remove("ALLEGIANCE_BOT_SECRET");
                    start.Environment.Remove("ALLEGIANCE_BENCHMARK_METRICS");
                    start.Environment["ALLEGIANCE_LAN_PASSWORD"] = o.Password;
                }
                if (o.Seed is not null) start.Environment["ALLEGIANCE_BENCHMARK_METRICS"] = "1";
                var knobs = o.Knobs;
                start.Environment["ALLEGIANCE_BOT_ACCURACY"] = knobs.Accuracy.ToString(CultureInfo.InvariantCulture);
                start.Environment["ALLEGIANCE_BOT_REACTION"] = knobs.Reaction.ToString(CultureInfo.InvariantCulture);
                start.Environment["ALLEGIANCE_BOT_AGGRESSION"] = knobs.Aggression.ToString(CultureInfo.InvariantCulture);
                // P814 — item 4c: bot turret gunners ON by default; the setup screen
                // toggle reaches the driver through this env var (GunnerPolicy reads it).
                start.Environment["ALLEGIANCE_GUNNERS"] = o.BotGunners ? "on" : "off";
                host._driver = Process.Start(start) ?? throw new IOException("Bot driver failed to start");
                host._ownership.Attach(host._driver);
                host._stderr = SkirmishRunFiles.DrainLogAsync(host._driver.StandardError.BaseStream,
                    () => File.Create(Path.Combine(host.DirectoryPath, "driver.log")));
                host._reader = host.ReadAsync();
                // No worker may start before Windows job assignment has completed.
                try
                {
                    await host._driver.StandardInput.WriteLineAsync("start");
                    await host._driver.StandardInput.FlushAsync(cancellationToken);
                }
                catch (IOException ex) { throw new IOException("The program that flies the bots ended as soon as it was started. Reinstalling the game may help.", ex); }   // HO1
                await host._ready.Task.WaitAsync(TimeSpan.FromMinutes(3), cancellationToken);
            }
            if (o.HostInternet)
                host._internet = await InternetHostPublisher.StartAsync(host._server.UdpGameTransport!, o.InternetLobbyUrl,
                    o.GameName, host.Port, o.SeatCount + 12, () => host._server.LivePlayerCount, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return host;
        }
        catch (Exception ex)
        {
            if (ex is not OperationCanceledException) Interlocked.CompareExchange(ref host._failure, ex.Message, null);
            await host.StopAsync().ConfigureAwait(false);
            throw;
        }
    }

    // LOGON_REQUEST trims trailing spaces and encodes Latin-1; roster names
    // are fixed at 24 characters (clintlib's native player-name representation).
    internal static string WirePilotName(string name)
    {
        string wire = System.Text.Encoding.Latin1.GetString(System.Text.Encoding.Latin1.GetBytes(name)).TrimEnd(' ');
        return wire[..Math.Min(24, wire.Length)];
    }

    /// <summary>P1114 — the per-side bot counts this host asks the driver to spawn:
    /// the child's <c>--skirmish a/b</c> argument, or a measurement override.</summary>
    internal int[] DriverCounts
    {
        get
        {
            if (Options.BotCounts is { } counts) return counts;
            int[] pilots = [Options.SideSizes?[0] ?? Options.TeamSize, Options.SideSizes?[1] ?? Options.TeamSize];
            if (!Options.StartAsSpectator) pilots[Options.PlayerSide]--;   // the player's own place
            return pilots;
        }
    }

    /// <summary>SS2 — the side whose free place is the player's, as the driver is told. Null for a watcher, and for a
    /// measurement's own counts, where the driver goes by the counts as before.</summary>
    internal short? DriverPlayerSide => Options.StartAsSpectator || Options.BotCounts is not null ? null : Options.PlayerSide;

    /// <summary>MA-037 — the judge of this match, when it is played for a challenge.</summary>
    private Challenges.ChallengeMatch? _challenge;
    internal Challenges.ChallengeMatch? ChallengeMatch => _challenge;
    public Challenges.ChallengeStatus? ChallengeStatus => _challenge?.Status;
    public string? ChallengeStartCode => _challenge?.StartCode;

    /// <summary>Between boot and the first tick, so the start is described before anything moved.</summary>
    private void WatchChallenge(string pilot)
    {
        if (Options.Challenge is not { } challenge) return;
        string start = Challenges.ChallengeStart.Describe(_server.Missions[0], Options, Options.SideSizes ?? [Options.TeamSize, Options.TeamSize]);
        _challenge = new(challenge, WirePilotName(pilot), Challenges.ChallengeStart.Code(start));
        _server.MissionDecided = (mission, winner) => _challenge.Decided(_server, mission, winner);
        Console.WriteLine($"[challenge] '{challenge.Name}' version {challenge.Version}, start code {_challenge.StartCode}");
    }

    /// <summary>P1114 — the child's arguments and ~40 environment variables as one
    /// options object for the in-process driver.</summary>
    internal SkirmishDriverOptions ToDriverOptions(string artworkPath, string commanderPilotName)
    {
        var knobs = Options.Knobs;
        return new()
        {
            Host = "127.0.0.1", Port = Port, Workers = 1,
            SideCounts = DriverCounts,
            PaceHome = Options.PaceHomeDepartures,
            EarlyStrikeDeadline = Options.EarlyStrikeDeadline,
            StartSeed = Options.StartSeed,
            PlayerSide = DriverPlayerSide,
            Settings = new SkirmishBotSettings
            {
                // The in-process host has one worker and cannot set
                // DOTNET_PROCESSOR_COUNT; the same bounded decision-pass budget is
                // applied per manager instead.
                ComputeThreads = Budget.ComputeThreads,
                Lod = Environment.GetEnvironmentVariable("ALLEGIANCE_BOT_LOD") ?? "on",
                LocalPilot = WirePilotName(commanderPilotName),
                CommanderPilot = Options.Commander == SkirmishCommander.You ? WirePilotName(commanderPilotName) : "",
                CommanderSide = PlayerSide,
                BenchmarkMetrics = Options.Seed is not null,
                Accuracy = knobs.Accuracy, Reaction = knobs.Reaction, Aggression = knobs.Aggression,
                Gunners = Options.BotGunners,
                ArtworkPath = artworkPath,
                StaticCore = Options.Core.IsStock ? null : Options.Core.FileName,
                LanPassword = Options.HostLan ? Options.Password : null,
            }
        };
    }

    // P1114 — the two unsolicited driver messages, delivered directly instead of
    // over a pipe, into the exact handler the child path uses.
    Task ISkirmishBotsObserver.ReadyAsync(int[] processIds, JsonElement scenario, CancellationToken ct)
    {
        _workerIds = processIds;
        _workerExits = processIds.Select(ProcessLifetime.CaptureWorkerExit).ToArray();
        Interlocked.Exchange(ref _heartbeat, Environment.TickCount64);
        _ready.TrySetResult();
        return Task.CompletedTask;
    }

    Task ISkirmishBotsObserver.HealthAsync(SkirmishBotsHealth health, JsonElement stats, int[] processIds, CancellationToken ct)
    {
        ReadHealth(health, stats);
        return Task.CompletedTask;
    }

    /// <summary>The bots of the build that runs come first: a leftover of the other one can be days old (2026-12-30).</summary>
    internal static string[] DriverBuilds(string running) =>
        running.Split('/', '\\').Contains("Release") ? ["Release", "Debug"] : ["Debug", "Release"];

    public static string FindDriver()
    {
        string name = OperatingSystem.IsWindows() ? "allegiance-mcp.exe" : "allegiance-mcp";
        string bundled = Path.Combine(AppContext.BaseDirectory, "bot-driver", name);
        if (File.Exists(bundled)) return bundled;
        foreach (var origin in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
            for (var root = new DirectoryInfo(origin); root is not null; root = root.Parent)
                if (File.Exists(Path.Combine(root.FullName, "AllegianceCore.slnx")))
                    foreach (var configuration in DriverBuilds(AppContext.BaseDirectory))
                    {
                        string path = Path.Combine(root.FullName, "tools", "allegiance-mcp", "bin", configuration, "net10.0", name);
                        if (File.Exists(path)) return path;
                    }
        throw new FileNotFoundException("Skirmish bot driver missing. Reinstall the player bundle or build tools/allegiance-mcp.");
    }

    private void Tick()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                // Work (incl. automatic time dilation) under the lock; the cadence
                // sleep outside it, so the observer's per-frame Observe never waits
                // out the idle part of a tick.
                double cost;
                lock (_simGate)
                {
                    cost = _server.TickWork();
                    _challenge?.AfterTick(_server);
                    if (_finalTape is { } tape) _server.SampleFinalTape(tape, _server.Missions[0]);   // FS1
                }
                _server.TickCadence(cost);
            }
        }
        catch (Exception ex) { Fail("Embedded server stopped: " + ex.Message); }
    }

    private void Fail(string message)
    {
        lock (_stopGate)
        {
            if (_disposed != 0) return;
            Interlocked.CompareExchange(ref _failure, message, null);
        }
        _ready.TrySetException(new IOException(message));
        foreach (var (_, pending) in _pending) pending.TrySetResult(message);
    }

    // "state" is SW1's; without it the older healthy bit tells running from stopped.
    internal void ReadHealth(JsonElement root) => ReadHealth(root.TryGetProperty("state", out var state)
        ? Enum.Parse<SkirmishBotsHealth>(state.GetString()!)
        : root.GetProperty("healthy").GetBoolean() ? SkirmishBotsHealth.Running : SkirmishBotsHealth.Stopped, root.GetProperty("stats").Clone());

    // Only a stop fails the match and its pending commands. Late or silent workers and
    // a recovery can all end well, and so can a decision streak.
    private void ReadHealth(SkirmishBotsHealth health, JsonElement stats)
    {
        Interlocked.Exchange(ref _heartbeat, Environment.TickCount64);
        Volatile.Write(ref _botsHealth, (int)health);
        // Workers that ended or are being replaced have no numbers: the last known ones stay.
        if (health is not (SkirmishBotsHealth.Stopped or SkirmishBotsHealth.Recovering))
            lock (_statsGate) _stats = stats;
        if (health == SkirmishBotsHealth.Stopped)
        {
            Fail("A bot worker stopped. Exit and start a new skirmish.");
            return;
        }

        int worst = 0;
        if (stats.ValueKind == JsonValueKind.Object && stats.TryGetProperty("decisionFailures", out var failures))
        {
            worst = failures.GetProperty("consecutiveWorkerPasses").GetInt32();
            foreach (var bot in failures.GetProperty("bots").EnumerateArray())
                worst = Math.Max(worst, bot.GetProperty("consecutiveBotPasses").GetInt32());
        }
        bool degraded = worst >= 3;
        if (degraded && !_decisionWarning)
            Console.Error.WriteLine($"[skirmish] Bot decisions degraded ({worst} consecutive failed passes). See worker logs.");
        _decisionWarning = degraded;
    }

    private async Task ReadAsync()
    {
        try
        {
            while (await _driver!.StandardOutput.ReadLineAsync() is { } line)
            {
                if (_stop.IsCancellationRequested) continue;
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                switch (root.GetProperty("type").GetString())
                {
                    case "ready" when !_ready.Task.IsCompleted:
                        _workerIds = root.GetProperty("pids").Deserialize<int[]>()!;
                        _workerExits = _workerIds.Select(ProcessLifetime.CaptureWorkerExit).ToArray();
                        Interlocked.Exchange(ref _heartbeat, Environment.TickCount64);
                        _ready.TrySetResult();
                        break;
                    case "health":
                        ReadHealth(root);
                        await _writes.WaitAsync(_stop.Token);
                        try
                        {
                            int focus = Volatile.Read(ref _focusSector);
                            var command = new SkirmishFocusCommand(Interlocked.Increment(ref _request), "focus", focus < 0 ? null : (short)focus);
                            await _driver!.StandardInput.WriteLineAsync(JsonSerializer.Serialize(command, SkirmishProtocolContext.Default.SkirmishFocusCommand).AsMemory(), _stop.Token);
                            await _driver.StandardInput.FlushAsync(_stop.Token);
                        }
                        finally { _writes.Release(); }
                        break;
                    case "reply":
                        if (_pending.TryGetValue(root.GetProperty("id").GetInt64(), out var pending))
                            pending.TrySetResult(root.GetProperty("error").GetString());
                        break;
                }
            }
            Fail("Bot driver exited. Exit and start a new skirmish. Log: " + DirectoryPath);
        }
        catch (Exception ex)
        {
            Fail("Bot driver connection lost: " + ex.Message);
            // A broken protocol or a cancelled focus write does not close the pipe.
            try { await _driver!.StandardOutput.BaseStream.CopyToAsync(Stream.Null).ConfigureAwait(false); }
            catch (IOException) { } // The read end itself has failed.
        }
    }

    public async Task SetPausedAsync(bool paused, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed != 0, this);
        if (Options.HostLan) throw new InvalidOperationException("LAN games cannot be paused.");
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct, _stop.Token);
        ct = lifetime.Token;
        long id = InProcessBots ? 0 : Interlocked.Increment(ref _request);
        var reply = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!InProcessBots) _pending[id] = reply;
        try
        {
            if (_inProcessBots is { } bots)
            {
                // P1114 — the driver command without the pipe.
                await bots.PauseAsync(paused, ct);
            }
            else
            {
                await _writes.WaitAsync(ct);
                try
                {
                    await _driver!.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { id, command = "pause", paused }).AsMemory(), ct);
                    await _driver.StandardInput.FlushAsync(ct);
                }
                finally { _writes.Release(); }
                var error = await reply.Task.WaitAsync(SkirmishBotsHost.AnswerLimit, ct);
                if (error is not null) throw new IOException(error);
            }
            lock (_simGate)
            {
                ct.ThrowIfCancellationRequested();
                _server.SetSinglePlayerPaused(paused);
            }
        }
        finally { if (!InProcessBots) _pending.TryRemove(id, out _); }
    }

    public void Dispose() => StopAsync().GetAwaiter().GetResult();

    public Task StopAsync()
    {
        lock (_stopGate)
        {
            if (_stopping is not null) return _stopping;
            Interlocked.Exchange(ref _disposed, 1);
            string? failure = Failure;
            return _stopping = Task.Run(() => Stop(failure));
        }
    }

    private void Stop(string? failure)
    {
        _stop.Cancel();
        EndAiPilot();   // AP1 — before the bots, whose settings it may use
        EndCommandMoves();   // AC1
        _internet?.Dispose();
        if (Options.HostLan)
        {
            _ticker?.Join();
            lock (_simGate) _server.EndLanHost();
            // Bound drain time for the guaranteed departure on TCP and UDP.
            Thread.Sleep(250);
        }
        foreach (var (_, pending) in _pending) pending.TrySetResult("Skirmish stopped");
        if (_inProcessBots is { } bots)
        {
            // P1114 — stop the in-process driver: cancel the heartbeat, join its
            // worker (bot loops, bot sockets) and retire the run configuration
            // before the server closes.
            try { bots.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            { Console.Error.WriteLine("[skirmish] in-process bot driver stop: " + ex.Message); }
            _inProcessBots = null;
            _ownership.Dispose();
        }
        else if (_driver is { } driver)
        {
            // Closing a redirected writer can itself block on a full pipe. Keep
            // the grace period independent of it and of any in-flight write.
            var closeInput = Task.Run(() =>
            {
                _writes.Wait();
                try { driver.StandardInput.Close(); }
                catch (IOException) { } // Already closed by the child.
                finally { _writes.Release(); }
            });
            if (!driver.WaitForExit(5000))
            {
                try { driver.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) when (driver.HasExited) { }
                catch (System.ComponentModel.Win32Exception ex)
                { Console.Error.WriteLine("[skirmish] waiting for driver after tree kill failed: " + ex.Message); }
                driver.WaitForExit();
            }
            _ownership.WaitForChildren(driver.Id);
            _ownership.Dispose();
            try { Task.WhenAll(closeInput, _reader ?? Task.CompletedTask, _stderr ?? Task.CompletedTask).GetAwaiter().GetResult(); }
            catch (IOException ex) { Console.Error.WriteLine("[skirmish] driver pipe closed: " + ex.Message); }
            foreach (var waitForExit in _workerExits) waitForExit();
            driver.Dispose();
        }
        else _ownership.Dispose();
        _ticker?.Join();
        _seatChanges.Wait();
        try { lock (_simGate) _server.Dispose(); }
        finally { _seatChanges.Release(); }
        _stop.Dispose();
        SkirmishRunFiles.Finish(DirectoryPath, failure);
    }
}
