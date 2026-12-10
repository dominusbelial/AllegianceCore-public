using System.Net;
using Allegiance.Core.Transport;

namespace RsProcessOracle;

/// <summary>
/// A silent <see cref="IServerTransport"/> for the live-world probe: the real
/// host methods it drives (dock, board, capture, relaunch) raise their per-peer
/// notifications, and this sink absorbs them so no socket exists. No simulation
/// behaviour lives here — every byte the host emits is discarded.
/// </summary>
internal sealed class NullTransport : IServerTransport
{
    public string ProtocolName => "null";
    public void Host(ushort port = 0) { }
    public void Host(ushort port, IPAddress? bindAddress) { }
    public void Join(string address, ushort port, string playerName) { }
    public void Shutdown() { }
    public bool IsConnected => true;
    public ConnectionId LocalId => ConnectionId.Me;
    public ushort BoundPort => 0;
    public void Send(ConnectionId target, ReadOnlySpan<byte> data, bool guaranteed) { }
    public void SendCoalescing(ConnectionId target, ReadOnlySpan<byte> data, int coalesceKey) { }
    public void SendGuaranteedCoalescing(ConnectionId target, ReadOnlySpan<byte> data, int coalesceKey) { }
    public IPAddress? PeerAddress(ConnectionId id) => null;
    public bool IsPeerLoopback(ConnectionId id) => true;
    public void SetPeerHuman(ConnectionId id, bool human) { }
    public bool IsPeerClosed(ConnectionId id) => false;
    public void ClosePeer(ConnectionId id, DisconnectReason reason = DisconnectReason.Shutdown) { }
    public void ClosePeerAfterFlush(ConnectionId id) { }
    public IReadOnlyDictionary<DisconnectReason, int> DrainDisconnectCounts() =>
        new Dictionary<DisconnectReason, int>();
    public (int Peers, int MaxOrderedPending, int MaxStreamPending, long MaxQueuedBytes,
        long TotalQueuedBytes, long MaxOldestGuaranteedMs) SamplePeerQueues() => (0, 0, 0, 0, 0, 0);
    public long TotalWrittenBytes => 0;
    public long TotalEnqueuedBytes => 0;
    public EgressAccounting? Egress => null;
    public ReliableTelemetry? Reliable => null;
}
