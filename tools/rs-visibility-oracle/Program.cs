// RS-H50: independent C# driver invoking the UNMODIFIED production Core sweep
// (Sector.ResolveCrossSideVisibility via reflection), the production models
// (Ship/Station/Probe/Mine/Treasure/ResolvedWarp/Asteroid + their
// SideVisibilityState), the production VisibilityMath through that sweep, and
// the unchanged Server DiscoveryLatch source compiled in (never edited). No C#
// rule is re-implemented here: the only mirrored lines are the cadence byte of
// Sector.Update (P324) and the cross-side discovery sweep's per-(recipient,
// kind, id) latch feed, both one-liners cited in the report.
using System.Buffers.Binary;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

if (args.Length < 1) throw new ArgumentException("usage: rs-visibility-oracle SCRIPT | catalog CORE TABLE");

// ── Catalog mode (private corpus): every hull/station class through the port's
//    VisibilityMath. The class parameters travel to the Rust arm through `table`
//    (scratch only — private game data never enters the repo). ────────────────
if (args.Length == 3 && args[0] == "catalog")
{
    var file = IgcReader.ParseFile(args[1]);
    var catalogCore = StaticCore.Load(file);
    var rows = new List<object>();
    var catalogOut = new StringBuilder();
    const float targetRadius = 5.0f, targetSignature = 1.0f, targetDistance = 1000.0f;
    var target = new VisibilityMath.SightBody(new Vector3(targetDistance, 0f, 0f), targetRadius);
    void Row(string kind, short id, float radius, float range, float signature)
    {
        var scanner = new VisibilityMath.SightBody(Vector3.Zero, radius);
        float det = VisibilityMath.DetectionRadius(radius, range, targetRadius, targetSignature);
        bool inRange = VisibilityMath.InDetectRange(scanner, range, target, targetSignature);
        rows.Add(new { kind, id, radius = BitConverter.SingleToUInt32Bits(radius), range = BitConverter.SingleToUInt32Bits(range), signature = BitConverter.SingleToUInt32Bits(signature) });
        catalogOut.Append($"cls|{(kind == "hull" ? 0 : 1)}|{id}|{BitConverter.SingleToUInt32Bits(radius):x8}|{BitConverter.SingleToUInt32Bits(range):x8}|{BitConverter.SingleToUInt32Bits(signature):x8}|{BitConverter.SingleToUInt32Bits(det):x8}|{(inRange ? 1 : 0)}\n");
    }
    foreach (var kv in catalogCore.HullTypes.OrderBy(h => h.Key))
        Row("hull", kv.Key, 0.5f * kv.Value.Length, kv.Value.ScannerRange, kv.Value.Signature);
    foreach (var kv in catalogCore.StationTypes.OrderBy(s => s.Key))
        Row("station", kv.Key, kv.Value.Radius, kv.Value.ScannerRange, kv.Value.Signature);
    File.WriteAllText(args[2], JsonSerializer.Serialize(rows));
    Console.Write(catalogOut.ToString());
    return;
}

using var document = JsonDocument.Parse(File.ReadAllBytes(args[0]));
var root = document.RootElement;

// ── Synthetic static core: constants + one civ per side (the per-side GA block
//    the visibility sweep reads: c_gaScanRange = 11, c_gaSignature = 12). ─────
var elements = new List<byte>();
var records = new List<IgcRecord>();
void AddRecord(IgcObjectType type, byte[] payload)
{
    records.Add(new IgcRecord(type, payload.Length, elements.Count));
    elements.AddRange(payload);
}
AddRecord(IgcObjectType.Constants, new byte[1760]);
var sideSpecs = new List<SideSpec>();
foreach (var sideEl in root.GetProperty("sides").EnumerateArray())
{
    short sideId = (short)sideEl.GetProperty("id").GetInt32();
    var civ = new byte[268];
    for (int k = 0; k < 25; k++) BinaryPrimitives.WriteSingleLittleEndian(civ.AsSpan(160 + 4 * k), 1.0f);
    BinaryPrimitives.WriteSingleLittleEndian(civ.AsSpan(160 + 4 * GlobalAttributeSet.ScanRange), BitsF(sideEl.GetProperty("scanRange").GetUInt32()));
    BinaryPrimitives.WriteSingleLittleEndian(civ.AsSpan(160 + 4 * GlobalAttributeSet.Signature), BitsF(sideEl.GetProperty("signature").GetUInt32()));
    BinaryPrimitives.WriteInt16LittleEndian(civ.AsSpan(262), sideId);
    AddRecord(IgcObjectType.Civilization, civ);
    sideSpecs.Add(new SideSpec(sideId, $"Team{sideId}", sideId));
}
var core = StaticCore.Load(new IgcFile
{
    Wrapper = IgcWrapper.VersionAndDataSize,
    Version = 1,
    Body = elements.ToArray(),
    BodyLength = elements.Count,
    BytesConsumed = elements.Count,
    Records = [.. records],
});
var clusters = root.GetProperty("sectors").EnumerateArray().Select(s =>
{
    var b = new byte[DataClusterIGC.Size];
    BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(28), (short)s.GetProperty("id").GetInt32());
    return DataClusterIGC.Decode(b);
}).ToArray();
var site = new NullIgcSite();
var mission = Mission.Assemble(core, MissionMap.FromLists(clusters, [], [], []), sideSpecs, site, initialTime: 1000.0);

