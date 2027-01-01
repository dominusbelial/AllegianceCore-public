using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Allegiance.Core.Wire;

namespace Allegiance.Core.Transport;

/// <summary>
/// P605 — how the server drains its per-peer outbound send queues.
/// <see cref="TransportMode.ThreadPerPeer"/> is today's behaviour: each peer's
/// <see cref="PeerSender"/> owns a dedicated <c>peer-send</c> writer thread.
/// <see cref="TransportMode.Pool"/> replaces those per-peer writer threads with
/// a fixed pool of workers that drain hash-partitioned per-peer queues
/// (round-robin, per-peer order preserved), so a 1000+-peer server does not
/// need 1000+ dedicated send threads. Selected at server start via
/// <c>transport.mode</c> config / <c>ALLEGIANCE_TRANSPORT_MODE</c>; the server
/// default since P887 (the rig baseline) is pool; an explicit
/// "thread-per-peer" selects the per-peer writer threads.
/// </summary>
public enum TransportMode
{
    ThreadPerPeer = 0,
    Pool = 1,
}

/// <summary>
/// P606 — why a peer's connection ended. Previously the transport recorded no
/// reason, so a mass disconnect (the 2026-10-11 390-bot live test: 346 of ~392
/// connections dropped, "SESSION LOST", with no explanation) could not be told
/// apart from a graceful logout. Every disconnect now stamps exactly one of
/// these and it is logged (one line per peer) plus summed per report window.
/// </summary>
public enum DisconnectReason
{
    None = 0,
    /// <summary>The peer's guaranteed backlog sat over capacity for the whole
    /// <see cref="TcpTransport.OverflowTimeout"/> window (nothing droppable
    /// left to shed) — the client genuinely cannot keep up.</summary>
    QueueOverCapacity,
    /// <summary>The peer's socket made NO write progress for the whole
    /// <see cref="TcpTransport.NoWriteProgressTimeout"/> window while its send
    /// queue held data (no bytes accepted by the OS) — the peer is dead/link
    /// dead, however small its (coalesced) backlog is.</summary>
    NoWriteProgress,
    /// <summary>A blocking socket write hit the socket's SendTimeout (a single
    /// write stalled for the full per-write budget).</summary>
    SendTimeout,
    /// <summary>P645 — the peer's queued bytes exceeded the ABSOLUTE hard cap
    /// (<see cref="TcpTransport.HardCapBytes"/>), humans included. Where
    /// <see cref="QueueOverCapacity"/> is the timed soft rule (and exempt for
    /// humans), this is an unconditional memory ceiling applied to EVERY peer —
    /// a guaranteed-traffic flood (e.g. PING replies) can never grow a peer's
    /// queue without limit, human or not.</summary>
    QueueHardCap,
    /// <summary>A blocking socket write failed outright (connection reset /
    /// broken pipe / disposal — not a timeout).</summary>
    SendError,
    /// <summary>The peer's read loop ended: remote closed (EOF) or a read
    /// error/socket error on the connection.</summary>
    ReadErrorOrEof,
    /// <summary>A malformed frame / wrong frame type / oversize greeting was
    /// received during the join handshake.</summary>
    ProtocolError,
    /// <summary>P866 — a data frame failed packet validation (the trailing CRC or
    /// the message framing). Native's messaging layer deletes the connection
    /// outright on a bad CRC (<c>FedSrvSiteBase::OnBadCRC</c>,
    /// <c>FedSrv.CPP:4591-4603</c>).</summary>
    BadCrc,
    /// <summary>A peer connected and sent nothing (or a partial frame) within
    /// the greeting timeout.</summary>
    GreetTimeout,
    /// <summary>P1023 (R1-F6 lead) — a peer greeted but never sent a validated
    /// logon within <c>transport.preLogonTimeoutSeconds</c> (default 60 s). The
    /// greeting itself is deadline-bounded (<see cref="GreetTimeout"/>), but a
    /// greeted peer that keeps a trickle of valid frames flowing restarts the
    /// data-link idle bound forever, so without this it holds a connection
    /// slot, a reader, a per-IP slot and per-peer state indefinitely without
    /// ever playing. Port hardening (native keeps such a connection too — see
    /// FedSrv.CPP:4536-4544 "we don't do anything until they login").</summary>
    PreLogonTimeout,
    /// <summary>The server shut down the session (explicit Shutdown).</summary>
    Shutdown,
}

/// <summary>
/// <see cref="ITransport"/> over a real TCP socket — a length-delimited framing
/// layer on top of the byte stream. Connection ids are minted by the host,
/// mirroring DirectPlay's id assignment (§3.1, §Recommendation-constraint-1 of
/// TRANSPORT_SEAM.md); <see cref="ITransportSite.OnPeerJoined"/> is raised before
/// any <see cref="ITransportSite.OnReceive"/> for a peer.
///
/// ## Framing decision (the crux)
///
/// We add an **outer length prefix** and do not rely on <c>cbmsg</c>. Why:
///
/// - FEDMSG.md §3 says explicitly: *"there is no outer packet length; the
///   socket/transport supplies the packet length."* So the wire itself already
///   cedes the delimiter to the transport.
/// - <c>cbmsg</c> is **per-message**, not per-packet. A packet is a flat
///   concatenation of zero-or-more messages plus a trailing CRC. The bytes do
///   not encode *how many* messages precede the CRC, so without an outer length
///   the receiver cannot know where the packet ends or when the CRC has been
///   reached — there is nothing to validate against until the boundary is known.
///   Relying on <c>cbmsg</c> would require assuming exactly one message per
///   packet and re-parsing message framing inside the transport.
/// - The prefix is **outside the CRC**: the CRC covers only message bytes
///   (FEDMSG.md §3). The prefix is transport plumbing that never reaches the
///   codec, so a frame's body is byte-for-byte the codec's own output and
///   <see cref="Allegiance.Core.Wire.FedPacket.Unpack"/> works on it directly.
///
/// Price: one 5-byte header per frame on the wire that DirectPlay never sent —
/// irrelevant for the bot/server path this exists to serve.
///
/// ## Synchronisation model (P311 revision)
///
/// **Outbound sends are now non-blocking from the caller's perspective.** A
/// per-peer bounded send queue (<see cref="PeerSender"/>) with a dedicated
/// background writer thread sits between the caller and the socket. Every
/// packet the server emits flows through <c>SendPeer → ServerHost.Send →
/// TcpTransport.Send</c> on the single simulation thread; <c>Send</c> only
/// enqueues a fully-framed byte[] and returns immediately — it never performs
/// socket I/O, so one peer whose client has stalled (stopped reading) can no
/// longer block the sim thread and freeze every player (review finding C1).
///
/// The writer thread performs the real blocking <c>Write</c>, serialized per
/// peer so per-peer FIFO order is preserved. As a second layer of defense the
/// underlying <c>TcpClient</c> gets a real <c>SendTimeout</c> (default of 0 =
/// infinite would let even the writer hang forever) and a modest
/// <c>SendBufferSize</c> so a genuinely unresponsive peer's OS send buffer
/// fills quickly and surfaces the backlog. Overflow policy — see
/// <see cref="PeerSender"/>: non-guaranteed frames are dropped oldest-first
/// under pressure (best-effort traffic may be shed), guaranteed traffic is
/// never silently dropped, and a peer whose guaranteed backlog stays over
/// capacity for a sustained interval is disconnected outright rather than
/// letting the queue grow unbounded (trading a freeze for a memory leak).
///
/// Reads remain blocking on background threads (one accept loop on the host;
/// one read loop per peer). Site callbacks happen on those threads; an
/// implementor wanting single-owner dispatch funnels them through a queue,
/// exactly as FedMessaging's <c>m_csMsgList</c> serializer does. The accept
/// loop never performs a blocking read itself: each accepted connection's
/// greeting read runs on its own thread (P312), so a stalled greet can block
/// only that connection — never the next <c>AcceptTcpClient()</c> — and a
/// socket <c>ReceiveTimeout</c> bounds even that read.
/// </summary>
public sealed class TcpTransport : IServerTransport, ISendPoolDiagnostics
{
    private enum FrameType : byte { Greet = 0x01, Data = 0x02 }

    private const int LenWidth = 4;
    private const int HeaderWidth = 1 + LenWidth;

    // P654 (H-02/H-21) — the SANITY cap for the CLIENT half's inbound frames
    // (server -> client): a connected client may legitimately receive a large
    // world/export burst, so it keeps the historical ~16 MiB ceiling.
    private const int MaximumFrame = 1 << 24; // sanity cap (~16 MiB)

    // P654 (H-02) — the SERVER half's inbound DATA-phase frame cap. Client ->
    // server traffic is tiny: the largest legitimate client message is about a
    // 1.1 KB LOGONREQ, so 64 KiB is generous. A pre-auth peer can no longer
    // claim a 16 MiB body up front (the old code allocated `new byte[lenRaw]`
    // before a single body byte arrived -> 512 MiB held with 32 slowloris
    // connections). Bounding each in-progress frame to 64 KiB also bounds the
    // per-frame CRC work to a negligible amount on the sim thread (H-21).
    // Internal/settable so the server binds it from config and tests can
    // shrink it.
    public static uint ServerInboundMaxFrame { get; set; } = 64u * 1024;

    // P654 (H-02) — a read DEADLINE for a frame whose body is in progress (a
    // peer that has sent a header then dribbles body bytes, or stalls) is
    // dropped after this long rather than parking a buffer + thread forever.
    // Applied ONLY once a frame's header has been read (completing its body),
    // never to an idle-but-healthy data session — an idle peer between frames
    // is unaffected. Internal/settable for the suite.
    public static TimeSpan DataFrameReadTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// P671 — the IDLE timeout for a host-side peer's inbound data session: a
    /// peer that sends NO bytes at all for this long (silent link) is dropped
    /// as link-dead. This is the counterpart to <see cref="DataFrameReadTimeout"/>:
    /// that bounds a frame once it has STARTED (header byte seen), while this
    /// bounds the silence BETWEEN frames. Aligned with the native client's
    /// link-dead tolerance <c>g_sDeadTime = 30</c> (clintlib.cpp:2047). A healthy
    /// client never trips it, because the shared client session keep-alive sends
    /// a <c>CS_PING</c> every 6 s (<c>clintlib.cpp:2050-2087 CheckServerLag</c>),
    /// so a well-behaved peer always has traffic well inside this window.
    /// Internal/settable so the server binds it from config and the suite can
    /// shrink it for a fast, deterministic test.
    /// </summary>
    public static TimeSpan DataLinkIdleTimeout { get; set; } = TimeSpan.FromSeconds(30);

    // P654 (H-15) — resource caps on the accept path. Without them a hostile
    // or runaway peer can open unbounded connections (one thread per
    // connection) and consume the process. All internal/settable so the server
    // binds them from config and the suite can shrink them for fast tests.
    //    MaxConnections       — hard ceiling on live connections (greet +
    //                           established). 1024 accommodates the 200v200
    //                           rig comfortably.
    //    MaxConnectionsPerIp   — ceiling on connections from one source address
    //                           (default 64: a sane public-server default; the
    //                           200v200 rig's ~390 bots all come from one MAC
    //                           host, so the rig's recommended config raises
    //                           this — see README).
    //    MaxPendingHandshake   — ceiling on connections still in the greeting
    //                           phase (the pre-OnPeerJoined window).
    public static int MaxConnections { get; set; } = 1024;
    public static int MaxConnectionsPerIp { get; set; } = 64;
    /// <summary>HO1 — this computer's own address when it differs; null = as every other.</summary>
    public static int? MaxConnectionsLoopback { get; set; }
    public static int MaxConnectionsFrom(IPAddress address) => MaxConnectionsLoopback is { } own
        && IPAddress.IsLoopback(address) ? own : MaxConnectionsPerIp;

    /// <summary>HO1 — bytes written to other computers since the start; this computer's bots do not count.</summary>
    public long BytesToOthers => Interlocked.Read(ref _sendCounters.ToOthers);
    public static int MaxPendingHandshake { get; set; } = 256;

    // P312: the greeting body is just a player name (a few dozen bytes), so a
    // staller must never be able to claim a 16 MiB greeting and force that
    // allocation before the length is even plausibly backed by real data. This
    // cap is enforced BEFORE any body allocation in ReadFrame (see HandlePeer).
    private const uint MaximumGreeting = 4096;

    // P311: a real send timeout on the socket (layer 2 of defense — even the
    // writer thread's blocking Write gives up rather than hanging forever) and
    // a modest send buffer so a stalled peer's backlog surfaces quickly. The
    // OS-default SendTimeout of 0 (infinite) is precisely the bug this fixes.
    // Internal/settable (P645) so the suite can shrink it for a fast,
    // deterministic send-timeout test on the dedicated (blocking) writer.
    internal static int SendTimeoutMs { get; set; } = 10_000;
    private const int SendBufferSize = 8 * 1024;

    // P670 — pooled sockets are NON-BLOCKING (P645). SendTimeout does not
    // bound normal pool turns; Socket.Send returns partial progress / WouldBlock.
    // Retain the historical defensive timeout; it is not the pool's fairness budget.
    private const int PoolSendTimeoutMs = 250;

    // P312: the default greeting-read timeout on an accepted socket (10 s). A
    // real client sends its name in microseconds on connect, so this is very
    // generous for legitimate joins; its sole purpose is to make a connection
    // that sends nothing (or a partial frame) give up and be dropped cleanly
    // instead of parking forever on a per-connection greeting thread. Note the
    // timeout is reset to 0 (infinite) right after a successful greeting so an
    // idle-but-healthy data session is never dropped for going quiet.
    private const int ReceiveTimeoutMs = 10_000;

