// RS-H51: independent driver invoking UNMODIFIED production C# entrypoints —
// the booted Allegiance.Server's real combat-aftermath handlers: the ship's
// real ReceiveDamage → Mission.Site.KillShipEvent → Server.BroadcastKillShip
// chain (Server.Combat.cs), the real station kill/capture seams
// (Sector.ResolveCombatCollisions / ResolveDockCollisions orders replayed
// step-for-step: KillStationEvent / CaptureStationEvent + Station.Capture +
// NotifyStationVictory + SideLostRestartStation), the real rescue handlers
// (Server.Docking.cs PerformRescue / PerformStationRescue) and the real
// side-departure elimination (Server.Lobby.cs DeactivateSideForPeerDeparture).
// Private members are reached by reflection only — no production logic is
// re-implemented here. The `facts` mode measures the production world (sides,
// stations, hulls, the damage matrix, the rating constants, the pack presence,
// the mission flags) so the corpus can freeze them as script inputs; the `run`
// mode re-asserts the frozen facts against the live production state
// (fail-closed drift detection).
//
// Harness controls (test setup on the production surface, never logic
// changes): peers seeded through TestSeedPeers; Mission.Random and the
// server's _rand replaced with counting System.Random instances at fixed
// seeds (the surrounding sim is NOT ticked — this slice is event-driven, so
// the recorded live cadence supplies the clock only); the victory recompute
// runs for real (its GAME_STATE/GAME_OVER fan-out is RS-H52/H63 and filtered
// from the comparison set, the last-base/side-out facts are dumped).
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Srv = Allegiance.Server.Server;
using SrvConfig = Allegiance.Server.ServerConfig;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

if (args.Length < 1)
{
    Console.Error.WriteLine("usage: rs-loss-oracle facts <artPath> | rs-loss-oracle <script.json>");
    return 1;
}

var art = args.Length > 1 && Directory.Exists(args[1])
    ? args[1]
    : Environment.GetEnvironmentVariable("ALLEGIANCE_ARTWORK_PATH")
        ?? throw new InvalidOperationException("artwork path argument or ALLEGIANCE_ARTWORK_PATH required");

// Boot logs a lot; keep the canonical payload the only stdout.
var realOut = Console.Out;
var logSink = Environment.GetEnvironmentVariable("RS_H51_LOG");
Console.SetOut(logSink is null ? TextWriter.Null : new StreamWriter(logSink));
try
{
    if (args[0] == "facts")
    {
        realOut.Write(Facts(art));
        return 0;
    }
    realOut.Write(Run(art, args[0]));
    return 0;
}
finally
{
    Console.SetOut(realOut);
}

static string BitsF(float f) => BitConverter.SingleToUInt32Bits(f).ToString("x8");

// ── facts mode: measure the production world ───────────────────────────────

