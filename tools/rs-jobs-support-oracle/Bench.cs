// RS-H46B support-job tick benchmark — the C# arm (brief item 5). Drives the
// pristine production methods through cached reflection (no compiled seam
// exists; the dispatch cost is part of this arm's harness and is reported as
// such). The same per-tick workload as the Rust bench: wingman travel scan,
// nanite repair plot, resupply trigger ask.
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;

static class Bench {
 static readonly BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
 static object? Field(object o,string name)=>o.GetType().GetField(name,Flags)!.GetValue(o);
 public static string Run(JsonElement root,int n,int ticks){
  var world=new World(root,new Trace(){Enabled=false});
  var ships=world.Ships;
  var wingmen=ships.Take(n/2).ToList();
  var repairers=ships.Skip(n/2).Take(n/4).ToList();
  var resuppliers=ships.Skip(n/2+n/4).Take(n-n/2-n/4).ToList();
  var enemy=world.Ship(901);var target=world.Ship(902);target.SetFraction(0.5f);
  // Setup: the same orders the Rust bench pre-arms.
  foreach(var s in wingmen)s.SetWingmanAttackOrder(enemy);
  foreach(var s in repairers)s.SetRepairOrder(target);
  var travel=typeof(Ship).GetMethod("UpdateWingmanTravel",Flags)!;
  var repair=typeof(Ship).GetMethod("UpdateWingmanRepair",Flags)!;
  var resupply=typeof(Ship).GetMethod("TryStartAmmoResupply",Flags)!;
  var cooldown=typeof(Ship).GetField("_wingmanCheckCooldown",Flags)!;
  var gotoField=typeof(Ship).GetField("_gotoWaypoint",Flags)!;
  var ammo=typeof(Ship).GetField("_isGettingAmmo",Flags)!;
  var gotoOrder=new GotoOrder(GotoKind.Waypoint,0,Vector3.Zero);
  void Step(double now){
   foreach(var s in wingmen){cooldown.SetValue(s,0);gotoField.SetValue(s,gotoOrder);travel.Invoke(s,[now]);}
   foreach(var s in repairers)repair.Invoke(s,[now,0.05f]);
   foreach(var s in resuppliers){ammo.SetValue(s,false);resupply.Invoke(s,[now]);}
  }
  double now=1000;
  for(int t=0;t<100;t++){Step(now);now+=0.05;}   // warmup
  long before=GC.GetTotalAllocatedBytes(false);
  var sw=Stopwatch.StartNew();
  for(int t=0;t<ticks;t++){Step(now);now+=0.05;}
  sw.Stop();
  long alloc=GC.GetTotalAllocatedBytes(false)-before;
  double ns=(long)(sw.Elapsed.TotalSeconds*1_000_000_000)/(double)ticks;
  return JsonSerializer.Serialize(new{csharp=new{ships=n,ticks,nsPerTick=ns,nsPerDroneTick=ns/n,allocationBytesPerTick=alloc/(double)ticks}});
 }
}