    /// <summary>P311 test seam: how long a peer's guaranteed backlog may sit over
    /// capacity before the peer is disconnected outright. Internal so the test
    /// suite can tighten it for a fast, deterministic overflow test.</summary>
    internal static TimeSpan OverflowTimeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>P611 — the real liveness timeout that replaces the old
    /// "never-drained" anti-zombie rule: a peer whose send queue holds data but
    /// whose socket has accepted NO bytes for this long is dead and is
    /// disconnected (<see cref="DisconnectReason.NoWriteProgress"/>). Matches
    /// the native client's link-dead tolerance of 30 s (clintlib.cpp:2047,
    /// <c>g_sDeadTime = 30</c>). Internal so tests can tighten it for a fast,
    /// deterministic liveness test.</summary>
    internal static TimeSpan NoWriteProgressTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>P619c — the longer liveness grace granted to a connected HUMAN
    /// client (marked via <see cref="SetPeerHuman"/> from the server when a
    /// non-harness character name logs on). A human workstation that hiccups
    /// (OBS recording, heavy compile, 390 bots sharing its cores) must not be
    /// mass-disconnected the way the 2026-10-12 P611 rule cut Domingo's client.
    /// Dead sockets are still dropped after this grace; overflow-disconnect is
    /// disabled for humans (shedding/coalescing already bounds the queue). MCP
    /// bots keep the strict <see cref="NoWriteProgressTimeout"/>. Configurable
    /// via <c>transport.humanGraceSeconds</c> (default 60). Public so the server
    /// binds it from config at boot.</summary>
    public static TimeSpan HumanGraceTimeout { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>P311 test seam: the per-peer queued-byte bound (8 MiB in
    /// production). Internal so tests can shrink it to force an overflow
    /// deterministically on loopback, where OS socket buffers otherwise swallow
    /// a burst.</summary>
    internal static long CapacityBytes { get; set; } = 8L * 1024 * 1024;

    /// <summary>P645 — the ABSOLUTE per-peer queued-byte ceiling, humans
    /// included. Where <see cref="CapacityBytes"/> is the soft cap (it triggers
    /// stream-frame shedding and the timed <see cref="DisconnectReason.QueueOverCapacity"/>
    /// rule, which is exempt for humans), this is a hard memory bound: a peer
    /// whose queued bytes exceed it is disconnected outright
    /// (<see cref="DisconnectReason.QueueHardCap"/>) with no exemption, so a
    /// guaranteed-traffic flood (e.g. PING reply amplification) can never grow a
    /// peer's queue without limit. A few × <see cref="CapacityBytes"/> so a
    /// legitimate join/world/export burst (measured at 200v200, P645) never
    /// trips it. Internal so tests can shrink it for a fast, deterministic test.</summary>
    internal static long HardCapBytes { get; set; } = 4L * 1024 * 1024 * 8; // 32 MiB = 4 × CapacityBytes

    /// <summary>P312 test seam: how long an accepted peer may connect and send
    /// nothing (or a partial frame) before its greeting read gives up and the
    /// connection is dropped. Internal so the test suite can shorten it for a
    /// fast, deterministic greeting-timeout test.</summary>
    internal static TimeSpan GreetTimeout { get; set; } = TimeSpan.FromSeconds(ReceiveTimeoutMs / 1000.0);

    private readonly ITransportSite _site;
    private readonly object _gate = new();
    private readonly Dictionary<ConnectionId, PeerSender> _peers = new();
    private readonly List<Thread> _threads = new();
    // P654 (H-15) — accept-path resource accounting, guarded by _gate:
    //   _activeByIp        — every LIVE connection (greet or established) by
    //                        source address, for the per-IP cap.
    //   _pendingGreets     — connections still between accept and the end of
    //                        their greeting (pre-OnPeerJoined), for the
    //                        pending-handshake cap and the total-cap tally.
    //   _peerIpById        — each ESTABLISHED peer's source address, removed
    //                        exactly once when the peer is reaped (so the
    //                        per-IP count stays accurate across the data
    //                        session).
    private readonly Dictionary<IPAddress, int> _activeByIp = new();
    private readonly Dictionary<ConnectionId, IPAddress> _peerIpById = new();
    private int _pendingGreets;
    // P605 — send-draining mode and (in pool mode) the fixed worker pool.
    // The client half always uses a dedicated writer (a single connection gains
    // nothing from the pool), so _pool is only ever populated on the host.
    private readonly TransportMode _mode;
    private readonly int _poolWorkerCount;
    private SendWorkerPool? _pool;
    private readonly SendCounters _sendCounters = new();
    private readonly SendStallDetector _sendStallDetector = new();
    private long _sendWindowStarted = Stopwatch.GetTimestamp();
    private long _lastEnqueued, _lastWritten, _lastQueued;

    /// <summary>Lifetime host bytes actually accepted by Socket.Send / NetworkStream.Write,
    /// including outer framing. Does not imply receipt by the remote application.</summary>
    public long TotalWrittenBytes => Interlocked.Read(ref _sendCounters.Written);
    public long TotalEnqueuedBytes => Interlocked.Read(ref _sendCounters.Enqueued);

    // P605 test seam (InternalsVisibleTo): the mode a transport constructed
    // without an explicit mode argument falls back to. Lets the transport test
    // suite run the SAME body under both modes. (This is a transport-test
    // fallback, independent of the SERVER config default, which since P887 is
    // pool — the server always passes its resolved mode explicitly.)
    internal static TransportMode DefaultMode { get; set; } = TransportMode.ThreadPerPeer;
    // Exactly-once guard so <c>OnPeerLeft</c> fires once even when both the peer's
    // read loop and the overflow/disconnect path (DropPeer) try to reap it.
    // P967 — this set is now purely the GRACEFUL-CLOSE ("retire, then flush")
    // marker: it is added by ClosePeerAfterFlush and removed by the raise, so it
    // is bounded by peers currently draining.
    private readonly ConcurrentDictionary<ConnectionId, byte> _closingPeers = new();
    // P311 introduced the ended-peer table as the exactly-once OnPeerLeft guard;
    // P654 (H-14) made it the late-packet suppression predicate IsPeerClosed
    // reads ("queued inbound packets must not rearm it"). P967 keeps those two
    // jobs but BOUNDS the table and gives each entry a lifecycle:
    //   0 = the peer left while its receive side was still draining;
    //   1 = the receive side has fully drained (the received frame stream for
    //       this id is over), so the marker may be retired.
    // Only drained markers enter _endedOrder, which is trimmed to
    // MaxEndedRetention: connection ids are minted monotonically
    // (Interlocked.Increment, no reuse), so a bounded RECENT window is enough
    // for suppression and for the server's per-connection lifecycle reads
    // (P765's migration guards check IsPeerClosed a few batches after a
    // departure), while a long-uptime process can no longer retain one entry per
    // historical connection. The exactly-once raise no longer depends on this
    // table at all (it lives on PeerSender.Ended), so retirement cannot cause a
    // second OnPeerLeft.
    private readonly ConcurrentDictionary<ConnectionId, byte> _peerEnded = new();
    private readonly Queue<ConnectionId> _endedOrder = new();   // guarded by _gate
    internal const int MaxEndedRetention = 2048;
    // P967 — greeting-phase ownership. Every accepted socket that is still in
    // its greeting read (P312 gives it its own thread) is recorded here so
    // <see cref="Shutdown"/> can close the socket and join the thread BEFORE it
    // tears down the sender pool. Guarded by _gate.
    private readonly HashSet<TcpClient> _greetSockets = new();
    private readonly List<Thread> _greetThreads = new();
    // P967 — shutdown generation. Incremented under _gate by every Shutdown so a
    // greeting that already passed its running check cannot publish
    // <see cref="ITransportSite.OnPeerJoined"/> after Shutdown has torn the
    // transport down; HandlePeer re-checks it before inserting the peer and
    // again before the callback.
    private long _generation;
    // P606 — per-window disconnect counts by reason. Incremented on every peer
    // disconnect (reader thread / sender thread), drained by the server each
    // report window via <see cref="DrainDisconnectCounts"/> so the profiler log
    // shows a "by reason" summary. Thread-safe (disconnects are not on the sim
    // thread).
    private readonly ConcurrentDictionary<DisconnectReason, int> _disconnectCounts = new();
    private TcpListener? _listener;
    private NetworkStream? _clientStream;
    private PeerSender? _clientSender;
    // Guarded by _gate: a late receive/keep-alive reply after teardown is
    // expected; sending before any successful Join remains a programming error.
    private bool _clientHasConnected;
    private bool _clientClosedSendLogged;
    private bool _isHost;
    private volatile bool _running;
    // P320 — set in Shutdown() so the client read-loop's finally knows the
    // close was intentional and must NOT raise OnSessionLost (only an
    // unexpected server drop / network loss is a session loss worth surfacing).
    private volatile bool _intentionalShutdown;
    // P320 — exactly-once guard so OnSessionLost fires once per lost session
    // even though several paths (read-loop finally, DropClient) can unwind.
    private volatile bool _clientSessionLostRaised;
    // P606 — the exception / reason that ended the client's read loop, so a
    // "SESSION LOST" is logged WITH its cause instead of silently.
    private volatile string? _clientReadFailure;
    private ushort _boundPort;
    private int _nextPeerId; // host id fountain (client self is 0); minted via Interlocked.Increment in HandlePeer

    public TcpTransport(ITransportSite site)
        : this(site, DefaultMode, poolWorkers: 0) { }

    /// <summary>
    /// P605 — construct with an explicit send-draining mode and, for pool mode,
    /// the number of pool workers (0 = the default, about the core count).
    /// The server passes its resolved <c>transport.mode</c> here at boot.
    /// </summary>
    public TcpTransport(ITransportSite site, TransportMode mode, int poolWorkers = 0)
    {
        _site = site;
        _mode = mode;
        _poolWorkerCount = poolWorkers > 0
            ? poolWorkers
            : Math.Max(1, Environment.ProcessorCount);
    }

    public bool IsConnected { get; private set; }
    public ConnectionId LocalId { get; private set; } = ConnectionId.Me;
    public ushort BoundPort => _boundPort;

    // Test seam: stop/restart the host after the running check but before accept.
    internal Action? BeforeAcceptForTesting { get; set; }

    /// <summary>P661: optional host-only accounting. Set before Host; client
    /// transports retain the null fast path. No send policy depends on it.</summary>
    public EgressAccounting? Egress { get; init; }

    /// <summary>P813d: optional host-only reliable-tier telemetry (shed/park/
    /// coalesce per class). Set before Host; mirrors <see cref="Egress"/>'s
    /// null fast path. No send policy depends on it.</summary>
    public ReliableTelemetry? Reliable { get; init; }

    /// <summary>P866 — the native <c>g.pServerCounters</c> object
    /// (<c>FedSrv/counters.h:8-30</c>). Host-only, set before <see cref="Host"/>;
    /// the client half leaves it null. Fed from the per-peer send queue exactly
    /// where native's <c>OnMessageSent</c> fired (see
    /// <see cref="Transport.ServerCounters.RecordFrame"/>).</summary>
    public ServerCounters? ServerCounters { get; init; }

    /// <summary>
    /// P813d — EXPERIMENTAL, default OFF. When true, ordered-guaranteed
    /// one-shot frames (coalesceKey==0, guaranteed — chat, kills, deaths, docks,
    /// ship deletes, game over) are routed into a dedicated per-peer
    /// <b>park lane</b> that is drained strictly before the ordinary ordered and
    /// stream lanes, so a one-shot is never delayed behind accumulated bulk
    /// ordered traffic or shed-eligible stream backlog, and is never shed or
    /// coalesced. When false (the default), one-shots ride the ordinary ordered
    /// lane exactly as today — behaviour byte-for-byte unchanged. Bounded: the
    /// park lane still counts toward the byte cap and per-peer FIFO order is
    /// preserved. Set by the server from <c>transport.reliableOneShot</c>;
    /// tests set it directly on the transport.
    /// </summary>
    public bool ReliableOneShot { get; set; }

    /// <summary>P898 experiment, default off: gather at most 32 queued frames
    /// into one nonblocking pool socket send (16 KiB gathering budget). TCP frame
    /// boundaries, partial progress, and the 8 KiB socket buffer are preserved.</summary>
    public bool TcpBatchWrites { get; init; }

    public void Host(ushort port = 0) => Host(port, null);

    public void Host(ushort port, IPAddress? bindAddress)
    {
        if (_running) throw new InvalidOperationException("transport already running");
        _isHost = true;
        var listener = new TcpListener(bindAddress ?? IPAddress.Any, port);
        _listener = listener;
        listener.Start();
        _boundPort = (ushort)((IPEndPoint)listener.LocalEndpoint).Port;
        _running = true;
        IsConnected = true;
        // P605 — pool mode spins up the fixed worker pool up-front; peer
        // senders then register with it instead of spawning per-peer threads.
        if (_mode == TransportMode.Pool)
            _pool = new SendWorkerPool(_poolWorkerCount);
        Spawn(() => ReceiveLoopStart(listener), "accept");
    }

    /// <summary>
    /// RS-H05b — the config-boot replay host: mark this transport as the server half
    /// (so <see cref="Send"/> to an unknown peer is the production silent drop, not the
    /// client's "not connected" throw) WITHOUT binding a listening socket. The replay
    /// applies every event through the host seam, so it must never accept a real
    /// connection: a stray client would be an untaped input. Only the differential
    /// harness calls this (opt-in, default off); the production boot always uses
    /// <see cref="Host(ushort, IPAddress?)"/>.
    /// </summary>
    internal void BeginHostWithoutListener()
    {
        if (_running) throw new InvalidOperationException("transport already running");
        _isHost = true;
        IsConnected = true;
        _running = true;
    }

    private CancellationTokenSource? _clientConnectCancellation;
    internal Func<TcpClient, string, ushort, CancellationToken, ValueTask>? ConnectClientForTesting { get; set; }

    public void Join(string address, ushort port, string playerName)
        => JoinAsync(address, port, playerName).GetAwaiter().GetResult();

    /// <summary>Client DNS and TCP establishment share a ten-second ceiling.
    /// Session/handshake cancellation can impose a shorter overall deadline.</summary>
    public async Task JoinAsync(string address, ushort port, string playerName, CancellationToken cancellationToken = default)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        var client = new TcpClient();
        bool published = false;
        lock (_gate)
        {
            if (_running || _clientConnectCancellation is not null)
            {
                client.Dispose();
                throw new InvalidOperationException("transport already running");
            }
            _clientConnectCancellation = deadline;
        }
        try
        {
            if (ConnectClientForTesting is { } connect)
                await connect(client, address, port, deadline.Token).ConfigureAwait(false);
            else
                await client.ConnectAsync(address, port, deadline.Token).ConfigureAwait(false);
            lock (_gate)
            {
                deadline.Token.ThrowIfCancellationRequested();
                if (!ReferenceEquals(_clientConnectCancellation, deadline)) throw new OperationCanceledException("transport shut down during connect");
                // Disable Nagle's algorithm (off by default in .NET's TcpClient). This
                // protocol sends frequent small messages (controls every ~50ms, ship
                // updates every tick) — over loopback the resulting Nagle+delayed-ACK
                // interaction (classically ~40ms per small exchange) is negligible at
                // near-zero RTT, but over any REAL network path it compounds into
                // clearly perceptible input lag and slow joins — confirmed live
                // (2026-09-15) on a real LAN connection with zero artificial latency
                // injected.
                client.NoDelay = true;
                // P311: the client half also gets a real send timeout + a send queue,
                // so a dead server never blocks the client caller either.
                client.SendTimeout = SendTimeoutMs;
                _clientStream = client.GetStream();
                _isHost = false;
                _running = true;
                LocalId = ConnectionId.Me; // client self id 0, mirroring Messages.cpp:1603
                // Set up the per-connection send queue; the greeting travels through it
                // (first in the queue, so ordering is preserved) instead of a raw write.
                // P606 — the client half stamps a reason on its sender's death, but
                // DropClient needs none (it just tears the socket down so the read loop
                // unwinds and surfaces OnSessionLost with the real reason).
                var sender = new PeerSender(_clientStream, client, _ => DropClient())
                {
                    Reliable = Reliable,
                    ReliableOneShotPark = ReliableOneShot,
                };
                sender.Start();
                sender.Enqueue(BuildFrame(FrameType.Greet, Encoding.UTF8.GetBytes(playerName)), guaranteed: true, coalesceKey: 0);
                // Published only after the greeting is queued: the session keep-alive
                // thread sends as soon as IsConnected is true, and a data frame ahead of
                // the greeting gets this connection dropped as a protocol error.
                _clientSender = sender;
                _clientHasConnected = true;
                _clientClosedSendLogged = false;
                IsConnected = true;
                Spawn(() =>
                {
                    // P320 — the client read loop ending (server closed / socket error /
                    // network drop) is the client's ONLY detection of a lost session: it
                    // surfaces OnSessionLost (exactly once, unless this was an intentional
                    // Shutdown) so the app can stop sending and show a disconnect UI
                    // instead of silently "flying" a dead world.
                    try { ReadDataLoop(_clientStream!, ConnectionId.Server); }
                    finally { RaiseClientSessionLostIfFirst(); }
                }, "client-read");
                published = true;
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested
            && deadline.IsCancellationRequested && ReferenceEquals(Volatile.Read(ref _clientConnectCancellation), deadline))
        {
            // Our own ten-second ceiling (not the caller, not Shutdown): report a
            // timeout so the join screen shows a real reason, not "task canceled".
            throw new TimeoutException($"timed out connecting to {address}:{port}");
        }
        finally
        {
            lock (_gate)
                if (ReferenceEquals(_clientConnectCancellation, deadline)) _clientConnectCancellation = null;
            if (!published) client.Dispose();
        }
    }

    public void Send(ConnectionId target, ReadOnlySpan<byte> data, bool guaranteed)
        => Send(target, data, guaranteed, coalesceKey: 0);

    /// <summary>
    /// P606 — <see cref="Send"/> with an optional per-peer coalesce key. When
    /// <paramref name="coalesceKey"/> is non-zero the packet is treated as a
    /// <b>latest-wins</b> stream frame: if this peer's queue already holds a
    /// pending frame for the same key (e.g. a previous tick's ship-state batch),
    /// the older one is <em>superseded in place</em> by the new one, so a slow
    /// client's queue keeps at most the newest pending entry per key instead of
    /// accumulating every tick's stale snapshot. Zero = ordinary ordered traffic
    /// (chat, kills, joins, events) which is never coalesced.
    /// </summary>
    public void Send(ConnectionId target, ReadOnlySpan<byte> data, bool guaranteed, int coalesceKey)
    {
        PeerSender? ps;
        lock (_gate)
        {
            if (_isHost)
            {
                // Host-half race window (P60): a peer's read loop may already have
                // reaped it (removing the id from _peers in its finally) before the
                // sim thread has drained the matching PeerLeftEvt and removed it
                // from the broadcast set. Landing in that window is an expected
                // outcome of a peer departing mid-tick, not a bug — and throwing
                // here escalates one peer's drop into killing the whole server
                // (ServerMain.RunAsync's outer catch prints and exits 1). So drop
                // silently; the peer's own "[conn] peer N left" line is logged once
                // when the event drains, no per-packet spam.
                if (IsPeerClosed(target) || !_peers.TryGetValue(target, out ps!))
                    return; // already gone — nothing to send
            }
            else
            {
                ps = _clientSender;
                if (ps is null)
                {
                    if (!_clientHasConnected) throw new InvalidOperationException("not connected");
                    // Shutdown and sender-worker failure can clear the sender
                    // while OnReceive is still dispatching. A connected check
                    // at any caller cannot close this race. Native returns a
                    // failed send without throwing (_Utility/TcpTransport.cpp:
                    // 282-287; _Utility/Messages.cpp:594-605 logs the result).
                    if (!_clientClosedSendLogged)
                    {
                        _clientClosedSendLogged = true;
                        Console.WriteLine("[client] send dropped: connection already closed");
                    }
                    return;
                }
            }
        }
        // Enqueue-and-return: never blocks on socket I/O. A dead/disconnected
        // peer's sender no-ops its enqueue internally.
        ps.EnqueueData(data, guaranteed, coalesceKey);
    }

    /// <summary>
    /// P606 — <see cref="SendCoalescing"/> sends a latest-wins stream frame as
    /// <b>non-guaranteed</b> (best-effort): it is the natural overflow-shed
    /// candidate (native sends HEAVY/LIGHT_SHIPS_UPDATE with FM_NOT_GUARANTEED,
    /// FedSrv.CPP:4189) and it supersedes any older pending frame with the same
    /// key, so a slow client's queue stays small and current instead of
    /// accumulating stale ship-state snapshots.
    /// </summary>
    public void SendCoalescing(ConnectionId target, ReadOnlySpan<byte> data, int coalesceKey)
        => Send(target, data, guaranteed: false, coalesceKey);

    /// <summary>P608 — coalesce-keyed latest-wins frame sent GUARANTEED (never
    /// shed under capacity, but still superseded in place per key so the backlog
    /// stays bounded). See <see cref="ITransport.SendGuaranteedCoalescing"/>.</summary>
    public void SendGuaranteedCoalescing(ConnectionId target, ReadOnlySpan<byte> data, int coalesceKey)
        => Send(target, data, guaranteed: true, coalesceKey);

    /// <summary>Server-observed socket provenance; never uses greeting/name data.</summary>
    public bool IsPeerLoopback(ConnectionId id)
    {
        lock (_gate) return _peers.TryGetValue(id, out var peer) && peer.IsLoopback;
    }

    /// <summary>
    /// P619c — mark a connection as a connected HUMAN client (the server calls
    /// this when a non-harness character name — anything not under the MCP
    /// prefix — logs on). Human clients get the longer
    /// <see cref="HumanGraceTimeout"/> liveness grace and are not
    /// overflow-disconnected, so a real player whose machine hiccups is not cut
    /// the way P611 cut Domingo's client on 2026-10-12. Connections never marked
    /// (MCP bots, and every raw/synthetic peer) keep the strict
    /// <see cref="NoWriteProgressTimeout"/> + overflow limits. Idempotent;
    /// unknown/already-gone ids are ignored.
    /// </summary>
    public bool IsPeerHuman(ConnectionId id)
    {
        lock (_gate) return _peers.TryGetValue(id, out var peer) && peer.IsHuman;
    }

    public void SetPeerHuman(ConnectionId id, bool human)
    {
        lock (_gate)
        {
            if (_peers.TryGetValue(id, out var ps)) ps.IsHuman = human;
        }
    }

    public void Shutdown()
    {
        lock (_gate)
        {
            _clientConnectCancellation?.Cancel();
            _clientConnectCancellation = null;
        }
        if (!_running) return;
        // P320 — flag the close as intentional so the client read-loop's finally
        // (which unwinds as we close the socket) does NOT raise OnSessionLost: a
        // deliberate Shutdown is not a connection loss.
        _intentionalShutdown = true;
        IsConnected = false;

        TcpClient[] greets;
        Thread[] greetThreads;
        PeerSender[] senders;
        Thread[] threads;
        lock (_gate)
        {
            // P967 — the running flag flips UNDER _gate, the same gate the accept
            // path takes before it adopts an accepted socket and the gate
            // HandlePeer takes before it inserts a peer. Either a greeting is
            // registered before this snapshot (so it is closed and joined below)
            // or its accept path sees _running == false and never starts one.
            _running = false;
            _generation++;
            greets = _greetSockets.ToArray();
            _greetSockets.Clear();
            greetThreads = _greetThreads.ToArray();
            _greetThreads.Clear();
            senders = _peers.Values.Append(_clientSender!)
                              .Where(s => s is not null).Distinct().ToArray();
            _peers.Clear();
            _clientSender = null;
            threads = _threads.ToArray();
        }
        try { _listener?.Stop(); } catch { /* already stopped */ }
        // P967 — a greeting in flight is still ours: close its socket so the
        // greeting read fails closed (no peer, no OnPeerJoined, no workers), and
        // join its thread BEFORE the sender pool goes away. Previously these
        // sockets/threads were untracked and a late greeting could publish
        // OnPeerJoined after Shutdown returned.
        foreach (var g in greets) { try { g.Dispose(); } catch { /* best effort */ } }
        foreach (var th in greetThreads) th.Join(500);
        foreach (var s in senders) s.Close();
        foreach (var th in threads) th.Join(500);
        // P605 — stop the worker pool (joins its N threads) so no pooled send
        // thread or queued buffer outlives the transport.
        _pool?.Shutdown();
        _pool = null;
    }

    // ---- host accept loop ----------------------------------------------
    private void ReceiveLoopStart(TcpListener l)
    {
        try
        {
            while (_running && ReferenceEquals(l, _listener))
            {
                BeforeAcceptForTesting?.Invoke();
                TcpClient client = l.AcceptTcpClient();
                ConfigureAcceptedSocket(client);
                // P654 (H-15) — resource caps before we commit a thread to this
                // connection: total connections, per-source-IP, and pending
                // (greet-phase) handshakes. A refused connection is closed
                // immediately (never gets a greet thread) and logged once. The
                // per-IP cap is why a single hostile host (or a runaway bot
                // host) can no longer exhaust the process; the 200v200 rig's
                // ~390 bots all come from one MAC host, so its recommended
                // config raises MaxConnectionsPerIp (see README).
                var remote = RemoteIpOf(client);
                bool accepted = false;
                bool stopping = false;
                Thread? greet = null;
                lock (_gate)
                {
                    if (!_running || !ReferenceEquals(l, _listener))
                    {
                        // P967 — Shutdown won between the loop check and this
                        // accept: never adopt the socket (no greet thread may be
                        // started after the shutdown snapshot).
                        stopping = true;
                    }
                    else
                    {
                        int live = _peers.Count + _pendingGreets;
                        int perIp = _activeByIp.TryGetValue(remote, out var c) ? c : 0;
                        if (live >= MaxConnections)
                        {
                            LogCapRefusal(client, $"total connection cap {MaxConnections} reached");
                        }
                        else if (perIp >= MaxConnectionsFrom(remote))
                        {
                            LogCapRefusal(client, $"per-IP cap {MaxConnectionsFrom(remote)} reached for {remote}");
                        }
                        else if (_pendingGreets >= MaxPendingHandshake)
                        {
                            LogCapRefusal(client, $"pending-handshake cap {MaxPendingHandshake} reached");
                        }
                        else
                        {
                            accepted = true;
                            _pendingGreets++;
                            _activeByIp[remote] = perIp + 1;
                            // P967 — adopt the greeting socket and its thread while
                            // holding the same gate Shutdown snapshots under, so
                            // the two can never miss each other.
                            _greetSockets.Add(client);
                            greet = new Thread(() => HandleGreet(client, remote))
                            { IsBackground = true, Name = "greet" };
                            _greetThreads.Add(greet);
                            _threads.Add(greet);
                            // P967 — start it HERE, under the gate: a thread that
                            // is registered must already be started, or Shutdown's
                            // Join would race an unstarted Thread.
                            greet.Start();
                        }
                    }
                }
                if (stopping)
                {
                    try { client.Dispose(); } catch { /* best effort */ }
                    return;
                }
                if (!accepted)
                {
                    try { client.Dispose(); } catch { /* best effort */ }
                    continue;
                }
                // P312: the greeting read now runs on ITS OWN thread per
                // connection (HandlePeer), so AcceptTcpClient() returns
                // immediately. Previously HandlePeer ran inline here and its
                // synchronous greeting read could park this accept thread
                // forever — one connection that connects and sends nothing
                // silently blocked every new join (review finding C2). With the
                // read off the accept loop, a stalled greet blocks only that
                // connection's own thread and the loop keeps accepting.
                // (P967 — the thread was adopted and started under _gate above,
                // so Shutdown owns it.)
            }
        }
        catch (SocketException) { /* listener stopped */ }
        catch (ObjectDisposedException) { /* disposed */ }
        // Stop can win after the loop check; AcceptTcpClient then reports
        // "Not listening". A restarted host may already have _running=true,
        // so this loop must also recognize its superseded listener. Keep
        // unexpected InvalidOperationException on the live listener visible.
        catch (InvalidOperationException) when (!_running || !ReferenceEquals(l, _listener)) { }
    }

    /// <summary>Configure a newly-accepted peer socket: disable Nagle (both ends
    /// need it), bound the send path (P311: SendTimeout + a modest send buffer so
    /// a stalled consumer surfaces promptly), and — new in P312 — a real
    /// <c>ReceiveTimeout</c> so the greeting read gives up instead of parking
    /// forever if a peer connects and sends nothing (finding C2).</summary>
    private static void ConfigureAcceptedSocket(TcpClient client)
    {
        client.NoDelay = true; // see Join's matching remark — both ends need this
        // P311: bound the accepted peer's send buffer and give its socket
        // a real send timeout so a stalled consumer surfaces promptly.
        client.SendTimeout = SendTimeoutMs;
        client.SendBufferSize = SendBufferSize;
        // P312: bound the greeting read. This is cleared back to 0 (infinite)
        // in HandlePeer right after a successful greeting, so it applies only to
        // the join handshake, never to the peer's data session.
        client.ReceiveTimeout = (int)GreetTimeout.TotalMilliseconds;
    }

    private void HandlePeer(TcpClient client, IPAddress remote)
    {
        NetworkStream? stream = null;
        ConnectionId id = default;
        PeerSender? sender = null;
        bool established = false;
        bool joined = false;
        try
        {
            stream = client.GetStream();
            // The greeting body is just a player name, so cap it well below the
            // generic MaximumFrame: a staller claiming a huge greeting length
            // it never sends is rejected here (before any big allocation),
            // closing the C2 compounding vector.
            //
            // P1023 (R1 finding F6) — the greeting had NO absolute deadline: the
            // socket's ReceiveTimeout bounds each READ, so a peer that sent the
            // header and then one body byte per 100 ms was never timed out ("the
            // deadline restarts on every byte"), holding a handshake slot, a
            // per-IP slot and a greeting thread forever. Pass ONE absolute
            // deadline (accept + GreetTimeout) that bounds the whole greeting —
            // the wait for its first byte (idle deadline) and the header+body
            // once it has started (frame deadline, anchored at that same
            // instant, not re-armed per read) — exactly as the data phase's
            // ReadFrame does with its own bounds (ReadDataLoop).
            long greetDeadline = Environment.TickCount64 + (long)GreetTimeout.TotalMilliseconds;
            (byte type, byte[] body) = ReadFrame(stream, MaximumGreeting, greetDeadline,
                                                 absoluteFrameDeadlineMs: greetDeadline);   // peer's greeting
            if (type != (byte)FrameType.Greet)
            {
                // P606 — a connection that speaks a non-greet frame is a
                // protocol violation (not a client we can talk to).
                CloseQuiet(stream); client.Dispose();
                RecordDisconnectRaw(DisconnectReason.ProtocolError, "peer sent non-greet frame");
                return;
            }
            // Greeting done and the peer is legitimate: restore indefinite reads
            // for its data session, so an idle-but-healthy player is never
            // dropped merely for not sending within the greeting timeout.
            client.ReceiveTimeout = 0;
            string name = Encoding.UTF8.GetString(body);
            // HandlePeer now runs on a per-connection thread, so the host id
            // fountain must be minted atomically — two simultaneous greets must
            // never produce the same id. (_nextPeerId starts at 0 and
            // Interlocked.Increment yields 1 for the first peer.)
            id = new ConnectionId(unchecked((uint)Interlocked.Increment(ref _nextPeerId)));
            sender = new PeerSender(stream, client, r => DropPeer(id, r))
            {
                Counters = _sendCounters,
                Egress = Egress,
                EgressHarness = name.StartsWith("mcp-", StringComparison.Ordinal),
                Reliable = Reliable,
                ReliableOneShotPark = ReliableOneShot,
                ServerCounters = ServerCounters,
                BatchWrites = TcpBatchWrites && _mode == TransportMode.Pool,
            };
            long gen;
            bool live;
            lock (_gate)
            {
                // P967 — the greeting phase ends here: this socket is no longer a
                // pending greet for Shutdown to own, it is a peer (or refused).
                _greetSockets.Remove(client);
                gen = _generation;
                live = _running;
                if (live)
                {
                    _peers[id] = sender;
                    _peerIpById[id] = remote;   // P654 (H-15) — attribute the IP for the per-IP cap
                    established = true;          // this connection survived the greeting
                }
            }
            if (!live)
            {
                // P967 — Shutdown began while this greeting was already past the
                // read: fail closed. No peer is inserted, no OnPeerJoined is
                // raised, and no sender/reader thread is created.
                CloseQuiet(stream); client.Dispose();
                RecordDisconnectRaw(DisconnectReason.Shutdown, "greeting completed after shutdown");
                return;
            }
            StartOrPool(id, sender);
            if (!IsEstablishedPeer(id, sender, gen))
            {
                AbandonLatePeer(id, sender, stream, client);
                established = false;   // the finally below releases the per-IP slot
                return;
            }
            // P866 / SIM-0579 — the whole native OnNewConnection body is a debug
            // log of the connection id and its source IP (FedSrv.CPP:4536-4546,
            // "we don't do anything until they login"); the port mints the id at
            // the greeting (TCP has no DirectPlay connection object), so the log
            // lands here with both facts.
            Console.WriteLine($"[conn] new connection ID: {id} IP: {remote} name '{name}' (FedSrv.CPP:4536-4546)");
            // Constraint: OnPeerJoined BEFORE the app sees any datagram. The
            // greeting above was consumed internally; OnReceive cannot fire
            // until this call has returned. (P967 — the second generation check
            // above means a callback that starts after Shutdown began is
            // impossible; Shutdown also joins this greet thread, so one already
            // inside this window completes before Shutdown returns.)
            _site.OnPeerJoined(id, name);
            joined = true;
        }
        catch (Exception ex)
        {
            // P606 — the greeting read failed: the peer connected but sent
            // nothing (ReceiveTimeout → GreetTimeout), closed early (EOF →
            // ReadErrorOrEof), or sent a bad/oversize frame (ProtocolError).
            // P1023 — a greeting that dribbles past its ABSOLUTE deadline now
            // fails with ReadDeadlineException, which is the greet timeout, not a
            // protocol violation.
            DisconnectReason gr;
            if (ex is EndOfStreamException) gr = DisconnectReason.ReadErrorOrEof;
            else if (ex is ReadDeadlineException || IsSocketTimeout(ex)) gr = DisconnectReason.GreetTimeout;
            // P967 — Shutdown closed this greeting socket on purpose: that is a
            // shutdown, not a protocol violation.
            else if (_intentionalShutdown) gr = DisconnectReason.Shutdown;
            else gr = DisconnectReason.ProtocolError;
            if (stream != null) CloseQuiet(stream);
            client.Dispose();
            RecordDisconnectRaw(gr, $"greeting failed ({gr})");
            return;
        }
        finally
        {
            // P654 (H-15) — the greeting phase is over either way: release the
            // pending-handshake slot. A connection that FAILED the greeting is
            // also released from the per-IP tally (it never became a peer); an
            // established peer keeps its per-IP entry until reaped
            // (RaisePeerLeftOnce).
            lock (_gate)
            {
                if (_pendingGreets > 0) _pendingGreets--;
                if (!established && _activeByIp.TryGetValue(remote, out var cnt))
                {
                    if (cnt > 1) _activeByIp[remote] = cnt - 1;
                    else _activeByIp.Remove(remote);
                }
            }
        }

        if (!joined) return;
        NetworkStream peer = stream!;
        ConnectionId peerId = id;
        PeerSender peerSender = sender!;
        Spawn(() =>
        {
            string? readCause = null;
            try
            {
                readCause = ReadDataLoop(peer, peerId);
            }
            finally
            {
                // The read loop ending (remote closed / socket error) also reaps
                // the peer; OnPeerLeft fires exactly once thanks to the per-peer
                // exactly-once flag on PeerSender (P967).
                lock (_gate) _peers.Remove(peerId);
                if (_mode == TransportMode.Pool) _pool?.Unassign(peerSender);
                peerSender.Close();
                // P606 — the read loop terminating IS a disconnect; record its
                // reason (a clean server Shutdown is the only non-error close).
                bool intentional = _intentionalShutdown;
                RaisePeerLeftOnce(peerSender, peerId, intentional ? DisconnectReason.Shutdown : DisconnectReason.ReadErrorOrEof,
                                  logLine: !intentional, metricCause: readCause);
                // P967 — the receive side for this id is over: its ended-peer
                // marker may now be retired by the bounded window.
                MarkReceiveDrained(peerId);
            }
        }, $"peer-{peerId}");
    }

    /// <summary>P967 — entry point of a tracked greeting thread: runs
    /// <see cref="HandlePeer"/> and retires the thread from the accept-path
    /// accounting whether the greeting succeeded or failed, so
    /// <see cref="TrackedThreadCount"/> and Shutdown's snapshot stay bounded by
    /// the threads that are actually live.</summary>
    private void HandleGreet(TcpClient client, IPAddress remote)
    {
        try
        {
            HandlePeer(client, remote);
        }
        finally
        {
            lock (_gate)
            {
                _greetThreads.Remove(Thread.CurrentThread);
                _threads.Remove(Thread.CurrentThread);
            }
        }
    }

    /// <summary>P967 — is the peer that <paramref name="sender"/> belongs to
    /// still the live peer for <paramref name="id"/> in the shutdown generation
    /// <paramref name="gen"/>? Used to close the establishment-vs-Shutdown race
    /// before <see cref="ITransportSite.OnPeerJoined"/>.</summary>
    private bool IsEstablishedPeer(ConnectionId id, PeerSender sender, long gen)
    {
        lock (_gate)
        {
            return _running && _generation == gen
                && _peers.TryGetValue(id, out var current) && ReferenceEquals(current, sender);
        }
    }

    /// <summary>P967 — tear down a peer that was established a moment before
    /// Shutdown began. It is dropped WITHOUT <see cref="ITransportSite.OnPeerLeft"/>:
    /// no <c>OnPeerJoined</c> was ever raised for it, so the two callbacks stay
    /// paired.</summary>
    private void AbandonLatePeer(ConnectionId id, PeerSender sender, NetworkStream stream, TcpClient client)
    {
        lock (_gate)
        {
            _peers.Remove(id);
            _peerIpById.Remove(id);
        }
        // P654 (H-15) — the peer slot this peer charged is released by
        // HandlePeer's finally (it is no longer "established").
        if (_mode == TransportMode.Pool) _pool?.Unassign(sender);
        sender.Close();
        CloseQuiet(stream);
        try { client.Dispose(); } catch { /* best effort */ }
        RecordDisconnectRaw(DisconnectReason.Shutdown, "peer abandoned before join (shutdown)");
    }

    /// <summary>P605 — start a peer's send path according to the transport's
    /// mode: a dedicated <c>peer-send</c> writer thread (thread-per-peer,
    /// today's behaviour) or registration with the fixed worker pool.</summary>
    private void StartOrPool(ConnectionId id, PeerSender sender)
    {
        if (_mode == TransportMode.Pool && _pool is { } pool)
            pool.Assign(id, sender);
        else
            sender.Start();
    }

    /// <summary>A peer's sender hit its overflow/timeout policy or its socket
    /// died: tear the peer down. Closing the stream unblocks the peer's read
    /// loop, and <see cref="ITransportSite.OnPeerLeft"/> fires here (exactly
    /// once) rather than depending on the read loop noticing — so an overflow
    /// disconnect always surfaces to the server even if the read loop is parked
    /// on a stalled socket.</summary>
    private void DropPeer(ConnectionId id, DisconnectReason reason)
    {
        PeerSender? ps;
        lock (_gate)
        {
            if (!_peers.TryGetValue(id, out ps)) return;   // already reaped (raise done)
            _peers.Remove(id);
        }
        // Attribute the reason BEFORE tearing down the socket: Close() wakes the
        // peer's read loop with a socket error, and the read loop would otherwise
        // race to reap this peer with ReadErrorOrEof — hiding the real send-side
        // cause (NoWriteProgress / QueueOverCapacity / SendTimeout). Recording
        // first guarantees the exactly-once attribution is the initiating path's
        // reason.
        RaisePeerLeftOnce(ps, id, reason, logLine: true);
        if (_mode == TransportMode.Pool) _pool?.Unassign(ps);
        ps.Close();
    }

    /// <summary>P654 (H-14) — proactively disconnect one host-side peer by id
    /// (e.g. the server after a graceful LOGOFF, which must not leave the socket
    /// open to re-arm LOGONREQ and churn ship ids). Raises
    /// <see cref="ITransportSite.OnPeerLeft"/> exactly once with the given
    /// reason, closes the peer's sender (unblocking its read loop). No-op for a
    /// peer that is already gone / for a non-host transport.</summary>
    public void ClosePeer(ConnectionId id, DisconnectReason reason = DisconnectReason.Shutdown)
    {
        if (!_isHost) return;
        DropPeer(id, reason);
    }

    /// <summary>True once a host peer has logically departed, including while
    /// its final replies are draining. Queued inbound packets must not rearm it.
    /// <para>P967 — the P311/P654 tombstone is now BOUNDED: a departed id stays
    /// closed for the recent window (<see cref="MaxEndedRetention"/> drained
    /// departures, plenty for a queued-packet drain and for P765's migration
    /// guards) instead of forever, and a marker is retired only once its receive
    /// side has fully drained (<see cref="MarkReceiveDrained"/>). The old table
    /// kept one entry per historical connection for the life of the process.</para></summary>
    public bool IsPeerClosed(ConnectionId id)
        => _closingPeers.ContainsKey(id) || _peerEnded.ContainsKey(id);

    /// <summary>P866 — the source address recorded when this peer's greeting was
    /// accepted (the same value the accept-time log prints, the port's whole
    /// <c>OnNewConnection</c> body, <c>FedSrv.CPP:4536-4546</c>). <c>null</c> for
    /// an unknown/already-reaped peer or on the client half.</summary>
    public string ProtocolName => "tcp";

    public IPAddress? PeerAddress(ConnectionId id)
    {
        lock (_gate) return _peerIpById.GetValueOrDefault(id);
    }

    /// <summary>Retire a peer immediately, then close its socket after queued
    /// guaranteed replies reach the socket. Native LOGOFF forwards the reply
    /// before deleting the player (FedSrv/FedSrv.CPP:5787-5800). The bounded
    /// drain runs on the existing writer; it never blocks the simulation.</summary>
    public void ClosePeerAfterFlush(ConnectionId id)
    {
        if (!_isHost) return;
        PeerSender? sender;
        lock (_gate)
        {
            if (!_peers.TryGetValue(id, out sender) || !_closingPeers.TryAdd(id, 0)) return;
        }
        sender.CloseAfterFlush();
    }

    /// <summary>P654 (H-15) test seam: the number of live connections (greet +
    /// established) currently counted by the accept-path caps.</summary>
    internal int LiveConnectionCount()
    {
        lock (_gate) return _peers.Count + _pendingGreets;
    }

    /// <summary>P967 test seam: the number of per-connection LIVE lifecycle
    /// entries the transport holds (live peers, their per-IP attribution,
    /// graceful-close markers, pending greetings, greeting sockets). It returns
    /// to 0 once every peer has left; the ended-peer tombstones are separate and
    /// bounded (<see cref="EndedMarkerCount"/>).</summary>
    internal int PerConnectionStateCount()
    {
        lock (_gate) return _peers.Count + _peerIpById.Count + _closingPeers.Count + _pendingGreets + _greetSockets.Count;
    }

    /// <summary>P967 test seam: ended-peer tombstones retained (must never exceed
    /// <see cref="MaxEndedRetention"/> plus the peers whose receive side is still
    /// draining).</summary>
    internal int EndedMarkerCount => _peerEnded.Count;

    /// <summary>P967 — the receive side for <paramref name="id"/> is over (its
    /// read thread exited and no further inbound frame can be produced), so its
    /// tombstone may now be retired by the bounded recent-window trim. Called
    /// from the read loop's finally, after the exactly-once raise.</summary>
    private void MarkReceiveDrained(ConnectionId id)
    {
        if (!_peerEnded.TryGetValue(id, out var state) || state == 1) return;
        lock (_gate)
        {
            if (!_peerEnded.TryUpdate(id, 1, 0)) return;   // already drained/retired
            _endedOrder.Enqueue(id);                       // arm it for retirement
            TrimEndedLocked();
        }
    }

    /// <summary>P967 — evict the oldest DRAINED tombstones past the bound. Only
    /// drained entries are ever queued, so a marker can never be retired while
    /// its receive side still holds packets for that id.</summary>
    private void TrimEndedLocked()
    {
        while (_endedOrder.Count > MaxEndedRetention)
            _peerEnded.TryRemove(_endedOrder.Dequeue(), out _);
    }

    /// <summary>P967 test seam: add an ended-peer tombstone through the production
    /// path (drained = receive side already exited), for the bounded-window proof.</summary>
    internal void AddEndedMarkerForTesting(ConnectionId id)
    {
        _peerEnded.TryAdd(id, 0);
        MarkReceiveDrained(id);
    }

    /// <summary>P967 test seam: add a tombstone whose receive side is still
    /// draining (state 0), to prove such a marker is never retired.</summary>
    internal void PendingMarkerForTesting(ConnectionId id) => _peerEnded.TryAdd(id, 0);

    /// <summary>Raise <see cref="ITransportSite.OnPeerLeft"/> exactly once per
    /// peer, whichever of the read-loop finally / DropPeer gets there first.
    /// The <paramref name="reason"/> is counted into the per-window disconnect
    /// summary (and, unless suppressed for a benign close, logged one line per
    /// peer) the FIRST time this peer is reaped — so exactly one reason is
    /// attributed to each disconnect.
    /// <para>P967 — the exactly-once flag lives on the peer's own
    /// <see cref="PeerSender"/> (released with the peer) instead of in the
    /// unbounded, never-pruned ended-peer dictionary: the flag must survive
    /// exactly as long as some reaping path can still reference this peer, and
    /// no longer.</para></summary>
    private void RaisePeerLeftOnce(PeerSender sender, ConnectionId id, DisconnectReason reason, bool logLine, string? metricCause = null)
    {
        if (Interlocked.Exchange(ref sender.Ended, 1) != 0) return;
        // P967 — a tombstone is added here (not as the raise guard) so
        // IsPeerClosed keeps answering "departed" for late queued packets. It is
        // retired only after the receive side drained (MarkReceiveDrained) and
        // only past the bounded recent window.
        _peerEnded.TryAdd(id, 0);
        _disconnectCounts.AddOrUpdate(reason, 1, (_, c) => c + 1);
        Egress?.RecordTransportDisconnect("tcp", reason, metricCause);
        // P654 (H-15) — release the established peer's per-IP accounting so
        // the per-IP tally stays accurate across the data session (this
        // peer's slot was held since accept, or since it became a peer).
        lock (_gate)
        {
            if (_peerIpById.Remove(id, out var ip) && _activeByIp.TryGetValue(ip, out var cnt))
            {
                if (cnt > 1) _activeByIp[ip] = cnt - 1;
                else _activeByIp.Remove(ip);
            }
        }
        _closingPeers.TryRemove(id, out _);
        if (logLine)
            Console.WriteLine($"[conn-drop] peer {id} left reason={reason}");
        _site.OnPeerLeft(id);
    }

    /// <summary>P654 (H-15) — the source IP of an accepted socket, for the
    /// per-IP connection cap. Falls back to IPv4Loopback if the remote endpoint
    /// is unavailable (it never is on an accepted socket).</summary>
    private static IPAddress RemoteIpOf(TcpClient client)
    {
        try
        {
            if (client.Client.RemoteEndPoint is IPEndPoint ep && ep.Address is { } a)
                return a;
        }
        catch { /* socket torn down mid-check */ }
        return IPAddress.Loopback;
    }

    /// <summary>P654 (H-15) — one (rate-friendly) log line for a refused
    /// connection, so an operator sees a cap was enforced without every
    /// refused attempt spamming the log.</summary>
    private static void LogCapRefusal(TcpClient client, string why)
    {
        Console.WriteLine($"[conn] refused connection from {RemoteIpOf(client)}: {why}");
    }

    /// <summary>P606 — record a disconnect that never earned a connection id
    /// (a failed greeting), so it still shows in the by-reason summary.</summary>
    private void RecordDisconnectRaw(DisconnectReason reason, string detail)
    {
        _disconnectCounts.AddOrUpdate(reason, 1, (_, c) => c + 1);
        Egress?.RecordTransportDisconnect("tcp", reason);
        Console.WriteLine($"[conn-drop] (pre-join) {detail} reason={reason}");
    }

    /// <summary>Does <paramref name="ex"/> (or its inner exception) indicate a
    /// socket timeout (either a receive timeout or a send/SendTimeout)? Both
    /// surface as <see cref="SocketError.TimedOut"/>.</summary>
    private static bool IsSocketTimeout(Exception ex)
    {
        for (Exception? e = ex; e is not null; e = e.InnerException)
            if (e is SocketException se && se.SocketErrorCode == SocketError.TimedOut)
                return true;
        return false;
    }

    /// <summary>P1023 — a read that hit its (idle or in-progress frame) deadline.
    /// Its own type lets the greeting classify it as
    /// <see cref="DisconnectReason.GreetTimeout"/> instead of a generic protocol
    /// error, exactly as a socket receive timeout used to be classified. Still an
    /// <see cref="IOException"/>, so the data loop's catches are unchanged.</summary>
    private sealed class ReadDeadlineException(string message, string cause) : IOException(message)
    { internal string Cause { get; } = cause; }

    /// <summary>P606 — drain (and clear) the per-window disconnect counts by
    /// reason. Called by the server each report window so the profiler log gets
    /// a "disconnects by reason" line; resets the window counter.</summary>
    public IReadOnlyDictionary<DisconnectReason, int> DrainDisconnectCounts()
    {
        var snap = new Dictionary<DisconnectReason, int>();
        foreach (var kv in _disconnectCounts) snap[kv.Key] = kv.Value;
        _disconnectCounts.Clear();
        return snap;
    }

    /// <summary>P606 test seam: total disconnects recorded since boot (all
    /// reasons, never drained) — lets a test assert a disconnect occurred and
    /// its reason without racing the server's window drain.</summary>
    internal int TotalDisconnects()
    {
        int total = 0;
        foreach (var v in _disconnectCounts.Values) total += v;
        return total;
    }

    /// <summary>P670: allocation-free, single-consumer profiler sample into reusable storage.
    /// Buffers must cover the configured connection and worker caps; aggregate totals also
    /// include peers that departed during the window. No send policy depends on this.</summary>
    public SendWindow DrainSendWindow(Span<PeerSendWindow> peers, Span<SendWorkerWindow> workers)
    {
        long now = Stopwatch.GetTimestamp();
        double seconds = (now - _sendWindowStarted) / (double)Stopwatch.Frequency;
        _sendWindowStarted = now;
        long queued = 0;
        int peerCount = 0, workerCount = _pool?.WorkerCount ?? 0;
        lock (_gate)
        {
            if (peers.Length < _peers.Count || workers.Length < workerCount)
                throw new ArgumentException("send diagnostic buffers must cover live peers and pool workers");
            foreach (var (id, sender) in _peers)
            {
                var row = sender.DrainSendWindow(id);
                peers[peerCount++] = row;
                queued += row.QueuedBytes;
            }
        }
        if (_pool is { } pool)
            for (int i = 0; i < workerCount; i++) workers[i] = pool._workers[i].Diagnostics.Drain(i);
        long enqueued = Interlocked.Read(ref _sendCounters.Enqueued);
        long written = TotalWrittenBytes;
        long growth = queued - _lastQueued;
        var window = new SendWindow(seconds, enqueued - _lastEnqueued, written - _lastWritten,
            queued, growth, peerCount, workerCount,
            _sendStallDetector.Observe(seconds, enqueued - _lastEnqueued, written - _lastWritten, growth));
        _lastEnqueued = enqueued;
        _lastWritten = written;
        _lastQueued = queued;
        return window;
    }

    /// <summary>
    /// P634 — aggregate per-peer send-backlog sample for the live 200v200
    /// measurement (scope 1: "per-peer queue depth and the age of the oldest
    /// guaranteed frame"). Over all live peers reports the max ordered-lane and
    /// stream-lane pending frame counts, the max and total queued bytes, and the
    /// max age (ms) of the oldest pending guaranteed frame — the join/world
    /// head-of-line delay this task attacks. Cheap (one lock per peer), called
    /// once per profiler window.
    /// </summary>
    public (int Peers, int MaxOrderedPending, int MaxStreamPending,
            long MaxQueuedBytes, long TotalQueuedBytes, long MaxOldestGuaranteedMs)
        SamplePeerQueues()
    {
        PeerSender[] senders;
        lock (_gate) senders = _peers.Values.ToArray();
        if (senders.Length == 0) return (0, 0, 0, 0, 0, 0);
        int maxOrd = 0, maxStr = 0;
        long maxBytes = 0, total = 0, maxAge = 0;
        foreach (var s in senders)
        {
            var (o, p, b) = s.SnapshotQueue();
            if (o > maxOrd) maxOrd = o;
            if (p > maxStr) maxStr = p;
            if (b > maxBytes) maxBytes = b;
            total += b;
            long age = s.OldestGuaranteedAgeMs();
            if (age > maxAge) maxAge = age;
        }
        return (senders.Length, maxOrd, maxStr, maxBytes, total, maxAge);
    }

    /// <summary>The client-half sender died (server closed / send timeout):
    /// close the client stream so the client read loop unwinds.</summary>
    private void DropClient()
    {
        PeerSender? ps;
        lock (_gate) { ps = _clientSender; _clientSender = null; }
        ps?.Close();
    }

    /// <summary>
    /// P320 — the client half's connection to the server dropped unexpectedly
    /// (server closed / socket error / network loss): set <see cref="IsConnected"/>
    /// false and raise <see cref="ITransportSite.OnSessionLost"/> exactly once so
    /// the app can stop sending controls and surface a disconnect UI instead of
    /// silently rendering a frozen world. Suppressed during an intentional
    /// <see cref="Shutdown"/>, which closes the socket by design.
    /// </summary>
    private void RaiseClientSessionLostIfFirst()
    {
        if (_intentionalShutdown) return;
        if (_clientSessionLostRaised) return;
        _clientSessionLostRaised = true;
        IsConnected = false;
        // P606 — log WHY the session was lost (the read-loop's recorded failure)
        // so a client-side "SESSION LOST" is never unexplained again.
        Console.WriteLine($"[client] SESSION LOST reason={_clientReadFailure ?? "read loop ended"}");
        _site.OnSessionLost();
    }

    // ---- read loop -------------------------------------------------------
    private string? ReadDataLoop(NetworkStream s, ConnectionId from)
    {
        try
        {
            while (_running)
            {
                // P654 (H-02/H-21): the HOST's inbound data frames are capped at
                // ServerInboundMaxFrame (a pre-auth peer can no longer claim a
                // huge body up front), and the body has a read deadline so a
                // header-then-stall connection is dropped instead of parking a
                // buffer + thread. The CLIENT half keeps the larger MaximumFrame
                // (server -> client world/export bursts) and no deadline (it is
                // the trusted server speaking).
                //
                // P671 — split the HOST's read bounds into two distinct
                // timeouts, because the old single deadline (computed here,
                // BEFORE ReadFrame) measured IDLE time, not a stalled in-progress
                // frame — so a client that simply sent nothing for 30 s (a docked
                // or staged bot that never sends CS_PING) was wrongly dropped as
                // ReadErrorOrEof. Now:
                //   * DataLinkIdleTimeout  bounds the SILENCE between frames (no
                //     byte at all) — the link-dead case; a healthy client never
                //     hits it because it pings every 6 s;
                //   * DataFrameReadTimeout  bounds a frame once it has STARTED
                //     (first header byte seen), preserving P654's protection
                //     against header-then-stall attackers.
                uint cap = _isHost ? ServerInboundMaxFrame : MaximumFrame;
                long idleDeadline = _isHost
                    ? Environment.TickCount64 + (long)DataLinkIdleTimeout.TotalMilliseconds : 0;
                long frameTimeoutMs = _isHost ? (long)DataFrameReadTimeout.TotalMilliseconds : 0;
                (byte type, byte[] body) = ReadFrame(s, cap, idleDeadline, frameTimeoutMs);
                if (type != (byte)FrameType.Data) { CloseQuiet(s); return null; }
                // P1023 (R1 finding F3) — a data frame shorter than the packet's
                // trailing CRC cannot be a packet: FedPacket.Unpack rejects
                // anything under 4 bytes ("packet shorter than the CRC slot",
                // FedPacket.cs:103-104). Native has no explicit length guard at
                // all — PacketSize() subtracts the CRC width from a DWORD
                // (messagecore.h:431-438), so a shorter packet UNDERFLOWS into the
                // CRC compare (Messages.cpp:934-935), which can only fail and whose
                // failure path deletes the connection ("we have no choice but to
                // nuke 'em", FedSrv.CPP:4591-4603); FedMessaging accepts a
                // zero-length receive at OnReceive (Messages.cpp:313-325) and the
                // native bad-CRC log guards `cbMsg >= 2/4` (FedSrv.CPP:4599), i.e.
                // short packets are expected to land there. The port rejects it
                // HERE, at the framing layer, instead of queueing an event only the
                // drain would eventually kill — a zero-length frame reserved no
                // queue budget at all, which is what let millions of them pile up.
                // Same reason the dispatch layer already uses for this condition
                // (Server.Dispatch.cs:42).
                if (body.Length < FedPacket.CrcWidth)
                {
                    if (_isHost)
                    {
                        Console.WriteLine($"[wire] data frame of {body.Length} B is shorter than the {FedPacket.CrcWidth}-byte packet CRC from peer {from} — dropping the peer (FedSrv.CPP:4591-4603)");
                        DropPeer(from, DisconnectReason.BadCrc);
                    }
                    else _clientReadFailure = $"server sent a {body.Length}-byte frame (shorter than the {FedPacket.CrcWidth}-byte packet CRC)";
                    CloseQuiet(s);
                    return null;
                }
                if (!_isHost) _site.OnReceive(from, body);
                else if (!IsPeerClosed(from)) _site.OnReceiveOwned(from, body);
            }
        }
        catch (EndOfStreamException) { _clientReadFailure = "server closed connection (EOF)"; }
        catch (ReadDeadlineException ex) { _clientReadFailure = "read I/O error"; return ex.Cause; }
        catch (IOException) { _clientReadFailure = "read I/O error"; }
        catch (SocketException) { _clientReadFailure = "socket error"; }
        catch (ObjectDisposedException) { _clientReadFailure = "connection disposed"; }
        catch (ArgumentException) { _clientReadFailure = "invalid frame"; }
        return null;
    }

    // ---- framing primitives ---------------------------------------------

    /// <summary>Assemble one complete wire frame (type byte + 4-byte length +
    /// body) into a single buffer. The frame is handed wholesale to a peer's
    /// send queue so the writer thread can emit it atomically — a frame is
    /// never split across queue items or interleaved with another peer's.</summary>
    private static byte[] BuildFrame(FrameType type, ReadOnlySpan<byte> body)
    {
        var frame = new byte[HeaderWidth + body.Length];
        frame[0] = (byte)type;
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(1), (uint)body.Length);
        body.CopyTo(frame.AsSpan(HeaderWidth));
        return frame;
    }

    /// <summary>P654 (H-02) + P671 — assemble one complete data frame. The body
    /// buffer is grown as bytes actually arrive (starting small, doubling up to
    /// the declared length capped at <paramref name="maxBodyLen"/>), instead of
    /// the old code's `new byte[lenRaw]` up front — so a hostile peer that claims
    /// a large body but never sends it never forces the allocation. The read is
    /// bounded by TWO separate deadlines:
    ///   * <paramref name="idleDeadlineMs"/> (may be 0 = none) bounds waiting for
    ///     the frame's FIRST byte — the SILENT/idle link case. It is anchored at
    ///     entry, before the header is read.
    ///   * <paramref name="frameTimeoutMs"/> (may be 0 = none) bounds the rest of
    ///     the frame once it has STARTED (first header byte seen) — the
    ///     header-then-stall slowloris case, preserving P654 (H-02). It is
    ///     anchored AFTER the first byte arrives, so it bounds a STALLED
    ///     in-progress frame, never an idle-but-healthy data session.
    /// <para>P1023 (R1 finding F6) — <paramref name="absoluteFrameDeadlineMs"/>
    /// (may be 0 = none) replaces the anchored frame deadline with a FIXED
    /// instant: the whole frame (header + body) must complete by then, whatever
    /// pace its bytes arrive at. The greeting uses this so one absolute
    /// deadline (accept + GreetTimeout) covers the whole handshake instead of
    /// being restarted by every body byte the peer dribbles in.</para></summary>
    private static (byte Type, byte[] Body) ReadFrame(NetworkStream s, uint maxBodyLen = MaximumFrame,
                                                      long idleDeadlineMs = 0, long frameTimeoutMs = 0,
                                                      long absoluteFrameDeadlineMs = 0)
    {
        Span<byte> hdr = stackalloc byte[HeaderWidth];
        // P671 — the IDLE deadline bounds only the frame's first byte: a link
        // that sends nothing at all is link-dead. Once a byte has arrived the
        // frame is in progress and the (separate) FRAME deadline takes over.
        int first = ReadSome(s, hdr.Slice(0, 1), idleDeadlineMs, "idle");
        if (first <= 0) throw new EndOfStreamException("peer closed before frame");
        // P671 — anchor the frame deadline NOW that the frame has started. A
        // header that stalls, or a body that dribbles, must complete within
        // frameTimeoutMs of the header's first byte. P1023 — unless the caller
        // supplied an ABSOLUTE frame deadline, which is used as-is.
        long frameDeadline = absoluteFrameDeadlineMs != 0
            ? absoluteFrameDeadlineMs
            : frameTimeoutMs > 0 ? Environment.TickCount64 + frameTimeoutMs : 0;
        ReadExactly(s, hdr.Slice(1), frameDeadline);
        byte type = hdr[0];
        uint lenRaw = BinaryPrimitives.ReadUInt32LittleEndian(hdr.Slice(1));
        if (lenRaw > maxBodyLen)
            throw new IOException($"frame length {lenRaw} exceeds safety cap {maxBodyLen}");
        if (lenRaw == 0) return (type, Array.Empty<byte>());
        // Grow the body buffer as bytes arrive: start at 4 KiB and double up to
        // the (capped) declared length, so the allocation tracks real arrival.
        var body = new byte[(int)Math.Min(lenRaw, 4096)];
        int filled = 0;
        while (filled < (int)lenRaw)
        {
            if (filled == body.Length)
            {
                int grow = (int)Math.Min(lenRaw, (long)body.Length * 2);
                Array.Resize(ref body, grow);
            }
            int n = ReadSome(s, body.AsSpan(filled, body.Length - filled), frameDeadline);
            if (n <= 0) throw new EndOfStreamException("peer closed mid-frame");
            filled += n;
        }
        return (type, body);
    }

    /// <summary>P646 — how long a reader parks in <c>Socket.Poll</c> waiting for
    /// readability on a NON-BLOCKING pool socket before re-checking (250 ms).
    /// Long enough that an idle peer does not spin, short enough that shutdown/
    /// closure is noticed promptly. Idle-wakes ≈ 4/s per peer, not ~1000/s of
    /// thrown exceptions (P645's old would-block retry).</summary>
    private const int ReadPollTimeoutMicros = 250_000;
    private static long _wouldBlockCatches;
    private static long _wouldBlockWaits;
    /// <summary>P646 — cumulative would-block IOException catches in the read
    /// path. Should stay ≈ 0 for idle non-blocking pool peers now that the
    /// reader parks in <see cref="System.Net.Sockets.Socket.Poll"/> instead of
    /// faulting ~1 ms apart.</summary>
    public static long WouldBlockCatches => Interlocked.Read(ref _wouldBlockCatches);
    /// <summary>P646 — cumulative times the reader waited in Poll with no data
    /// ready (an idle-wake); shows the efficient-block path is engaged.</summary>
    public static long WouldBlockWaits => Interlocked.Read(ref _wouldBlockWaits);

    private static void ReadExactly(Stream s, Span<byte> dst, long deadlineMs = 0)
    {
        int off = 0;
        while (off < dst.Length)
        {
            int n = ReadSome(s, dst.Slice(off, dst.Length - off), deadlineMs);
            if (n <= 0) throw new EndOfStreamException("peer closed mid-frame");
            off += n;
        }
    }

    /// <summary>P654 (H-02) + P671 — one read of up to <paramref name="dst"/>
    /// bytes with P646's efficient-blocking (Poll-based) handling for
    /// non-blocking pool sockets, plus the data-session read bound. Returns the
    /// bytes read; throws on EOF / socket error. When <paramref name="deadlineMs"/>
    /// is non-zero and elapses, throws an <see cref="IOException"/> so the
    /// stalled/idle connection is dropped. The bound is honored on BOTH socket
    /// kinds:
    ///   * NON-BLOCKING (pool) — P646 parks in <c>Socket.Poll</c> (250 ms) and
    ///     re-checks the deadline each wake, so no CPU is burned and no
    ///     would-block exception is thrown per idle peer per ms;
    ///   * BLOCKING (thread-per-peer) — a plain blocking <c>Read</c> parks the
    ///     thread forever and cannot be interrupted by a wall-clock check, so the
    ///     socket is given a receive timeout equal to the remaining budget and a
    ///     timed-out read is translated into the bound-exceeded error. Only set
    ///     when a deadline is active: the client half (deadline 0) keeps the
    ///     infinite read it relies on to detect EOF. (P1023 — the greet handshake
    ///     now carries an absolute deadline too, so its read is bounded by the
    ///     same remaining-budget rule instead of only the socket's per-read
    ///     ReceiveTimeout.)
    ///     Sends stay non-blocking (P645's partial-write safety is untouched).</summary>
    private static int ReadSome(Stream s, Span<byte> dst, long deadlineMs, string metricCause = "fragment")
    {
        while (true)
        {
            if (deadlineMs != 0 && Environment.TickCount64 > deadlineMs)
                throw new ReadDeadlineException("peer data-session read bound exceeded (idle or in-progress frame deadline)", metricCause);
            // P646 — block efficiently on a NON-BLOCKING pool socket instead of
            // throwing+catching a would-block IOException every ~1 ms (P645's
            // Thread.Sleep(1) retry burned CPU and allocated an exception object
            // per idle peer per ms — up to ~390k exceptions/s at 390 idle peers).
            // Poll SelectRead (plus a zero-timeout SelectError probe on a
            // not-ready socket) with a sane timeout before Read, so an idle
            // non-blocking peer parks in Poll and no exception is thrown when no
            // data is pending. RESTRICTED to non-blocking sockets: a BLOCKING
            // socket (the greet handshake, which carries a ReceiveTimeout, and
            // thread-per-peer data reads) must keep using the plain blocking
            // Read, because Socket.Poll bypasses the socket's ReceiveTimeout and
            // would defeat the greeting timeout (a silent connection would never
            // be dropped).
            if (s is NetworkStream ns && ns.Socket is { Blocking: false } sock
                && !sock.Poll(ReadPollTimeoutMicros, SelectMode.SelectRead))
            {
                Interlocked.Increment(ref _wouldBlockWaits);
                if (sock.Poll(0, SelectMode.SelectError))
                    throw new IOException("socket error");
                continue;
            }
            // P671 — a BLOCKING (thread-per-peer) data socket honors the bound by
            // bounding the blocking Read itself. Only applied when a deadline is
            // active; greeting (deadline 0) keeps its P312 socket ReceiveTimeout
            // and the client half (deadline 0) keeps its infinite read.
            if (s is NetworkStream bn && bn.Socket is { Blocking: true } && deadlineMs != 0)
            {
                long remain = deadlineMs - Environment.TickCount64;
                bn.ReadTimeout = remain > 0 ? (int)remain : 1;
            }
            int n;
            try
            {
                n = s.Read(dst);
            }
            catch (Exception ex) when (IsWouldBlock(ex))
            {
                // P645 — a POOL-mode peer's socket is non-blocking (so the
                // shared worker's sends never block), which makes reads throw
                // would-block when no data is pending instead of blocking.
                // Retry rather than treating "no data right now" as a fatal
                // error. Harmless for blocking sockets (would-block never fires).
                Interlocked.Increment(ref _wouldBlockCatches);
                Thread.Sleep(1);
                continue;
            }
            catch (IOException ioex) when (IsSocketTimeout(ioex) && deadlineMs != 0)
            {
                // P671 — a BLOCKING socket's receive timeout fired. Re-check the
                // wall clock: if the bound truly passed, the top of the loop
                // throws the real bound-exceeded error; otherwise (spurious early
                // timeout) retry with a fresh remaining budget.
                if (Environment.TickCount64 > deadlineMs)
                    throw new ReadDeadlineException("peer data-session read bound exceeded (idle or in-progress frame deadline)", metricCause);
                continue;
            }
            return n;
        }
    }

    /// <summary>P645 — does <paramref name="ex"/> (or its inner exception)
    /// indicate a socket "would block" (a non-blocking socket with nothing to
    /// send/receive right now)? .NET surfaces this as an <c>IOException</c>
    /// wrapping a <see cref="SocketException"/> whose
    /// <see cref="SocketException.SocketErrorCode"/> is WouldBlock (EAGAIN/
    /// EWOULDBLOCK) — distinct from a hard error or a timeout.</summary>
    private static bool IsWouldBlock(Exception ex)
    {
        for (Exception? e = ex; e is not null; e = e.InnerException)
            if (e is SocketException se
                && (se.SocketErrorCode == SocketError.WouldBlock || se.SocketErrorCode == SocketError.TryAgain))
                return true;
        return false;
    }

    private static void CloseQuiet(Stream s) { try { s.Close(); } catch { } }

    private void Spawn(Action a, string name)
    {
        var t = new Thread(() =>
        {
            try
            {
                a();
            }
            finally
            {
                // M9 — prune this thread from _threads when it terminates (its
                // connection/loop ended), so a long-uptime server with
                // connection churn never accumulates an unbounded list of dead
                // Thread objects. Thread.CurrentThread is this spawned thread
                // object; _threads.Add(t) in the outer frame strictly precedes
                // t.Start(), so the add always happens before this remove.
                lock (_gate) _threads.Remove(Thread.CurrentThread);
            }
        })
        { IsBackground = true, Name = name };
        lock (_gate)
        {
            _threads.Add(t);
            t.Start();
        }
    }

    /// <summary>M9 test seam (InternalsVisibleTo): number of thread references
    /// still tracked in <c>_threads</c>. With the <see cref="Spawn"/>
    /// self-prune this stays bounded by the live thread set (just the accept
    /// loop on a host) rather than growing with every connection.</summary>
    internal int TrackedThreadCount() { lock (_gate) return _threads.Count; }

    /// <summary>P605 test seam (InternalsVisibleTo): the number of send-pool
    /// worker threads this host owns (0 in thread-per-peer mode). Lets a test
    /// assert the pool stays at about the configured worker count regardless
    /// of how many peers connect.</summary>
    internal int PoolWorkerThreadCount() => _pool?.WorkerCount ?? 0;

    /// <summary>P1135 test seam (InternalsVisibleTo): arm a hook that fires on a
    /// send-pool worker's own thread at the top of its unlocked scan — the exact
    /// window in which a bare <c>PulseAll</c> used to be lost. The hook receives
    /// that worker's <c>Wake</c>. Pool mode only; null disarms.</summary>
    internal void TestSetPoolScanHook(Action<Action>? hook)
    {
        if (_pool is not { } pool) throw new InvalidOperationException("send-pool mode is required");
        foreach (var worker in pool._workers) worker.TestScanEntered = hook;
    }

    /// <summary>P605 test seam: true when this transport runs its sends through
    /// the fixed worker pool rather than per-peer writer threads.</summary>
    internal bool IsPoolMode => _mode == TransportMode.Pool;

    /// <summary>
    /// The per-peer outbound path: a bounded FIFO send queue drained by a
    /// dedicated background writer thread. The caller (<see cref="Send"/> on the
    /// sim thread) only enqueues a fully-framed byte[] and returns immediately.
    ///
    /// **Bounds &amp; overflow policy**
    /// - <see cref="CapacityBytes"/> caps queued bytes. Under pressure the
    ///   oldest <em>non-guaranteed</em> frames are dropped first (best-effort
    ///   traffic may be shed to make room), so normal fills never lose a
    ///   guaranteed message.
    /// - Guaranteed frames are <em>never</em> silently dropped. When only
    ///   guaranteed traffic remains over capacity — i.e. the client genuinely
    ///   cannot keep up and we have nothing droppable left — the backlog is
    ///   allowed to stay over capacity for at most <see cref="OverflowTimeout"/>
    ///   (measured on the enqueue side), after which the peer is disconnected
    ///   outright via <paramref name="onDead"/>. This prevents an unbounded
    ///   queue (a freeze traded for a memory leak): a truly stalled peer is
    ///   dropped, and a healthy one never sustains overflow.
    /// - Second layer: the socket's <c>SendTimeout</c> (set by the owner) makes
    ///   even the writer thread's blocking Write give up on a black-holed path.
    ///
    /// Per-peer FIFO order is preserved because a single writer thread drains
    /// the queue serially.
    /// </summary>
    private sealed class PeerSender
    {
        /// <summary>P605 — outcome of one worker attempt to drain this peer's
        /// head frame. Drives the pool's pump decision.</summary>
        public enum DrainResult { Idle, Wrote, Blocked, Dead }

        private readonly NetworkStream _stream;
        private readonly TcpClient _tcpClient;
        public bool IsLoopback { get; }
        private readonly Action<DisconnectReason> _onDead;
        private readonly CancellationTokenSource _cts = new();
        // P634 — TWO per-peer send lanes instead of one shared FIFO. Join and
        // world-sync data (MISSIONDEF, EXPORTs, CLUSTERINFO/graph, SET_CLUSTER,
        // chat, kills — all sent coalesceKey==0 via SendPeer) must never wait
        // behind the per-tick latest-wins position stream: at ~390 connections
        // a joiner's guaranteed world data starved behind the continuously-
        // produced stream frames in the single FIFO (P633 measured ~224/390
        // bots never receiving their cluster GRAPH/warp exports). So:
        //   _orderedQueue — coalesceKey==0 ordered/guaranteed traffic. Never
        //                   coalesced, never dropped, ALWAYS drained first.
        //   _streamQueue  — coalesceKey!=0 latest-wins stream frames (ship
        //                   states, own-ship, stations/asteroids/probes/...).
        //                   Coalesced per key, shed oldest non-guaranteed under
        //                   capacity, drained only when _orderedQueue is empty.
        // This is the transport realisation of "separate lanes" (xorgy's port:
        // reliable bursts must not be delayed behind state; P631's architecture
        // study builds on it), and of native's ordered-vs-streaming send split
        // (Messages.cpp:548-563 guaranteed: DPNSEND_GUARANTEED|COALESCE never
        // times out; best-effort: DPNSEND_NONSEQUENTIAL drops at 500 ms).
        private readonly LinkedList<QueuedFrame> _orderedQueue = new();
        private readonly LinkedList<QueuedFrame> _streamQueue = new();
        // P813d — EXPERIMENTAL reliable park lane (transport.ReliableOneShot).
        // Holds ordered-guaranteed one-shot frames (coalesceKey==0, guaranteed)
        // ONLY when the flag is ON; otherwise empty and untouched. Drained
        // strictly before _orderedQueue and _streamQueue, FIFO preserved, never
        // shed (guaranteed) and never coalesced (all keys 0). Still counted in
        // _queuedBytes so the byte cap and hard-cap still bound it.
        private readonly LinkedList<QueuedFrame> _parkQueue = new();
        private readonly object _sync = new();
        private readonly Stack<LinkedListNode<QueuedFrame>> _freeNodes = new();
        // A peer's frames return on a different thread from their producer.
        // A private pool retains its recurring status bursts without competing
        // for the shared pool's small cross-thread bucket capacity.
        private readonly ArrayPool<byte> _framePool = ArrayPool<byte>.Create(
            maxArrayLength: 1 << 20, maxArraysPerBucket: 512);
        private LinkedListNode<QueuedFrame> RentNode(QueuedFrame frame)
        {
            if (!_freeNodes.TryPop(out var node)) return new(frame);
            node.Value = frame;
            return node;
        }
        private void RecycleNode(LinkedListNode<QueuedFrame> node)
        {
            node.Value = default;
            // Keep the reusable node cache bounded even after a reliable burst.
            if (_freeNodes.Count < 512) _freeNodes.Push(node);
        }
        private void ReturnFrame(QueuedFrame frame)
        {
            if (frame.Pooled) _framePool.Return(frame.Frame);
        }

        // P606 — latest-wins coalescing over the STREAM lane only:
        // coalesceKey -> the stream-queue node holding that key's newest
        // pending frame. Lets Enqueue supersede an older pending stream frame
        // in place (O(1)) instead of queueing every stale snapshot; removed
        // when the writer pops the node. Ordered frames never enter it.
        private readonly Dictionary<int, LinkedListNode<QueuedFrame>> _coalesceNodes = new();
        private long _queuedBytes;
        private DateTime? _overflowSinceUtc;
        // P645 — partial-write-safe sending: the head frame is promoted OUT of
        // the queue into _inflight (with _inflightOffset bytes already accepted
        // by the OS) and stays there until FULLY sent. A frame is never
        // destroyed before it is wholly on the wire, so a wedged socket can
        // never corrupt TCP framing by resuming mid-frame on a fresh enqueue —
        // a partially-sent frame is either completed (bytes keep flowing) or the
        // connection is closed (unknown progress on a timed-out write), never
        // abandoned-and-continued on the same socket.
        private byte[]? _inflight;
        private int _inflightOffset, _inflightLength;
        private bool _inflightPooled;
        private bool _inflightStream;
        internal EgressAccounting? Egress;
        internal SendCounters? Counters;
        // P866 — the native g.pServerCounters object (null on the client half).
        internal Transport.ServerCounters? ServerCounters;
        // P813d — reliable-tier telemetry sink (null fast path) and the
        // experimental park-lane switch, copied from the owning transport.
        internal ReliableTelemetry? Reliable;
        internal bool ReliableOneShotPark;
        internal bool BatchWrites;
        private Queue<QueuedFrame>? _writeBatch;
        private List<ArraySegment<byte>>? _batchSegments;
        private bool _batchSendActive;
        private long _batchBytes;
        private long _supersededFrames, _pollBlocked;
        private long _enqueuedBytes, _writtenBytes, _reportedEnqueued, _reportedWritten;
        // Classification is diagnostic only, independent of IsHuman (which
        // controls liveness policy). Greeting classification covers join traffic.
        internal bool EgressHarness;
        // P611 — the peer's liveness clock, in ticks: the last time the socket
        // accepted ANY bytes (a send completed partially or fully). Updated by
        // the writer/pool worker on every successful write. A peer whose socket
        // keeps accepting bytes is never "stuck", however full its queue — the
        // liveness rule disconnects ONLY when this clock goes stale (no bytes
        // accepted for NoWriteProgressTimeout) while the queue holds data. This
        // replaces P606's flawed "continuously non-empty queue" proxy, which
        // misclassified a healthy-but-overloaded peer (queue never momentarily
        // empty under sustained load) as dead and mass-disconnected it. Long +
        // Interlocked so the writer thread and the enqueue (sim) thread can
        // update/read it without tearing (DateTime is not volatile-able).
        private long _lastWriteProgressUtcTicks;
        private volatile bool _disconnected;
        /// <summary>P967 — exactly-once <c>OnPeerLeft</c> flag (0 = not yet
        /// raised, 1 = raised). Lives on the peer object so the exactly-once
        /// guard is released together with the peer, after every reaping path
        /// (read-loop finally, sender/overflow DropPeer) that holds this
        /// reference has finished.</summary>
        internal int Ended;
        private bool _closeAfterDrain;
        private Timer? _drainCloseTimer;
        private volatile DisconnectReason _reason;
        // P619c — true when this peer is a connected human client (set via
        // TcpTransport.SetPeerHuman by the server at logon). Grants the longer
        // HumanGraceTimeout and disables overflow-disconnect; see Enqueue.
        internal volatile bool IsHuman;
        // P605 — pool mode: the owning worker's Wake callback, pulsed when a
        // frame is enqueued so the pool never busy-waits. Null in
        // thread-per-peer mode, where the dedicated writer is woken by Pulse.
        private Action? _wake;
        // P605 — pool mode: the worker this peer is partitioned to (used to
        // unassign on leave). Null in thread-per-peer mode.
        internal SendWorkerPool.Worker? OwnerWorker;
        // P645 — true when this peer's socket is non-blocking (POOL mode; set in
        // AttachWorker). The pool worker then sends via Socket.Send (partial
        // bytes / would-block) so the shared worker never blocks and a slow
        // human is never cut by a write timeout. The dedicated writer / client
        // half keep a blocking socket and send via _stream.Write (close on
        // timeout with unknown progress).
        private bool _nonBlocking;
        // P645 test seam (InternalsVisibleTo): inject a deterministic fake send
        // sink — the "fake socket/stream" the suite uses to unit-test partial
        // writes, would-block, and timeout behaviour without OS socket timing.
        // When set, SendInflight consults it instead of the real socket/stream.
        internal Func<byte[], int, int, SendOutcome>? SendOverride = null; // set by tests via InternalsVisibleTo/reflection
        internal Func<IList<ArraySegment<byte>>, SendOutcome>? BatchSendOverride = null;

        public PeerSender(NetworkStream stream, TcpClient tcpClient, Action<DisconnectReason> onDead)
        {
            IsLoopback = tcpClient.Client.RemoteEndPoint is IPEndPoint ep && IPAddress.IsLoopback(ep.Address);
            _stream = stream;
            _tcpClient = tcpClient;
            _onDead = onDead;
            // Liveness baseline: a freshly-created peer has made no writes yet,
            // so its clock starts now. The first enqueue on an empty queue also
            // resets it (see Enqueue), so an idle-then-active peer is never
            // misjudged stale before its writer gets a chance to run.
            _lastWriteProgressUtcTicks = DateTime.UtcNow.Ticks;
        }

        public void Start()
        {
            var t = new Thread(WriterLoop) { IsBackground = true, Name = "peer-send" };
            t.Start();
        }

        /// <summary>Queue a fully-framed datagram. Never blocks; no socket I/O.
        /// When <paramref name="coalesceKey"/> is non-zero, supersedes (in
        /// place) any older pending frame for the same peer+key — latest-wins —
        /// instead of appending a stale duplicate (P606).</summary>
        public void Enqueue(byte[] frame, bool guaranteed, int coalesceKey)
            => EnqueueCore(frame, frame.Length, false, guaranteed, coalesceKey);

        internal void EnqueueData(ReadOnlySpan<byte> body, bool guaranteed, int coalesceKey)
        {
            if (_disconnected) return;
            int length = HeaderWidth + body.Length;
            var frame = _framePool.Rent(length);
            frame[0] = (byte)FrameType.Data;
            BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(1), (uint)body.Length);
            body.CopyTo(frame.AsSpan(HeaderWidth));
            EnqueueCore(frame, length, true, guaranteed, coalesceKey);
        }

        private void EnqueueCore(byte[] frame, int length, bool pooled, bool guaranteed, int coalesceKey)
        {
            bool fireDisconnect = false;
            lock (_sync)
            {
                if (_disconnected || _closeAfterDrain) { if (pooled) _framePool.Return(frame); return; }
                _enqueuedBytes += length;
                if (Counters is { } counters) Interlocked.Add(ref counters.Enqueued, length);
                Egress?.Record(frame.AsSpan(0, length), EgressHarness, coalesceKey != 0, EgressEvent.Offered);
                // P866 — native OnMessageSent (FedSrv.CPP:4613-4636): a guaranteed
                // message handed to FedMessaging bumps cPacketsOut/cBytesOut once
                // per recipient. Counted at enqueue (the DirectPlay hand-off
                // instant), before any later coalescing/shedding can replace the
                // frame — native counts a superseded COALESCE message too.
                ServerCounters?.RecordFrame(frame.AsSpan(0, length), guaranteed);
                // Was the peer's send path fully drained before this enqueue?
                // If so the peer is current (idle or caught up); its writer
                // gets a fresh liveness window rather than being judged stale
                // from an old baseline (an idle-then-active peer must never be
                // dropped for sitting quiet before its next frame arrived).
                // P645 — a peer with a partially-sent INFLIGHT frame is NOT
                // drained, so it is not treated as freshly-idle.
                bool wasEmpty = _orderedQueue.First is null
                                && _streamQueue.First is null
                                && _parkQueue.First is null
                                && _inflight is null && _batchBytes == 0;

                if (coalesceKey != 0)
                {
                    // P634 — STREAM lane (coalesceKey!=0): latest-wins, shed-able.
                    // A slower peer keeps at most the newest pending frame per key.
                    if (_coalesceNodes.TryGetValue(coalesceKey, out var existing))
                    {
                        // Latest-wins: an older pending stream frame for this
                        // same key is superseded in place, so the collapsed
                        // frame keeps its stream-lane position and the byte
                        // accounting stays exact.
                        _queuedBytes -= existing.Value.Length;
                        _supersededFrames++;
                        Egress?.Record(existing.Value.Frame.AsSpan(0, existing.Value.Length), EgressHarness, true, EgressEvent.Coalesced);
                        Reliable?.RecordCoalesced(ClassOf(coalesceKey, existing.Value.Guaranteed));
                        ReturnFrame(existing.Value);
                        existing.Value = new QueuedFrame(frame, guaranteed, coalesceKey, DateTime.UtcNow.Ticks, length, pooled);
                        _queuedBytes += length;
                    }
                    else
                    {
                        // Shed oldest best-effort STREAM frames while over
                        // capacity (guaranteed traffic is never dropped here).
                        // Streaming ship-state frames are sent non-guaranteed,
                        // so they are the natural shed candidates.
                        while (_queuedBytes + _batchBytes + length > CapacityBytes && DropOldestNonGuaranteed()) { }
                        var node = RentNode(new QueuedFrame(frame, guaranteed, coalesceKey, DateTime.UtcNow.Ticks, length, pooled));
                        _streamQueue.AddLast(node);
                        _coalesceNodes[coalesceKey] = node;
                        _queuedBytes += length;
                    }
                }
                else
                {
                    // P634 — ORDERED lane (coalesceKey==0): join/world/exports/
                    // graph/chat/kills. Never coalesced and never dropped (the
                    // shedder only ever scans the stream lane), and drained
                    // before any stream frame — so world data never starves
                    // behind the position stream. Also shed stream traffic if
                    // over capacity so an ordered burst can still land.
                    // P813d — when the reliableOneShot experiment is ON, an
                    // ordered GUARANTEED frame (a one-shot) goes to the park
                    // lane instead, drained ahead of even this ordered lane.
                    if (ReliableOneShotPark && guaranteed)
                    {
                        Reliable?.RecordOneShotParked(true);
                        _parkQueue.AddLast(RentNode(new QueuedFrame(frame, guaranteed, 0, DateTime.UtcNow.Ticks, length, pooled)));
                        _queuedBytes += length;
                    }
                    else
                    {
                        while (_queuedBytes + _batchBytes + length > CapacityBytes && DropOldestNonGuaranteed()) { }
                        _orderedQueue.AddLast(RentNode(new QueuedFrame(frame, guaranteed, coalesceKey, DateTime.UtcNow.Ticks, length, pooled)));
                        _queuedBytes += length;
                        if (guaranteed) Reliable?.RecordOneShotParked(false);
                    }
                }
                Egress?.ObserveTransportQueue("tcp", _queuedBytes + _batchBytes + (_inflight is null ? 0 : _inflightLength - _inflightOffset),
                    _orderedQueue.Count + _streamQueue.Count + _parkQueue.Count + (_batchSegments?.Count ?? 0) + (_inflight is null ? 0 : 1));
                Monitor.Pulse(_sync);

                // Overflow policy (P611): the peer is disconnected only when it
                // is genuinely STUCK — never merely because its streaming backlog
                // is large (coalescing keeps that small) and never because its
                // queue fails to momentarily drain under sustained load (that is
                // healthy backpressure, not death). Two signals, each gated on
                // its own timeout so a healthy (if slow) peer is never dropped
                // for a brief burst:
                //   (a) QueueOverCapacity — a guaranteed-only backlog sits over
                //       the byte cap for OverflowTimeout (nothing droppable or
                //       coalescable left to shed): the classic "cannot keep up",
                //       and the memory bound (P606);
                //   (b) NoWriteProgress — the socket has accepted NO bytes for
                //       NoWriteProgressTimeout while the queue holds data: the
                //       peer is dead/link-dead, however small its (coalesced)
                //       backlog is. This is the REAL anti-zombie signal,
                //       measured by actual write progress, not by queue
                //       emptiness. A peer that keeps accepting bytes is never
                //       "stuck", however full its queue — the 2026-10-11 mass
                //       disconnect misread that backpressure as death.
                var now = DateTime.UtcNow;
                if (wasEmpty)
                {
                    Interlocked.Exchange(ref _lastWriteProgressUtcTicks, now.Ticks);
                    _overflowSinceUtc = null;
                }
                else if (_orderedQueue.First is not null || _streamQueue.First is not null || _parkQueue.First is not null || _inflight is not null || _batchBytes != 0)
                {
                    _overflowSinceUtc = _queuedBytes + _batchBytes > CapacityBytes ? (_overflowSinceUtc ?? now) : null;
                    long lastProg = Interlocked.Read(ref _lastWriteProgressUtcTicks);
                    // P619c — a connected HUMAN client gets a longer no-progress
                    // grace, and its overflow-disconnect is DISABLED: coalescing
                    // (P606 latest-wins) + non-guaranteed shedding already keep a
                    // human renderer's queue bounded, so a laggy-but-alive player
                    // is never cut merely for backpressure — only a genuinely dead
                    // socket (no bytes accepted for the longer human grace) is.
                    // MCP bots and every unmasked peer keep the strict P611 limits.
                    var noProgressTimeout = IsHuman ? HumanGraceTimeout : NoWriteProgressTimeout;
                    bool noProgress = (now - new DateTime(lastProg)) >= noProgressTimeout;
                    bool overCap = !IsHuman && _overflowSinceUtc is { } os && now - os >= OverflowTimeout;
                    if (noProgress)
                    {
                        _disconnected = true;
                        _reason = DisconnectReason.NoWriteProgress;
                        fireDisconnect = true;
                    }
                    else if (overCap)
                    {
                        _disconnected = true;
                        _reason = DisconnectReason.QueueOverCapacity;
                        fireDisconnect = true;
                    }
                }
                // P645 — the ABSOLUTE queued-byte cap, applied to EVERY peer
                // (humans included), independent of the timed soft rules above.
                // The human exemption above covers only the timed
                // QueueOverCapacity rule; this hard memory ceiling has no
                // exemption, so a guaranteed-only flood (e.g. PING reply
                // amplification) that nothing can shed must never be allowed to
                // grow a peer's queue past a bounded size.
                if (_queuedBytes + _batchBytes > HardCapBytes)
                {
                    _disconnected = true;
                    _reason = DisconnectReason.QueueHardCap;
                    fireDisconnect = true;
                }
            }

            if (fireDisconnect)
            {
                _cts.Cancel();
                _onDead(_reason);
            }
            else
            {
                // P605 — wake the owning pool worker (pool mode) so it pumps
                // this peer without polling. No-op in thread-per-peer mode
                // (the dedicated writer was already woken by Pulse above).
                _wake?.Invoke();
            }
        }

        /// <summary>P605 — register this peer's queue with a pool worker: from
        /// now on the worker drains it (via <see cref="TryWriteHead"/>) and is
        /// woken on every enqueue. No dedicated writer thread is spawned. P645 —
        /// pool peers also flip their socket NON-BLOCKING so the shared worker's
        /// sends report partial progress and "would block" instead of ever
        /// blocking the worker (the non-blocking state only affects sends; the
        /// read loop tolerates WouldBlock — see <see cref="ReadExactly"/>).
        /// The socket must already have had GetStream() called (it has: the
        /// greeting ran before this), else constructing a NetworkStream over a
        /// non-blocking socket throws.</summary>
        public void AttachWorker(Action wake)
        {
            _wake = wake;
            _nonBlocking = true;
            try { _tcpClient.Client.Blocking = false; } catch { /* already gone */ }
            try { _tcpClient.SendTimeout = PoolSendTimeoutMs; } catch { }
        }

        /// <summary>P605 — detach from the pool worker (peer leaving). Further
        /// enqueues no longer wake anyone; the worker has already forgotten us.</summary>
        public void DetachWorker() => _wake = null;

        /// <summary>P605 — non-blocking drain of this peer's head frame, called
        /// by a pool worker. Returns <see cref=\"DrainResult.Blocked\"/> (and
        /// sends nothing) when the peer's socket is not currently writable, so a
        /// slow/stalled client is skipped and never blocks the worker — other
        /// peers on the same worker keep flowing. Per-peer FIFO order is
        /// preserved because this peer's queue has exactly one consumer (its
        /// assigned worker) and only ever drains the head frame.</summary>
        public DrainResult TryWriteHead()
        {
            lock (_sync)
            {
                if (_disconnected) return DrainResult.Dead;
                if (!PromoteHeadLocked()) return DrainResult.Idle;   // nothing queued/in-flight
                // Skip — not writable now (keeps in-flight). When a deterministic
                // SendOverride fake sink is installed (P645 test seam), the test
                // controls writability through the sink, so don't gate on the
                // real socket.
                if (SendOverride is null && !SocketReady())
                {
                    _pollBlocked++;
                    return DrainResult.Blocked;
                }
            }
            // Outside the lock: one non-blocking socket send of the in-flight
            // frame's remaining bytes. Reports partial progress / would-block,
            // so a slow peer never ties up the shared worker. Returns:
            //   Wrote   — some or all of the in-flight frame was accepted by the
            //              OS (fully sent => in-flight cleared for the next frame);
            //   Blocked — the OS send buffer is full; the in-flight frame is
            //              PRESERVED and retried on a later pass;
            //   Dead    — socket error / disposal / timed-out-with-unknown-
            //              progress: the connection is closed (see SendInflight).
            return SendInflight();
        }

        internal PeerSendWindow DrainSendWindow(ConnectionId id)
        {
            lock (_sync)
            {
                long written = Interlocked.Read(ref _writtenBytes);
                long queued = _queuedBytes + _batchBytes + (_inflight is not null ? _inflightLength - _inflightOffset : 0);
                var row = new PeerSendWindow(id, _enqueuedBytes - _reportedEnqueued,
                    written - _reportedWritten, queued, queued > 0
                        ? Math.Max(0, (DateTime.UtcNow.Ticks - Interlocked.Read(ref _lastWriteProgressUtcTicks)) / TimeSpan.TicksPerMillisecond) : 0)
                {
                    InflightBytes = _batchBytes + (_inflight is null ? 0 : _inflightLength - _inflightOffset),
                    SupersededFrames = _supersededFrames,
                    PollBlocked = _pollBlocked,
                };
                _reportedEnqueued = _enqueuedBytes;
                _reportedWritten = written;
                return row;
            }
        }

        /// <summary>P605 — can this peer's socket take a write right now without
        /// blocking? Polls with a zero timeout (select-for-write) so a stalled
        /// client — its OS send buffer full — is reported not-writable and the
        /// worker simply skips it this pass. Poll never blocks.</summary>
        private bool SocketReady()
        {
            try
            {
                var s = _tcpClient.Client;
                return s is { Connected: true } && s.Poll(0, SelectMode.SelectWrite);
            }
            catch (Exception)
            {
                return false;   // socket closed / disposed -> not writable
            }
        }

        /// <summary>Remove the oldest non-guaranteed STREAM frame to relieve
        /// pressure. Ordered-lane frames (coalesceKey 0) are never dropped
        /// (they carry join/world/exports that must land), so the shedder only
        /// ever scans the stream lane. Returns false when there is no
        /// non-guaranteed frame to drop.</summary>
        private bool DropOldestNonGuaranteed()
        {
            for (var node = _streamQueue.First; node is not null; node = node.Next)
            {
                if (!node.Value.Guaranteed)
                {
                    Egress?.Record(node.Value.Frame.AsSpan(0, node.Value.Length), EgressHarness, true, EgressEvent.Dropped);
                    Reliable?.RecordShed(ClassOf(node.Value.CoalesceKey, false));
                    _queuedBytes -= node.Value.Length;
                    if (node.Value.CoalesceKey != 0) _coalesceNodes.Remove(node.Value.CoalesceKey);
                    _streamQueue.Remove(node);
                    ReturnFrame(node.Value);
                    RecycleNode(node);
                    return true;
                }
            }
            return false;
        }

        /// <summary>P645 — promote the next frame to drain into the in-flight
        /// buffer (if none is already in flight): the ORDERED lane head first,
        /// then the STREAM lane head — so ordered/world data always precedes
        /// latest-wins position frames on the wire and can never be starved
        /// behind them. Caller must hold <c>_sync</c>. Releases the coalesce-map
        /// entry for a promoted stream frame and maintains the byte + overflow
        /// accounting. A promoted frame is removed from the queue and its bytes
        /// deducted from the accounting up front, but it is NOT discarded — it
        /// lives in <see cref="_inflight"/> until fully sent (see
        /// <see cref="SendInflight"/>). Returns true when there is now an
        /// in-flight frame (just promoted, or already there); false when both
        /// lanes are empty.</summary>
        private bool PromoteHeadLocked()
        {
            if (_inflight != null) return true;
            if (_writeBatch?.TryDequeue(out var batched) == true)
            {
                _batchBytes -= batched.Length;
                SetInflight(batched);
                return true;
            }
            LinkedListNode<QueuedFrame> node;
            // P813d — the reliable park lane drains FIRST (one-shots ahead of
            // everything); then the ordered lane; then the stream lane.
            if (_parkQueue.First is not null) node = _parkQueue.First!;
            else if (_orderedQueue.First is not null) node = _orderedQueue.First!;
            else if (_streamQueue.First is not null) node = _streamQueue.First!;
            else return false;
            node.List!.RemoveFirst();
            // P606 — a coalescable stream frame leaving the queue releases its
            // key so the NEXT enqueue for that key appends fresh instead of
            // pointing at this (now-consumed) node.
            if (node.Value.CoalesceKey != 0) _coalesceNodes.Remove(node.Value.CoalesceKey);
            SetInflight(node.Value);
            _queuedBytes -= _inflightLength;
            RecycleNode(node);
            if (_parkQueue.First is null && _orderedQueue.First is null && _streamQueue.First is null) _overflowSinceUtc = null;
            else if (_queuedBytes + _batchBytes <= CapacityBytes) _overflowSinceUtc = null;
            return true;
        }

        private void SetInflight(QueuedFrame frame)
        {
            _inflight = frame.Frame;
            _inflightLength = frame.Length;
            _inflightPooled = frame.Pooled;
            _inflightOffset = 0;
            _inflightStream = frame.CoalesceKey != 0;
        }

        // One writer owns the batch until Send has returned, including during
        // Close. Enqueue can only supersede nodes still in the pending lanes.
        private DrainResult SendBatch()
        {
            lock (_sync)
            {
                if (_disconnected) return DrainResult.Dead;
                _batchSendActive = true;
                _writeBatch ??= new(32);
                _batchSegments ??= new(32);
            }
            try
            {
                lock (_sync)
                {
                    _batchSegments.Clear();
                    int bytes = _inflightLength - _inflightOffset;
                    _batchSegments.Add(new(_inflight!, _inflightOffset, bytes));
                    foreach (var frame in _writeBatch)
                    {
                        _batchSegments.Add(new(frame.Frame, 0, frame.Length));
                        bytes += frame.Length;
                    }
                    // Gather complete frames only. An oversized head still uses
                    // partial writes; it never pulls extra frames with it.
                    while (_batchSegments.Count < 32 && bytes < 16 * 1024)
                    {
                        var node = _parkQueue.First ?? _orderedQueue.First ?? _streamQueue.First;
                        if (node is null || bytes + node.Value.Length > 16 * 1024) break;
                        var frame = node.Value;
                        node.List!.Remove(node);
                        if (frame.CoalesceKey != 0) _coalesceNodes.Remove(frame.CoalesceKey);
                        _queuedBytes -= frame.Length;
                        _batchBytes += frame.Length;
                        _writeBatch.Enqueue(frame);
                        _batchSegments.Add(new(frame.Frame, 0, frame.Length));
                        bytes += frame.Length;
                        RecycleNode(node);
                    }
                }
                SendOutcome outcome;
                if (BatchSendOverride is { } sink) outcome = sink(_batchSegments);
                else
                {
                    int written = _tcpClient.Client.Send(_batchSegments, SocketFlags.None, out var error);
                    outcome = error is SocketError.WouldBlock or SocketError.TryAgain ? SendOutcome.Blocked()
                        : error == SocketError.TimedOut ? SendOutcome.TimedOut()
                        : error == SocketError.Success ? SendOutcome.Sent(written) : SendOutcome.Faulted();
                }
                if (outcome.WouldBlock) return DrainResult.Blocked;
                if (outcome.Error || outcome.Timeout)
                {
                    FailAndClose(outcome.Timeout ? DisconnectReason.SendTimeout : DisconnectReason.SendError);
                    return DrainResult.Dead;
                }
                int sent = outcome.Bytes;
                if (sent <= 0) return DrainResult.Blocked;
                while (sent > 0)
                {
                    int n = Math.Min(sent, _inflightLength - _inflightOffset);
                    var result = AdvanceInflight(n);
                    if (result == DrainResult.Dead) return result;
                    sent -= n;
                    lock (_sync)
                        if (_inflight is null && _writeBatch.Count > 0) PromoteHeadLocked();
                }
                return DrainResult.Wrote;
            }
            finally
            {
                lock (_sync)
                {
                    _batchSendActive = false;
                    _batchSegments.Clear();
                    if (_disconnected) ReleaseBatchLocked();
                }
            }
        }

        private void ReleaseBatchLocked()
        {
            if (_inflightPooled) _framePool.Return(_inflight!);
            _inflight = null;
            _inflightPooled = false;
            if (_writeBatch is not null)
                while (_writeBatch.TryDequeue(out var frame)) ReturnFrame(frame);
            _batchBytes = 0;
        }

        /// <summary>P645 — one send attempt of the in-flight frame's remaining
        /// bytes, advancing <see cref="_inflightOffset"/> by however many the
        /// socket/stream accepted. The in-flight frame is PRESERVED until fully
        /// sent, so a partial write is never abandoned (abandoning one would
        /// corrupt TCP framing when the next frame's bytes complete its declared
        /// body). Returns:
        ///  <c>Blocked</c> — the transport can't take more right now: nothing
        ///      sent, the in-flight frame is kept and retried on a later pass;
        ///  <c>Wrote</c> — some or all bytes went out (in-flight cleared when
        ///      the whole frame is now on the wire);
        ///  <c>Dead</c> — a hard error, or a write that TIMED OUT with unknowable
        ///      progress: in that case the connection is CLOSED (reason
        ///      <see cref="DisconnectReason.SendTimeout"/>) rather than continued
        ///      on a possibly-corrupt stream.
        /// Transmit selection (P645): the POOL worker sends via a NON-BLOCKING
        /// <c>Socket.Send</c> (reports partial bytes / would-block), so a shared
        /// worker is never blocked by a wedged peer and a slow-but-alive HUMAN is
        /// never cut by a write timeout — would-block just waits and the no-
        /// progress grace remains the authority. The DEDICATED writer uses its
        /// blocking <c>_stream.Write</c> (all-or-nothing per call, bounded by the
        /// socket's SendTimeout): on timeout the connection is CLOSED (P645) —
        /// a slow-but-alive human's blocking write simply completes (bytes flow),
        /// so P619c's intent is preserved, and only a genuinely stalled write
        /// (unknown progress) closes the socket. <see cref="SendOverride"/> is a
        /// P645 test seam that injects a deterministic fake send sink (the
        /// "fake socket/stream" the suite uses to unit-test partial writes).
        /// Caller must NOT hold <c>_sync</c>.</summary>
        private DrainResult SendInflight()
        {
            var diagnostics = OwnerWorker?.Diagnostics;
            if (SendOverride is { } ov)
            {
                SendOutcome o;
                diagnostics?.BeginWrite();
                try { o = ov(_inflight!, _inflightOffset, _inflightLength - _inflightOffset); }
                finally { diagnostics?.EndWrite(); }
                if (o.Timeout) { FailAndClose(DisconnectReason.SendTimeout); return DrainResult.Dead; }
                if (o.Error) { FailAndClose(DisconnectReason.SendError); return DrainResult.Dead; }
                if (o.WouldBlock) return DrainResult.Blocked;
                return AdvanceInflight(o.Bytes);
            }
            if (_nonBlocking || BatchSendOverride is not null)
            {
                var sock = _tcpClient.Client;
                int n;
                try
                {
                    diagnostics?.BeginWrite();
                    try
                    {
                        if (BatchWrites) return SendBatch();
                        n = sock.Send(_inflight!, _inflightOffset, _inflightLength - _inflightOffset, SocketFlags.None);
                    }
                    finally { diagnostics?.EndWrite(); }
                }
                catch (SocketException se)
                {
                    if (se.SocketErrorCode == SocketError.WouldBlock || se.SocketErrorCode == SocketError.TryAgain)
                        return DrainResult.Blocked;   // OS buffer full — keep in-flight, retry later
                    bool timeout = se.SocketErrorCode == SocketError.TimedOut;
                    FailAndClose(timeout ? DisconnectReason.SendTimeout : DisconnectReason.SendError);
                    return DrainResult.Dead;
                }
                catch (Exception)
                {
                    FailAndClose(DisconnectReason.SendError);
                    return DrainResult.Dead;
                }
                return AdvanceInflight(n);
            }
            // Dedicated (blocking) writer: _stream.Write transmits the whole
            // remaining frame or throws. Routed through _stream so the existing
            // controlled-stream test seam can drive the write behaviour.
            try
            {
                diagnostics?.BeginWrite();
                try { _stream.Write(_inflight!, _inflightOffset, _inflightLength - _inflightOffset); }
                finally { diagnostics?.EndWrite(); }
                return AdvanceInflight(_inflightLength - _inflightOffset);
            }
            catch (Exception ex) when (IsSocketTimeout(ex))
            {
                FailAndClose(DisconnectReason.SendTimeout);
                return DrainResult.Dead;
            }
            catch (Exception)
            {
                FailAndClose(DisconnectReason.SendError);
                return DrainResult.Dead;
            }
        }

        /// <summary>P645 — fold <paramref name="n"/> accepted bytes into the
        /// in-flight offset, refreshing the liveness clock. Clears the in-flight
        /// frame once the whole frame is on the wire. <c>n &lt;= 0</c> means
        /// nothing was accepted (would-block surfaced as a 0-length result) —
        /// keep the frame, treat as <c>Blocked</c>, never a dead peer.</summary>
        private DrainResult AdvanceInflight(int n)
        {
            if (n <= 0)
            {
                // Nothing accepted this call (some stacks surface would-block as
                // a 0-length result). Keep the in-flight frame; not a dead peer.
                return DrainResult.Blocked;
            }
            lock (_sync)
            {
                // Real write progress: the OS accepted these bytes — refresh the
                // no-progress liveness clock so a slow-but-flowing peer is never cut.
                Interlocked.Exchange(ref _lastWriteProgressUtcTicks, DateTime.UtcNow.Ticks);
                Interlocked.Add(ref _writtenBytes, n);
                if (Counters is { } counters)
                {
                    Interlocked.Add(ref counters.Written, n);
                    if (!IsLoopback) Interlocked.Add(ref counters.ToOthers, n);   // HO1
                }
                Egress?.Record(_inflight!.AsSpan(0, _inflightLength), EgressHarness, _inflightStream, EgressEvent.Sent, _inflightOffset, n);
                _inflightOffset += n;
                if (_inflightOffset >= _inflightLength)
                {
                    if (_inflightPooled) _framePool.Return(_inflight!);
                    _inflight = null;
                    _inflightPooled = false;
                    _inflightOffset = 0;
                }
                else return DrainResult.Wrote; // partial progress — resume next turn
                if (!_closeAfterDrain || _orderedQueue.Count != 0 || _streamQueue.Count != 0 || _parkQueue.Count != 0 || _writeBatch is { Count: > 0 })
                    return DrainResult.Wrote;
            }
            // Owner callbacks acquire the transport gate; keep them outside _sync.
            FailAndClose(DisconnectReason.Shutdown);
            return DrainResult.Dead;
        }

        /// <summary>P645 — stamp the disconnect reason and tear the peer down
        /// via the owner callback (which closes the stream, unblocking the read
        /// loop so <c>OnPeerLeft</c> fires with this reason). Exactly-once
        /// guarded by <c>_disconnected</c>.</summary>
        private void FailAndClose(DisconnectReason reason)
        {
            if (_disconnected) return;
            _disconnected = true;
            _reason = reason;
            _cts.Cancel();
            _onDead(reason);
        }

        // P634 — instrumentation + test seams (InternalsVisibleTo). Lets the
        // server sample per-peer send-backlog (scope item 1: "per-peer queue
        // depth and the age of the oldest guaranteed frame") and lets the
        // transport suite assert the ordered-before-stream drain priority
        // without racing the live writer.
        internal (int OrderedPending, int StreamPending, long QueuedBytes) SnapshotQueue()
        {
            lock (_sync) return (_orderedQueue.Count, _streamQueue.Count, _queuedBytes);
        }

        /// <summary>True when the NEXT drained frame is ordered (higher-priority
        /// world/join) traffic rather than a stream frame — i.e. the priority
        /// lane is non-empty, so the drain will take it first.</summary>
        internal bool NextDrainedIsOrdered()
        {
            lock (_sync) return _orderedQueue.First is not null;
        }

        /// <summary>Age of the oldest pending guaranteed frame (ordered lane,
        /// plus guaranteed stream frames), in milliseconds — the join/world
        /// data head-of-line delay this task measures. 0 when none pending.</summary>
        internal long OldestGuaranteedAgeMs()
        {
            long now = DateTime.UtcNow.Ticks;
            long oldest = long.MaxValue;
            lock (_sync)
            {
                foreach (var n in _parkQueue) if (n.EnqueuedUtcTicks < oldest) oldest = n.EnqueuedUtcTicks;
                foreach (var n in _orderedQueue) if (n.EnqueuedUtcTicks < oldest) oldest = n.EnqueuedUtcTicks;
                foreach (var n in _streamQueue) if (n.Guaranteed && n.EnqueuedUtcTicks < oldest) oldest = n.EnqueuedUtcTicks;
            }
            return oldest == long.MaxValue ? 0 : (now - oldest) / TimeSpan.TicksPerMillisecond;
        }

        /// <summary>P813d — classify an enqueued frame for telemetry. Guaranteed +
        /// ordered is the one-shot (reliable) class; guaranteed + stream is the
        /// own-ship (P608) class; the rest are best-effort.</summary>
        private static ReliableClass ClassOf(int coalesceKey, bool guaranteed)
        {
            if (coalesceKey == 0) return guaranteed ? ReliableClass.OneShot : ReliableClass.BestEffortOrdered;
            return guaranteed ? ReliableClass.ReliableStream : ReliableClass.BestEffortStream;
        }

        /// <summary>P813d test seam: number of one-shot frames pending in the
        /// park lane (0 when the experimental flag is OFF).</summary>
        internal int ParkPending()
        {
            lock (_sync) return _parkQueue.Count;
        }

        /// <summary>P813d test seam: true when the NEXT drained frame comes from
        /// the reliable park lane (i.e. it is non-empty and higher-priority).</summary>
        internal bool NextDrainedIsPark()
        {
            lock (_sync) return _parkQueue.First is not null;
        }

        private void WriterLoop()
        {
            while (true)
            {
                lock (_sync)
                {
                    while (!PromoteHeadLocked()
                           && !_disconnected && !_cts.IsCancellationRequested)
                        Monitor.Wait(_sync);
                    if (_disconnected || _cts.IsCancellationRequested) return;
                }
                // One send of the in-flight frame's remaining bytes. On this
                // dedicated writer's BLOCKING socket, _stream.Write transmits the
                // whole remaining frame (or blocks up to SendTimeout then
                // throws); the P645 in-flight/offset design guarantees a partial
                // send is RESUMED on the next iteration, never abandoned — and a
                // timed-out write whose progress is unknowable CLOSES the
                // connection (reason SendTimeout) rather than continuing on a
                // possibly-corrupt stream. P619c's intent is preserved: a
                // laggy-but-alive human's blocking write simply completes (bytes
                // flow), so it is never cut — only a write that genuinely stalls
                // for the full SendTimeout closes the socket, which is the only
                // safe thing to do once framing may be corrupt.
                var r = SendInflight();
                if (r == DrainResult.Dead) return;
                if (r == DrainResult.Blocked)
                {
                    // Socket full on a blocking writer is unusual (Send blocks
                    // rather than returning would-block); brief backoff, keep
                    // the in-flight frame for the next iteration.
                    Thread.Sleep(1);
                }
                // Wrote: loop to finish the in-flight frame or promote the next.
            }
        }

        public void CloseAfterFlush()
        {
            bool drained;
            lock (_sync)
            {
                if (_disconnected || _closeAfterDrain) return;
                _closeAfterDrain = true;
                drained = _inflight is null && _batchBytes == 0 && _orderedQueue.Count == 0 && _streamQueue.Count == 0 && _parkQueue.Count == 0;
                if (!drained)
                    _drainCloseTimer = new Timer(_ => FailAndClose(DisconnectReason.Shutdown),
                        null, TimeSpan.FromMilliseconds(SendTimeoutMs), Timeout.InfiniteTimeSpan);
            }
            if (drained) FailAndClose(DisconnectReason.Shutdown);
        }

        /// <summary>Cancel the writer and close the underlying stream + socket
        /// (which wakes a blocked Write/Read on the peer). Idempotent.</summary>
        public void Close()
        {
            _cts.Cancel();
            _drainCloseTimer?.Dispose();
            lock (_sync)
            {
                _disconnected = true;
                foreach (var frame in _orderedQueue) ReturnFrame(frame);
                foreach (var frame in _streamQueue) ReturnFrame(frame);
                foreach (var frame in _parkQueue) ReturnFrame(frame);
                _orderedQueue.Clear(); _streamQueue.Clear(); _parkQueue.Clear(); _coalesceNodes.Clear();
                _queuedBytes = 0;
                if (BatchWrites && !_batchSendActive) ReleaseBatchLocked();
                // The sole writer may still be inside Send. It owns the in-flight
                // lease until completion; Close never returns its buffer early.
                Monitor.PulseAll(_sync);
            }
            CloseQuiet(_stream);
            try { _tcpClient.Dispose(); } catch { }
        }

        /// <summary>One element of the peer's send queue: a fully-framed byte[]
        /// plus its delivery contract. <see cref="CoalesceKey"/> is 0 for
        /// ordinary ordered traffic; non-zero marks a latest-wins stream frame
        /// (only the newest pending entry per key is ever retained, P606).</summary>
        private readonly struct QueuedFrame
        {
            public readonly byte[] Frame;
            public readonly int Length;
            public readonly bool Pooled;
            public readonly bool Guaranteed;
            public readonly int CoalesceKey;
            // P634 — enqueue timestamp (Utc ticks) so the transport can report
            // the age of the oldest pending guaranteed frame (join/world
            // head-of-line delay) for the live measurements.
            public readonly long EnqueuedUtcTicks;
            public QueuedFrame(byte[] frame, bool guaranteed, int coalesceKey, long enqueuedUtcTicks, int length = -1, bool pooled = false)
            {
                Frame = frame;
                Length = length < 0 ? frame.Length : length;
                Pooled = pooled;
                Guaranteed = guaranteed;
                CoalesceKey = coalesceKey;
                EnqueuedUtcTicks = enqueuedUtcTicks;
            }
        }
    }

