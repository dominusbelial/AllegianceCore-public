// RS-H49: independent driver invoking UNMODIFIED production C# entrypoints —
// the booted Allegiance.Server's real production/loadout handlers (the
// ServerHost BucketCompleted seam -> OnBucketCompleted -> CompleteDevelopment /
// CompleteStationType / CompleteDroneType through the real Mission.Update
// bucket pass, HandleBucketDonate, ApplyLoadout, HandleSwapPart,
// HandleDropPart). Private/internal members are reached by reflection only —
// no C# production logic is re-implemented here. The `facts` mode measures the
// production world (side state, bucket catalog, owned stations, the core
// tables the tape touches, the ship-id counter) so the corpus can freeze them
// as script inputs; the `run` mode asserts the frozen facts against the live
// production state (fail-closed drift detection).
//
// Drone/station-type buckets do not exist in XXV_simple's synthetic catalog;
// the driver ADDS them through the public Bucket constructor + the internal
// Side.ResetStartingBuckets seam (test setup on the production surface — the
// same pattern RS-H48 used for wallet/leader seeding). The completion flows
// themselves are the real production code paths.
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
    Console.Error.WriteLine("usage: rs-production-oracle facts <artPath> | rs-production-oracle <script.json>");
    return 1;
}

var art = args.Length > 1 && Directory.Exists(args[1])
    ? args[1]
    : Environment.GetEnvironmentVariable("ALLEGIANCE_ARTWORK_PATH")
        ?? throw new InvalidOperationException("artwork path argument or ALLEGIANCE_ARTWORK_PATH required");

// Boot logs a lot; keep the canonical payload the only stdout.
var realOut = Console.Out;
var logSink = Environment.GetEnvironmentVariable("RS_H49_LOG");
Console.SetOut(logSink is null ? TextWriter.Null : new StreamWriter(logSink));
try
{
    if (args[0] == "facts")
    {
        realOut.Write(Facts(art));
        return 0;
    }

    if (args.Length == 3 && args[2] == "bench")
    {
        realOut.Write(Bench(art, args[0], int.Parse(args[1])));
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

static string ClassHash(string[] rows) =>
    Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("|", rows)))).ToLowerInvariant();

// ── facts mode: measure the production world ───────────────────────────────

