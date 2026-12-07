using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Allegiance.Core.Transport;
namespace RsScheduleOracle {
internal static partial class Program {
    sealed class NatHttp(JsonNode input):HttpMessageHandler {
        protected override Task<HttpResponseMessage>SendAsync(HttpRequestMessage request,CancellationToken ct){
            string json;
            if(request.Method==HttpMethod.Get)json=new JsonObject{["playerHostedGames"]=B(input,"enabled",true),["primaryPort"]=N(input,"primaryPort",3478),["secondaryPort"]=N(input,"secondaryPort",3479)}.ToJsonString();
            else if(B(input,"empty"))json="null";
            else json=new JsonObject{["endpoint"]=new JsonObject{["address"]=input["address"]?.GetValue<string>()??"203.0.113.9",["port"]=N(input,"port",42000)},["secret"]=input["secret"]?.GetValue<string>()??"00112233445566778899aabbccddeeff",["expiresUtc"]=Hooks.UtcNow.AddMilliseconds(N(input,"remaining",10000)).ToString("O")}.ToJsonString();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(json,Encoding.UTF8,"application/json")});
        }
    }
    static JsonNode NatConnect(JsonNode a){
        var saved=Hooks.Send;long oldNow=Hooks.Now;var kinds=new JsonArray();Hooks.Send=(d,_)=>{kinds.Add(d.Length==64&&d[0]==0?"stun":"probe");return d.Length;};Hooks.JoinFailure=a["joinFailure"]?.GetValue<string>()??"success";
        using var http=new HttpClient(new NatHttp(a)){BaseAddress=new Uri("http://127.0.0.1")};using var t=new ScheduleUdpTransport(new Site("nat",new JsonArray()));
        var task=ScheduleNatTraversalClient.ConnectAsync(t,http,"synthetic-listing","Proof");
        // Original async continuations publish binding/probe state. Barriers
        // observe completion, never infer a protocol result from elapsed time.
        void Barrier(Func<bool> test){Wait(()=>task.IsCompleted||test(),"NAT oracle external-IO barrier");}
        if(!task.IsCompleted){
            Barrier(()=>t.ProofBindingPort()!=0);
            if(B(a,"stunTimeout")){for(int i=1;i<=4&&!task.IsCompleted;i++)Hooks.Advance(oldNow+500*i);}
            else if(!task.IsCompleted){
                t.ProofStunReply(new JsonObject{["mapped"]=a["primary"]?.GetValue<string>()??"203.0.113.7:42000",["noReceipt"]=B(a,"noReceipt")});Hooks.Advance(Hooks.Now);
                Barrier(()=>t.ProofBindingPort()==3479);
                if(!task.IsCompleted){t.ProofStunReply(new JsonObject{["mapped"]=a["secondary"]?.GetValue<string>()??"203.0.113.7:42000"});Hooks.Advance(Hooks.Now);}
                Barrier(()=>t.ProofIntroductionCount()!=0);
                if(!task.IsCompleted){
                    if(!B(a,"punchFailure"))t.ProofProbe(new JsonObject{["endpoint"]=new IPEndPoint(IPAddress.Parse(a["address"]?.GetValue<string>()??"203.0.113.9").MapToIPv6(),N(a,"port",42000)).ToString()});
                    for(int i=1;i<=26&&!task.IsCompleted;i++)Hooks.Advance(oldNow+100*i);
                }
            }
        }
        Barrier(()=>false);string? error=null;try{task.GetAwaiter().GetResult();}catch(Exception ex){error=ex.Message;}
        bool running=t.ProofRunning();t.Dispose();Hooks.Send=saved;Hooks.Now=oldNow;
        return new JsonObject{["error"]=error,["running"]=running,["sent"]=kinds};
    }
}
}
namespace Allegiance.Core.Transport {
public sealed partial class ScheduleUdpTransport {
    internal int ProofBindingPort()=>_binding?.Server.Port??0;
    internal int ProofIntroductionCount()=>_introductions.Count;
    internal bool ProofRunning()=>_running;
}
}