// ── Reflection seams (internal members only — never logic). ────────────────
MethodInfo Resolve = typeof(Sector).GetMethod("ResolveCrossSideVisibility", BindingFlags.Instance | BindingFlags.NonPublic)!;
MethodInfo WarpRevision = typeof(Mission).GetMethod("WarpDiscoveryRevision", BindingFlags.Instance | BindingFlags.NonPublic)!;
FieldInfo ModelsField = typeof(Sector).GetField("_models", BindingFlags.Instance | BindingFlags.NonPublic)!;
FieldInfo StationsField = typeof(Sector).GetField("_stationRuntimes", BindingFlags.Instance | BindingFlags.NonPublic)!;
FieldInfo WarpsField = typeof(Sector).GetField("_warps", BindingFlags.Instance | BindingFlags.NonPublic)!;
FieldInfo MineableField = typeof(Sector).GetField("_mineable", BindingFlags.Instance | BindingFlags.NonPublic)!;
FieldInfo CloakingField = typeof(Ship).GetField("<Cloaking>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!;

// ── Objects (creation order defines the dump order in both arms). ──────────
var objects = new List<Obj>();
var ships = new List<Obj>();
var stations = new List<Obj>();
var probes = new List<Obj>();
var mines = new List<Obj>();
var treasures = new List<Obj>();
var warps = new List<Obj>();
var rocks = new List<Obj>();

Sector SectorAt(int index) => mission.Sectors[index];

Ship NewShip(Obj slot, Vector3 position)
{
    var hull = DataHullTypeIGC.Decode(Convert.FromHexString(slot.HullHex!));
    var ship = new Ship(slot.Id, hull, position, Vector3.Zero, Orientation.Identity);
    ship.Mission = mission;
    mission.PlaceShip(ship, SectorAt(slot.Sector));
    ship.SideId = slot.Side;
    return ship;
}

foreach (var el in root.GetProperty("ships").EnumerateArray())
{
    var obj = new Obj
    {
        Kind = "ship",
        Id = (short)el.GetProperty("id").GetInt32(),
        Sector = el.GetProperty("sector").GetInt32(),
        Side = (short)el.GetProperty("side").GetInt32(),
        HullHex = el.GetProperty("hull").GetString()!,
        Position = Pose(el.GetProperty("pose")),
        Cloak = BitsF(el.GetProperty("cloak").GetUInt32()),
    };
    obj.S = NewShip(obj, obj.Position);
    SetCloak(obj.S, obj.Cloak);
    objects.Add(obj);
    ships.Add(obj);
}
foreach (var el in root.GetProperty("stations").EnumerateArray())
{
    var b = new byte[DataStationIGC.Size];
    var data = DataStationIGC.Decode(b) with
    {
        StationId = (short)el.GetProperty("id").GetInt32(),
        ClusterId = (short)el.GetProperty("sector").GetInt32(),
        SideId = (short)el.GetProperty("side").GetInt32(),
        Position = Vec(Pose(el.GetProperty("position"))),
    };
    var typeBytes = new byte[DataStationTypeIGC.Size];
    BinaryPrimitives.WriteSingleLittleEndian(typeBytes.AsSpan(364), BitsF(el.GetProperty("signature").GetUInt32()));
    BinaryPrimitives.WriteSingleLittleEndian(typeBytes.AsSpan(384), BitsF(el.GetProperty("scannerRange").GetUInt32()));
    BinaryPrimitives.WriteSingleLittleEndian(typeBytes.AsSpan(392), BitsF(el.GetProperty("radius").GetUInt32()));
    var station = new Station(data, DataStationTypeIGC.Decode(typeBytes));
    mission.PlaceStation(station, SectorAt(el.GetProperty("sector").GetInt32()));
    var obj = new Obj { Kind = "station", Id = station.StationId, Sector = el.GetProperty("sector").GetInt32(), Side = station.SideId, St = station };
    objects.Add(obj);
    stations.Add(obj);
}
foreach (var el in root.GetProperty("probes").EnumerateArray())
{
    int sector = el.GetProperty("sector").GetInt32();
    var typeBytes = new byte[DataProbeTypeIGC.Size];
    BinaryPrimitives.WriteSingleLittleEndian(typeBytes.AsSpan(16), BitsF(el.GetProperty("radius").GetUInt32()));
    BinaryPrimitives.WriteSingleLittleEndian(typeBytes.AsSpan(56), 10_000.0f);
    BinaryPrimitives.WriteSingleLittleEndian(typeBytes.AsSpan(60), BitsF(el.GetProperty("signature").GetUInt32()));
    BinaryPrimitives.WriteSingleLittleEndian(typeBytes.AsSpan(464), BitsF(el.GetProperty("scannerRange").GetUInt32()));
    var probe = new Probe((short)el.GetProperty("id").GetInt32(), SectorAt(sector),
        DataProbeTypeIGC.Decode(typeBytes), Pose(el.GetProperty("position")), 1000.0,
        (short)el.GetProperty("side").GetInt32());
    SectorAt(sector).Add(probe);
    var obj = new Obj { Kind = "probe", Id = probe.Id, Sector = sector, Side = probe.SideId, P = probe };
    objects.Add(obj);
    probes.Add(obj);
}
foreach (var el in root.GetProperty("mines").EnumerateArray())
{
    int sector = el.GetProperty("sector").GetInt32();
    var typeBytes = new byte[DataMineTypeIGC.Size];
    BinaryPrimitives.WriteSingleLittleEndian(typeBytes.AsSpan(56), 10_000.0f);
    BinaryPrimitives.WriteSingleLittleEndian(typeBytes.AsSpan(60), BitsF(el.GetProperty("signature").GetUInt32()));
    BinaryPrimitives.WriteSingleLittleEndian(typeBytes.AsSpan(464), BitsF(el.GetProperty("radius").GetUInt32()));
    var launcher = ships.First(s => s.Id == (short)el.GetProperty("launcher").GetInt32()).S!;
    var mine = new Mine((short)el.GetProperty("id").GetInt32(), SectorAt(sector),
        DataMineTypeIGC.Decode(typeBytes), Pose(el.GetProperty("position")), 1000.0, launcher);
    SectorAt(sector).Add(mine);
    var obj = new Obj { Kind = "mine", Id = mine.Id, Sector = sector, Side = mine.SideId, M = mine };
    objects.Add(obj);
    mines.Add(obj);
}
foreach (var el in root.GetProperty("treasures").EnumerateArray())
{
    int sector = el.GetProperty("sector").GetInt32();
    var pose = Pose(el.GetProperty("position"));
    var data = new DataTreasureIGC([pose.X, pose.Y, pose.Z], [0f, 0f, 0f], 100_000f, 0,
        (short)el.GetProperty("id").GetInt32(), 500, (short)sector, -1, TreasureCode.Cash, true);
    var treasure = new Treasure(data.ObjectId, SectorAt(sector), data, 1000.0, mission);
    SectorAt(sector).Add(treasure);
    var obj = new Obj { Kind = "treasure", Id = treasure.Id, Sector = sector, T = treasure };
    objects.Add(obj);
    treasures.Add(obj);
}
foreach (var el in root.GetProperty("warps").EnumerateArray())
{
    int sector = el.GetProperty("sector").GetInt32();
    var pose = Pose(el.GetProperty("position"));
    var data = DataWarpIGC.Decode(new byte[DataWarpIGC.Size]) with
    {
        WarpId = (short)el.GetProperty("id").GetInt32(),
        DestinationId = (short)el.GetProperty("destination").GetInt32(),
        Radius = (short)el.GetProperty("radius").GetInt32(),
        Position = [pose.X, pose.Y, pose.Z],
        Signature = BitsF(el.GetProperty("signature").GetUInt32()),
        ClusterId = (short)sector,
    };
    var warp = new ResolvedWarp(data, SectorAt(sector));
    mission.AddWarp(warp);
    ((System.Collections.IList)WarpsField.GetValue(SectorAt(sector))!).Add(warp);
    var obj = new Obj { Kind = "warp", Id = warp.Warp.WarpId, Sector = sector, W = warp };
    objects.Add(obj);
    warps.Add(obj);
}
foreach (var el in root.GetProperty("asteroids").EnumerateArray())
{
    int sector = el.GetProperty("sector").GetInt32();
    var pose = Pose(el.GetProperty("position"));
    var rock = new Asteroid(DataAsteroidIGC.Decode(new byte[DataAsteroidIGC.Size]) with
    {
        AsteroidId = (short)el.GetProperty("id").GetInt32(),
        ClusterId = (short)sector,
        Position = [pose.X, pose.Y, pose.Z],
        Radius = (short)BitsF(el.GetProperty("radius").GetUInt32()),
        Signature = BitsF(el.GetProperty("signature").GetUInt32()),
    })
    ;
    mission.PlaceAsteroid(rock, SectorAt(sector));
    var obj = new Obj { Kind = "asteroid", Id = rock.Data.AsteroidId, Sector = sector, R = rock };
    objects.Add(obj);
    rocks.Add(obj);
}

var latch = new Allegiance.Server.DiscoveryLatch();
var output = new StringBuilder();
int pass = 0;

// ── Bench mode (item 5): the unthrottled visibility pass. ──────────────────
if (args.Length == 3 && args[1] == "bench")
{
    int iterations = int.Parse(args[2]);
    void Run(int n)
    {
        for (int k = 0; k < n; k++)
            foreach (var sector in mission.Sectors) Resolve.Invoke(sector, null);
    }
    Run(64);
    long allocated = GC.GetAllocatedBytesForCurrentThread();
    var sw = System.Diagnostics.Stopwatch.StartNew();
    Run(iterations);
    sw.Stop();
    allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        iterations,
        nsPerPass = sw.Elapsed.TotalNanoseconds / iterations,
        allocatedBytes = allocated,
    }));
    return;
}

