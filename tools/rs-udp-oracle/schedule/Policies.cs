using System.Net;
using System.Reflection;
using System.Text.Json.Nodes;
using Allegiance.Core.Transport;
namespace RsScheduleOracle;
internal static partial class Program {
    static JsonNode StunCodec(JsonNode a){
        byte[] request=a["request"] is {}r?Convert.FromHexString(r.GetValue<string>()):ScheduleStunBinding.CreateRequest();
        Span<byte> response=stackalloc byte[N(a,"outSize",256)];var receipt=Enumerable.Range(0,N(a,"receiptLength",16)).Select(i=>(byte)(32+i)).ToArray();
        int n=ScheduleStunBinding.WriteSuccess(request,IPEndPoint.Parse(a["mapped"]?.GetValue<string>()??"203.0.113.7:42000"),receipt,response);
        byte[] d=a["response"] is {}raw?Convert.FromHexString(raw.GetValue<string>()):response[..n].ToArray();
        if(a["xorOffset"] is {}o)d[o.GetValue<int>()]^=1;
        var transaction=request.Length>=20?request.AsSpan(8,12).ToArray():new byte[0];
        bool ok=ScheduleStunBinding.TryReadSuccess(d,transaction,out var endpoint,out var token);
        return new JsonObject{["request"]=Hex(request),["isRequest"]=ScheduleStunBinding.IsRequest(request),["response"]=Hex(d),["success"]=ok,["endpoint"]=endpoint?.ToString(),["receipt"]=token};
    }
    static JsonNode Fallback(JsonNode a){
        var events=new JsonArray();Hooks.JoinFailure=a["failure"]?.GetValue<string>()??"timeout";
        var ct=new CancellationTokenSource();bool cancel=B(a,"cancelled");
        // Cancellation is observed after the UDP failure inside the original catch.
        Hooks.JoinPorts.Clear();
        string? before=Environment.GetEnvironmentVariable("ALLEGIANCE_TRANSPORT_UDP_PORT");
        Environment.SetEnvironmentVariable("ALLEGIANCE_TRANSPORT_UDP_PORT",a["environmentPort"]?.ToString());
        Hooks.JoinInterceptor=()=>{if(cancel)ct.Cancel();};
        var transport=ScheduleTransportFactory.CreateClient(new Site("policy",events),"udp",a["explicitPort"] is null?null:(ushort)N(a,"explicitPort"));
        string decision;
        try{transport.JoinAsync("127.0.0.1",(ushort)N(a,"port",2300),"Proof",ct.Token).GetAwaiter().GetResult();decision=ScheduleTransportFactory.ActiveTransport(transport) is TcpTransport?"tcp":"udp";}
        catch{decision="propagate";}
        transport.Shutdown();Hooks.JoinInterceptor=null;
        Environment.SetEnvironmentVariable("ALLEGIANCE_TRANSPORT_UDP_PORT",before);
        ushort selected=Hooks.JoinPorts[0];
        return new JsonObject{["decision"]=decision,["selectedPort"]=selected,["callbacks"]=events};
    }
    static JsonNode Stable(JsonNode a){
        var saved=Hooks.Send;Hooks.Send=(_,_)=>64;
        var t=new ScheduleUdpTransport(new Site("stable",new JsonArray()),new JsonObject());
        var task=ScheduleNatTraversalClient.DiscoverStableAsync(t,(new IPEndPoint(IPAddress.Loopback,3478),new IPEndPoint(IPAddress.Loopback,3479)));
        t.ProofStunReply(new JsonObject{["mapped"]=a["primary"]?.GetValue<string>()??"203.0.113.7:42000"});Hooks.Advance(Hooks.Now);
        t.ProofStunReply(new JsonObject{["mapped"]=a["secondary"]?.GetValue<string>()??"203.0.113.7:42000"});Hooks.Advance(Hooks.Now);
        string? error=null;string? endpoint=null;
        try{endpoint=task.GetAwaiter().GetResult().Endpoint.ToString();}catch(Exception ex){error=ex.Message;}
        t.ProofDispose();Hooks.Send=saved;return new JsonObject{["endpoint"]=endpoint,["error"]=error};
    }
}
