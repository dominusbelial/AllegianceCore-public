using System.Text.Json.Nodes;
using RsScheduleOracle;
namespace Allegiance.Core.Transport;
public sealed partial class ScheduleUdpTransport {
    internal void ProofDelayRecord(long ticks){_receiveDelay??=new Allegiance.Core.Profiling.ScheduleDelayHistogram();_receiveDelay.Record(ticks);}
    internal JsonObject ProofDelayDrain(){var w=DrainReceiveDelay();return new JsonObject{["samples"]=w.CompletionToWorker.Samples,["mean"]=BitConverter.DoubleToUInt64Bits(w.CompletionToWorker.MeanMs).ToString("x16"),["p95"]=BitConverter.DoubleToUInt64Bits(w.CompletionToWorker.P95UpperMs).ToString("x16"),["max"]=BitConverter.DoubleToUInt64Bits(w.CompletionToWorker.MaxMs).ToString("x16"),["synchronous"]=w.SynchronousReceives};}
    internal void ProofSchedule(JsonNode a){
        var id=new ConnectionId((uint)Program.U(a,"id",1));
        if(!_peers.TryGetValue(id,out var p)){p=new Peer(id,new System.Net.IPEndPoint(System.Net.IPAddress.Loopback,41000+(int)id.Value),Guid.Empty){Published=true};_peers.Add(id,p);}
        p.LastSend=Program.L(a,"lastSend",p.LastSend);SchedulePeer(p,Hooks.Now);
    }
    internal void ProofReady(uint id){if(_peers.TryGetValue(new(id),out var p))_readyPeers.Add(p);}
    internal JsonObject ProofCollect(){CollectDuePeers(Hooks.Now);var ready=new JsonArray(_readyPeers.Select(p=>JsonValue.Create(p.Id.Value)).ToArray());_readyPeers.Clear();return new JsonObject{["ready"]=ready,["heapCount"]=_deadlines.Count,["nextWait"]=NextWait(Hooks.Now)};}
    internal void ProofForget(uint id)=>_peers.Remove(new(id));
}
