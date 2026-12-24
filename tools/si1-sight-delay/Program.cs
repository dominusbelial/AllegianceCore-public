// SI1 — how long after an enemy enters scanner range does the player see it?
// A real server and real loopback sessions; the simulation and the client's clock are stepped, so a busy
// machine does not change the numbers. The client "draws" three frames per server tick (60 a second) and asks
// the gate the model and the marker share, ShipEntity.CanDrawInSector. "In range" is native's rule computed
// here from the true positions (Igc/shipIGC.h:341-378), not by the code under test.
//   si1-sight-delay [repeats]   the delay table
//   si1-sight-delay cost        client time and memory per frame with 200 ships and 60 rocks in the sector
using System.Globalization;
using System.Reflection;
using Allegiance.Bot;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.Server;
using Srv = Allegiance.Server.Server;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args is ["cost"]) { Cost.Run(); return; }
int repeats = args.Length > 0 ? int.Parse(args[0]) : 12;
var stdout = Console.Out;
Console.SetOut(TextWriter.Null);
using var lab = new Lab();
Console.SetOut(TextWriter.Null);
stdout.WriteLine($"hull {lab.Hull.Name}: scanner {lab.Mine.EffectiveScannerRange():0}, enemy signature {lab.Enemy.EffectiveSignature:0.00}, reach ahead {lab.Reach(lab.Mine):0}, astern {lab.Reach(lab.Mine) / 4:0}");
stdout.WriteLine("scenario                                    n   delay s mean/min/max        distance after entering mean/max   seen before range");
foreach (var (name, run) in lab.Scenarios())
{
    var delays = new List<double>(); var gaps = new List<double>(); int early = 0;
    int n = name.Contains("never") ? 1 : repeats;   // only the first meeting is a first meeting
    for (int i = 0; i < n; i++)
    {
        var (delay, gap) = run(i / (double)n);
        if (delay < -0.05) { early++; continue; }
        delays.Add(delay); gaps.Add(gap);
    }
    string d = delays.Count == 0 ? "-" : $"{delays.Average():0.000} / {delays.Min():0.000} / {delays.Max():0.000}";
    string g = gaps.Count == 0 ? "-" : $"{gaps.Average():0} / {gaps.Max():0}";
    stdout.WriteLine($"{name,-40} {n,4}   {d,-26}  {g,-32}   {early}/{n}");
}

sealed class Lab : IDisposable
{
    const double Tick = 0.05;
    readonly Srv _server = new() { SpawnInitialMinersAtBoot = false };
    readonly ConnectionSession _me = new();
    readonly Bot _mate = new(), _foe = new();
    readonly Sector _arena, _other;
    readonly MethodInfo _move = typeof(Srv).GetMethod("MoveShipToSector", BindingFlags.Instance | BindingFlags.NonPublic)!;
    readonly MethodInfo? _ownSight = typeof(ClientWorld).GetMethod("UpdateOwnSight");
    readonly StaticCore _core;
    readonly Dictionary<short, DataHullTypeIGC> _hulls;
    double _now = 1000;
    double _frame = 1000;
    public Ship Mine = null!, Mate = null!, Enemy = null!;
    public DataHullTypeIGC Hull;

