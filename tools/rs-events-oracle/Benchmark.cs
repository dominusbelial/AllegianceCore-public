using System.Text.Json.Nodes;
using Allegiance.Core.Sim;

internal static partial class Program {
 // Cache delegates and preconstruct simulation inputs outside the measured
 // window. Reflection lookup, JSON parsing and projectile construction are
 // harness work, not event fan-out. Every timed call is production code.
 static void Benchmark(JsonNode root,TextWriter console){
  var step=root["steps"]![0]!;Tick=(uint)Int(step["tick"]);Now=Float(step["now"],Tick/20f);Set("_loopIterations",(long)Tick);Set("TestUpdateCadenceClock",(Func<double>)(()=>Now));
  var shots=Array(step,"actions").Select(n=>Projectile(n!)).ToArray();
  Action Bind(string name)=>(Action)ST.GetMethod(name,F)!.CreateDelegate(typeof(Action),Server);
  var begin=Bind("BeginBroadcastSnapshot");var complete=Bind("CompleteBroadcastSnapshot");var flush=Bind("FlushBroadcastSnapshots");
  var send=(Action<Projectile>)ST.GetMethod("BroadcastProjectileInstance",F)!.CreateDelegate(typeof(Action<Projectile>),Server);
  void FireTick(){begin();foreach(var shot in shots)send(shot);complete();flush();}
  for(int i=0;i<100;i++)FireTick();GC.Collect();long allocated=GC.GetTotalAllocatedBytes(true);var timer=System.Diagnostics.Stopwatch.StartNew();int count=Int(root["iterations"],1000);
  for(int i=0;i<count;i++)FireTick();timer.Stop();console.WriteLine($"ns_per_tick={timer.Elapsed.TotalNanoseconds/count:F2} bytes_per_tick={(GC.GetTotalAllocatedBytes(true)-allocated)/(double)count:F2}");
 }
}
