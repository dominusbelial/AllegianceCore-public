using System.Globalization;
using System.Text;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Sim;
CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
if(args.Length>1&&args[1]=="private-classes"){Private.Catalog(args[0]);return;}
if(args.Length>1&&args[1]=="catalog") {
 var f=IgcReader.ParseFile(args[0]);Console.Write(JsonSerializer.Serialize(f.Records.Where(r=>r.Type is IgcObjectType.HullType or IgcObjectType.StationType).Select(r=>new{kind=(int)r.Type,row=Convert.ToHexString(f.Body.Slice(r.PayloadOffset,r.Size).Span)})));return;
}
var root=JsonDocument.Parse(File.ReadAllBytes(args[0])).RootElement;
if(args.Length>1&&args[1]=="bench"){Bench.Run(root,int.Parse(args[2]),int.Parse(args[3]));return;}
var trace=new Trace();var stdout=Console.Out;
try{Console.SetOut(TextWriter.Null);if(root.TryGetProperty("chain",out var chain)&&chain.GetBoolean()){Chain.Run(root,trace);}else{var w=new World(root,trace);foreach(var c in root.GetProperty("steps").EnumerateArray()){w.Apply(c);w.Dump();trace.Tick++;}}}finally{Console.SetOut(stdout);}
Console.Write(trace.Output);
sealed class Trace {
 public int Tick;public bool Enabled=true;public readonly StringBuilder Output=new();
 public static string F(float x)=>$"{BitConverter.SingleToUInt32Bits(x):x8}";
 public static string D(double x)=>$"{BitConverter.DoubleToUInt64Bits(x):x16}";
 public static string V(Allegiance.Core.Collision.Vector3 v)=>$"{F(v.X)}|{F(v.Y)}|{F(v.Z)}";
 public static string O(Orientation o)=>V(o.GetRight())+"|"+V(o.GetUp())+"|"+V(o.GetBackward());
 public void Add(string kind,params object?[] cells){if(Enabled)Output.Append(Tick).Append('|').Append(kind).Append('|').AppendJoin('|',cells).Append('\n');}
}
sealed class CountingRandom(int seed,Trace trace):Random(seed){public int Draws;public override double NextDouble(){double x=base.NextDouble();trace.Add("draw",++Draws,Trace.D(x));return x;}}
