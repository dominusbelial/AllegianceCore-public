using System.Globalization;
using System.Text;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Sim;
CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
var root=JsonDocument.Parse(File.ReadAllBytes(args[0])).RootElement;
if(args.Length>1&&args[1]=="bench"){Bench.Run(root,int.Parse(args[2]),int.Parse(args[3]));return;}
var stdout=Console.Out;var trace=new Trace();
try {
 Console.SetOut(TextWriter.Null);
 CombatWorld? combat=root.TryGetProperty("chain",out var chain)&&chain.GetBoolean()?new(root,trace):null;
 var world=new World(root,trace,combat);if(combat is not null)combat.Dock=world;world.SetupOrders(root);world.SetupEcon(root);world.SetupFlight(root);
 foreach(var step in root.GetProperty("steps").EnumerateArray()){
  if(combat is not null){
   trace.Enabled=false;
   foreach(var c in step.GetProperty("before").EnumerateArray())world.ApplyTransit(c);
   if(step.TryGetProperty("orderBefore",out var orders))foreach(var c in orders.EnumerateArray())world.ApplyOrders(c);
   if(step.TryGetProperty("econBefore",out var econ))foreach(var c in econ.EnumerateArray())world.ApplyEcon(c);
   combat.Advance(step);
   foreach(var c in step.GetProperty("after").EnumerateArray())world.ApplyTransit(c);
   if(step.TryGetProperty("econAfter",out var econAfter))foreach(var c in econAfter.EnumerateArray())world.ApplyEcon(c);
   trace.Enabled=true;
   if(step.TryGetProperty("flight",out var commands))foreach(var c in commands.EnumerateArray())world.ApplyFlight(c);
  }else world.ApplyFlight(step);
  world.DumpFlight();trace.Tick++;
 }
} finally {Console.SetOut(stdout);}
Console.Write(trace.Output);
sealed class Trace {
 public int Tick;public bool Enabled=true;public readonly StringBuilder Output=new();
 public static string F(float x)=>$"{BitConverter.SingleToUInt32Bits(x):x8}";
 public static string D(double x)=>$"{BitConverter.DoubleToUInt64Bits(x):x16}";
 public static string V(Allegiance.Core.Collision.Vector3 v)=>$"{F(v.X)}|{F(v.Y)}|{F(v.Z)}";
 public static string O(Orientation o)=>V(o.GetRight())+"|"+V(o.GetUp())+"|"+V(o.GetBackward());
 public void Add(string kind,params object?[] cells){if(Enabled)Output.Append(Tick).Append('|').Append(kind).Append('|').AppendJoin('|',cells).Append('\n');}
}
sealed class CountingRandom(int seed,Trace trace):Random(seed){
 public int Draws;
 public override double NextDouble(){double x=base.NextDouble();Draws++;trace.Add("draw",Draws,Trace.D(x));return x;}
 public override float NextSingle(){float x=base.NextSingle();Draws++;trace.Add("single",Draws,Trace.F(x));return x;}
}