static string Facts(string art)
{
    using var server = Boot(art);
    var mission = server.Missions[0];
    var nextShipId = (int)typeof(Srv)
        .GetField("_nextShipId", BindingFlags.NonPublic | BindingFlags.Instance)!
        .GetValue(server)!;
    var o = new
    {
        nextShipId,
        prosperityEnabled = mission.ProsperityEnabled,
        sides = mission.Sides.Select(s => new
        {
            id = s.Id,
            money = s.Money,
            active = s.Active,
            researchPlan = mission.ResearchPlans.ContainsKey(s.Id),
            ga = s.GlobalAttributes.ToArray().Select(BitsF).ToArray(),
            devTechs = Convert.ToHexString(s.DevelopmentTechs.ToBytes()).ToLowerInvariant(),
            buildingTechs = Convert.ToHexString(s.BuildingTechs.ToBytes()).ToLowerInvariant(),
        }),
        buckets = mission.Sides.SelectMany(s => s.Buckets.Select(b => new
        {
            side = s.Id,
            id = b.Id,
            itemType = (int)b.ItemType,
            devId = b.Development?.DevelopmentId ?? (short)-1,
            droneId = b.DroneType?.DroneTypeId ?? (short)-1,
            stationId = b.StationType?.StationTypeId ?? (short)-1,
            price = b.Price,
            timeToBuild = b.TimeToBuild,
            canBuy = s.CanBuy(b),
        })),
        stations = mission.Sectors.SelectMany(sec => sec.StationRuntimes).Select(st => new
        {
            sector = st.Data.ClusterId,
            stationId = st.StationId,
            side = st.SideId,
            typeId = st.Data.StationTypeId,
            ttbmLocal = Convert.ToHexString(st.Type.TtbmLocal).ToLowerInvariant(),
        }),
        hulls = mission.Core.HullTypes.Values.OrderBy(h => h.HullId).Select(h => new
        {
            id = h.HullId,
            price = h.Price,
            groupId = (int)h.GroupId,
            lifepod = h.HasCapability(DataHullTypeIGC.HabmLifepod),
            ttbmRequired = Convert.ToHexString(h.TtbmRequired).ToLowerInvariant(),
            successor = h.SuccessorHullId,
            maxAmmo = (int)h.MaxAmmo,
            maxFuel = BitsF(h.MaxFuel),
            capacityMagazine = (int)h.CapacityMagazine,
            capacityDispenser = (int)h.CapacityDispenser,
            capacityChaffLauncher = (int)h.CapacityChaffLauncher,
            hardpointMask = h.Hardpoints.Select(hp => (int)hp.PartMask).ToArray(),
            pmEquipment = h.PmEquipment.Select(m => (int)m).ToArray(),
        }),
        parts = mission.Core.PartTypes.Values.OrderBy(p => p.PartId).Select(p => new
        {
            id = p.PartId,
            et = (int)p.EquipmentType,
            price = p.Price,
            ttbmRequired = Convert.ToHexString(p.TtbmRequired).ToLowerInvariant(),
            successor = p.SuccessorPartId,
            partMask = (int)p.PartMask,
            isPack = p.Type is DataPartTypeIGC.Pack,
            packAmmo = p.Type is DataPartTypeIGC.Pack pk && pk.PackType == 0,
        }),
        drones = mission.Core.DroneTypes.Values.OrderBy(d => d.DroneTypeId).Select(d => new
        {
            id = d.DroneTypeId,
            pilotType = (int)d.PilotType,
            hullId = d.HullTypeId,
            etidLaid = d.EtidLaid,
            ttbmRequired = Convert.ToHexString(d.TtbmRequired).ToLowerInvariant(),
            mineLayer = d.PilotType == Ship.PilotTypeLayer && mission.Core.MineTypes.ContainsKey(d.EtidLaid),
        }),
        stationTypes = mission.Core.StationTypes.Values.OrderBy(t => t.StationTypeId).Select(t => new
        {
            id = t.StationTypeId,
            ttbmRequired = Convert.ToHexString(t.TtbmRequired).ToLowerInvariant(),
            ttbmLocal = Convert.ToHexString(t.TtbmLocal).ToLowerInvariant(),
            successor = t.SuccessorStationTypeId,
            constructionDroneTypeId = t.ConstructionDroneTypeId,
            constructorNeedRockSound = t.ConstructorNeedRockSound,
        }),
        devs = mission.Core.Developments.Values.OrderBy(d => d.DevelopmentId).Select(d => new
        {
            id = d.DevelopmentId,
            gas = d.Gas.Select(BitsF).ToArray(),
            effects = Convert.ToHexString(d.TtbmEffects).ToLowerInvariant(),
            required = Convert.ToHexString(d.TtbmRequired).ToLowerInvariant(),
        }),
        devClassCount = mission.Core.Developments.Count,
        devClassHash = ClassHash(mission.Core.Developments.Keys.OrderBy(k => k).Select(k => k.ToString()).ToArray()),
        bucketClassHash = ClassHash(mission.Sides
            .SelectMany(s => s.Buckets.GroupBy(b => (int)b.ItemType)
                .Select(g => $"{s.Id}:{g.Key}:{g.Count()}"))
            .OrderBy(x => x, StringComparer.Ordinal).ToArray()),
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
    // Harness control: paydays are RS-H48's subsystem, outside this slice's
    // comparison set. The real Mission arms NextPaydayTime at the first
    // Started tick (Mission.cs:1172-1174); parking it far beyond the tape's
    // window keeps the payday block dormant so only the production rules under
    // test can move money (the Rust port models no payday at all).
    typeof(Mission).GetProperty("NextPaydayTime", BindingFlags.NonPublic | BindingFlags.Instance)!
        .SetValue(mission, 1e15);
    // Harness control: Mission.Random defaults to the time-seeded Random.Shared
    // (Mission.cs:35), which the sim's flight/chatter legs draw from — the
    // production rules under test draw NOTHING (zero-draw path). A fixed seed
    // makes the surrounding sim deterministic so the C# arm is reproducible;
    // the spawned drones' own flight behavior stays out of the comparison set.
    mission.Random = new Random(20261204);

    // ── fail-closed fact assertions (frozen script vs production) ──
    AssertEq("nextShipId", facts.GetProperty("nextShipId").GetInt32(),
        (int)typeof(Srv).GetField("_nextShipId", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(server)!);
    // The team-money completion's game-over arm is out of scope and must stay
    // unreachable (the same reachability compensation RS-H48 asserts).
    AssertEq("prosperityEnabled (out of scope: must stay false)",
        facts.GetProperty("prosperityEnabled").GetBoolean(), mission.ProsperityEnabled);
    var scriptSides = facts.GetProperty("sides").EnumerateArray().ToArray();
    AssertEq("side count", scriptSides.Length, mission.Sides.Count);
    foreach (var ss in scriptSides)
    {
        var side = mission.Sides.First(s => s.Id == ss.GetProperty("id").GetInt16());
        AssertEq($"side {side.Id} money", ss.GetProperty("money").GetInt64(), side.Money);
        AssertEq($"side {side.Id} active", ss.GetProperty("active").GetBoolean(), side.Active);
        AssertEq($"side {side.Id} researchPlan", ss.GetProperty("researchPlan").GetBoolean(),
            mission.ResearchPlans.ContainsKey(side.Id));
        var ga = side.GlobalAttributes.ToArray();
        foreach (var (gEl, k) in ss.GetProperty("ga").EnumerateArray().Select((v, k) => (v, k)))
            AssertEq($"side {side.Id} ga[{k}]", gEl.GetString(), BitsF(ga[k]));
        AssertEq($"side {side.Id} devTechs", ss.GetProperty("devTechs").GetString(),
            Convert.ToHexString(side.DevelopmentTechs.ToBytes()).ToLowerInvariant());
        AssertEq($"side {side.Id} buildingTechs", ss.GetProperty("buildingTechs").GetString(),
            Convert.ToHexString(side.BuildingTechs.ToBytes()).ToLowerInvariant());
    }
    foreach (var sb in facts.GetProperty("buckets").EnumerateArray())
    {
        var side = mission.Sides.First(s => s.Id == sb.GetProperty("side").GetInt16());
        var bucket = side.Buckets.First(b => b.Id == sb.GetProperty("id").GetInt16());
        AssertEq($"bucket {side.Id}/{bucket.Id} itemType", sb.GetProperty("itemType").GetInt32(), (int)bucket.ItemType);
        AssertEq($"bucket {side.Id}/{bucket.Id} devId", sb.GetProperty("devId").GetInt16(),
            bucket.Development?.DevelopmentId ?? (short)-1);
        AssertEq($"bucket {side.Id}/{bucket.Id} price", sb.GetProperty("price").GetInt32(), bucket.Price);
        AssertEq($"bucket {side.Id}/{bucket.Id} timeToBuild", sb.GetProperty("timeToBuild").GetInt32(), (int)bucket.TimeToBuild);
        AssertEq($"bucket {side.Id}/{bucket.Id} canBuy", sb.GetProperty("canBuy").GetBoolean(), side.CanBuy(bucket));
    }
    // The core tables: assert every frozen record against the live core.
    AssertHulls(facts.GetProperty("hulls").EnumerateArray().ToArray(), mission.Core);
    AssertParts(facts.GetProperty("parts").EnumerateArray().ToArray(), mission.Core);
    AssertDrones(facts.GetProperty("drones").EnumerateArray().ToArray(), mission.Core);
    AssertStationTypes(facts.GetProperty("stationTypes").EnumerateArray().ToArray(), mission.Core);
    AssertDevs(facts.GetProperty("devs").EnumerateArray().ToArray(), mission.Core);
    var scriptStations = facts.GetProperty("stations").EnumerateArray().ToArray();
    var liveStations = mission.Sectors.SelectMany(sec => sec.StationRuntimes)
        .Select(st => (sector: (short)st.Data.ClusterId, id: st.StationId, side: st.SideId, type: st.Data.StationTypeId,
            local: Convert.ToHexString(st.Type.TtbmLocal).ToLowerInvariant())).ToArray();
    AssertEq("station count", scriptStations.Length, liveStations.Length);
    for (var i = 0; i < scriptStations.Length; i++)
    {
        var ss = scriptStations[i];
        var ls = liveStations[i];
        AssertEq($"station[{i}] sector", ss.GetProperty("sector").GetInt16(), ls.sector);
        AssertEq($"station[{i}] id", ss.GetProperty("stationId").GetInt16(), ls.id);
        AssertEq($"station[{i}] side", ss.GetProperty("side").GetInt16(), ls.side);
        AssertEq($"station[{i}] type", ss.GetProperty("typeId").GetInt16(), ls.type);
        AssertEq($"station[{i}] ttbmLocal", ss.GetProperty("ttbmLocal").GetString(), ls.local);
    }

    // The private-corpus class counts/hashes: recompute over the live core and
    // compare with the frozen block (counts/hashes only — no corpus data in
    // the public trace).
    var devIds = mission.Core.Developments.Keys.OrderBy(k => k).ToArray();
    var devHash = ClassHash(devIds.Select(k => k.ToString()).ToArray());
    AssertEq("dev class count", facts.GetProperty("devClassCount").GetInt32(), devIds.Length);
    AssertEq("dev class hash", facts.GetProperty("devClassHash").GetString(), devHash);
    var bucketClasses = mission.Sides
        .SelectMany(s => s.Buckets.GroupBy(b => (int)b.ItemType)
            .Select(g => $"{s.Id}:{g.Key}:{g.Count()}"))
        .OrderBy(x => x, StringComparer.Ordinal).ToArray();
    var bucketHash = ClassHash(bucketClasses);
    AssertEq("bucket class hash", facts.GetProperty("bucketClassHash").GetString(), bucketHash);

    // ── world assembly ────────────────────────────────────────────────────
    var sector = mission.Sectors[0];
    var peers = new List<(ConnectionId Conn, Ship Ship, Sector Sector)>();
    var ships = new List<Ship>();
    var conns = new List<uint>();
    foreach (var p in root.GetProperty("players").EnumerateArray())
    {
        if (!mission.Core.HullTypes.TryGetValue((short)p.GetProperty("hull").GetInt32(), out var hull))
            throw new InvalidOperationException($"unknown hull {p.GetProperty("hull").GetInt32()}");
        var ship = new Ship((short)p.GetProperty("shipId").GetInt32(), hull,
            Vector3.Zero, Vector3.Zero, Orientation.Identity) { SideId = (short)p.GetProperty("side").GetInt32() };
        mission.PlaceShip(ship, sector);
        ships.Add(ship);
        conns.Add((uint)p.GetProperty("conn").GetInt32());
        peers.Add((new ConnectionId((uint)p.GetProperty("conn").GetInt32()), ship, sector));
        ship.RefundableHullValue = p.GetProperty("refundableHull").GetInt32();
        // Dock at the side's home station (the ApplyLoadout station scan).
        if (p.TryGetProperty("dockStation", out var dock) && dock.GetInt16() >= 0)
            ship.StationId = dock.GetInt16();
        // Seed the starting loadout (equipment then cargo).
        foreach (var part in p.GetProperty("parts").EnumerateArray())
        {
            var pt = ResolvePart(mission.Core, (short)part.GetProperty("part").GetInt32());
            var mount = (byte)part.GetProperty("mount").GetInt32();
            var amount = (short)part.GetProperty("amount").GetInt32();
            var fraction = (byte)part.GetProperty("fraction").GetInt32();
            if (mount >= 0)
            {
                if (ship.MountPart(pt, amount, mount, fraction) is null)
                    throw new InvalidOperationException("seed part refused");
            }
            else if (!ship.TryMountCargoPart(pt, amount, mount, fraction))
                throw new InvalidOperationException("seed cargo refused");
        }
    }
    typeof(Srv).GetMethod("TestSeedPeers", BindingFlags.NonPublic | BindingFlags.Instance)!
        .Invoke(server, new object[] { peers });

    var wallets = ships.Select(ship => WalletOf(server, ship)).ToList();
    foreach (var (p, i) in root.GetProperty("players").EnumerateArray().Select((v, i) => (v, i)))
        wallets[i].Money = p.GetProperty("wallet").GetInt32();

    // Seed the scripted side setup (dev techs; the reconcile snapshot resets).
    foreach (var s in root.GetProperty("setup").EnumerateArray())
    {
        var side = mission.Sides.First(x => x.Id == s.GetProperty("side").GetInt16());
        if (s.TryGetProperty("devTechs", out var dev))
            side.DevelopmentTechs = TechTreeBitMask.FromBytes(Convert.FromHexString(dev.GetString()!));
    }

    // ADD the scripted drone/station-type buckets through the public Bucket
    // constructor + the internal ResetStartingBuckets seam (test setup).
    AddExtraBuckets(mission, root);

    // Outbound capture: every published packet, in send order.
    var captured = new List<(uint Conn, byte[] Packet)>();
    typeof(Srv).GetField("TestPublicationCapture", BindingFlags.NonPublic | BindingFlags.Instance)!
        .SetValue(server, (Action<ConnectionId, byte[], int, bool>)((conn, packet, _, _) =>
            captured.Add((conn.Value, packet))));

    var tracked = new HashSet<(short, short)>(root.GetProperty("trackedBuckets").EnumerateArray()
        .Select(t => ((short)t[0].GetInt16(), (short)t[1].GetInt16())));
    var engine = new Engine(server, mission, ships, conns, wallets, captured, tracked);
    foreach (var (step, k) in root.GetProperty("steps").EnumerateArray().Select((v, k) => (v, k)))
        engine.Apply(k, step);
    return engine.Buffer.ToString();

    static void AssertEq<T>(string what, T expected, T actual)
    {
        if (!Equals(expected, actual))
            throw new InvalidOperationException($"fact drift: {what}: script={expected} production={actual}");
    }
}

/// <summary>Append the scripted drone/station-type buckets to their sides —
/// the public Bucket constructor over the side's existing bucket site, then
/// the internal ResetStartingBuckets seam (which re-points Side and clears the
/// reconcile snapshot).</summary>
static void AddExtraBuckets(Mission mission, JsonElement root)
{
    foreach (var b in root.GetProperty("extraBuckets").EnumerateArray())
    {
        var side = mission.Sides.First(x => x.Id == b.GetProperty("side").GetInt16());
        var anchor = side.Buckets.First();
        var site = (Allegiance.Core.Sim.IIgcSite)typeof(Bucket)
            .GetField("_site", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(anchor)!;
        Bucket bucket = b.GetProperty("itemType").GetInt32() switch
        {
            4 => new Bucket(site, b.GetProperty("id").GetInt16(), BucketItemType.BitDroneType,
                b.GetProperty("price").GetInt32(), b.GetProperty("timeToBuild").GetUInt32(),
                b.GetProperty("name").GetString()!, "",
                droneType: mission.Core.DroneTypes[(short)b.GetProperty("itemId").GetInt32()]),
            5 => new Bucket(site, b.GetProperty("id").GetInt16(), BucketItemType.BitStationType,
                b.GetProperty("price").GetInt32(), b.GetProperty("timeToBuild").GetUInt32(),
                b.GetProperty("name").GetString()!, "",
                stationType: mission.Core.StationTypes[(short)b.GetProperty("itemId").GetInt32()]),
            _ => throw new InvalidOperationException($"unsupported extra bucket item type {b.GetProperty("itemType").GetInt32()}"),
        };
        var all = side.Buckets.Concat(new[] { bucket }).ToArray();
        typeof(Side).GetMethod("ResetStartingBuckets", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(side, new object[] { all });
    }
}

static DataPartTypeIGC ResolvePart(StaticCore core, short id)
{
    if (core.PartTypes.TryGetValue(id, out var part)) return part;
    if (core.TryBuildExpendableLauncher(id, out var launcher)) return launcher;
    throw new InvalidOperationException($"part {id} absent from the core");
}

static void AssertHulls(JsonElement[] frozen, StaticCore core)
{
    foreach (var h in frozen)
    {
        var id = h.GetProperty("id").GetInt16();
        if (!core.HullTypes.TryGetValue(id, out var live))
            throw new InvalidOperationException($"fact drift: hull {id} absent");
        Expect("hull price", h.GetProperty("price").GetInt32(), live.Price);
        Expect("hull groupId", h.GetProperty("groupId").GetInt32(), (int)live.GroupId);
        Expect("hull lifepod", h.GetProperty("lifepod").GetBoolean(), live.HasCapability(DataHullTypeIGC.HabmLifepod));
        Expect("hull ttbm", h.GetProperty("ttbmRequired").GetString(), Convert.ToHexString(live.TtbmRequired).ToLowerInvariant());
        Expect("hull successor", h.GetProperty("successor").GetInt16(), live.SuccessorHullId);
        Expect("hull maxAmmo", h.GetProperty("maxAmmo").GetInt32(), (int)live.MaxAmmo);
        Expect("hull maxFuel", h.GetProperty("maxFuel").GetString(), BitsF(live.MaxFuel));
        Expect("hull capMag", h.GetProperty("capacityMagazine").GetInt32(), (int)live.CapacityMagazine);
        Expect("hull capDisp", h.GetProperty("capacityDispenser").GetInt32(), (int)live.CapacityDispenser);
        Expect("hull capChaff", h.GetProperty("capacityChaffLauncher").GetInt32(), (int)live.CapacityChaffLauncher);
        var hp = live.Hardpoints.Select(x => (int)x.PartMask).ToArray();
        Expect("hull hardpoints", JsonSerializer.Serialize(hp), JsonSerializer.Serialize(h.GetProperty("hardpointMask").EnumerateArray().Select(x => x.GetInt32()).ToArray()));
        var pm = live.PmEquipment.Select(x => (int)x).ToArray();
        Expect("hull pmEquipment", JsonSerializer.Serialize(pm), JsonSerializer.Serialize(h.GetProperty("pmEquipment").EnumerateArray().Select(x => x.GetInt32()).ToArray()));
    }
    static void Expect<T>(string what, T expected, T actual)
    {
        if (!Equals(expected, actual))
            throw new InvalidOperationException($"fact drift: {what}: script={expected} production={actual}");
    }
}

static void AssertParts(JsonElement[] frozen, StaticCore core)
{
    foreach (var p in frozen)
    {
        var id = p.GetProperty("id").GetInt16();
        if (!core.PartTypes.TryGetValue(id, out var live))
            throw new InvalidOperationException($"fact drift: part {id} absent");
        Expect("part et", p.GetProperty("et").GetInt32(), (int)live.EquipmentType);
        Expect("part price", p.GetProperty("price").GetInt32(), live.Price);
        Expect("part ttbm", p.GetProperty("ttbmRequired").GetString(), Convert.ToHexString(live.TtbmRequired).ToLowerInvariant());
        Expect("part successor", p.GetProperty("successor").GetInt16(), live.SuccessorPartId);
        Expect("part mask", p.GetProperty("partMask").GetInt32(), (int)live.PartMask);
        Expect("part isPack", p.GetProperty("isPack").GetBoolean(), live.Type is DataPartTypeIGC.Pack);
        Expect("part packAmmo", p.GetProperty("packAmmo").GetBoolean(),
            live.Type is DataPartTypeIGC.Pack pk && pk.PackType == 0);
    }
    static void Expect<T>(string what, T expected, T actual)
    {
        if (!Equals(expected, actual))
            throw new InvalidOperationException($"fact drift: {what}: script={expected} production={actual}");
    }
}

static void AssertDrones(JsonElement[] frozen, StaticCore core)
{
    foreach (var d in frozen)
    {
        var id = d.GetProperty("id").GetInt16();
        if (!core.DroneTypes.TryGetValue(id, out var live))
            throw new InvalidOperationException($"fact drift: drone type {id} absent");
        Expect("drone pilot", d.GetProperty("pilotType").GetInt32(), (int)live.PilotType);
        Expect("drone hull", d.GetProperty("hullId").GetInt16(), live.HullTypeId);
        Expect("drone etidLaid", d.GetProperty("etidLaid").GetInt16(), live.EtidLaid);
        Expect("drone ttbm", d.GetProperty("ttbmRequired").GetString(), Convert.ToHexString(live.TtbmRequired).ToLowerInvariant());
        Expect("drone mineLayer", d.GetProperty("mineLayer").GetBoolean(),
            live.PilotType == Ship.PilotTypeLayer && core.MineTypes.ContainsKey(live.EtidLaid));
    }
    static void Expect<T>(string what, T expected, T actual)
    {
        if (!Equals(expected, actual))
            throw new InvalidOperationException($"fact drift: {what}: script={expected} production={actual}");
    }
}

static void AssertStationTypes(JsonElement[] frozen, StaticCore core)
{
    foreach (var t in frozen)
    {
        var id = t.GetProperty("id").GetInt16();
        if (!core.StationTypes.TryGetValue(id, out var live))
            throw new InvalidOperationException($"fact drift: station type {id} absent");
        Expect("sttype ttbmReq", t.GetProperty("ttbmRequired").GetString(), Convert.ToHexString(live.TtbmRequired).ToLowerInvariant());
        Expect("sttype ttbmLocal", t.GetProperty("ttbmLocal").GetString(), Convert.ToHexString(live.TtbmLocal).ToLowerInvariant());
        Expect("sttype successor", t.GetProperty("successor").GetInt16(), live.SuccessorStationTypeId);
        Expect("sttype constructionDrone", t.GetProperty("constructionDroneTypeId").GetInt16(), live.ConstructionDroneTypeId);
        Expect("sttype needRockSound", t.GetProperty("constructorNeedRockSound").GetInt16(), live.ConstructorNeedRockSound);
    }
    static void Expect<T>(string what, T expected, T actual)
    {
        if (!Equals(expected, actual))
            throw new InvalidOperationException($"fact drift: {what}: script={expected} production={actual}");
    }
}

static void AssertDevs(JsonElement[] frozen, StaticCore core)
{
    foreach (var d in frozen)
    {
        var id = d.GetProperty("id").GetInt16();
        if (!core.Developments.TryGetValue(id, out var live))
            throw new InvalidOperationException($"fact drift: development {id} absent");
        foreach (var (gEl, k) in d.GetProperty("gas").EnumerateArray().Select((v, k) => (v, k)))
            Expect($"dev {id} gas[{k}]", gEl.GetString(), BitsF(live.Gas[k]));
        Expect($"dev {id} effects", d.GetProperty("effects").GetString(), Convert.ToHexString(live.TtbmEffects).ToLowerInvariant());
        Expect($"dev {id} required", d.GetProperty("required").GetString(), Convert.ToHexString(live.TtbmRequired).ToLowerInvariant());
    }
    static void Expect<T>(string what, T expected, T actual)
    {
        if (!Equals(expected, actual))
            throw new InvalidOperationException($"fact drift: {what}: script={expected} production={actual}");
    }
}

/// <summary>Report-only microbenchmark: many funded buckets advanced through
/// the real production tick plus buy requests through the real
/// ApplyLoadout, both Release builds. The C# figure is a SUPERSET of the Rust
/// production tick (it also walks the map's sectors), so the comparison is
/// honest about scope.</summary>
static string Bench(string art, string scriptPath, int iterations)
{
    using var document = JsonDocument.Parse(File.ReadAllBytes(scriptPath));
    var root = document.RootElement;
    using var server = Boot(art);
    var mission = server.Missions[0];
    mission.Stage = MissionStage.Started;
    typeof(Mission).GetProperty("NextPaydayTime", BindingFlags.NonPublic | BindingFlags.Instance)!
        .SetValue(mission, 1e15);
    var hull = mission.Core.HullTypes.Values.First(h => h.HullId == (short)root.GetProperty("players")[0].GetProperty("hull").GetInt32());
    var sector = mission.Sectors[0];
    var peers = new List<(ConnectionId Conn, Ship Ship, Sector Sector)>();
    var ships = new List<Ship>();
    foreach (var p in root.GetProperty("players").EnumerateArray())
    {
        var ship = new Ship((short)p.GetProperty("shipId").GetInt32(), hull,
            Vector3.Zero, Vector3.Zero, Orientation.Identity) { SideId = (short)p.GetProperty("side").GetInt32() };
        mission.PlaceShip(ship, sector);
        ships.Add(ship);
        peers.Add((new ConnectionId((uint)p.GetProperty("conn").GetInt32()), ship, sector));
    }
    typeof(Srv).GetMethod("TestSeedPeers", BindingFlags.NonPublic | BindingFlags.Instance)!
        .Invoke(server, new object[] { peers });
    AddExtraBuckets(mission, root);
    var wallets = ships.Select(ship => WalletOf(server, ship)).ToList();
    foreach (var (p, i) in root.GetProperty("players").EnumerateArray().Select((v, i) => (v, i)))
        wallets[i].Money = 10_000_000;
    var capturedCount = 0;
    typeof(Srv).GetField("TestPublicationCapture", BindingFlags.NonPublic | BindingFlags.Instance)!
        .SetValue(server, (Action<ConnectionId, byte[], int, bool>)((_, _, _, _) => capturedCount++));
    var buy = typeof(Srv).GetMethod("ApplyLoadout", BindingFlags.NonPublic | BindingFlags.Instance)!;
    var liveOf = WalletLive(server, ships[0]);
    var request = new BuyLoadoutRequest { HullId = hull.HullId, FLaunch = false, Parts = [] };
    double now = 1.0;
    void Run(int n)
    {
        for (int k = 0; k < n; k++)
        {
            now += 0.05;
            mission.Update(now);
            buy.Invoke(server, [new ConnectionId(700), liveOf, request]);
        }
    }
    Run(10000);
    long allocated = GC.GetAllocatedBytesForCurrentThread();
    var sw = System.Diagnostics.Stopwatch.StartNew();
    Run(iterations);
    sw.Stop();
    allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
    return JsonSerializer.Serialize(new
    {
        engine = "csharp",
        iterations,
        nsPerStep = sw.Elapsed.TotalNanoseconds / iterations,
        allocatedBytes = allocated,
    }) + "\n";
}

static object WalletLive(Srv server, Ship ship)
{
    var all = (System.Collections.IEnumerable)typeof(Srv)
        .GetProperty("Ships", BindingFlags.NonPublic | BindingFlags.Instance)!
        .GetValue(server)!;
    foreach (var live in all)
        if (ReferenceEquals(live.GetType().GetProperty("Ship")!.GetValue(live), ship))
            return live;
    throw new InvalidOperationException("not a live peer");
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
                Name = "RS-H49 production", Map = "XXV_simple.igc", Teams = 2,
                CivIds = [1, 3], SideNames = ["Alpha", "Bravo"],
            },
        ],
    };
    var server = new Srv { SpawnInitialMinersAtBoot = false };
    server.Boot(config);
    return server;
}

static Allegiance.Server.PlayerWallet WalletOf(Srv server, Ship ship) =>
    (Allegiance.Server.PlayerWallet)WalletLive(server, ship).GetType().GetProperty("Wallet")!.GetValue(WalletLive(server, ship))!;

/// <summary>The step applier: one canonical row per observation, in the fixed
/// trace format shared with the Rust driver. Outcome tokens label the C#
/// handler's own decision, computed from the public gates BEFORE the call and
/// cross-checked by the state after it (any mismatch would show up as a state
/// or message divergence in the comparator).</summary>
sealed class Engine(Srv server, Mission mission, List<Ship> ships, List<uint> conns,
    List<Allegiance.Server.PlayerWallet> wallets, List<(uint, byte[])> captured,
    HashSet<(short, short)> tracked)
{
    private readonly MethodInfo _bucketDonate = Handler("HandleBucketDonate");
    private readonly MethodInfo _applyLoadout = Handler("ApplyLoadout");
    private readonly MethodInfo _swapPart = Handler("HandleSwapPart");
    private readonly MethodInfo _dropPart = Handler("HandleDropPart");
    private readonly MethodInfo _flush = typeof(Srv).GetMethod("FlushBroadcastSnapshots",
        BindingFlags.NonPublic | BindingFlags.Instance)!;
    private readonly HashSet<short> _knownShips = new(ships.Select(s => s.Id));
    private readonly List<Ship> _knownNpcs = ships.ToList();
    public StringBuilder Buffer { get; } = new();

    private static MethodInfo Handler(string name) =>
        typeof(Srv).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!;

    public void Apply(int k, JsonElement step)
    {
        var mode = step.GetProperty("mode").GetString()!;
        string outcome;
        switch (mode)
        {
            case "start":
                mission.Stage = MissionStage.Started;
                outcome = "started";
                break;
            case "tick":
                mission.Update(Time(step, "now"));
                outcome = "tick";
                break;
            case "bucketdonate":
                outcome = BucketDonate(step);
                break;
            case "buy":
                outcome = Buy(step);
                break;
            case "swap":
                outcome = Swap(step);
                break;
            case "drop":
                outcome = Drop(step);
                break;
            case "walletset":
                wallets[step.GetProperty("player").GetInt32()].Money = step.GetProperty("money").GetInt32();
                outcome = "ok";
                break;
            case "sidemoneyset":
                Side(step.GetProperty("side").GetInt16()).Money = step.GetProperty("money").GetInt64();
                outcome = "ok";
                break;
            case "devtechset":
                Side(step.GetProperty("side").GetInt16()).DevelopmentTechs =
                    TechTreeBitMask.FromBytes(Convert.FromHexString(step.GetProperty("devTechs").GetString()!));
                outcome = "ok";
                break;
            default:
                throw new InvalidOperationException($"unknown mode {mode}");
        }
        Dump(k, mode, outcome);
    }

    private string BucketDonate(JsonElement step)
    {
        var i = step.GetProperty("player").GetInt32();
        var side = Side(ships[i].SideId!.Value);
        var given = step.GetProperty("amount").GetInt32();
        var bucketId = step.GetProperty("bucket").GetInt16();
        string outcome;
        if (mission.Stage != MissionStage.Started) outcome = "stage";
        else if (side.Buckets.All(b => b.Id != bucketId)) outcome = "nobucket";
        else if (given < 0) outcome = "negative";
        else if (wallets[i].Money < given) outcome = "funds";
        else outcome = "ok";
        if (outcome is "ok" or "funds" or "negative")
        {
            var req = new BucketDonate { MoneyGiven = given, IBucket = bucketId };
            _bucketDonate.Invoke(server, [Peer(i), LiveOf(ships[i]), req]);
        }
        return outcome;
    }

    private string Buy(JsonElement step)
    {
        var i = step.GetProperty("player").GetInt32();
        var ship = ships[i];
        var hullId = (short)step.GetProperty("hull").GetInt32();
        var launch = step.TryGetProperty("launch", out var l) && l.GetBoolean();
        var parts = new List<ExpandedPartData>();
        foreach (var p in step.GetProperty("parts").EnumerateArray())
            parts.Add(new ExpandedPartData((short)p.GetProperty("part").GetInt32(),
                (short)p.GetProperty("amount").GetInt32(),
                unchecked((byte)p.GetProperty("mount").GetInt32()),
                (byte)(p.TryGetProperty("fraction", out var f) ? f.GetInt32() : 240)));
        // The outcome label mirrors ApplyLoadout's public gates.
        string outcome;
        if (!mission.Core.HullTypes.ContainsKey(hullId)) outcome = "noack";
        else if (ship.StationId is null || parts.Count > BuyLoadoutRequest.MaxParts
                 || parts.Any(p => p.Amount < 0) || ship.SideId is not >= 0) outcome = "refuse";
        else outcome = "ack";
        var req = new BuyLoadoutRequest { HullId = hullId, FLaunch = launch, Parts = parts };
        _applyLoadout.Invoke(server, [Peer(i), LiveOf(ship), req]);
        return outcome;
    }

    private string Swap(JsonElement step)
    {
        var i = step.GetProperty("player").GetInt32();
        var ship = ships[i];
        var et = (short)step.GetProperty("et").GetInt32();
        var mountOld = unchecked((sbyte)step.GetProperty("mountOld").GetInt32());
        var mountNew = unchecked((sbyte)step.GetProperty("mountNew").GetInt32());
        // The label mirrors HandleSwapPart's gates + TrySwapPartWithCargo's
        // resolution (the handler does the real work).
        string outcome;
        if (mission.Stage != MissionStage.Started) outcome = "stage";
        else outcome = PredictSwap(ship, et, mountOld, mountNew) ? "swapped" : "noop";
        var req = new SwapPart { EtOld = (EquipmentType)et, MountOld = mountOld, MountNew = mountNew };
        _swapPart.Invoke(server, [Peer(i), LiveOf(ship), req]);
        return outcome;
    }

    private static bool PredictSwap(Ship ship, short et, sbyte mountOld, sbyte mountNew)
    {
        if (mountOld < -Ship.CargoCapacity || mountNew < -Ship.CargoCapacity) return false;
        if (et < -1 || et > 7 || mountOld >= 8 || mountNew >= 8) return false;
        if ((mountOld > 0 || mountNew > 0) && et != (short)EquipmentType.Weapon) return false;
        if ((mountOld >= 0 || mountNew >= 0) && et < 0) return false;
        return true;
    }

    private string Drop(JsonElement step)
    {
        var i = step.GetProperty("player").GetInt32();
        var ship = ships[i];
        var et = (short)step.GetProperty("et").GetInt32();
        var mount = unchecked((sbyte)step.GetProperty("mount").GetInt32());
        string outcome;
        if (mission.Stage != MissionStage.Started) outcome = "stage";
        else if (et < -1 || et > 7 || mount < -Ship.CargoCapacity || mount >= 8
                 || mount > 0 && et != (short)EquipmentType.Weapon
                 || mount >= 0 && et < 0) outcome = "badreq";
        else outcome = HasPartAt(ship, et, mount) ? "dropped" : "noop";
        var req = new DropPart { Et = (EquipmentType)et, Mount = unchecked((byte)mount) };
        _dropPart.Invoke(server, [Peer(i), LiveOf(ship), req]);
        return outcome;
    }

    private static bool HasPartAt(Ship ship, short et, sbyte mount)
    {
        if (mount < 0)
        {
            var cargo = ship.CargoHold[-mount - 1];
            return cargo is not null && (et < 0 || (short)cargo.EquipmentType == et);
        }
        return ship.Parts.Any(p => (short)p.EquipmentType == et && p.MountId == mount);
    }

    private ConnectionId Peer(int i) => new(conns[i]);

    private object LiveOf(Ship ship)
    {
        var all = (System.Collections.IEnumerable)typeof(Srv)
            .GetProperty("Ships", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(server)!;
        foreach (var live in all)
            if (ReferenceEquals(live.GetType().GetProperty("Ship")!.GetValue(live), ship))
                return live;
        throw new InvalidOperationException("not a live peer");
    }

    private Side Side(short id) => mission.Sides.First(s => s.Id == id);

    private double Time(JsonElement step, string key) =>
        BitConverter.UInt64BitsToDouble(ulong.Parse(step.GetProperty(key).GetString()!, NumberStyles.HexNumber));

    // ── canonical dump ─────────────────────────────────────────────────────

    private void Dump(int k, string mode, string outcome)
    {
        var sb = Buffer;
        sb.Append($"step|{k}|cmd|{mode}|{outcome}\n");
        _flush.Invoke(server, []);
        foreach (var (conn, packet) in captured)
        {
            // Filter to the production message set: the real Mission tick also
            // runs the payday/treasure/ship subsystems, whose traffic is
            // outside RS-H49's scope (documented in the report).
            bool production = true;
            foreach (var message in FedPacket.Unpack(packet))
            {
                ushort fmid = (ushort)(message[2] | message[3] << 8);
                if (!ProductionFmids.Contains(fmid)) { production = false; break; }
                // The completion-flow team pleas carry the "New " prefix
                // (FedSrv.CPP:11369-11370,11530-11548). The idle drone chatter
                // of shipIGC.cpp:2308-2350 (no prefix, RNG-backed backoff) is
                // flight-AI territory outside this slice; both drivers filter
                // it out of the comparison set identically.
                if (fmid == ChatMessage.Fmid && !ChatHasNewPrefix(message)) production = false;
            }
            if (production)
                sb.Append($"step|{k}|msg|{conn}|{Convert.ToHexString(packet).ToLowerInvariant()}\n");
        }
        captured.Clear();
        for (var i = 0; i < ships.Count; i++)
            sb.Append($"step|{k}|wallet|{i}|{wallets[i].Money}\n");
        foreach (var s in mission.Sides)
            sb.Append($"step|{k}|side|{s.Id}|{s.Money}\n");
        foreach (var s in mission.Sides)
            sb.Append($"step|{k}|ga|{s.Id}|{string.Join("|", s.GlobalAttributes.ToArray().Select(Bits))}\n");
        foreach (var s in mission.Sides)
            sb.Append($"step|{k}|devtechs|{s.Id}|{Convert.ToHexString(s.DevelopmentTechs.ToBytes()).ToLowerInvariant()}\n");
        foreach (var s in mission.Sides)
            foreach (var b in s.Buckets)
                if (tracked.Contains((s.Id, b.Id)))
                    sb.Append($"step|{k}|bucket|{s.Id}|{b.Id}|{b.InvestedMoney}|{b.InvestedMilliseconds}|{(b.Completed ? 1 : 0)}|{b.PercentComplete}\n");
        // The full per-side bucket state enters the comparison as one SHA-256
        // aggregate per side (the same canonical rows the tracked lines carry,
        // in catalog order) — a live-tape-sized trace stays inside the evidence
        // cap while every bucket of every side is still compared every tick; a
        // divergence is bisected locally with the untracked full dump.
        foreach (var s in mission.Sides)
        {
            var agg = new StringBuilder();
            foreach (var b in s.Buckets)
                agg.Append($"{b.Id}|{b.InvestedMoney}|{b.InvestedMilliseconds}|{(b.Completed ? 1 : 0)}|{b.PercentComplete}\n");
            sb.Append($"step|{k}|bucketagg|{s.Id}|{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(agg.ToString()))).ToLowerInvariant()}\n");
        }
        // The player ships' loadouts (the swap/drop/buy state).
        for (var i = 0; i < ships.Count; i++)
        {
            var ship = ships[i];
            var parts = ship.ExportInventoryForAck();
            sb.Append($"step|{k}|ship|{i}|{ship.HullType.HullId}|{ship.RefundableHullValue}|");
            sb.AppendLine(string.Join(",", parts.Select(p =>
                $"{p.PartId}:{p.Amount}:{unchecked((sbyte)p.MountId)}:{p.FractionMounted}")));
        }
        // The spawned production NPCs (append-only registry diff).
        foreach (var sector in mission.Sectors)
            foreach (var model in sector.Models)
                if (model is Ship s && s.IsNpc && _knownShips.Add(s.Id))
                {
                    _knownNpcs.Add(s);
                    sb.Append($"step|{k}|spawn|{s.Id}|{s.SideId}|{s.DroneTypeId}|{s.HullType.HullId}|{s.PilotType}|");
                    sb.AppendLine($"{s.BuilderStationType?.StationTypeId ?? (short)-1}|{(s.WaitsForBuildOrder ? 1 : 0)}");
                }
        // The owned stations (the P845 successor-upgrade state).
        foreach (var sector in mission.Sectors)
            foreach (var st in sector.StationRuntimes)
                sb.Append($"step|{k}|stationown|{st.SideId}|{st.StationId}|{st.Data.StationTypeId}\n");
        sb.Append($"step|{k}|draws|0\n");
    }

    private static readonly HashSet<ushort> ProductionFmids =
    [
        BuyLoadoutAck.Fmid, DevCompleted.Fmid, ChatMessage.Fmid, DropPart.Fmid, SwapPart.Fmid,
        MoneyChange.Fmid, BucketStatus.Fmid, SideTechChange.Fmid, SideAttributeChange.Fmid,
        ResearchProduction.Fmid,
    ];

    private static bool ChatHasNewPrefix(byte[] message)
    {
        // CB_ZTS blob: ib at offset 4, cb at 6 (ChatMessage.cs:88-100).
        int ib = message[4] | message[5] << 8;
        int cb = message[6] | message[7] << 8;
        if (cb == 0 || ib + 4 > message.Length) return false;
        return message[ib] == (byte)'N' && message[ib + 1] == (byte)'e'
            && message[ib + 2] == (byte)'w' && message[ib + 3] == (byte)' ';
    }

    private static string Bits(float f) => BitConverter.SingleToUInt32Bits(f).ToString("x8");
}

// The zero vectors without pulling in the whole Sim namespace ambiguity.
static class CoreModel
{
    public static readonly Vector3 Zero = new(0, 0, 0);
}