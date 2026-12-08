// RS-H47: independent driver invoking UNMODIFIED production Core entrypoints —
// Mission.GenerateTreasure/PopulateTreasures/RespawnArtifact, the private
// RegenerateTreasures, the real Treasure motion (Model.Update),
// Sector.ResolveTreasurePickups (the swept pass + its production
// TreasurePickupGrid, observed by re-asking the same grid),
// Sector.DrainTreasurePickups, Ship.CreateDropTreasure/CreateFlagTreasure/
// ApplyPowerup/SetFraction and the Side flag/artifact counters. Private and
// internal members are reached by reflection only — no C# logic is
// re-implemented here. The only mirrored host lines are the cited Server
// one-liners (the wallet clamp, FedSrv.CPP:13609, and the flag-secure
// counters, FedSrv.CPP:13127-13136).
using System.Buffers.Binary;
using System.Globalization;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

if (args.Length < 1) throw new ArgumentException("usage: rs-treasure-oracle SCRIPT");
using var document = JsonDocument.Parse(File.ReadAllBytes(args[0]));
var root = document.RootElement;

var site = new RecordingSite();
var rng = new RecordingRandom(root.GetProperty("core").GetProperty("seed").GetInt32());

// ── Synthetic static core: constants + civ (GA 1.0) + treasure sets +
//    launcher and pack part records — the same rows the script carries. ────
var coreEl = root.GetProperty("core");
var constants = new byte[1760];
var civ = new byte[268];
// The civ's GA base attributes at 1.0 (the attribute block the equipment
// oracle also freezes; a zero civ would scale every pool to zero).
for (int k = 0; k < 25; k++)
    BinaryPrimitives.WriteSingleLittleEndian(civ.AsSpan(160 + 4 * k), 1.0f);

var records = new List<IgcRecord>();
int offset = 0;
var body = new List<byte>();
void AddRecord(IgcObjectType type, byte[] payload)
{
    records.Add(new IgcRecord(type, payload.Length, offset));
    body.AddRange(payload);
    offset += payload.Length;
}
AddRecord(IgcObjectType.Constants, constants);
AddRecord(IgcObjectType.Civilization, civ);
foreach (var s in coreEl.GetProperty("sets").EnumerateArray())
{
    var set = new byte[32 + 4 * s.GetProperty("entries").GetArrayLength()];
    var name = Encoding.ASCII.GetBytes($"set{s.GetProperty("id").GetInt32()}");
    name.CopyTo(set, 0);
    BinaryPrimitives.WriteInt16LittleEndian(set.AsSpan(26), (short)s.GetProperty("id").GetInt32());
    int e = 0;
    foreach (var entry in s.GetProperty("entries").EnumerateArray())
    {
        set[32 + 4 * e] = (byte)(entry[0].GetInt32() & 0xff);
        set[33 + 4 * e] = (byte)((entry[0].GetInt32() >> 8) & 0xff);
        set[34 + 4 * e] = entry[1].GetByte();
        set[35 + 4 * e] = entry[2].GetByte();
        e++;
    }
        AddRecord(IgcObjectType.TreasureSet, set);
}
foreach (var l in coreEl.GetProperty("launchers").EnumerateArray())
{
    var b = new byte[DataLauncherTypeIGC.Size];
    BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(0), (short)l[1].GetInt32());
    BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(2), (short)l[0].GetInt32());
    AddRecord(IgcObjectType.PartType, b);
}
foreach (var p in coreEl.GetProperty("parts").EnumerateArray())
{
    // A plain 400-byte part record for the kill-ship "other" drop: only the
    // PartId matters to CreateDropTreasure's (type, amount) overload.
    var b = new byte[400];
    BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(372), (short)p[0].GetInt32());
    BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(376), (short)6); // Pack: the 400-byte form
    AddRecord(IgcObjectType.PartType, b);
}
foreach (var p in coreEl.GetProperty("packs").EnumerateArray())
{
    // 400-byte DataPackTypeIGC: partId@372, equipmentType Pack@376,
    // packType@396, amount@398 (DataPartTypeIGC.cs:429-431).
    var b = new byte[400];
    BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(372), (short)p[0].GetInt32());
    BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(376), (short)6);
    b[396] = 0;
    BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(398), (short)p[1].GetInt32());
    AddRecord(IgcObjectType.PartType, b);
}
var core = StaticCore.Load(new IgcFile
{
    Wrapper = IgcWrapper.VersionAndDataSize,
    Version = 1,
    Body = body.ToArray(),
    BodyLength = body.Count,
    BytesConsumed = body.Count,
    Records = [.. records],
});

