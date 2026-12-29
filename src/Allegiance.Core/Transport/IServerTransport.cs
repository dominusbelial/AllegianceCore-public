using System.Net;

namespace Allegiance.Core.Transport;

/// <summary>MA041 — how the link to one peer is doing right now. <paramref name="Loss"/> is the recent
/// share (0 to 1) of our datagrams that were not confirmed in time.</summary>
public readonly record struct PeerLink(double RoundTripMs, double Loss);

/// <summary>Host lifecycle, admission and accounting shared by server listeners.</summary>
public interface IServerTransport : ITransport
{
    void Host(ushort port, IPAddress? bindAddress);
    /// <summary>Transport-observed source address, or null if unavailable. Never use untrusted client metadata.</summary>
    IPAddress? PeerAddress(ConnectionId id);
    /// <summary>Protocol of the listener owning this peer, for diagnostics.</summary>
    string PeerProtocolName(ConnectionId id) => ProtocolName;
    /// <summary>MA041 — null where the transport cannot see it (TCP and WebSocket hide loss in delay).</summary>
    PeerLink? PeerLink(ConnectionId id) => null;
    bool IsPeerLoopback(ConnectionId id);
    bool IsPeerHuman(ConnectionId id) => false;
    /// <summary>Called only after the ordinary server LOGONREQ validation succeeds.</summary>
    void MarkPeerAuthenticated(ConnectionId id) { }
    void SetPeerHuman(ConnectionId id, bool human);
    bool IsPeerClosed(ConnectionId id);
    void ClosePeer(ConnectionId id, DisconnectReason reason = DisconnectReason.Shutdown);
    void ClosePeerAfterFlush(ConnectionId id);
    IReadOnlyDictionary<DisconnectReason, int> DrainDisconnectCounts();
    (int Peers, int MaxOrderedPending, int MaxStreamPending, long MaxQueuedBytes, long TotalQueuedBytes, long MaxOldestGuaranteedMs) SamplePeerQueues();
    long TotalWrittenBytes { get; }
    long TotalEnqueuedBytes { get; }
    /// <summary>HO1 — bytes written to other computers since the start, without this computer's own bots.</summary>
    long BytesToOthers => 0;
    EgressAccounting? Egress { get; }
    ReliableTelemetry? Reliable { get; }
}

/// <summary>Optional send-worker diagnostics, independent of listener composition.</summary>
public interface ISendPoolDiagnostics
{
    SendWindow DrainSendWindow(Span<PeerSendWindow> peers, Span<SendWorkerWindow> workers);
}

/// <summary>Optional UDP receive scheduling diagnostics.</summary>
public interface IUdpReceiveDiagnostics
{
    UdpReceiveDelayWindow DrainReceiveDelay();
}

/// <summary>Optional UDP listener advertised by a composed server transport.</summary>
public interface IUdpListenerInfo
{
    ushort UdpPort { get; }
}