    /// <summary>P645 — the result of one send-sink (<c>PeerSender.SendOverride</c>)
    /// attempt: how many bytes were accepted (<see cref="Bytes"/>), or a
    /// would-block / timeout / hard-error condition. Mirrors what a real
    /// non-blocking <c>Socket.Send</c> can report, so the suite can unit-test
    /// the drain's partial-write / timeout logic with a deterministic fake.
    /// Top-level (not nested in the private PeerSender) so the test assembly
    /// can name it and build <c>SendOverride</c> funcs.</summary>
    public readonly struct SendOutcome
    {
        public readonly bool WouldBlock;
        public readonly bool Timeout;
        public readonly bool Error;
        public readonly int Bytes;
        public SendOutcome(bool wouldBlock, bool timeout, bool error, int bytes)
        {
            WouldBlock = wouldBlock;
            Timeout = timeout;
            Error = error;
            Bytes = bytes;
        }
        public static SendOutcome Sent(int bytes) => new(false, false, false, bytes);
        public static SendOutcome Blocked() => new(true, false, false, 0);
        public static SendOutcome TimedOut() => new(false, true, false, 0);
        public static SendOutcome Faulted() => new(false, false, true, 0);
    }

    /// <summary>
    /// P605 — the fixed pool of send workers that replaces per-peer
    /// <c>peer-send</c> writer threads in pool mode. N workers each own a
    /// hash-partitioned subset of the peers (stable hash of the connection id),
    /// so every peer has exactly one consumer → per-peer send order is
    /// preserved. Each worker drains its peers round-robin (visits every
    /// assigned peer every pass, so a busy peer cannot starve its neighbours),
    /// skipping any peer whose socket is not writable — a slow/stalled client
    /// therefore never blocks the worker or the other peers on it. Enqueues
    /// wake the owning worker, so an idle pool sleeps instead of polling.
    /// </summary>
    private sealed class SendWorkerPool
    {
        internal readonly Worker[] _workers;