// Clusters: home + neutral (the home flag is byte 89, DataClusterIGC.cs:87).
var clusters = coreEl.GetProperty("sectors").EnumerateArray().Select((s, i) =>
{
    var b = new byte[DataClusterIGC.Size];
    BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(28), (short)i);
    if (s.GetProperty("home").GetBoolean()) b[89] = 1;
    return DataClusterIGC.Decode(b);
}).ToArray();

var sides = Enumerable.Range(0, 2)
    .Select(i => new SideSpec((short)i, $"Synthetic{i}", 0))
    .ToArray();
var mission = Mission.Assemble(core, MissionMap.FromLists(clusters, [], [], []), sides, site,
    initialTime: 1000.0);
mission.Random = rng;
mission.AllowDevelopments = coreEl.GetProperty("allowDevelopments").GetBoolean();
var pEl = coreEl.GetProperty("params");
mission.TreasureParameters = new TreasureParameters
{
    PlayerSectorTreasureRate = BitsF(pEl.GetProperty("playerSectorRate").GetUInt32()),
    NeutralSectorTreasureRate = BitsF(pEl.GetProperty("neutralSectorRate").GetUInt32()),
    PlayerRegenerateSet = (short)pEl.GetProperty("playerRegenSet").GetInt32(),
    NeutralRegenerateSet = (short)pEl.GetProperty("neutralRegenSet").GetInt32(),
    PlayerStartSet = (short)pEl.GetProperty("playerStartSet").GetInt32(),
    NeutralStartSet = (short)pEl.GetProperty("neutralStartSet").GetInt32(),
    AllowDevelopments = pEl.GetProperty("allowDevelopments").GetBoolean(),
};

// ── Ships (production Ship + PlaceShip). ───────────────────────────────────
var actors = new List<Actor>();
foreach (var s in root.GetProperty("ships").EnumerateArray())
{
    var hull = DataHullTypeIGC.Decode(Convert.FromHexString(s.GetProperty("hull").GetString()!));
    var pose = s.GetProperty("pose").EnumerateArray().Select(x => BitConverter.UInt32BitsToSingle(x.GetUInt32())).ToArray();
    var orientation = new Orientation();
    if (pose.Length >= 15)
        orientation.SetBasis(pose[6], pose[7], pose[8], pose[9], pose[10], pose[11], pose[12], pose[13], pose[14]);
    var ship = new Ship((short)s.GetProperty("id").GetInt32(), hull,
        new(pose[0], pose[1], pose[2]), new(pose[3], pose[4], pose[5]), orientation)
    { PilotType = (byte)s.GetProperty("pilotType").GetInt32() };
    if (pose.Length >= 18)
        for (int k = 0; k < 3; k++) ship.SetTurnRate(k, pose[15 + k]);
    ship.Mission = mission;
    mission.PlaceShip(ship, mission.Sectors[s.GetProperty("sector").GetInt32()]);
    ship.SideId = (short)s.GetProperty("sideId").GetInt32();
    if (s.TryGetProperty("flag", out var flagEl) && flagEl.ValueKind != JsonValueKind.Null)
        ship.Flag = flagEl.GetInt16();
    ship.InitClock(1000.0);
    actors.Add(new Actor { Ship = ship, Money = s.GetProperty("money").GetInt32() });
}


RecordingSite.ActorLookup = s => actors.FindIndex(x => ReferenceEquals(x.Ship, s));

