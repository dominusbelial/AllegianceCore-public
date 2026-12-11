using System.Text.Json.Nodes;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;

namespace RsProcessOracle;

internal sealed partial class LiveWorldProbe
{
    bool observeLaunchers;
    bool observeMissileSources;
    readonly JsonArray launcherResults=[];
    DataPartTypeIGC ResolvePart(short id) => mission.Core.PartTypes.TryGetValue(id,out var p) ? p
        : mission.Core.TryBuildExpendableLauncher(id,out p) ? p : throw new InvalidDataException("unknown fixture part");
    void MountInventory(Ship ship,JsonNode row)
    {
        foreach(var p in row["inventory"]?.AsArray() ?? [])
            ship.MountPart(ResolvePart(p!["part"]!.GetValue<short>()),p["amount"]!.GetValue<short>(),unchecked((byte)(p["mount"]?.GetValue<int>() ?? 0)),(byte)(p["fraction"]?.GetValue<int>() ?? 240));
    }
    void InventoryStep(JsonNode tick)
    {
        launcherResults.Clear();
        foreach(var row in tick["inventory"]?.AsArray() ?? [])
        {
            var ship=ships.Single(s=>s.Id==row!["ship"]!.GetValue<short>());
            bool result=row!["op"]!.GetValue<string>() switch {
                "mount" => ship.MountPart(ResolvePart(row["part"]!.GetValue<short>()),row["amount"]!.GetValue<short>(),unchecked((byte)row["mount"]!.GetValue<int>()),(byte)(row["fraction"]?.GetValue<int>() ?? 240)) is not null,
                "reload" => ship.TryApplyReloadEntry((sbyte)row["mount"]!.GetValue<int>(),row["amount"]!.GetValue<short>()),
                "auto" => ship.TryAutoReloadLauncher(ship.LastUpdate,(EquipmentType)row["et"]!.GetValue<int>())==AutoReloadOutcome.Reloaded,
                "swap" => ship.TrySwapPart((EquipmentType)row["et"]!.GetValue<int>(),unchecked((byte)row["mount"]!.GetValue<int>()),unchecked((byte)row["to"]!.GetValue<int>())),
                _=>throw new InvalidDataException("unknown inventory op")
            };
            launcherResults.Add(result);
        }
    }
    public void FireExpendable(IShipIgc ship,IDispenserIgc part,double now) => ((Ship)ship).FireDispenser((MountedPart)part,now);
    void SetupLauncherGeometry(JsonNode root,string directory)
    {
        if(root["launcherArt"] is not {} art)return;
        string path=Path.Combine(directory,art.GetValue<string>());
        var cache=new Allegiance.Core.Collision.CollisionHullCache(name=> {
            string file=Path.Combine(path,name+".cvh");
            return File.Exists(file) ? Allegiance.Core.Collision.CvhReader.Parse(File.ReadAllText(file)) : null;
        });
        foreach(var sector in mission.Sectors) sector.CollisionHulls=cache;
    }
    void ArmamentStep(JsonNode tick)
    {
        foreach(var r in tick["armament"]?.AsArray() ?? []) {
            var ship=ships.Single(s=>s.Id==r!["ship"]!.GetValue<short>());
            switch(r!["op"]!.GetValue<string>()) {
                case "target": ship.CommandTarget=r["target"] is {} target ? EquipmentTarget.Resolve(ship.Sector,(IgcObjectType)(r["type"]?.GetValue<int>() ?? 0),target.GetValue<short>()) : null;break;
                case "missile": launcherResults.Add(ship.TryFireMissile(r["now"]!.GetValue<double>(),r["client"]?.GetValue<bool>() ?? false,r["lock"]?.GetValue<float>()));break;
                case "dispenser":
                    var part=ship.Parts.FirstOrDefault(p=>(int)p.EquipmentType==r["et"]!.GetValue<int>() && p.MountId==0);
                    launcherResults.Add(part is not null && ship.FireDispenser(part,r["now"]!.GetValue<double>()) is not null);break;
                default:throw new InvalidDataException("armament op");
            }
        }
    }
    void LauncherSnapshot(JsonObject snapshot)
    {
        JsonObject Part(MountedPart p)=>new() { ["part"]=p.PartId,["amount"]=p.Amount,["mount"]=p.MountId,["et"]=(int)p.EquipmentType,["fraction"]=F(p.MountedFraction),["loaded"]=D(p.TimeLoaded) };
        snapshot["armament"]=new JsonArray(ships.Where(s=>mission.Sectors.Any(sec=>sec.Models.Contains(s))).Select(s=>(JsonNode)new JsonObject {
            ["id"]=s.Id,["lock"]=F(s.MissileLock),["parts"]=new JsonArray(s.Parts.Select(p=>(JsonNode)Part(p)).ToArray()),
            ["cargo"]=new JsonArray(Enumerable.Range(0,Ship.CargoCapacity).Select(i=>s.CargoHold[i] is {} p ? (JsonNode)Part(p) : null).ToArray())
        }).ToArray());
        snapshot["launcherResults"]=launcherResults.DeepClone();
        if(observeMissileSources) snapshot["killingSources"]=new JsonArray(ships.Where(s=>s.Dead && s.KillingHit.Kind!=HitKind.None).Select(s=>(JsonNode)new JsonObject {
            ["victim"]=s.Id,["kind"]=(byte)s.KillingHit.Kind,["source"]=s.KillingHit.SourceId,["weaponKind"]=(byte)s.KillingHit.WeaponKind,["type"]=s.KillingHit.DamageType,["time"]=D(s.KillingHit.Time)
        }).ToArray());
        snapshot["missiles"]=new JsonArray(mission.Sectors.SelectMany(s=>s.Models.OfType<Missile>()).Select(m=>(JsonNode)new JsonObject {
            ["id"]=m.Id,["type"]=m.MissileType.ExpendableTypeId,["sector"]=m.OwnerSector.Id,["launcher"]=(m.Launcher as Ship)?.Id,
            ["target"]=m.Target?.Id,["position"]=V(m.Position),["velocity"]=V(m.Velocity),["forward"]=V(m.Forward),["lock"]=F(m.LockFraction),
            ["dud"]=m.IsDud,["fraction"]=F(m.Fraction),["clock"]=D(m.LastUpdate),["expires"]=D(m.TimeExpire)
        }).ToArray());
        snapshot["probes"]=new JsonArray(mission.Sectors.SelectMany(s=>s.Models.OfType<Allegiance.Core.Sim.Probe>()).Select(p=>(JsonNode)new JsonObject {
            ["id"]=p.Id,["type"]=p.ProbeType.ExpendableTypeId,["sector"]=p.OwnerSector.Id,["launcher"]=(p.Launcher as Ship)?.Id,["side"]=p.SideId,
            ["position"]=V(p.Position),["forward"]=V(p.Orientation.GetForward()),["fraction"]=F(p.Fraction),["clock"]=D(p.LastUpdate),["born"]=D(p.DeployTime),["expires"]=D(p.TimeExpire),
            ["ammo"]=(short)Program.Get(p,"_ammo")!,["nextFire"]=D((double)Program.Get(p,"_nextFire")!),["seen"]=new JsonArray(p.SeenBySide(0),p.SeenBySide(1)),["eye"]=new JsonArray(p.GetCurrentEye(0),p.GetCurrentEye(1))
        }).ToArray());
        snapshot["chaff"]=new JsonArray(mission.Sectors.SelectMany(s=>s.Models.OfType<Chaff>()).Select(c=>(JsonNode)new JsonObject {
            ["id"]=c.Id,["type"]=c.ChaffType.ExpendableTypeId,["sector"]=c.OwnerSector.Id,["launcher"]=(c.Launcher as Ship)?.Id,
            ["position"]=V(c.Position),["velocity"]=V(c.Velocity),["radius"]=F(c.Radius),["clock"]=D(c.LastUpdate),["expires"]=D(c.TimeExpire)
        }).ToArray());
    }
}
