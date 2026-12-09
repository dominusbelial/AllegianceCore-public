using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
sealed partial class World {
 readonly Dictionary<short,Asteroid> econRocks=[];
 readonly List<BuildingEffect> econEffects=[];
 readonly HashSet<short> econShips=[];
 bool econLaying;
 public void SetupEcon(JsonElement root){
  if(!root.TryGetProperty("econ",out var econ))return;
  Trace.Enabled=false;Host.Payday=PaydayEvent;Host.StrategyOreSold=SaleNotice;
  foreach(var s in Ships.Where(s=>s.IsNpc))Call(s,"PreplotMoveCore",1000.0);
  foreach(var r in econ.GetProperty("rocks").EnumerateArray()){
   var p=V(r.GetProperty("position"));var axis=V(r.GetProperty("axis"));
   var data=DataAsteroidIGC.Decode(new byte[144])with{AsteroidId=r.GetProperty("id").GetInt16(),ClusterId=r.GetProperty("sector").GetInt16(),Position=[p.X,p.Y,p.Z],Rotation=[axis.X,axis.Y,axis.Z,0],Radius=(short)F(r.GetProperty("radius")),AabmCapabilities=r.GetProperty("mask").GetInt16(),Ore=F(r.GetProperty("ore")),OreMax=F(r.GetProperty("max")),HitPoints=100,Signature=1};
   var rock=new Asteroid(data);Mission.PlaceAsteroid(rock,Sector(data.ClusterId));econRocks.Add(data.AsteroidId,rock);
  }
  foreach(var r in econ.GetProperty("jobs").EnumerateArray()){
   var s=Ship(r.GetProperty("id").GetInt32());econShips.Add(s.Id);
   var desired=root.GetProperty("ships").EnumerateArray().Single(row=>row.GetProperty("id").GetInt16()==s.Id).GetProperty("sector").GetInt16();
   if(s.Sector?.Id!=desired){s.Sector?.Remove(s);Mission.PlaceShip(s,Sector(desired));}
   s.Ore=F(r.GetProperty("ore"));s.MiningRateOverridePerSecond=F(r.GetProperty("rate"));s.MineCapacityOverrideUnits=F(r.GetProperty("capacity"));
   if(r.TryGetProperty("buildType",out var bt))s.BuilderStationType=DataStationTypeIGC.Decode(Convert.FromHexString(bt.GetString()!));
   if(r.TryGetProperty("laidType",out var lt))s.LayerLaidExpendableTypeId=lt.GetInt16();
   if(r.TryGetProperty("mining",out var mt))s.MiningAsteroidTarget=econRocks[mt.GetInt16()];
   if(r.TryGetProperty("builder",out var b))s.BuilderAsteroidTarget=econRocks[b.GetInt16()];
   if(r.TryGetProperty("layer",out var l))s.LayerAsteroidTarget=econRocks[l.GetInt16()];
  }
  if(econ.TryGetProperty("scale",out var scale))Mission.ShowcaseResearchTimeScale=D(scale);
  Set(Mission,"_nextStationId",(int)econ.GetProperty("nextStation").GetInt32());
  Trace.Enabled=true;
 }
 public bool StrategyEconomyEnabled=>true;
 void SaleNotice(Ship ship,double ore,double credits){if(Trace.Enabled)Trace.Add("sale",ship.Id,Trace.D(ore),Trace.D(credits));}
 public void StrategyOreSoldEvent(Ship ship,double ore,long credits)=>SaleNotice(ship,ore,credits);
 public void MineAsteroidEvent(IAsteroidIgc rock,float fraction){if(Trace.Enabled)Trace.Add("ore-report",((Asteroid)rock).Data.AsteroidId,Trace.F(fraction));}
 public void PaydayEvent(ISideIgc side,float money)=>Trace.Add("payday",((Side)side).Id,Trace.F(money));
 public void MineCreatedEvent(Mine mine)=>Trace.Add("deploy",mine.Launcher?.Id??-1,0,mine.MineType.ExpendableTypeId,Trace.V(mine.Position),Trace.D(mine.LastUpdate),Trace.D(mine.TimeExpire),Trace.F(mine.Fraction));
 public void ProbeCreatedEvent(Probe probe)=>Trace.Add("deploy",probe.Launcher?.Id??-1,1,probe.ProbeType.ExpendableTypeId,Trace.V(probe.Position),Trace.D(probe.LastUpdate),Trace.O(probe.Orientation),Trace.D(probe.TimeExpire),probe.Ammo);
 bool EconKill(double now,IShipIgc ship){if(!econLaying)return false;var s=(Ship)ship;Trace.Add("layer-kill",s.Id,Trace.D(now),s.Ammo,Trace.F(s.Fuel),s.Parts.Count);return true;}
 public void StationBuiltEvent(IAsteroidIgc rock,IShipIgc builder,IStationIgc station)=>Trace.Add("built",((Ship)builder).Id,((Asteroid)rock).Data.AsteroidId,((Station)station).StationId,((Station)station).Type.StationTypeId);
 public void ApplyEcon(JsonElement c){
  string mode=c.GetProperty("mode").GetString()!;double now=c.TryGetProperty("now",out var clock)?D(clock):1000;
  Set(Server,"_simNow",now);Set(Mission,"<LastUpdate>k__BackingField",now);
  var s=c.TryGetProperty("id",out var ident)?Ship(ident.GetInt32()):null;
  var sec=c.TryGetProperty("sector",out var sect)?Sector(sect.GetInt32()):Sector();
  switch(mode){
   case "kill":s!.ReceiveDamage(0,1e9f,now,s.Position,Vector3.Zero,null);break;
   case "pre":if(!s!.Dead&&s.StationId is null&&s.ParentShip is null)Call(s,"ValidateNpcPlan",now);break;
   case "decide":Call(s!,s!.PilotType switch{0=>"DecideMiningOrSelling",5=>"DecideLayerDefaultOrder",_=>"DecideBuilderDefaultOrder"},s.PilotType==0?[c.TryGetProperty("tapped",out var tap)&&tap.GetBoolean()]:[]);break;
   case "mine":Call(sec,"ResolveMining",now,F(c.GetProperty("dt")));break;
   case "effects":Call(sec,"ResolveBuildingEffects",now);break;
   case "start":{
    var e=sec.StartBuildingEffect(s!,econRocks[c.GetProperty("rock").GetInt16()],s!.BuilderStationType!.Value,now);econEffects.Add(e);break;
   }
   case "build-order":s!.SetBuilderBuild(econRocks[c.GetProperty("rock").GetInt16()]);break;
   case "parked":Call(s!,"TryStartBuilderBuild",now);break;
   case "drill":Call(s!,"ApplyBuilderDrillingControls");break;
   case "mining-controls":Call(s!,"ApplyNpcAutopilot",now);break;
   case "teleport-sell":Call(s!,"TryTeleportUnload");break;
   case "dock-sell":Host.DockWithStationEvent(s!,new DockStation(Stations[c.GetProperty("station").GetInt16()].Data));break;
   case "lay":econLaying=true;Call(s!,"TryPerformLayerLay",now);econLaying=false;break;
   case "arm-layer":Call(Server,"ArmLayerBuild",s!,IgcObjectType.Warp,c.GetProperty("warp").GetInt16());break;
   case "job-state":
    if(c.TryGetProperty("ore",out var ore))s!.Ore=F(ore);
    if(c.TryGetProperty("mining",out var mine))s!.MiningAsteroidTarget=mine.ValueKind==JsonValueKind.Null?null:econRocks[mine.GetInt16()];
    if(c.TryGetProperty("builder",out var build))s!.BuilderAsteroidTarget=build.ValueKind==JsonValueKind.Null?null:econRocks[build.GetInt16()];
    if(c.TryGetProperty("plan",out var plan))s!.PlanTarget=plan.ValueKind==JsonValueKind.Null?null:Stations[plan.GetInt16()].Data;
    if(c.TryGetProperty("planCommand",out var pc))s!.PlanCommandId=pc.GetInt16();
    if(c.TryGetProperty("running",out var running))Set(s!,"<IsRunningAway>k__BackingField",running.GetBoolean());
    if(c.TryGetProperty("drilling",out var dr))Set(s!,"_isDrilling",dr.GetBoolean());
    if(c.TryGetProperty("finished",out var finish))Set(s!,"_nativeLayerPlanFinished",finish.GetBoolean());
    if(c.TryGetProperty("waits",out var wait))s!.WaitsForBuildOrder=wait.GetBoolean();
    if(c.TryGetProperty("lay",out var goal))s!.SetLayerBuild(new Ship.LayerBuildGoal(goal.GetProperty("sector").GetInt16(),V(goal.GetProperty("position")),F(goal.GetProperty("reach"))));
    if(c.TryGetProperty("dead",out var dead))s!.SetFraction(dead.GetBoolean()?0:1);
    if(c.TryGetProperty("rockOre",out var ro)){var rock=econRocks[c.GetProperty("rock").GetInt16()];rock.SetOreWithFraction(F(ro)/rock.OreMax,false);}
    break;
   default:ApplyOrders(c);break;
  }
  foreach(var sector in Mission.Sectors){
   foreach(var e in sector.DrainBuildingEffectCreations()){if(!econEffects.Contains(e))econEffects.Add(e);Trace.Add("build-start",e.Builder.Id,e.Target.Data.AsteroidId,Trace.D(e.StartTime),Trace.D(e.CompletionTime));}
   foreach(var id in sector.DrainBuildingEffectInterruptions())Trace.Add("build-stop",id);
  }
 }
 public void DumpEcon(){
  foreach(var s in Ships.Where(s=>econShips.Contains(s.Id))){
   Trace.Add("job",s.Id,Trace.F(s.Ore),s.MiningAsteroidTarget?.Data.AsteroidId??-1,s.MiningAsteroid?.Data.AsteroidId??-1,s.IsMining?1:0,s.BuilderAsteroidTarget?.Data.AsteroidId??-1,s.LayerAsteroidTarget?.Data.AsteroidId??-1,s.PlanTarget?.StationId??-1,s.PlanCommandId,s.AcceptedTarget?.StationId??-1,s.AcceptedCommandId,s.IsBuilding?1:0,s.IsDrilling?1:0,s.StationId??-1,s.Dead?1:0,s.Sector?.Models.Contains(s)==true?1:0,Trace.F(s.EffectiveMiningRate()),Trace.F(s.EffectiveMineCapacity()),Trace.F(s.EffectiveOreCreditPerUnit()),Trace.F(s.Controls.Yaw),Trace.F(s.Controls.Pitch),Trace.F(s.Controls.Roll),Trace.F(s.Controls.Throttle),s.Ammo,Trace.F(s.Fuel),s.Parts.Count,Random.Draws);
   var g=s.LayerBuildOrder;Trace.Add("lay-goal",s.Id,g?.ClusterId??-1,g is null?"none":Trace.V(g.Position),g is null?"none":Trace.F(g.ReachRadius));
  }
  foreach(var (id,r)in econRocks)Trace.Add("rock",id,Trace.F(r.OreRemaining),r.BuildingEffect is null?0:1,r.ConstructedStation?.StationId??-1,r.Sector?.Mineable.Contains(r)==true?1:0);
  for(int i=0;i<econEffects.Count;i++){var e=econEffects[i];Trace.Add("effect",e.Builder.Id,e.Target.Data.AsteroidId,i+1,Trace.D(e.StartTime),Trace.D(e.CompletionTime),Trace.V(e.Position),Trace.F(e.Radius),Trace.F(e.InnerAlpha),Trace.F(e.InnerIntensity),Trace.F(e.OuterIntensity),e.ConstructionCompleted?1:0,e.IsTerminated?1:0);}
  foreach(var side in Mission.Sides)Trace.Add("treasury",side.Id,side.Money);
  foreach(var sector in Mission.Sectors)foreach(var st in sector.StationRuntimes)if(!Stations.ContainsKey(st.StationId))Trace.Add("replacement",st.StationId,st.Type.StationTypeId,st.SideId,st.ClusterId,Trace.V(st.Center),Trace.F(st.ArmorFraction),Trace.F(st.ShieldFraction),st.Data.BpHull,st.Data.BpShield,Trace.O(st.Orientation),Trace.F(st.Radius),st.Type.SabmCapabilities);
 }
}
static class EconBench {
 public static void Run(JsonElement root,int warm,int ticks){
  var trace=new Trace{Enabled=false};var stdout=Console.Out;Console.SetOut(TextWriter.Null);var w=new World(root,trace);w.SetupOrders(root);w.SetupEcon(root);trace.Enabled=false;
  foreach(var row in root.GetProperty("econ").GetProperty("jobs").EnumerateArray())if(row.TryGetProperty("builder",out var rock)){
   w.ApplyEcon(JsonSerializer.SerializeToElement(new{mode="start",id=row.GetProperty("id").GetInt32(),rock=rock.GetInt32()}));
  }
  var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
  var mine=typeof(Sector).GetMethod("ResolveMining",flags)!.CreateDelegate<Action<double,float>>(w.Sector());
  var build=typeof(Sector).GetMethod("ResolveBuildingEffects",flags)!.CreateDelegate<Action<double>>(w.Sector());
  void Tick(){foreach(var ship in w.Ships)ship.Ore=0;mine(1001,.01f);build(1001);}
  for(int i=0;i<warm;i++)Tick();var sw=new System.Diagnostics.Stopwatch();long before=GC.GetAllocatedBytesForCurrentThread();sw.Start();for(int i=0;i<ticks;i++)Tick();sw.Stop();long bytes=GC.GetAllocatedBytesForCurrentThread()-before;
  trace.Enabled=true;w.DumpEcon();Console.SetOut(stdout);Console.WriteLine(JsonSerializer.Serialize(new{nanoseconds=sw.Elapsed.TotalNanoseconds/ticks,allocatedBytes=bytes,warm,ticks,state=trace.Output.ToString()}));
 }
}

sealed partial class CombatWorld {
 public bool StrategyEconomyEnabled=>Dock?.StrategyEconomyEnabled??false;
 public void StrategyOreSoldEvent(Ship ship,double ore,long credits)=>Dock?.StrategyOreSoldEvent(ship,ore,credits);
 public void MineAsteroidEvent(IAsteroidIgc rock,float fraction)=>Dock?.MineAsteroidEvent(rock,fraction);
 public void PaydayEvent(ISideIgc side,float money)=>Dock?.PaydayEvent(side,money);
 public void StationBuiltEvent(IAsteroidIgc rock,IShipIgc builder,IStationIgc station)=>Dock?.StationBuiltEvent(rock,builder,station);
}
