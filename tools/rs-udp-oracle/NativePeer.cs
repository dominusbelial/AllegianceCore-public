using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Allegiance.Core.Transport;
namespace RsUdpOracle;
internal static partial class Program
{
    private const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    private static object? Get(object o,string name)=>o.GetType().GetField(name,Private)!.GetValue(o);
    private static void Set(object o,string name,object? value)=>o.GetType().GetField(name,Private)!.SetValue(o,value);
    private sealed class NativeSite : ITransportSite {
        internal readonly List<byte[]> Received=[];
        public void OnPeerJoined(ConnectionId id,string name) { }
        public void OnPeerLeft(ConnectionId id) { }
        public void OnReceive(ConnectionId id,ReadOnlySpan<byte> bytes) { lock(Received)Received.Add(bytes.ToArray()); }
        public void OnSessionLost() { }
    }
    static void NativePeer(int port)
    {
        // This is the referenced, unchanged production Core type. Only existing
        // routing/state test surfaces inject nonce and stage a packed batch.
        var site=new NativeSite();using var client=new UdpTransport(site);
        var gate=Get(client,"_gate")!;
        typeof(UdpTransport).GetProperty("OutboundRouteForTesting",Private)!.SetValue(client,(Func<IPEndPoint,IPEndPoint>)(ep=> {
            if(Get(client,"_hello") is byte[] hello && hello[4]==1)for(int i=0;i<16;i++)hello[8+i]=(byte)(160+i);
            return ep;
        }));
        client.Join("127.0.0.1",(ushort)port,"Proof");
        lock(gate) {
            var peers=(System.Collections.IDictionary)Get(client,"_peers")!;object peer=peers.Values.Cast<object>().Single();
            Set(peer,"Budget",0d);Set(peer,"LastPace",Environment.TickCount64+60000);
            client.Send(ConnectionId.Server,"client-one"u8,true);client.Send(ConnectionId.Server,"client-two"u8,true);
            Set(peer,"Budget",2400d);Set(peer,"LastPace",Environment.TickCount64);
            typeof(UdpTransport).GetMethod("ServiceClient",Private)!.Invoke(client,[Environment.TickCount64]);
        }
        var timer=Stopwatch.StartNew();
        while(true) {
            lock(site.Received)if(site.Received.Count>=2)break;
            if(timer.ElapsedMilliseconds>5000)throw new TimeoutException("Rust server records not delivered");
            Thread.Sleep(1);
        }
        lock(site.Received)Console.Write(Canonical(new JsonObject {["connected"]=client.IsConnected,["received"]=new JsonArray(site.Received.Select(b=>JsonValue.Create(Hex(b))).ToArray()),["transport"]="unchanged Core UdpTransport"}));
    }
    static void CookieCommand(string[] args)
    {
        // Independent BCL cookie expectation for the ACTUAL ephemeral endpoint.
        byte[] input=new byte[42];var ep=IPEndPoint.Parse(args[1]);ep.Address.MapToIPv6().GetAddressBytes().CopyTo(input,0);
        BinaryPrimitives.WriteUInt16LittleEndian(input.AsSpan(16),(ushort)ep.Port);
        Convert.FromHexString(args[2]).CopyTo(input,18);BinaryPrimitives.WriteInt64LittleEndian(input.AsSpan(34),long.Parse(args[3]));
        Console.WriteLine(Hex(HMACSHA256.HashData(OracleHooks.Secret(),input).AsSpan(0,16)));
    }
    static void Benchmark(int count)=>BenchmarkRun(count);
}
