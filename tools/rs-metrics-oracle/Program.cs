using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using MetricsOracle.Profiling;
using Log=MetricsOracle.Core.ConsoleLog;
namespace MetricsOracle;
internal static partial class Program {
 static readonly BindingFlags Flags=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
 static JsonNode Root=null!; static string Dir=""; static readonly StringBuilder State=new();
 static double D(JsonNode? n,double fallback=0)=>n?.GetValue<double>()??fallback;
 static long L(JsonNode? n,long fallback=0)=>n?.GetValue<long>()??fallback;
 static int I(JsonNode? n,int fallback=0)=>(int)D(n,fallback);
 static bool B(JsonNode? n,bool fallback=false)=>n?.GetValue<bool>()??fallback;
 static string S(JsonNode? n,string fallback="")=>n?.GetValue<string>()??fallback;
 static JsonArray A(JsonNode? n)=>n?.AsArray()??new();
 static Vector3 V(JsonNode? n)=>n is null?Vector3.Zero:new((float)D(n[0]),(float)D(n[1]),(float)D(n[2]));
 static void Main(string[] args) {
  if(args[0]=="registry-info"){var t=new BroadcastTelemetry();Console.WriteLine("0|"+RegistryTrace(t));foreach(var id in args[1].Split(',').Select(uint.Parse)){t.Peer(new(id));Console.WriteLine(t.PeerCount+"|"+RegistryTrace(t));}return;}
  if(args[0]=="parse-local-host"){ConsumerParsers.LocalHost(args[1],args[2],args[3]=="lan");return;}
  CultureInfo.CurrentCulture=CultureInfo.InvariantCulture; CultureInfo.CurrentUICulture=CultureInfo.InvariantCulture;
  Root=JsonNode.Parse(File.ReadAllText(args[0]))!;Dir=args[1];Directory.CreateDirectory(Dir);
  var original=Console.Out;var error=Console.Error;using var stdout=new StringWriter();using var stderr=new StringWriter();Console.SetOut(stdout);Console.SetError(stderr);
  try {
   switch(S(Root["kind"])) { case "matches":Matches();break;case "cadence":Cadence();break;case "numbers":Numbers();break; case "capture": Capture();break; case "profiler": Profiler();break;case "broadcast": Broadcast();break;case "console": ConsoleTape();break;case "scheduling": Scheduling();break;case "receipts": Receipts();break;case "windows": Windows();break;default:throw new InvalidDataException("unknown tape"); }
   TickProfiler.Shutdown();Log.Uninstall();
  } finally {Console.SetOut(original);Console.SetError(error);}
  File.WriteAllText(Path.Combine(Dir,"stdout.log"),stdout.ToString());File.WriteAllText(Path.Combine(Dir,"stderr.log"),stderr.ToString());
  File.WriteAllText(Path.Combine(Dir,"state.trace"),State.ToString(),new UTF8Encoding(false,false));
  original.Write(stdout.ToString());error.Write(stderr.ToString());
 }
 static void Time(JsonNode step) {
  if(step["ms"] is{}ms)Clock.Ticks=(long)(D(ms)*1_000_000);
  if(step["ns"] is{}ns)Clock.Ticks=L(ns);
  if(step["unix"] is{}unix)Clock.Unix=L(unix);
  if(step["runtime"] is{}rt) {Runtime.Allocated=L(rt["allocated"]);Runtime.Pause=D(rt["pause"]);Runtime.Heap=L(rt["heap"]); Runtime.Collections=A(rt["gc"]).Select(n=>I(n)).Concat(new int[3]).Take(3).ToArray();Runtime.Pauses=A(rt["pauses"]).Select(n=>D(n)).ToArray();}
 }

