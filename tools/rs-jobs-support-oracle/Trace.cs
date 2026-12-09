// RS-H46B support-jobs differential trace. Raw f32/f64 bits, field order and
// draw accounting exact (the RS-H45 orders-oracle pattern).
using System.Text;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;

sealed class Trace {
 public int Tick;public bool Enabled=true;public readonly StringBuilder Output=new();
 public static string F(float x)=>$"{BitConverter.SingleToUInt32Bits(x):x8}";
 public static string D(double x)=>$"{BitConverter.DoubleToUInt64Bits(x):x16}";
 public static string V(Allegiance.Core.Collision.Vector3 v)=>$"{F(v.X)}|{F(v.Y)}|{F(v.Z)}";
 public void Add(string kind,params object?[] cells){if(Enabled)Output.Append(Tick).Append('|').Append(kind).Append('|').AppendJoin('|',cells).Append('\n');}
}
// Every random draw is published; the support slice is expected to draw zero.
sealed class CountingRandom(int seed,Trace trace):Random(seed){
 public override float NextSingle(){float x=base.NextSingle();trace.Add("single",++Draws,Trace.F(x));return x;}
 public int Draws;
 public override double NextDouble(){double x=base.NextDouble();trace.Add("draw",++Draws,Trace.D(x));return x;}
}
