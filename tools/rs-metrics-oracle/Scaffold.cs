using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Server;
using MetricsOracle.Profiling;
namespace MetricsOracle;
// Only unrelated world/transport fields around the original partial Server.
public sealed partial class Server {
 internal sealed record LiveShip(Ship Ship, Sector Sector);
 internal readonly Dictionary<ConnectionId, LiveShip> _peerShips = [];
 internal readonly Dictionary<ConnectionId, ViewerPoseCadence> _viewerPoseCadence = [];
 internal readonly List<Mission> _missions = [];
 internal readonly ServerConfig _config = new();
 internal readonly FakeHost _host = new();
 internal FakePublisher? _broadcastPublisher = new();
 internal double _minUpdateHz=2,_updateAgeWindowStart;
 internal bool _broadcastInterestTiersEnabled;
 internal readonly PoseAgeWindow _retiredTierAges=new(),_retiredPoseAges=new(),_updateAgeAggregate=new();
 internal long _retiredPromotions;
 internal readonly long[] _retiredMessages=new long[3];
 internal long SnapshotsBuilt,SnapshotBuildTimestampTicks,SnapshotBuildAllocatedBytes;
 internal readonly EncodingCounts ShipEncodingCounters=new();
 internal bool _reconnectGraceEnabled;
 internal long ReconnectParkedTotal,ReconnectResumedTotal,ReconnectExpiredTotal,ReconnectRefusedTotal;
 internal readonly HashSet<int> _parkedShips=[];
 internal long _fireSent,_fireNeverPosed,_fireInitialPoses,_fireRefreshPoses,_fireHidden,_fireCulled;
 internal readonly Dictionary<Mission,MatchFacts> _matchups=[];
 internal double _cap;
 private double ShowcaseMatchCap(Mission mission)=>_cap;
 internal string MatchDetails(Mission mission)=>MatchupDetails(mission);
 internal void SnapshotReport()=>EmitBroadcastSnapshotMetrics();
 internal void ReconnectReport()=>EmitReconnectSummary();
 internal int _transportPoolWorkers=2;
 internal FakeCounters Counters { get; } = new();
 internal Server() { _broadcastTelemetry=new BroadcastTelemetry { Clock=()=>Clock.Ticks/(double)ScriptStopwatch.Frequency }; }
 internal BroadcastTelemetry Telemetry => _broadcastTelemetry!;
 internal void BootBudget(bool enabled){ShutdownBroadcastTelemetry();_config.Profiler??=new();_config.Profiler.BroadcastBudget=enabled;InitBroadcastTelemetry();}
 internal void Report(double now, double seconds, bool csv) { foreach(var line in BuildBroadcastBudgetReport(Telemetry, now, seconds))Console.WriteLine(line); if(csv)WriteBroadcastBudgetCsv(Telemetry, now, seconds); }
 internal void Schedule() => EmitSchedulingWindow();
 internal void SetPool(ThreadPoolTelemetry pool) => _threadPoolTelemetry=pool;
 internal void SendReport() => EmitEgressWindow();
 internal static void TransportReport(EgressAccounting accounting,double seconds) => EmitTransportEgress(accounting,seconds);
 internal void EgressTable(EgressWindow? window){LastEgressWindow=window;DumpEgressWindow();}
 internal static string Egress(EgressWindow window) => FormatEgressSummary(window);
 internal void Research(Mission mission, Side side, DataDevelopmentIGC dev, double now) => RecordResearchCompletion(mission,side,dev,now);
 internal void Summary(Mission mission, long match) => WriteResearchSummary(mission,match);
 static void StrategyLog<T>(T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> info) => Console.WriteLine("[civ-strategy] "+System.Text.Json.JsonSerializer.Serialize(value,info));
}
internal sealed class ViewerPoseCadence {
 internal readonly PoseAgeWindow Window=new(),TierWindow=new();
 internal long ExtraBytes,PacketBytes,Promotions;
 internal int Older1,Older3;
 internal readonly long[] MessagesByTier=new long[3];
 internal readonly List<short> Tracked=[];
 internal int TrackedCount=>Tracked.Count;
 internal bool Contains(short id)=>Tracked.Contains(id);
 internal IEnumerable<short> TrackedShipIds()=>Tracked;
}
internal sealed class FakeHost { internal FakeTransport Transport=new FakeUdpTransport(); }
internal sealed class FakePublisher { internal long CoalescedSnapshots,DroppedStreamFrames,PublishedSnapshots,PublishTimestampTicks,EncodeFailures,SnapshotContainersCreated,PublishAllocatedBytes; }
internal class FakeTransport : ISendPoolDiagnostics {
 internal (int Peers,int MaxOrderedPending,int MaxStreamPending,long MaxQueuedBytes,long TotalQueuedBytes,long MaxOldestGuaranteedMs) Queues;
 internal (int Peers,int MaxOrderedPending,int MaxStreamPending,long MaxQueuedBytes,long TotalQueuedBytes,long MaxOldestGuaranteedMs) SamplePeerQueues()=>Queues;
 internal EgressAccounting? Egress => null;
 internal FakeReliable? Reliable { get; set; }
 internal SendWindow Window;
 internal PeerSendWindow[] Peers=[];
 internal SendWorkerWindow[] Workers=[];
 internal UdpReceiveDelayWindow Udp;
 public SendWindow DrainSendWindow(Span<PeerSendWindow> peers,Span<SendWorkerWindow> workers) { Peers.CopyTo(peers);Workers.CopyTo(workers);return Window; }
 public UdpReceiveDelayWindow DrainReceiveDelay()=>Udp;
}
[System.Text.Json.Serialization.JsonSourceGenerationOptions(PropertyNamingPolicy=System.Text.Json.Serialization.JsonKnownNamingPolicy.CamelCase)]
[System.Text.Json.Serialization.JsonSerializable(typeof(EgressWindow))]
[System.Text.Json.Serialization.JsonSerializable(typeof(PlaySessionEntry))]
[System.Text.Json.Serialization.JsonSerializable(typeof(PlayMatchEntry))]
internal partial class ServerJsonContext : System.Text.Json.Serialization.JsonSerializerContext;

internal sealed class FakeCounters { internal ServerCountersWindow Window; internal ServerCountersWindow DrainWindow()=>Window; }
internal sealed class FakeReliable { internal ReliableWindow Window; internal ReliableWindow DrainWindow()=>Window; }
internal sealed class EgressAccounting {
 internal const int OverheadFmid=65536;
 internal EgressWindow DrainWindow()=>new(Clock.UtcNow,0,[]);
 internal TransportEgressWindow[] Windows=[];
 internal TransportEgressWindow[] DrainTransportWindows()=>Windows;
}

internal sealed class EncodingCounts { internal long HeavyRecords,SingleRecords,LightRecords,RelativePositions; }
internal sealed record MatchFacts(long Number,int Seed,string Goals,string Homes,string Map);

internal sealed class FakeUdpTransport:FakeTransport,IUdpReceiveDiagnostics;