    public Lab()
    {
        string art = ExternalPaths.Resolve(ExternalResourceKind.Artwork);
        _core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(art, "PCore001.igc")));
        _hulls = _core.HullTypes.ToDictionary(p => p.Key, p => p.Value);
        Hull = _core.HullTypes.Values.Where(h => h.Name == "Fighter").OrderBy(h => h.HullId).First()
            with { HitPoints = 1_000_000 };   // nobody dies in the lab
        int placed = 0;
        Sector? arena = null, other = null;
        Func<StaticCore, Mission, short, (Ship Ship, Sector Sector)> spawn = (_, mission, id) =>
        {
            arena ??= mission.Sectors.First(s => s.Stations.Count == 0);
            other ??= mission.Sectors.First(s => !ReferenceEquals(s, arena));
            var ship = new Ship(id, Hull, new Vector3(0, 3000 * placed, 0), Vector3.Zero, Orientation.Identity)
                { SideId = mission.Sides[placed < 2 ? 0 : 1].Id };
            mission.PlaceShip(ship, arena);
            if (placed == 0) Mine = ship; else if (placed == 1) Mate = ship; else Enemy = ship;
            placed++;
            return (ship, arena);
        };
        // A test seam of the server; this tool is not one of its friends.
        typeof(Srv).GetField("ShipSpawner", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(_server, spawn);
        _server.Boot(new ServerConfig
        {
            ArtPath = art, StaticCore = "PCore001.igc", Port = 0, UpdatesPerSecond = 20,
            Games = [new GameConfig { Name = "SI1", Map = "XXV_simple.igc", Teams = 2, CivIds = [1, 3], SideNames = ["Alpha", "Bravo"], MaxTeamImbalance = 0x7fff }],
        });
        var sectorWithoutBase = _server.Missions[0].Sectors.First(s => s.Stations.Count == 0);
        foreach (var rock in sectorWithoutBase.Mineable.ToArray()) sectorWithoutBase.RemoveAsteroid(rock);
        _server.Missions[0].Stage = MissionStage.Started;
        _me.World.NowSeconds = () => _frame;

        _me.Connect(_server.BoundPort, "si1_me");
        _me.SendLogonRequest(Logon("si1_me", 99100000000000201ul));
        Pump(() => _me.Ack is { FValidated: true });
        _me.SendPositionReq(0);
        Pump(() => { lock (_me.Gate) return _me.World.MyShipId is not null; });
        Seat(_mate, "si1_mate", 99100000000000202ul, 0);
        Seat(_foe, "si1_foe", 99100000000000203ul, 1);
        _arena = arena!; _other = other!;
        for (int i = 0; i < 40; i++) Step(null, null);
    }

    void Seat(Bot bot, string name, ulong steam, short side)
    {
        bot.AutoSelectSideAfterLogon = false;
        bot.Connect(_server.BoundPort, name);
        bot.SendLogonRequest(Logon(name, steam));
        Pump(() => bot.Ack is { FValidated: true });
        bot.SendPositionReq(side);
        Pump(() => bot.ShipAssignment is not null);
    }

    static LogonRequest Logon(string name, ulong steam) => new()
    {
        CharacterName = name, ZoneTicket = [1, 2, 3, 4], CDKey = "ABCDEFGHIJKL", MissionPassword = "pw",
        FedsrvVer = LogonRequest.MsgVer, Time = 944u, DwCookie = uint.MaxValue, CrcFileList = -1,
        SteamAuthTicket = new byte[16], SteamAuthTicketLength = 0, SteamID = steam, DrmHash = "si1",
    };

    void Pump(Func<bool> done)
    {
        for (int i = 0; i < 6000 && !done(); i++) { _server.TickSim(); _now += Tick; _frame = _now; Thread.Sleep(2); }
        if (!done()) throw new TimeoutException("a session did not get its seat");
    }

    public float Reach(Ship scanner) => 0.5f * scanner.HullType.Length + 0.5f * Enemy.HullType.Length
        + scanner.EffectiveScannerRange() * Enemy.EffectiveSignature;

    /// <summary>Native CshipIGC::InScannerRange, no rocks in this sector.</summary>
    bool InRange(Ship scanner, Vector3 from, Vector3 to)
    {
        var d = from - to;
        float x = d * scanner.Orientation.GetRight(), y = d * scanner.Orientation.GetUp(), z = d * scanner.Orientation.GetBackward();
        if (z < 0) z *= 4;
        float r = Reach(scanner);
        return x * x + y * y + z * z <= r * r;
    }

    /// <summary>A straight path: where a ship is <c>t</c> seconds into a run.</summary>
    public readonly record struct Course(Vector3 From, Vector3 Velocity) { public Vector3 At(double t) => From + Velocity * (float)t; }

    static readonly Vector3 Parked = new(0, 4000, 0);
    readonly Course _still = new(new(0, 0, 0), Vector3.Zero);

    void Put(Ship ship, Course c, double t)
    {
        ship.Position = c.At(t); ship.Velocity = c.Velocity; ship.Controls = ControlData.Neutral;
    }

    /// <summary>One server tick, then the three client frames up to the next one. Returns the first frame in
    /// which the enemy can be drawn, or null.</summary>
    double? Step(Func<double, (Course Mine, Course Mate, Course Enemy)>? courses, double? start)
    {
        double t = start is { } s ? _now - s : 0;
        var c = courses?.Invoke(t) ?? (_still, new Course(Parked, Vector3.Zero), new Course(new(0, -4000, 0), Vector3.Zero));
        Put(Mine, c.Mine, t); Put(Mate, c.Mate, t); Put(Enemy, c.Enemy, t);
        // Stamp the packets with the moment the tick is over; loopback delivers them within the pause.
        _frame = _now + Tick;
        long before = _me.DecodedBytes;
        _server.TickSim();
        _now += Tick;
        for (int i = 0; i < 6; i++) { Thread.Sleep(1); if (_me.DecodedBytes != before && i >= 2) break; }
        double? shown = null;
        for (int f = 0; f < 3; f++)
        {
            _frame = _now + f / 60.0;
            double at = start is { } s2 ? _frame - s2 : 0;
            lock (_me.Gate)
            {
                _ownSight?.Invoke(_me.World, [_hulls, c.Mine.At(at), Mine.Orientation.GetBackward()]);
                if (shown is null && _me.World.Ships.TryGetValue(Enemy.Id, out var e) && Mine.Sector is { } sector && e.CanDrawInSector(sector.Id))
                    shown = _frame;
            }
        }
        return shown;
    }

    (double, double) Run(Func<double, (Course Mine, Course Mate, Course Enemy)> courses, double seconds, double warpAt = -1)
    {
        double start = _now;
        double? shown = null, entered = null, warped = null;
        while (_now - start < seconds && (shown is null || entered is null))
        {
            if (warpAt >= 0 && warped is null && _now - start >= warpAt) { _move.Invoke(_server, [Enemy, _arena, false]); warped = _now; }
            double from = _now;
            double? drawn = Step(courses, start);
            shown ??= drawn;
            if (entered is null && ReferenceEquals(Enemy.Sector, _arena))
                for (int i = 0; i < 50; i++)
                {
                    double t = from + Tick * i / 50 - start;
                    var c = courses(t);
                    if (InRange(Mine, c.Mine.At(t), c.Enemy.At(t)) || InRange(Mate, c.Mate.At(t), c.Enemy.At(t))) { entered = from + Tick * i / 50; break; }
                }
        }
        if (entered is not { } a) throw new InvalidOperationException("never came into range");
        double b = shown ?? start + seconds;
        var at = courses(a - start); var then = courses(b - start);
        double gap = Math.Abs((at.Mine.At(a - start) - at.Enemy.At(a - start)).Length() - (then.Mine.At(b - start) - then.Enemy.At(b - start)).Length());
        return (b - a, gap);
    }

    /// <summary>Spot the enemy once, lose it again: the state of nearly every later meeting.</summary>
    void MeetAndPart()
    {
        for (int i = 0; i < 30; i++) Step(_ => (_still, new(Parked, Vector3.Zero), new(new(0, 0, -200), Vector3.Zero)), _now);
        for (int i = 0; i < 60; i++) Step(_ => (_still, new(Parked, Vector3.Zero), new(new(0, -4000, 0), Vector3.Zero)), _now);
    }

    public IEnumerable<(string, Func<double, (double, double)>)> Scenarios()
    {
        float reach = Reach(Mine), v = Mine.HullType.Speed;
        var parked = new Course(Parked, Vector3.Zero);
        // Mine looks along -z. phase moves the start by up to one full second of closing, across sweeps and ticks.
        (double, double) HeadOn(double phase) => Run(_ => (new(new(0, 0, 0), new(0, 0, -v)), parked,
            new(new(0, 0, -(reach + 2 * v * (float)(3 + phase))), new(0, 0, v))), 12);
        yield return ("head-on, never met before", p => { Far(); return HeadOn(p); });
        yield return ("head-on, met earlier", p => { MeetAndPart(); return HeadOn(p); });
        yield return ("crossing pass, met earlier", p =>
        {
            MeetAndPart();
            float ahead = 0.5f * reach, side = MathF.Sqrt(reach * reach - ahead * ahead);
            return Run(_ => (_still, parked, new(new(side + v * (float)(3 + p), 0, 0 - ahead), new(-v, 0, 0))), 14);
        });
        yield return ("from astern, met earlier", p =>
        {
            MeetAndPart();
            return Run(_ => (_still, parked, new(new(0, 0, reach / 4 + v * (float)(3 + p)), new(0, 0, -v))), 14);
        });
        yield return ("only a teammate has it, met earlier", p =>
        {
            MeetAndPart();
            var mate = new Course(new(0, 3 * reach, 0), Vector3.Zero);
            return Run(_ => (_still, mate, new(new(0, 3 * reach, -reach - v * (float)(3 + p)), new(0, 0, v))), 14);
        });
        yield return ("out of an aleph in my range", p =>
        {
            MeetAndPart();
            _move.Invoke(_server, [Enemy, _other, false]);
            for (int i = 0; i < 40; i++) Step(null, null);
            return Run(_ => (_still, parked, new(new(0, 0, -0.6f * reach), new(0, 0, 0.3f * v))), 8, 1 + p);
        });
    }

    void Far() { for (int i = 0; i < 60; i++) Step(null, null); }

    public void Dispose()
    {
        var o = Console.Out; Console.SetOut(TextWriter.Null);
        _me.Dispose(); _mate.Dispose(); _foe.Dispose(); _server.Dispose();
        Console.SetOut(o);
    }
}