static string Facts(string art)
{
    using var server = Boot(art);
    var mission = server.Missions[0];
    var fc = mission.Core.Constants.FloatConstants;
    var dm = mission.Core.Constants.DamageConstants;
    var o = new
    {
        firstSector = mission.Sectors[0].Id,
        sectors = mission.Sectors.Select(sec => (int)sec.Id).ToArray(),
        lives = mission.Lives,
        killsEnabled = mission.KillsEnabled,
        conquestEnabled = mission.ConquestEnabled,
        territoryEnabled = mission.TerritoryEnabled,
        friendlyFire = mission.AllowFriendlyFire,
        ratingAdd = BitsF(fc[28]),
        ratingDivide = BitsF(fc[29]),
        damageConstants = dm.SelectMany(row => row.Select(BitsF)).ToArray(),
        ammoPack = mission.Core.PartTypes.Values.Any(p => p.Type is DataPartTypeIGC.Pack pk && pk.PackType == 0),
        fuelPack = mission.Core.PartTypes.Values.Any(p => p.Type is DataPartTypeIGC.Pack pk && pk.PackType == 1),
        sides = mission.Sides.Select(s => new
        {
            id = s.Id,
            name = s.Name,
            active = s.Active,
            lifepodHull = s.Civilization.Lifepod,
            gaShipMaxArmor = BitsF(s.GlobalAttributes.ToArray()[(int)GlobalAttributeSet.MaxArmorShip]),
            gaStationMaxArmor = BitsF(s.GlobalAttributes.ToArray()[(int)GlobalAttributeSet.MaxArmorStation]),
            gaStationMaxShield = BitsF(s.GlobalAttributes.ToArray()[(int)GlobalAttributeSet.MaxShieldStation]),
            gaStationShieldRegen = BitsF(s.GlobalAttributes.ToArray()[(int)GlobalAttributeSet.ShieldRegenerationStation]),
        }),
        hulls = mission.Core.HullTypes.Values.OrderBy(h => h.HullId).Select(h => new
        {
            id = h.HullId,
            lifepod = h.HasCapability(DataHullTypeIGC.HabmLifepod),
            fighter = h.HasCapability(DataHullTypeIGC.HabmFighter),
            carrier = h.HasCapability(DataHullTypeIGC.HabmCarrier),
            miner = h.HasCapability(DataHullTypeIGC.HabmMiner),
            builder = h.HasCapability(DataHullTypeIGC.HabmBuilder),
            length = BitsF(h.Length),
            defenseType = (int)h.DefenseType,
            hitPoints = BitsF(h.HitPoints),
        }),
        stations = mission.Sectors.SelectMany(sec => sec.StationRuntimes).Select(st => new
        {
            cluster = (int)st.Data.ClusterId,
            stationId = st.StationId,
            side = st.SideId,
            typeId = st.Data.StationTypeId,
            name = st.Data.Name,
            pos = st.Data.Position is { Length: 3 } pp
                ? new[] { BitsF(pp[0]), BitsF(pp[1]), BitsF(pp[2]) }
                : new[] { "00000000", "00000000", "00000000" },
            restart = st.Type.HasCapability(DataStationTypeIGC.SabmRestart),
            rescue = st.Type.HasCapability(DataStationTypeIGC.SabmRescue),
            flag = st.Type.HasCapability(DataStationTypeIGC.SabmFlag),
            pedestal = st.Type.HasCapability(DataStationTypeIGC.SabmPedestal),
            armor0 = BitsF(st.ArmorFraction),
            shield0 = BitsF(st.ShieldFraction),
            typeMaxArmor = BitsF(st.Type.MaxArmorHitPoints),
            typeMaxShield = BitsF(st.Type.MaxShieldHitPoints),
            typeShieldRegen = BitsF(st.Type.ShieldRegeneration),
            defenseArmor = (int)st.Type.DefenseTypeArmor,
            defenseShield = (int)st.Type.DefenseTypeShield,
        }),
    };
    return JsonSerializer.Serialize(o) + "\n";
}

// ── run mode: drive the frozen script through production C# ────────────────

