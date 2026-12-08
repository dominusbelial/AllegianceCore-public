using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Collision;
static class Bench {
 public static void Run(JsonElement root,int count,int ticks){
  var trace=new Trace{Enabled=false};var world=new World(root,trace);
  var mt=DataMissileTypeIGC.Decode(Convert.FromHexString(root.GetProperty("types")[0].GetProperty("row").GetString()!)) with{Lifespan=1000000,BlastPower=0};
  var nt=DataMineTypeIGC.Decode(Convert.FromHexString(root.GetProperty("types")[1].GetProperty("row").GetString()!)) with{Lifespan=1000000};
  var missiles=new Missile[count];var mines=new Mine[count];
  for(int i=0;i<count;i++){
   missiles[i]=new((short)(1000+i),world.Sector,mt,Vector3.Zero,Vector3.Zero,new(0,0,-1),1000,world.Ships[0],world.Ships[1]);
   mines[i]=new((short)(2000+i),world.Sector,nt,Vector3.Zero,1000,world.Ships[0]);
  }
  void Tick(int tick){double now=1000+(tick+1)*.01;for(int i=0;i<count;i++){missiles[i].Update(now);mines[i].ReduceStrength(.001f);}}
  for(int t=0;t<100;t++)Tick(t);
  var sw=new Stopwatch();long allocation=GC.GetAllocatedBytesForCurrentThread();sw.Start();
  for(int t=100;t<100+ticks;t++)Tick(t);
  sw.Stop();allocation=GC.GetAllocatedBytesForCurrentThread()-allocation;
  var output=new StringBuilder();for(int i=0;i<count;i++){var m=missiles[i];output.Append(Trace.V(m.Position)).Append('|').Append(Trace.V(m.Velocity)).Append('|').Append(Trace.O((Orientation)World.Field(m,"_orientation")!)).Append('|').Append(Trace.F((float)World.Field(m,"_impactTime")!)).Append('|').Append(Trace.D(m.LastUpdate)).Append('|').Append(Trace.F(mines[i].Fraction)).Append('\n');}
  Console.Write(JsonSerializer.Serialize(new{nsPerTick=sw.Elapsed.TotalNanoseconds/ticks,allocatedBytes=allocation,state=output.ToString()}));
 }
}