void Dump(int step)
{
    foreach (var o in objects)
    {
        if (!o.Alive) continue;
        output.Append($"obj|{step}|{objects.IndexOf(o)}|{o.Kind}|{o.Id}|{o.Side?.ToString() ?? "-"}|{(V(o).SideVisibility.Predictable ? 1 : 0)}\n");
        foreach (var side in mission.Sides)
        {
            var sv = V(o).SideVisibility;
            bool seen = sv.SeenBySide(side.Id);
            var spotter = sv.LastSpotterFor(side.Id);
            output.Append($"vis|{step}|{objects.IndexOf(o)}|{side.Id}|{(seen ? 1 : 0)}|{(sv.GetCurrentEye(side.Id) ? 1 : 0)}|{spotter.ObjectType}|{spotter.ObjectId}\n");
            if (seen)
            {
                bool fresh = latch.Add((new Allegiance.Core.Transport.ConnectionId((uint)side.Id), KindCode(o.Kind), o.Id));
                output.Append($"disc|{step}|{side.Id}|{KindCode(o.Kind)}|{o.Id}|{(fresh ? 1 : 0)}|{latch.Count}\n");
            }
        }
    }
    foreach (var side in mission.Sides)
        output.Append($"warpdisc|{step}|{side.Id}|{WarpRevision.Invoke(mission, [side.Id])}\n");
}

