using System.Buffers.Binary;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Allegiance.Core.Transport;
namespace RsUdpOracle;
internal static partial class Program
{
    internal static int N(JsonNode n,string key,int fallback=0)=>n[key]?.GetValue<int>() ?? fallback;
    internal static ulong U(JsonNode n,string key,ulong fallback=0)=>n[key]?.GetValue<ulong>() ?? fallback;
    internal static bool B(JsonNode n,string key,bool fallback=false)=>n[key]?.GetValue<bool>() ?? fallback;
    internal static string Hex(ReadOnlySpan<byte> bytes)=>Convert.ToHexString(bytes).ToLowerInvariant();
    internal static byte[] Data(JsonNode n)=>n["hex"] is { } h ? Convert.FromHexString(h.GetValue<string>()) : Enumerable.Range(0,N(n,"size")).Select(i=>(byte)(i*17+N(n,"fill",3))).ToArray();
    internal static JsonObject Body(ReadOnlySpan<byte> bytes)=>new() { ["length"]=bytes.Length,["sha256"]=Hex(SHA256.HashData(bytes)),["hex"]=bytes.Length<=32 ? Hex(bytes) : null };
    internal static JsonNode Sort(JsonNode n)=>n is JsonObject o ? new JsonObject(o.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>KeyValuePair.Create(p.Key,p.Value is null ? null : Sort(p.Value)))) : n is JsonArray a ? new JsonArray(a.Select(v=>v is null ? null : Sort(v)).ToArray()) : n.DeepClone();
    internal static string Canonical(JsonNode n)=>Sort(n).ToJsonString(new JsonSerializerOptions {WriteIndented=true})+"\n";
    internal sealed class Site : ITransportSite {
        internal readonly JsonArray Events=[];
        public void OnPeerJoined(ConnectionId id,string name)=>Events.Add(new JsonObject {["event"]="join",["peer"]=id.Value,["name"]=name});
        public void OnPeerLeft(ConnectionId id)=>Events.Add(new JsonObject {["event"]="leave",["peer"]=id.Value});
        public void OnReceive(ConnectionId id,ReadOnlySpan<byte> bytes)=>Events.Add(new JsonObject {["event"]="receive",["peer"]=id.Value,["body"]=Body(bytes)});
        public void OnSessionLost()=>Events.Add(new JsonObject {["event"]="lost"});
    }
    internal static IPEndPoint Endpoint(JsonNode action)=>IPEndPoint.Parse(action["endpoint"]?.GetValue<string>() ?? "[::ffff:127.0.0.1]:41000");
    internal static byte[] Hello(JsonNode a,int kind=1) {
        byte[] d=new byte[64];BinaryPrimitives.WriteUInt32LittleEndian(d,0x32554441);d[4]=(byte)kind;
        for(int i=0;i<16;i++)d[8+i]=(byte)(N(a,"nonce",160)+i);
        return d;
    }
    internal static JsonArray Scenario(JsonNode script)
    {
        OracleHooks.Now=10000;OracleHooks.UnixSeconds=1700000000;
        var settings=script["settings"] ?? new JsonObject();bool host=!B(settings,"client");
        TcpTransport.MaxConnections=N(settings,"maxConnections",1024);TcpTransport.MaxPendingHandshake=N(settings,"maxPending",256);TcpTransport.MaxConnectionsPerIp=N(settings,"maxPerIp",64);TcpTransport.ServerInboundMaxFrame=(uint)N(settings,"frameCap",64*1024);
        var site=new Site();var rows=new JsonArray();var datagrams=new JsonArray();var refusals=new JsonArray();
        var challenges=new Dictionary<string,byte[]>();bool sendSuccess=true;
        OracleHooks.Send=(bytes,ep)=>{ byte[] data=bytes.ToArray();datagrams.Add(new JsonObject {["endpoint"]=ep.ToString(),["hex"]=Hex(data),["sent"]=sendSuccess});if(data[4]==2)challenges[ep.ToString()]=data;return sendSuccess; };
        OracleHooks.Drop=(id,reason)=>refusals.Add(new JsonObject {["peer"]=id.Value,["reason"]=reason,["code"]=reason.Contains("timeout",StringComparison.Ordinal) ? "NoWriteProgress" : reason.Contains("cap",StringComparison.Ordinal) ? "QueueHardCap" : reason.Contains("invalid",StringComparison.Ordinal) ? "ProtocolError" : "ReadErrorOrEof"});
        var t=new OracleUdpTransport(site,host,settings);
        if(!host)t.ProofClient(Endpoint(settings),Encoding.UTF8.GetBytes("Proof"));
        int step=0;
        foreach(var a in script["actions"]!.AsArray()) {
            string op=a!["op"]!.GetValue<string>();var ep=Endpoint(a);
            if(a["now"] is { } now)OracleHooks.Now=now.GetValue<long>();
            if(a["utc"] is { } utc)OracleHooks.UnixSeconds=utc.GetValue<long>();
            datagrams.Clear();refusals.Clear();site.Events.Clear();sendSuccess=B(a,"send",true);bool wasConnected=t.ProofBeginClientStep();byte[]? input=null;
            if(op=="hello")input=Hello(a);
            else if(op=="confirm") { input=(byte[])challenges[a["from"]?.GetValue<string>() ?? ep.ToString()].Clone();input[4]=3; }
            else if(op=="raw") {
                input=Convert.FromHexString(a["hex"]!.GetValue<string>());
                if(B(a,"token",true) && input.Length>=24) {
                    var p=t.ProofState()["peers"]!.AsArray().FirstOrDefault(p=>p!["endpoint"]!.GetValue<string>()==ep.ToString());
                    if(p is not null)Convert.FromHexString(p["token"]!.GetValue<string>()).CopyTo(input,8);
                }
            }
            else if(op=="challenge") { input=Hello(a,2);BinaryPrimitives.WriteInt64LittleEndian(input.AsSpan(24),170000000);for(int i=0;i<16;i++)input[32+i]=(byte)i; }
            else if(op=="accept") { input=Convert.FromHexString(t.ProofClientState()["pending"]!.GetValue<string>());input[4]=4; }
            else if(op=="expire")t.ProofExpire();
            else if(op=="pack")t.ProofPack(a,ep);
            else throw new InvalidDataException("unknown action "+op);
            if(input is not null) {
                if(a["xorOffset"] is { } x)input[x.GetValue<int>()]^=(byte)N(a,"xor",1);
                if(a["truncate"] is { } length)Array.Resize(ref input,length.GetValue<int>());
                t.RequireIntroductions=B(a,"blocked");t.AllowUnintroducedLoopback=false;
                t.ProofReceive(input,ep);
            }
            var row=new JsonObject {["step"]=step++,["op"]=op,["state"]=host ? t.ProofState() : t.ProofClientState(),["datagrams"]=datagrams.DeepClone(),["events"]=site.Events.DeepClone(),["refusals"]=refusals.DeepClone()};
            if(!host)row["handshakeProgress"]=t.ProofClientProgress(wasConnected);
            rows.Add(row);
        }
        t.ProofClose();OracleHooks.Send=null;OracleHooks.Drop=null;
        return rows;
    }
    static void Main(string[] args) {
        if(args[0]=="peer") { NativePeer(int.Parse(args[1]));return; }
        if(args[0]=="cookie") { CookieCommand(args);return; }
        if(args[0]=="bench") { Benchmark(int.Parse(args[1]));return; }
        Console.Write(Canonical(Scenario(JsonNode.Parse(File.ReadAllText(args[0]))!)));
    }
}
