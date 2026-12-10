using Allegiance.Core.Transport;
namespace MetricsOracle;
internal static partial class Program {
 static void Windows() {
  var server=new Server();foreach(var step in A(Root["steps"])) {var s=step!;Time(s);switch(S(s["op"])) {
   case "table":if(B(s["empty"]))server.EgressTable(null);else server.EgressTable(new(DateTimeOffset.UnixEpoch.AddTicks(L(s["ticks"])),D(s["seconds"],5),A(s["rows"]).Select(n=>new EgressRow(I(n!["fmid"]),B(n["harness"])?"harness":"human",B(n["stream"])?"stream":"ordered",L(n["offeredBytes"]),L(n["offeredMessages"]),L(n["sentBytes"]),L(n["sentMessages"]),L(n["coalescedBytes"]),L(n["coalescedMessages"]),L(n["coalescedFrames"]),L(n["droppedBytes"]),L(n["droppedMessages"]),L(n["droppedFrames"]))).ToArray()));break;
   case "snapshot":server.SnapshotsBuilt=L(s["built"]);server.SnapshotBuildTimestampTicks=L(s["buildTicks"]);server.SnapshotBuildAllocatedBytes=L(s["buildAllocated"]);var p=server._broadcastPublisher!;p.PublishedSnapshots=L(s["published"]);p.PublishTimestampTicks=L(s["publishTicks"]);p.CoalescedSnapshots=L(s["coalesced"]);p.DroppedStreamFrames=L(s["dropped"]);p.EncodeFailures=L(s["failures"]);p.SnapshotContainersCreated=L(s["containers"]);p.PublishAllocatedBytes=L(s["publishAllocated"]);server.ShipEncodingCounters.HeavyRecords=L(s["heavy"]);server.ShipEncodingCounters.SingleRecords=L(s["single"]);server.ShipEncodingCounters.LightRecords=L(s["light"]);server.ShipEncodingCounters.RelativePositions=L(s["relative"]);server.SnapshotReport();break;
   case "reconnect":server._reconnectGraceEnabled=B(s["enabled"]);server.ReconnectParkedTotal=L(s["parked"]);server.ReconnectResumedTotal=L(s["resumed"]);server.ReconnectExpiredTotal=L(s["expired"]);server.ReconnectRefusedTotal=L(s["refused"]);server._parkedShips.Clear();for(int j=0;j<I(s["current"]);j++)server._parkedShips.Add(j);server.ReconnectReport();break;
   case "fire":server._fireSent+=L(s["sent"]);server._fireNeverPosed+=L(s["never"]);server._fireInitialPoses+=L(s["initial"]);server._fireRefreshPoses+=L(s["refresh"]);server._fireHidden+=L(s["hidden"]);server._fireCulled+=L(s["culled"]);Console.WriteLine(server.TakeFireAudienceReport());break;
   case "send":var t=server._host.Transport;
    t.Window=new(D(s["seconds"],5),L(s["enqueuedBytes"]),L(s["writtenBytes"]),L(s["queuedBytes"]),L(s["queueGrowthBytes"]),A(s["peers"]).Count,A(s["workers"]).Count,B(s["collapsed"]));
    t.Peers=A(s["peers"]).Select(n=>new PeerSendWindow(new((uint)L(n!["peer"])),L(n["enqueuedBytes"]),L(n["writtenBytes"]),L(n["queuedBytes"]),L(n["noProgressMs"])){InflightBytes=L(n["inflightBytes"]),SupersededFrames=L(n["supersededFrames"]),PollBlocked=L(n["pollBlocked"])}).ToArray();
    t.Workers=A(s["workers"]).Select((n,i)=>new SendWorkerWindow(i,Enum.Parse<SendWorkerState>(S(n!["state"],"Idle")),L(n["writeCalls"]),D(n["busyWriteMs"]),D(n["longestWriteMs"]),D(n["currentWriteMs"]))).ToArray();
    if(s["reliable"] is{}r)t.Reliable=new FakeReliable{Window=new(Clock.UtcNow,D(s["seconds"],5),L(r["parked"]),L(r["parkedLane"]),A(r["shed"]).Select(n=>L(n)).ToArray(),A(r["coalesced"]).Select(n=>L(n)).ToArray())};else t.Reliable=null;
    var c=s["counters"];server.Counters.Window=new(L(c?["timeouts"]),L(c?["packets"]),L(c?["bytes"]),D(c?["timeoutsPerSecond"]),D(c?["packetsPerSecond"]),D(c?["bytesPerSecond"]));server.SendReport();break;
   case "egress":var rows=A(s["rows"]).Select(n=>new EgressRow(I(n!["fmid"]),B(n["harness"])?"harness":"human",B(n["stream"])?"stream":"ordered",L(n["offeredBytes"]),L(n["offeredMessages"]),L(n["sentBytes"]),L(n["sentMessages"]),L(n["coalescedBytes"]),0,L(n["coalescedFrames"]),L(n["droppedBytes"]),0,L(n["droppedFrames"]))).ToArray();Console.WriteLine(Server.Egress(new(Clock.UtcNow,D(s["seconds"],5),rows)));break;
   case "transport":var accounting=new EgressAccounting{Windows=A(s["protocols"]).Select(n=>new TransportEgressWindow(S(n!["protocol"]),L(n["sends"]),L(n["bytes"]),L(n["drops"]),L(n["droppedBytes"]),L(n["queueBytesHighWater"]),L(n["queueEntriesHighWater"]),n["disconnects"]!.AsObject().ToDictionary(p=>p.Key,p=>L(p.Value)))).ToArray()};Server.TransportReport(accounting,D(s["seconds"],5));break;
   case "payload":SourceLines.Payload(L(s["bytes"]),L(s["packets"]),L(s["enqueued"]),L(s["written"]),I(s["peers"]),D(s["seconds"],5),I(s["gc"]?[0]),I(s["gc"]?[1]),I(s["gc"]?[2]),L(s["allocated"]),L(s["logDrops"]));break;
   case "tidi":SourceLines.Tidi(D(s["scale"]),D(s["cost"]),S(s["mode"]));break;
   case "queue":SourceLines.Queue(I(s["peers"]),I(s["ordered"]),I(s["stream"]),L(s["maxBytes"]),L(s["totalBytes"]),L(s["oldest"]));break;
   case "health":SourceLines.Health(I(s["buffered"]),L(s["drained"]),L(s["deferred"]),L(s["wouldBlock"]));break;
  }}
 }
}