var steps = root.GetProperty("steps").EnumerateArray().ToArray();
for (int step = 0; step < steps.Length; step++)
{
    var c = steps[step];
    string mode = c.GetProperty("mode").GetString()!;
    string outcome = "ok";
    switch (mode)
    {
        case "sweep":
            bool due = pass % 10 == 0;
            pass++;
            if (due)
                foreach (var sector in mission.Sectors) Resolve.Invoke(sector, null);
            outcome = due ? "ran" : "skipped";
            break;
        case "passes":
            for (int k = 0; k < c.GetProperty("n").GetInt32(); k++)
            {
                bool d = pass % 10 == 0;
                pass++;
                if (d) foreach (var sector in mission.Sectors) Resolve.Invoke(sector, null);
            }
            outcome = "passed";
            break;
        case "allied":
            mission.AllowAlliedViz = c.GetProperty("on").GetBoolean();
            outcome = mission.AllowAlliedViz ? "on" : "off";
            break;
        case "friendly":
        {
            short a = (short)c.GetProperty("a").GetInt32(), b = (short)c.GetProperty("b").GetInt32();
            if (c.GetProperty("on").GetBoolean()) mission.AlliedSidePairs.Add((a, b));
            else mission.AlliedSidePairs.Remove((a, b));
            outcome = "ok";
            break;
        }
        case "move":
        {
            var o = Pick(c.GetProperty("object").GetString()!, c.GetProperty("index").GetInt32());
            var p = Pose(c.GetProperty("position"));
            SetPosition(o, p);
            outcome = "moved";
            break;
        }
        case "cloak":
        {
            var o = ships[c.GetProperty("index").GetInt32()];
            o.Cloak = BitsF(c.GetProperty("value").GetUInt32());
            SetCloak(o.S!, o.Cloak);
            outcome = "cloaked";
            break;
        }
        case "leave":
        {
            var o = ships[c.GetProperty("index").GetInt32()];
            SectorAt(o.Sector).Remove(o.S!);
            o.InSector = false;
            outcome = "left";
            break;
        }
        case "enter":
        {
            var o = ships[c.GetProperty("index").GetInt32()];
            SectorAt(o.Sector).Add(o.S!);
            o.InSector = true;
            outcome = "entered";
            break;
        }
        case "dock":
        {
            var o = ships[c.GetProperty("index").GetInt32()];
            o.S!.StationId = 1;
            outcome = "docked";
            break;
        }
        case "undock":
        {
            var o = ships[c.GetProperty("index").GetInt32()];
            o.S!.StationId = null;
            outcome = "undocked";
            break;
        }
        case "respawn":
        {
            var o = ships[c.GetProperty("index").GetInt32()];
            var old = o.S!;
            if (o.InSector) SectorAt(o.Sector).Remove(old);
            var replacement = NewShip(o, old.Position);
            o.S = replacement;
            SetCloak(replacement, o.Cloak);
            o.Alive = true;
            o.InSector = true;
            outcome = "respawned";
            break;
        }
        default:
            throw new ArgumentException(mode);
    }
    output.Append($"step|{step}|{mode}|{outcome}\n");
    Dump(step);
}
Console.Write(output.ToString());

