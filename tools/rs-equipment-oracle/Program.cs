// RS-H40: independent driver invoking unmodified production Core entrypoints
// (the public equipment APIs plus Model.Update; private observation fields are
// read by reflection only — no C# logic is re-implemented here).
using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

// ── Static-table slot layout mode (item 2: every hull class from the tables) ──
if (args.Length == 2 && args[1] == "slots")
{
    var core = StaticCore.Load(IgcReader.ParseFile(args[0]));
    foreach (var hull in core.HullTypes.Values.OrderBy(h => h.HullId))
    {
        Console.WriteLine($"hull|{hull.HullId}|{hull.MaxWeapons}|{hull.MaxFixedWeapons}");
        foreach (var hp in hull.Hardpoints)
            Console.WriteLine($"hardpoint|{hull.HullId}|{(ushort)hp.PartMask}|{(hp.Fixed ? 1 : 0)}");
        for (int i = 0; i < hull.PmEquipment.Length; i++)
            Console.WriteLine($"pm|{hull.HullId}|{i}|{(ushort)hull.PmEquipment[i]}");
        // Legality grid: synthesized part rows at two masks across every slot.
        foreach (short mask in new short[] { -1, 0 })
        {
            foreach (var et in new[] { EquipmentType.Weapon, EquipmentType.Shield, EquipmentType.Cloak, EquipmentType.Afterburner, EquipmentType.Pack })
            {
                var ppt = DataPartTypeIGC.Decode(SynthesizePart(et, mask));
                for (int mount = -6; mount <= 9; mount++)
                    Console.WriteLine($"canmount|{hull.HullId}|{mask:x4}|{(short)et}|{mount}|{(hull.CanMountPart(ppt, mount) ? 1 : 0)}");
            }
        }
    }
    return;
}

if (args.Length < 1) throw new ArgumentException("usage: rs-equipment-oracle SCRIPT [bench SHIPS ITERATIONS]");
using var document = JsonDocument.Parse(File.ReadAllBytes(args[0]));
var root = document.RootElement;

// Shared synthetic core bytes: constants (mount rate), civ (side GAs),
// projectile (the only record MountPart's weapon realization resolves).
var coreEl = root.GetProperty("core");
var constants = new byte[1760];
BinaryPrimitives.WriteSingleLittleEndian(constants.AsSpan(4 * 10), BitConverter.UInt32BitsToSingle(coreEl.GetProperty("mountRate").GetUInt32()));
var civ = new byte[268];
if (coreEl.TryGetProperty("ga", out var gaEl))
{
    var ga = gaEl.EnumerateArray().Select(x => BitConverter.UInt32BitsToSingle(x.GetUInt32())).ToArray();
    for (int k = 0; k < 25; k++) BinaryPrimitives.WriteSingleLittleEndian(civ.AsSpan(160 + 4 * k), ga[k]);
}
var projectile = Convert.FromHexString(coreEl.GetProperty("projectile").GetString()!);
var cluster = DataClusterIGC.Decode(new byte[DataClusterIGC.Size]);

var actors = root.GetProperty("ships").EnumerateArray().Select(e => Actor.Create(e, constants, civ, projectile, cluster)).ToArray();
var commands = root.GetProperty("steps").EnumerateArray().Select(Command.Parse).ToArray();

if (args.Length == 4 && args[1] == "bench")
{
    int count = int.Parse(args[2]), iterations = int.Parse(args[3]);
    var first = root.GetProperty("ships")[0];
    var fleet = Enumerable.Range(0, count).Select(_ => Actor.Create(first, constants, civ, projectile, cluster)).ToArray();
    var command = commands.First(c => c.Mode is "tick" or "benchTick");
    void Run(int n) { for (int k = 0; k < n; k++) fleet[k % count].Apply(command); }
    Run(10000);
    long allocated = GC.GetAllocatedBytesForCurrentThread();
    long start = Stopwatch.GetTimestamp();
    Run(iterations);
    double elapsed = Stopwatch.GetElapsedTime(start).TotalNanoseconds;
    allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
    Console.WriteLine(JsonSerializer.Serialize(new { ships = count, iterations, nsPerStep = elapsed / iterations, allocatedBytes = allocated }));
    for (int k = 0; k < count; k++) fleet[k].Dump(k, k, "ok");
    return;
}