static class Cost
{
    public static void Run()
    {
        double now = 100;
        var hulls = new Dictionary<short, DataHullTypeIGC> { [1] = default(DataHullTypeIGC) with { HullId = 1, Length = 20, ScannerRange = 1000, Signature = 1 } };
        var pass = typeof(ClientWorld).GetMethod("UpdateOwnSight")?.CreateDelegate<Action<ClientWorld, IReadOnlyDictionary<short, DataHullTypeIGC>, Vector3, Vector3>>();
        if (pass is null) { Console.WriteLine("this tree has no own-sight pass"); return; }
        foreach (float spread in new[] { 8000f, 1000f })
        {
            var world = new ClientWorld { NowSeconds = () => now };
            world.Apply(new ExportShip { ShipId = -1, SideId = 0 });
            world.Apply(new SetCluster { SectorId = 10, Ship = Pose(1, default) });
            world.Apply(new ExportShip { ShipId = 1, SideId = 0, HullId = 1, CharacterName = "me" });
            var random = new Random(7);
            Vector3 Somewhere() => new((random.NextSingle() - .5f) * spread, (random.NextSingle() - .5f) * spread, (random.NextSingle() - .5f) * spread);
            for (short i = 0; i < 60; i++)
            {
                var p = Somewhere();
                world.Apply(new ExportAsteroid { Asteroid = new(10, [p.X, p.Y, p.Z], [0, 1, 0], [0, 0, 1], [0, 0, 0, 0], 0, 0, 1, i, 1000, 80, "rock", "", "rock", 1, "Rock", 240) });
            }
            for (short i = 2; i <= 201; i++) world.Apply(new ExportShip { ShipId = i, SideId = 1, HullId = 1, CharacterName = "s" });
            // Every ship unseen by the side, so the own scanner has to answer for each of them.
            for (short i = 2; i <= 201; i++)
            {
                var at = Somewhere();
                world.Apply(new HeavyShipsUpdate { TimeReference = 100, PositionReference = at, BpTargetHull = 255, BpTargetShield = 255,
                    HeavyShipEntries = [HeavyShipUpdateEntry.From(100, at, i, 0, new ControlData(0, 0, 0, 0), 100, at, Orientation.Identity, default, [0f, 0f, 0f], 1f, 1f, 0f)] });
            }
            void Frame() { now += 0.00001; pass(world, hulls, default, new(0, 0, 1)); }
            for (int i = 0; i < 3000; i++) Frame();
            world.TakeNewContactCues();
            var times = new List<double>();
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 20000; i++) Frame();
            bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
            for (int i = 0; i < 20000; i++) { long t = System.Diagnostics.Stopwatch.GetTimestamp(); Frame(); times.Add(System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds); }
            times.Sort();
            Console.WriteLine($"200 enemies within {spread:0} m: tested {world.GetType().GetProperty("OwnSightTests")!.GetValue(world)}, seen {world.Ships.Values.Count(s => s.CanDrawInSector(10)) - 1}; "
                + $"median {times[10000]:0.0000} ms, p95 {times[19000]:0.0000} ms per frame; {bytes / 20000.0:0.0} bytes per frame");
        }
    }

    static ServerShipUpdate Pose(short id, Vector3 at) => ServerShipUpdate.FromValues(id, 0, new ControlData(0, 0, 0, 0), 1, at,
        Orientation.Identity, default, [0, 0, 0], 1, 1, 1, 1, 1, 0, 1);
}
