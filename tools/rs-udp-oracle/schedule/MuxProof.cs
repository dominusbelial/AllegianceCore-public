using System.Net;
using System.Text.Json.Nodes;
using Allegiance.Core.Transport;
namespace RsScheduleOracle;
internal static partial class Program {
    sealed class MuxSite(JsonArray log):ITransportSite {
        public void OnPeerJoined(ConnectionId id,string name)=>log.Add(new JsonObject{["event"]="join",["outer"]=id.Value});
        public void OnPeerLeft(ConnectionId id)=>log.Add(new JsonObject{["event"]="leave",["outer"]=id.Value});
        public void OnReceive(ConnectionId id,ReadOnlySpan<byte> bytes)=>log.Add(new JsonObject{["event"]="receive",["outer"]=id.Value,["hex"]=Hex(bytes)});
        public void OnSessionLost(){}
    }
    sealed class Listener(ITransportSite site,int index,JsonArray routes):IServerTransport {
        internal readonly ITransportSite Site=site;
        public void Host(ushort port=0){}public void Host(ushort port,IPAddress? address){}public void Join(string address,ushort port,string name)=>throw new NotSupportedException();public void Shutdown(){}
        public bool IsConnected=>true;public ConnectionId LocalId=>ConnectionId.Me;public ushort BoundPort=>0;
        public void Send(ConnectionId id,ReadOnlySpan<byte> bytes,bool guaranteed)=>routes.Add(new JsonObject{["listener"]=index,["inner"]=id.Value,["hex"]=Hex(bytes)});
        public void SendCoalescing(ConnectionId id,ReadOnlySpan<byte> bytes,int key)=>Send(id,bytes,false);
        public void SendGuaranteedCoalescing(ConnectionId id,ReadOnlySpan<byte> bytes,int key)=>Send(id,bytes,true);
        public IPAddress? PeerAddress(ConnectionId id)=>IPAddress.Loopback;public bool IsPeerLoopback(ConnectionId id)=>true;public void SetPeerHuman(ConnectionId id,bool human){}
        public bool IsPeerClosed(ConnectionId id)=>false;public void ClosePeer(ConnectionId id,DisconnectReason reason=DisconnectReason.Shutdown){}public void ClosePeerAfterFlush(ConnectionId id){}
        public IReadOnlyDictionary<DisconnectReason,int> DrainDisconnectCounts()=>new Dictionary<DisconnectReason,int>();public (int,int,int,long,long,long)SamplePeerQueues()=>default;
        public long TotalWrittenBytes=>0;public long TotalEnqueuedBytes=>0;public EgressAccounting? Egress=>null;public ReliableTelemetry? Reliable=>null;
    }
    static JsonNode MuxProof(JsonNode input){
        var events=new JsonArray();var routes=new JsonArray();var mux=new ServerTransportMux(new MuxSite(events));var listeners=new[]{mux.Add(s=>new Listener(s,0,routes)),mux.Add(s=>new Listener(s,1,routes))};var rows=new JsonArray();
        foreach(var a in input["actions"]!.AsArray()){
            events.Clear();routes.Clear();var id=new ConnectionId((uint)U(a!,"inner"));var listener=listeners[N(a!,"listener")];
            switch(a!["op"]!.GetValue<string>()){
                case "join":listener.Site.OnPeerJoined(id,"Proof");break;
                case "leave":listener.Site.OnPeerLeft(id);break;
                case "receive":listener.Site.OnReceive(id,Convert.FromHexString(a["hex"]!.GetValue<string>()));break;
                case "send":mux.Send(new ConnectionId((uint)U(a,"outer")),Convert.FromHexString(a["hex"]!.GetValue<string>()),true);break;
            }
            rows.Add(new JsonObject{["events"]=events.DeepClone(),["routes"]=routes.DeepClone()});
        }mux.Shutdown();return rows;
    }
}