for (int k = 0; k < commands.Length; k++)
{
    var c = commands[k];
    var a = actors[c.Ship];
    a.Dump(k, c.Ship, a.Apply(c));
}

static byte[] SynthesizePart(EquipmentType et, short mask)
{
    int size = et switch
    {
        EquipmentType.Weapon => 424,
        EquipmentType.Shield => 412,
        EquipmentType.Cloak => 416,
        EquipmentType.Afterburner => 416,
        EquipmentType.Pack => 400,
        _ => throw new ArgumentOutOfRangeException(nameof(et)),
    };
    var b = new byte[size];
    BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(372), 999);
    BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(376), (short)et);
    BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(378), mask);
    return b;
}

readonly record struct Command(
    int Ship, string Mode, double Now, int State, long[] Values, string Part,
    int Amount, int Mount, int Fraction, int Et, int MountOld, int MountNew, int Slot, int Transfer)
{
    public static Command Parse(JsonElement e)
    {
        string mode = e.GetProperty("mode").GetString()!;
        static double Time(JsonElement e, string key) =>
            BitConverter.UInt64BitsToDouble(ulong.Parse(e.GetProperty(key).GetString()!, NumberStyles.HexNumber));
        return new(
            e.GetProperty("ship").GetInt32(), mode,
            (mode is "tick" or "autoReloadAmmo" or "autoReloadFuel") ? Time(e, "now") : 0,
            e.TryGetProperty("state", out var s) ? s.GetInt32() : 0,
            e.TryGetProperty("values", out var v) ? v.EnumerateArray().Select(x => x.GetInt64()).ToArray() : [],
            e.TryGetProperty("part", out var p) ? p.GetString()! : "",
            e.TryGetProperty("amount", out var a) ? a.GetInt32() : 0,
            e.TryGetProperty("mount", out var m) ? m.GetInt32() : 0,
            e.TryGetProperty("fraction", out var f) ? f.GetInt32() : 240,
            e.TryGetProperty("et", out var et) ? et.GetInt32() : 0,
            e.TryGetProperty("mountOld", out var mo) ? mo.GetInt32() : 0,
            e.TryGetProperty("mountNew", out var mn) ? mn.GetInt32() : 0,
            e.TryGetProperty("slot", out var sl) ? sl.GetInt32() : 0,
            e.TryGetProperty("transfer", out var tr) ? tr.GetInt32() : 0);
    }
}

