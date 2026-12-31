using System.Diagnostics;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

namespace Allegiance.Tools.McpSpawner;

/// <summary>
/// AP1 — the AI pilot: a manager whose only bot is the player's own session (port addition, no native counterpart). It makes no
/// connection, readies nobody, researches nothing and never closes the session. The decisions are those of every other bot: the same
/// pass over a fleet of one. The <see cref="PilotLease"/> says how long; with it goes everything the bot had in mind, because the next
/// hand-over begins with a new bot that looks at the ship as it is then.
/// </summary>
internal sealed partial class BotManager
{
    private sealed partial class ActiveBot
    {
        /// <summary>The lease of the player's session; null for every bot with a connection of its own.</summary>
        public PilotLease? Lease;
        public double ObjectiveAt = double.NegativeInfinity;
    }

    /// <summary>Set for the AI pilot's manager only.</summary>
    private readonly bool _adopting;
    private readonly AutoResetEvent _adoptWake = new(false);
    private PilotLease? _lent;
    private readonly double[] _adoptPassMs = new double[2048];
    private int _adoptPasses;
    private const double GoalHold = 45;

    private BotManager(ConnectionSession session)
    {
        _adopting = true;
        DecisionParallelOptions = new() { MaxDegreeOfParallelism = 1 };
        _botTransport = new BotTransportOptions();
        _difficulty = BotDifficulty.FromEnvironment();
        _humanCommanderName = null;   // the player does not donate to themself
        _backfillClientVersion = "0.0.0";
        _host = "";
        _stallTelemetry = new StallWatchdog(start: false);
        Probe = session;
        ProbeSide = session.World.MySideId ?? -1;
        ConfigureMeetingEngagement(true);   // one ship is no wing: it fights what it meets
        _loopThread = new Thread(AdoptedLoop) { IsBackground = true, Name = "ai-pilot", Priority = ThreadPriority.BelowNormal };
        if (!HasThreads) return;
        _startedLoop = true;
        _loopThread.Start();
    }

    /// <summary>BR1 — a web page has one thread: there the game calls <see cref="ThinkAdopted"/> between its frames.</summary>
    internal static bool HasThreads => !OperatingSystem.IsBrowser();

    internal static BotManager ForPlayer(ConnectionSession session) => new(session);

    /// <summary>From the game's thread: costs nothing there, the brain picks it up at once.</summary>
    internal void Adopt(PilotLease lease)
    {
        Volatile.Write(ref _lent, lease);
        _adoptWake.Set();
    }

    internal void StopAdopting()
    {
        Volatile.Read(ref _lent)?.Revoke();
        _loopCts.Cancel();
        _adoptWake.Set();
        if (!_startedLoop) DropAdopted();
        else if (_loopThread != Thread.CurrentThread) _loopThread.Join(2000);
        _stallTelemetry.Dispose();
    }

    /// <summary>How long the newest passes took on the brain's own thread, in ms.</summary>
    internal double[] AdoptedPassTimes()
    {
        lock (_adoptPassMs) return _adoptPassMs[..Math.Min(_adoptPasses, _adoptPassMs.Length)];
    }

    private void AdoptedLoop()
    {
        while (!_loopCts.IsCancellationRequested)
        {
            double rest = AdoptedTurn();
            if (rest < 0) _adoptWake.WaitOne();
            else _loopCts.Token.WaitHandle.WaitOne((int)rest);
        }
        DropAdopted();
    }

    private PilotLease? _adoptMine;
    private long _nextTurnAt;

    /// <summary>One turn of the brain on the caller's thread, when it is due. It takes a fifth of the time at most, so that a slow
    /// machine flies with fewer decisions and not with fewer pictures.</summary>
    internal void ThinkAdopted()
    {
        long now = Environment.TickCount64;
        if (_startedLoop || now < _nextTurnAt || _loopCts.IsCancellationRequested) return;
        double rest = AdoptedTurn();
        long after = Environment.TickCount64;
        _nextTurnAt = after + (long)Math.Max(rest, Math.Min((after - now) * 4, 400));
    }