static string Run(string art, string scriptPath)
{
    using var document = JsonDocument.Parse(File.ReadAllBytes(scriptPath));
    var root = document.RootElement;
    var facts = root.GetProperty("facts");

    using var server = Boot(art);
    var mission = server.Missions[0];

    // ── fail-closed fact assertions (frozen script vs production) ──
    AssertEq("firstSector", facts.GetProperty("firstSector").GetInt16(), mission.Sectors[0].Id);
    AssertEq("lives", facts.GetProperty("lives").GetInt16(), mission.Lives);
    // The tape's reachability compensations (stated in the report): the
    // victory recompute runs for real but its win arms must stay unreachable.
    AssertEq("killsEnabled (out of scope: must stay false)", false, mission.KillsEnabled);
    AssertEq("conquestEnabled (out of scope: must stay false)", false, mission.ConquestEnabled);
    AssertEq("territoryEnabled (out of scope: must stay false)", false, mission.TerritoryEnabled);
    AssertEq("friendlyFire (the tape is hostile-only)", false, mission.AllowFriendlyFire);
    var fc = mission.Core.Constants.FloatConstants;
    AssertEq("ratingAdd", facts.GetProperty("ratingAdd").GetString(), BitsF(fc[28]));
    AssertEq("ratingDivide", facts.GetProperty("ratingDivide").GetString(), BitsF(fc[29]));
    var dm = mission.Core.Constants.DamageConstants;
    var frozenDm = facts.GetProperty("damageConstants").EnumerateArray().Select(e => e.GetString()!).ToArray();
    var liveDm = dm.SelectMany(row => row.Select(BitsF)).ToArray();
    AssertEq("damageConstants.Length", frozenDm.Length, liveDm.Length);
    for (var i = 0; i < liveDm.Length; i++)
        AssertEq($"damageConstants[{i}]", frozenDm[i], liveDm[i]);
    AssertEq("ammoPack", facts.GetProperty("ammoPack").GetBoolean(),
        mission.Core.PartTypes.Values.Any(p => p.Type is DataPartTypeIGC.Pack pk && pk.PackType == 0));
    AssertEq("fuelPack", facts.GetProperty("fuelPack").GetBoolean(),
        mission.Core.PartTypes.Values.Any(p => p.Type is DataPartTypeIGC.Pack pk && pk.PackType == 1));
    var scriptSides = facts.GetProperty("sides").EnumerateArray().ToArray();
    AssertEq("side count", scriptSides.Length, mission.Sides.Count);
    foreach (var ss in scriptSides)
    {
        var side = mission.Sides.First(s => s.Id == ss.GetProperty("id").GetInt16());
        AssertEq($"side {side.Id} name", ss.GetProperty("name").GetString(), side.Name);
        AssertEq($"side {side.Id} active", ss.GetProperty("active").GetBoolean(), side.Active);
        AssertEq($"side {side.Id} lifepodHull", ss.GetProperty("lifepodHull").GetInt16(), side.Civilization.Lifepod);
        var ga = side.GlobalAttributes.ToArray();
        AssertEq($"side {side.Id} gaShipMaxArmor", ss.GetProperty("gaShipMaxArmor").GetString(), BitsF(ga[(int)GlobalAttributeSet.MaxArmorShip]));
        AssertEq($"side {side.Id} gaStationMaxArmor", ss.GetProperty("gaStationMaxArmor").GetString(), BitsF(ga[(int)GlobalAttributeSet.MaxArmorStation]));
        AssertEq($"side {side.Id} gaStationMaxShield", ss.GetProperty("gaStationMaxShield").GetString(), BitsF(ga[(int)GlobalAttributeSet.MaxShieldStation]));
        AssertEq($"side {side.Id} gaStationShieldRegen", ss.GetProperty("gaStationShieldRegen").GetString(), BitsF(ga[(int)GlobalAttributeSet.ShieldRegenerationStation]));
    }
    var frozenHulls = facts.GetProperty("hulls").EnumerateArray().ToArray();
    foreach (var hh in frozenHulls)
    {
        var id = hh.GetProperty("id").GetInt16();
        if (!mission.Core.HullTypes.TryGetValue(id, out var live))
            throw new InvalidOperationException($"fact drift: hull {id} absent");
        Expect("hull lifepod", hh.GetProperty("lifepod").GetBoolean(), live.HasCapability(DataHullTypeIGC.HabmLifepod));
        Expect("hull fighter", hh.GetProperty("fighter").GetBoolean(), live.HasCapability(DataHullTypeIGC.HabmFighter));
        Expect("hull carrier", hh.GetProperty("carrier").GetBoolean(), live.HasCapability(DataHullTypeIGC.HabmCarrier));
        Expect("hull miner", hh.GetProperty("miner").GetBoolean(), live.HasCapability(DataHullTypeIGC.HabmMiner));
        Expect("hull builder", hh.GetProperty("builder").GetBoolean(), live.HasCapability(DataHullTypeIGC.HabmBuilder));
        Expect("hull length", hh.GetProperty("length").GetString(), BitsF(live.Length));
        Expect("hull defenseType", hh.GetProperty("defenseType").GetInt32(), (int)live.DefenseType);
        Expect("hull hitPoints", hh.GetProperty("hitPoints").GetString(), BitsF(live.HitPoints));
    }
    var scriptStations = facts.GetProperty("stations").EnumerateArray().ToArray();
    var liveStations = mission.Sectors.SelectMany(sec => sec.StationRuntimes).ToArray();
    AssertEq("station count", scriptStations.Length, liveStations.Length);
    for (var i = 0; i < scriptStations.Length; i++)
    {
        var ss = scriptStations[i];
        var st = liveStations[i];
        Expect("station cluster", ss.GetProperty("cluster").GetInt32(), (int)st.Data.ClusterId);
        Expect("station id", ss.GetProperty("stationId").GetInt16(), st.StationId);
        Expect("station side", ss.GetProperty("side").GetInt16(), st.SideId);
        Expect("station typeId", ss.GetProperty("typeId").GetInt16(), st.Data.StationTypeId);
        Expect("station name", ss.GetProperty("name").GetString(), st.Data.Name);
        var pp = st.Data.Position;
        for (var a = 0; a < 3; a++)
            Expect($"station[{i}] pos[{a}]", ss.GetProperty("pos")[a].GetString(),
                pp is { Length: 3 } ? BitsF(pp[a]) : "00000000");
        Expect("station restart", ss.GetProperty("restart").GetBoolean(), st.Type.HasCapability(DataStationTypeIGC.SabmRestart));
        Expect("station rescue", ss.GetProperty("rescue").GetBoolean(), st.Type.HasCapability(DataStationTypeIGC.SabmRescue));
        Expect("station flag", ss.GetProperty("flag").GetBoolean(), st.Type.HasCapability(DataStationTypeIGC.SabmFlag));
        Expect("station pedestal", ss.GetProperty("pedestal").GetBoolean(), st.Type.HasCapability(DataStationTypeIGC.SabmPedestal));
        Expect("station armor0", ss.GetProperty("armor0").GetString(), BitsF(st.ArmorFraction));
        Expect("station shield0", ss.GetProperty("shield0").GetString(), BitsF(st.ShieldFraction));
        Expect("station typeMaxArmor", ss.GetProperty("typeMaxArmor").GetString(), BitsF(st.Type.MaxArmorHitPoints));
        Expect("station typeMaxShield", ss.GetProperty("typeMaxShield").GetString(), BitsF(st.Type.MaxShieldHitPoints));
        Expect("station typeShieldRegen", ss.GetProperty("typeShieldRegen").GetString(), BitsF(st.Type.ShieldRegeneration));
        Expect("station defenseArmor", ss.GetProperty("defenseArmor").GetInt32(), (int)st.Type.DefenseTypeArmor);
        Expect("station defenseShield", ss.GetProperty("defenseShield").GetInt32(), (int)st.Type.DefenseTypeShield);
    }

    // ── world assembly ────────────────────────────────────────────────────
    var sector = mission.Sectors[0];
    var peers = new List<(ConnectionId Conn, Ship Ship, Sector Sector)>();
    var ships = new List<Ship>();
    foreach (var p in root.GetProperty("players").EnumerateArray())
    {
        var ship = AssembleShip(mission, sector, p);
        ships.Add(ship);
        peers.Add((new ConnectionId((uint)p.GetProperty("conn").GetInt32()), ship, sector));
    }
    foreach (var n in root.TryGetProperty("npcs", out var np) ? np.EnumerateArray() : Enumerable.Empty<JsonElement>())
        ships.Add(AssembleShip(mission, sector, n));
    // The scripted parent/child (turret) boardings — the public occupancy
    // seams (Ship.SetParentShip/AddChildShip, shipIGC.h:1470-1474).
    foreach (var b in root.TryGetProperty("boardings", out var bs) ? bs.EnumerateArray() : Enumerable.Empty<JsonElement>())
    {
        var child = ships.First(s => s.Id == b.GetProperty("child").GetInt16());
        var parent = ships.First(s => s.Id == b.GetProperty("parent").GetInt16());
        child.ParentShip = parent;
        parent.AddChildShip(child);
    }
    // The synthetic extra stations — the AttachStation test seam (Sector.cs,
    // "synthetic injection for the loopback tests"), giving a side a second
    // restart base so the capture/destruction cases are not all forced
    // eliminations. Harness setup on the production surface, never logic.
    var attachStation = typeof(Sector)
        .GetMethod("AttachStation", BindingFlags.NonPublic | BindingFlags.Instance)!;
    foreach (var x in root.TryGetProperty("extraStations", out var xs) ? xs.EnumerateArray() : Enumerable.Empty<JsonElement>())
    {
        var template = liveStations.First(st => st.StationId == x.GetProperty("template").GetInt16());
        var data = template.Data with
        {
            StationId = x.GetProperty("stationId").GetInt16(),
            SideId = x.GetProperty("side").GetInt16(),
            ClusterId = (short)x.GetProperty("cluster").GetInt32(),
            Name = x.GetProperty("name").GetString()!,
            Position = [x.GetProperty("x").GetSingle(), x.GetProperty("y").GetSingle(), x.GetProperty("z").GetSingle()],
        };
        var station = new Station(data, template.Type);
        var home = mission.Sectors.First(sec => sec.StationRuntimes.Contains(template));
        attachStation.Invoke(home, [station]);
    }
    typeof(Srv).GetMethod("TestSeedPeers", BindingFlags.NonPublic | BindingFlags.Instance)!
        .Invoke(server, new object[] { peers });

    // Harness controls: the fixed-seed counting RNGs (the surrounding sim is
    // not ticked; these are the only draw consumers on this tape).
    var missionRng = new CountingRandom(facts.GetProperty("missionSeed").GetInt32());
    mission.Random = missionRng;
    var serverRng = new CountingRandom(facts.GetProperty("serverSeed").GetInt32());
    typeof(Srv).GetField("_rand", BindingFlags.NonPublic | BindingFlags.Instance)!
        .SetValue(server, serverRng);

    // Outbound capture: every published packet, in send order.
    var captured = new List<(uint Conn, byte[] Packet)>();
    typeof(Srv).GetField("TestPublicationCapture", BindingFlags.NonPublic | BindingFlags.Instance)!
        .SetValue(server, (Action<ConnectionId, byte[], int, bool>)((conn, packet, _, _) =>
            captured.Add((conn.Value, packet))));

    var conns = root.GetProperty("players").EnumerateArray()
        .Select(p => (uint)p.GetProperty("conn").GetInt32()).ToArray();
    var engine = new Engine(server, mission, ships, captured, missionRng, serverRng, sector, conns);
    // RS-H51 performance note (item 5): when RS_LOSS_BENCH is set, time the
    // aftermath step loop (the real handler calls + trace serialization, world
    // build excluded) and the managed bytes it allocates, to stderr. The golden
    // trace (stdout) is untouched.
    var bench = Environment.GetEnvironmentVariable("RS_LOSS_BENCH") == "1";
    var sw = new Stopwatch();
    long allocBefore = 0;
    if (bench)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        allocBefore = GC.GetTotalAllocatedBytes(true);
        sw.Start();
    }
    foreach (var (step, k) in root.GetProperty("steps").EnumerateArray().Select((v, k) => (v, k)))
        engine.Apply(k, step);
    if (bench)
    {
        sw.Stop();
        var alloc = GC.GetTotalAllocatedBytes(true) - allocBefore;
        Console.Error.WriteLine($"BENCH steps={root.GetProperty("steps").GetArrayLength()} elapsed_ns={sw.Elapsed.Ticks * 100} alloc_bytes={alloc}");
    }
    return engine.Buffer.ToString();

    static void AssertEq<T>(string what, T expected, T actual)
    {
        if (!Equals(expected, actual))
            throw new InvalidOperationException($"fact drift: {what}: script={expected} production={actual}");
    }
    static void Expect<T>(string what, T expected, T actual)
    {
        if (!Equals(expected, actual))
            throw new InvalidOperationException($"fact drift: {what}: script={expected} production={actual}");
    }
}

