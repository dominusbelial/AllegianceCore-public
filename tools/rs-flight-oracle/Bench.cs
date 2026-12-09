using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Allegiance.Core.Collision;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
static class Bench {
 public static void Run(JsonElement root,int ships,int rounds){
  var stdout=Console.Out;Console.SetOut(TextWriter.Null);
  var trace=new Trace{Enabled=false};var w=new World(root,trace);w.SetupFlight(root);trace.Enabled=false;w.Server._testSendCapture=(_,_)=>{};
  var ids=w.Ships.Take(ships).Select(s=>new ConnectionId((uint)s.Id)).ToArray();
  foreach(var s in w.Ships)s.Position=new(1000,0,0);
  var packets=Enumerable.Range(0,rounds+100).Select(round=>{
   uint time=(uint)(1_000_000+round*50);return FedPacket.Pack([new ShipUpdate{Time=time,Cookie=0,Payload=ClientShipUpdate.FromPose(time,new(1000,0,0),Vector3.Zero,new(),0,new(0,0,0,-1),[0,0,0],0)}.Encode()]);}).ToArray();
  var field=w.Server.GetType().GetField("_simNow",BindingFlags.Instance|BindingFlags.NonPublic)!;
  void Tick(int r){field.SetValue(w.Server,(1_000_000+r*50)/1000d);foreach(var peer in ids)w.Server.TestProcessDatagram(peer,packets[r]);}
  for(int r=0;r<100;r++)Tick(r);
  var sw=new Stopwatch();long allocated=GC.GetAllocatedBytesForCurrentThread();sw.Start();
  for(int r=100;r<rounds+100;r++)Tick(r);
  sw.Stop();allocated=GC.GetAllocatedBytesForCurrentThread()-allocated;var state=new StringBuilder();
  foreach(var id in ids){var p=World.Call(w.Server,"EnsurePeerUpdate",id)!;long accepted=(long)World.Field(p,"Accepted")!;if(accepted!=rounds+100)throw new InvalidDataException("bench pose rejected");state.Append(id.Value).Append(':').Append((uint)World.Field(p,"LastClientTime")!).Append(':').Append(accepted).Append(';');}
  Console.SetOut(stdout);Console.WriteLine(JsonSerializer.Serialize(new{language="C#",ships=ids.Length,commands=(long)rounds*ids.Length,nsPerCommand=sw.Elapsed.TotalNanoseconds/(rounds*ids.Length),allocatedBytes=allocated,state=state.ToString()}));
 }
}
