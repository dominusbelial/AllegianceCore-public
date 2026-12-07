using System.Buffers.Binary;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Allegiance.Core.Transport;
namespace RsScheduleOracle;
internal static partial class Program {
    internal static int N(JsonNode n,string key,int fallback=0)=>n[key]?.GetValue<int>()??fallback;
    internal static long L(JsonNode n,string key,long fallback=0)=>n[key]?.GetValue<long>()??fallback;
    internal static ulong U(JsonNode n,string key,ulong fallback=0)=>n[key]?.GetValue<ulong>()??fallback;
    internal static bool B(JsonNode n,string key,bool fallback=false)=>n[key]?.GetValue<bool>()??fallback;
    internal static string Hex(ReadOnlySpan<byte> b)=>Convert.ToHexString(b).ToLowerInvariant();
    internal static byte[] Data(JsonNode n)=>n["hex"] is {}h?Convert.FromHexString(h.GetValue<string>()):Enumerable.Range(0,N(n,"size")).Select(i=>(byte)(i*17+N(n,"fill",3))).ToArray();
    internal static JsonObject Body(ReadOnlySpan<byte> b)=>new(){["length"]=b.Length,["sha256"]=Hex(SHA256.HashData(b)),["hex"]=b.Length<=32?Hex(b):null};
    internal static JsonNode Sort(JsonNode n)=>n is JsonObject o?new JsonObject(o.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>KeyValuePair.Create(p.Key,p.Value is null?null:Sort(p.Value)))):n is JsonArray a?new JsonArray(a.Select(v=>v is null?null:Sort(v)).ToArray()):n.DeepClone();
    internal static string Canonical(JsonNode n)=>Sort(n).ToJsonString(new JsonSerializerOptions{WriteIndented=true})+"\n";
    internal static IPEndPoint Endpoint(JsonNode n)=>IPEndPoint.Parse(n["endpoint"]?.GetValue<string>()??"[::ffff:127.0.0.1]:41000");
    internal sealed class Site(string peer,JsonArray events):ITransportSite {
        public void OnPeerJoined(ConnectionId id,string name)=>events.Add(new JsonObject{["event"]="join",["peer"]=peer,["name"]=name});
        public void OnPeerLeft(ConnectionId id)=>events.Add(new JsonObject{["event"]="leave",["peer"]=peer});
        public void OnReceive(ConnectionId id,ReadOnlySpan<byte> bytes)=>events.Add(new JsonObject{["event"]="receive",["peer"]=peer,["body"]=Body(bytes)});
        public void OnSessionLost()=>events.Add(new JsonObject{["event"]="lost",["peer"]=peer});
    }
    static JsonArray Scenario(JsonNode script){
        Hooks.Reset();var rows=new JsonArray();var events=new JsonArray();var packets=new JsonArray();var drops=new JsonArray();
        var all=new List<byte[]>();var peers=new Dictionary<string,ScheduleUdpTransport>();string current="";bool success=true;
        Hooks.Send=(bytes,ep)=>{packets.Add(new JsonObject{["peer"]=current,["hex"]=Hex(bytes),["sent"]=success});if(success)all.Add(bytes.ToArray());if(!success)throw new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.WouldBlock);return bytes.Length;};
        Hooks.Drop=(id,reason)=>drops.Add(new JsonObject{["peer"]=current,["reason"]=reason,["code"]=reason.Contains("timeout",StringComparison.Ordinal)?"NoWriteProgress":reason.Contains("cap",StringComparison.Ordinal)?"QueueHardCap":reason.Contains("invalid",StringComparison.Ordinal)?"ProtocolError":"ReadErrorOrEof"});
        foreach(var entry in script["peers"]!.AsObject()){peers[entry.Key]=new ScheduleUdpTransport(new Site(entry.Key,events),entry.Value!);}
        int step=0;
        foreach(var a in script["actions"]!.AsArray()){
            string op=a!["op"]!.GetValue<string>();current=a["peer"]?.GetValue<string>()??peers.Keys.First();var t=peers[current];
            Hooks.Now=L(a,"now",Hooks.Now);success=B(a,"success",true);events.Clear();packets.Clear();drops.Clear();string? error=null;JsonNode? result=null;
            try{
                switch(op){
                    case "send":t.ProofEnqueue(a);break;
                    case "tick":t.ProofTick();break;
                    case "deliver":t.ProofReceive(all[N(a,"packet")]);break;
                    case "raw":t.ProofReceive(Convert.FromHexString(a["hex"]!.GetValue<string>()));break;
                    case "ack":t.ProofAck(U(a,"packet"));break;
                    case "queueAck":t.ProofQueueAck(U(a,"packet"));break;
                    case "close":t.ProofCloseAfterFlush();break;
                    case "set":t.ProofSet(a);break;
                    case "discover":t.ProofDiscover(Endpoint(a));break;
                    case "advance":Hooks.Advance(Hooks.Now);break;
                    case "stunReply":t.ProofStunReply(a);Hooks.Advance(Hooks.Now);break;
                    case "punch":t.ProofPunch(a);break;
                    case "probe":t.ProofProbe(a);Hooks.Advance(Hooks.Now);break;
                    case "canIntroduce":result=JsonValue.Create(t.ProofCanIntroduce(Endpoint(a)));break;
                    case "stop":t.ProofStop();break;
                    case "cancel":t.ProofCancel();Hooks.Advance(Hooks.Now);break;
                    case "stun":result=StunCodec(a);break;
                    case "fallback":result=Fallback(a);break;
                    case "stable":result=Stable(a);break;
                    case "mux":result=MuxProof(a);break;
                    case "natConnect":result=NatConnect(a);break;
                    case "clientClock":{var savedNow=Hooks.Now;using var clock=new ScheduleUdpTransport(new Site("clock",new JsonArray()),new JsonObject());result=clock.ProofClientClock(a);clock.ProofDispose();Hooks.Now=savedNow;break;}
                    case "delayRecord":t.ProofDelayRecord(L(a,"ticks"));break;
                    case "delayDrain":result=t.ProofDelayDrain();break;
                    case "schedule":t.ProofSchedule(a);break;
                    case "ready":t.ProofReady((uint)U(a,"id",1));break;
                    case "collect":result=t.ProofCollect();break;
                    case "forget":t.ProofForget((uint)U(a,"id"));break;
                    default:throw new InvalidDataException(op);
                }
            }catch(Exception ex){error=ex.GetType().Name+": "+ex.Message;}
            var state=new JsonObject();foreach(var e in peers)state[e.Key]=e.Value.ProofState();
            rows.Add(new JsonObject{["step"]=step++,["op"]=op,["peer"]=current,["state"]=state,["datagrams"]=packets.DeepClone(),["events"]=events.DeepClone(),["drops"]=drops.DeepClone(),["error"]=error,["result"]=result});
        }
        foreach(var t in peers.Values)t.ProofDispose();Hooks.Send=null;Hooks.Drop=null;return rows;
    }
    static void Main(string[] args){
        if(args[0]=="bench"){Bench(int.Parse(args[1]),int.Parse(args[2]));return;}
        if(args[0]=="peer"){NativePeer(int.Parse(args[1]));return;}
        if(args[0]=="fallback-peer"){FallbackPeer(int.Parse(args[1]));return;}
        Console.Write(Canonical(Scenario(JsonNode.Parse(File.ReadAllText(args[0]))!)));
    }
}