// ── Helpers ────────────────────────────────────────────────────────────────
Obj Pick(string kind, int index) => kind switch
{
    "ship" => ships[index],
    "station" => stations[index],
    "probe" => probes[index],
    "mine" => mines[index],
    "treasure" => treasures[index],
    "warp" => warps[index],
    "asteroid" => rocks[index],
    _ => throw new ArgumentException(kind),
};
static ISideVisible V(Obj o) => (ISideVisible)(o.S as object ?? o.St as object ?? o.P as object
    ?? o.M as object ?? o.T as object ?? o.W as object ?? o.R as object)!;
static byte KindCode(string kind) => kind switch
{
    "ship" => 0,
    "station" => 1,
    "mine" => 3,
    "probe" => 4,
    "asteroid" => 5,
    "warp" => 7,
    "treasure" => 8,
    _ => throw new ArgumentException(kind),
};
void SetCloak(Ship ship, float cloak) => CloakingField.SetValue(ship, cloak);
static void SetPosition(Obj o, Vector3 p)
{
    o.Position = p;
    if (o.S is { } s) { s.Position = p; return; }
    throw new ArgumentException("only ships move in this tape");
}
static Vector3 Pose(JsonElement el)
{
    var values = el.EnumerateArray().Select(x => BitConverter.UInt32BitsToSingle(x.GetUInt32())).ToArray();
    return new Vector3(values[0], values[1], values[2]);
}
static float[] Vec(Vector3 p) => [p.X, p.Y, p.Z];
static float BitsF(uint bits) => BitConverter.UInt32BitsToSingle(bits);

sealed class Obj
{
    public string Kind = "";
    public short Id;
    public int Sector;
    public short? Side;
    public bool Alive = true;
    public bool InSector = true;
    public Vector3 Position;
    public float Cloak = 1.0f;
    public string? HullHex;
    public Ship? S;
    public Station? St;
    public Probe? P;
    public Mine? M;
    public Treasure? T;
    public ResolvedWarp? W;
    public Asteroid? R;
}
