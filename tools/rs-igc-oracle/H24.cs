// RS-H24 extends the existing IGC oracle because H21/H23 already boot both
// synthetic source types through unchanged production methods. No listener,
// client, replay/journal change or production seam is needed.
using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq.Expressions;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Determinism;
using Allegiance.Core.Model;
using Allegiance.Core.Profiling;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Server;
using Allegiance.Core.Wire;

internal static class H24
{
    private const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic;
    private static object Get(object target, string name) => target.GetType().GetField(name,F)!.GetValue(target)!;
    private static void Set(object target,string name,object value) => target.GetType().GetField(name,F)!.SetValue(target,value);
    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };
    // A zero-work model exercises the real runtime-ID scan without sim content.
    // The authored path asks for one topology seed before population. Inject
    // the explicit script seed without advancing the independent mission RNG.
    private sealed class BootRandom(int seed,bool generated,int mapSeed) : Random(seed) {
        private readonly Random _inner=new(seed);private bool _seedPending=!generated;
        public override int Next() {if(_seedPending){_seedPending=false;return mapSeed;}return _inner.Next();}
        public override int Next(int max)=>_inner.Next(max);
        public override int Next(int min,int max)=>_inner.Next(min,max);
        public override double NextDouble()=>_inner.NextDouble();
    }
    private sealed class Marker(short id) : Model(id, Vector3.Zero) {
        protected override void OnUpdate(double now,double dt) { }
    }
    private sealed class Phases(Action<byte,Mission,Sector?> action) : ITickPhaseObserver {
        public void Phase(byte phase,Mission m,Sector? sector) => action(phase,m,sector);
    }
    private sealed class Site(Action<short> side,Action<short> cluster,Action terminate) : IIgcSite {
        public void TerminateMissionEvent(IMissionIgc mission)=>terminate();
        public void SideUpdated(ISideIgc value,double now) => side(((Side)value).Id);
        public void ClusterUpdateEvent(IClusterIgc value) => cluster(((Sector)value).Id);
    }
    internal static byte[] Bytes(JsonNode value) => Encoding.UTF8.GetBytes(Sort(value).ToJsonString(Pretty)+"\n");
    private static JsonNode Sort(JsonNode n) {
        if(n is JsonObject o) {var r=new JsonObject();foreach(var (k,v) in o.OrderBy(p=>p.Key,StringComparer.Ordinal))r[k]=v is null ? null : Sort(v);return r;}
        if(n is JsonArray a)return new JsonArray(a.Select(v=>v is null ? null : Sort(v)).ToArray());return n.DeepClone();
    }
    private static JsonNode Node(object value) => JsonSerializer.SerializeToNode(value)!;
    private static ulong Bits(double value) => BitConverter.DoubleToUInt64Bits(value);
    internal static void Run(string[] args) {
        if(args[0]=="export-h24") { Export(args[1]);return; }
        var script=JsonNode.Parse(File.ReadAllText(args[1]))!.AsObject();
        string input=Path.GetDirectoryName(args[1])!;
        if(args[0]=="owner-bench") { Bench(script,input,int.Parse(args[2]),int.Parse(args[3]));return; }
        Console.Write(Encoding.UTF8.GetString(Bytes(Scenario(script,input))));
    }
    private sealed class Harness : IDisposable {
        internal readonly Server Server = new();
        internal readonly object Host = Activator.CreateInstance(H21.Internal("ServerHost"),true)!;
        internal readonly List<Mission> Missions = [];
        internal readonly List<Mission> Retired = [];
        internal readonly Dictionary<Mission,ulong> Incarnations = [];
        internal readonly Dictionary<string,(Mission Mission,Ship Ship)> Ships = [];
        internal readonly List<string> Trace = [];
        internal readonly List<string> PhaseTrace = [];
        internal string? HookAction;
        internal string HookPhase="rules";
        internal int HookWorld;
        internal readonly List<string> Disposals = [];
        internal readonly List<JsonNode> Allocations = [];
        internal readonly JsonArray Steps = [];
        internal readonly JsonObject Script;
        internal readonly string Input;
        internal ulong Incarnation;
        internal bool Stopped;
        internal Harness(JsonObject script,string input) {
            Script=script;Input=input;
            var config=new ServerConfig { UpdatesPerSecond=script["ups"]!.GetValue<int>(), Games=[] };
            Set(Server,"_config",config);Set(Server,"_missions",Missions);
            var tickHost=Activator.CreateInstance(H21.Internal("ServerHost"),true)!;
            tickHost.GetType().GetProperty("Transport")!.SetValue(tickHost,new TcpTransport((ITransportSite)tickHost));
            Set(Server,"_host",tickHost);
            Set(Server,"_period",1.0/config.UpdatesPerSecond);
            Set(Server,"_timeScale",script["scale"]?.GetValue<double>() ?? 1.0);
            Set(Server,"_nativeBroadcastOrder",false);
            Host.GetType().GetProperty("Transport")!.SetValue(Host,new TcpTransport((ITransportSite)Host)); // never hosted; sends to no peers
            foreach(var spec in script["worlds"]!.AsArray()) Boot(spec!.AsObject());
        }
        internal Mission Build(JsonObject spec) {
            var options=JsonSerializer.Deserialize<H23.Options>(spec["options"]!.ToJsonString(),H21.Json)!;
            options.InitialPopulation=false; // explicitly empty dynamic world
            var core=StaticCore.Load(IgcReader.ParseFile(Path.Combine(Input,spec["core"]!.GetValue<string>())));
            // Use the real production host assembly, not a transcription of
            // cookie/rotation behavior. Synthetic .bin inputs are the H23 corpus.
            var cfg=(ServerConfig)Get(Server,"_config");cfg.ArtPath=Path.GetFullPath(Input);
            var game=options.Game;game.Map=spec["map"]!.GetValue<string>();game.CivSeed=options.CivSeed;
            cfg.Games.Add(game);
            Set(Server,"_core",core);
            typeof(Server).GetProperty("SimulationRandom")!.SetValue(Server,new BootRandom(options.MissionSeed ?? options.CivSeed,options.Generated,options.RotationSeed ?? 42));
            var m=(Mission)H21.Call(Server,"AssembleGameMission",game,core,null,null,null,null,false)!;
            Incarnations.Add(m,++Incarnation);Attach(m);
            return m;
        }
        private void Boot(JsonObject spec) => Missions.Add(Build(spec));
        internal void Attach(Mission m) {
            Set(m,"<Site>k__BackingField",new Site(id=>Phase("side",m,id),id=>Phase("cluster",m,id),()=>Phase("terminate",m,null)));
            m.PhaseObserver=new Phases((phase,world,sector)=>Phase(phase switch {
                HashStages.Rules=>"rules",HashStages.Model=>"model",HashStages.Resolution=>"resolution",_=>throw new InvalidOperationException("unexpected phase")},world,sector?.Id));
        }
        internal void Rotate(int index) {
            var m=Missions[index];
            if(Ships.Values.Any(p=>ReferenceEquals(p.Mission,m)))throw new InvalidOperationException("rotation script must leave connected peers first");
            var spec=Script["worlds"]![index]!.AsObject();
            var options=JsonSerializer.Deserialize<H23.Options>(spec["options"]!.ToJsonString(),H21.Json)!;
            typeof(Server).GetProperty("SimulationRandom")!.SetValue(Server,new BootRandom(options.MissionSeed ?? options.CivSeed,options.Generated,options.RotationSeed ?? 42));
            H21.Call(Server,"RotateMissionAfterGameOver",m);
            var fresh=Missions[index];Incarnations.Add(fresh,++Incarnation);Attach(fresh);Retired.Add(m);
        }
        private void Phase(string phase,Mission m,short? id) {
            PhaseTrace.Add($"{phase}:{m.Cookie}:{Incarnations[m]}"+(id is null ? "" : $":{id}"));
            if(HookAction is { } action && HookPhase==phase && Missions.Count>HookWorld && ReferenceEquals(Missions[HookWorld],m)) {
                HookAction=null;
                if(action=="shutdown")Stop();
                else if(action=="rotate")Rotate(HookWorld);
                else if(action=="throw")throw new InvalidOperationException("RS-H24 phase failure control");
            }
        }
        internal void Exhaust(Mission m,string kind) {
            const int first=8096;
            if(kind=="ship") {
                var pending=(IDictionary)Get(Server,"_pendingSideSelect");
                var type=typeof(Server).GetNestedType("PendingSideSelect",BindingFlags.NonPublic)!;
                var ctor=type.GetConstructor([typeof(short),typeof(LogonRequest),typeof(double),typeof(long),typeof(Mission)])!;
                for(int n=0;n<65536;n++)pending.Add(new ConnectionId((uint)n+100),ctor.Invoke([(short)n,new LogonRequest(),0.0,0L,m]));
                Set(Server,"_nextShipId",first);
                short full=(short)H21.Call(Server,"AllocateShipId")!;
                pending.Remove(new ConnectionId(first+100));
                short reuse=(short)H21.Call(Server,"AllocateShipId")!;
                pending.Clear();
                Allocations.Add(Node(new {Kind="exhaust-ship",Full=full,Reuse=reuse}));
            } else {
                var models=(List<Model>)Get(m.Sectors[0],"_models");int start=models.Count;
                for(int n=0;n<65536;n++)models.Add(new Marker((short)n));
                Set(m,"_nextObjectId",first);short full=m.NextObjectId();
                models.RemoveAt(start+first);short reuse=m.NextObjectId();
                models.RemoveRange(start,65535);
                Allocations.Add(Node(new {Kind="exhaust-object",Full=full,Reuse=reuse}));
            }
        }
        internal void Stop() {
            if(Stopped)return;
            // Observe the production order using the actual Mission.Dispose.
            // Record the documented ownership order, then verify that the
            // unchanged production Shutdown actually disposes every reference.
            var ordered=Missions.Concat(Retired).Where(m=>!m.IsDisposed).ToArray();
            Server.Shutdown();Stopped=true;
            foreach(var m in ordered) {
                if(!m.IsDisposed)throw new InvalidOperationException("shutdown retained a live world");
                Disposals.Add($"{m.Cookie}:{Incarnations[m]}");
            }
            Retired.Clear();
        }
        internal void Callback(object evt) {
            var token=uint.Parse((string)evt.GetType().GetProperty("Name")!.GetValue(evt)!);Trace.Add($"callback:{token}");
            if(token==10) Queue(11);
            if(token==20) {Queue(21);Drain();}
            if(token==30) {Trace.Add("failed:30");throw new InvalidOperationException("RS-H24 callback failure control");}
        }
        internal void Queue(uint token) => ((ITransportSite)Host).OnPeerJoined(new ConnectionId(1),token.ToString());
        internal void Drain() {
            var eventType=H21.Internal("ITransportEvent");var parameter=Expression.Parameter(eventType);
            var call=Expression.Call(Expression.Constant(this),GetType().GetMethod(nameof(Callback),F)!,Expression.Convert(parameter,typeof(object)));
            var handler=Expression.Lambda(typeof(Action<>).MakeGenericType(eventType),call,parameter).Compile();
            Host.GetType().GetMethod("Drain")!.Invoke(Host,[handler]);
        }
        internal void Step(bool cadence,bool profile=true) {
            Trace.Clear();Disposals.Clear();
            if(Stopped)return;
            // One control lane; production ServerHost.Drain freezes its batch and
            // provides its own nested-drain and per-handler exception barriers.
            Drain();
            if(profile)TickProfiler.Configure(true,int.MaxValue,null);
            var profiler=TickProfiler.Instance;
            Server.TickWork();
            if(profile) {
                var histogram=(IDictionary)Get(profiler!,"_hist");
                var current=(IDictionary)Get(profiler!,"_cur");
                Trace.AddRange(histogram.Keys.Cast<string>().Concat(current.Keys.Cast<string>()).Where(k=>k.StartsWith("step:",StringComparison.Ordinal)).Distinct().Select(k=>k[5..]));
                TickProfiler.Shutdown();
            }
            // Retirement occurs after encode; retained managed references let
            // us observe disposal without replacing any production operation.
            foreach(var m in Retired) {
                if(!m.IsDisposed)throw new InvalidOperationException("production retirement barrier did not dispose world");
                Disposals.Add($"{m.Cookie}:{Incarnations[m]}");
            }
            Retired.Clear();
            Trace.Add("work");
            if(cadence && !Stopped) {Server.TickCadence(1.0);Trace.Add("cadence");}
        }
        internal JsonNode Snapshot(int step,string op) => Node(new {
            Step=step,Operation=op,Now=Bits(Server.SimNow),Ticks=Server.LoopIterations,Server.Overruns,
            NextCookie=(uint)Get(Server,"_nextMissionCookie"),NextShip=(int)Get(Server,"_nextShipId"),Shutdown=Stopped,
            Worlds=Missions.Select(m=>new {m.Cookie,Incarnation=Incarnations[m],Stage=m.Stage.ToString(),LastUpdate=Bits(m.LastUpdate),
                NextObject=(int)Get(m,"_nextObjectId"),NextStation=(int)Get(m,"_nextStationId"),NextBuoy=(short)Get(m,"_nextBuoyId"),
                Ships=m.GetShips().Select(s=>s.Id).ToArray(),Stations=m.GetStations().Select(s=>s.StationId).ToArray(),
                Rocks=m.GetAsteroids().Select(a=>a.Data.AsteroidId).ToArray(),Warps=m.GetWarps().Select(w=>w.Warp.WarpId).ToArray(),
                Treasures=m.GetTreasures().Select(t=>t.Id).ToArray(),Sides=m.GetSides().Select(s=>s.Id).ToArray(),
                Sectors=m.GetClusters().Select(s=>new {s.Id,LastUpdate=Bits(s.LastUpdate),Updates=s.UpdateCount,s.Active}).ToArray()}).ToArray(),
            Trace=Trace.ToArray(),Phases=PhaseTrace.ToArray(),Disposals=Disposals.ToArray(),Allocations=Allocations.ToArray()
        });
        public void Dispose() { if(!Stopped)Stop();TickProfiler.Shutdown(); }
    }
    private static JsonNode Scenario(JsonObject script,string input) {
        var previous=Console.Out;using var log=new StringWriter();Console.SetOut(log);
        try {
            using var h=new Harness(script,input);
            h.Steps.Add(h.Snapshot(0,"boot"));int step=0;
            foreach(var raw in script["commands"]!.AsArray()) {
                var cmd=raw!.AsObject();string op=cmd["op"]!.GetValue<string>();
                h.Trace.Clear();h.PhaseTrace.Clear();h.Disposals.Clear();h.Allocations.Clear();
                var m=h.Missions.Count==0 ? null : h.Missions[cmd["world"]?.GetValue<int>() ?? 0];
                switch(op) {
                    case "step":h.Step(cmd["cadence"]?.GetValue<bool>() ?? false);break;
                    case "queue":foreach(var t in cmd["tokens"]!.AsArray())h.Queue(t!.GetValue<uint>());break;
                    case "counter":Set(h.Server,"_nextShipId",cmd["value"]!.GetValue<int>());break;
                    case "object-counter":Set(m!,"_nextObjectId",cmd["value"]!.GetValue<int>());break;
                    case "cookie-counter":Set(h.Server,"_nextMissionCookie",cmd["value"]!.GetValue<uint>());break;
                    case "join": {
                        short id=(short)H21.Call(h.Server,"AllocateShipId")!;
                        var ship=new Ship(id,m!.Core.HullTypes.Values.First(),Vector3.Zero,Vector3.Zero,Orientation.Identity) {Mission=m};
                        m.AddShip(ship);
                        if(cmd["sector"]?.GetValue<bool>() ?? false) {ship.Sector=m.Sectors[0];m.Sectors[0].Add(ship);}
                        // C# ID liveness includes pending reservations even if docked.
                        // Use real connected-peer table rather than fabricating DTO internals.
                        var liveType=typeof(Server).Assembly.GetType("Allegiance.Server.Server+LiveShip")!;
                        var live=Activator.CreateInstance(liveType,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,[ship,m.Sectors[0],new PlayerScore(),new PlayerWallet(),0.0,0u],null)!;
                        ((IDictionary)Get(h.Server,"_peerShips")).Add(new ConnectionId(cmd["peer"]!.GetValue<uint>()),live);
                        h.Ships.Add(cmd["name"]!.GetValue<string>(),(m,ship));
                        h.Allocations.Add(Node(new {Kind="ship",Id=id}));break;
                    }
                    case "leave": {
                        var pair=h.Ships[cmd["name"]!.GetValue<string>()];
                        pair.Mission.DeleteShip(pair.Ship);
                        if(pair.Ship.Sector is { } sector)sector.Remove(pair.Ship);
                        ((IDictionary)Get(h.Server,"_peerShips")).Remove(new ConnectionId(cmd["peer"]!.GetValue<uint>()));
                        h.Ships.Remove(cmd["name"]!.GetValue<string>());break;
                    }
                    case "register": {var p=h.Ships[cmd["name"]!.GetValue<string>()];p.Mission.AddShip(p.Ship);break;}
                    case "unregister": {var p=h.Ships[cmd["name"]!.GetValue<string>()];p.Mission.DeleteShip(p.Ship);break;}
                    case "allocate": {
                        string kind=cmd["kind"]!.GetValue<string>();short id=kind switch {
                            "object"=>m!.NextObjectId(),"station"=>(short)H21.Call(m!,typeof(Mission),"GenerateNewStationID")!,
                            "buoy"=>(short)H21.Call(m!,typeof(Mission),"GenerateNewBuoyID")!,_ => (short)H21.Call(h.Server,"AllocateShipId")!};
                        h.Allocations.Add(Node(new {Kind=kind,Id=id}));break;
                    }
                    case "rotate":h.Rotate(cmd["world"]!.GetValue<int>());break;
                    case "clock":Set(h.Server,"_simNow",cmd["value"]!.GetValue<double>());break;
                    case "sector-active":m!.Sectors[cmd["sector"]!.GetValue<int>()].Active=cmd["value"]!.GetValue<bool>();break;
                    case "stage":m!.Stage=Enum.Parse<MissionStage>(cmd["value"]!.GetValue<string>());break;
                    case "hook":h.HookWorld=cmd["world"]?.GetValue<int>() ?? 0;h.HookPhase=cmd["phase"]!.GetValue<string>();h.HookAction=cmd["action"]!.GetValue<string>();break;
                    case "exhaust":h.Exhaust(m!,cmd["kind"]!.GetValue<string>());break;
                    case "station-counter":Set(m!,"_nextStationId",cmd["value"]!.GetValue<int>());break;
                    case "buoy-counter":Set(m!,"_nextBuoyId",cmd["value"]!.GetValue<short>());break;
                    case "pause":typeof(Server).GetProperty("SinglePlayerPaused")!.SetValue(h.Server,cmd["value"]!.GetValue<bool>());break;
                    case "shutdown":h.Stop();break;
                    case "shutdown-in-work": {
                        h.Server.TickMeasured+=_=>h.Stop();h.Step(true);break;
                    }
                    default:throw new InvalidOperationException("unknown op "+op);
                }
                h.Steps.Add(h.Snapshot(++step,op));
            }
            return new JsonObject { ["Schema"]="rs-tick-owner/1",["Steps"]=h.Steps.DeepClone() };
        } finally {Console.SetOut(previous);}
    }
    private static void Export(string output) {
        Directory.CreateDirectory(output);
        string fixtures=Path.Combine("tests","Allegiance.Server.Rust.Tests","fixtures","tick-owner");
        static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
        var cases=new List<object>();
        foreach(string script in Directory.GetFiles(fixtures,"*.script.json").Order(StringComparer.Ordinal)) {
            var value=Scenario(JsonNode.Parse(File.ReadAllText(script))!.AsObject(),fixtures);
            var bytes=Bytes(value);string golden=Path.GetFileName(script).Replace(".script.json",".golden.json",StringComparison.Ordinal);
            File.WriteAllBytes(Path.Combine(output,golden),bytes);
            cases.Add(new {Script=Path.GetFileName(script),ScriptSha256=Hash(File.ReadAllBytes(script)),Golden=golden,GoldenSha256=Hash(bytes)});
        }
        string[] sources=["src/Allegiance.Core/Model/Mission.Registry.cs","src/Allegiance.Core/Model/Mission.Lifetime.cs",
            "src/Allegiance.Core/Model/Mission.cs","src/Allegiance.Core/Model/Sector.cs","src/Allegiance.Server/Server.Lifecycle.cs",
            "src/Allegiance.Server/Server.Broadcast.cs","src/Allegiance.Server/Server.Docking.cs","src/Allegiance.Server/Server.Lobby.cs",
            "src/Allegiance.Server/ServerHost.cs"];
        var inputs=Directory.GetFiles(fixtures,"*.script.json").SelectMany(script=>JsonNode.Parse(File.ReadAllText(script))!["worlds"]!.AsArray())
            .SelectMany(spec=>new[] {spec!["core"]!.GetValue<string>(),spec["map"]!.GetValue<string>()}).Distinct().Order(StringComparer.Ordinal)
            .Select(path=>new {Path=path,Sha256=Hash(File.ReadAllBytes(Path.Combine(fixtures,path)))}).ToArray();
        var manifest=Node(new {Schema="rs-tick-owner-fixtures/1",Inputs=inputs,OracleSha="85ec8623c1cb4c50a5293a970bb340ddee1530ec",
            Sources=sources.Select(path=>new {Path=path,Sha256=Hash(File.ReadAllBytes(path))}).ToArray(),Cases=cases});
        File.WriteAllBytes(Path.Combine(output,"manifest.json"),Bytes(manifest));
    }
    private static void Bench(JsonObject script,string input,int missions,int count) {
        var copy=script.DeepClone().AsObject();var worlds=new JsonArray();
        for(int i=0;i<missions;i++)worlds.Add(script["worlds"]![i%2]!.DeepClone());copy["worlds"]=worlds;
        var previous=Console.Out;Console.SetOut(TextWriter.Null);
        try {
            double ns;long allocated;
            using(var h=new Harness(copy,input)) {
            for(int i=0;i<1000;i++)h.Server.TickSim();
            long bytes=GC.GetAllocatedBytesForCurrentThread(),start=Stopwatch.GetTimestamp();
            for(int i=0;i<count;i++)h.Server.TickSim();
            ns=Stopwatch.GetElapsedTime(start).TotalNanoseconds/count;
            allocated=GC.GetAllocatedBytesForCurrentThread()-bytes;
            }
            Console.SetOut(previous);Console.WriteLine(JsonSerializer.Serialize(new {missions,iterations=count,nsPerStep=ns,allocatedBytesPerStep=(double)allocated/count}));
        } finally {Console.SetOut(previous);}
    }
}
