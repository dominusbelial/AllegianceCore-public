using System.Globalization;
using System.Text;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Sim;
CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
if(args.Length>1&&args[1]=="catalog-econ"){CatalogEcon.Run(args[0]);return;}
if(args.Length>1&&args[1]=="catalog-orders"){CatalogOrders.Run(args[0]);return;}
if(args.Length>1&&args[1]=="catalog"){Catalog.Run(args[0]);return;}
var root=JsonDocument.Parse(File.ReadAllBytes(args[0])).RootElement;
if(args.Length>1&&args[1]=="bench"){EconBench.Run(root,int.Parse(args[2]),int.Parse(args[3]));return;}
var trace=new Trace();var stdout=Console.Out;
try {
 Console.SetOut(TextWriter.Null);
 if(root.TryGetProperty("chain",out var chain)&&chain.GetBoolean()){
  var combat=new CombatWorld(root,trace);var w=new World(root,trace,combat);combat.Dock=w;w.SetupOrders(root);w.SetupEcon(root);
  foreach(var c in root.GetProperty("steps").EnumerateArray()){
   foreach(var action in c.GetProperty("before").EnumerateArray())w.ApplyTransit(action);
   if(c.TryGetProperty("orderBefore",out var orders))foreach(var action in orders.EnumerateArray())w.ApplyOrders(action);
   if(c.TryGetProperty("econBefore",out var jobs))foreach(var action in jobs.EnumerateArray())w.ApplyEcon(action);
   combat.Advance(c);
   foreach(var action in c.GetProperty("after").EnumerateArray())w.ApplyTransit(action);
   if(c.TryGetProperty("econAfter",out var jobsAfter))foreach(var action in jobsAfter.EnumerateArray())w.ApplyEcon(action);
   combat.State();w.Dump();w.DumpTransit();w.DumpOrders();w.DumpEcon();trace.Tick++;
  }
 } else {
  var w=new World(root,trace);w.SetupOrders(root);w.SetupEcon(root);
  foreach(var c in root.GetProperty("steps").EnumerateArray()){w.ApplyEcon(c);w.DumpEcon();trace.Tick++;}
 }
}finally{Console.SetOut(stdout);}
Console.Write(root.TryGetProperty("chain",out _)?trace.Output.ToString():string.Join("\n",trace.Output.ToString().Split("\n",StringSplitOptions.RemoveEmptyEntries).Where(line=>new[]{"job","lay-goal","rock","effect","treasury","replacement","ore-report","payday","sale","draw","single","deploy","layer-kill","built","build-start","build-stop"}.Contains(line.Split('|')[1])))+"\n");

sealed class Trace {
 public int Tick;public bool Enabled=true;public readonly StringBuilder Output=new();
 public static string F(float x)=>$"{BitConverter.SingleToUInt32Bits(x):x8}";
 public static string D(double x)=>$"{BitConverter.DoubleToUInt64Bits(x):x16}";
 public static string V(Allegiance.Core.Collision.Vector3 v)=>$"{F(v.X)}|{F(v.Y)}|{F(v.Z)}";
 public static string O(Orientation o)=>V(o.GetRight())+"|"+V(o.GetUp())+"|"+V(o.GetBackward());
 public void Add(string kind,params object?[] cells){if(Enabled)Output.Append(Tick).Append('|').Append(kind).Append('|').AppendJoin('|',cells).Append('\n');}
}
sealed class CountingRandom(int seed,Trace trace):Random(seed){public override float NextSingle(){float x=base.NextSingle();trace.Add("single",++Draws,Trace.F(x));return x;}public int Draws;public override double NextDouble(){double x=base.NextDouble();trace.Add("draw",++Draws,Trace.D(x));return x;}}
