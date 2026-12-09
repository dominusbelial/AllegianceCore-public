// RS-H46B support-jobs differential runner: one scripted tape in, the raw-bit
// trace out (stdout). The Rust driver (main.rs + support.rs) reads the same
// tape; check.py compares the two traces byte for byte.
using System.Globalization;
using System.Text.Json;
CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
var root=JsonDocument.Parse(File.ReadAllBytes(args[0])).RootElement;
if(args.Length>1&&args[1]=="bench"){Console.Write(Bench.Run(root,int.Parse(args[2]),int.Parse(args[3])));return;}
var trace=new Trace();var stdout=Console.Out;
try{
 Console.SetOut(TextWriter.Null);   // RetaskAutopilotAfterRelaunch logs to console; keep the trace clean
 var world=new World(root,trace);
 foreach(var c in root.GetProperty("steps").EnumerateArray()){
  world.Apply(c);
  // The chat-only and pure-function steps publish no ship state (Rust parity).
  var mode=c.GetProperty("mode").GetString();
  if(mode!="combat"&&mode!="cue"&&mode!="canland")world.Dump();
  trace.Tick++;}
}finally{Console.SetOut(stdout);}
Console.Write(trace.Output);