 static void Numbers(){int index=0;foreach(var row in A(Root["values"])){double value=double.Parse(row!.GetValue<string>(),CultureInfo.InvariantCulture);foreach(var format in new[]{"0","0.0","0.00","0.###","0.0000"})State.AppendLine($"number|{index}|{format}|{value.ToString(format,CultureInfo.InvariantCulture)}");State.AppendLine($"double|{index}|{System.Text.Json.JsonSerializer.Serialize(value)}");State.AppendLine($"single|{index}|{System.Text.Json.JsonSerializer.Serialize((float)value)}");index++;}}
 static void Capture() {
  using var stream=new MemoryStream(); foreach(var step in A(Root["steps"])) {var s=step!;if(S(s["op"])=="append")CaptureStream.WriteFrame(stream,B(s["sent"]),Convert.FromHexString(S(s["hex"])));else {
   var bytes=s["hex"] is{}h?Convert.FromHexString(S(h)):stream.ToArray();var p=CaptureStream.Read(bytes,I(s["start"]),I(s["count"],bytes.Length));
   State.AppendLine($"read|{p.Frames.Count}|{p.Truncated}|{p.Offset}|{p.Diagnostic}");foreach(var f in p.Frames)State.AppendLine($"frame|{f.Direction}|{Convert.ToHexString(f.Packet).ToLowerInvariant()}");
  }}File.WriteAllBytes(Path.Combine(Dir,"capture.bin"),stream.ToArray());
 }
 static void Profiler() {
  Time(Root);var cfg=Root["config"]!;TickProfiler.Configure(true,I(cfg["interval"],5),B(cfg["csv"])?Path.Combine(Dir,"profile.csv"):null,D(cfg["slow"]),B(cfg["slowCapture"]));TickProfiler.SetLabel(S(cfg["label"]));
  foreach(var step in A(Root["steps"])) {var s=step!; Time(s);switch(S(s["op"])) {
   case "tick": TickProfiler.EnterTick(); foreach(var record in A(s["buckets"])) {var r=record!;TickProfiler.Instance!.Record(S(r["name"]),(long)(D(r["ms"])*ScriptStopwatch.Frequency/1000));TickProfiler.Instance.RecordAlloc(S(r["name"]),L(r["allocated"]));} foreach(var worker in A(s["workers"]))TickProfiler.RegisterWorker(D(worker));foreach(var sector in A(s["sectors"]))TickProfiler.RecordSectorCounts(I(sector![0]),I(sector[1]),I(sector[2])); Clock.Ticks+=s["wallNs"] is{}wallNs?L(wallNs):(long)(D(s["wall"])*1_000_000);if(s["endRuntime"] is{}end)Time(new JsonObject{["runtime"]=end.DeepClone()});TickProfiler.EndTick();break;
   case "report":TickProfiler.ForceReport();break;
   case "label":TickProfiler.SetLabel(S(s["value"]));break;
  }}
 }
 static readonly Dictionary<short,Ship> Ships=[];static Mission World=null!;
 static void BuildWorld() {
  var bytes=new byte[268];for(int i=0;i<25;i++)BitConverter.TryWriteBytes(bytes.AsSpan(160+4*i),1f);
  var core=StaticCore.Load(new IgcFile{Wrapper=IgcWrapper.VersionAndDataSize,Version=1,Body=new byte[1760].Concat(bytes).ToArray(),BodyLength=1760+bytes.Length,BytesConsumed=1760+bytes.Length,Records=[new(IgcObjectType.Constants,1760,0),new(IgcObjectType.Civilization,bytes.Length,1760)]});
  var sectors=Enumerable.Range(0,2).Select(i=>DataClusterIGC.Decode(new byte[DataClusterIGC.Size])with{ClusterId=(short)i}).ToArray();
  World=Mission.Assemble(core,MissionMap.FromLists(sectors,[],[],[]),Enumerable.Range(0,I(Root["worldSides"],1)).Select(n=>new SideSpec((short)n,$"Team{n}",0)).ToArray(),new NullIgcSite(),initialTime:0);
  foreach(var node in A(Root["subjects"])) {var s=node!;short id=(short)I(s["id"]);var hull=DataHullTypeIGC.Decode(new byte[DataHullTypeIGC.Size])with{HullId=(short)I(s["hull"],1),Length=(float)D(s["length"],10),HabmCapabilities=(short)(B(s["lifepod"])?DataHullTypeIGC.HabmLifepod:0)};
   var ship=new Ship(id,hull,V(s["pos"]),V(s["vel"]),Orientation.Identity){SideId=(short)I(s["side"])};World.PlaceShip(ship,World.Sectors[I(s["sector"])]);if(B(s["docked"]))ship.StationId=1;if(B(s["dead"]))ship.SetFraction(0);Ships[id]=ship;
  }
  foreach(var node in A(Root["subjects"]))if(B(node!["parented"]))Ships[(short)I(node["id"])].ParentShip=Ships.Values.First();
 }
 static string RegistryTrace(BroadcastTelemetry t){var d=typeof(BroadcastTelemetry).GetField("_peers",Flags)!.GetValue(t)!;var tables=d.GetType().GetField("_tables",Flags)!.GetValue(d)!;int buckets=((Array)tables.GetType().GetField("_buckets",Flags)!.GetValue(tables)!).Length;int locks=((Array)tables.GetType().GetField("_locks",Flags)!.GetValue(tables)!).Length;int budget=(int)d.GetType().GetField("_budget",Flags)!.GetValue(d)!;return $"{buckets}|{locks}|{budget}|"+string.Join(",",t.SnapshotPeers().Select(p=>p.Id.Value));}
 static void Broadcast() {
  Time(Root);BuildWorld();var server=new Server();server._missions.Add(World);TickProfiler.Configure(B(Root["profiler"],true),5,B(Root["profiler"],true)?Path.Combine(Dir,"profile.csv"):null);
  foreach(var node in A(Root["peers"])) {var p=node!;var id=new ConnectionId((uint)L(p["id"]));var peer=server.Telemetry.Peer(id);
   if(p["ship"] is{}ship)server._peerShips[id]=new(Ships[(short)I(ship)],World.Sectors[I(p["sector"])]);
   if(p["tracked"] is{}tracked) {var cadence=new ViewerPoseCadence();cadence.Tracked.AddRange(A(tracked).Select(n=>(short)I(n)));server._viewerPoseCadence[id]=cadence;}
   if(p["sweep"] is{}sweep)server.Telemetry.MarkSweep(id,D(sweep));
  }
  foreach(var step in A(Root["steps"])) {var s=step!; Time(s);var id=new ConnectionId((uint)L(s["peer"]));switch(S(s["op"])) {
   case "boot":server.BootBudget(B(s["enabled"]));break;
   case "flag":try{State.AppendLine("flag|"+Server.ResolveBroadcastBudgetFlag(B(s["configured"]),s["environment"]?.GetValue<string>()));}catch(InvalidDataException ex){State.AppendLine("flag-error|"+ex.Message);}break;
   case "meta":State.AppendLine("registry|"+RegistryTrace(server.Telemetry));break;
   case "advance":server.Telemetry.SetSecond(L(s["second"]));break;
   case "send":var frame=Convert.FromHexString(S(s["hex"]));if(s["bytes"] is{}length)server.Telemetry.RecordSend(id,I(s["key"]),(BroadcastCategory)I(s["category"]),I(length),I(s["split"]));else server.Telemetry.RecordSendFrame(id,I(s["key"]),(BroadcastCategory)I(s["category"]),frame,I(s["split"]));break;
   case "stamp":server.Telemetry.Peer(id).LastPoses.Set((short)I(s["ship"]),D(s["sim"]),V(s["pos"]),s["pos"]!=null);break;
   case "sweep":server.Telemetry.MarkSweep(id,D(s["sim"]));break;
   case "retirePeer":server.Telemetry.RetirePeer(id);break;
   case "retireShips":server.Telemetry.RetireShips(A(s["keep"]).Select(n=>(short)I(n)).ToHashSet());break;
   case "reset":server.Telemetry.Reset();break;
   case "report":server.Telemetry.SimNowMs=D(s["sim"]);var q=s["queues"];server._host.Transport.Queues=(server._peerShips.Count,I(q?["ordered"]),I(q?["stream"]),L(q?["maxBytes"]),L(q?["totalBytes"]),L(q?["oldest"]));server._broadcastPublisher!.CoalescedSnapshots=L(q?["coalesced"]);server._broadcastPublisher.DroppedStreamFrames=L(q?["dropped"]);server.Report(D(s["now"]),D(s["seconds"],5),B(s["csv"],true));break;
  }}
 }
 static void Pump() {
  var gen=typeof(Log).GetField("_gen",Flags)!.GetValue(null)!;var t=gen.GetType();var q=(BlockingCollection<string>)t.GetField("Queue")!.GetValue(gen)!;
  var writer=typeof(Log).GetField("_writer",Flags)!.GetValue(null);var sink=writer is null?Console.Out:(TextWriter)writer.GetType().GetField("Passthrough")!.GetValue(writer)!;
  while(q.TryTake(out var line)){sink.WriteLine(line);var f=t.GetField("Written")!;f.SetValue(gen,(long)f.GetValue(gen)!+1);}
 }
 static void ConsoleTape() {
  var rate=new PerPeerRateLimiter();var trap=new TrapHackRateLimiter(8,1000,()=>Clock.NowMs);
  foreach(var step in A(Root["steps"])) {var s=step!;Time(s);switch(S(s["op"])) {
   case "verbose":Log.Verbose=B(s["value"]);break;
   case "gated":for(int i=0;i<I(s["count"],1);i++)Log.Write(S(s["text"]));break;
   case "install":Log.Install();break;
   case "uninstall":Log.Uninstall();break;
   case "out":Console.Out.Write(S(s["text"]));break;
   case "err":Console.Error.Write(S(s["text"]));break;
   case "char":Console.Out.Write(S(s["text"])[0]);break;
   case "flush":Console.Out.Flush();break;
   case "drain":Pump();break;
   case "counts":State.AppendLine($"console|{Log.TotalWrites}|{Log.EmittedWrites}|{Log.DroppedWrites}");break;
   case "reset":Log.ResetForTest();break;
   case "complete":var gen=typeof(Log).GetField("_gen",Flags)!.GetValue(null)!;((BlockingCollection<string>)gen.GetType().GetField("Queue")!.GetValue(gen)!).CompleteAdding();break;
   case "sanitize":State.AppendLine("sanitize|"+Log.Sanitize(s["text"]?.GetValue<string>(),I(s["max"],128)));break;
   case "rate":for(int i=0;i<I(s["count"],1);i++){var t=rate.Ticket(L(s["peer"]));SourceLines.Unsupported(new((uint)L(s["peer"])),I(s["fmid"],999),t);}break;
   case "remove":rate.Remove(L(s["peer"]));break;
   case "trap":for(int i=0;i<I(s["count"],1);i++)if(trap.TryAcquire(S(s["source"]))){var suppressed=trap.TakeSuppressed(S(s["source"]));if(suppressed>0)Console.WriteLine($"[traphack] conn={S(s["source"])}: suppressed {suppressed} further trap-hack event(s) within the rate-limit window");Console.WriteLine(TrapHackEvents.FormatLine(TrapHackKind.Boot,S(s["player"]),I(s["ship"]),S(s["source"]),"false","FedSrv.CPP:7814"));}break;
  }}Pump();
 }
 static void Scheduling() {
  Time(Root);ScriptPool.CompletedWorkItemCount=L(Root["completed"]);using var pool=new ThreadPoolTelemetry();var server=new Server();if(!B(Root["udp"],true))server._host.Transport=new FakeTransport();server.SetPool(pool);var hist=new DelayHistogram();
  foreach(var step in A(Root["steps"])) {var s=step!;Time(s);switch(S(s["op"])) {
   case "sample":pool.Sample();break;case "complete":ScriptPool.Complete();break;
   case "delay":hist.Record(L(s["ticks"]));break;
   case "drain":ScriptPool.ThreadCount=I(s["threads"],4);ScriptPool.PendingWorkItemCount=L(s["pending"]);ScriptPool.CompletedWorkItemCount=L(s["completed"]);var w=hist.Drain();server._host.Transport.Udp=new(new(w.Samples,w.MeanMs,w.P95UpperMs,w.MaxMs),L(s["sync"]));server.Schedule();break;
   case "dispose":pool.Dispose();break;
  }}
 }
}