sealed class Actor
{
    public required Ship Ship;
    private static readonly FieldInfo CloakLevel = typeof(Ship).GetField("_cloakLevel", BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static readonly FieldInfo TimeReloadAmmo = typeof(Ship).GetField("_timeReloadAmmo", BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static readonly FieldInfo TimeReloadFuel = typeof(Ship).GetField("_timeReloadFuel", BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static readonly FieldInfo AbActive = typeof(Ship).GetField("_afterburnerActive", BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static readonly FieldInfo NextFire = typeof(Weapon).GetField("_nextFire", BindingFlags.Instance | BindingFlags.NonPublic)!;

    public static Actor Create(JsonElement e, byte[] constants, byte[] civ, byte[] projectile, DataClusterIGC cluster)
    {
        var hull = DataHullTypeIGC.Decode(Convert.FromHexString(e.GetProperty("hull").GetString()!));
        var v = e.GetProperty("pose").EnumerateArray().Select(x => BitConverter.UInt32BitsToSingle(x.GetUInt32())).ToArray();
        var orientation = new Orientation();
        orientation.SetBasis(v[6], v[7], v[8], v[9], v[10], v[11], v[12], v[13], v[14]);
        var ship = new Ship((short)e.GetProperty("id").GetInt32(), hull, new(v[0], v[1], v[2]), new(v[3], v[4], v[5]), orientation);
        for (int k = 0; k < 3; k++) ship.SetTurnRate(k, v[15 + k]);

        // One synthetic core per ship: constants + civ (script GAs) + the
        // projectile the weapon realization resolves (motion-oracle pattern).
        // A ship-level ga overrides the script core's civ attributes.
        if (e.TryGetProperty("ga", out var ownGa))
        {
            var factors = ownGa.EnumerateArray().Select(x => BitConverter.UInt32BitsToSingle(x.GetUInt32())).ToArray();
            for (int k = 0; k < 25; k++) BinaryPrimitives.WriteSingleLittleEndian(civ.AsSpan(160 + 4 * k), factors[k]);
        }
        var body = new byte[constants.Length + civ.Length + projectile.Length];
        constants.CopyTo(body, 0);
        civ.CopyTo(body, constants.Length);
        projectile.CopyTo(body, constants.Length + civ.Length);
        var core = StaticCore.Load(new IgcFile
        {
            Wrapper = IgcWrapper.VersionAndDataSize,
            Version = 1,
            Body = body,
            BodyLength = body.Length,
            BytesConsumed = body.Length,
            Records =
            [
                new(IgcObjectType.Constants, constants.Length, 0),
                new(IgcObjectType.Civilization, civ.Length, constants.Length),
                new(IgcObjectType.ProjectileType, projectile.Length, constants.Length + civ.Length),
            ],
        });
        ship.Mission = Mission.Assemble(core, MissionMap.FromLists([cluster], [], [], []), [new SideSpec(0, "Synthetic", 0)], new NullIgcSite());
        ship.SideId = 0;
        ship.Mission.PlaceShip(ship, ship.Mission.Sectors[0]);
        ship.InitClock(1000.0);
        foreach (var p in e.GetProperty("parts").EnumerateArray())
        {
            var ppt = DataPartTypeIGC.Decode(Convert.FromHexString(p.GetProperty("part").GetString()!));
            ship.MountPart(ppt, (short)p.GetProperty("amount").GetInt32(), (byte)p.GetProperty("mount").GetInt32(), (byte)p.GetProperty("fraction").GetInt32());
        }
        foreach (var p in e.GetProperty("cargo").EnumerateArray())
        {
            var ppt = DataPartTypeIGC.Decode(Convert.FromHexString(p.GetProperty("part").GetString()!));
            ship.MountPart(ppt, (short)p.GetProperty("amount").GetInt32(), unchecked((byte)p.GetProperty("mount").GetInt32()), 240);
        }
        return new Actor { Ship = ship };
    }

    public string Apply(Command c)
    {
        var s = Ship;
        switch (c.Mode)
        {
            case "tick":
                s.Update(c.Now);
                return "ok";
            case "benchTick":
                // The benchmark loop repeats one command; advance the clock
                // by the fixed tape dt so every measured step is a real tick.
                s.Update(s.LastUpdate + 0.05);
                return "ok";
            case "state":
                s.StateM = c.State;
                return "ok";
            case "controls":
                s.Controls = new ControlData(
                    BitConverter.UInt32BitsToSingle((uint)c.Values[0]), BitConverter.UInt32BitsToSingle((uint)c.Values[1]),
                    BitConverter.UInt32BitsToSingle((uint)c.Values[2]), BitConverter.UInt32BitsToSingle((uint)c.Values[3]));
                return "ok";
            case "mount":
                return s.MountPart(DataPartTypeIGC.Decode(Convert.FromHexString(c.Part)), (short)c.Amount, (byte)c.Mount, (byte)c.Fraction) is not null ? "mounted" : "refused";
            case "unmount":
                return s.TryRemovePart((EquipmentType)c.Et, (byte)c.Mount, out _) ? "removed" : "absent";
            case "swap":
                return s.TrySwapPart((EquipmentType)c.Et, (byte)c.MountOld, (byte)c.MountNew) ? "swapped" : "absent";
            case "cargo":
                s.SetCargoPartAmount(c.Slot, c.Amount);
                return "ok";
            case "reloadEntry":
                return s.TryApplyReloadEntry((sbyte)c.Mount, (short)c.Transfer) ? "applied" : "boot";
            case "autoReloadAmmo":
                return s.TryAutoReloadAmmo(c.Now) switch { AutoReloadOutcome.Reloaded => "reloaded", AutoReloadOutcome.Depleted => "depleted", _ => "debounced" };
            case "autoReloadFuel":
                return s.TryAutoReloadFuel(c.Now) switch { AutoReloadOutcome.Reloaded => "reloaded", AutoReloadOutcome.Depleted => "depleted", _ => "debounced" };
            case "reload":
                return s.SiteReload((EquipmentType)c.Et, s.LastUpdate) ? "true" : "false";
            case "setFuel":
                s.SetFuel(BitConverter.UInt32BitsToSingle((uint)c.Values[0]));
                return "ok";
            case "setEnergy":
                s.Energy = BitConverter.UInt32BitsToSingle((uint)c.Values[0]);
                return "ok";
            case "setAmmo":
                s.Ammo = (short)c.Values[0];
                return "ok";
            case "setShield":
                s.SetShieldFraction(BitConverter.UInt32BitsToSingle((uint)c.Values[0]));
                return "ok";
            default:
                throw new ArgumentException(c.Mode);
        }
    }

    public void Dump(int step, int index, string outcome)
    {
        var s = Ship;
        void F(float f) => Console.Write($"|{BitConverter.SingleToUInt32Bits(f):x8}");
        void D(double d) => Console.Write($"|{BitConverter.DoubleToUInt64Bits(d):x16}");
        Console.Write($"{step}|{index}|{outcome}");
        F(s.Mass);
        F(s.Energy);
        Console.Write($"|{unchecked((ushort)s.Ammo):x4}");
        F(s.Fuel);
        F(s.ShieldFraction);
        F(s.Cloaking);
        Console.Write($"|{(s.IsCloaked ? 1 : 0)}");
        F((float)CloakLevel.GetValue(s)!);
        F(s.AfterburnerPower);
        Console.Write($"|{((bool)AbActive.GetValue(s)! ? 1 : 0)}");
        Console.Write($"|{(uint)s.StateM:x8}");
        D((double)TimeReloadAmmo.GetValue(s)!);
        D((double)TimeReloadFuel.GetValue(s)!);
        F(s.Position.X); F(s.Position.Y); F(s.Position.Z);
        F(s.Velocity.X); F(s.Velocity.Y); F(s.Velocity.Z);
        Console.Write($"|{s.Parts.Count}");
        foreach (var p in s.Parts)
        {
            Console.Write($"|{(ushort)(short)p.EquipmentType:x4}|{p.MountId:x2}|{unchecked((ushort)p.Amount):x4}");
            F(p.MountedFraction);
            D(p.TimeLoaded);
            Console.Write($"|{p.FractionMounted:x2}");
        }
        // First-fire eligibility at the PRE-tick clock, exactly the clock the
        // C# weapons read mid-Update (Model.Update stamps LastUpdate after).
        double now = s.LastUpdate;
        foreach (var p in s.Parts)
        {
            if (p.FunctionalWeapon is not { } w) continue;
            bool eligible = p.MountedFraction >= 1f && w.Active
                && (double)NextFire.GetValue(w)! < now
                && s.Energy >= w.Type.EnergyPerShot
                && (s.Ammo > 0 || w.Type.CAmmoPerShot == 0);
            Console.Write($"|{(w.Active ? 1 : 0)}");
            D((double)NextFire.GetValue(w)!);
            Console.Write($"|{(w.FiringShot ? 1 : 0)}|{(w.FiringBurst ? 1 : 0)}|{(eligible ? 1 : 0)}");
        }
        // Cargo hold: per-slot wire amount, "----" when the slot is empty.
        foreach (var c in s.CargoHold)
            Console.Write(c is null ? "|----" : $"|{unchecked((ushort)c.Amount):x4}");
        Console.WriteLine();
    }
}