    /// <summary>One look at the world and one decision. Returns the pause after it in ms, or -1 when nobody has lent a ship.</summary>
    private double AdoptedTurn()
    {
        var lease = Volatile.Read(ref _lent);
        if (lease is not { Valid: true })
        {
            if (_adoptMine is { } old) { DropAdopted(); old.Session.World.CancelDecisionRefresh(); _adoptMine = null; }
            return -1;
        }
        long began = Stopwatch.GetTimestamp();
        try
        {
            using var scope = lease.Enter();
            if (!ReferenceEquals(_adoptMine, lease))
            {
                DropAdopted();
                _ = Catalog.RepresentativeCore().HullTypes.Count;   // read the game's data now, not under the session's gate
                if (!TryAdopt(lease)) return 50;
                _adoptMine = lease;
            }
            bool paused;
            lock (_pauseGate) paused = _paused;
            if (!paused) RunDecisionPass();
            short? target = null;
            PilotMoment doing = PilotMoment.Nothing;
            ActiveBot? me = null;
            lock (_gate) if (_bots.Count > 0) (target, doing, me) = (_bots[0].TargetId, ShownMoment(_bots[0]), _bots[0]);
            lease.Beat(target, doing, me is null ? null : ShownOrder(me, lease.Session), me is null ? (short)-1 : NextOnTheWay(me.Path, me.LastCluster));
        }
        catch (Exception ex) { RecordDecisionFailure(ex, null); }
        double ms = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
        lock (_adoptPassMs) _adoptPassMs[_adoptPasses++ % _adoptPassMs.Length] = ms;
        return Math.Max(5, TargetDecisionIntervalMs - ms);
    }

    /// <summary>DH1 — the sector after <paramref name="sector"/> on the bot's way, for the small map of the director; -1 at its end or off it.</summary>
    internal static short NextOnTheWay(IReadOnlyList<short> path, short sector)
    {
        for (int i = 1; i < path.Count; i++) if (path[i - 1] == sector) return path[i];
        return -1;
    }

    private void DropAdopted() { lock (_gate) _bots.Clear(); }

    /// <summary>A new bot for the ship as it is now. False while the player has no ship or the picture of the world is an old one.</summary>
    private bool TryAdopt(PilotLease lease)
    {
        var cs = lease.Session;
        var world = cs.World;
        world.RequestDecisionRefresh();
        var core = Catalog.RepresentativeCore();
        ActiveBot bot;
        lock (cs.Gate)
        {
            if (!world.WorldReady || world.MyShipId is not { } id || world.MySideId is not { } side || side < 0
                || !world.Ships.TryGetValue(id, out var me)) return false;
            if (DecisionSnapshotEnabled && (world.Decision.MissionGeneration != world.MissionGeneration || world.Decision.MyShipId != id
                || Environment.TickCount64 - world.Decision.PublishedTick64 > 500)) return false;
            Probe = cs;
            ProbeSide = side;
            bool pod = Catalog.IsLifepodHull(me.HullId);
            string hull = core.HullTypes.TryGetValue(me.HullId, out var type) ? type.Name : "ship";
            bot = new ActiveBot("AI pilot", me.HullId, hull, side, side, "combat", Random.Shared.NextDouble() * 2 * Math.PI)
            {
                WeaveFreq = 0.035, WeaveAmp = 0.03,
                Cs = cs, Lease = lease, ShipId = id,
                Difficulty = DifficultyFor(side),
                TechLoadouts = true, PurchasePacer = _loadoutPurchasePacer,
                Launched = true, MissionLaunchPending = me.StationId >= 0,
                LifeSession = cs, LifeGeneration = world.MissionGeneration, LifeCookie = world.Mission?.Cookie,
                MeetingEngagement = true, Role = "fighter",
                DefenseChatCursor = world.Events.ChatSequence, KillCursor = world.Events.KillSequence,
            };
            if (!pod && me.Loadout is { Count: > 0 } parts)
                ApplyTechLoadout(bot, new TechLoadoutSelector.Selection(me.HullId, hull, [.. parts], 0, "the player's own"));
            bot.LaunchedAt = Now();
            bot.SpawnPending = false;
            BeginMoments(bot, world, me, _playerCalls, _playerCrossed);
            (bot.Chosen = _playerShip).Learn(cs, me);   // AP1E
            (bot.Orders = _playerOrders).Begin();   // AP1D
            if ((bot.LedBase = BaseAhead(cs, me, side)) >= 0) (bot.TargetSector, bot.GoalSince) = (world.Stations[bot.LedBase].ClusterId, bot.LaunchedAt);
        }
        lock (_gate) { _bots.Clear(); _bots.Add(bot); }
        return true;
    }

