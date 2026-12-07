using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using RsUdpOracle;
namespace Allegiance.Core.Transport;

// Additional partial in this proof assembly only. Original state-machine bodies
// come from instrument.py, not a second implementation of the oracle rules.
public sealed partial class OracleUdpTransport
{
    internal OracleUdpTransport(ITransportSite site, bool host, JsonNode settings) : this(site)
    {
        _host=host; _running=true;
        _socket=new Socket(AddressFamily.InterNetworkV6,SocketType.Dgram,ProtocolType.Udp);
        MaxReceiveBytes=Program.N(settings,"byteCap",512*1024);
        MaxBufferedBytes=Program.N(settings,"byteCap",32*1024*1024);
        ReliableAssemblyTimeout=TimeSpan.FromMilliseconds(Program.N(settings,"reliableMs",5000));
        HandshakeTimeout=TimeSpan.FromMilliseconds(Program.N(settings,"handshakeMs",3000));
        IdleTimeout=TimeSpan.FromMilliseconds(Program.N(settings,"idleMs",30000));
    }
    internal void ProofReceive(byte[] bytes,IPEndPoint endpoint)
    {
        if(bytes.Length<=Mtu) Receive(bytes,endpoint,OracleHooks.Now);
        DrainCallbacks();
    }
    internal void ProofClient(IPEndPoint remote,byte[] greeting)
    {
        _remote=remote;_greeting=greeting;_hello=new byte[HandshakeSize];WriteMagic(_hello,Kind.Hello);OracleHooks.Nonce(_hello.AsSpan(8,16));
    }
    internal bool ProofBeginClientStep() { _lastHandshake=1;return IsConnected; }
    internal string ProofClientProgress(bool wasConnected)=>!wasConnected && IsConnected ? "accepted" : _lastHandshake==0 ? "confirmReady" : "ignored";
    internal JsonObject ProofClientState()=>new() { ["connected"]=IsConnected,["pending"]=_hello is null ? null : Program.Hex(_hello),["token"]=_peers.Count==0 ? null : Program.Hex(_peers.Values.First().Token.ToByteArray()),["greetingReserved"]=_peers.Count!=0 && _peers.Values.First().Ordered.Any(f=>f.Sequence==0 && f.Greet) };
    internal void ProofExpire()
    {
        foreach(var p in _peers.Values.ToArray()) {
            // Isolate this task's exact Tick timeout/expiry predicates. No ACK,
            // keepalive, pacing, retry, or queued output is being tested here.
            p.LastSend=OracleHooks.Now;p.LastPace=OracleHooks.Now;p.Budget=0;p.AckDue=long.MaxValue;
            Tick(p,OracleHooks.Now);
        }
        if(OracleHooks.Now-_lastRetiredSweep>=1000) {
            _lastRetiredSweep=OracleHooks.Now;
            foreach(var token in _retired.Where(e=>e.Value<OracleHooks.Now).Select(e=>e.Key).ToArray())_retired.Remove(token);
        }
        DrainCallbacks();
    }
    internal void ProofPack(JsonNode action,IPEndPoint endpoint)
    {
        Guid token=action["token"] is null ? _peers.Values.First(p=>p.Endpoint.Equals(endpoint)).Token : new Guid(Convert.FromHexString(action["token"]!.GetValue<string>()));
        var p=new Peer(new ConnectionId(0),endpoint,token) {Budget=Mtu,Cwnd=256*Mtu};
        var fragments=new List<Fragment>();
        foreach(var a in action["frames"]!.AsArray()) {
            byte[] data=Program.Data(a!);
            var f=new Frame(data,Program.N(a!,"key"),Program.U(a!,"seq"),Program.B(a!,"reliable",true),true,Program.B(a!,"greet"));
            for(int index=0;index<f.Count;index++)fragments.Add(new Fragment(f,index));
        }
        ulong packet=Program.U(action,"packet",1);
        int cursor=0,limit=Math.Min(Mtu,Program.N(action,"limit",Mtu));
        while(cursor<fragments.Count) {
            var group=new List<Fragment>();int length=Header;
            while(cursor<fragments.Count && group.Count<255) {
                var part=fragments[cursor];var f=part.Frame!;int n=RecordSize(f,part.Index)+Math.Min(Payload,f.Data.Length-part.Index*Payload);
                if(length+n>limit)break;
                group.Add(part);length+=n;cursor++;
            }
            if(group.Count==0)throw new InvalidDataException("fragment cannot fit selected MTU");
            p.Budget=Mtu;var sent=new Sent(packet++,group,length,OracleHooks.Now);
            Transmit(p,sent,false);
        }
    }
    internal JsonObject ProofState()
    {
        var peers=new JsonArray();
        foreach(var p in _peers.Values.OrderBy(p=>p.Id.Value)) {
            var assemblies=new JsonArray();
            foreach(var e in p.Assemblies.OrderBy(e=>e.Key.Key).ThenBy(e=>e.Key.Seq)) {
                var a=e.Value;
                assemblies.Add(new JsonObject { ["key"]=e.Key.Key,["seq"]=e.Key.Seq,["size"]=a.Size,["remaining"]=a.Remaining,["greet"]=a.Greet,["reliable"]=a.Reliable,["created"]=a.Created,["progress"]=a.LastProgress,["data"]=Program.Body(a.Data),["seen"]=string.Concat(a.Seen.Select(v=>v ? "1" : "0")) });
            }
            var delivered=new JsonArray(p.Delivered.OrderBy(e=>e.Key).Select(e=>(JsonNode)new JsonObject {["key"]=e.Key,["seq"]=e.Value}).ToArray());
            var newest=new JsonArray(p.Newest.OrderBy(e=>e.Key).Select(e=>(JsonNode)new JsonObject {["key"]=e.Key,["seq"]=e.Value}).ToArray());
            peers.Add(new JsonObject { ["peer"]=p.Id.Value,["endpoint"]=p.Endpoint.ToString(),["token"]=Program.Hex(p.Token.ToByteArray()),["published"]=p.Published,["created"]=p.Created,["lastReceive"]=p.LastReceive,["ordered"]=p.ReceiveOrdered,["receiveBytes"]=p.ReceiveBytes,["assemblies"]=assemblies,["delivered"]=delivered,["newest"]=newest,["acks"]=new JsonArray(p.PendingAcks.Select(v=>JsonValue.Create(v)).ToArray()) });
        }
        return new JsonObject { ["peers"]=peers,["nextId"]=_nextId,["budgetBits"]=BitConverter.DoubleToUInt64Bits(_challengeBudget).ToString("x16"),["retired"]=new JsonArray(_retired.OrderBy(e=>Program.Hex(e.Key.ToByteArray()),StringComparer.Ordinal).Select(e=>(JsonNode)new JsonObject {["token"]=Program.Hex(e.Key.ToByteArray()),["until"]=e.Value}).ToArray()) };
    }
    internal void ProofClose() { _running=false;_socket?.Dispose();_socket=null; }
}
