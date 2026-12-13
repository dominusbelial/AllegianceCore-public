// RS-H46B support-jobs differential world. Drives the PRISTINE production C#
// (Ship.NpcUpdates.cs, Ship.cs repair/resupply/pickup/credit sections,
// DroneChatterCue.cs, Server.Docking.cs retask) over a scripted tape through
// public members and reflection — no source is instrumented, so this runner
// IS the pristine control. Private state is read/written by field name only
// where no public seam exists (the RS-H43/H45 World pattern).
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;

sealed partial class World:IIgcSite {
 const BindingFlags Flags=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
 public readonly Mission Mission;
 public readonly List<Ship> Ships=[];
 public readonly Trace Trace;public readonly CountingRandom Random;
 public readonly Dictionary<short,Station> Stations=[];
 readonly HashSet<short> watch=[];
 readonly List<ResolvedWarp> warps=[];
 public static object? Field(object o,string name)=>o.GetType().GetField(name,Flags)!.GetValue(o);
 public static void Set(object o,string name,object? value)=>o.GetType().GetField(name,Flags)!.SetValue(o,value);
 public static object? Call(object o,string name,params object?[] v)=>o.GetType().GetMethod(name,Flags)!.Invoke(o,v);
 public static float F(JsonElement v)=>BitConverter.UInt32BitsToSingle(v.GetUInt32());
 public static double D(JsonElement v)=>BitConverter.UInt64BitsToDouble(ulong.Parse(v.GetString()!,NumberStyles.HexNumber));
 public static Vector3 V(JsonElement v)=>new(F(v[0]),F(v[1]),F(v[2]));
 static Vector3 Literal(JsonElement v)=>new(v[0].GetSingle(),v[1].GetSingle(),v[2].GetSingle());
 public World(JsonElement root,Trace trace){
  Trace=trace;trace.Enabled=false;Random=new(root.GetProperty("seed").GetInt32(),trace);
  var records=new List<IgcRecord>();var bytes=new List<byte>();
  void Add(IgcObjectType kind,byte[] b){records.Add(new(kind,b.Length,bytes.Count));bytes.AddRange(b);}
  Add(IgcObjectType.Constants,Convert.FromHexString(root.GetProperty("constants").GetString()!));
  Add(IgcObjectType.HullType,Convert.FromHexString(root.GetProperty("lifepod").GetString()!));
  var civ=new byte[268];for(int k=0;k<25;k++)System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(civ.AsSpan(160+4*k),F(root.GetProperty("ga")[k]));
  Add(IgcObjectType.Civilization,civ);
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
  var count=root.TryGetProperty("sectorCount",out var sc)?sc.GetInt32():2;
  var clusters=Enumerable.Range(0,count).Select(i=>DataClusterIGC.Decode(new byte[92])with{ClusterId=(short)i,Name="Synthetic sector",Active=true}).ToArray();
  Mission=Mission.Assemble(core,MissionMap.FromLists(clusters,[],[],[]),[new(0,"Amber",0),new(1,"Blue",0)],this,initialTime:1000,random:Random);
  Mission.Stage=MissionStage.Started;
  Mission.NpcWingmanAmmoResupply=root.TryGetProperty("supportResupply",out var sr)&&sr.GetBoolean();
  if(root.TryGetProperty("watch",out var watchIds))foreach(var id in watchIds.EnumerateArray())watch.Add(id.GetInt16());
  foreach(var row in root.GetProperty("stations").EnumerateArray()){
   var type=DataStationTypeIGC.Decode(Convert.FromHexString(row.GetProperty("type").GetString()!));var p=V(row.GetProperty("position"));
   var data=DataStationIGC.Decode(new byte[DataStationIGC.Size])with{StationId=row.GetProperty("id").GetInt16(),StationTypeId=type.StationTypeId,SideId=row.GetProperty("side").GetInt16(),ClusterId=row.GetProperty("sector").GetInt16(),Position=[p.X,p.Y,p.Z],Name="Synthetic base"};
   var st=new Station(data,type);Mission.PlaceStation(st,Sector(data.ClusterId));Stations[st.StationId]=st;
  }
  foreach(var row in root.GetProperty("ships").EnumerateArray()){
   var p=row.GetProperty("pose");var o=new Orientation();o.SetBasis(F(p[6]),F(p[7]),F(p[8]),F(p[9]),F(p[10]),F(p[11]),F(p[12]),F(p[13]),F(p[14]));
   var ship=new Ship(row.GetProperty("id").GetInt16(),DataHullTypeIGC.Decode(Convert.FromHexString(row.GetProperty("hull").GetString()!)),new(F(p[0]),F(p[1]),F(p[2])),new(F(p[3]),F(p[4]),F(p[5])),o){
    SideId=row.GetProperty("side").ValueKind==JsonValueKind.Null?null:row.GetProperty("side").GetInt16(),
    IsNpc=row.TryGetProperty("npc",out var npc)&&npc.GetBoolean(),
    PilotType=row.TryGetProperty("pilot",out var pilot)?pilot.GetByte():(byte)10};
   Mission.PlaceShip(ship,Sector(row.GetProperty("sector").GetInt16()));
   ship.InitClock(1000);
   if(row.GetProperty("station").ValueKind!=JsonValueKind.Null)ship.StationId=row.GetProperty("station").GetInt16();
   foreach(var pr in row.GetProperty("parts").EnumerateArray())ship.MountPart(DataPartTypeIGC.Decode(Convert.FromHexString(pr.GetProperty("part").GetString()!)),pr.GetProperty("amount").GetInt16(),pr.GetProperty("mount").GetByte(),pr.GetProperty("fraction").GetByte());
   for(int k=0;k<3;k++)ship.SetTurnRate(k,F(p[15+k]));
   Ships.Add(ship);
  }
  if(root.TryGetProperty("probes",out var initialProbes))foreach(var pr in initialProbes.EnumerateArray()){
   var type=DataProbeTypeIGC.Decode(Convert.FromHexString(pr.GetProperty("row").GetString()!));var sector=Sector(pr.TryGetProperty("sector",out var ps)?ps.GetInt16():0);
   var probe=new Probe(pr.GetProperty("id").GetInt16(),sector,type,V(pr.GetProperty("position")),1000,pr.GetProperty("side").ValueKind==JsonValueKind.Null?null:pr.GetProperty("side").GetInt16(),null);
   sector.Add(probe);
  }
  if(root.TryGetProperty("orderRocks",out var rocks))foreach(var r in rocks.EnumerateArray()){
   var p=V(r.GetProperty("position"));var data=DataAsteroidIGC.Decode(new byte[144])with{AsteroidId=r.GetProperty("id").GetInt16(),ClusterId=r.GetProperty("sector").GetInt16(),Position=[p.X,p.Y,p.Z],Radius=r.GetProperty("radius").GetInt16(),Signature=1,AabmCapabilities=r.GetProperty("mask").GetInt16(),HitPoints=100,Ore=100,OreMax=100};
   Mission.PlaceAsteroid(new Asteroid(data),Sector(data.ClusterId));
  }
  if(root.TryGetProperty("warps",out var rows)){
   var data=rows.EnumerateArray().Select(row=>DataWarpIGC.Decode(new byte[108])with{WarpId=row.GetProperty("id").GetInt16(),DestinationId=row.GetProperty("partner").GetInt16(),ClusterId=row.GetProperty("sector").GetInt16(),Position=row.GetProperty("position").ValueKind==JsonValueKind.Null?null!:new[]{F(row.GetProperty("position")[0]),F(row.GetProperty("position")[1]),F(row.GetProperty("position")[2])},Forward=new[]{F(row.GetProperty("forward")[0]),F(row.GetProperty("forward")[1]),F(row.GetProperty("forward")[2])},Radius=row.GetProperty("radius").GetInt16(),MassLimit=F(row.GetProperty("mass")),Name="Synthetic gate"}).ToArray();
   foreach(var (row,w)in rows.EnumerateArray().Zip(data)){
    Sector? dest=row.GetProperty("destination").ValueKind==JsonValueKind.Null?null:Sector(row.GetProperty("destination").GetInt32());
    var rw=new ResolvedWarp(w,dest);warps.Add(rw);Call(Sector(w.ClusterId),"AttachWarp",rw);Mission.AddWarp(rw);
   }
  }
  InitExtra(root);
  trace.Enabled=true;
  // Setup-time draws (mission assembly) are not support-job draws; the
  // differential compares per-tick draw counts from here on.
  Random.Draws=0;
 }
 public Ship Ship(int id)=>Ships.Single(s=>s.Id==id);
 public Sector Sector(int id)=>Mission.Sectors.First(s=>s.Id==id);
 // The chat seam: SendDroneChat routes here (Ship.cs:8782-8785).
 public void DroneChatEvent(Ship ship,short sideId,short soundId,string text)=>Trace.Add("chat",ship.Id,sideId,soundId,text);
 Model? Target(JsonElement c){
  if(!c.TryGetProperty("target",out var t)||t.ValueKind==JsonValueKind.Null)return null;
  short id=t.GetProperty("id").GetInt16();var type=(IgcObjectType)t.GetProperty("type").GetInt32();
  if(type==IgcObjectType.Ship)return Ship(id);
  foreach(var sec in Mission.Sectors)if(EquipmentTarget.Resolve(sec,type,id)is {} model)return model;
  return null;
 }
 public void Apply(JsonElement c){
  string mode=c.GetProperty("mode").GetString()!;double now=c.TryGetProperty("now",out var clock)?D(clock):1000;
  Set(Mission,"<LastUpdate>k__BackingField",now);
  var s=c.TryGetProperty("id",out var ident)?Ship(ident.GetInt32()):null;
  switch(mode){
   case "set":{
    if(c.TryGetProperty("position",out var pos))s!.Position=V(pos);
    if(c.TryGetProperty("velocity",out var vel))s!.Velocity=V(vel);
    if(c.TryGetProperty("side",out var side))s!.SideId=side.ValueKind==JsonValueKind.Null?null:side.GetInt16();
    if(c.TryGetProperty("sector",out var sector))Mission.PlaceShip(s!,Sector(sector.GetInt32()));
    if(c.TryGetProperty("station",out var station))s!.StationId=station.ValueKind==JsonValueKind.Null?null:station.GetInt16();
    if(c.TryGetProperty("fraction",out var fr))s!.SetFraction(F(fr));
    if(c.TryGetProperty("ammo",out var am))s!.Ammo=am.GetInt16();
    if(c.TryGetProperty("dead",out var dead))s!.SetFraction(dead.GetBoolean()?0:1);
    if(c.TryGetProperty("flag",out var flag))s!.Flag=flag.ValueKind==JsonValueKind.Null?null:flag.GetInt16();
    if(c.TryGetProperty("behaviour",out var behaviour))s!.WingmanBehaviour=behaviour.GetInt32();
    if(c.TryGetProperty("cooldown",out var cd))Set(s!,"_wingmanCheckCooldown",cd.GetInt32());
    if(c.TryGetProperty("seenTime",out var st))Set(s!,"_targetFirstNotSeen",st.ValueKind==JsonValueKind.Null?null:D(st));
    if(c.TryGetProperty("lastUpdate",out var lastUpdate))s!.InitClock(D(lastUpdate));
    if(c.TryGetProperty("timeRanAway",out var tra))Set(s!,"_timeRanAway",D(tra));
    if(c.TryGetProperty("fractionLastOrder",out var flo))Set(s!,"_fractionLastOrder",F(flo));
    if(c.TryGetProperty("gettingAmmo",out var ga))Set(s!,"_isGettingAmmo",ga.GetBoolean());
    if(c.TryGetProperty("runningAway",out var ra))Set(s!,"<IsRunningAway>k__BackingField",ra.GetBoolean());
    if(c.TryGetProperty("controls",out var controls)){var ct=s!.Controls;s.Controls=ct with{Yaw=F(controls[0]),Pitch=F(controls[1]),Roll=F(controls[2]),Throttle=F(controls[3])};}
    if(c.TryGetProperty("stateM",out var stateM))s!.StateM=stateM.GetInt32();
    if(c.TryGetProperty("goto",out var gotoOp)){
     if(gotoOp.ValueKind==JsonValueKind.Null)s!.SetGoto(null);
     else s!.SetGoto(new GotoOrder((GotoKind)gotoOp.GetProperty("kind").GetInt32(),gotoOp.GetProperty("sector").GetInt16(),V(gotoOp.GetProperty("position"))));}
    if(c.TryGetProperty("pickup",out var pickup))s!.PickupTarget=pickup.ValueKind==JsonValueKind.Null?null:Ship(pickup.GetInt32());
    if(c.TryGetProperty("defend",out var defend))s!.DefendTarget=defend.ValueKind==JsonValueKind.Null?null:Ship(defend.GetInt32());
    SetExtra(s!,c);
    break;}
   case "attack":s!.SetWingmanAttackOrder(Target(c)!);break;
   case "accepted":s!.SetCommand(OrderChange.CmdAccepted,Target(c),c.GetProperty("cid").GetInt16());break;
   case "mission":
    if(c.TryGetProperty("resupplyGate",out var gate))Mission.NpcWingmanAmmoResupply=gate.GetBoolean();
    break;
   case "travel":Call(s!,"UpdateWingmanTravel",now);break;
   case "repair-order":{
    Ship? shipTarget=Target(c) as Ship;
    Station? stationTarget=c.TryGetProperty("station",out var stn)&&stn.ValueKind!=JsonValueKind.Null?Stations[stn.GetInt16()]:null;
    s!.SetRepairOrder(shipTarget,stationTarget);break;}
   case "repair-plot":Call(s!,"UpdateWingmanRepair",now,(float)(now-s!.LastUpdate));break;
   case "resupply":Call(s!,"TryStartAmmoResupply",now);break;
   case "preplot":Call(s!,"PreplotMove",now);break;
   case "combat":Call(s!,"UpdateWingmanCombat",(float)(now-s!.LastUpdate));break;
   case "credit":{
    var target=Ship(c.GetProperty("target").GetInt32());var launcher=c.GetProperty("launcher").ValueKind==JsonValueKind.Null?null:Ship(c.GetProperty("launcher").GetInt32());
    float amount=F(c.GetProperty("amount"));
    // The credit basis the production repair branch derives (shipIGC.cpp:1250-1251
    // via Ship.cs:5540-5568): -amount * DamageConstant / EffectiveMaxHitPoints,
    // clipped by the over-repair tail. The launcher's fresh experience keeps
    // ExperienceMultiplier exactly 1.0, so no scaling is needed here.
    float maxHP=target.EffectiveMaxHitPoints();
    float dtm=(float)typeof(Allegiance.Core.Sim.Ship).GetMethods(BindingFlags.Instance|BindingFlags.NonPublic).Single(m=>m.Name=="DamageConstant"&&m.GetParameters() is [var p]&&p.ParameterType==typeof(byte)).Invoke(target,[c.GetProperty("type").GetByte()])!;
    float restored=-amount*dtm/maxHP;
    float before=target.Fraction;
    target.ReceiveDamage(c.GetProperty("type").GetByte(),amount,now,new Vector3(0,0,0),new Vector3(0,0,0),launcher);
    float applied=before+restored;
    if(applied>1.0f)restored-=applied-1.0f;
    Trace.Add("credit",target.Id,Trace.F(restored),Trace.F(launcher?.Repair??0));break;}
   case "retask":{
    var lander=Ship(c.GetProperty("lander").GetInt32());var carrier=Ship(c.GetProperty("carrier").GetInt32());
    var method=typeof(Allegiance.Server.Server).GetMethod("RetaskAutopilotAfterRelaunch",BindingFlags.Static|BindingFlags.NonPublic)!;
    method.Invoke(null,[lander,carrier]);break;}
   case "cue":{
    short sound=c.GetProperty("sound").GetInt16();var stem=DroneChatterCue.Resolve(sound);
    Trace.Add("cue",sound,stem??"none");break;}
   case "canland":{
    var lander=DataHullTypeIGC.Decode(Convert.FromHexString(c.GetProperty("lander").GetString()!));
    var carrier=DataHullTypeIGC.Decode(Convert.FromHexString(c.GetProperty("carrier").GetString()!));
    Trace.Add("canland",lander.HasCapability(DataHullTypeIGC.HabmLandOnCarrier)&&carrier.HasCapability(DataHullTypeIGC.HabmCarrier)?1:0);break;}
   case "defend":case "retreat":case "seed-job":ApplyExtra(s!,c,now);break;
   default:throw new ArgumentException(mode);
  }
 }
 public void Dump(){
  Trace.Add("rng",Random.Draws);
  foreach(var s in Ships){
   if(watch.Count>0&&!watch.Contains(s.Id))continue;
   var ig=(GotoOrder?)Field(s,"_wingmanInterruptedGoto");
   Trace.Add("support",s.Id,
    s.AttackTarget?.Id??-1,
    Field(s,"_attackStaticTarget") is Model ast?ast.Id:-1,
    s.CommandTarget?.Id??-1,
    Field(s,"_acceptedWingmanAttackTarget") is Model acc?acc.Id:-1,
    s.AcceptedShipCommandId,(int)EquipmentTarget.TypeOf(s.AcceptedShipTarget),s.AcceptedShipTarget?.Id??-1,
    s.PlanCommandId,(int)EquipmentTarget.TypeOf(s.PlanCommandTarget),s.PlanCommandTarget?.Id??-1,
    s.GotoWaypoint is {} go?(int)go.Kind:-1,s.GotoWaypoint?.ClusterId??-1,s.GotoWaypoint is {} g?Trace.V(g.Position):"none",
    ig is {} i?(int)i.Kind:-1,ig?.ClusterId??-1,ig is {} igp?Trace.V(igp.Position):"none",
    s.RepairTarget?.Id??-1,s.RepairStationTarget?.StationId??-1,s.PickupTarget?.Id??-1,s.DefendTarget?.Id??-1,
    Field(s,"_gettingAmmoCarrier") is Ship gc?gc.Id:-1,s.IsGettingAmmo?1:0,
    (int)Field(s,"_wingmanCheckCooldown")!,s.WingmanBehaviour,
    Trace.D((double)Field(s,"_timeRanAway")!),Trace.F((float)Field(s,"_fractionLastOrder")!),
    s.IsRunningAway?1:0,Field(s,"_targetFirstNotSeen") is double seen?Trace.D(seen):"none",
    Trace.F(s.Controls.Yaw),Trace.F(s.Controls.Pitch),Trace.F(s.Controls.Roll),Trace.F(s.Controls.Throttle),s.StateM);
   DumpExtra(s);
  }
 }
}
