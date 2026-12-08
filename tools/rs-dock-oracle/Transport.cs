using System.Net;
using Allegiance.Core.Transport;
// Read-only execution harness: no sockets, peers or delivery decisions.
sealed class SinkTransport : IServerTransport {
 public void Host(ushort port=0) {} public void Host(ushort port,IPAddress? bindAddress) {}
 public void Join(string address,ushort port,string playerName) {} public void Shutdown() {}
 public bool IsConnected=>true;public ConnectionId LocalId=>default;public ushort BoundPort=>0;
 public void Send(ConnectionId target,ReadOnlySpan<byte> data,bool guaranteed) {}
 public void SendCoalescing(ConnectionId target,ReadOnlySpan<byte> data,int key) {}
 public void SendGuaranteedCoalescing(ConnectionId target,ReadOnlySpan<byte> data,int key) {}
 public IPAddress? PeerAddress(ConnectionId id)=>null;public bool IsPeerLoopback(ConnectionId id)=>true;
 public void SetPeerHuman(ConnectionId id,bool human) {} public bool IsPeerClosed(ConnectionId id)=>false;
 public void ClosePeer(ConnectionId id,DisconnectReason reason=DisconnectReason.Shutdown) {} public void ClosePeerAfterFlush(ConnectionId id) {}
 public IReadOnlyDictionary<DisconnectReason,int> DrainDisconnectCounts()=>new Dictionary<DisconnectReason,int>();
 public (int,int,int,long,long,long) SamplePeerQueues()=>default;
 public long TotalWrittenBytes=>0;public long TotalEnqueuedBytes=>0;public EgressAccounting? Egress=>null;public ReliableTelemetry? Reliable=>null;
}