        public SendWorkerPool(int workerCount)
        {
            if (workerCount < 1) workerCount = 1;
            _workers = new Worker[workerCount];
            for (int i = 0; i < workerCount; i++)
            {
                _workers[i] = new Worker();
                _workers[i].Start();
            }
        }

        /// <summary>Number of pool worker threads (test seam).</summary>
        public int WorkerCount => _workers.Length;

        /// <summary>Stable partition: a peer is always drained by the SAME
        /// worker, so its queue never has two consumers (that would break
        /// per-peer order).</summary>
        private Worker WorkerFor(ConnectionId id)
            => _workers[unchecked((int)((uint)id.Value % (uint)_workers.Length))];

        public void Assign(ConnectionId id, PeerSender peer)
        {
            var w = WorkerFor(id);
            peer.AttachWorker(w.Wake);
            w.Assign(peer);
        }

        public void Unassign(PeerSender peer)
        {
            // The peer keeps its own reference to its owner; find it there.
            peer.OwnerWorker?.Unassign(peer);
            peer.DetachWorker();
        }

        public void Shutdown()
        {
            foreach (var w in _workers) w.Stop();
        }

        // internal so sibling-nested PeerSender can hold an OwnerWorker ref to
        // it (a private nested class would be invisible outside SendWorkerPool).
        internal sealed class Worker
        {
            // Published arrays are immutable, including while a worker finishes an older pass.
            private PeerSender[] _peers = [];
            private readonly object _sync = new();
            private Thread? _thread;
            private volatile bool _running = true;
            // P1135 — a Wake that lands while the worker is scanning (outside the
            // lock) sets this flag, so the sleep decision below re-scans instead of
            // sleeping through queued work. Guarded by _sync.
            private int _wakePending;
            // P1135 test seam — fired on the worker's own thread at the top of the
            // unlocked scan (the window in which a pulse is lost). Null in production.
            internal Action<Action>? TestScanEntered;
            internal readonly SendWorkerDiagnostics Diagnostics = new();

