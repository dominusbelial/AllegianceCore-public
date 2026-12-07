using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json.Nodes;
using Allegiance.Core.Transport;
namespace RsScheduleOracle;
internal static partial class Program {
    const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    static object? Get(object o,string name)=>o.GetType().GetField(name,Private)!.GetValue(o);
    sealed class NativeSite:ITransportSite {
        internal readonly List<byte[]> Received=[];
        public void OnPeerJoined(ConnectionId id,string name){}
        public void OnPeerLeft(ConnectionId id){}
        public void OnReceive(ConnectionId id,ReadOnlySpan<byte> bytes){lock(Received)Received.Add(bytes.ToArray());}
        public void OnSessionLost(){}
    }
    static void Wait(Func<bool> predicate,string what){var sw=Stopwatch.StartNew();while(!predicate()){if(sw.ElapsedMilliseconds>15000)throw new TimeoutException(what);Thread.Sleep(1);}}
    static void NativePeer(int port){
        // Referenced Core type, unchanged; public methods only for all sends.
        var site=new NativeSite();using var client=new UdpTransport(site);client.Join("127.0.0.1",(ushort)port,"Proof");
        client.Send(ConnectionId.Server,Enumerable.Range(0,2500).Select(i=>(byte)(i*17+3)).ToArray(),true);
        client.Send(ConnectionId.Server,"client-one"u8,true);client.Send(ConnectionId.Server,"client-two"u8,true);
        object gate=Get(client,"_gate")!;
        long Flight(){lock(gate){var peers=(IDictionary)Get(client,"_peers")!;return peers.Count==0?-1:(long)Get(peers.Values.Cast<object>().Single(),"InFlight")!;}}
        Wait(()=>{lock(site.Received)return site.Received.Count==3 && Flight()==0;},"unchanged C# ACK convergence");
        var stats=client.SampleStatistics();if(stats.Retransmits<=0)throw new Exception("C# did not retransmit");
        lock(site.Received)Console.Write(Canonical(new JsonObject{["connected"]=client.IsConnected,["inFlight"]=Flight(),["retransmits"]=stats.Retransmits,["received"]=new JsonArray(site.Received.Select(d=>JsonValue.Create(Hex(System.Security.Cryptography.SHA256.HashData(d)))).ToArray()),["transport"]="unchanged Core UdpTransport"}));
        Console.Out.Flush();Console.ReadLine();
    }
    static void FallbackPeer(int port){
        var site=new NativeSite();var transport=TransportFactory.CreateClient(site,"udp",(ushort)port);var output=Console.Out;Console.SetOut(TextWriter.Null);
        try{
            var start=Stopwatch.StartNew();transport.Join("127.0.0.1",(ushort)port,"Proof");long elapsed=start.ElapsedMilliseconds;
            if(TransportFactory.ActiveTransport(transport)is not TcpTransport)throw new Exception("did not fall back to TCP");
            transport.Send(ConnectionId.Server,"fallback-client"u8,true);
            Wait(()=>{lock(site.Received)return site.Received.Count==1;},"TCP fallback reply");
            lock(site.Received){if(!site.Received[0].AsSpan().SequenceEqual("fallback-server"u8))throw new Exception("TCP fallback bytes");}
            output.Write(Canonical(new JsonObject{["transport"]="tcp",["connected"]=transport.IsConnected,["handshakeWaitAtLeast3s"]=elapsed>=3000,["received"]="fallback-server"}));
        }finally{transport.Shutdown();Console.SetOut(output);}
    }
}
