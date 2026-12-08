using System.Globalization;
using System.Text;
using System.Text.Json;
using Allegiance.Core.Sim;
CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
if(args.Length>1 && args[1]=="catalog") {
    var file=Allegiance.Core.IgcReader.ParseFile(args[0]);
    var projectiles=file.Records.Where(r=>r.Type==Allegiance.Core.IgcObjectType.ProjectileType).ToDictionary(r=>Allegiance.Core.DataProjectileTypeIGC.Decode(file.Body.Slice(r.PayloadOffset,r.Size).Span).ProjectileTypeId,r=>Convert.ToHexString(file.Body.Slice(r.PayloadOffset,r.Size).Span));
    var weapons=file.Records.Where(r=>r.Type==Allegiance.Core.IgcObjectType.PartType && r.Size==424).Select(r=>{var row=file.Body.Slice(r.PayloadOffset,r.Size);var p=Allegiance.Core.DataPartTypeIGC.Decode(row.Span);return new{part=Convert.ToHexString(row.Span),projectile=projectiles[((Allegiance.Core.DataPartTypeIGC.Weapon)p.Type).ProjectileTypeId]};}).ToArray();
    Console.Write(JsonSerializer.Serialize(weapons));return;
}
var root=JsonDocument.Parse(File.ReadAllBytes(args[0])).RootElement;
if(args.Length>1 && args[1]=="bench"){Bench.Run(root,int.Parse(args[2]),int.Parse(args[3]));return;}
var trace=new Trace();
var world=new World(root,trace);
for(int i=0;i<root.GetProperty("steps").GetArrayLength();i++)
{
    trace.Tick=i;world.Apply(root.GetProperty("steps")[i]);world.Dump();
}
Console.Write(trace.Output);
sealed class Trace
{
    public int Tick;public bool Enabled=true;public readonly StringBuilder Output=new();
    public static string F(float f)=>$"{BitConverter.SingleToUInt32Bits(f):x8}";
    public static string D(double f)=>$"{BitConverter.DoubleToUInt64Bits(f):x16}";
    public static string V(Allegiance.Core.Collision.Vector3 v)=>$"{F(v.X)}|{F(v.Y)}|{F(v.Z)}";
    public static string O(Allegiance.Core.Sim.Orientation o)=>V(o.GetRight())+"|"+V(o.GetUp())+"|"+V(-o.GetForward());
    public void Add(string kind,params object?[] cells){if(Enabled)Output.Append(Tick).Append('|').Append(kind).Append('|').AppendJoin('|',cells).Append('\n');}
}
sealed class CountingRandom(int seed,Trace trace):Random(seed)
{
    public int Draws;
    public override double NextDouble(){double value=base.NextDouble();trace.Add("draw",++Draws,Trace.D(value));return value;}
}