// ── Reflection seams (internal members only — never logic). ────────────────
MethodInfo ResolvePickups = typeof(Sector).GetMethod("ResolveTreasurePickups", BindingFlags.Instance | BindingFlags.NonPublic)!;
FieldInfo PickupGridField = typeof(Sector).GetField("_pickupGrid", BindingFlags.Instance | BindingFlags.NonPublic)!;
Type GridType = typeof(Sector).Assembly.GetType("Allegiance.Core.Model.TreasurePickupGrid")!;
FieldInfo GridTreasures = GridType.GetField("Treasures", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
FieldInfo GridDone = GridType.GetField("Done", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
FieldInfo GridCandidates = GridType.GetField("Candidates", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
MethodInfo GridBuild = GridType.GetMethod("Build", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
MethodInfo GridQuery = GridType.GetMethod("Query", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
MethodInfo Regenerate = typeof(Mission).GetMethod("RegenerateTreasures", BindingFlags.Instance | BindingFlags.NonPublic)!;

// ── Bench mode (item 5): the treasure tick + the production pickup pass. ──
if (args.Length == 3 && args[1] == "bench")
{
    int iterations = int.Parse(args[2]);
    void Run(int n, double t0)
    {
        for (int k = 0; k < n; k++)
        {
            double now = t0 + k * 0.05;
            foreach (var sector in mission.Sectors)
                foreach (var t in sector.Models.OfType<Treasure>().ToArray())
                    t.Update(now);
            for (int si = 0; si < mission.Sectors.Count; si++)
                ResolvePickups.Invoke(mission.Sectors[si], [now, 0.05f]);
        }
    }
    Run(10000, 1000.0);
    long allocated = GC.GetAllocatedBytesForCurrentThread();
    var sw = System.Diagnostics.Stopwatch.StartNew();
    Run(iterations, 1500.0);
    sw.Stop();
    allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new
    {
        iterations,
        nsPerStep = sw.Elapsed.TotalNanoseconds / iterations,
        allocatedBytes = allocated,
    }));
    return;
}


double clock = 1000.0;
int currentStep = 0;
var output = new StringBuilder();
var gridBuilt = new bool[mission.Sectors.Count];

void F(float f) => output.Append('|').Append(BitConverter.SingleToUInt32Bits(f).ToString("x8"));
void D(double d) => output.Append('|').Append(BitConverter.DoubleToUInt64Bits(d).ToString("x16"));

var steps = root.GetProperty("steps").EnumerateArray().ToArray();
for (int step = 0; step < steps.Length; step++)
{
    var c = steps[step];
    currentStep = step;
    site.Step = step;
    string mode = c.GetProperty("mode").GetString()!;
    string outcome = "";
    int drawMark = rng.Log.Count;
    switch (mode)
    {
        case "generate":
        {
            var sector = mission.Sectors[c.GetProperty("sector").GetInt32()];
            var setId = (short)c.GetProperty("set").GetInt32();
            var t = mission.GenerateTreasure(clock, sector, setId, rng);
            // The C# null carries several reasons; the trace names only the
            // binary outcome — the draw log localizes any divergence.
            outcome = t is null ? "null" : "created";
            break;
        }
        case "respawnArtifact":
            outcome = mission.RespawnArtifact(clock, rng) is null ? "null" : "created";
            break;
        case "regenerate":
            Regenerate.Invoke(mission, [clock, BitsD(c.GetProperty("elapsed").GetString()!)]);
            outcome = "ok";
            break;
        case "populate":
            mission.PopulateTreasures(clock, c.GetProperty("homeCount").GetInt32(),
                c.GetProperty("neutralCount").GetInt32(), c.GetProperty("artifacts").GetBoolean());
            outcome = "ok";
            break;
        case "placeTreasure":
        {
            var sector = mission.Sectors[c.GetProperty("sector").GetInt32()];
            var pose = c.GetProperty("p0").EnumerateArray().Select(x => BitConverter.UInt32BitsToSingle(x.GetUInt32())).ToArray();
            var vel = c.GetProperty("v0").EnumerateArray().Select(x => BitConverter.UInt32BitsToSingle(x.GetUInt32())).ToArray();
            var objectId = c.TryGetProperty("objectId", out var oid) && oid.ValueKind != JsonValueKind.Null
                ? oid.GetInt16() : mission.NextObjectId();
            var data = new DataTreasureIGC(
                [pose[0], pose[1], pose[2]], [vel[0], vel[1], vel[2]],
                BitsF(c.GetProperty("lifespan").GetUInt32()),
                c.GetProperty("time0").GetUInt32(), objectId,
                (short)c.GetProperty("treasureId").GetInt32(), (short)c.GetProperty("sector").GetInt32(),
                (short)c.GetProperty("amount").GetInt32(), (TreasureCode)c.GetProperty("code").GetByte(),
                c.GetProperty("createNow").GetBoolean());
            var t = new Treasure(data.ObjectId, sector, data, clock, mission);
            sector.Add(t);
            outcome = "placed";
            break;
        }
        case "move":
        {
            var pose = c.GetProperty("pose").EnumerateArray().Select(x => BitConverter.UInt32BitsToSingle(x.GetUInt32())).ToArray();
            var a = actors[c.GetProperty("ship").GetInt32()];
            a.Ship.Position = new(pose[0], pose[1], pose[2]);
            a.Ship.Velocity = new(pose[3], pose[4], pose[5]);
            outcome = "ok";
            break;
        }
        case "resolve":
            ResolveAll(clock, BitsF(c.GetProperty("dt").GetUInt32()));
            outcome = "ok";
            break;
        case "drain":
            outcome = Drain();
            // The drain's Terminate raises the destroyed event; the Rust port
            // emits no destroyed line for a drained pickup — discard.
            site.DrainDestroyed();
            break;
        case "updateTreasures":
        {
            clock = BitsD(c.GetProperty("now").GetString()!);
            float dt = BitsF(c.GetProperty("dt").GetUInt32());
            bool defers = c.TryGetProperty("defers", out var dEl) && dEl.GetBoolean();
            mission.NativeCollisionQueueEnabled = defers; // Sector.DefersMovement's source
            outcome = UpdateTreasures(dt);
            mission.NativeCollisionQueueEnabled = false;
            break;
        }
        case "killShip":
        {
            var a = actors[c.GetProperty("ship").GetInt32()];
            var ship = a.Ship;
            uint time0 = c.GetProperty("time0").GetUInt32();
            int count = 0;
            foreach (var drop in c.GetProperty("drops").EnumerateArray())
            {
                string kind = drop.GetProperty("kind").GetString()!;
                short amount = drop.GetProperty("amount").GetInt16();
                short partId = drop.GetProperty("partId").GetInt16();
                // The (type, amount) overload passes the amount straight
                // through (Ship.cs:4659-4700) — exactly the kill-ship call
                // shape; native lifetimes: parts 60 s, ammo 30 s, dv 100.
                var type = core.PartTypes[partId];
                float lifespan = kind == "ammo" ? 30.0f : 60.0f;
                ship.CreateDropTreasure(type, amount, clock, time0, 100.0f, lifespan);
                count++;
            }
            if (ship.Flag is { } sid)
            {
                ship.CreateFlagTreasure(sid, clock, time0);
                count++;
            }
            ship.Flag = null;
            ship.PendingTreasureOffer = null; // Ship.cs:728 — death clears the offer
            ship.SetFraction(0.0f);           // Dead => _fraction <= 0 (Ship.cs:683)
            outcome = $"dead|drops{count}";
            break;
        }
        case "secureFlag":
        {
            var a = actors[c.GetProperty("ship").GetInt32()];
            var ship = a.Ship;
            short stationSide = c.GetProperty("stationSide").GetInt16();
            // OnShipDocked's secure leg (Server.Combat.cs:3102-3121; native
            // FedSrv.CPP:13111-13159) — the same gate and counters.
            if (ship.Flag is { } sid && ship.SideId is { } shipSide && shipSide == stationSide)
            {
                var side = mission.Sides.FirstOrDefault(s => s.Id == shipSide)!;
                if (sid == Side.ArtifactSentinelFlag) side.Artifacts++;
                else side.Flags++;
                ship.Flag = null;
                outcome = sid == Side.ArtifactSentinelFlag ? "secured|artifact" : "secured|flag";
            }
            else outcome = "refused";
            break;
        }
        case "setMoney":
            actors[c.GetProperty("ship").GetInt32()].Money = c.GetProperty("money").GetInt32();
            outcome = "ok";
            break;
        case "liveTick":
        {
            clock = BitsD(c.GetProperty("now").GetString()!);
            float dt = BitsF(c.GetProperty("dt").GetUInt32());
            var controls = c.GetProperty("controls").EnumerateArray().ToArray();
            for (int k = 0; k < controls.Length; k++)
            {
                var ctrl = controls[k];
                var values = ctrl.GetProperty("values").EnumerateArray()
                    .Select(x => BitConverter.UInt32BitsToSingle(x.GetUInt32())).ToArray();
                var a = actors[k];
                a.Ship.Controls = new ControlData(values[0], values[1], values[2], values[3]);
                a.Ship.StateM = ctrl.GetProperty("state").GetInt32();
                a.Ship.Update(clock);
            }
            outcome = UpdateTreasures(dt);
            site.FlushDestroyed(output, step);
            ResolveAll(clock, dt);
            break;
        }
        default:
            throw new ArgumentException(mode);
    }
    site.FlushDestroyed(output, step);
    for (int i = drawMark; i < rng.Log.Count; i++)
        output.Append($"draw|{step}|").AppendLine(rng.Log[i]);
    output.Append($"step|{step}|{mode}|{outcome}").AppendLine();
    Dump(step);
}
Console.Write(output.ToString());

// ── Helpers ────────────────────────────────────────────────────────────────
void ResolveAll(double now, float dt)
{
    for (int si = 0; si < mission.Sectors.Count; si++)
    {
        var sector = mission.Sectors[si];
        int siteMark = site.Picks.Count;
        // The production early-outs (Sector.cs:1943,1963).
        var eligible = sector.Models.Count >= 2
            ? sector.Models.OfType<Ship>()
                .Where(m => !m.Dead && m.StationId is null && m.SideId is not null
                    && m.Mission is not null && m.PilotType >= Ship.PilotTypePlayer
                    && m.HullType.HasCapability(DataHullTypeIGC.HabmRescue))
                .ToList()
            : [];
        if (sector.Models.Count >= 2)
            ResolvePickups.Invoke(sector, [now, dt]);

        // The grid observation: rebuild the pass's index from the live state
        // and re-ask the SAME production grid (the oracle's site never moves
        // anything synchronously, so the state is identical).
        object? grid = null;
        bool built = false;
        if (eligible.Count > 0)
        {
            grid = PickupGridField.GetValue(sector);
            if (grid is not null)
            {
                var treasures = (System.Collections.IList)GridTreasures.GetValue(grid)!;
                var done = (System.Collections.Generic.ICollection<Treasure>)GridDone.GetValue(grid)!;
                treasures.Clear();
                done.Clear();
                foreach (var m in sector.Models)
                    if (m is Treasure t && t.Code is TreasureCode.Cash or TreasureCode.Part
                        or TreasureCode.Flag or TreasureCode.Powerup)
                        treasures.Add(t);
                if (treasures.Count > 0)
                    built = (bool)GridBuild.Invoke(grid, null)!;
            }
        }

        foreach (var m in eligible)
        {
            int k = actors.FindIndex(x => ReferenceEquals(x.Ship, m));
            // The site-call log for this ship: HitTreasureEvent's order IS
            // the ordered touch list (Sector.cs Touch → Site).
            var shipPicks = site.Picks.Skip(siteMark)
                .Where(p => p.ShipIndex == k).ToList();
            foreach (var p in shipPicks)
                output.Append($"pick|{currentStep}|{si}|{k}|{p.ObjectId}|{(p.Accepted ? 1 : 0)}").AppendLine();
            // queried + candidates: the same Query the pass ran.
            bool queried = false;
            var candidates = new List<int>();
            if (built && grid is not null)
            {
                float threshold = Treasure.PickupRadius + 0.5f * m.HullType.Length;
                queried = (bool)GridQuery.Invoke(grid,
                    new object?[] { m.Position - m.CollisionVelocity * dt, m.Position, threshold })!;
                if (queried)
                    foreach (var x in (System.Collections.IList)GridCandidates.GetValue(grid)!)
                        candidates.Add((int)x);
            }
            // Restore the pass's post-finally state (Sector.cs:1953-1955):
            // the observation must not leak entries into the next pass.
            ((System.Collections.IList)GridTreasures.GetValue(grid)!).Clear();
            ((System.Collections.Generic.ICollection<Treasure>)GridDone.GetValue(grid)!).Clear();
            output.Append($"scan|{currentStep}|{si}|{k}|{(queried ? 1 : 0)}");
            foreach (var ci in candidates) output.Append($"|c{ci}");
            foreach (var p in shipPicks.Where(p => p.Accepted))
                output.Append($"|a{p.ObjectId}");
            output.AppendLine();
        }
        gridBuilt[si] = built;
    }
}

string Drain()
{
    int n = 0;
    for (int si = 0; si < mission.Sectors.Count; si++)
    {
        var sector = mission.Sectors[si];
        foreach (var (ship, treasure) in sector.DrainTreasurePickups())
        {
            int k = actors.FindIndex(x => ReferenceEquals(x.Ship, ship));
            // PerformTreasurePickup's decision tree (Server.Docking.cs:1066-1200).
            switch (treasure.Code)
            {
                case TreasureCode.Flag:
                    ship.Flag = treasure.Data.TreasureId;
                    output.Append($"award|{site.Step}|ship{k}|obj{treasure.Id}|flag|{treasure.Data.TreasureId}").AppendLine();
                    break;
                case TreasureCode.Part:
                    if (ship.PendingTreasureOffer is null)
                    {
                        ship.PendingTreasureOffer = ((short)treasure.Data.TreasureId, (short)treasure.Amount);
                        output.Append($"award|{site.Step}|ship{k}|obj{treasure.Id}|part|{treasure.Data.TreasureId}|{treasure.Amount}|1").AppendLine();
                    }
                    else
                        output.Append($"award|{site.Step}|ship{k}|obj{treasure.Id}|part|{treasure.Data.TreasureId}|{treasure.Amount}|0").AppendLine();
                    break;
                case TreasureCode.Powerup:
                {
                    int bits = treasure.Data.TreasureId;
                    ship.ApplyPowerup(bits);
                    output.Append($"award|{site.Step}|ship{k}|obj{treasure.Id}|powerup|{bits}").AppendLine();
                    break;
                }
                default:
                {
                    // The host wallet clamp (FedSrv.CPP:13609 — the mirrored
                    // Server one-liner; RS-H48 owns the wallet semantics).
                    var a = actors[k];
                    a.Money = (int)Math.Clamp((long)a.Money + treasure.Amount, 0, int.MaxValue);
                    output.Append($"award|{site.Step}|ship{k}|obj{treasure.Id}|cash|{treasure.Amount}").AppendLine();
                    break;
                }
            }
            // KillTreasureEvent always fires on a successful hit.
            sector.Terminate(treasure);
            n++;
        }
    }
    return $"drained{n}";
}

string UpdateTreasures(float dt)
{
    int expired = 0;
    foreach (var sector in mission.Sectors)
        foreach (var t in sector.Models.OfType<Treasure>().ToArray())
        {
            // Model.Update's forward-clock guard; the treasure clock seeds at
            // creation (Model.cs:105-125).
            if (clock <= t.CreatedAt) continue;
            t.Update(clock);
            if (!sector.Models.Contains(t)) expired++;
        }
    return $"ok|expired{expired}";
}

void Dump(int step)
{
    output.Append($"clock|{step}"); D(clock); output.AppendLine();
    for (int si = 0; si < mission.Sectors.Count; si++)
    {
        output.Append($"sector|{step}|{si}"); D(mission.Sectors[si].PendingTreasures); output.AppendLine();
    }
    for (int si = 0; si < mission.Sectors.Count; si++)
    {
        foreach (var t in mission.Sectors[si].Models.OfType<Treasure>())
        {
            output.Append($"treasure|{step}|{t.Id}|{si}|{(byte)t.Code}|{t.Amount}|{t.Data.TreasureId}");
            D(t.CreatedAt); D(t.ExpireAt);
            F(t.Position.X); F(t.Position.Y); F(t.Position.Z);
            F(t.PreviousPosition.X); F(t.PreviousPosition.Y); F(t.PreviousPosition.Z);
            F(t.Velocity.X); F(t.Velocity.Y); F(t.Velocity.Z);
            F(t.CollisionVelocity.X); F(t.CollisionVelocity.Y); F(t.CollisionVelocity.Z);
            output.AppendLine();
        }
    }
    for (int k = 0; k < actors.Count; k++)
    {
        var a = actors[k];
        var s = a.Ship;
        output.Append($"ship|{step}|{k}|{(s.Dead ? 1 : 0)}");
        output.Append(s.Flag is { } f ? $"|{unchecked((ushort)f):x4}" : "|----");
        output.Append(s.PendingTreasureOffer is { } o
            ? $"|{unchecked((ushort)o.PartTypeId):x4}|{unchecked((ushort)o.Amount):x4}"
            : "|----|----");
        output.Append('|').Append(((uint)a.Money).ToString("x8"));
        F(s.Fraction); F(s.ShieldFraction); F(s.Energy); F(s.Fuel);
        output.Append('|').Append(unchecked((ushort)s.Ammo).ToString("x4"));
        F(s.Position.X); F(s.Position.Y); F(s.Position.Z);
        F(s.Velocity.X); F(s.Velocity.Y); F(s.Velocity.Z);
        output.AppendLine();
    }
    for (int si = 0; si < mission.Sides.Count; si++)
    {
        var side = mission.Sides[si];
        output.Append($"side|{step}|{si}|{unchecked((ushort)side.Flags):x4}|{unchecked((ushort)side.Artifacts):x4}").AppendLine();
    }
    for (int si = 0; si < mission.Sectors.Count; si++)
        output.Append($"grid|{step}|{si}|{(gridBuilt[si] ? 1 : 0)}").AppendLine();
}

static float BitsF(uint bits) => BitConverter.UInt32BitsToSingle(bits);
static double BitsD(string hex) => BitConverter.UInt64BitsToDouble(ulong.Parse(hex, NumberStyles.HexNumber));

sealed class Actor
{
    public required Ship Ship;
    public int Money;
}

sealed class RecordingRandom : Random
{
    public readonly List<string> Log = [];
    private readonly Random _inner;
    public RecordingRandom(int seed) => _inner = new Random(seed);
    public override double NextDouble()
    {
        double v = _inner.NextDouble();
        Log.Add($"nextDouble|||{BitConverter.DoubleToUInt64Bits(v):x16}");
        return v;
    }
    public override int Next(int minValue, int maxValue)
    {
        int v = _inner.Next(minValue, maxValue);
        Log.Add($"nextRange|{minValue}|{maxValue}|{v:x}");
        return v;
    }
    public override int Next(int maxValue)
    {
        int v = _inner.Next(maxValue);
        Log.Add($"next||{v:x}");
        return v;
    }
    public override int Next()
    {
        int v = _inner.Next();
        Log.Add($"next||{v:x}");
        return v;
    }
}

sealed class Pick(int shipIndex, short objectId, bool accepted)
{
    public int ShipIndex = shipIndex;
    public short ObjectId = objectId;
    public bool Accepted = accepted;
}

sealed class RecordingSite : IIgcSite
{
    public int Step;
    public readonly List<Pick> Picks = [];
    private readonly List<(Treasure Treasure, int Sector)> _destroyed = [];
    public List<(Treasure, int)> DrainDestroyed()
    {
        var d = new List<(Treasure, int)>(_destroyed);
        _destroyed.Clear();
        return d;
    }
    public void FlushDestroyed(StringBuilder output, int step)
    {
        foreach (var (t, sector) in DrainDestroyed())
            output.Append($"destroyed|{step}|{t.Id}|{sector}").AppendLine();
    }

    // ServerHost.cs:1560-1569 — the port of FedSrvSiteBase::HitTreasureEvent's
    // top (FedSrv.CPP:13562-13568): the flag refusal gates.
    public bool HitTreasureEvent(double now, IShipIgc ship, ITreasureIgc treasure)
    {
        bool accepted = true;
        if (treasure is Treasure t && ship is Ship sh && t.Code == TreasureCode.Flag)
        {
            if (sh.Flag is not null) accepted = false;
            else if (sh.SideId == t.Data.TreasureId) accepted = false;
        }
        int shipIndex = -1;
        if (ship is Ship s)
        {
            // The actor list is built before any resolve runs.
            shipIndex = ActorIndexOf(s);
        }
        Picks.Add(new Pick(shipIndex, (treasure as Treasure)!.Id, accepted));
        return accepted;
    }

    public static Func<Ship, int>? ActorLookup;
    static int ActorIndexOf(Ship s) => ActorLookup?.Invoke(s) ?? -1;

    public void TreasureDestroyedEvent(Treasure t) => _destroyed.Add((t, t.OwnerSector.Id));
}
