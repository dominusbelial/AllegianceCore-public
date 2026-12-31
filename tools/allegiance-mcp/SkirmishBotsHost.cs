using System.Text.Json;
using System.Text.Json.Nodes;

namespace Allegiance.Tools.McpSpawner;

/// <summary>
/// P1114 — receives the game-owned driver's two unsolicited messages. The
/// standalone driver writes them to its private stdout protocol; an in-process
/// driver hands them to the host directly.
/// </summary>
public interface ISkirmishBotsObserver
{
    /// <summary>The fleet is spawned. <paramref name="processIds"/> is empty for an in-process run.</summary>
    Task ReadyAsync(int[] processIds, JsonElement scenario, CancellationToken ct);
    /// <summary>The periodic heartbeat: the workers' merged performance report, with a late
    /// worker's last known numbers.</summary>
    Task HealthAsync(SkirmishBotsHealth health, JsonElement stats, int[] processIds, CancellationToken ct);
}

/// <summary>
/// P1114 — the skirmish bot driver as a library entry point. It owns one
/// supervisor (one worker over <c>--workers</c> child processes, or one
/// <see cref="InProcessWorker"/> on threads inside this process), spawns the
/// scenario through the same <c>spawn_scenario</c> tool call, publishes
/// ready/health to the observer and serves focus, pause and seat commands.
/// The wire to the server is unchanged in both modes: the bots are ordinary
/// clients on loopback TCP.
/// </summary>
public sealed class SkirmishBotsHost : IAsyncDisposable
{
    /// <summary>SW1 — how long one heartbeat waits for answers before it goes out without them.</summary>
    internal static readonly TimeSpan AnswerPatience = TimeSpan.FromMilliseconds(1500);
    /// <summary>
    /// SW1 — how long living bots may stay silent before the player is told, and how long a command waits
    /// for them. Measured: with four busy programs per core a working worker needed up to 25.6 s for one
    /// answer, with eight 45.8 s (<c>BOT_WORKER_MESSAGE_SW1.md</c>). The bots run at idle priority.
    /// </summary>
    public static readonly TimeSpan AnswerLimit = TimeSpan.FromSeconds(60);

    private readonly WorkerSupervisor _supervisor;
    private readonly ISkirmishBotsObserver _observer;
    private readonly Func<short?>? _focus;
    private readonly IDisposable? _environment;
    private readonly CancellationTokenSource _stop = new();
    private readonly Dictionary<short, string> _vacantHulls = new();
    private CancellationTokenSource? _lifetime;
    private Task _health = Task.CompletedTask;
    private short? _playerSide;
    private int _disposed;

    public bool Healthy => _supervisor.Healthy;
    /// <summary>Worker pids, as the <c>ready</c> message reported them. Empty in-process.</summary>
    public int[] ProcessIds => _environment is null ? _supervisor.ProcessIds : [];

    private SkirmishBotsHost(WorkerSupervisor supervisor, ISkirmishBotsObserver observer,
        Func<short?>? focus, IDisposable? environment)
    {
        _supervisor = supervisor;
        _observer = observer;
        _focus = focus;
        _environment = environment;
    }

