using System.Buffers.Binary;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Srv=Allegiance.Server.Server;
using Host=Allegiance.Server.ServerHost;
sealed class World:IIgcSite {
 const BindingFlags Flags=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
 public readonly Mission Mission;public readonly Srv Server=new();public readonly Host Host=new(){Transport=new SinkTransport()};
 public readonly List<Ship> Ships=[];public readonly Trace Trace;public readonly CountingRandom Random;
 public readonly Dictionary<short,HullLandingBayGeometry> StationBays=[],CarrierBays=[];
 public readonly Dictionary<short,Station> Stations=[];
 readonly Dictionary<short,bool> peers=[];readonly Dictionary<short,bool> admins=[];
 bool expiresDock;
 public static object? Field(object o,string name)=>o.GetType().GetField(name,Flags)!.GetValue(o);
 public static void Set(object o,string name,object? value)=>o.GetType().GetField(name,Flags)!.SetValue(o,value);
 public static object? Call(object o,string name,params object?[] v)=>o.GetType().GetMethod(name,Flags)!.Invoke(o,v);
 public static float F(JsonElement v)=>BitConverter.UInt32BitsToSingle(v.GetUInt32());
 public static double D(JsonElement v)=>BitConverter.UInt64BitsToDouble(ulong.Parse(v.GetString()!,NumberStyles.HexNumber));
 public static Vector3 V(JsonElement v)=>new(F(v[0]),F(v[1]),F(v[2]));
 static Vector3 Literal(JsonElement v)=>new(v[0].GetSingle(),v[1].GetSingle(),v[2].GetSingle());
 public static HullLandingBayGeometry Bay(JsonElement b)=>new(){Scale=1,CapitalLandSlots=b.GetProperty("capitals").GetInt32(),LandSlots=b.GetProperty("lands").EnumerateArray().Select(slot=>new HullLandSlot(slot.EnumerateArray().Select(p=>new HullLandPlane(Literal(p[0]),Literal(p[1]))).ToArray())).ToArray(),LaunchSlots=b.GetProperty("launches").EnumerateArray().Select(p=>new HullLaunchSlot(Literal(p[0]),Literal(p[1]))).ToArray()};
 public World(JsonElement root,Trace trace,CombatWorld? combat=null){
  Trace=trace;trace.Enabled=false;Random=combat?.SharedRandom??new(root.GetProperty("seed").GetInt32(),trace);
  var records=new List<IgcRecord>();var bytes=new List<byte>();
  void Add(IgcObjectType kind,byte[] b){records.Add(new(kind,b.Length,bytes.Count));bytes.AddRange(b);}
  Add(IgcObjectType.Constants,Convert.FromHexString(root.GetProperty("constants").GetString()!));
  var pod=DataHullTypeIGC.Decode(Convert.FromHexString(root.GetProperty("lifepod").GetString()!));Add(IgcObjectType.HullType,Convert.FromHexString(root.GetProperty("lifepod").GetString()!));
  var civ=new byte[268];for(int k=0;k<25;k++)BinaryPrimitives.WriteSingleLittleEndian(civ.AsSpan(160+4*k),F(root.GetProperty("ga")[k]));BinaryPrimitives.WriteInt16LittleEndian(civ.AsSpan(260),pod.HullId);Add(IgcObjectType.Civilization,civ);
  var partRows=new Dictionary<short,byte[]>();
  foreach(var s in root.GetProperty("ships").EnumerateArray()){
   Add(IgcObjectType.HullType,Convert.FromHexString(s.GetProperty("hull").GetString()!));
   foreach(var p in s.GetProperty("parts").EnumerateArray()){var row=Convert.FromHexString(p.GetProperty("part").GetString()!);partRows[DataPartTypeIGC.Decode(row).PartId]=row;}
  }
  foreach(var row in partRows.Values)Add(IgcObjectType.PartType,row);
  foreach(var p in root.GetProperty("projectiles").EnumerateArray())Add(IgcObjectType.ProjectileType,Convert.FromHexString(p.GetString()!));
  foreach(var s in root.GetProperty("stations").EnumerateArray())Add(IgcObjectType.StationType,Convert.FromHexString(s.GetProperty("type").GetString()!));
  if(root.TryGetProperty("probes",out var probeRows))foreach(var pr in probeRows.EnumerateArray())Add(IgcObjectType.ProbeType,Convert.FromHexString(pr.GetProperty("row").GetString()!));
  var raw=bytes.ToArray();var core=StaticCore.Load(new IgcFile{Wrapper=IgcWrapper.VersionAndDataSize,Version=1,Body=raw,BodyLength=raw.Length,BytesConsumed=raw.Length,Records=records});
  var clusters=new[]{DataClusterIGC.Decode(new byte[92]) with {ClusterId=0,Name="Synthetic home",Active=true},DataClusterIGC.Decode(new byte[92]) with {ClusterId=1,Name="Synthetic remote",Active=true}};
  Mission=combat?.Mission??Mission.Assemble(core,MissionMap.FromLists(clusters,[],[],[]),[new(0,"Amber",0),new(1,"Blue",0)],this,initialTime:1000,random:Random);Mission.Stage=MissionStage.Started;
  Set(Server,"_config",new Allegiance.Server.ServerConfig{LiveSettings=new(){AdminCheats=new(){Enabled=true,AllowNames=root.GetProperty("ships").EnumerateArray().Where(s=>s.GetProperty("admin").GetBoolean()).Select(s=>"seed-"+s.GetProperty("id").GetInt32()).ToList()}}});
  Set(Server,"_missions",new List<Mission>{Mission});Set(Server,"_host",Host);Set(Server,"_rand",Random);Set(Server,"_simNow",1000.0);
  Mission.AllowFriendlyFire=root.TryGetProperty("friendlyFire",out var ff)&&ff.GetBoolean();
  if(root.TryGetProperty("allies",out var allies))foreach(var a in allies.EnumerateArray())Mission.AlliedSidePairs.Add((a[0].GetInt16(),a[1].GetInt16()));
  if(root.TryGetProperty("allyGroups",out var groups))foreach(var g in groups.EnumerateArray()){Mission.Sides.Single(s=>s.Id==g[0].GetInt16()).AllyGroup=7;Mission.Sides.Single(s=>s.Id==g[1].GetInt16()).AllyGroup=7;}
  foreach(var row in root.GetProperty("stations").EnumerateArray()){
   var type=DataStationTypeIGC.Decode(Convert.FromHexString(row.GetProperty("type").GetString()!));var p=V(row.GetProperty("position"));
   var data=DataStationIGC.Decode(new byte[DataStationIGC.Size]) with{StationId=row.GetProperty("id").GetInt16(),StationTypeId=type.StationTypeId,SideId=row.GetProperty("side").GetInt16(),ClusterId=row.GetProperty("sector").GetInt16(),Position=[p.X,p.Y,p.Z],Name="Synthetic base"};
   var st=new Station(data,type);Mission.PlaceStation(st,Mission.Sectors.First(s=>s.Id==data.ClusterId));Stations[st.StationId]=st;
   if(row.GetProperty("geometry").ValueKind!=JsonValueKind.Null)StationBays[st.StationId]=Bay(row.GetProperty("geometry"));
  }
  foreach(var sec in Mission.Sectors){sec.StationLandingBays=new(_=>null);var cache=(Dictionary<(short,string,float),HullLandingBayGeometry?>)Field(sec.StationLandingBays,"_bay")!;foreach(var st in sec.StationRuntimes)if(StationBays.TryGetValue(st.StationId,out var g))cache[(st.Type.StationTypeId,st.Type.ModelName,st.Type.Radius)]=g;}
  foreach(var row in root.GetProperty("ships").EnumerateArray()){
   if(combat is not null){var existing=combat.Ships.Single(s=>s.Id==row.GetProperty("id").GetInt16());Ships.Add(existing);peers[existing.Id]=row.GetProperty("peer").GetBoolean();admins[existing.Id]=row.GetProperty("admin").GetBoolean();continue;}
   var p=row.GetProperty("pose");var o=new Orientation();o.SetBasis(F(p[6]),F(p[7]),F(p[8]),F(p[9]),F(p[10]),F(p[11]),F(p[12]),F(p[13]),F(p[14]));
   var ship=new Ship(row.GetProperty("id").GetInt16(),DataHullTypeIGC.Decode(Convert.FromHexString(row.GetProperty("hull").GetString()!)),new(F(p[0]),F(p[1]),F(p[2])),new(F(p[3]),F(p[4]),F(p[5])),o){SideId=row.GetProperty("side").ValueKind==JsonValueKind.Null?null:row.GetProperty("side").GetInt16()};
   Mission.PlaceShip(ship,Mission.Sectors.First(s=>s.Id==row.GetProperty("sector").GetInt16()));
   ship.InitClock(1000);if(row.GetProperty("station").ValueKind!=JsonValueKind.Null)ship.StationId=row.GetProperty("station").GetInt16();
   foreach(var pr in row.GetProperty("parts").EnumerateArray())ship.MountPart(DataPartTypeIGC.Decode(Convert.FromHexString(pr.GetProperty("part").GetString()!)),pr.GetProperty("amount").GetInt16(),pr.GetProperty("mount").GetByte(),pr.GetProperty("fraction").GetByte());
   for(int k=0;k<3;k++)ship.SetTurnRate(k,F(p[15+k]));
   Ships.Add(ship);peers[ship.Id]=row.GetProperty("peer").GetBoolean();admins[ship.Id]=row.GetProperty("admin").GetBoolean();
  }
  if(root.TryGetProperty("probes",out var initialProbes))foreach(var pr in initialProbes.EnumerateArray()){
   var type=DataProbeTypeIGC.Decode(Convert.FromHexString(pr.GetProperty("row").GetString()!));var sector=Mission.Sectors[0];
   var probe=new Probe(pr.GetProperty("id").GetInt16(),sector,type,V(pr.GetProperty("position")),1000,pr.GetProperty("side").ValueKind==JsonValueKind.Null?null:pr.GetProperty("side").GetInt16(),null);
   sector.Add(probe);
  }
  Server.TestSeedPeers(Ships.Where(s=>peers[s.Id]).Select(s=>(new ConnectionId((uint)s.Id),s,s.Sector!)).ToList());
  if(root.TryGetProperty("carrierBays",out var bays))foreach(var b in bays.EnumerateArray())CarrierBays[b.GetProperty("id").GetInt16()]=Bay(b.GetProperty("geometry"));
  foreach(var sec in Mission.Sectors){sec.LandingBays=new(_=>null);var cache=(Dictionary<string,HullLandingBayGeometry?>)Field(sec.LandingBays,"_bay")!;foreach(var s in Ships)if(CarrierBays.TryGetValue(s.Id,out var g))cache[s.HullType.ModelName]=g;}
  Host.RescueDestination=s=>Call(Server,"FindFriendlyStation",s) is not null;
  Host.AlliedDockRearm=(s,st)=>{Trace.Add("allied",s.Id,st.StationId,0);Call(Server,"OnAlliedDockRearm",s,st);};
  Host.AlliedLifepodDocked=(s,st)=>{Trace.Add("allied",s.Id,st.StationId,1);Call(Server,"OnAlliedLifepodDocked",s,st);};
  Host.ShipDocked=(s,side)=>{Trace.Add("dock",s.Id,s.StationId);if(side!=s.SideId&&Mission.AreSidesFriendly(side,s.SideId))Call(Server,"OnShipDocked",s,side);else if(peers[s.Id])Call(Server,"RestockOnDock",Server.Ships.Single(l=>l.Ship==s));};
  Host.CarrierLanding=(c,l,t)=>Call(Server,"PerformRelaunch",l,c);
#if !PRISTINE
  DockProbe.Membership=(s,station)=>Trace.Add("membership",s.Id,station??-1);
  DockProbe.Passenger=(p,c,added)=>Trace.Add("passenger",p.Id,c.Id,added?1:0);
  DockProbe.Gunner=(w,s)=>Trace.Add("gunner",((Ship)Field(w,"_ship")!).Id,s?.Id??-1,w.MountId);
  DockProbe.Deny=(s,r,target)=>Trace.Add("deny",s.Id,target,r);
#endif
  CapturePackets();trace.Enabled=true;
 }
 public Ship Ship(int id)=>Ships.Single(s=>s.Id==id);
 public Sector Sector(int id=0)=>Mission.Sectors.First(s=>s.Id==id);
 public void LoadoutChangeEvent(IShipIgc ship,IPartIgc? p,LoadoutChange change){var s=(Ship)ship;
  if(change==LoadoutChange.HullChange)Trace.Add("hull",s.Id);
  else if(change==LoadoutChange.Removed)Trace.Add("removed",s.Id);
  else if(change==LoadoutChange.Mounted&&p is MountedPart part){Trace.Add("mounted",s.Id,part.PartId,part.MountId);Trace.Add("mounted-state",s.Id,part.PartId,part.MountId,part.Amount,Trace.F(part.MountedFraction),Trace.D(part.TimeLoaded));}
 }
 public bool RescueShipEvent(IShipIgc pod,IShipIgc? rescuer){if(Trace.Enabled)Trace.Add("rescue-attempt",((Ship)pod).Id,(rescuer as Ship)?.Id??-1);return Host.RescueShipEvent(pod,rescuer);}
 public bool DockWithStationEvent(IShipIgc s,IStationIgc station){bool ok=Host.DockWithStationEvent(s,station);if(!ok)Trace.Add("deny",((Ship)s).Id,((DockStation)station).Station.StationId,"NotAllowed");return ok;}
 public bool ChangeStation(IShipIgc s,IStationIgc? old,IStationIgc? next)=>Host.ChangeStation(s,old,next);
 public bool LandOnCarrierEvent(IShipIgc carrier,IShipIgc lander,float t)=>Host.LandOnCarrierEvent(carrier,lander,t);
 public void KillShipEvent(double now,IShipIgc ship,IModelIgc? launcher,float amount,Vector3 p1,Vector3 p2){Trace.Add("pod-expire",((Ship)ship).Id,Trace.D(now));if(expiresDock&&Call(Server,"FindFriendlyStation",(Ship)ship) is DataStationIGC station)Call(Server,"DockRescueeAtStation",(Ship)ship,Mission,station);}
 public void Apply(JsonElement c){
  double now=c.TryGetProperty("now",out var n)?D(n):1000;Set(Server,"_simNow",now);Set(Mission,"<LastUpdate>k__BackingField",now);
  int id=c.TryGetProperty("id",out var i)?i.GetInt32():-1;var s=id<0?null:Ship(id);int target=c.TryGetProperty("target",out var t)&&t.ValueKind!=JsonValueKind.Null?t.GetInt32():-1;
  switch(c.GetProperty("mode").GetString()){
   case "board":{bool ok=(bool)Call(Server,"PerformBoard",s!,Ship(target))!;if(ok)Trace.Add("board",id,target,s!.TurretId??-1);Trace.Add("result","board",ok?1:0);break;}
   case "leave":{bool ok=(bool)Call(Server,"PerformLeave",s!,Ship(target))!;if(ok)Trace.Add("leave",id,target);else Trace.Add("deny",id,target,Ship(target).StationId is null?"NotDocked":"NotChild");Trace.Add("result","leave",ok?1:0);break;}
   case "promote":{var parent=s!.ParentShip?.Id??-1;bool ok=true;try{s.Promote();}catch(InvalidOperationException){ok=false;Trace.Add("deny",id,id,s.TurretId is null?"Observer":"NotChild");}if(ok)Trace.Add("promote",id,parent);Trace.Add("result","promote",ok?1:0);break;}
   case "dock":if(!s!.Sector!.Stations.Any(st=>st.StationId==target))Trace.Add("deny",id,target,"Missing");Call(s!.Sector!,"ResolveDockCollisionsCore",now,s,Stations[(short)target]);Trace.Add("result","dock",s.StationId==target?1:0);break;
   case "rescue-pairs":Call(Sector(),"ResolveRescueEvents");break;
   case "probe-rescue":Call(Sector(),"ProbeRescuePass",F(c.GetProperty("dt")));break;
   case "station-rescue":Call(Sector(),"ResolveStationRescueEvents");break;
   case "contact":Trace.Add("result","contact",(bool)Call(Sector(),"TryRescueOnContact",s!,Ship(target))!?1:0);break;
   case "begin":((HashSet<Ship>)Field(Sector(),"_shipRescueDone")!).Clear();break;
   case "drain":
    foreach(var p in Sector().DrainRescues()){Trace.Add("rescue",p.Rescuee.Id,p.Rescuer.Id);Call(Server,"PerformRescue",p.Rescuee,p.Rescuer);}
    foreach(var p in Sector().DrainStationRescues()){Trace.Add("rescue",p.Rescuee.Id,-1);Call(Server,"PerformStationRescue",p.Rescuee,p.Station);}break;
   case "eject":{if(s!.ParentShip is null)s.TerminatePartsOnDeath();var attacker=target<0?null:Ship(target);bool ok=(bool)Call(Server,"EjectSurvivor",s,attacker,s.Position,new Vector3(10,20,30))!;if(ok){var packets=EjectPacket(s);Trace.Add("eject",id,Trace.V(s.Position),Trace.V(s.Velocity),Trace.V(packets));}Trace.Add("result","eject",ok?1:0);break;}
   case "oxygen":expiresDock=c.TryGetProperty("dock",out var dock)&&dock.GetBoolean();s!.Update(now);break;
   case "home":Trace.Add("home",id,Call(Server,"FindFriendlyStation",s!) is DataStationIGC home?home.StationId:-1);break;
   case "remove-station":Trace.Add("result","remove-station",Sector(Stations[(short)target].ClusterId).RemoveStation(Stations[(short)target])?1:0);break;
   case "station-state":if(c.TryGetProperty("resolved",out var resolved)&&!resolved.GetBoolean())((List<Station>)Field(Sector(),"_stationRuntimes")!).Remove(Stations[(short)target]);if(c.TryGetProperty("shield",out var stationShield))Set(Stations[(short)target],"<ShieldFraction>k__BackingField",F(stationShield));break;
   case "station-garage":Trace.Add("garage",id,target,Stations[(short)target].InGarage(s!,s!.Position,StationBays[(short)target])?1:0);break;
   case "carrier-garage":Trace.Add("garage",id,target,Ship(target).InGarage(s!,0,CarrierBays[(short)target])?1:0);break;
   case "undock":Call(Server,"UndockShipState",s!,s!.Sector!);break;
   case "relaunch":Trace.Add("landing",id,target);Call(Server,"PerformRelaunch",s!,Ship(target));Trace.Add("relaunch",id,target,CarrierBays.TryGetValue((short)target,out var geom)&&geom.LaunchSlots.Count>0?Ship(target).NextLaunchSlot:-1);break;
   case "set":
    if(c.TryGetProperty("partState",out var partStates))foreach(var row in partStates.EnumerateArray()){var p=s!.Parts.Concat(s.CargoHold.Where(p=>p is not null).Select(p=>p!)).First(p=>p.PartId==row.GetProperty("part").GetInt16());p.MountedFraction=F(row.GetProperty("fraction"));p.TimeLoaded=D(row.GetProperty("loaded"));}
    if(c.TryGetProperty("sector",out var sector))Call(Server,"MoveShipToSector",s!,Sector(sector.GetInt32()),false);
    if(c.TryGetProperty("mission",out var mission))s!.Mission=mission.GetBoolean()?Mission:null;
    if(c.TryGetProperty("station",out var station))s!.StationId=station.ValueKind==JsonValueKind.Null?null:station.GetInt16();
    if(c.TryGetProperty("position",out var setPosition))s!.Position=V(setPosition);if(c.TryGetProperty("velocity",out var v))s!.Velocity=V(v);
    if(c.TryGetProperty("side",out var side))s!.SideId=side.ValueKind==JsonValueKind.Null?null:side.GetInt16();
    if(c.TryGetProperty("lastLaunch",out var ll))s!.LastLaunchTime=D(ll);if(c.TryGetProperty("lastWarp",out var lw))s!.LastWarpTime=D(lw);
    if(c.TryGetProperty("afterburnerActive",out var active))Set(s!,"_afterburnerActive",active.GetBoolean());if(c.TryGetProperty("afterburnerPower",out var power))Set(s!,"_afterburnerPower",F(power));
    if(c.TryGetProperty("fraction",out var f))s!.SetFraction(F(f));if(c.TryGetProperty("shield",out var sh))s!.SetShieldFraction(F(sh));
    if(c.TryGetProperty("energy",out var en))s!.Energy=F(en);if(c.TryGetProperty("ammo",out var am))s!.Ammo=am.GetInt16();if(c.TryGetProperty("fuel",out var fuel))s!.SetFuel(F(fuel));break;
   case "math":DockMath.Run(c,Trace);break;
   case "approach":{
    var bays=c.GetProperty("bays").EnumerateArray().Select(b=>new DockApproach.DockBay(Literal(b[0]),Literal(b[1]))).ToArray();var pos=V(c.GetProperty("position"));var step=DockApproach.DockStation(pos,Vector3.Zero,Orientation.Identity,Vector3.Zero,bays,bays.Length,F(c.GetProperty("distance")),V(c.GetProperty("rest")),30,F(c.GetProperty("yaw")),0,false,c.GetProperty("preference").GetInt32());
    Trace.Add("approach",step.Mask,step.BayIndex,Trace.V(step.Goal),Trace.V(step.Facing));var controls=DockApproach.Steer(step,pos,Orientation.Identity,Vector3.Zero,F(c.GetProperty("distance")));Trace.Add("steer",Trace.F(controls.Yaw),Trace.F(controls.Pitch),Trace.F(controls.Roll),Trace.F(controls.Throttle));break;}
   default:throw new ArgumentException(c.GetProperty("mode").GetString());
  }
 }
 Vector3 ejectForward;
 Vector3 EjectPacket(Ship s)=>ejectForward;
 public void CapturePackets(){Server._testSendCapture=(conn,p)=>{foreach(var msg in Allegiance.Core.Wire.FedPacket.Unpack(p))if(Allegiance.Core.Wire.FedMessageHeader.Read(msg).Fmid==77)ejectForward=Allegiance.Core.Wire.Eject.Decode(msg).Forward;};}
 public void Dump(){
  Trace.Add("rng",Random.Draws);
  foreach(var s in Ships){Trace.Add("ship",s.Id,s.Mission is null?0:1,s.Sector?.Id??-1,s.SideId??-1,s.StationId??-1,s.ParentShip?.Id??-1,s.TurretId??-1,s.HullType.HullId,Trace.V(s.Position),Trace.V(s.Velocity),Trace.O(s.Orientation),Trace.V(new(s.TurnRates[0],s.TurnRates[1],s.TurnRates[2])),Trace.F(s.Controls.Yaw),Trace.F(s.Controls.Pitch),Trace.F(s.Controls.Roll),Trace.F(s.Controls.Throttle),Trace.F(s.Fraction),Trace.F(s.ShieldFraction),Trace.F(s.Energy),(ushort)s.Ammo,Trace.F(s.Fuel),s.StateM,Trace.D(s.LastDockTime),Trace.D(s.LastLaunchTime),Trace.D(s.LastWarpTime),s.LifepodTimeToDie is {} d?Trace.D(d):"none",Trace.D(s.LastUpdate),s.NextLaunchSlot);
   Trace.Add("runtime",s.Id,Trace.F(s.Cloaking),(bool)Field(s,"_cloakEmitterActive")!?1:0,Trace.F((float)Field(s,"_cloakLevel")!),(bool)Field(s,"_afterburnerActive")!?1:0,Trace.F((float)Field(s,"_afterburnerPower")!),Trace.D((double)Field(s,"_timeReloadAmmo")!),Trace.D((double)Field(s,"_timeReloadFuel")!));
   Trace.Add("children",s.Id,string.Join(',',s.ChildShips.Select(c=>c.Id)));
   foreach(var p in s.Parts){Trace.Add("part",s.Id,p.PartId,p.MountId,p.Amount,Trace.F(p.MountedFraction),Trace.D(p.TimeLoaded));if(p.FunctionalWeapon is {} w)Trace.Add("weapon",s.Id,p.MountId,w.Gunner?.Id??-1,Trace.D((double)Field(w,"_nextFire")!),w.Active?1:0,w.FiringShot?1:0,w.FiringBurst?1:0);}
   for(int k=0;k<s.CargoHold.Count;k++)if(s.CargoHold[k] is {} p)Trace.Add("cargo",s.Id,k,p.PartId,p.Amount,Trace.F(p.MountedFraction),Trace.D(p.TimeLoaded));
  }
  foreach(var st in Mission.Sectors.SelectMany(sec=>sec.Stations))Trace.Add("station",st.StationId,st.SideId,st.ClusterId,Field(Stations[st.StationId],"_undockPosition"),Trace.D((double)Field(Stations[st.StationId],"_lastLaunch")!));
  foreach(var sec in Mission.Sectors)Trace.Add("members",sec.Id,string.Join(',',sec.Models.OfType<Ship>().Select(s=>s.Id)));
 }
}
