using System.Collections;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;

namespace RsOutputOracle;
internal static class Program
{
    internal const BindingFlags F = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    internal static object? Get(object o,string name)=>o.GetType().GetField(name,F)!.GetValue(o);
    internal static void Set(object o,string name,object? value)=>o.GetType().GetField(name,F)!.SetValue(o,value);
    internal static object? Call(object o,string name,params object?[] args)=>o.GetType().GetMethod(name,F)!.Invoke(o,args);
    internal static void Setting(string name,object value)=>typeof(TcpTransport).GetProperty(name,F)!.SetValue(null,value);
    internal static JsonNode Node(object value)=>JsonSerializer.SerializeToNode(value)!;
    internal static JsonNode Sort(JsonNode n)=>n is JsonObject o ? new JsonObject(o.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>KeyValuePair.Create(p.Key,p.Value is null ? null : Sort(p.Value)))) : n is JsonArray a ? new JsonArray(a.Select(v=>v is null ? null : Sort(v)).ToArray()) : n.DeepClone();
    internal static string Canonical(JsonNode n)=>Sort(n).ToJsonString(new JsonSerializerOptions {WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping})+"\n";
    internal static int N(JsonNode n,string key,int fallback=0)=>n[key]?.GetValue<int>() ?? fallback;
    internal static bool B(JsonNode n,string key,bool fallback=false)=>n[key]?.GetValue<bool>() ?? fallback;
    internal static string Hex(ReadOnlySpan<byte> b)=>Convert.ToHexString(b).ToLowerInvariant();
    internal delegate void EnqueueSpan(ReadOnlySpan<byte> bytes,bool guaranteed,int key);
    internal sealed class Peer : IDisposable
    {
        internal readonly object Sender;
        internal readonly TcpClient Client;
        internal readonly TcpClient Accepted;
        internal readonly EnqueueSpan Enqueue;
        internal readonly bool Batch;
        internal DisconnectReason Reason;
        internal long HighBytes,HighEntries;
        internal Peer(bool pool,bool batch)
        {
            var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();
            Client=new TcpClient();Client.Connect((IPEndPoint)listener.LocalEndpoint);Accepted=listener.AcceptTcpClient();listener.Stop();
            var type=typeof(TcpTransport).GetNestedType("PeerSender",F)!;
            Sender=Activator.CreateInstance(type,Accepted.GetStream(),Accepted,(Action<DisconnectReason>)(reason=>Reason=reason))!;
            Batch=pool && batch;Set(Sender,"BatchWrites",Batch);
            Set(Sender,"Egress",Activator.CreateInstance(typeof(EgressAccounting),F,null,[true],null)!);
            if(pool)Call(Sender,"AttachWorker",(Action)(()=>{}));
            Enqueue=type.GetMethod("EnqueueData",F)!.CreateDelegate<EnqueueSpan>(Sender);
        }
        internal JsonArray Lane(string name)
        {
            var result=new JsonArray();
            foreach(var q in (IEnumerable)Get(Sender,name)!) {
                var frame=(byte[])Get(q,"Frame")!;int len=(int)Get(q,"Length")!;
                result.Add(new JsonObject { ["key"]=(int)Get(q,"CoalesceKey")!,["guaranteed"]=(bool)Get(q,"Guaranteed")!,["hex"]=Hex(frame.AsSpan(0,len)) });
            }
            return result;
        }
        internal JsonObject Snapshot(int id)
        {
            var window=(PeerSendWindow)Call(Sender,"DrainSendWindow",new ConnectionId((uint)id))!;
            var high=((EgressAccounting)Get(Sender,"Egress")!).DrainTransportWindows()[0];
            HighBytes=Math.Max(HighBytes,high.QueueBytesHighWater);HighEntries=Math.Max(HighEntries,high.QueueEntriesHighWater);
            return new JsonObject {
                ["connection"]=id,["park"]=Lane("_parkQueue"),["ordered"]=Lane("_orderedQueue"),["stream"]=Lane("_streamQueue"),
                ["queuedBytes"]=(long)Get(Sender,"_queuedBytes")!,["inflightBytes"]=window.InflightBytes,["outstandingBytes"]=window.QueuedBytes,
                ["offset"]=(int)Get(Sender,"_inflightOffset")!,["enqueuedBytes"]=(long)Get(Sender,"_enqueuedBytes")!,["writtenBytes"]=(long)Get(Sender,"_writtenBytes")!,
                ["superseded"]=(long)Get(Sender,"_supersededFrames")!,["highBytes"]=HighBytes,["highEntries"]=HighEntries,
                ["reason"]=Reason==DisconnectReason.None ? null : Reason.ToString(),["closing"]=(bool)Get(Sender,"_closeAfterDrain")!
            };
        }
        internal string Drain(JsonNode a,JsonArray calls,bool real)
        {
            TcpTransport.SendOutcome Sink(IList<ArraySegment<byte>> segments) {
                int total=segments.Sum(s=>s.Count);int limit=Math.Min(N(a,"bytes",total),total);
                string outcome=a["outcome"]?.GetValue<string>() ?? "sent";
                byte[] offered=segments.SelectMany(s=>s.ToArray()).ToArray();
                byte[] accepted=outcome=="sent" ? offered[..limit] : [];
                calls.Add(new JsonObject { ["segments"]=new JsonArray(segments.Select(s=>JsonValue.Create(s.Count)).ToArray()),["offered"]=Hex(offered),["written"]=Hex(accepted) });
                if(real && accepted.Length>0) {
                    // Blocking proof socket deliberately accepts only the scripted
                    // slice. Reader drains one byte at a time after each call.
                    Accepted.Client.Blocking=true;Accepted.GetStream().Write(accepted);
                    byte[] received=new byte[accepted.Length];for(int i=0;i<received.Length;i++) {received[i]=(byte)Client.GetStream().ReadByte();if((i&15)==0)Thread.Yield();}
                    if(!received.SequenceEqual(accepted))throw new InvalidDataException("throttled loopback bytes");
                    Accepted.Client.Blocking=false;
                }
                return outcome switch {"blocked"=>TcpTransport.SendOutcome.Blocked(),"timeout"=>TcpTransport.SendOutcome.TimedOut(),"error"=>TcpTransport.SendOutcome.Faulted(),_=>TcpTransport.SendOutcome.Sent(limit)};
            }
            if(Batch)Set(Sender,"BatchSendOverride",(Func<IList<ArraySegment<byte>>,TcpTransport.SendOutcome>)Sink);
            else Set(Sender,"SendOverride",(Func<byte[],int,int,TcpTransport.SendOutcome>)((b,o,n)=>Sink([new(b,o,n)])));
            return (string)Call(Sender,"TryWriteHead")!.ToString()!;
        }
        public void Dispose(){Call(Sender,"Close");Client.Dispose();Accepted.Dispose();}
    }
    internal sealed class Site : ITransportSite {
        internal readonly JsonArray Events=[];
        public void OnPeerJoined(ConnectionId id,string name)=>Events.Add(new JsonObject {["event"]="join",["outer"]=id.Value});
        public void OnPeerLeft(ConnectionId id)=>Events.Add(new JsonObject {["event"]="leave",["outer"]=id.Value});
        public void OnReceive(ConnectionId id,ReadOnlySpan<byte> bytes)=>Events.Add(new JsonObject {["event"]="receive",["outer"]=id.Value,["hex"]=Hex(bytes)});
        public void OnSessionLost()=>Events.Add(new JsonObject {["event"]="lost"});
    }
    internal sealed class Listener(ITransportSite site,int index,JsonArray routeLog) : IServerTransport {
        internal readonly ITransportSite Site=site;
        internal bool RecordCalls=true;
        internal readonly Dictionary<uint,Peer> Peers=[];
        public void Host(ushort p=0){}public void Host(ushort p,IPAddress? address){}public void Join(string a,ushort p,string n)=>throw new NotSupportedException();public void Shutdown(){}
        public bool IsConnected=>true;public ConnectionId LocalId=>ConnectionId.Me;public ushort BoundPort=>0;
        void Offer(ConnectionId id,ReadOnlySpan<byte> bytes,bool guaranteed,int key) {
            if(RecordCalls)routeLog.Add(new JsonObject {["listener"]=index,["inner"]=id.Value,["hex"]=Hex(bytes),["guaranteed"]=guaranteed,["key"]=key});
            if(Peers.TryGetValue(id.Value,out var peer))peer.Enqueue(bytes,guaranteed,key);
        }
        public void Send(ConnectionId id,ReadOnlySpan<byte> bytes,bool guaranteed)=>Offer(id,bytes,guaranteed,0);
        public void SendCoalescing(ConnectionId id,ReadOnlySpan<byte> bytes,int key)=>Offer(id,bytes,false,key);
        public void SendGuaranteedCoalescing(ConnectionId id,ReadOnlySpan<byte> bytes,int key)=>Offer(id,bytes,true,key);
        public IPAddress? PeerAddress(ConnectionId id)=>IPAddress.Loopback;public bool IsPeerLoopback(ConnectionId id)=>true;public void SetPeerHuman(ConnectionId id,bool human){}
        public bool IsPeerClosed(ConnectionId id)=>false;public void ClosePeer(ConnectionId id,DisconnectReason reason=DisconnectReason.Shutdown)=>routeLog.Add(new JsonObject {["listener"]=index,["inner"]=id.Value,["close"]=reason.ToString()});
        public void ClosePeerAfterFlush(ConnectionId id){if(Peers.TryGetValue(id.Value,out var peer))Call(peer.Sender,"CloseAfterFlush");}
        public IReadOnlyDictionary<DisconnectReason,int> DrainDisconnectCounts()=>new Dictionary<DisconnectReason,int>();
        public (int,int,int,long,long,long) SamplePeerQueues()=>default;public long TotalWrittenBytes=>0;public long TotalEnqueuedBytes=>0;public EgressAccounting? Egress=>null;public ReliableTelemetry? Reliable=>null;
    }
    internal static void Offer(ServerTransportMux mux,uint id,byte[] bytes,bool guaranteed,int key) {
        if(key==0)mux.Send(new(id),bytes,guaranteed);else if(guaranteed)mux.SendGuaranteedCoalescing(new(id),bytes,key);else mux.SendCoalescing(new(id),bytes,key);
    }
    internal static JsonArray Run(JsonNode root,bool real=false) {
        bool pool=root["mode"]!.GetValue<string>()=="pool",batch=B(root,"batch");
        Setting("CapacityBytes",(long)N(root,"capacity",8*1024*1024));Setting("HardCapBytes",(long)N(root,"hardCap",32*1024*1024));
        Setting("NoWriteProgressTimeout",TimeSpan.FromMilliseconds(30000));Setting("OverflowTimeout",TimeSpan.FromMilliseconds(5000));Setting("SendTimeoutMs",100);
        var routeLog=new JsonArray();var site=new Site();var mux=new ServerTransportMux(site);var listeners=new List<Listener>();
        for(int i=0;i<N(root,"listeners",1);i++){int index=i;listeners.Add(mux.Add(s=>new Listener(s,index,routeLog)));}
        Set(mux,"_nextId",root["cursor"]?.GetValue<uint>() ?? 0);mux.Host();
        var peers=new List<Peer>();
        for(int i=1;i<=N(root,"connections",1);i++) {
            var peer=new Peer(pool,batch);peers.Add(peer);Set(peer.Sender,"ReliableOneShotPark",B(root,"park"));listeners[0].Peers[(uint)i]=peer;listeners[0].Site.OnPeerJoined(new((uint)i),"proof");
        }
        var rows=new JsonArray();int step=0;
        try {
            foreach(var action in root["actions"]!.AsArray()) {
                var a=action!;string op=a["op"]!.GetValue<string>();int connection=N(a,"connection",1);var calls=new JsonArray();string? result=null;
                routeLog.Clear();site.Events.Clear();
                Peer? peer=connection>0 && connection<=peers.Count ? peers[connection-1] : null;
                switch(op) {
                    case "enqueue":case "fanout":
                        var bytes=Convert.FromHexString(a["hex"]!.GetValue<string>());int key=N(a,"key");bool guaranteed=B(a,"guaranteed");
                        if(op=="fanout")foreach(var target in a["targets"]!.AsArray())Offer(mux,target!.GetValue<uint>(),bytes,guaranteed,key);
                        else Offer(mux,(uint)connection,bytes,guaranteed,key);break;
                    case "drain":result=peer!.Drain(a,calls,real);break;
                    case "flush":mux.ClosePeerAfterFlush(new((uint)connection));break;
                    case "expire":var wait=System.Diagnostics.Stopwatch.StartNew();while(peer!.Reason==DisconnectReason.None) {if(wait.ElapsedMilliseconds>10000)throw new TimeoutException("flush timer missing");Thread.Sleep(1);}break;
                    case "stale":Set(peer!.Sender,"_lastWriteProgressUtcTicks",DateTime.UtcNow.AddSeconds(-31).Ticks);break;
                    case "overflow":Set(peer!.Sender,"_overflowSinceUtc",DateTime.UtcNow.AddSeconds(-6));break;
                    case "human":Set(peer!.Sender,"IsHuman",B(a,"value"));break;
                    case "join":
                        try {listeners[N(a,"listener")].Site.OnPeerJoined(new(a["inner"]!.GetValue<uint>()),"proof");}
                        catch(ArgumentException){result="DuplicateInner";}break;
                    case "leave":listeners[N(a,"listener")].Site.OnPeerLeft(new(a["inner"]!.GetValue<uint>()));break;
                    case "receive":listeners[N(a,"listener")].Site.OnReceive(new(a["inner"]!.GetValue<uint>()),Convert.FromHexString(a["hex"]!.GetValue<string>()));break;
                    default:throw new InvalidDataException(op);
                }
                var states=new JsonArray();for(int i=0;i<peers.Count;i++)states.Add(peers[i].Snapshot(i+1));
                rows.Add(new JsonObject {["step"]=step++,["connection"]=connection,["op"]=op,["result"]=result,["calls"]=calls,["peers"]=states,["cursor"]=(uint)Get(mux,"_nextId")!,["events"]=site.Events.DeepClone(),["routes"]=routeLog.DeepClone()});
            }
        }finally{foreach(var peer in peers)peer.Dispose();mux.Shutdown();}
        return rows;
    }
    public static int Main(string[] args) {
        if(args[0]=="listen")return BotEndpoint.Run(args);
        if(args[0]=="bench")return Benchmark.Run(args);
        if(args[0]=="bot") {
            using var bot=new Allegiance.Bot.Bot {TransportProtocol="tcp"};bot.Connect(ushort.Parse(args[1]),"rs-h27-pilot");
            var ack=bot.WaitForAck(10000);Console.Write(Canonical(new JsonObject {["name"]=ack.CharNameOrFailureReason,["ship"]=ack.ShipID,["cookie"]=ack.Cookie,["validated"]=ack.FValidated}));Console.Out.Flush();Console.ReadLine();return 0;
        }
        if(args[0]=="bot-packets") {
            var ack=new LogonAck {CharNameOrFailureReason="rs-h27-pilot",ShipID=27,Cookie=123,FValidated=true,TimeServer=707};
            Console.Write(Canonical(new JsonArray(Hex(FedPacket.Pack(ack.Encode())),Hex(FedPacket.Pack(new Ping {TimeClient=17,TimeServer=707,Fmg=0}.Encode())),Hex(FedPacket.Pack(new Ping {TimeClient=18,TimeServer=708,Fmg=1}.Encode())))));return 0;
        }
        Console.Write(Canonical(Run(JsonNode.Parse(File.ReadAllText(args[0]))!,args.Contains("--real"))));return 0;
    }
}
