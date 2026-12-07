using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using RsScheduleOracle;
namespace Allegiance.Core.Transport;
public sealed partial class ScheduleUdpTransport {
    readonly Peer proofPeer=null!;
    Task? traversalTask;
    Task<ScheduleStunObservation>? discoverTask;
    readonly CancellationTokenSource proofCancellation=new();
    internal ScheduleUdpTransport(ITransportSite site,JsonNode settings):this(site){
        _host=Program.B(settings,"host",true);_running=true;_established=!_host;
        _socket=new Socket(AddressFamily.InterNetworkV6,SocketType.Dgram,ProtocolType.Udp);
        MaxBufferedBytes=Program.N(settings,"byteCap",32*1024*1024);MaxReceiveBytes=Program.N(settings,"receiveCap",512*1024);
        MaxBytesPerSecond=Program.N(settings,"rate",2*1024*1024);KeepAliveInterval=TimeSpan.FromMilliseconds(Program.N(settings,"keepaliveMs",2000));
        HandshakeTimeout=TimeSpan.FromMilliseconds(Program.N(settings,"handshakeMs",3000));IdleTimeout=TimeSpan.FromMilliseconds(Program.N(settings,"idleMs",30000));
        ReliableAssemblyTimeout=TimeSpan.FromMilliseconds(Program.N(settings,"reliableMs",5000));RequireIntroductions=Program.B(settings,"requireIntroductions");AllowUnintroducedLoopback=Program.B(settings,"allowLoopback");
        proofPeer=new Peer(new ConnectionId(1),Program.Endpoint(settings),new Guid(Enumerable.Range(0,16).Select(i=>(byte)i).ToArray())){Published=Program.B(settings,"published",true)};
        _peers.Add(proofPeer.Id,proofPeer);_endpoints.Add(proofPeer.Endpoint,proofPeer);
    }
    internal void ProofEnqueue(JsonNode a){if(_peers.Count!=0 && !proofPeer.Closing)Enqueue(proofPeer,Program.Data(a),Program.B(a,"guaranteed",true),Program.N(a,"key"),Program.B(a,"greet"));DrainCallbacks();}
    internal void ProofTick(){if(_peers.Count!=0)Tick(proofPeer,Hooks.Now);DrainCallbacks();}
    internal void ProofReceive(byte[] d){_received+=d.Length;if(d.Length<=Mtu)Receive(d,proofPeer.Endpoint,Hooks.Now);DrainCallbacks();}
    internal void ProofAck(ulong packet){if(_peers.Count!=0)Ack(proofPeer,packet,Hooks.Now);}
    internal void ProofQueueAck(ulong packet){if(_peers.Count!=0)QueueAck(proofPeer,packet,Hooks.Now);}
    internal void ProofCloseAfterFlush(){proofPeer.Closing=true;proofPeer.CloseDeadline=Hooks.Now+5000;}
    internal void ProofSet(JsonNode a){
        var p=proofPeer;
        p.Budget=a["budget"]?.GetValue<double>()??p.Budget;p.Cwnd=a["cwnd"]?.GetValue<double>()??p.Cwnd;
        p.Rto=a["rto"]?.GetValue<double>()??p.Rto;p.Srtt=a["srtt"]?.GetValue<double>()??p.Srtt;p.Variance=a["variance"]?.GetValue<double>()??p.Variance;
        p.LastSend=Program.L(a,"lastSend",p.LastSend);p.LastReceive=Program.L(a,"lastReceive",p.LastReceive);p.LastPace=Program.L(a,"lastPace",p.LastPace);
        p.StreamCursor=(uint)Program.U(a,"streamCursor",p.StreamCursor);p.NextPacket=Program.U(a,"nextPacket",p.NextPacket);p.NextOrdered=Program.U(a,"nextOrdered",p.NextOrdered);
    }
    static JsonObject FrameState(Frame f)=>new(){["key"]=f.Key,["seq"]=f.Sequence,["body"]=Program.Body(f.Data),["reliable"]=f.Reliable,["guaranteed"]=f.Guaranteed,["greet"]=f.Greet,["created"]=f.Created,["count"]=f.Count,["next"]=f.NextFragment,["acked"]=f.Acked};
    internal JsonObject ProofState(){
        var p=proofPeer;var result=new JsonObject{["active"]=_peers.Count!=0,["stats"]=new JsonObject{
            ["packetCounts"]=new JsonArray(_packetCounts.Select(v=>JsonValue.Create(v)).ToArray()),["packetBytes"]=new JsonArray(_packetBytes.Select(v=>JsonValue.Create(v)).ToArray()),
            ["written"]=_written,["enqueued"]=_enqueued,["received"]=_received,["retransmits"]=_retransmits,["dataRecords"]=_dataRecords,["dataHeaders"]=_dataHeaders,["ackBytes"]=_ackBytes,["retransmitBytes"]=_retransmitBytes,
            ["sendWaitCount"]=_sendWaitCount,["sendWaitMs"]=_sendWaitMs,["sendWaitOver1Ms"]=_sendWaitOver1Ms}};
        if(_peers.Count!=0){
            result["published"]=p.Published;result["created"]=p.Created;result["lastReceive"]=p.LastReceive;result["lastSend"]=p.LastSend;result["lastPace"]=p.LastPace;result["recoveryUntil"]=p.RecoveryUntil;result["ackDue"]=p.AckDue;
            result["closing"]=p.Closing;result["closeDeadline"]=p.CloseDeadline;result["nextClose"]=p.NextClose;result["closeSent"]=p.CloseSent;
            result["cwnd"]=BitConverter.DoubleToUInt64Bits(p.Cwnd).ToString("x16");result["srtt"]=BitConverter.DoubleToUInt64Bits(p.Srtt).ToString("x16");result["variance"]=BitConverter.DoubleToUInt64Bits(p.Variance).ToString("x16");result["rto"]=BitConverter.DoubleToUInt64Bits(p.Rto).ToString("x16");result["budget"]=BitConverter.DoubleToUInt64Bits(p.Budget).ToString("x16");
            result["nextOrdered"]=p.NextOrdered;result["nextPacket"]=p.NextPacket;result["streamCursor"]=p.StreamCursor;result["streamTurn"]=p.StreamTurn;result["buffered"]=p.Buffered;result["inFlight"]=p.InFlight;result["nextDue"]=PeerNextDue(p,Hooks.Now);
            result["acks"]=new JsonArray(p.PendingAcks.Select(v=>JsonValue.Create(v)).ToArray());
            result["ordered"]=new JsonArray(p.Ordered.Select(f=>(JsonNode)FrameState(f)).ToArray());result["streams"]=new JsonArray(p.Streams.Values.Select(f=>(JsonNode)FrameState(f)).ToArray());
            result["sendSequence"]=new JsonArray(p.SendSequence.Select(e=>(JsonNode)new JsonObject{["key"]=e.Key,["seq"]=e.Value}).ToArray());
            result["flight"]=new JsonArray(p.Flight.Values.Select(s=>(JsonNode)new JsonObject{["packet"]=s.Id,["length"]=s.Length,["wireLength"]=s.LastWireLength,["lastSent"]=s.LastSent,["retries"]=s.Retries,["fragments"]=new JsonArray(s.Fragments.Select(f=>(JsonNode)new JsonObject{["index"]=f.Index,["frame"]=f.Frame is null?null:FrameState(f.Frame)}).ToArray())}).ToArray());
            result["receiveOrdered"]=p.ReceiveOrdered;result["receiveBytes"]=p.ReceiveBytes;
            result["assemblies"]=new JsonArray(p.Assemblies.OrderBy(e=>e.Key.Key).ThenBy(e=>e.Key.Seq).Select(e=>(JsonNode)new JsonObject{
                ["key"]=e.Key.Key,["seq"]=e.Key.Seq,["size"]=e.Value.Size,["remaining"]=e.Value.Remaining,["greet"]=e.Value.Greet,["reliable"]=e.Value.Reliable,["created"]=e.Value.Created,["progress"]=e.Value.LastProgress,["data"]=Program.Body(e.Value.Data),["seen"]=string.Concat(e.Value.Seen.Select(v=>v?"1":"0"))}).ToArray());
        }
        result["traversal"]=ProofTraversalState();return result;
    }
    internal void ProofDiscover(IPEndPoint ep){discoverTask=DiscoverAsync(ep,proofCancellation.Token);traversalTask=discoverTask;}
    internal void ProofPunch(JsonNode a){
        var ep=Program.Endpoint(a);string secret=a["secret"]?.GetValue<string>()??"00112233445566778899aabbccddeeff";
        var intro=new PunchIntroduction(NatEndpoint.From(ep),secret,Hooks.UtcNow.AddMilliseconds(a["remaining"]?.GetValue<double>()??10000));
        traversalTask=PunchAsync(intro,proofCancellation.Token);
    }
    internal void ProofStunReply(JsonNode a){
        if(_binding is null)return;Span<byte> response=stackalloc byte[256];var mapped=IPEndPoint.Parse(a["mapped"]?.GetValue<string>()??"203.0.113.7:42000");
        int n=ScheduleStunBinding.WriteSuccess(_binding.Request,mapped,Enumerable.Range(0,16).Select(i=>(byte)(32+i)).ToArray(),response);
        byte[] d=response[..n].ToArray();if(Program.B(a,"noReceipt")){Array.Resize(ref d,d.Length-20);BinaryPrimitives.WriteUInt16BigEndian(d.AsSpan(2),(ushort)(d.Length-20));}if(a["xorOffset"] is {}o)d[o.GetValue<int>()]^=1;
        ReceiveTraversal(d,Program.B(a,"wrongSource")?new IPEndPoint(IPAddress.Loopback,1):_binding.Server,Hooks.Now);
    }
    internal void ProofProbe(JsonNode a){
        var ep=Program.Endpoint(a);Span<byte>d=stackalloc byte[32];d.Clear();BinaryPrimitives.WriteUInt32LittleEndian(d,ProbeMagic);d[4]=1;d[5]=(byte)Program.N(a,"kind",2);
        var token=_introductions.GetValueOrDefault(ep)?.Token??Guid.Empty;token.TryWriteBytes(d[8..]);if(a["xorOffset"] is {}o)d[o.GetValue<int>()]^=1;
        ReceiveTraversal(d,ep,Hooks.Now);
    }
    internal bool ProofCanIntroduce(IPEndPoint ep)=>CanIntroduce(ep,Hooks.Now);
    internal void ProofStop()=>_running=false;
    internal void ProofCancel()=>proofCancellation.Cancel();
    internal JsonObject ProofTraversalState(){
        string? status=traversalTask is null?null:!traversalTask.IsCompleted?"pending":traversalTask.IsCanceled?"cancelled":traversalTask.IsFaulted?"error":"success";
        return new JsonObject{["running"]=_running,["status"]=status,["error"]=traversalTask?.Exception?.GetBaseException().Message,
            ["binding"]=_binding is null?null:new JsonObject{["server"]=_binding.Server.ToString(),["request"]=Program.Hex(_binding.Request)},
            ["observation"]=discoverTask?.IsCompletedSuccessfully==true?new JsonObject{["endpoint"]=discoverTask.Result.Endpoint.ToString(),["receipt"]=discoverTask.Result.Receipt}:null,
            ["introductions"]=new JsonArray(_introductions.Select(e=>(JsonNode)new JsonObject{["endpoint"]=e.Key.ToString(),["token"]=Program.Hex(e.Value.Token.ToByteArray()),["expires"]=e.Value.Expires,["received"]=e.Value.Received,["replies"]=e.Value.Replies}).ToArray())};
    }
    internal void ProofDispose(){_running=false;_socket?.Dispose();_socket=null;proofCancellation.Dispose();}
}
