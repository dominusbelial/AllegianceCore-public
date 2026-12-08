using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
sealed partial class World {
 readonly Dictionary<short,Buoy> orderBuoys=[];
 int plottingShip;
 HashSet<short>? orderedIds;
 public void SetupOrders(JsonElement root){
  if(root.TryGetProperty("orderedIds",out var selected))orderedIds=selected.EnumerateArray().Select(i=>i.GetInt16()).ToHashSet();
  Mission.IsTraining=root.TryGetProperty("training",out var training)&&training.GetBoolean();
  Mission.NativeGotoPlanEnabled=root.TryGetProperty("native",out var native)&&native.GetBoolean();
  if(root.TryGetProperty("seenWarps",out var seenWarps))foreach(var id in seenWarps.EnumerateArray())foreach(var w in transitWarps.Where(w=>w.Warp.WarpId==id.GetInt16()))foreach(var side in Mission.Sides)w.SideVisibility.SetSideVisibility(side.Id,true);
  if(root.TryGetProperty("buoys",out var buoys))foreach(var b in buoys.EnumerateArray()){
   var p=V(b.GetProperty("position"));var buoy=new Buoy(new([p.X,p.Y,p.Z],b.GetProperty("sector").GetInt16(),b.GetProperty("type").GetByte(),b.GetProperty("id").GetInt16(),b.GetProperty("visible").GetBoolean()));
   Mission.AddBuoy(buoy);orderBuoys.Add(buoy.Id,buoy);
  }
  if(root.TryGetProperty("orderRocks",out var rocks))foreach(var r in rocks.EnumerateArray()){
   var p=V(r.GetProperty("position"));var data=DataAsteroidIGC.Decode(new byte[144])with{AsteroidId=r.GetProperty("id").GetInt16(),ClusterId=r.GetProperty("sector").GetInt16(),Position=[p.X,p.Y,p.Z],Radius=20,Signature=1,AabmCapabilities=r.GetProperty("mask").GetInt16(),HitPoints=100,Ore=100,OreMax=100};Mission.PlaceAsteroid(new Asteroid(data),Sector(data.ClusterId));
  }
  if(root.TryGetProperty("builderMask",out var mask))foreach(var s in Ships)s.BuilderStationType=DataStationTypeIGC.Decode(new byte[524])with{AabmBuild=mask.GetInt16()};
#if !PRISTINE
  if(!root.TryGetProperty("chain",out _))OrdersProbe.Result=r=>{var w=(NativeGotoPlan.Waypoints)Field(Ship(plottingShip),"_nativeWaypoints")!;Pure.Result(Trace,plottingShip,r,w.Mask,w.WarpId,Random.Draws);};
#endif
 }
 Model? OrderTarget(JsonElement c){
  if(!c.TryGetProperty("target",out var t)||t.ValueKind==JsonValueKind.Null)return null;
  short id=t.GetProperty("id").GetInt16();var type=(IgcObjectType)t.GetProperty("type").GetInt32();
  if(type==IgcObjectType.Ship)return Ship(id);
  if(type==IgcObjectType.Buoy)return orderBuoys[id];
  foreach(var sec in Mission.Sectors)if(EquipmentTarget.Resolve(sec,type,id)is {} model)return model;
  return null;
 }
 public void CommandChangedEvent(short slot,IShipIgc ship,IModelIgc? target,short cid){var model=target as Model;Trace.Add("command",((Ship)ship).Id,slot,cid,(int)EquipmentTarget.TypeOf(model),model?.Id??-1);}
 public void RequestRipcord(IShipIgc ship,IClusterIgc cluster)=>Call(Server,"RequestRipcordCore",(Ship)ship,(Sector)cluster,null);
 public void ApplyOrders(JsonElement c){
  string mode=c.GetProperty("mode").GetString()!;double now=c.TryGetProperty("now",out var clock)?D(clock):1000;
  Set(Server,"_simNow",now);Set(Mission,"<LastUpdate>k__BackingField",now);
  var s=c.TryGetProperty("id",out var ident)?Ship(ident.GetInt32()):Ships[0];
  switch(mode){
   case "legal-order":{
    var model=OrderTarget(c);object? target=model;
    if(c.TryGetProperty("shape",out var shape))target=shape.GetString()switch{"body"=>model is EquipmentTarget e?e.Body is Station stationBody?stationBody.Data:e.Body:model,"goto"=>new GotoOrder(GotoKind.Waypoint,0,Vector3.Zero),"layer"=>new Ship.LayerBuildGoal(0,Vector3.Zero),_=>model};
    short cid=c.GetProperty("cid").GetInt16();var ot=model is null?(IgcObjectType)(-1):EquipmentTarget.TypeOf(model);short oid=model?.Id??-1;
    Trace.Add("legal",s.Id,cid,s.IsLegalCommand(cid,target)?1:0,(bool)Call(Server,"LegalCommand",s,cid,model is not null,model,ot,oid)!?1:0,(short)Call(Server,"GetDefaultOrder",s,model,ot,oid)!);break;
   }
   case "command":s.SetCommand(c.GetProperty("slot").GetInt16(),OrderTarget(c),c.GetProperty("cid").GetInt16());break;
   case "autopilot":s.Autopilot=c.GetProperty("value").GetBoolean();break;
   case "complete":s.CompleteGotoOrder();break;
   case "retire-orders":s.RetireTrainingCommands();break;
   case "goto":{var p=V(c.GetProperty("position"));s.SetGoto(new((GotoKind)c.GetProperty("kind").GetInt32(),c.GetProperty("sector").GetInt16(),p));break;}
   case "attack":s.SetWingmanAttackOrder(OrderTarget(c)!);break;
   case "plot-orders":plottingShip=s.Id;Call(s,"ApplyNpcAutopilot",now);break;
   case "plot-combat":plottingShip=s.Id;Call(s,"UpdateWingmanTravel",now);Call(s,"ApplyNpcAutopilot",now);Call(s,"UpdateWingmanCombat",(float)(now-s.LastUpdate));break;
   case "queue-order":{bool enabled=Trace.Enabled;Trace.Enabled=false;Server.QueueCommandForPlayer(s,c.GetProperty("cid").GetInt16(),OrderTarget(c));Trace.Enabled=enabled;break;}
   case "respond-order":{bool enabled=Trace.Enabled;Trace.Enabled=false;Call(Server,"HandleOrderChange",new ConnectionId((uint)s.Id),Server.Ships.First(l=>l.Ship==s),new OrderChange{ShipID=s.Id,Command=OrderChange.CmdQueued,CommandId=c.GetProperty("cid").GetInt16()});Trace.Enabled=enabled;break;}
   case "expire-orders":{bool enabled=Trace.Enabled;Trace.Enabled=false;Call(Server,"AutoRejectExpiredQueuedCommands",now);Trace.Enabled=enabled;break;}
   case "order-state":
    if(c.TryGetProperty("lock",out var ml))Set(s,"<MissileLock>k__BackingField",F(ml));
    if(c.TryGetProperty("fraction",out var fr))s.SetFraction(F(fr));
    if(c.TryGetProperty("gettingAmmo",out var ga))Set(s,"_isGettingAmmo",ga.GetBoolean());
    if(c.TryGetProperty("runningAway",out var ra))Set(s,"<IsRunningAway>k__BackingField",ra.GetBoolean());
    if(c.TryGetProperty("cooldown",out var cd))Set(s,"_wingmanCheckCooldown",cd.GetInt32());
    if(c.TryGetProperty("seenTime",out var st))Set(s,"_targetFirstNotSeen",st.ValueKind==JsonValueKind.Null?null:D(st));
    if(c.TryGetProperty("boost",out var bo))s.WantBoost=bo.GetBoolean();
    if(c.TryGetProperty("side",out var side))s.SideId=side.ValueKind==JsonValueKind.Null?null:side.GetInt16();
    if(c.TryGetProperty("dead",out var dead))s.SetFraction(dead.GetBoolean()?0:1);
    if(c.TryGetProperty("cloaking",out var cl))Set(s,"<Cloaking>k__BackingField",F(cl));
    if(c.TryGetProperty("native",out var na))Mission.NativeGotoPlanEnabled=na.GetBoolean();
    if(c.TryGetProperty("behaviour",out var behaviour))s.WingmanBehaviour=behaviour.GetInt32();
    if(c.TryGetProperty("lastUpdate",out var lastUpdate))s.InitClock(D(lastUpdate));
    break;
   default:ApplyTransit(c);break;
  }
 }
 static string TargetText(Model? target)=>$"{(int)EquipmentTarget.TypeOf(target)}|{target?.Id??-1}";
 public void DumpOrders(){
  foreach(var s in Ships){
   if(orderedIds is not null&&!orderedIds.Contains(s.Id))continue;
   var wp=(NativeGotoPlan.Waypoints)Field(s,"_nativeWaypoints")!;
   Trace.Add("slots",s.Id,s.QueuedCommandId,TargetText(s.QueuedShipTarget),s.AcceptedShipCommandId,TargetText(s.AcceptedShipTarget),s.CurrentCommandId,TargetText(s.CommandTarget),s.PlanCommandId,TargetText(s.PlanCommandTarget),Trace.F(s.MissileLock),Trace.F((float)Field(s,"_fractionLastOrder")!),Trace.D((double)Field(s,"_timeRanAway")!),s.IsRunningAway?1:0,s.IsGettingAmmo?1:0,(int)Field(s,"_wingmanCheckCooldown")!,Field(s,"_targetFirstNotSeen") is double seen?Trace.D(seen):"none",s.IsDrilling?1:0,Trace.D(s.QueuedAt),(int)s.QueuedShipWireType,s.QueuedShipWireId,(int)s.AcceptedShipWireType,s.AcceptedShipWireId);
   Trace.Add("flight",s.Id,wp.Mask,wp.WarpId,s.WantBoost?1:0,s.IntendedNextWarpId,Trace.F(s.Controls.Yaw),Trace.F(s.Controls.Pitch),Trace.F(s.Controls.Roll),Trace.F(s.Controls.Throttle),s.StateM,s.GotoWaypoint is {} go?(int)go.Kind:-1,s.GotoWaypoint?.ClusterId??-1,s.GotoWaypoint is {} g?Trace.V(g.Position):"none",s.AttackTarget?.Id??-1,Random.Draws);
  }
  foreach(var b in orderBuoys.Values)Trace.Add("buoy",b.Id,b.ConsumerCount);
 }
}