            public void Assign(PeerSender peer)
            {
                peer.OwnerWorker = this;
                lock (_sync)
                {
                    _peers = [.. _peers, peer];
                    Monitor.PulseAll(_sync);
                }
            }

            public void Unassign(PeerSender peer)
            {
                lock (_sync)
                {
                    int index = Array.IndexOf(_peers, peer);
                    if (index < 0) return;
                    var next = new PeerSender[_peers.Length - 1];
                    Array.Copy(_peers, next, index);
                    Array.Copy(_peers, index + 1, next, index, next.Length - index);
                    _peers = next;
                }
            }

            public void Wake()
            {
                // P1135 — the pulse alone can be lost: a Wake that arrives while the
                // worker is scanning (outside _sync) finds no waiter, so Monitor.Wait
                // below would then sleep the full idle interval even though work is
                // queued. The pending flag is set under the same lock as the pulse
                // and cleared under the lock that decides to sleep, so no wake is
                // lost — the worker re-scans immediately instead of up to 50 ms later.
                lock (_sync) { _wakePending = 1; Monitor.PulseAll(_sync); }
            }

            public void Start()
            {
                _thread = new Thread(Loop) { IsBackground = true, Name = "peer-send-pool" };
                _thread.Start();
            }

            public void Stop()
            {
                _running = false;
                lock (_sync) { Monitor.PulseAll(_sync); }
                _thread?.Join(500);
            }

