using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json.Nodes;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Server;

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
    bool observeExports;
    bool observeState;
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
    // RS-H69G2 — the graph-side peer wallets, one per fixture peer ship, held
    // in the production LiveShip records the rules read through LiveOf.
    readonly Dictionary<short, PlayerWallet> wallets = [];
    readonly Dictionary<short, object> lives = [];
    object? peerMap;
    object latch = null!;
    readonly Dictionary<(short Side, short Id, byte Kind), bool> seenBefore = [];
    readonly Allegiance.Server.Server rules = new();
    public void BucketCompleted(IBucketIgc bucket,double now)
    {
        var side=((Bucket)bucket).Side;
        var before=side?.DevelopmentTechs;
        Program.Call(rules,"OnBucketCompleted",bucket,now);
        // Production's CompleteDevelopment calls this host callback through
        // mission.Site as ServerHost. This observer is the IIgcSite, so wire
        // that same concrete owner here (Server.Economy.cs:1138-1140).
        if(side is not null && before is {} previous && previous!=side.DevelopmentTechs)
            Program.Call(host,"UpgradeDrones",side);
    }
    readonly object host = Activator.CreateInstance(typeof(Allegiance.Server.Server).Assembly.GetType("Allegiance.Server.ServerHost")!,nonPublic:true)!;
    public bool RescueShipEvent(IShipIgc ship,IShipIgc? rescuer) => (bool)Program.Call(host,"RescueShipEvent",ship,rescuer)!;
    public bool DockWithStationEvent(IShipIgc ship,IStationIgc station) => (bool)Program.Call(host,"DockWithStationEvent",ship,station)!;
    public bool ChangeStation(IShipIgc ship,IStationIgc? oldStation,IStationIgc? newStation)
        => (bool)Program.Call(host,"ChangeStation",ship,oldStation,newStation)!;
    public void BuildStation(IAsteroidIgc asteroid,ISideIgc side,IStationTypeIgc type,double now,bool[] seen)
        => Program.Call(host,"BuildStation",asteroid,side,type,now,seen);
    public bool HitTreasureEvent(double now,IShipIgc ship,ITreasureIgc treasure) => (bool)Program.Call(host,"HitTreasureEvent",now,ship,treasure)!;
    public void HitWarpEvent(IShipIgc ship,IWarpIgc warp) => Program.Call(host,"HitWarpEvent",ship,warp);
    // Server.Lifecycle.cs:1008-1009,1579-1599 — the NPC ripcord request,
    // continuation test and teleport all go through the same production host.
    public void RequestRipcord(IShipIgc ship,IClusterIgc cluster) => Program.Call(rules,"OnNpcRequestRipcord",(Ship)ship,(Sector)cluster);
    public bool ContinueRipcord(IShipIgc ship,IModelIgc? model) => (bool)Program.Call(host,"ContinueRipcord",ship,model)!;
    public bool UseRipcord(IShipIgc ship,IModelIgc? model) => (bool)Program.Call(host,"UseRipcord",ship,model)!;
    static uint F(float value) => BitConverter.SingleToUInt32Bits(value);
    static string D(double value) => $"{BitConverter.DoubleToUInt64Bits(value):x16}";
    static JsonArray V(Vector3 value) => new(F(value.X), F(value.Y), F(value.Z));
    static Vector3 ReadV(JsonNode node) => new(node[0]!.GetValue<float>(),node[1]!.GetValue<float>(),node[2]!.GetValue<float>());
    public void ProjectileCreatedEvent(Projectile projectile)
    {
        var ship = (Ship)projectile.Launcher!;
        if(projectile.OriginProbe is {} probe) {
            shots.Add(new JsonObject { ["id"]=projectile.Id,["ship"]=ship.Id,["part"]=projectile.SourcePartId,["mount"]=0,
                ["born"]=D(projectile.LastUpdate),["scheduled"]=D((double)Program.Get(probe,"_nextFire")!),["position"]=V(projectile.Position),["velocity"]=V(projectile.Velocity),["lifespan"]=F(projectile.InitialLifespan) });
            return;
        }
        var weapon = ship.Weapons.Single(w => w.SourcePartId == projectile.SourcePartId);
        shots.Add(new JsonObject {
            ["id"]=projectile.Id,["ship"] = ship.Id, ["part"] = projectile.SourcePartId, ["mount"] = weapon.MountId,
            ["born"] = D(projectile.LastUpdate), ["scheduled"] = D((double)Program.Get(weapon,"_nextFire")!),
            ["position"] = V(projectile.Position), ["velocity"] = V(projectile.Velocity), ["lifespan"] = F(projectile.InitialLifespan)
        });
    }
    /// One production `LiveShip` per fixture peer ship, in the real
    /// `_peerShips` map (`Server.Lifecycle.cs:44`), so `LiveOf`,
    /// `RestockOnDock` and `PerformBoard`'s player gate read the same record.
    void RegisterPeer(Ship ship)
    {
        var wallet = new PlayerWallet();
        wallets[ship.Id] = wallet;
        var liveType = typeof(Allegiance.Server.Server).GetNestedType("LiveShip", Program.F)!;
        if (peerMap is null)
        {
            var mapType = typeof(Dictionary<,>).MakeGenericType(typeof(ConnectionId), liveType);
            peerMap = Activator.CreateInstance(mapType)!;
            Program.Set(rules, "_peerShips", peerMap);
        }
        var live = Activator.CreateInstance(liveType, ship, ship.Sector, new PlayerScore(), wallet, 0.0, 0u)!;
        lives[ship.Id] = live;
        peerMap!.GetType().GetMethod("Add")!.Invoke(peerMap,
            [new ConnectionId(unchecked((uint)(9000 + ship.Id))), live]);
    }

    /// The host discovery latch (`Server/DiscoveryLatch.cs`) applied to the
    /// sweep's own rise edges — `SweepCrossSideDiscoveryExports`' loop.
    void CaptureSeen()
    {
        seenBefore.Clear();
        foreach (var sector in mission.Sectors)
        {
            foreach (var model in sector.Models.OfType<ISideVisible>())
                foreach (var side in mission.Sides)
                    seenBefore[(side.Id, ((Model)model).Id, KindOf(model))] = model.SeenBySide(side.Id);
            foreach (var station in sector.StationRuntimes)
                foreach (var side in mission.Sides)
                    seenBefore[(side.Id, station.StationId, 1)] = station.SeenBySide(side.Id);
            foreach (var warp in sector.Warps)
                foreach (var side in mission.Sides)
                    seenBefore[(side.Id, warp.Warp.WarpId, 7)] = warp.SeenBySide(side.Id);
            foreach (var rock in sector.Mineable)
                foreach (var side in mission.Sides)
                    seenBefore[(side.Id, rock.Data.AsteroidId, 5)] = rock.SeenBySide(side.Id);
        }
    }
    static byte KindOf(object model) => model switch
    {
        Ship => 0,
        Allegiance.Core.Sim.Mine => 3,
        Allegiance.Core.Sim.Probe => 4,
        Treasure => 8,
        _ => 0,
    };
    void LatchRises()
    {
        var add = latch.GetType().GetMethod("Add", Program.F)!;
        foreach (var sector in mission.Sectors)
        {
            foreach (var model in sector.Models.OfType<ISideVisible>())
                foreach (var side in mission.Sides)
                    Rise(add, side.Id, ((Model)model).Id, KindOf(model), model.SeenBySide(side.Id));
            foreach (var station in sector.StationRuntimes)
                foreach (var side in mission.Sides)
                    Rise(add, side.Id, station.StationId, 1, station.SeenBySide(side.Id));
            foreach (var warp in sector.Warps)
                foreach (var side in mission.Sides)
                    Rise(add, side.Id, warp.Warp.WarpId, 7, warp.SeenBySide(side.Id));
            foreach (var rock in sector.Mineable)
                foreach (var side in mission.Sides)
                    Rise(add, side.Id, rock.Data.AsteroidId, 5, rock.SeenBySide(side.Id));
        }
    }
    void Rise(System.Reflection.MethodInfo add, short side, short id, byte kind, bool seen)
    {
        var key = (side, id, kind);
        seenBefore.TryGetValue(key, out var before);
        if (!seen || before) return;
        if (Environment.GetEnvironmentVariable("LIVE_LATCH_DEBUG") == "1") Console.Error.WriteLine($"[latch] side={side} id={id} kind={kind}");
        add.Invoke(latch, [((ConnectionId: new ConnectionId(unchecked((uint)side)), Kind: kind, Id: id))]);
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
                ["clock"] = D(ship.LastUpdate), ["seen"] = new JsonArray(ship.SeenBySide(0),ship.SeenBySide(1)), ["ore"] = F(ship.Ore),
                ["wallet"] = StoredWallet(ship),
                ["parent"] = ship.ParentShip?.Id,
                ["turret"] = ship.TurretId,
                ["gettingAmmo"] = (bool)Program.Get(ship, "_isGettingAmmo")!,
                ["state"] = observeState ? ship.StateM : 0,
                ["ripcord"] = observeState ? ship.RipcordModel?.ClusterId : null,
                ["plan"] = ship.PlanTarget?.StationId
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
            ["baseCaptures"] = new JsonArray(mission.Sides.Select(s=>JsonValue.Create(F(s.BaseCaptures))).ToArray<JsonNode?>()),
            ["sideFlags"] = new JsonArray(mission.Sides.Select(s=>(JsonNode)new JsonArray(s.Flags,s.Artifacts)).ToArray())
        };
        if(observeExports)
        {
            snapshot["exports"]=(int)latch.GetType().GetProperty("Count", Program.F)!.GetValue(latch)!;
            snapshot["exportObjects"]=(int)latch.GetType().GetProperty("ObjectCount", Program.F)!.GetValue(latch)!;
        }
        if(observeDamage) snapshot["damage"]=damage.DeepClone();
        if(observeKills) snapshot["kills"]=kills.DeepClone();
        return snapshot;
    }
    void AddShip(JsonNode row,double now)
    {
        var core=mission.Core;
                var ship = new Ship(row!["id"]!.GetValue<short>(),core.HullTypes[row["hull"]!.GetValue<short>()],
                    ReadV(row["position"]!),ReadV(row["velocity"]!),Orientation.Identity) { PilotType = row["pilot"]?.GetValue<byte>() ?? 10, IsNpc=(row["pilot"]?.GetValue<byte>() ?? 10)<10, DroneTypeId=row["drone"]?.GetValue<short>() ?? -1 };
                mission.PlaceShip(ship,row["sector"]!.GetValue<short>());
                ship.SideId=row["side"]?.GetValue<short>();
                if(row["name"] is {} name)ship.Name=name.GetValue<string>();
                ship.InitClock(now);
                ship.Ore=row["ore"]?.GetValue<float>() ?? 0;
                foreach (var part in row["parts"]!.AsArray())
                    if(part is JsonArray mounted) ship.MountPart(ResolvePart(mounted[0]!.GetValue<short>()),1,mounted[1]!.GetValue<byte>(),240);
                    else ship.MountPart(ResolvePart(part!.GetValue<short>()),1,0,240);
                MountInventory(ship,row);
                if(row["fraction"] is {} fraction) ship.SetFraction(fraction.GetValue<float>());
                if(row["energy"] is {} energy) ship.Energy=energy.GetValue<float>();
                if(row["shield"] is {} shield) ship.SetShieldFraction(shield.GetValue<float>());
                if(row["ammo"] is {} ammo) ship.Ammo=ammo.GetValue<short>();
                if(row["fuel"] is {} fuel) ship.SetFuel(fuel.GetValue<float>());
                if(row["offer"] is JsonArray offer) ship.PendingTreasureOffer=(offer[0]!.GetValue<short>(),offer[1]!.GetValue<short>());
                if(row["flag"] is {} flag) ship.Flag=flag.GetValue<short>();
                ships.Add(ship);
                if(row["station"] is {} station)ship.StationId=station.GetValue<short>();
                if((row["wallet"] is {} money || (row["peer"]?.GetValue<bool>() ?? false)))
                {
                    RegisterPeer(ship);
                    if(row["wallet"] is {} amount) wallets[ship.Id].Money=amount.GetValue<int>();
                }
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
            var probe = new LiveWorldProbe { observeDamage=root["observeDamage"]?.GetValue<bool>() ?? false,observeKills=root["observeKills"]?.GetValue<bool>() ?? false,observeExports=root["observeExports"]?.GetValue<bool>() ?? false,observeState=root["observeState"]?.GetValue<bool>() ?? false };
            var specs = new List<SideSpec> { new(0,"Gold",0),new(1,"Blue",1) };
            if(root["sideCount"]?.GetValue<int>()==3) specs.Add(new(2,"Green",0));
            var mission = probe.mission = Mission.Assemble(core,map,specs,probe,
                initialTime:0, random:new Random(root["seed"]!.GetValue<int>()), research:new ResearchSettings { InitialMinersPerTeam=root["initialMiners"]?.GetValue<int>() ?? 0 });
            mission.NativeGotoPlanEnabled=root["nativeGoto"]?.GetValue<bool>() ?? false;
            mission.NativeShipPhasesEnabled=root["nativePhases"]?.GetValue<bool>() ?? false;
            probe.host.GetType().GetProperty("WarpExitRandom",Program.F)!.SetValue(probe.host,mission.Random);
            // Server.Lifecycle.cs:78,923-931: `_rand` and the warp-exit stream
            // are the simulation RNG; the probe pins both to the mission one.
            // Server.BroadcastTestSeams.cs:186 — the shipped test send sink, so
            // per-peer notifies raised by production host methods (dock, flag,
            // capture) are captured instead of reaching an absent transport.
            Program.Set(probe.rules,"_testSendCapture",(Action<ConnectionId,byte[]>)((_,_)=>{ }));
            // The real host methods raise per-peer notifies; absorb them.
            probe.host.GetType().GetProperty("Transport", Program.F)!.SetValue(probe.host, new NullTransport());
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
            // Server.Lifecycle.cs:962,1001,1008 — the real host hooks the graph
            // composes: carrier relaunch, station capture and the NPC ripcord.
            Program.Set(probe.host,"CarrierLanding",(Action<Ship,Ship,float>)((carrier,lander,_)=>Program.Call(probe.rules,"PerformRelaunch",lander,carrier)));
            Program.Set(probe.host,"StationCaptured",(Action<Ship,Station>)((ship,station)=>Program.Call(probe.rules,"BroadcastStationCapture",ship,station)));
            Program.Set(probe.host,"RipcordUsed",(Action<Ship,Model>)((ship,_)=>Program.Call(probe.rules,"PerformRipcordTeleport",ship)));
            Program.Set(probe.host,"RequestRipcordReceived",(Action<Ship,Sector?>)((ship,sector)=>Program.Call(probe.rules,"OnNpcRequestRipcord",ship,sector)));
            probe.latch = Activator.CreateInstance(typeof(Allegiance.Server.Server).Assembly.GetType("Allegiance.Server.DiscoveryLatch")!)!;
            // CHANGE_ALLIANCE's real group write (FedSrv/fsmission.cpp:5638-5811,
            // Side.AllyGroup) plus the explicit host/test pair override.
            foreach(var pair in root["alliances"]?.AsArray() ?? [])
            {
                mission.AlliedSidePairs.Add((pair![0]!.GetValue<short>(),pair[1]!.GetValue<short>()));
                foreach(var side in mission.Sides.Where(s=>s.Id==pair![0]!.GetValue<short>()||s.Id==pair[1]!.GetValue<short>()))
                    side.AllyGroup=0;
            }
            mission.AllowAlliedViz = root["alliedViz"]?.GetValue<bool>() ?? false;
            mission.NpcWingmanAmmoResupply = root["npcResupply"]?.GetValue<bool>() ?? false;
            mission.Stage = (MissionStage)(root["missionStage"]?.GetValue<int>() ?? 2);
            mission.AllowEmptyTeams=root["allowEmptyTeams"]?.GetValue<bool>() ?? false;
            mission.ApplyStartingMoneyAndInitialPayday(0);
            if(root["initialMiners"] is not null)
            {
                probe.SetupProduction(root);
                Program.Call(probe.rules,"SpawnInitialMiners",mission);
                probe.ProductionObserved();
            }
            foreach(var sector in root["inactiveSectors"]?.AsArray() ?? []) mission.Sectors.Single(s=>s.Id==sector!.GetValue<short>()).Active=false;
            if(root["objectCounter"] is {} objectCounter) Program.Set(mission,"_nextObjectId",objectCounter.GetValue<int>());
            foreach (var row in root["ships"]!.AsArray()) probe.AddShip(row!,0);
            probe.observeLaunchers=root["observeLaunchers"]?.GetValue<bool>() ?? false;
            probe.observeMissileSources=root["observeMissileSources"]?.GetValue<bool>() ?? false;
            probe.SetupLauncherGeometry(root,directory);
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
                    case "board":
                        var boarder=probe.ships.Single(s=>s.Id==action["ship"]!.GetValue<short>());
                        var boardCarrier=probe.ships.Single(s=>s.Id==action["carrier"]!.GetValue<short>());
                        if(!(bool)Program.Call(probe.rules,"PerformBoard",boarder,boardCarrier)!) throw new InvalidDataException("board refused");
                        break;
                    case "dock":
                        // The real dock callback: ServerHost.DockWithStationEvent
                        // (ChangeStation + OnShipDocked's restock/flag legs).
                        var docker=probe.ships.Single(s=>s.Id==action["ship"]!.GetValue<short>());
                        var dockStation=new DockStation(mission.GetStations().Single(s=>s.StationId==action["station"]!.GetValue<short>()).Data);
                        if(!(bool)Program.Call(probe.host,"DockWithStationEvent",docker,dockStation)!) throw new InvalidDataException("dock refused");
                        break;
                    case "capture":
                        var captor=probe.ships.Single(s=>s.Id==action["ship"]!.GetValue<short>());
                        var capturedStation=mission.GetStations().Single(s=>s.StationId==action["station"]!.GetValue<short>());
                        Program.Call(probe.host,"CaptureStationEvent",captor,capturedStation);
                        break;
                    case "relaunch":
                        var lander=probe.ships.Single(s=>s.Id==action["lander"]!.GetValue<short>());
                        var carrier=probe.ships.Single(s=>s.Id==action["carrier"]!.GetValue<short>());
                        Program.Call(probe.rules,"PerformRelaunch",lander,carrier);
                        break;
                    case "resupply":
                        var resupplied=probe.ships.Single(s=>s.Id==action["ship"]!.GetValue<short>());
                        Program.Call(resupplied,"TryStartAmmoResupply",mission.LastUpdate);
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
            probe.SetupPeerEconomy(root);
            if(root["initialMiners"] is null)probe.SetupProduction(root);
            probe.ApplyProductionFunding(root);
            probe.SetupNpcPolicies(root);
            probe.SetupTeams(root);
            probe.SetupCommands(root);
            probe.SetupPeriodic(root);
            var output = new JsonArray();
            foreach (var tick in root["ticks"]!.AsArray())
            {
                if(probe.startedTeams) Program.Set(probe.rules,"_loopIterations",(long)output.Count);
                probe.deathPackets.Clear();
                probe.economyPackets.Clear();
                probe.productionPackets.Clear();
                probe.automationPackets.Clear();
                probe.teamPackets.Clear();
                probe.sidePackets.Clear();
                probe.commandPackets.Clear();
                probe.hitRelay.Clear();
                probe.shots.Clear();
                probe.mineEvents.Clear();
                probe.damage.Clear();
                probe.kills.Clear();
                if(root["session"]?.GetValue<bool>() ?? false) probe.SessionStep(tick!);
                probe.FixturePeerConnections(tick!);
                foreach(var row in tick!["spawn"]?.AsArray() ?? []) probe.AddShip(row!,mission.LastUpdate);
                if(root["session"]?.GetValue<bool>() ?? false) probe.SessionPackets(tick!);
                probe.ApplyProductionFunding(tick!);
                foreach (var control in tick!["controls"]!.AsArray())
                {
                    var ship = probe.ships.Single(s=>s.Id==control!["id"]!.GetValue<short>() && mission.Sectors.Any(sector=>sector.Models.Contains(s)));
                    var values=control!["values"]!.AsArray();
                    ship.Controls=new(values[0]!.GetValue<float>(),values[1]!.GetValue<float>(),values[2]!.GetValue<float>(),values[3]!.GetValue<float>());
                    ship.StateM=control["state"]!.GetValue<int>();
                }
                if(probe.observeLaunchers && tick!["objectCounter"] is {} counter) Program.Set(mission,"_nextObjectId",counter.GetValue<int>());
                probe.InventoryStep(tick!);
                probe.ArmamentStep(tick!);
                probe.EconomyHostActions(tick!);
                Program.Set(probe.rules,"_simNow",BitConverter.UInt64BitsToDouble(Convert.ToUInt64(tick!["nowBits"]!.GetValue<string>(),16)));
                probe.CaptureSeen();
                mission.Update(BitConverter.UInt64BitsToDouble(Convert.ToUInt64(tick!["nowBits"]!.GetValue<string>(),16)));
                probe.LatchRises();
                probe.ProductionObserved();
                Program.Set(probe.rules,"_simNow",mission.LastUpdate);
                foreach(var sector in mission.Sectors)
                    foreach(var (rescuee,rescuer) in sector.DrainRescues()) Program.Call(probe.rules,"PerformRescue",rescuee,rescuer);
                foreach(var sector in mission.Sectors)
                    foreach(var (rescuee,station) in sector.DrainStationRescues()) Program.Call(probe.rules,"PerformStationRescue",rescuee,station);
                foreach(var sector in mission.Sectors)
                    foreach(var (ship,treasure) in sector.DrainTreasurePickups()) Program.Call(probe.rules,"PerformTreasurePickup",ship,treasure);
                probe.RecognizeFixtureTreasures(tick);
                if(root["automation"]?.GetValue<bool>() ?? false)Program.Call(probe.rules,"RunNpcAutoLaunch",mission.LastUpdate);
                var snapshot=probe.Snapshot();
                if(root["observeTravel"]?.GetValue<bool>() ?? false)
                    snapshot["travelState"]=new JsonArray(probe.ships.Where(s=>s.IsNpc && mission.Sectors.Any(sec=>sec.Models.Contains(s))).Select(s=>(JsonNode)new JsonObject {
                        ["ship"]=s.Id,["goto"]=s.GotoWaypoint is { } g ? new JsonObject {
                            ["cluster"]=g.ClusterId,["kind"]=(int)g.Kind,["position"]=V(g.Position) } : null,
                        ["behaviour"]=s.WingmanBehaviour,["cooldown"]=(int)Program.Get(s,"_wingmanCheckCooldown")!
                    }).ToArray());
                if(root["observePickup"]?.GetValue<bool>() ?? false)
                    snapshot["pickupState"]=new JsonArray(probe.ships.Where(s=>mission.Sectors.Any(sec=>sec.Models.Contains(s))).Select(s=>(JsonNode)new JsonObject { ["ship"]=s.Id,["target"]=s.PickupTarget?.Id }).ToArray());
                if(probe.composeCommands) snapshot["commandPackets"]=probe.commandPackets.DeepClone();
                if(probe.composeAutomation) {
                    snapshot["automationPackets"]=probe.automationPackets.DeepClone();
                    snapshot["automationState"]=new JsonArray(probe.ships.Where(s=>s.IsNpc && mission.Sectors.Any(sec=>sec.Models.Contains(s))).Select(s=>(JsonNode)new JsonObject {
                        ["ship"]=s.Id,["attack"]=s.AttackTarget?.Id,["acceptedAttack"]=(Program.Get(s,"_acceptedWingmanAttackTarget") as Ship)?.Id,["stay"]=s.StayDocked
                    }).ToArray());
                }
                if(probe.composePeerEconomy)probe.PeerEconomySnapshot(snapshot);
                if(probe.observeProduction)probe.ProductionSnapshot(snapshot);
                if(probe.observeLaunchers) probe.LauncherSnapshot(snapshot);
                if(probe.composeRelay || root["bindingProof"]?.GetValue<bool>()==true) {snapshot["hitRelay"]=probe.hitRelay.DeepClone();snapshot["outputBindings"]=probe.SessionBindings();}
                if(root["session"]?.GetValue<bool>() ?? false) { snapshot["bindings"]=probe.SessionBindings();snapshot["allocator"]=(int)Program.Get(mission,"_nextObjectId")!;snapshot["wire"]=probe.SessionWire((uint)output.Count);snapshot["registry"]=probe.RegistrySnapshot();
                    snapshot["loadouts"]=new JsonArray(probe.ships.Where(s=>mission.Sectors.Any(sec=>sec.Models.Contains(s))).Select(s=>(JsonNode)JsonValue.Create(Program.Hex(new Allegiance.Core.Wire.BuyLoadoutAck {HullId=s.HullType.HullId,Parts=s.ExportInventoryForAck()}.Encode()))!).ToArray());
                    if(probe.composeHostDeath) probe.DeathSnapshot(snapshot);
                    if(probe.composeTeams) probe.TeamsSnapshot(snapshot); }
                if(probe.composePeriodic) snapshot["periodic"]=probe.PeriodicSnapshot((uint)output.Count);
                output.Add(snapshot);
            }
            probe.deathTransport?.Shutdown();
            stdout.WriteLine(output.ToJsonString());
            return 0;
        }
        finally { Console.SetOut(stdout); }
    }
}
