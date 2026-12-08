using System.Diagnostics;
using System.Text.Json;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using G=Allegiance.Core.Sim.NativeGotoPlan;
static class Bench {
 public static void Run(JsonElement root,int ships,int ticks){
  var cases=root.GetProperty("steps").EnumerateArray().ToArray();
  var movers=cases.Select(c=>Pure.Mover(c.GetProperty("mover"))).ToArray();var targets=cases.Select(c=>Pure.Target(c.GetProperty("target"))).ToArray();var obstacles=cases.Select(c=>Pure.Obstacles(c.GetProperty("obstacles"))).ToArray();var bays=cases.Select(c=>Pure.Bays(c.GetProperty("bays"))).ToArray();
  var results=new G.Result[ships];var waypoints=new G.Waypoints[ships];
  void Tick(int tick){for(int i=0;i<ships;i++){
   var target=targets[i] with{Position=targets[i].Position with{X=targets[i].Position.X+tick*.001f}};
   waypoints[i].Refresh(1,target);results[i]=G.Execute(movers[i],target,bays[i],obstacles[i],.05f,.5f);
  }}
  for(int tick=0;tick<100;tick++)Tick(tick);
  long allocated=GC.GetAllocatedBytesForCurrentThread(),begin=Stopwatch.GetTimestamp();
  for(int tick=0;tick<ticks;tick++)Tick(tick);
  long end=Stopwatch.GetTimestamp(),bytes=GC.GetAllocatedBytesForCurrentThread()-allocated;
  var trace=new Trace();for(int i=0;i<ships;i++)Pure.Result(trace,i,results[i],waypoints[i].Mask,waypoints[i].WarpId,0);
  Console.Write(JsonSerializer.Serialize(new{nsPerTick=(end-begin)*1e9/Stopwatch.Frequency/ticks,managedBytes=bytes,state=trace.Output.ToString()}));
 }
}