    /// <summary>What a bot with a connection of its own does not need: before each pass of the player's ship.</summary>
    private void PrepareAdopted(ActiveBot bot, double now)
    {
        if (bot.Lease is not { } lease || bot.Cs is not { } cs) return;
        if (lease.TryTurret(bot.TurretOrientation)) bot.TurretSeeded = true;
        UpdateMoment(bot, cs, now);
        lock (cs.Gate)
        {
            if (!cs.World.Ships.TryGetValue(bot.ShipId, out var me)) return;
            // A bot docks as a pod only. The player's ship may stand in a hangar for any reason: buy and launch.
            if (me.StationId >= 0 && !bot.IsPod && !bot.MissionLaunchPending)
            {
                bot.MissionLaunchPending = true;
                bot.RelaunchAttempts = 0;
                bot.RelaunchAckHandled = bot.RelaunchExhausted = false;
            }
            if (me.StationId >= 0 && bot.RelaunchAttempts == 0 && bot.Chosen is not { HullId: >= 0 }) ChooseNextRole(bot, cs);
            // The other bots give up after three refused purchases; here a person looks on.
            if (bot.RelaunchExhausted && now - bot.RelaunchAt > 20)
            { bot.RelaunchAttempts = 0; bot.RelaunchExhausted = false; }
        }
        if (now < bot.ObjectiveAt || bot.OrderedCommand is not null) return;
        bot.ObjectiveAt = now + 2;
        if (WhereTheSideFights(bot, cs) is { } goal && goal != bot.TargetSector
            && (now - bot.GoalSince >= GoalHold || bot.TargetSector is null || bot.TargetSector == CsSector(cs)))   // else it turns round between two sectors
        {
            bot.GoalSince = now;
            Console.WriteLine($"[ai-pilot] goes to sector {goal}");
            bot.TargetSector = goal;
            bot.Arrived = false;
        }
    }

    /// <summary>One pilot has no scouts and no wing, so it goes where its own side is: the sector with the most friends in space and
    /// enemies in sight. While nobody is out yet: half way to the enemy's home.</summary>
    private static short? WhereTheSideFights(ActiveBot bot, ConnectionSession cs)
    {
        lock (cs.Gate)
        {
            var world = cs.World;
            if (!world.Ships.TryGetValue(bot.ShipId, out var me)) return null;
            var homes = world.Stations.Values.Where(s => s.SideId == bot.Side).Select(s => s.ClusterId).ToHashSet();
            var score = new Dictionary<short, int>();
            var enemies = new HashSet<short>();
            foreach (var ship in world.Ships.Values)
            {
                if (ship.ShipId == bot.ShipId || ship.SectorId < 0 || ship.StationId >= 0 || ship.SideId < 0) continue;
                if (CombatTargetSelector.ClassifyTargetId(ship.HullId) == BotTargetClass.MinerDrone || Catalog.IsLifepodHull(ship.HullId)) continue;
                bool friend = ship.SideId == bot.Side;
                if (!friend && ship.IsNotVisible) continue;
                if (!friend) enemies.Add(ship.SectorId);
                score[ship.SectorId] = score.GetValueOrDefault(ship.SectorId) + (friend ? 1 : 2);
            }
            int now = bot.TargetSector is { } current ? score.GetValueOrDefault(current) : 0;
            var best = score.Where(s => s.Value > 1 && (!homes.Contains(s.Key) || enemies.Contains(s.Key)))
                .OrderByDescending(s => s.Value).ThenBy(s => s.Key).Select(s => ((short Sector, int Score)?)(s.Key, s.Value)).FirstOrDefault();
            if (best is { } found) return now > 0 && found.Score < now * 1.5 ? bot.TargetSector : found.Sector;
            if (bot.TargetSector is not null) return bot.TargetSector;
            if (world.Graph is not { } graph) return null;
            foreach (var home in graph.Clusters)
                if (home.HomeSector && !homes.Contains(home.Id)
                    && graph.FindDistinctEntryRoutes(me.SectorId, home.Id, 1).FirstOrDefault() is { Count: > 1 } way)
                    return way[way.Count / 2];
        }
        return null;
    }