            /// <summary>Fair drain: visit every assigned peer each pass. Any
            /// progress (a frame written) keeps the pass pumping immediately;
            /// only when NO peer on this worker could make progress does the
            /// worker sleep — briefly if peers are merely blocked (not
            /// writable), or until a Wake when truly idle. So one stalled peer
            /// among many writable ones costs the others nothing.</summary>
            private void Loop()
            {
                while (_running)
                {
                    Diagnostics.State(SendWorkerState.Scanning);
                    PeerSender[] snapshot;
                    lock (_sync)
                    {
                        _wakePending = 0;      // consumed by the scan that follows
                        if (_peers.Length == 0)
                        {
                            Diagnostics.State(SendWorkerState.Idle);
                            Monitor.Wait(_sync, 200);
                            continue;
                        }
                        snapshot = _peers;
                    }
                    // P1135 test seam — outside the lock, inside the unlocked scan:
                    // a Wake raised here must not be lost.
                    TestScanEntered?.Invoke(Wake);

                    bool progressed = false;
                    bool anyBlocked = false;
                    foreach (var p in snapshot)
                    {
                        if (!_running) return;
                        var r = p.TryWriteHead();
                        if (r == PeerSender.DrainResult.Wrote) progressed = true;
                        else if (r == PeerSender.DrainResult.Blocked) anyBlocked = true;
                        // Idle: nothing queued. Dead: peer dropped itself.
                    }

                    if (progressed) continue;                       // keep pumping
                    if (anyBlocked)
                    {
                        Diagnostics.State(SendWorkerState.Backpressure);
                        Thread.Sleep(2);
                        continue;
                    }
                    Diagnostics.State(SendWorkerState.Idle);
                    // P1135 — sleep only when no Wake arrived since the scan began;
                    // a pending wake re-scans at once instead of waiting 50 ms.
                    lock (_sync) { if (_wakePending == 0) Monitor.Wait(_sync, 50); }
                }
            }
        }
    }
}
