// Independent oracle: calls the unchanged production ServerHost, InboundPacket,
// TCP transport and Bot through existing interfaces/reflection. No C# rule copy.
using System.Collections;
using System.Diagnostics;
using System.Linq.Expressions;
using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using Allegiance.Server;

internal static class Program
{
    internal const BindingFlags F = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    internal static readonly Type HostType = typeof(Server).Assembly.GetType("Allegiance.Server.ServerHost")!;
    internal static object? Property(object value, string name) => value.GetType().GetProperty(name,F)!.GetValue(value);
    internal static object? Call(object value, string name, params object?[] args) => value.GetType().GetMethod(name,F)!.Invoke(value,args);
    internal static void Setting(string name, object value) => HostType.GetProperty(name,F)!.SetValue(null,value);
    internal static JsonNode Node(object value) => JsonSerializer.SerializeToNode(value)!;
    internal static JsonNode Sort(JsonNode n) {
        if(n is JsonObject o) {var r=new JsonObject();foreach(var (k,v) in o.OrderBy(p=>p.Key,StringComparer.Ordinal))r[k]=v is null ? null : Sort(v);return r;}
        if(n is JsonArray a)return new JsonArray(a.Select(v=>v is null ? null : Sort(v)).ToArray());return n.DeepClone();
    }
    internal static string Canonical(JsonNode n) => Sort(n).ToJsonString(new JsonSerializerOptions { WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping })+"\n";
    internal static string Hex(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();
    internal static void Await(Func<bool> condition) {
        var sw=Stopwatch.StartNew();while(!condition()) {if(sw.Elapsed.TotalSeconds>10)throw new TimeoutException("loopback callback");Thread.Sleep(1);}
    }
    internal delegate object PreparePacket(ReadOnlySpan<byte> body,bool decode);
    internal static readonly PreparePacket Prepare = typeof(Server).Assembly.GetType("Allegiance.Server.InboundPacket")!.GetMethod("Prepare",F)!.CreateDelegate<PreparePacket>();
    internal static LogonRequest Request() => new() {
        CharacterName="rs-h26-pilot",ZoneTicket=[1,2,3,4],CDKey="SYNTHETIC",MissionPassword="",
        FedsrvVer=LogonRequest.MsgVer,Time=707,DwCookie=uint.MaxValue,CrcFileList=-1,
        SteamAuthTicket=new byte[16],SteamAuthTicketLength=0,SteamID=0,DrmHash="public-proof"
    };
    public static int Main(string[] args) {
        if(args[0]=="packet") {Console.WriteLine(Hex(FedPacket.Pack(Request().Encode())));return 0;}
        if(args[0]=="peer") {
            using var bot=new Allegiance.Bot.Bot { TransportProtocol="tcp" };
            bot.Connect(ushort.Parse(args[1]),"rs-h26-pilot");bot.SendLogonRequest(Request());
            Console.WriteLine("sent");Console.Out.Flush();Console.ReadLine();return 0;
        }
        if(args[0]=="bench")return Benchmark.Run(args);
        var output=Console.Out;Console.SetOut(TextWriter.Null);
        if(args[0]=="loopback") {
            using var h=new Harness(new JsonObject { ["predecode"]=bool.Parse(args[1]) });
            var tcp=new TcpTransport(h.Site,TransportMode.Pool,1);tcp.Host(0,IPAddress.Loopback);
            using var bot=new Allegiance.Bot.Bot { TransportProtocol="tcp" };
            bot.Connect(tcp.BoundPort,"rs-h26-pilot");bot.SendLogonRequest(Request());
            Await(()=>(long)Property(h.Host,"PacketsReceived")! == 1);
            h.Peers.Add(1);h.Drain(new JsonObject { ["op"]="drain" });
            tcp.Shutdown();output.Write(Canonical(h.Rows));return 0;
        }
        var script=JsonNode.Parse(File.ReadAllText(args[0]))!;
        using(var h=new Harness(script["settings"]!.AsObject())) {
            foreach(var action in script["actions"]!.AsArray()) h.Action(action!.AsObject());
            output.Write(Canonical(h.Rows));
        }
        return 0;
    }
    internal sealed class Harness : IDisposable {
        internal readonly object Host=Activator.CreateInstance(HostType,true)!;
        internal ITransportSite Site => (ITransportSite)Host;
        internal readonly SortedSet<uint> Peers=[];
        internal readonly JsonArray Rows=[];
        internal readonly Dictionary<string,object> Pending=[];
        internal readonly bool Predecode;
        private readonly long MaxBytes, Overhead;
        private readonly int MaxEvents;
        private readonly Delegate Handler;
        private readonly object Journal;
        private JsonArray? Deliveries;
        private JsonObject? Hook;
        private JsonArray? Boundary;
        private int Depth;
        private int Failures;
        private long Budget;
        private int Share;
        internal Harness(JsonObject settings,bool journal=true) {
            Predecode=settings["predecode"]?.GetValue<bool>() ?? false;
            MaxBytes=settings["maxBytes"]?.GetValue<long>() ?? 4194304;
            Overhead=settings["overhead"]?.GetValue<long>() ?? 96;
            MaxEvents=settings["maxEvents"]?.GetValue<int>() ?? 2048;
            Setting("MaxBufferedBytesPerPeer",MaxBytes);Setting("PerEventOverheadBytes",Overhead);Setting("MaxQueuedEventsPerPeer",MaxEvents);
            HostType.GetProperty("ReceiveDecouple",F)!.SetValue(Host,Predecode);
            var eventType=typeof(Server).Assembly.GetType("Allegiance.Server.ITransportEvent")!;
            var e=Expression.Parameter(eventType);
            Handler=Expression.Lambda(typeof(Action<>).MakeGenericType(eventType),Expression.Call(Expression.Constant(this),GetType().GetMethod(nameof(Handle),F)!,Expression.Convert(e,typeof(object))),e).Compile();
            var jt=typeof(Server).Assembly.GetType("Allegiance.Server.InboundJournal")!;
            Journal=Activator.CreateInstance(jt,F,null,[Stream.Null,"85ec8623",new byte[32],Predecode,262144,67108864L],null)!;
            var tap=jt.GetField("TestRecordTap",F)!;
            tap.SetValue(Journal,GetType().GetMethod(nameof(Record),F)!.CreateDelegate(tap.FieldType,this));
            if(journal)HostType.GetProperty("Journal",F)!.SetValue(Host,Journal);
        }
        private void Record(ushort kind,ReadOnlySpan<byte> payload) {
            if(kind!=0x30 || Boundary is null)return;
            var actions=Boundary;Boundary=null;
            foreach(var a in actions)Apply(a!.AsObject());
        }
        internal long Bytes(uint peer)=>(long)Call(Host,"BufferedBytesForPeer",new ConnectionId(peer))!;
        internal int Events(uint peer)=>(int)Call(Host,"QueuedEventsForPeer",new ConnectionId(peer))!;
        internal string Apply(JsonObject a) {
            string op=a["op"]!.GetValue<string>();uint peer=a["peer"]?.GetValue<uint>() ?? 0;
            if(a.ContainsKey("peer"))Peers.Add(peer);
            switch(op) {
                case "join": Site.OnPeerJoined(new(peer),a["name"]?.GetValue<string>() ?? $"P{peer}");break;
                case "leave": Site.OnPeerLeft(new(peer));break;
                case "lost": Site.OnSessionLost();break;
                case "remove": Call(Host,"RemovePeerAccounting",new ConnectionId(peer));break;
                case "packet": {
                    byte[] body=Convert.FromHexString(a["hex"]!.GetValue<string>());long before=Bytes(peer);int count=Events(peer);
                    if(a["pending"]?.GetValue<bool>()==true) {
                        Pending.Add(a["token"]!.GetValue<string>(),Call(Host,"TestQueuePendingReceive",new ConnectionId(peer),body)!);
                    } else if(a["owned"]?.GetValue<bool>()==true) {
                        typeof(ITransportSite).GetMethod("OnReceiveOwned",F)!.Invoke(Site,[new ConnectionId(peer),body]);
                    } else {Site.OnReceive(new(peer),body);body.AsSpan().Fill(0);}
                    if(Events(peer)>count)return "accepted";
                    if(Predecode && !((IDictionary)HostType.GetField("_receivePublications",F)!.GetValue(Host)!).Contains(peer))return "closed";
                    return before+body.Length+Overhead>MaxBytes ? "bytes" : "events";
                }
                case "mass":
                    for(uint id=1;id<=a["count"]!.GetValue<uint>();id++) {
                        Apply(new JsonObject { ["op"]="join",["peer"]=id });
                        Apply(new JsonObject { ["op"]="packet",["peer"]=id,["hex"]=a["hex"]!.DeepClone(),["owned"]=true });
                        Apply(new JsonObject { ["op"]="leave",["peer"]=id });
                    }
                    break;
                case "ready": Call(Host,"TestCompletePendingReceive",Pending[a["token"]!.GetValue<string>()]);break;
                default: throw new ArgumentException(op);
            }
            return "lifecycle";
        }
        internal void Action(JsonObject a) {
            if(a["op"]!.GetValue<string>()=="drain") {Drain(a);return;}
            string admission=Apply(a);
            Rows.Add(Snapshot(new JsonObject { ["op"]=a["op"]!.DeepClone(),["admission"]=admission,["peer"]=a["peer"]?.DeepClone() }));
        }
        internal JsonObject Snapshot(JsonObject row) {
            var charges=new JsonArray();foreach(uint peer in Peers)charges.Add(new JsonObject {
                ["peer"]=peer,["bytes"]=Bytes(peer),["events"]=Events(peer),["remainingBytes"]=MaxBytes-Bytes(peer),["remainingEvents"]=MaxEvents-Events(peer)
            });
            var carry=new JsonArray();foreach(var item in (IEnumerable)Call(Host,"PendingLaneSnapshot")!) {
                var type=item.GetType();object evt=type.GetField("Item2")!.GetValue(item)!;
                var view=View(evt,false);view.Remove("prepared");carry.Add(view);
            }
            row["charges"]=charges;row["carried"]=carry;
            row["arrivals"]=(int)HostType.GetField("_events",F)!.GetValue(Host)!.GetType().GetProperty("Count")!.GetValue(HostType.GetField("_events",F)!.GetValue(Host)!)!;
            row["totals"]=new JsonObject { ["drained"]=(long)Property(Host,"EventsDrained")!,["deferred"]=(long)Property(Host,"EventsDeferred")!,["packets"]=(long)Property(Host,"PacketsReceived")! };
            return row;
        }
        internal void Drain(JsonObject a) {
            Budget=a["budget"]?.GetValue<long>() ?? 8192;Share=a["share"]?.GetValue<int>() ?? 256;
            Setting("DrainBudgetEvents",Budget);Setting("DrainFairShareEvents",Share);
            Hook=a["hook"]?.DeepClone().AsObject();Boundary=a["boundary"]?.DeepClone().AsArray();Failures=0;
            Deliveries=[];int processed=(int)Call(Host,"Drain",Handler)!;
            var used=Deliveries.OfType<JsonObject>().Where(v=>v["depth"]!.GetValue<int>()==0).GroupBy(v=>v["peer"]!.GetValue<uint>()).OrderBy(g=>g.Key);
            var remaining=new JsonArray();foreach(var group in used)remaining.Add(new JsonObject { ["peer"]=group.Key,["events"]=group.Count(),["remaining"]=Share-group.Count() });
            Rows.Add(Snapshot(new JsonObject { ["op"]="drain",["processed"]=processed,["failures"]=Failures,["deliveries"]=Deliveries,["remainingBudget"]=Budget-processed,["peerBudget"]=remaining }));
        }
        private void Handle(object evt) {
            var view=View(evt,true);uint peer=view["peer"]!.GetValue<uint>();
            view["depth"]=Depth;view["chargedBytesAtHandler"]=Bytes(peer);view["chargedEventsAtHandler"]=Events(peer);
            Deliveries?.Add(view);
            if(evt.GetType().Name=="PeerLeftEvt")Call(Host,"RemovePeerAccounting",new ConnectionId(peer));
            if(Hook is not null && Hook["peer"]!.GetValue<uint>()==peer && Hook["kind"]!.GetValue<string>()==view["kind"]!.GetValue<string>()) {
                var hook=Hook;Hook=null;
                if(hook["actions"] is JsonArray actions)foreach(var action in actions)Apply(action!.AsObject());
                if(hook["nested"]?.GetValue<bool>()==true) {Depth++;Call(Host,"Drain",Handler);Depth--;}
                if(hook["fail"]?.GetValue<bool>()==true) {Failures++;throw new InvalidOperationException("RS-H26 handler failure control");}
            }
        }
        private static JsonObject View(object evt,bool delivered) {
            string type=evt.GetType().Name;
            if(type=="ReceivedEvt") {
                var body=(byte[])Property(evt,"Data")!;bool ready=(long)Property(evt,"ReadySequence")! != long.MaxValue;
                object? prepared=Property(evt,"Prepared");
                var row=new JsonObject { ["kind"]="packet",["peer"]=((ConnectionId)Property(evt,"From")!).Value,["bytes"]=body.Length,["ready"]=ready,["hex"]=ready ? Hex(body) : null };
                if(delivered) {row["prepared"]=prepared is not null;row["decode"]=Decode(prepared ?? Prepare(body,false));}
                return row;
            }
            if(type=="PeerJoinedEvt")return new JsonObject { ["kind"]="join",["peer"]=((ConnectionId)Property(evt,"Id")!).Value,["name"]=(string)Property(evt,"Name")! };
            return new JsonObject { ["kind"]=type=="PeerLeftEvt" ? "leave" : "lost",["peer"]=type=="PeerLeftEvt" ? ((ConnectionId)Property(evt,"Id")!).Value : uint.MaxValue };
        }
        private static JsonObject Decode(object prepared) {
            if(Property(prepared,"Error") is Exception error)return new JsonObject { ["error"]=error.Message,["class"]=error.GetType().FullName,["messages"]=new JsonArray() };
            var messages=new JsonArray();
            foreach(object command in (IEnumerable)Property(prepared,"Messages")!) {
                ushort id=(ushort)Property(command,"Fmid")!;var row=new JsonObject { ["id"]=id,["badHeader"]=(bool)Property(command,"BadHeader")!,["error"]=null,["class"]=null };
                if(!(bool)Property(command,"BadHeader")! && (id==35 || id==1))try {
                    command.GetType().GetMethod("Read",F)!.MakeGenericMethod(id==35 ? typeof(Ping) : typeof(LogonRequest)).Invoke(command,null);
                } catch(TargetInvocationException ex) {var e=ex.InnerException!;row["error"]=e.Message;row["class"]=e.GetType().FullName;}
                messages.Add(row);
            }
            return new JsonObject { ["error"]=null,["class"]=null,["messages"]=messages };
        }
        public void Dispose()=>((IDisposable)Journal).Dispose();
    }
}
