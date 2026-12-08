using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Sim;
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
}
static class Chain {
 public static void Run(JsonElement root,Trace trace){
  var combat=new CombatWorld(root,trace);var dock=new World(root,trace,combat);combat.Dock=dock;
  for(int i=0;i<root.GetProperty("steps").GetArrayLength();i++){
   trace.Tick=i;var c=root.GetProperty("steps")[i];
   foreach(var a in c.GetProperty("before").EnumerateArray())dock.Apply(a);
   combat.Advance(c);
   foreach(var a in c.GetProperty("after").EnumerateArray())dock.Apply(a);
   combat.State();dock.Dump();
  }
 }
}
