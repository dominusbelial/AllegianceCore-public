using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Allegiance.Core.Sim;
static class Bench {
 public static void Run(JsonElement root,int count,int ticks){
  var output=Console.Out;Console.SetOut(TextWriter.Null);var trace=new Trace{Enabled=false};var w=new World(root,trace);trace.Enabled=false;
  var sector=w.Sector();var flags=BindingFlags.Instance|BindingFlags.NonPublic;
  var rescue=sector.GetType().GetMethod("ResolveRescueEvents",flags)!.CreateDelegate<Func<bool>>(sector);
  var docks=sector.GetType().GetMethod("ResolveDockCollisions",flags)!.CreateDelegate<Action<double>>(sector);
  var done=(HashSet<Ship>)World.Field(sector,"_shipRescueDone")!;var pending=(List<(Ship Rescuee,Ship Rescuer)>)World.Field(sector,"_pendingRescues")!;
  // Bind the ORIGINAL production search once; reflection is outside timing.
  var home=w.Server.GetType().GetMethod("FindFriendlyStation",flags)!.CreateDelegate<Func<Ship,Allegiance.Core.DataStationIGC?>>(w.Server);w.Host.RescueDestination=s=>home(s)is not null;
  w.Host.ShipDocked=null;
  void Tick(){foreach(var s in w.Ships)s.StationId=null;done.Clear();pending.Clear();rescue();docks(1001.0);}
  for(int t=0;t<100;t++)Tick();var sw=new Stopwatch();long alloc=GC.GetAllocatedBytesForCurrentThread();sw.Start();for(int t=0;t<ticks;t++)Tick();sw.Stop();alloc=GC.GetAllocatedBytesForCurrentThread()-alloc;
  trace.Enabled=true;w.Dump();trace.Add("pairs",string.Join(',',pending.Select(p=>$"{p.Rescuee.Id}:{p.Rescuer.Id}")));Console.SetOut(output);
  Console.Write(JsonSerializer.Serialize(new{nsPerTick=sw.Elapsed.TotalNanoseconds/ticks,allocatedBytes=alloc,state=trace.Output.ToString()}));
 }
}
