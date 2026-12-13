// RS-H69N: public synthetic job preconditions, production private entrypoints,
// and raw state observation. No production source seam or rule arithmetic.
using System.Reflection;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;

sealed partial class World {
 bool extendedJobs;
 static object? Property(object o,string name)=>o.GetType().GetProperty(name,Flags)!.GetValue(o);
 Asteroid? Rock(JsonElement v)=>v.ValueKind==JsonValueKind.Null?null:Mission.Sectors.SelectMany(sec=>sec.Mineable).Single(r=>r.Data.AsteroidId==v.GetInt16());
 void InitExtra(JsonElement root){
  extendedJobs=root.TryGetProperty("defendRetreat",out var enabled)&&enabled.GetBoolean();
  if(!extendedJobs)return;
  if(root.TryGetProperty("allied",out var allied)&&allied.GetBoolean())foreach(var side in Mission.Sides)side.AllyGroup=1;
  foreach(var row in root.GetProperty("ships").EnumerateArray())
  {
   var ship=Ship(row.GetProperty("id").GetInt16());
   if(row.TryGetProperty("flag",out var flag))ship.Flag=flag.ValueKind==JsonValueKind.Null?null:flag.GetInt16();
   if(row.TryGetProperty("name",out var name))ship.Name=name.GetString()!;
  }
 }
 void SetExtra(Ship s,JsonElement c){
  if(c.TryGetProperty("missileLock",out var missileLock))Set(s,"<MissileLock>k__BackingField",F(missileLock));
  if(c.TryGetProperty("shield",out var shield))s.SetShieldFraction(F(shield));
  if(c.TryGetProperty("building",out var building))s.IsBuilding=building.GetBoolean();
  if(c.TryGetProperty("parent",out var parent))s.ParentShip=parent.ValueKind==JsonValueKind.Null?null:Ship(parent.GetInt16());
  if(c.TryGetProperty("pilot",out var pilot))Set(s,"<PilotType>k__BackingField",pilot.GetByte());
 }
 void ApplyExtra(Ship s,JsonElement c,double now){
  foreach(var sector in Mission.Sectors)Call(sector,"InvalidateShipUpdateCandidates");
  switch(c.GetProperty("mode").GetString()){
   case "defend":Call(s,"UpdateWingmanDefend");break;
   case "retreat":Call(s,"UpdateDamageRetreat",now);break;
   case "seed-job":
    // Raw precondition seeding, deliberately not a second implementation of
    // Ship's typed setters. Subsequent job transitions run production code.
    if(c.TryGetProperty("attackTarget",out var attack))Set(s,"_attackTarget",attack.ValueKind==JsonValueKind.Null?null:Ship(attack.GetInt16()));
    if(c.TryGetProperty("commandTarget",out var command))s.CommandTarget=command.ValueKind==JsonValueKind.Null?null:Ship(command.GetInt16());
    if(c.TryGetProperty("planStation",out var plan))Set(s,"_planTarget",plan.ValueKind==JsonValueKind.Null?null:Stations[plan.GetInt16()].Data);
    if(c.TryGetProperty("acceptedStation",out var accepted))Set(s,"_acceptedTarget",accepted.ValueKind==JsonValueKind.Null?null:Stations[accepted.GetInt16()].Data);
    if(c.TryGetProperty("acceptedCid",out var acceptedCid))s.AcceptedCommandId=acceptedCid.GetInt16();
    if(c.TryGetProperty("planCid",out var cid))Set(s,"_planCommandId",cid.GetInt16());
    if(c.TryGetProperty("mine",out var mine))Set(s,"_miningAsteroidTarget",Rock(mine));
    if(c.TryGetProperty("mining",out var mining))s.MiningAsteroid=Rock(mining);
    if(c.TryGetProperty("isMining",out var isMining))s.IsMining=isMining.GetBoolean();
    if(c.TryGetProperty("build",out var build))Set(s,"_builderAsteroidTarget",Rock(build));
    if(c.TryGetProperty("layer",out var layer))Set(s,"_layerAsteroidTarget",Rock(layer));
    if(c.TryGetProperty("lay",out var lay))Set(s,"_layerBuildOrder",lay.ValueKind==JsonValueKind.Null?null:new Ship.LayerBuildGoal(lay.GetProperty("sector").GetInt16(),V(lay.GetProperty("position")),F(lay.GetProperty("reach"))));
    break;
   default:throw new ArgumentException(c.GetProperty("mode").GetString());
  }
 }
 static string GotoText(GotoOrder? g)=>g is {} go?$"{(int)go.Kind}@{go.ClusterId}@{Trace.V(go.Position).Replace('|',',')}":"none";
 static string LayText(Ship.LayerBuildGoal? l)=>l is {} lay?$"{lay.ClusterId}@{Trace.V(lay.Position).Replace('|',',')}@{Trace.F(lay.ReachRadius)}":"none";
 void DumpExtra(Ship s){
  if(!extendedJobs)return;
  var previous=Field(s,"_orderBeforeRetreat");
  string Saved(string name)=>previous is null?"none":name switch {
   "Station"=>Property(previous,name) is DataStationIGC st?st.StationId.ToString():"-1",
   "Command"=>Property(previous,name)!.ToString()!,
   "Goto"=>GotoText((GotoOrder?)Property(previous,name)),
   "Lay"=>LayText((Ship.LayerBuildGoal?)Property(previous,name)),
   _=>Property(previous,name) switch {Asteroid rock=>rock.Data.AsteroidId.ToString(),Model model=>model.Id.ToString(),_=>"-1"}
  };
  Trace.Add("jobs",s.Id,s.PlanTarget?.StationId??-1,
   s.MiningAsteroidTarget?.Data.AsteroidId??-1,s.MiningAsteroid?.Data.AsteroidId??-1,s.IsMining?1:0,
   Field(s,"_departingMineAsteroid") is Asteroid departing?departing.Data.AsteroidId:-1,
   s.BuilderAsteroidTarget?.Data.AsteroidId??-1,s.LayerAsteroidTarget?.Data.AsteroidId??-1,LayText(s.LayerBuildOrder),
   Field(s,"_retreatRepairShip") is Ship repair?repair.Id:-1,
   Trace.F((float)Field(s,"_runawayCheckInterval")!),previous is null?0:1,
   Saved("Station"),Saved("Command"),Saved("Mine"),Saved("Build"),Saved("Layer"),Saved("Goto"),Saved("Lay"),Saved("Attack"),Saved("Defend"),Saved("Pickup"),s.AcceptedTarget?.StationId??-1,s.AcceptedCommandId,Trace.F(s.MissileLock));
 }
}