    /// <summary>
    /// Starts the driver and spawns the skirmish fleet. <paramref name="focus"/>
    /// is the game's current focus sector, read after each heartbeat exactly as the
    /// child driver receives it on stdin; it is null for the standalone driver,
    /// whose stdin loop forwards focus as it arrives.
    /// </summary>
    public static async Task<SkirmishBotsHost> StartAsync(SkirmishDriverOptions options, ISkirmishBotsObserver observer,
        Func<short?>? focus, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(observer);
        var counts = options.SideCounts.ToArray();
        if (counts.Length is < 2 or > 6 || counts.Any(n => n is < 1 or > 200))
            throw new ArgumentException("--skirmish requires 2..6 slash-separated counts (1..200)");
        if (options.Port == 0) throw new ArgumentException("A skirmish driver needs the host's bound port.");

        IDisposable? environment = null;
        WorkerSupervisor supervisor;
        if (options.Settings is null)
        {
            supervisor = await WorkerSupervisor.StartAsync(options.Host, options.Port, options.Workers, ct, recovery: false, transport: options.Transport);
        }
        else
        {
            // The in-process run carries the knobs the child received through its
            // private environment; the overlay is retired only after the bots stop.
            environment = DriverEnvironment.Activate(options.Settings.Overlay());
            try
            {
                var manager = await Task.Run(() => new BotManager(options.Host, options.Port, new WorkerPartition(0, 1)), ct);
                supervisor = await WorkerSupervisor.StartInProcessAsync(manager, ct);
            }
            catch
            {
                environment.Dispose();
                throw;
            }
        }

        var host = new SkirmishBotsHost(supervisor, observer, focus, environment);
        try
        {
            await host.SpawnAsync(counts, options.PaceHome, options.EarlyStrikeDeadline, ct, options.StartSeed, options.PlayerSide);
            host.StartHealth(AnswerPatience, AnswerLimit, TimeSpan.FromSeconds(2));
            return host;
        }
        catch
        {
            await host.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Voice lines a minute on each side: the player hears the own team about every ten seconds at most.</summary>
    private const double SkirmishVoiceLines = 8;

    /// <summary>For so many minutes of every match the bots leave the bases alone. Without it the first bomber ended a match
    /// after about four minutes.</summary>
    internal const double SkirmishTruceMinutes = 8;

    /// <summary>Bombers, and bombers with escorts, of a side of 200 (Domingo 2026-12-26). A smaller side has the same share of them.</summary>
    private const int BombersAt200 = 8, BomberTeamsAt200 = 4;

    /// <summary>BM1 — escorts of the one bomber that leads a mission, of a side of 200.</summary>
    private const int MissionEscortsAt200 = 10;

    /// <summary>Nanite pilots for every bomber on a run; a person's has one more.</summary>
    private const int NanitesPerBomber = 2;

    /// <summary>The share of a side of <paramref name="side"/> pilots when a side of 200 has <paramref name="at200"/>, rounded up.</summary>
    internal static int ShareOfSide(int side, int at200, int least) => Math.Max(least, (side * at200 + 199) / 200);

    /// <summary>A number from the environment, or with <c>auto</c> the share of the side; 0 = not set.</summary>
    private static int TeamShare(string name, int side, int at200, int least) =>
        DriverEnvironment.Get(name) is not { } text ? 0
        : text.Equals("auto", StringComparison.OrdinalIgnoreCase) ? ShareOfSide(side, at200, least)
        : int.TryParse(text, out int number) ? number : 0;

    /// <summary>The skirmish's <c>spawn_scenario</c> arguments.</summary>
    internal static Dictionary<string, JsonElement> SpawnArguments(int[] counts, bool paceHome, double? earlyStrikeDeadline, int? startSeed = null)
    {
        var args = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(JsonSerializer.Serialize(new
        {
            // P798 — no hard-coded rendezvous: the fleet's scouts find the map
            // and the clash sector is computed per side from the resources seen
            // (the showcase `target_sector` override is intentionally omitted).
            preset = "showcase", count_a = counts[0], count_b = counts[1], staging = true,
            // P837 — a nine-bot skirmish is a MEETING ENGAGEMENT: with native fog
            // (P798) its two scouts cannot route a 13-sector map inside a short
            // battle, so the small fleet fights what it meets while it travels, does
            // not wait for a wing that four ships will never assemble, and commits to
            // its clash as soon as its scaled opening window allows. Larger skirmishes
            // (Large/Epic/Grand) keep the rig's staging/transit discipline.
            meeting_engagement = counts[0] + counts[1] <= 12,
            bot_voice_lines = SkirmishVoiceLines
        }))!;
        if (paceHome) args["pace_home"] = JsonSerializer.SerializeToElement(true);
        if (counts.Length > 2)
        {
            args.Remove("count_a"); args.Remove("count_b");
            args["sides"] = JsonSerializer.SerializeToElement(counts.Select(count => new { count }));
            args["meeting_engagement"] = JsonSerializer.SerializeToElement(counts.Sum() <= 12);
        }
        if (earlyStrikeDeadline is { } deadline)
        {
            args["early_strikes"] = JsonSerializer.SerializeToElement(true);
            args["finale_deadline_seconds"] = JsonSerializer.SerializeToElement(deadline);
        }
        else if (startSeed is null) args["base_truce_minutes"] = JsonSerializer.SerializeToElement(SkirmishTruceMinutes);   // a challenge keeps its rules, so scores stay comparable
        // Off unless asked for, and never in a challenge: so many bombers of each side get escorts and nanite pilots of their own.
        if (startSeed is null && TeamShare("ALLEGIANCE_BOMBER_TEAMS", counts.Max(), BomberTeamsAt200, 1) is > 0 and <= 20 and var teams)
        {
            args["hero_teams"] = JsonSerializer.SerializeToElement(teams);
            args["hero_escorts"] = JsonSerializer.SerializeToElement(4);
            args["hero_nanites"] = JsonSerializer.SerializeToElement(NanitesPerBomber);
            if (TeamShare("ALLEGIANCE_BOMBER_WING", counts.Max(), BombersAt200, 2) is > 1 and <= 40 and var wing)
                args["hero_wing"] = args["bombers_per_side"] = JsonSerializer.SerializeToElement(wing);
        }
        // BM1 — not in a challenge, so scores stay comparable.
        if (startSeed is null)
        {
            args["bomb_missions"] = JsonSerializer.SerializeToElement(true);
            args["mission_escorts"] = JsonSerializer.SerializeToElement(Math.Min(20, ShareOfSide(counts.Max(), MissionEscortsAt200, 1)));
            args["mission_nanites"] = JsonSerializer.SerializeToElement(NanitesPerBomber);
            args["mission_wing"] = JsonSerializer.SerializeToElement(Math.Min(40, ShareOfSide(counts.Max(), BombersAt200, 2)));
            args["teleports"] = JsonSerializer.SerializeToElement(true);
            // Enough pilots for all bombers that fly together, and a tenth of what is left for the others.
            int side = counts.Max(), bombers = Math.Min(40, ShareOfSide(side, BombersAt200, 2)) * NanitesPerBomber + 1;
            if (side > 12) args["support_share"] = JsonSerializer.SerializeToElement(Math.Round(Math.Min(0.25, (bombers + 0.1 * (side - bombers)) / side), 3));
        }
        if (startSeed is null) args["bot_prizes"] = JsonSerializer.SerializeToElement(true);   // PZ1 — not in a challenge either
        if (startSeed is { } seed) args["start_seed"] = JsonSerializer.SerializeToElement(seed);
        return args;
    }

    private async Task SpawnAsync(int[] counts, bool paceHome, double? earlyStrikeDeadline, CancellationToken ct, int? startSeed = null, short? playerSide = null)
    {
        var args = SpawnArguments(counts, paceHome, earlyStrikeDeadline, startSeed);
        var result = WorkerReply.FromTool(await _supervisor.HandleAsync("spawn_scenario", args, ct));
        bool incomplete = Incomplete(result.Data);
        // SW2 — a start that met living workers that stayed silent names the silence: the bots
        // were there, their list was not. A worker whose process ended still means missing bots.
        if (incomplete && DidNotAnswer(result.Data)) throw new IOException(NotAnsweringStart(_supervisor.SpawnAnswerLimit));
        if (result.IsError) throw new IOException(result.Data.ToString());
        // Partial spawns must be visible as startup failures too.
        if (incomplete) throw new IOException("Skirmish fleet incomplete: " + result.Data);
        _playerSide = playerSide ?? (counts[0] == counts[1] ? null : (short)0);
        await _observer.ReadyAsync(ProcessIds, result.Data, ct);
    }

    /// <summary>SW2 — what the player is told when a start met living workers that stayed silent.</summary>
    internal static string NotAnsweringStart(TimeSpan limit) =>
        $"The bots did not answer in {limit.TotalSeconds:0.#} seconds. Exit and start a new skirmish.";

    /// <summary>SW2 — merged spawn counts with a slot that could not be confirmed.</summary>
    private static bool Incomplete(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object) return false;
        if (!data.TryGetProperty("sideA", out _) && !data.TryGetProperty("sides", out _)) return false;
        return SupervisorResults.SideRows(data).Any(side => side.GetProperty("failed").GetInt32() != 0);
    }

    /// <summary>SW2 — living workers that gave no list, and no worker whose process ended.</summary>
    private static bool DidNotAnswer(JsonElement data) =>
        data.ValueKind == JsonValueKind.Object
        && data.TryGetProperty("unanswered", out var unanswered) && unanswered.ValueKind == JsonValueKind.Array && unanswered.GetArrayLength() > 0
        && !(data.TryGetProperty("workers", out var workers) && workers.ValueKind == JsonValueKind.Array
            && workers.EnumerateArray().Any(w => w.TryGetProperty("status", out var status) && status.GetString() == "lost"));

    /// <summary>The heartbeat alone, over a supervisor the caller owns until it is handed in here.</summary>
    internal static SkirmishBotsHost Watch(WorkerSupervisor supervisor, ISkirmishBotsObserver observer, TimeSpan patience, TimeSpan answerLimit, TimeSpan pause)
    {
        var host = new SkirmishBotsHost(supervisor, observer, null, null);
        host.StartHealth(patience, answerLimit, pause);
        return host;
    }

    /// <summary>
    /// SW2 — the spawn step alone, over a supervisor the caller built: stand-in workers and the
    /// short answer limit they choose, so a test never waits <see cref="AnswerLimit"/>.
    /// </summary>
    internal static async Task<SkirmishBotsHost> SpawnForTestsAsync(WorkerSupervisor supervisor, ISkirmishBotsObserver observer, int[] counts, CancellationToken ct)
    {
        var host = new SkirmishBotsHost(supervisor, observer, null, null);
        try { await host.SpawnAsync(counts, paceHome: false, earlyStrikeDeadline: null, ct); return host; }
        catch { await host.DisposeAsync().ConfigureAwait(false); throw; }
    }

    private void StartHealth(TimeSpan patience, TimeSpan answerLimit, TimeSpan pause)
    {
        var lifetime = _lifetime = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        _health = Task.Run(async () =>
        {
            try
            {
                while (!lifetime.IsCancellationRequested)
                {
                    var (health, stats) = await _supervisor.ReadHealthAsync(patience, answerLimit, lifetime.Token);
                    await _observer.HealthAsync(health, stats, ProcessIds, lifetime.Token);
                    if (_focus is { } focus) await _supervisor.SetFocusSectorAsync(focus(), lifetime.Token);
                    await Task.Delay(pause, lifetime.Token);
                }
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            catch (Exception ex)
            {
                // Nobody watches the bots after this; the host is told so instead of
                // seeing a silent stall.
                try { await _observer.HealthAsync(SkirmishBotsHealth.Stopped, JsonSerializer.SerializeToElement(new { error = ex.Message }), [], lifetime.Token); }
                catch (OperationCanceledException) { }
                catch (IOException) { }
            }
        }, CancellationToken.None);
    }

    /// <summary>AC1 — who commands the player's side from now on; the caller sends one at a time.</summary>
    internal Task SetPlayerCommandsAsync(PlayerCommand command, CancellationToken ct) => _supervisor.SetPlayerCommandsAsync(command, ct);

    internal Task SetFocusAsync(short? sector, CancellationToken ct) => _supervisor.SetFocusSectorAsync(sector, ct);

    public Task PauseAsync(bool paused, CancellationToken ct) => _supervisor.PauseAsync(paused, ct);

    /// <summary>Exchange exactly one pilot slot with a spawned bot, like the driver's
    /// private <c>seat</c> command.</summary>
    public async Task ExchangeAsync(short? side, CancellationToken ct)
    {
        if (side == _playerSide) return;
        var inventory = (await Call("list_active_bots", new JsonObject(), ct)).Data.EnumerateArray()
            .Where(b => b.TryGetProperty("status", out var status) && status.GetString() == "active").ToArray();
        // Refill before taking a seat from either side; disconnect is graceful and the
        // game waits for this reply before its ordinary POSITION_REQ connection.
        if (_playerSide is { } old)
        {
            string hull = _vacantHulls.GetValueOrDefault(old) ?? inventory.Where(b => b.GetProperty("side").GetInt16() == old).OrderBy(b => string.Equals(b.GetProperty("role").GetString(), "fighter", StringComparison.OrdinalIgnoreCase) ? 0 : 1).First().GetProperty("hull").GetString()!;
            await Call("spawn_bot", new JsonObject { ["hull"] = hull, ["side"] = old, ["behavior"] = "combat" }, ct);
            _playerSide = null;
            // SS2 — command goes with the seat: a side its human left is run by its own commander again.
            await _supervisor.SetHumanSideAsync(null, ct);
        }
        if (side is { } next)
        {
            var bot = inventory.Where(b => b.GetProperty("side").GetInt16() == next)
                .OrderBy(b => string.Equals(b.GetProperty("role").GetString(), "fighter", StringComparison.OrdinalIgnoreCase) ? 0 : 1).First();
            _vacantHulls[next] = bot.GetProperty("hull").GetString()!;
            var removed = await Call("despawn_bot", new JsonObject { ["name"] = bot.GetProperty("name").GetString() }, ct);
            if (removed.Data.GetProperty("stopped").GetInt32() != 1) throw new IOException("Pilot bot slot was not released");
            _playerSide = next;
            await _supervisor.SetHumanSideAsync(next, ct);
        }
    }

    private async Task<WorkerReply> Call(string name, JsonObject data, CancellationToken ct)
    {
        using var document = JsonDocument.Parse(data.ToJsonString());
        var args = document.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());
        var reply = WorkerReply.FromTool(await _supervisor.HandleAsync(name, args, ct));
        if (reply.IsError) throw new IOException(reply.Data.ToString());
        return reply;
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _stop.Cancel();
        try { await _health.ConfigureAwait(false); } catch (Exception ex) when (ex is OperationCanceledException or IOException) { }
        // Disposing the supervisor disposes its worker: in-process that joins the
        // bot loops and closes every bot socket.
        await Task.Run(_supervisor.Dispose).ConfigureAwait(false);
        _lifetime?.Dispose();
        _stop.Dispose();
        _environment?.Dispose();
    }
}
