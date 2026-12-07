using System.Buffers.Binary;
using System.Net;
using System.Text.Json.Nodes;
using RsScheduleOracle;
namespace Allegiance.Core.Transport;
public sealed partial class ScheduleUdpTransport {
    internal JsonNode ProofClientClock(JsonNode input){
        _peers.Clear();_endpoints.Clear();_host=false;_remote=proofPeer.Endpoint;_greeting="Proof"u8.ToArray();_hello=new byte[64];WriteMagic(_hello,Kind.Hello);Hooks.Entropy(_hello.AsSpan(8,16));_lastHandshake=0;
        var rows=new JsonArray();var emitted=new JsonArray();var saved=Hooks.Send;byte[]? challenge=null;
        Hooks.Send=(d,_)=>{emitted.Add(Program.Hex(d));return d.Length;};
        foreach(var a in input["actions"]!.AsArray()){
            Hooks.Now=Program.L(a!,"now",Hooks.Now);emitted.Clear();string op=a!["op"]!.GetValue<string>();
            if(op=="service")ServiceClient(Hooks.Now);
            else{
                byte[] d;
                if(op=="challenge"){d=new byte[64];WriteMagic(d,Kind.Challenge);Hooks.Entropy(d.AsSpan(8,16));for(int i=0;i<16;i++)d[32+i]=(byte)i;challenge=d;}
                else{d=(byte[])challenge!.Clone();d[4]=4;}
                Receive(d,_remote,Hooks.Now);
            }
            rows.Add(new JsonObject{["op"]=op,["lastHandshake"]=_lastHandshake,["pending"]=_hello is null?null:Program.Hex(_hello),["connected"]=IsConnected,["nextWait"]=NextWait(Hooks.Now),["nextOrdered"]=_peers.Count==0?0:_peers.Values.First().NextOrdered,["datagrams"]=emitted.DeepClone()});
        }Hooks.Send=saved;return rows;
    }
}
