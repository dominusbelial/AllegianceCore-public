using System.Globalization;
using System.Text;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Sim;
CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
if(args.Length>1&&args[1]=="catalog"){
    var file=IgcReader.ParseFile(args[0]);
    var kinds=new[]{IgcObjectType.MissileType,IgcObjectType.MineType,IgcObjectType.ProbeType,IgcObjectType.ChaffType,IgcObjectType.ProjectileType};
    Console.Write(JsonSerializer.Serialize(file.Records.Where(r=>kinds.Contains(r.Type)).Select(r=>new{kind=(int)r.Type,row=Convert.ToHexString(file.Body.Slice(r.PayloadOffset,r.Size).Span)})));return;
}
var root=JsonDocument.Parse(File.ReadAllBytes(args[0])).RootElement;
if(args.Length>1&&args[1]=="bench"){Bench.Run(root,int.Parse(args[2]),int.Parse(args[3]));return;}
var trace=new Trace();var originalOutput=Console.Out;
try{
 Console.SetOut(TextWriter.Null);
 var world=new World(root,trace);
 for(int i=0;i<root.GetProperty("steps").GetArrayLength();i++){trace.Tick=i;world.Apply(root.GetProperty("steps")[i]);world.Dump();}
}finally{Console.SetOut(originalOutput);}
Console.Write(trace.Output);
sealed class Trace {
    public int Tick;public bool Enabled=true;public readonly StringBuilder Output=new();
    public static string F(float x)=>$"{BitConverter.SingleToUInt32Bits(x):x8}";
    public static string D(double x)=>$"{BitConverter.DoubleToUInt64Bits(x):x16}";
    public static string V(Allegiance.Core.Collision.Vector3 v)=>$"{F(v.X)}|{F(v.Y)}|{F(v.Z)}";
    public static string O(Orientation o)=>V(o.GetRight())+"|"+V(o.GetUp())+"|"+V(-o.GetForward());
    public void Add(string kind,params object?[] cells){if(Enabled)Output.Append(Tick).Append('|').Append(kind).Append('|').AppendJoin('|',cells).Append('\n');}
}
sealed class CountingRandom(int seed,Trace trace):Random(seed){public int Draws;public override double NextDouble(){double v=base.NextDouble();trace.Add("draw",++Draws,Trace.D(v));return v;}}