static Ship AssembleShip(Mission mission, Sector sector, JsonElement p)
{
    if (!mission.Core.HullTypes.TryGetValue((short)p.GetProperty("hull").GetInt32(), out var hull))
        throw new InvalidOperationException($"unknown hull {p.GetProperty("hull").GetInt32()}");
    var pos = new Vector3(p.GetProperty("x").GetSingle(), p.GetProperty("y").GetSingle(), p.GetProperty("z").GetSingle());
    var vel = new Vector3(p.GetProperty("vx").GetSingle(), p.GetProperty("vy").GetSingle(), p.GetProperty("vz").GetSingle());
    var ship = new Ship((short)p.GetProperty("shipId").GetInt32(), hull, pos, vel, Orientation.Identity)
    {
        SideId = (short)p.GetProperty("side").GetInt32(),
    };
    // A scripted ship may name its own cluster (the scale fixtures spread ships
    // over the map's sectors so the sector-order walks are covered).
    var where = p.TryGetProperty("sector", out var named)
        ? mission.Sectors.FirstOrDefault(s => s.Id == named.GetInt16()) ?? sector
        : sector;
    mission.PlaceShip(ship, where);
    if (p.TryGetProperty("dockStation", out var dock) && dock.GetInt16() >= 0)
        ship.StationId = dock.GetInt16();
    foreach (var part in p.GetProperty("parts").EnumerateArray())
    {
        var pt = mission.Core.PartTypes[(short)part.GetProperty("part").GetInt32()];
        if (ship.MountPart(pt, (short)part.GetProperty("amount").GetInt32(),
                (byte)part.GetProperty("mount").GetInt32(),
                (byte)(part.TryGetProperty("fraction", out var f) ? f.GetInt32() : 240)) is null)
            throw new InvalidOperationException("seed part refused");
    }
    if (p.TryGetProperty("ammo", out var ammo)) ship.Ammo = (short)ammo.GetInt32();
    if (p.TryGetProperty("fuel", out var fuel)) ship.SetFuel(fuel.GetSingle());
    return ship;
}