    /// <summary>The player's own turret loop turns the turret and sends its messages; the brain only moves the stick and the trigger.
    /// Native turns at full deflection in <c>ExecuteTurretMove</c>; near the aim the stick eases off, because the picture is drawn more
    /// often than the brain decides.</summary>
    private void AimAdoptedTurret(ActiveBot bot, ConnectionSession cs, short carrierId, float range, float speed)
    {
        var still = new ControlData(0f, 0f, 0f, 1f);
        Vector3 from, velocity;
        lock (cs.Gate)
        {
            if (!cs.World.Ships.TryGetValue(carrierId, out var carrier) || carrier.Latest is not { } pose) { cs.CommandControls(still); return; }
            (from, velocity) = (pose.Position, pose.Velocity);
        }
        if (!TryPickGunnerTarget(cs, carrierId, bot.Side, range, bot.TargetId ?? -1, out var at, out var moves, out short target, out float distance))
        { bot.TargetId = null; cs.CommandControls(still); return; }
        bot.TargetId = target;
        var aim = GunnerPolicy.TryLead(from, velocity, at, moves, speed, out var lead, out _) && lead.LengthSquared() > 1e-6f ? lead : at - from;
        if (aim.LengthSquared() < 1e-6f) { cs.CommandControls(still); return; }
        aim = aim.Normalize();
        float off = MathF.Acos(Math.Clamp(bot.TurretOrientation.GetForward() * aim, -1f, 1f)), ease = Math.Min(1f, off / 0.2f);
        var full = GunnerPolicy.AimControls(bot.TurretOrientation, aim);
        bool fire = GunnerPolicy.FireGate(off, distance, range, GunnerTuneFor(bot));
        cs.CommandControls(new ControlData(full.Yaw * ease, full.Pitch * ease, 0f, 1f), fire ? ShipControlState.AllWeapons : 0);
    }

    /// <summary>The own ship as the player's prediction has it, instead of the older one that came back from the server. False for every
    /// bot with a connection of its own, and while the player's ship does not fly.</summary>
    private static bool TryLentPose(ConnectionSession cs, short shipId, out Vector3 pos, out Vector3 vel, out Orientation orient)
    {
        orient = Orientation.Identity;
        pos = vel = Vector3.Zero;
        if (PilotLease.Current is not { } lease || !ReferenceEquals(lease.Session, cs)) return false;
        var facing = new Orientation();
        if (!lease.TryPose(facing, out short id, out pos, out vel) || id != shipId) return false;
        orient = facing;
        return true;
    }
}

/// <summary>AP1 — the AI pilot of one local battle, for the game: hand the ship over, take it back. See <see cref="PilotLease"/>.</summary>
public sealed class AiPilot : IDisposable
{
    private readonly Func<IDisposable?> _settings;
    private readonly object _gate = new();
    private BotManager? _brain;
    private IDisposable? _environment;
    private bool _disposed;
    private PilotLease? _lease;

    /// <param name="settings">Puts the skirmish's bot settings in force, if this process does not have them yet.</param>
    internal AiPilot(Func<IDisposable?> settings) => _settings = settings;

    /// <summary>AP1D — for a game on somebody else's server. Null when this computer has not the server's core.</summary>
    /// <param name="core">The core's name as the server announces it. It comes from outside, so it must be a plain file name.</param>
    public static AiPilot? ForServer(string artwork, string core)
    {
        string file = core.EndsWith(".igc", StringComparison.OrdinalIgnoreCase) ? core : core + ".igc";
        if (core.Length == 0 || artwork.Length == 0 || file != Path.GetFileName(file) || file.Contains('\\')
            || !File.Exists(Allegiance.Core.Content.ExpansionPack.Locate(artwork, file))) return null;
        return new(() => DriverEnvironment.Activate(new SkirmishBotSettings { ComputeThreads = 1, CommanderSide = null, ArtworkPath = artwork, StaticCore = file }.Overlay()));
    }

    public PilotLease? HandOver(ConnectionSession session)
    {
        lock (_gate)
        {
            if (_disposed) return null;
            _lease?.Revoke();
            if (_brain is null)
            {
                _environment = _settings();
                _brain = BotManager.ForPlayer(session);
            }
            _brain.Adopt(_lease = session.LendToPilot());
            return _lease;
        }
    }

    /// <summary>The skirmish stands still, and so does the brain.</summary>
    public void SetPaused(bool paused) { lock (_gate) _brain?.SetPaused(paused); }

    /// <summary>BR1 — for a machine without threads: call it once a frame. Elsewhere the brain has its own thread and this does nothing.</summary>
    public void Think() { lock (_gate) _brain?.ThinkAdopted(); }

    public double[] PassTimes() { lock (_gate) return _brain?.AdoptedPassTimes() ?? []; }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _lease?.Revoke();
            _brain?.StopAdopting();
            _environment?.Dispose();
        }
    }
}
