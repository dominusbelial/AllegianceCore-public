using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Allegiance.Core.Sim;
static class Bench {
 public static void Run(JsonElement root,int count,int ticks){
  var stdout=Console.Out;Console.SetOut(TextWriter.Null);var trace=new Trace{Enabled=false};var w=new World(root,trace);trace.Enabled=false;w.Host.ShipWarped=null;w.Host.ShipChangedCluster=null;
  var rng=new Random(root.GetProperty("seed").GetInt32());w.Host.WarpExitRandom=rng;
  var warps=w.Mission.Warps;var source=warps.Single(x=>x.Warp.WarpId==10);var dest=warps.Single(x=>x.Warp.WarpId==11);
  var ships=w.Ships.Take(count).ToArray();
  void Step(){foreach(var s in ships){s.PlayerWarpState=WarpState.Ready;w.Host.HitWarpEvent(s,source);}foreach(var s in ships){s.PlayerWarpState=WarpState.Ready;w.Host.HitWarpEvent(s,dest);}}
  for(int i=0;i<100;i++)Step();
  GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();long bytes=GC.GetAllocatedBytesForCurrentThread();long started=Stopwatch.GetTimestamp();
  for(int i=0;i<ticks;i++)Step();
  double seconds=Stopwatch.GetElapsedTime(started).TotalSeconds;bytes=GC.GetAllocatedBytesForCurrentThread()-bytes;
  var state=new StringBuilder();foreach(var s in ships)state.Append(s.Id).Append('|').Append(Trace.V(s.Position)).Append('|').Append(Trace.V(s.Velocity)).Append('|').Append(Trace.O(s.Orientation)).Append('|').Append(Trace.F(s.TurnRates[2])).Append('\n');state.Append(Trace.D(rng.NextDouble())).Append('\n');
  Console.SetOut(stdout);Console.Write(JsonSerializer.Serialize(new{ships=count,ticks,transits=2L*count*ticks,microsecondsPerTick=seconds*1e6/ticks,managedBytes=bytes,state=state.ToString()}));
 }
}