static Srv Boot(string art)
{
    var config = new SrvConfig
    {
        ArtPath = art,
        StaticCore = "PCore001.igc",
        Port = 0,
        UpdatesPerSecond = 20,
        Broadcast = new() { MinUpdateHz = 2, ShipUpdateModel = "native" },
        Games =
        [
            new()
            {
                Name = "RS-H51 combat aftermath",
                // RS-F10: the scale fixtures boot a map with more sectors than
                // the old H51 fixed array (MAX_SECTORS 16) could hold; the
                // default stays the frozen RS-H51 world.
                Map = Environment.GetEnvironmentVariable("RS_H51_MAP") is { Length: > 0 } mapName
                    ? mapName
                    : "XXV_simple.igc",
                Teams = int.TryParse(Environment.GetEnvironmentVariable("RS_H51_TEAMS"), out var t) ? t : 2,
                CivIds = Environment.GetEnvironmentVariable("RS_H51_CIVS") is { } c
                    ? c.Split(',').Select(int.Parse).ToArray() : [1, 3],
                SideNames = Environment.GetEnvironmentVariable("RS_H51_TEAMS") is "3"
                    ? ["Alpha", "Bravo", "Charlie"] : ["Alpha", "Bravo"],
            },
        ],
    };
    var server = new Srv { SpawnInitialMinersAtBoot = false };
    server.Boot(config);
    return server;
}

