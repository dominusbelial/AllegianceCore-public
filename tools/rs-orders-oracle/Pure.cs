using System.Reflection;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using G=Allegiance.Core.Sim.NativeGotoPlan;
static class Pure {
 public static float F(JsonElement v)=>BitConverter.UInt32BitsToSingle(v.GetUInt32());
 public static Vector3 V(JsonElement v)=>new(F(v[0]),F(v[1]),F(v[2]));
 public static Orientation O(JsonElement v){var o=new Orientation();o.SetBasis(F(v[0]),F(v[1]),F(v[2]),F(v[3]),F(v[4]),F(v[5]),F(v[6]),F(v[7]),F(v[8]));return o;}
 public static G.Mover Mover(JsonElement v){var t=v.GetProperty("turn");return new(V(v.GetProperty("position")),V(v.GetProperty("velocity")),O(v.GetProperty("orientation")),F(v.GetProperty("radius")),new(F(t[0]),F(t[1]),F(t[2]),F(t[3]),F(t[4]),F(t[5]),F(t[6]),F(t[7]),F(t[8])),F(v.GetProperty("maxRoll")),F(v.GetProperty("torqueRoll")),F(v.GetProperty("rateRoll")),v.GetProperty("experimental").GetBoolean());}
 public static G.Target Target(JsonElement v)=>new(v.GetProperty("key").GetInt32(),v.GetProperty("cluster").GetInt16(),(G.Kind)v.GetProperty("kind").GetInt32(),(G.Objective)v.GetProperty("objective").GetInt32(),V(v.GetProperty("position")),F(v.GetProperty("radius")),V(v.GetProperty("velocity")),V(v.GetProperty("axis")),v.GetProperty("pickup").GetBoolean(),v.GetProperty("warpDestination").GetInt16(),v.GetProperty("present").GetBoolean());
 public static G.Obstacle[] Obstacles(JsonElement v)=>v.EnumerateArray().Select(o=>new G.Obstacle(o.GetProperty("key").GetInt32(),(G.Kind)o.GetProperty("kind").GetInt32(),V(o.GetProperty("position")),V(o.GetProperty("velocity")),F(o.GetProperty("radius")),o.GetProperty("ignore").GetBoolean())).ToArray();
 public static DockApproach.DockBay[] Bays(JsonElement v)=>v.EnumerateArray().Select(b=>new DockApproach.DockBay(V(b[0]),V(b[1]))).ToArray();
 public static void Result(Trace trace,int ship,G.Result r,int mask,int warp,int draws)=>trace.Add("planner",ship,mask,warp,Trace.F(r.Controls.Yaw),Trace.F(r.Controls.Pitch),Trace.F(r.Controls.Roll),Trace.F(r.Controls.Throttle),r.Buttons,r.Done?1:0,r.WantBoost?1:0,r.Step.Mask,r.Step.BayIndex,Trace.V(r.Step.Goal),Trace.V(r.Step.Facing),draws);
 public static void Run(JsonElement root,Trace trace){G.Waypoints state=default;foreach(var c in root.GetProperty("steps").EnumerateArray()){
  var mover=Mover(c.GetProperty("mover"));var target=Target(c.GetProperty("target"));var obstacles=Obstacles(c.GetProperty("obstacles"));var bays=Bays(c.GetProperty("bays"));var op=c.GetProperty("op").GetString();
  if(op=="route"){
   var edges=c.GetProperty("edges").EnumerateArray().Select(e=>new G.Edge(e.GetProperty("from").GetInt16(),e.GetProperty("to").GetInt16(),e.GetProperty("warp").GetInt16(),V(e.GetProperty("position")),e.GetProperty("visible").GetBoolean())).ToArray();
   var clusters=c.GetProperty("clusters").EnumerateArray().Select(e=>new G.Cluster(e[0].GetInt16(),e[1].GetBoolean())).ToArray();
   var path=G.FindPath(c.GetProperty("cluster").GetInt16(),target.Cluster,mover.Position,c.GetProperty("coward").GetBoolean(),edges,clusters,new G.Path[Math.Max(1,edges.Length*edges.Length+1)],new short[clusters.Length+1]);trace.Add("path",900,path);
  } else if(op=="legacy-dock"){
   float dt=Math.Max(F(c.GetProperty("options").GetProperty("dt")),.001f);
   float back=F(c.GetProperty("options").GetProperty("back"));float speed=mover.Velocity.Length();float distance=G.StoppingDistance(mover,back);var rest=speed>.1f?mover.Position+mover.Velocity*(distance/speed):mover.Position;
   var step=DockApproach.DockStation(mover.Position,mover.Velocity,mover.Orientation,target.Position,bays,bays.Length,distance,rest,mover.Radius+target.Radius+10,mover.Turn.RateYaw,mover.Turn.RatePitch,false);
   var controls=DockApproach.Steer(step,mover.Position,mover.Orientation,mover.Velocity,distance,dt:dt,maxTurnRateRoll:mover.MaxRoll,turnState:mover.Turn);
   var buttons=DockApproach.MovementButtons(step,mover.Position,mover.Orientation,mover.Velocity,mover.Turn);
   trace.Add("legacy-dock",900,Trace.F(controls.Yaw),Trace.F(controls.Pitch),Trace.F(controls.Roll),Trace.F(controls.Throttle),buttons);
  } else if(op=="legacy"){
   var ship=new Ship(900,DataHullTypeIGC.Decode(Convert.FromHexString(root.GetProperty("hull").GetString()!)),mover.Position,mover.Velocity,mover.Orientation);
   var previous=c.GetProperty("previous");ship.Controls=new(F(previous[0]),F(previous[1]),F(previous[2]),F(previous[3]));
   var a=c.GetProperty("legacy");typeof(Ship).GetMethod("SteerToward",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(ship,[target.Position,F(a[0]),F(a[1]),a[2].GetBoolean()]);
   bool dodged=ShipDodgeLaw.TryComputeDodgeGoal(new(mover.Position,mover.Velocity,mover.Radius+1,mover.Turn.Mass>0?mover.Turn.Thrust/mover.Turn.Mass:0),obstacles.Select(o=>new ShipDodgeLaw.Obstacle(o.Position,o.Velocity,o.Radius,o.Ignore)),520,3,out var goal);
   trace.Add("legacy",900,Trace.F(ship.Controls.Yaw),Trace.F(ship.Controls.Pitch),Trace.F(ship.Controls.Roll),Trace.F(ship.Controls.Throttle),dodged?1:0,Trace.V(goal),0);
  } else {
   if(c.GetProperty("reset").GetBoolean())state.Reset();
   bool refresh=state.Refresh(c.GetProperty("cluster").GetInt16(),target);if(c.TryGetProperty("warp",out var warp))state.SetWarp(warp.GetInt16());trace.Add("waypoints",900,refresh?1:0,state.Mask,state.WarpId);
   var o=c.GetProperty("options");var r=G.Execute(mover,target,bays,obstacles,F(o.GetProperty("dt")),F(o.GetProperty("back")),o.GetProperty("boost").GetBoolean(),o.GetProperty("dodge").GetBoolean(),o.GetProperty("active").GetBoolean(),o.GetProperty("pending").GetBoolean(),o.GetProperty("boostTarget").ValueKind==JsonValueKind.Null?null:V(o.GetProperty("boostTarget")));
   Result(trace,900,r,state.Mask,state.WarpId,0);
  }
  trace.Tick++;
 }}
}
