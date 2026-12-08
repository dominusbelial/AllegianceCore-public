using System.Globalization;
using System.Text;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Sim;
CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
if(args.Length>1&&args[1]=="catalog-orders"){CatalogOrders.Run(args[0]);return;}
if(args.Length>1&&args[1]=="catalog"){Catalog.Run(args[0]);return;}
var root=JsonDocument.Parse(File.ReadAllBytes(args[0])).RootElement;
if(args.Length>1&&args[1]=="bench"){Bench.Run(root,int.Parse(args[2]),int.Parse(args[3]));return;}
var trace=new Trace();var stdout=Console.Out;
try{Console.SetOut(TextWriter.Null);if(root.TryGetProperty("pure",out var pure)&&pure.GetBoolean()){Pure.Run(root,trace);}else if(root.TryGetProperty("orders",out var orders)&&orders.GetBoolean()){var w=new World(root,trace);w.SetupOrders(root);foreach(var c in root.GetProperty("steps").EnumerateArray()){w.ApplyOrders(c);if(c.GetProperty("mode").GetString()!="legal-order")w.DumpOrders();trace.Tick++;}}else if(root.TryGetProperty("chain",out var chain)&&chain.GetBoolean()){var combat=new CombatWorld(root,trace);var w=new World(root,trace,combat);combat.Dock=w;w.SetupOrders(root);
 foreach(var c in root.GetProperty("steps").EnumerateArray()){foreach(var a in c.GetProperty("before").EnumerateArray())w.ApplyTransit(a);if(c.TryGetProperty("orderBefore",out var orderBefore))foreach(var order in orderBefore.EnumerateArray())w.ApplyOrders(order);combat.Advance(c);foreach(var a in c.GetProperty("after").EnumerateArray())w.ApplyTransit(a);combat.State();w.Dump();w.DumpTransit();w.DumpOrders();trace.Tick++;}}else{var w=new World(root,trace);foreach(var c in root.GetProperty("steps").EnumerateArray()){w.ApplyTransit(c);w.Dump();w.DumpTransit();trace.Tick++;}}}finally{Console.SetOut(stdout);}
Console.Write(trace.Output);
sealed class Trace {
 public int Tick;public bool Enabled=true;public readonly StringBuilder Output=new();
 public static string F(float x)=>$"{BitConverter.SingleToUInt32Bits(x):x8}";
 public static string D(double x)=>$"{BitConverter.DoubleToUInt64Bits(x):x16}";
 public static string V(Allegiance.Core.Collision.Vector3 v)=>$"{F(v.X)}|{F(v.Y)}|{F(v.Z)}";
 public static string O(Orientation o)=>V(o.GetRight())+"|"+V(o.GetUp())+"|"+V(o.GetBackward());
 public void Add(string kind,params object?[] cells){if(Enabled)Output.Append(Tick).Append('|').Append(kind).Append('|').AppendJoin('|',cells).Append('\n');}
}
sealed class CountingRandom(int seed,Trace trace):Random(seed){public override float NextSingle(){float x=base.NextSingle();trace.Add("single",++Draws,Trace.F(x));return x;}public int Draws;public override double NextDouble(){double x=base.NextDouble();trace.Add("draw",++Draws,Trace.D(x));return x;}}