/// <summary>The step applier: one canonical row per observation, in the fixed
/// trace format shared with the Rust driver. The outcome tokens label the
/// production handler's own decision, computed from the public gates BEFORE
/// the call and cross-checked by the state/messages after it.</summary>
sealed class Engine(Srv server, Mission mission, List<Ship> ships,
    List<(uint Conn, byte[] Packet)> captured, CountingRandom missionRng,
    CountingRandom serverRng, Sector sector, uint[] conns)
{
    // RemoveStation is public (Sector.cs) — call it directly.

    private readonly MethodInfo _syncStationData = typeof(Sector)
        .GetMethod("SyncStationData", BindingFlags.NonPublic | BindingFlags.Instance)!;
    private readonly MethodInfo _performRescue = typeof(Srv)
        .GetMethod("PerformRescue", BindingFlags.NonPublic | BindingFlags.Instance)!;
    private readonly MethodInfo _performStationRescue = typeof(Srv)
        .GetMethod("PerformStationRescue", BindingFlags.NonPublic | BindingFlags.Instance)!;
    private readonly MethodInfo _departSide = typeof(Srv)
        .GetMethod("DeactivateSideForPeerDeparture", BindingFlags.NonPublic | BindingFlags.Instance)!;
    private readonly uint[] Conns = conns;
    // The known station list (a killed station leaves the sector's runtime
    // list; the dump still reports it as gone).
    private readonly List<Station> _stations = mission.Sectors
        .SelectMany(s => s.StationRuntimes).ToList();
    public StringBuilder Buffer { get; } = new();

    public void Apply(int k, JsonElement step)
    {
        var mode = step.GetProperty("mode").GetString()!;
        string outcome;
        switch (mode)
        {
            case "damage":
                outcome = Damage(step);
                break;
            case "destroy":
                outcome = DestroyStation(step);
                break;
            case "bothdestroy":
                // The simultaneous last-base loss of two sides on one tick:
                // both destruction sequences run inside this single step, in
                // script order, before the dump (Sector.cs's one-pass tail).
                DestroyStation(step.GetProperty("a"));
                DestroyStation(step.GetProperty("b"));
                outcome = "both";
                break;
            case "capture":
                outcome = CaptureStation(step);
                break;
            case "rescue":
                outcome = Rescue(step);
                break;
            case "rescuestation":
                outcome = StationRescue(step);
                break;
            case "depart":
                outcome = Depart(step);
                break;
            case "unlist":
                // Harness control (test setup on the production surface): the
                // P439 post-game-over ROTATION is RS-H52 territory — it would
                // migrate the peers into a rebuilt world mid-tape. Removing
                // the mission from the server's live list makes
                // RotateMissionAfterGameOver's own `idx < 0` guard skip the
                // rotation while every elimination/game-over rule under test
                // still runs for real. Documented in the report.
                ((System.Collections.Generic.List<Mission>)typeof(Srv)
                    .GetField("_missions", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .GetValue(server)!).Remove(mission);
                outcome = "ok";
                break;
            case "tick":
                // The recorded live cadence is the CLOCK only — this slice is
                // event-driven and the surrounding sim is not ticked (the
                // report states the scope); the tick row carries the time.
                outcome = "tick";
                break;
            case "lives":
                mission.Lives = step.GetProperty("lives").GetInt16();
                outcome = "ok";
                break;
            case "deathset":
                ScoreOf(LiveShipOf(ships[step.GetProperty("player").GetInt32()])!)
                    .Deaths = step.GetProperty("deaths").GetInt32();
                outcome = "ok";
                break;
            default:
                throw new InvalidOperationException($"unknown mode {mode}");
        }
        Dump(k, mode, outcome);
    }

    private string Damage(JsonElement step)
    {
        var victim = ships.First(s => s.Id == step.GetProperty("ship").GetInt16());
        var launcher = step.TryGetProperty("by", out var by) && by.GetInt32() >= 0
            ? ships.First(s => s.Id == by.GetInt16())
            : null;
        var amount = step.GetProperty("amount").GetSingle();
        var dmgType = (byte)step.GetProperty("type").GetInt32();
        var p1 = Vec(step.GetProperty("p1"));
        var p2 = Vec(step.GetProperty("p2"));
        var dr = victim.ReceiveDamage(dmgType, amount, Time(step, "now"), p1, p2, launcher);
        return dr.ToString().ToLowerInvariant();
    }

    private string DestroyStation(JsonElement step)
    {
        var station = _stations.First(s => s.StationId == step.GetProperty("station").GetInt16());
        var launcher = step.TryGetProperty("by", out var by) && by.GetInt32() >= 0
            ? ships.First(s => s.Id == by.GetInt16())
            : null;
        var amount = step.GetProperty("amount").GetSingle();
        var dmgType = (byte)step.GetProperty("type").GetInt32();
        var p1 = Vec(step.GetProperty("p1"));
        var p2 = station.Center;
        // The sector's station-hit tail (Sector.cs:2680-2705): damage first,
        // then on the first lethal crossing remove + KillStationEvent +
        // NotifyStationVictory + SideLostRestartStation, in that order.
        var killed = station.ReceiveDamage(dmgType, amount, Time(step, "now"), p1, p2, launcher);
        if (killed == DamageResult.Killed && station is { } st)
        {
            // The station's OWN sector (its cluster names it, not Sectors[0]).
            mission.Sectors.First(sec => sec.StationRuntimes.Contains(st)).RemoveStation(st);
            if (launcher is Ship ls && ls.Mission is { } m)
            {
                m.Site.KillStationEvent(st, ls, amount);
                m.NotifyStationVictory(st, ls);
                m.Site.SideLostRestartStation(m, st.SideId);
            }
        }
        return killed.ToString().ToLowerInvariant();
    }

    private string CaptureStation(JsonElement step)
    {
        var station = _stations.First(s => s.StationId == step.GetProperty("station").GetInt16());
        var captor = ships.First(s => s.Id == step.GetProperty("by").GetInt16());
        // The sector's capture branch (Sector.cs:2630-2646), in order: the
        // seam FIRST (sidOld still current), then the re-side, the data sync,
        // the victory notify and the site's SideLostRestartStation.
        var oldSide = station.SideId;
        mission.Site.CaptureStationEvent(captor, station);
        station.Capture(captor.SideId!.Value);
        _syncStationData.Invoke(sector, new object[] { station });
        mission.NotifyStationVictory(station, captor, captured: true, oldSide: oldSide);
        mission.Site.SideLostRestartStation(mission, oldSide);
        return "captured";
    }

    private string Rescue(JsonElement step)
    {
        var rescuee = ships.First(s => s.Id == step.GetProperty("pod").GetInt16());
        var rescuer = ships.First(s => s.Id == step.GetProperty("by").GetInt16());
        _performRescue.Invoke(server, new object[] { rescuee, rescuer });
        return "ok";
    }

    private string StationRescue(JsonElement step)
    {
        var rescuee = ships.First(s => s.Id == step.GetProperty("pod").GetInt16());
        var station = _stations.First(s => s.StationId == step.GetProperty("station").GetInt16());
        _performStationRescue.Invoke(server, new object[] { rescuee, station });
        return "ok";
    }

    private string Depart(JsonElement step)
    {
        var side = mission.Sides.First(s => s.Id == step.GetProperty("side").GetInt16());
        _departSide.Invoke(server, new object[] { mission, side });
        return "ok";
    }

    private static Vector3 Vec(JsonElement v) =>
        new(v[0].GetSingle(), v[1].GetSingle(), v[2].GetSingle());

    private static double Time(JsonElement step, string key) =>
        BitConverter.UInt64BitsToDouble(ulong.Parse(step.GetProperty(key).GetString()!, NumberStyles.HexNumber));

    // ── canonical dump ─────────────────────────────────────────────────────

    private readonly MethodInfo _flush = typeof(Srv).GetMethod("FlushBroadcastSnapshots",
        BindingFlags.NonPublic | BindingFlags.Instance)!;
    // A game-over path can leave a broadcast snapshot OPEN (Begin without
    // Complete); every later delivery queues into it instead of publishing.
    // The dump completes + flushes it so the step's alerts all reach the
    // capture in delivery (= send) order.
    private readonly MethodInfo _complete = typeof(Srv).GetMethod("CompleteBroadcastSnapshot",
        BindingFlags.NonPublic | BindingFlags.Instance)!;

    private void Dump(int k, string mode, string outcome)
    {
        var sb = Buffer;
        sb.Append($"step|{k}|cmd|{mode}|{outcome}\n");
        // Publish the queued broadcast snapshot so TestPublicationCapture
        // sees this step's alerts in send order (the same seam the RS-H49
        // driver uses), completing any snapshot a game-over path left open.
        _complete.Invoke(server, []);
        _flush.Invoke(server, []);
        foreach (var (conn, packet) in captured)
        {
            // Filter to the ordered aftermath alert set: PLAYER_RESCUED(16),
            // SHIP_DELETE(20), CHATMESSAGE(23), STATION_CAPTURE(58),
            // STATION_DESTROYED(59), SIDE_INACTIVE(68), EJECT(77),
            // TELEPORT_ACK(102), KILL_SHIP(105), ENTER_LIFEPOD(166),
            // EXPLOSION_EVENT(207). GAME_STATE(155)/GAME_OVER(62) are victory
            // artifacts (RS-H52); SET_CLUSTER/pose/status/treasure fan-out is
            // RS-H60/H63 — both excluded, the state they carry lands on the
            // ship/side/station rows.
            foreach (var message in FedPacket.Unpack(packet))
            {
                ushort fmid = (ushort)(message[2] | message[3] << 8);
                if (!AftermathFmids.Contains(fmid)) goto nextPacket;
            }
            sb.Append($"step|{k}|msg|{conn}|{Convert.ToHexString(packet).ToLowerInvariant()}\n");
            nextPacket: ;
        }
        captured.Clear();
        // The score objects (PlayerScore, igc.h:5658-5727), keyed by the
        // script's peer order (the _peerShips insertion order).
        foreach (var (ship, conn) in ships.Zip(Conns))
        {
            var live = LiveShipOf(ship);
            if (live is null) continue;
            var ps = ScoreOf(live);
            sb.Append($"step|{k}|score|{conn}|{ps.Kills}|{ps.Deaths}|{ps.Ejections}|{ps.Rescues}|{ps.Assists}|" +
                $"{BitsF(ps.PlayerKills)}|{BitsF(ps.MinerKills)}|{BitsF(ps.BuilderKills)}|{BitsF(ps.LayerKills)}|" +
                $"{BitsF(ps.CarrierKills)}|{BitsF(ps.BaseKills)}|{BitsF(ps.BaseCaptures)}|{BitsF(ps.CombatRating)}\n");
        }
        // The side counters (Side.cs:472-517).
        foreach (var s in mission.Sides)
            sb.Append($"step|{k}|side|{s.Id}|{s.Kills}|{s.Deaths}|{s.Ejections}|{s.BaseKills}|{s.BaseCaptures}|{(s.Active ? 1 : 0)}\n");
        // The ship lifecycle rows.
        foreach (var ship in ships)
        {
            string state = ship.Dead ? "dead"
                : ship.StationId is not null ? "docked"
                : ship.HullType.HasCapability(DataHullTypeIGC.HabmLifepod) ? "ejected"
                : "flying";
            sb.Append($"step|{k}|ship|{ship.Id}|{ship.HullType.HullId}|{ship.SideId}|{(ship.Sector?.Id ?? (short)-1)}|" +
                $"{ship.StationId ?? (short)-1}|{state}|{BitsF(ship.Fraction)}\n");
        }
        // The station rows (a removed station reports gone).
        foreach (var st in _stations)
        {
            var present = mission.Sectors.Any(sec => sec.StationRuntimes.Contains(st));
            sb.Append($"step|{k}|station|{st.StationId}|{st.SideId}|{st.Data.StationTypeId}|{(present ? 1 : 0)}|" +
                $"{BitsF(st.ArmorFraction)}|{BitsF(st.ShieldFraction)}\n");
        }
        // The draw counts (the counting RNGs): the mission-stream doubles,
        // the server `_rand` Next() ints (the loot rolls) and the server
        // `_rand` NextDouble draws (the eject-direction stream).
        sb.Append($"step|{k}|draws|{missionRng.Doubles}|{serverRng.Ints}|{serverRng.Doubles}\n");
        // The last-base / side-out facts RS-H52 consumes.
        foreach (var s in mission.Sides)
        {
            var hasRestart = mission.Sectors.SelectMany(sec => sec.StationRuntimes)
                .Any(st => st.SideId == s.Id && st.Type.HasCapability(DataStationTypeIGC.SabmRestart));
            sb.Append($"step|{k}|sideout|{s.Id}|{(s.Active ? 1 : 0)}|{(hasRestart ? 1 : 0)}\n");
        }
    }

    private static string BitsF(float f) => BitConverter.SingleToUInt32Bits(f).ToString("x8");

    private static readonly HashSet<ushort> AftermathFmids =
    [
        PlayerRescued.Fmid, ShipDelete.Fmid, ChatMessage.Fmid, StationCapture.Fmid,
        StationDestroyed.Fmid, SideInactive.Fmid, Eject.Fmid, TeleportAck.Fmid,
        KillShip.Fmid, EnterLifepod.Fmid, 207,
    ];

    private object? LiveShipOf(Ship ship)
    {
        var all = (System.Collections.IEnumerable)typeof(Srv)
            .GetProperty("Ships", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(server)!;
        foreach (var live in all)
            if (ReferenceEquals(live.GetType().GetProperty("Ship")!.GetValue(live), ship))
                return live;
        return null;
    }

    private static Allegiance.Server.PlayerScore ScoreOf(object live) =>
        (Allegiance.Server.PlayerScore)live.GetType().GetProperty("PlayerScore")!.GetValue(live)!;

}/// <summary>A counting System.Random — the draw tape the comparison counts.
/// .NET's Random methods are virtual, so the counters see every draw the
/// production code makes through Rng.Next/Rng.NextDouble on this instance.</summary>
sealed class CountingRandom(int seed) : Random(seed)
{
    public long Doubles;
    public long Ints;
    public override double NextDouble() { Doubles++; return base.NextDouble(); }
    public override int Next() { Ints++; return base.Next(); }
    public override int Next(int maxValue) { Ints++; return base.Next(maxValue); }
    public override int Next(int minValue, int maxValue) { Ints++; return base.Next(minValue, maxValue); }
}

