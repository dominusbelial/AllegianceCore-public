using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json.Nodes;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;

namespace RsProcessOracle;

/// <summary>Independent public-fixture probe of the production Mission.Update
/// graph. No arithmetic or simulation body is implemented by this driver.</summary>
internal sealed partial class LiveWorldProbe : IIgcSite
{
    readonly JsonArray shots = [];
    readonly JsonArray mineEvents=[];
    public void MineDestroyedEvent(Mine mine) => mineEvents.Add(new JsonObject { ["kind"]="destroyed",["mine"]=mine.Id,["fraction"]=F(mine.Fraction) });
    public void MineHitEvent(Mine mine,Vector3 p1,Vector3 p2) => mineEvents.Add(new JsonObject { ["kind"]="hit",["mine"]=mine.Id,["p1"]=V(p1),["p2"]=V(p2) });
    readonly JsonArray damage = [];
    bool observeDamage;
    bool observeKills;
    readonly JsonArray kills=[];
    public void KillShipEvent(double now,IShipIgc ship,IModelIgc? launcher,float amount,Vector3 p1,Vector3 p2) {
        short? credit=launcher is Ship source ? source.Id : launcher is Station station ? station.StationId : null;
        var victim=(Ship)ship;
        // Server.Combat.cs:1830-1833: the real host rolls the root ship's loot
        // block inside KillShipEvent, before any death path clears its parts.
        if(victim.ParentShip is null) Program.Call(rules,"DropKillShipLoot",victim,now);
        kills.Add(new JsonObject { ["victim"]=victim.Id,["credit"]=credit,["amount"]=F(amount),["time"]=D(now),["offer"]=victim.PendingTreasureOffer is {} offer ? new JsonArray(offer.PartTypeId,offer.Amount) : null });
        if(composeHostDeath) Program.Call(rules,"BroadcastKillShip",now,ship,launcher,amount,p1,p2);
    }
    public void DamageShipEvent(double now,IShipIgc ship,IModelIgc? launcher,byte type,float amount,float leakage,Vector3 p1,Vector3 p2) => damage.Add(new JsonObject { ["ship"]=((Ship)ship).Id,["amount"]=F(amount),["time"]=D(now) });
    Mission mission = null!;
    readonly List<Ship> ships = [];
    readonly Allegiance.Server.Server rules = new();
    public void BucketCompleted(IBucketIgc bucket,double now) => Program.Call(rules,"OnBucketCompleted",bucket,now);
    readonly object host = Activator.CreateInstance(typeof(Allegiance.Server.Server).Assembly.GetType("Allegiance.Server.ServerHost")!,nonPublic:true)!;
    public bool RescueShipEvent(IShipIgc ship,IShipIgc? rescuer) => (bool)Program.Call(host,"RescueShipEvent",ship,rescuer)!;
    public bool DockWithStationEvent(IShipIgc ship,IStationIgc station) => (bool)Program.Call(host,"DockWithStationEvent",ship,station)!;
    public bool HitTreasureEvent(double now,IShipIgc ship,ITreasureIgc treasure) => (bool)Program.Call(host,"HitTreasureEvent",now,ship,treasure)!;
    public void HitWarpEvent(IShipIgc ship,IWarpIgc warp) => Program.Call(host,"HitWarpEvent",ship,warp);
    static uint F(float value) => BitConverter.SingleToUInt32Bits(value);
    static string D(double value) => $"{BitConverter.DoubleToUInt64Bits(value):x16}";
    static JsonArray V(Vector3 value) => new(F(value.X), F(value.Y), F(value.Z));
    static Vector3 ReadV(JsonNode node) => new(node[0]!.GetValue<float>(),node[1]!.GetValue<float>(),node[2]!.GetValue<float>());
    public void ProjectileCreatedEvent(Projectile projectile)
    {
        var ship = (Ship)projectile.Launcher!;
        var weapon = ship.Weapons.Single(w => w.SourcePartId == projectile.SourcePartId);
        shots.Add(new JsonObject {
            ["id"]=projectile.Id,["ship"] = ship.Id, ["part"] = projectile.SourcePartId, ["mount"] = weapon.MountId,
            ["born"] = D(projectile.LastUpdate), ["scheduled"] = D((double)Program.Get(weapon,"_nextFire")!),
            ["position"] = V(projectile.Position), ["velocity"] = V(projectile.Velocity), ["lifespan"] = F(projectile.InitialLifespan)
        });
    }
    JsonObject Snapshot()
    {
        var rows = new JsonArray();
        foreach (var ship in ships.Where(ship=>mission.Sectors.Any(sector=>sector.Models.Contains(ship))))
        {
            var orientation = ship.Orientation;
            rows.Add(new JsonObject {
                ["lastMine"]=D(ship.TimeLastMineExplosion),["repair"]=F(ship.Repair),["repairTarget"]=ship.RepairTarget?.Id,["repairStation"]=ship.RepairStationTarget?.StationId,["flag"]=ship.Flag,["offer"]=ship.PendingTreasureOffer is {} offer ? new JsonArray(offer.PartTypeId,offer.Amount) : null,["signature"]=F(ship.EffectiveSignature),["warnings"]=(byte)ship.WarningMask,["station"]=ship.StationId,["id"] = ship.Id,["sector"]=ship.Sector?.Id,["warpState"]=(byte)ship.PlayerWarpState,["lastWarp"]=D(ship.LastWarpTime), ["position"] = V(ship.Position), ["velocity"] = V(ship.Velocity),
                ["basis"] = new JsonArray(V(orientation.GetRight()), V(orientation.GetUp()), V(-orientation.GetForward())),
                ["turns"] = new JsonArray(F(((float[])Program.Get(ship,"_turnRates")!)[0]),F(((float[])Program.Get(ship,"_turnRates")!)[1]),F(((float[])Program.Get(ship,"_turnRates")!)[2])),
                ["energy"] = F(ship.Energy), ["ammo"] = ship.Ammo, ["fuel"] = F(ship.Fuel),
                ["shield"] = F(ship.ShieldFraction), ["cloak"] = F(ship.Cloaking), ["fraction"] = F(ship.Fraction),
                ["clock"] = D(ship.LastUpdate), ["seen"] = new JsonArray(ship.SeenBySide(0),ship.SeenBySide(1)), ["ore"] = F(ship.Ore)
            });
        }
        var snapshot = new JsonObject {
            ["mineEvents"]=mineEvents.DeepClone(),
            ["mines"]=new JsonArray(mission.Sectors.SelectMany(s=>s.Models.OfType<Mine>()).Select(m=>(JsonNode)new JsonObject { ["id"]=m.Id,["sector"]=m.OwnerSector.Id,["type"]=m.MineType.ExpendableTypeId,["launcher"]=(m.Launcher as Ship)?.Id,["side"]=m.SideId,["position"]=V(m.Position),["fraction"]=F(m.Fraction),["clock"]=D(m.LastUpdate),["born"]=D(m.DeployTime),["expires"]=D(m.TimeExpire),["seen"]=new JsonArray(m.SeenBySide(0),m.SeenBySide(1)),["eye"]=new JsonArray(m.GetCurrentEye(0),m.GetCurrentEye(1)) }).ToArray()),
            ["treasurePending"]=new JsonArray(mission.Sectors.Select(s=>(JsonNode)JsonValue.Create(D(s.PendingTreasures))!).ToArray()),
            ["treasures"]=new JsonArray(mission.Sectors.SelectMany(s=>s.Models.OfType<Treasure>()).Select(t=>(JsonNode)new JsonObject {
                ["id"]=t.Id,["sector"]=t.Data.ClusterId,["payload"]=t.Data.TreasureId,["code"]=(byte)t.Code,["amount"]=t.Amount,
                ["position"]=V(t.Position),["previous"]=V(t.PreviousPosition),["velocity"]=V(t.Velocity),["sweep"]=V(t.CollisionVelocity),
                ["clock"]=D(t.LastUpdate),["created"]=D(t.CreatedAt),["expires"]=D(t.ExpireAt),
                ["seen"]=new JsonArray(t.SeenBySide(0),t.SeenBySide(1)),["eye"]=new JsonArray(t.GetCurrentEye(0),t.GetCurrentEye(1))
            }).ToArray()),
            ["warps"]=new JsonArray(mission.Sectors.SelectMany(s=>s.Warps).Select(s=>(JsonNode)new JsonObject{["id"]=s.Warp.WarpId,["sector"]=s.Warp.ClusterId,["seen"]=new JsonArray(s.SeenBySide(0),s.SeenBySide(1)),["eye"]=new JsonArray(s.GetCurrentEye(0),s.GetCurrentEye(1))}).ToArray()),
            ["research"] = new JsonArray(mission.Sides.Select(s=>(JsonNode)new JsonObject {
                ["side"]=s.Id,["ga"]=new JsonArray(s.GlobalAttributes.ToArray().Select(v=>JsonValue.Create(F(v))).ToArray<JsonNode?>()),
                ["techs"]=new JsonArray(s.DevelopmentTechs.ToBytes().Select(v=>JsonValue.Create(v)).ToArray<JsonNode?>()),
                ["buckets"]=new JsonArray(s.Buckets.Select(b=>(JsonNode)new JsonObject {
                    ["id"]=b.Id,["item"]=b.Development?.DevelopmentId ?? b.DroneType?.DroneTypeId ?? b.StationType?.StationTypeId ?? (short)504,
                    ["kind"]=(int)b.ItemType,["price"]=b.Price,["seconds"]=b.TimeToBuild,["money"]=b.InvestedMoney,["milliseconds"]=b.InvestedMilliseconds,["completed"]=b.Completed
                }).ToArray())
            }).ToArray()),
            ["ships"] = rows, ["shots"] = shots.DeepClone(),
            ["stations"] = new JsonArray(mission.GetStations().Select(s=>(JsonNode)new JsonObject {
                ["seen"]=new JsonArray(s.SeenBySide(0),s.SeenBySide(1)),["eye"]=new JsonArray(s.GetCurrentEye(0),s.GetCurrentEye(1)),["id"]=s.StationId,["type"]=s.Type.StationTypeId,["side"]=s.SideId,["sector"]=s.ClusterId,["armor"]=F(s.ArmorFraction),["shield"]=F(s.ShieldFraction)
            }).ToArray()),
            ["rocks"] = new JsonArray(mission.GetAsteroids().Select(s=>(JsonNode)new JsonObject {
                ["seen"]=new JsonArray(s.SeenBySide(0),s.SeenBySide(1)),["eye"]=new JsonArray(s.GetCurrentEye(0),s.GetCurrentEye(1)),["id"]=s.Data.AsteroidId,["fraction"]=F(s.Fraction),["ore"]=F(s.OreRemaining)
            }).ToArray()),
            ["projectiles"] = mission.Sectors.Sum(s=>s.Models.OfType<Projectile>().Count()),
            ["money"] = new JsonArray(mission.Sides.Select(s=>JsonValue.Create(s.Money)).ToArray<JsonNode?>()),
            ["sideFlags"] = new JsonArray(mission.Sides.Select(s=>(JsonNode)new JsonArray(s.Flags,s.Artifacts)).ToArray())
        };
        if(observeDamage) snapshot["damage"]=damage.DeepClone();
        if(observeKills) snapshot["kills"]=kills.DeepClone();
        return snapshot;
    }
    void AddShip(JsonNode row,double now)
    {
        var core=mission.Core;
                var ship = new Ship(row!["id"]!.GetValue<short>(),core.HullTypes[row["hull"]!.GetValue<short>()],
                    ReadV(row["position"]!),ReadV(row["velocity"]!),Orientation.Identity) { PilotType = row["pilot"]?.GetValue<byte>() ?? 10, IsNpc=(row["pilot"]?.GetValue<byte>() ?? 10)<10 };
                mission.PlaceShip(ship,row["sector"]!.GetValue<short>());
                ship.SideId=row["side"]?.GetValue<short>();
                ship.InitClock(now);
                ship.Ore=row["ore"]?.GetValue<float>() ?? 0;
                foreach (var part in row["parts"]!.AsArray()) ship.MountPart(core.PartTypes[part!.GetValue<short>()],1,0,240);
                if(row["fraction"] is {} fraction) ship.SetFraction(fraction.GetValue<float>());
                if(row["energy"] is {} energy) ship.Energy=energy.GetValue<float>();
                if(row["shield"] is {} shield) ship.SetShieldFraction(shield.GetValue<float>());
                if(row["ammo"] is {} ammo) ship.Ammo=ammo.GetValue<short>();
                if(row["fuel"] is {} fuel) ship.SetFuel(fuel.GetValue<float>());
                if(row["offer"] is JsonArray offer) ship.PendingTreasureOffer=(offer[0]!.GetValue<short>(),offer[1]!.GetValue<short>());
                if(row["flag"] is {} flag) ship.Flag=flag.GetValue<short>();
                ships.Add(ship);
    }
    public static int Run(string path)
    {
        var stdout = Console.Out;
        Console.SetOut(TextWriter.Null);
        try
        {
            var root = JsonNode.Parse(File.ReadAllText(path))!;
            string directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
            var core = StaticCore.Load(IgcReader.ParseFile(Path.Combine(directory,root["core"]!.GetValue<string>())));
            var map = MissionMap.Load(IgcReader.ParseFile(Path.Combine(directory,root["map"]!.GetValue<string>())));
            var probe = new LiveWorldProbe { observeDamage=root["observeDamage"]?.GetValue<bool>() ?? false,observeKills=root["observeKills"]?.GetValue<bool>() ?? false };
            var specs = new List<SideSpec> { new(0,"Gold",0),new(1,"Blue",1) };
            if(root["sideCount"]?.GetValue<int>()==3) specs.Add(new(2,"Green",0));
            var mission = probe.mission = Mission.Assemble(core,map,specs,probe,
                initialTime:0, random:new Random(root["seed"]!.GetValue<int>()), research:new ResearchSettings { InitialMinersPerTeam=0 });
            mission.NativeGotoPlanEnabled=root["nativeGoto"]?.GetValue<bool>() ?? false;
            mission.NativeShipPhasesEnabled=root["nativePhases"]?.GetValue<bool>() ?? false;
            probe.host.GetType().GetProperty("WarpExitRandom",Program.F)!.SetValue(probe.host,mission.Random);
            // Server.Lifecycle.cs:78,923-931: `_rand` and the warp-exit stream
            // are the simulation RNG; the probe pins both to the mission one.
            Program.Set(probe.rules,"_rand",mission.Random);
            Program.Set(probe.rules,"_config",new Allegiance.Server.ServerConfig());
            Program.Set(probe.rules,"_host",probe.host);
            Program.Set(probe.rules,"_missions",new List<Mission>{mission});
            // Server.Lifecycle.cs:959: the host's dock hook is the private
            // OnShipDocked (flag secure + restock); wire the real delegate so
            // DockWithStationEvent raises it exactly like production.
            var docked=typeof(Allegiance.Server.Server).GetMethod("OnShipDocked",BindingFlags.Instance|BindingFlags.NonPublic)!;
            probe.host.GetType().GetField("ShipDocked")!.SetValue(probe.host,
                docked.CreateDelegate(Expression.GetDelegateType(typeof(Ship),typeof(short?),typeof(void)),probe.rules));
            Program.Set(probe.host,"RescueDestination",(Func<Ship,bool>)(ship=>Program.Call(probe.rules,"FindFriendlyStation",ship) is not null));
            mission.Stage = (MissionStage)(root["missionStage"]?.GetValue<int>() ?? 2);
            mission.AllowEmptyTeams=root["allowEmptyTeams"]?.GetValue<bool>() ?? false;
            mission.ApplyStartingMoneyAndInitialPayday(0);
            foreach(var sector in root["inactiveSectors"]?.AsArray() ?? []) mission.Sectors.Single(s=>s.Id==sector!.GetValue<short>()).Active=false;
            if(root["objectCounter"] is {} objectCounter) Program.Set(mission,"_nextObjectId",objectCounter.GetValue<int>());
            foreach (var row in root["ships"]!.AsArray()) probe.AddShip(row!,0);
            probe.SetupWeaponInputs(root,directory);
            if(root["treasureRate"] is {} rate) mission.TreasureParameters=new TreasureParameters { PlayerSectorTreasureRate=rate.GetValue<float>(),NeutralSectorTreasureRate=rate.GetValue<float>() };
            foreach(var row in root["treasures"]?.AsArray() ?? []) {
                var sector=mission.Sectors.Single(s=>s.Id==row!["sector"]!.GetValue<short>());
                var position=ReadV(row!["position"]!);var velocity=ReadV(row["velocity"]!);short id=mission.NextObjectId();
                var data=new DataTreasureIGC([position.X,position.Y,position.Z],[velocity.X,velocity.Y,velocity.Z],row["lifespan"]!.GetValue<float>(),row["time0"]?.GetValue<uint>() ?? 0,id,row["payload"]!.GetValue<short>(),sector.Id,row["amount"]!.GetValue<short>(),(TreasureCode)row["code"]!.GetValue<byte>(),row["createNow"]?.GetValue<bool>() ?? true);
                var treasure=new Treasure(id,sector,data,0,mission);sector.Add(treasure);sector.RefreshTreasureVisibility(treasure);
            }
            foreach(var row in root["mines"]?.AsArray() ?? []) {
                var sector=mission.Sectors.Single(s=>s.Id==row!["sector"]!.GetValue<short>());
                var launcher=row!["launcher"] is {} source ? probe.ships.Single(s=>s.Id==source.GetValue<short>()) : null;
                var mine=new Mine(mission.NextObjectId(),sector,core.MineTypes[row["type"]!.GetValue<short>()],ReadV(row["position"]!),0,launcher);sector.Add(mine);
            }
            foreach (var funding in root["funding"]?.AsArray() ?? []) {
                var side=mission.Sides.Single(s=>s.Id==funding!["side"]!.GetValue<short>());
                side.Buckets.Single(b=>b.Id==funding!["bucket"]!.GetValue<short>()).AddMoney(funding!["money"]!.GetValue<int>());
            }
            foreach (var action in root["actions"]?.AsArray() ?? [])
            {
                switch(action!["kind"]!.GetValue<string>())
                {
                    case "repair":
                        var nanite=probe.ships.Single(s=>s.Id==action["ship"]!.GetValue<short>());
                        short target=action["target"]!.GetValue<short>();
                        if(action["station"]?.GetValue<bool>() ?? false) nanite.SetRepairOrder(null,mission.GetStations().Single(s=>s.StationId==target));
                        else nanite.SetRepairOrder(probe.ships.Single(s=>s.Id==target));
                        break;
                    case "build":
                        var builder=probe.ships.Single(s=>s.Id==action["ship"]!.GetValue<short>());
                        var rock=mission.GetAsteroids().Single(s=>s.Data.AsteroidId==action["rock"]!.GetValue<short>());
                        builder.Sector!.StartBuildingEffect(builder,rock,core.StationTypes[action["type"]!.GetValue<short>()],0);
                        break;
                    default: throw new InvalidDataException("Unknown fixture action");
                }
            }
            if(root["session"]?.GetValue<bool>() ?? false) probe.AttachSessions(root);
            probe.SetupDeath(root);
            probe.SetupTeams(root);
            var output = new JsonArray();
            foreach (var tick in root["ticks"]!.AsArray())
            {
                probe.deathPackets.Clear();
                probe.teamPackets.Clear();
                probe.hitRelay.Clear();
                probe.shots.Clear();
                probe.mineEvents.Clear();
                probe.damage.Clear();
                probe.kills.Clear();
                if(root["session"]?.GetValue<bool>() ?? false) probe.SessionStep(tick!);
                foreach(var row in tick!["spawn"]?.AsArray() ?? []) probe.AddShip(row!,mission.LastUpdate);
                if(root["session"]?.GetValue<bool>() ?? false) probe.SessionPackets(tick!);
                foreach (var control in tick!["controls"]!.AsArray())
                {
                    var ship = probe.ships.Single(s=>s.Id==control!["id"]!.GetValue<short>() && mission.Sectors.Any(sector=>sector.Models.Contains(s)));
                    var values=control!["values"]!.AsArray();
                    ship.Controls=new(values[0]!.GetValue<float>(),values[1]!.GetValue<float>(),values[2]!.GetValue<float>(),values[3]!.GetValue<float>());
                    ship.StateM=control["state"]!.GetValue<int>();
                }
                Program.Set(probe.rules,"_simNow",BitConverter.UInt64BitsToDouble(Convert.ToUInt64(tick!["nowBits"]!.GetValue<string>(),16)));
                mission.Update(BitConverter.UInt64BitsToDouble(Convert.ToUInt64(tick!["nowBits"]!.GetValue<string>(),16)));
                Program.Set(probe.rules,"_simNow",mission.LastUpdate);
                foreach(var sector in mission.Sectors)
                    foreach(var (rescuee,rescuer) in sector.DrainRescues()) Program.Call(probe.rules,"PerformRescue",rescuee,rescuer);
                foreach(var sector in mission.Sectors)
                    foreach(var (rescuee,station) in sector.DrainStationRescues()) Program.Call(probe.rules,"PerformStationRescue",rescuee,station);
                foreach(var sector in mission.Sectors)
                    foreach(var (ship,treasure) in sector.DrainTreasurePickups()) Program.Call(probe.rules,"PerformTreasurePickup",ship,treasure);
                var snapshot=probe.Snapshot();
                if(probe.composeRelay || root["bindingProof"]?.GetValue<bool>()==true) {snapshot["hitRelay"]=probe.hitRelay.DeepClone();snapshot["outputBindings"]=probe.SessionBindings();}
                if(root["session"]?.GetValue<bool>() ?? false) { snapshot["bindings"]=probe.SessionBindings();snapshot["allocator"]=(int)Program.Get(mission,"_nextObjectId")!;snapshot["wire"]=probe.SessionWire((uint)output.Count);snapshot["registry"]=probe.RegistrySnapshot();
                    snapshot["loadouts"]=new JsonArray(probe.ships.Where(s=>mission.Sectors.Any(sec=>sec.Models.Contains(s))).Select(s=>(JsonNode)JsonValue.Create(Program.Hex(new Allegiance.Core.Wire.BuyLoadoutAck {HullId=s.HullType.HullId,Parts=s.ExportInventoryForAck()}.Encode()))!).ToArray());
                    if(probe.composeHostDeath) probe.DeathSnapshot(snapshot);
                    if(probe.composeTeams) probe.TeamsSnapshot(snapshot); }
                output.Add(snapshot);
            }
            probe.deathTransport?.Shutdown();
            stdout.WriteLine(output.ToJsonString());
            return 0;
        }
        finally { Console.SetOut(stdout); }
    }
}
