using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using RipcordRequest=Allegiance.Core.Wire.RipcordRequest;
sealed partial class World {
 bool inTransit;bool queueUse;bool retryUse;
 readonly List<ResolvedWarp> transitWarps=[];
 public void SetupTransit(JsonElement root){
  Trace.Enabled=false;
  Host.WarpExitRandom=Random;
  Mission.AllowAlliedRip=root.TryGetProperty("allowAllied",out var allied)&&allied.GetBoolean();
  Allegiance.Core.Model.Sector.WarpReEntryGuardEnabled=root.TryGetProperty("reentryGuard",out var guard)&&guard.GetBoolean();
  Mission.SeenWarpRoutingEnabled=root.TryGetProperty("seenRouting",out var seen)&&seen.GetBoolean();
  foreach(var row in root.GetProperty("ships").EnumerateArray()){
   var s=Ship(row.GetProperty("id").GetInt32());
   if(row.TryGetProperty("npc",out var npc))Set(s,"<IsNpc>k__BackingField",npc.GetBoolean());
   if(row.TryGetProperty("pilot",out var pilot))Set(s,"<PilotType>k__BackingField",pilot.GetByte());
  }
  if(root.TryGetProperty("warps",out var rows)){
   var data=rows.EnumerateArray().Select(row=>DataWarpIGC.Decode(new byte[108])with{WarpId=row.GetProperty("id").GetInt16(),DestinationId=row.GetProperty("partner").GetInt16(),ClusterId=row.GetProperty("sector").GetInt16(),Position=row.GetProperty("position").ValueKind==JsonValueKind.Null?null!:new[]{F(row.GetProperty("position")[0]),F(row.GetProperty("position")[1]),F(row.GetProperty("position")[2])},Forward=new[]{F(row.GetProperty("forward")[0]),F(row.GetProperty("forward")[1]),F(row.GetProperty("forward")[2])},Radius=row.GetProperty("radius").GetInt16(),MassLimit=F(row.GetProperty("mass")),Name="Synthetic gate"}).ToArray();
   foreach(var (row,w)in rows.EnumerateArray().Zip(data)){
    Sector? dest=row.GetProperty("destination").ValueKind==JsonValueKind.Null?null:Sector(row.GetProperty("destination").GetInt32());
    var rw=new ResolvedWarp(w,dest);transitWarps.Add(rw);Call(Sector(w.ClusterId),"AttachWarp",rw);Mission.AddWarp(rw);
   }
  }
  Host.ShipWarped=(s,a,b)=>Trace.Add("warped",s.Id,a.Id,b.Id);
  Host.ShipChangedCluster=(s,a,b)=>Trace.Add("change-cluster",s.Id,a.Id,b.Id);
  Host.RipcordUsed=(s,_)=>TransitTeleport(s);
#if !PRISTINE
  TransitProbe.Deny=(s,r)=>{if(inTransit)Trace.Add("deny-transit",s.Id,r);};
  TransitProbe.Member=(s,sector,add)=>{if(inTransit)Trace.Add(add?"sector-enter":"sector-leave",s.Id,sector);};
  TransitProbe.Exit=(s,w,e,r)=>{if(inTransit)Trace.Add("exit-placement",s.Id,w,Trace.F(e),Trace.F(r));};
  TransitProbe.Start=(s,a,t,first)=>Trace.Add("ripcord-start",s.Id,a.Ot,a.Oid,a.ClusterId,t,first?1:0);
  TransitProbe.Ripcord=(s,e)=>{
   if(e=="cancel")Trace.Add("ripcord-cancel",s.Id);
   else if(e=="energy-abort")Trace.Add("ripcord-abort",s.Id,"Energy");
   else if(e=="teleport"&&s.RipcordModel is {} a)Trace.Add("ripcord-teleport",s.Id,a.Ot,a.Oid,a.ClusterId);
  };
#endif
  // H43's fixed fixtures initialize probes in sector 0. Relocate only as
  // explicitly directed, using the original model list APIs.
  if(root.TryGetProperty("probes",out var probes))foreach(var row in probes.EnumerateArray()){
   if(!row.TryGetProperty("sector",out var sec))continue;
   var p=Mission.Sectors.SelectMany(s=>s.Models).OfType<Probe>().First(p=>p.Id==row.GetProperty("id").GetInt16());
   if(p.OwnerSector.Id!=sec.GetInt16()){
    p.OwnerSector.Remove(p);Set(p,"_sector",Sector(sec.GetInt32()));Sector(sec.GetInt32()).Add(p);
   }
  }
  Trace.Enabled=true;
 }
 public void HitWarpEvent(IShipIgc ship,IWarpIgc warp){Trace.Add("enter-aleph",((Ship)ship).Id,((ResolvedWarp)warp).Warp.WarpId);Host.HitWarpEvent(ship,warp);}
 public void ChangeCluster(IShipIgc ship,IClusterIgc? old,IClusterIgc? next){if(inTransit)Trace.Add("change-cluster",((Ship)ship).Id,(old as Sector)?.Id??-1,(next as Sector)?.Id??-1);}
 public bool ContinueRipcord(IShipIgc ship,IModelIgc anchor)=>Host.ContinueRipcord(ship,anchor);
 public bool QueueRipcordUse=>queueUse;
 public bool UseRipcord(IShipIgc ship,IModelIgc anchor){if(queueUse||retryUse)return false;return Host.UseRipcord(ship,anchor);}
 void TransitTeleport(Ship s){bool old=inTransit;inTransit=true;Call(Server,"PerformRipcordTeleport",s);inTransit=old;}
 public void ApplyTransit(JsonElement c){
  double now=c.TryGetProperty("now",out var n)?D(n):1000;Set(Server,"_simNow",now);Set(Mission,"<LastUpdate>k__BackingField",now);
  int id=c.TryGetProperty("id",out var ident)?ident.GetInt32():-1;var s=id<0?null:Ship(id);
  int target=c.TryGetProperty("target",out var t)&&t.ValueKind!=JsonValueKind.Null?t.GetInt32():-1;
  string mode=c.GetProperty("mode").GetString()!;
  inTransit=true;
  try{switch(mode){
   case "hit":Host.HitWarpEvent(s!,transitWarps.Single(w=>w.Warp.WarpId==target));break;
   case "both-aleph":foreach(var sector in Mission.Sectors)Call(sector,"ResolveAlephCollisions",now,F(c.GetProperty("dt")));break;
   case "aleph":{Call(Sector(c.TryGetProperty("sector",out var alephSector)?alephSector.GetInt32():s!.Sector!.Id),"ResolveAlephCollisions",now,F(c.GetProperty("dt")));break;}
   case "approach":{
    var goal=(Vector3?)Call(s!,"CrossClusterWarpGoal",(short)target,"proof");
    var warp=goal is null?-1:s!.IntendedNextWarpId;
    Trace.Add("approach",id,warp,goal is {} g?Trace.V(g):"none");break;
   }
   case "route":{
    var w=s!.Sector!.FindPathToward(Sector(target),s);Trace.Add("route",id,w?.Warp.WarpId??-1);break;
   }
   case "request":{
    if(c.TryGetProperty("core",out var core)&&core.GetBoolean())Call(Server,"RequestRipcordCore",s!,Mission.Sectors.FirstOrDefault(sec=>sec.Id==target),null);
    else Call(Server,"HandleRipcordRequest",new ConnectionId((uint)id),Server.Ships.First(l=>l.Ship==s),new RipcordRequest{SidRipcord=(short)target});break;
   }
   case "countdown":{
    queueUse=c.TryGetProperty("queue",out var queue)&&queue.GetBoolean();retryUse=c.TryGetProperty("retry",out var retry)&&retry.GetBoolean();
    var sector=Sector(c.TryGetProperty("sector",out var sec)?sec.GetInt32():s?.Sector?.Id??0);
    Call(sector,"ResolveRipcordCountdowns",F(c.GetProperty("dt")));
    foreach(var a in sector.DrainRipcordAborts())Trace.Add("ripcord-abort",a.Id,"IllegalAnchor");break;
   }
   case "drain-transit":foreach(var sec in Mission.Sectors)foreach(var rip in sec.DrainRipcordTeleports())TransitTeleport(rip);break;
   case "teleport":TransitTeleport(s!);break;
   case "accepted":Call(Server,"AdvanceWarpHandshakeOnAcceptedUpdate",s!);break;
   case "transit-set":
    if(c.TryGetProperty("guard",out var guard))Allegiance.Core.Model.Sector.WarpReEntryGuardEnabled=guard.GetBoolean();
    if(c.TryGetProperty("allowAllied",out var allied))Mission.AllowAlliedRip=allied.GetBoolean();
    if(c.TryGetProperty("started",out var started))Mission.Stage=started.GetBoolean()?MissionStage.Started:MissionStage.NotStarted;
    if(s is not null){
     if(c.TryGetProperty("state",out var state))s.StateM=state.GetInt32();
     if(c.TryGetProperty("warpState",out var ws))s.PlayerWarpState=(WarpState)ws.GetInt32();
     if(c.TryGetProperty("arrival",out var a))s.LastArrivalWarpId=a.GetInt32();
     if(c.TryGetProperty("intended",out var i))s.IntendedNextWarpId=i.GetInt32();
     if(c.TryGetProperty("flag",out var flag))s.Flag=flag.GetBoolean()?(short)1:null;
     if(c.TryGetProperty("commandProbe",out var cp))s.CommandTarget=cp.ValueKind==JsonValueKind.Null?null:Mission.Sectors.SelectMany(sec=>sec.Models).OfType<Probe>().First(p=>p.Id==cp.GetInt16());
     if(c.TryGetProperty("goalShip",out var gs))s.CommandTarget=Ship(gs.GetInt32());
     if(c.TryGetProperty("layerSector",out var ls))s.LayerBuildOrder=new(ls.GetInt16(),Vector3.Zero);
    }
    break;
   case "sector-clock":Set(Sector(target),"<LastUpdate>k__BackingField",now);break;
   case "replace-anchor":{
    inTransit=false;var old=Ship(target);var owner=old.Sector!;owner.Terminate(old);
    var fresh=new Ship(old.Id,old.HullType,old.Position,old.Velocity,old.Orientation.Copy()){SideId=old.SideId};
    Mission.PlaceShip(fresh,owner);fresh.InitClock(old.LastUpdate);Ships[Ships.IndexOf(old)]=fresh;break;
   }
   case "remove-anchor":{
    foreach(var sec in Mission.Sectors)foreach(var model in sec.Models.Where(m=>m is Ship sh&&sh.Id==target||m is Probe p&&p.Id==target).ToArray())sec.Remove(model);
    break;
   }
   default:inTransit=false;Apply(c);break;
  }}finally{inTransit=false;}
 }
 public void DumpTransit(){
  foreach(var s in Ships){var a=s.RipcordModel;Trace.Add("transit",s.Id,s.IsNpc?1:0,(int)s.PlayerWarpState,Trace.D(s.TimeNextWarp),s.LastArrivalWarpId,s.IntendedNextWarpId,s.NumWarpReEntryBlocks,a?.Ot??-1,a?.Oid??-1,a?.ClusterId??-1,Trace.F(s.RipcordTimeLeft),s.Flag is null?0:1);}
 }
}
sealed partial class CombatWorld {
 public World? Dock;
 public CountingRandom SharedRandom=>random;
 public void Advance(JsonElement c)=>Apply(c);
 public void State()=>Dump();
 public bool DockWithStationEvent(IShipIgc s,IStationIgc station)=>Dock!.DockWithStationEvent(s,station);
 public bool ChangeStation(IShipIgc s,IStationIgc? old,IStationIgc? next)=>Dock!.ChangeStation(s,old,next);
 public bool RescueShipEvent(IShipIgc pod,IShipIgc? rescuer)=>Dock!.RescueShipEvent(pod,rescuer);
 public bool LandOnCarrierEvent(IShipIgc carrier,IShipIgc lander,float t)=>Dock!.LandOnCarrierEvent(carrier,lander,t);
 public void LoadoutChangeEvent(IShipIgc s,IPartIgc? p,LoadoutChange change)=>Dock?.LoadoutChangeEvent(s,p,change);
 public void HitWarpEvent(IShipIgc s,IWarpIgc w)=>Dock!.HitWarpEvent(s,w);
 public void ChangeCluster(IShipIgc s,IClusterIgc? old,IClusterIgc? next)=>Dock!.ChangeCluster(s,old,next);
 public bool ContinueRipcord(IShipIgc s,IModelIgc a)=>Dock!.ContinueRipcord(s,a);
 public bool UseRipcord(IShipIgc s,IModelIgc a)=>Dock!.UseRipcord(s,a);
}
