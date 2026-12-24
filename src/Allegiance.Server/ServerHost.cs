using System.Collections.Concurrent;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;
using ChatMessage = Allegiance.Core.Wire.ChatMessage;

namespace Allegiance.Server;

/// <summary>One discrete transport-lifecycle or datagram event, queued for the
/// tick loop to pump (mirroring FedMessaging's single-owner m_csMsgList
/// serializer: transport threads raise, the tick loop drains).</summary>
internal interface ITransportEvent { }

/// <summary>A peer completed the transport greet and was assigned an id.</summary>
internal readonly record struct PeerJoinedEvt(ConnectionId Id, string Name) : ITransportEvent;
/// <summary>A peer disconnected, cleanly or abruptly.</summary>
internal readonly record struct PeerLeftEvt(ConnectionId Id) : ITransportEvent;
/// <summary>A reserved framed packet. Prepared is published once by its receive
/// worker; ReadySequence freezes eligibility at a simulation tick boundary.</summary>
internal sealed class ReceivedEvt(ConnectionId from, byte[] data, bool pending = false) : ITransportEvent
{
    internal ConnectionId From { get; } = from;
    internal byte[] Data { get; } = data;
    private InboundPacket? _prepared;
    internal InboundPacket? Prepared => Volatile.Read(ref _prepared);
    private long _readySequence = pending ? long.MaxValue : 0;
    internal long ReadySequence => Volatile.Read(ref _readySequence);
    internal void Complete(InboundPacket packet, long sequence = 0)
    {
        Volatile.Write(ref _prepared, packet);
        Volatile.Write(ref _readySequence, sequence);
    }
}
/// <summary>The host session ended for reasons other than our own shutdown.</summary>
internal readonly record struct SessionLostEvt() : ITransportEvent;

/// <summary>
/// The server's host seam — implements both the mission site
/// (<see cref="IIgcSite"/>, igc.h:4757) and the transport site
/// (<see cref="ITransportSite"/>). This is the gateway site bound at boot
/// (BOOT_PATH.md §3 "gateway mission + bound IIgcSite"); the world missions
/// bind to this same live host rather than a mute dummy, so the tick reaches
/// a site that is actually observing. Everything rides the default IIgcSite
/// behaviours (no economy, no collisions) because a headless boot has no
/// gameplay objects; the transport half is where this class earns its keep.
/// </summary>
/// <remarks>
/// Two interfaces, one serialized drain: <see cref="ITransportSite"/> callbacks
/// arrive on the transport's own accept/read threads; each is reduced to an
/// immutable <see cref="ITransportEvent"/> and pushed onto a
/// <see cref="ConcurrentQueue{T}"/>. The tick loop calls <see cref="Drain(Action{ITransportEvent})"/>
/// once per pass, so event processing happens on the simulation thread — the
/// same single-owner funnel the C++ uses (<c>m_csMsgList</c>). <see cref="TcpTransport"/>
/// is set after construction because the site and the transport reference each
/// other; <see cref="Send"/> is a convenience that hoists the <c>transport</c>.
/// </remarks>
internal sealed class ServerHost : IIgcSite, ITransportSite
{
    // FedSrv/FedSrv.CPP:11223-11226, constructor :10692-10709.
    public ThingSite CreateThingSite(IModelIgc model) => new(model);

    private readonly ConcurrentQueue<ITransportEvent> _events = new();
    internal bool ReceiveDecouple { get; init; }
    internal InboundTrace? InboundTrace { get; init; }
    /// <summary>RS-H02 — the opt-in tick-input journal. Null (the default) costs
    /// one null test per event and nothing else: no allocation, no lock, no
    /// virtual dispatch. See <see cref="InboundJournal"/> and
    /// <c>tools/rs-oracle/journal/README.md</c>.</summary>
    private readonly InboundJournal? _journal;
    internal InboundJournal? Journal { get => _journal; init => _journal = value; }
    /// <summary>RS-H02 — describes a peer's transport and source address for the
    /// journal's peer map. Invoked once per join, only while a journal is
    /// attached; null leaves the record's transport <c>unknown</c>.</summary>
    internal Func<ConnectionId, PeerOrigin>? PeerOriginProbe { get; init; }
    private uint _lastSelectedPeer;
    // Only receive workers take this tiny publication lock; Drain just reads
    // the completed sequence. It never waits for decoding or a worker lock.
    private readonly object _decodePublication = new();
    private long _decodeSequence;
    private long _packetsReceived;
    internal long PacketsReceived => Interlocked.Read(ref _packetsReceived);
    private sealed class ReceivePublication { internal bool Closed; }
    private readonly ConcurrentDictionary<uint, ReceivePublication> _receivePublications = new();


    // P646b — the drain's per-peer carry-over, owned by the SIMULATION thread
    // (only Drain touches these; the transport threads write solely to
    // _events / _bufferedPerPeer). Unlike P646's re-enqueue-to-_events-tail,
    // a peer's not-yet-handled events STAY in its own lane across drains,
    // appended ahead of any freshly-arrived events for that peer, so:
    //   * nothing is ever dropped (a lane leaves the rotation only when empty,
    //     so even a fair-share-exhausted flooding peer's PeerLeftEvt is still
    //     carried and eventually handled — its lane is never abandoned);
    //   * per-peer FIFO always holds (carried events precede later arrivals,
    //     which are appended AFTER them, never interleaved);
    //   * P673 selects round-robin in sorted peer-id order, rotating its start
    //     across ticks, then applies the selected batch by peer id / FIFO.
    // Worst-case growth is bounded by the receive-side reservation (P315, and
    // P1023's per-event charge): a ReceivedEvt is enqueued only while its
    // peer's reserved bytes (payload + fixed per-event overhead) stay under
    // MaxBufferedBytesPerPeer, and a reservation is released only when the
    // event is handled. P1023 additionally caps the number of un-handled events
    // per peer (MaxQueuedEventsPerPeer) so the bound never depends on frame
    // size: the lane can hold at most that many receives per peer (plus its one
    // PeerLeftEvt/PeerJoinedEvt), regardless of how aggressively the peer
    // floods, and however small or empty its frames are.
    private readonly Dictionary<uint, Queue<ITransportEvent>> _pendingLanes = new();
    private readonly List<uint> _pendingOrder = new();

    // Tick-thread scratch. A lane with deferred work stays in _pendingLanes.
    private const int MaxSpareLanes = 512;
    private const int MaxSpareLaneCapacity = 32;
    private const int MaxPeerScratchCapacity = 1024;
    private const int MaxSelectedCapacity = 8192;
    private readonly Stack<Queue<ITransportEvent>> _spareLanes = new();
    private readonly Dictionary<uint, int> _handled = new();
    private List<(uint Key, int Sequence, ITransportEvent Event)>? _selected = [];

    // P315 (review finding H3) — bound the inbound receive queue. The tick loop
    // drains _events once per pass (~20 Hz); a peer sending valid-CRC packets
    // faster than that drain would otherwise grow the queue — and the owned
    // byte arrays inside each ReceivedEvt — without bound. Account each peer's
    // in-flight buffered bytes and, over the budget, drop that peer's excess
    // (rate-limited log) rather than enqueue it, so the queue stays
    // O(#peers × MaxBufferedBytesPerPeer). A legitimate peer at tick cadence
    // sits at a few frames of buffering and never approaches the budget.
    internal static long MaxBufferedBytesPerPeer { get; set; } = 4L * 1024 * 1024;

    // P1023 (R1 finding F3) — the P315 budget counted PAYLOAD bytes only, but a
    // queued event costs far more than its payload: the ReceivedEvt object, the
    // frame array's header, its queue slot (shared FIFO + per-peer lane)
    // and its per-peer accounting entry. Measured on this runtime at 200k
    // events through the real path: an EMPTY frame retains 58 B/event and a
    // 4-byte CRC-only frame 90 B/event (a 1100-byte frame retains 1174 B, i.e.
    // payload + ~50 B). Without a fixed charge, a 4-byte CRC-only packet
    // reserved 4 B and a zero-length frame reserved 0 B, so ~1M events (about
    // 90 MB of objects) queued under the 4 MiB budget with no logon at all.
    // PerEventOverheadBytes therefore charges every queued event a fixed
    // overhead IN ADDITION to its payload — 96 B covers the measured 58-90 B
    // fixed cost with margin and keeps the charge a cache-line-sized number. A
    // CRC-only packet stays valid on the wire but now costs 100 B of budget and
    // a zero-length frame 96 B. Internal/settable so tests can shrink it.
    internal static long PerEventOverheadBytes { get; set; } = 96;

    // P1023 (R1 finding F3) — a hard cap on UN-HANDLED events per peer, so the
    // bound is independent of frame size (the byte budget alone would still
    // allow MaxBufferedBytesPerPeer/(4+96) ≈ 41,900 tiny events). 2048 is 8×
    // the drain's per-peer fair share (256) and a quarter of the whole per-tick
    // drain budget (8192); a legitimate peer holds a handful — at 391 peers /
    // 20 Hz the P646 195v195 baseline measured max 17,820 B queued per peer and
    // +0 deferred events in every window. Internal/settable so tests can shrink
    // it.
    internal static int MaxQueuedEventsPerPeer { get; set; } = 2048;

    private readonly ConcurrentDictionary<uint, long> _bufferedPerPeer = new();
    private readonly ConcurrentDictionary<uint, int> _queuedEventsPerPeer = new();
    /// <summary>P1023 test seam — un-handled queued events currently charged to
    /// one peer (0 once the peer is released or every event was handled).</summary>
    internal int QueuedEventsForPeer(ConnectionId id)
        => _queuedEventsPerPeer.TryGetValue(id.Value, out var n) ? n : 0;
    private readonly PerPeerRateLimiter _dropLog = new();

    // P646 (review finding H4) — bound the WORK each Drain does in one tick.
    // The receive queue is bounded by the per-peer byte budget above, but that
    // alone does not bound CPU: a steady stream of valid packets can keep the
    // queue never-empty, so an unbounded `while (TryDequeue)` drain would defer
    // simulation/broadcast indefinitely (the reviewer saw one Drain consume
    // 1,000 self-replenishing events). Drain therefore (a) pulls at most the
    // events present at its tick-boundary snapshot,
    // and (b) services peers ROUND-ROBIN with a per-peer cap
    // <see cref="DrainFairShareEvents"/>, so one flooding peer cannot starve
    // the others. Anything over the budget is deferred (re-queued, keeping its
    // byte reservation) and serviced in a later tick, preserving per-peer FIFO
    // and the ordering of a peer's lifecycle events (join/leave) against its
    // receives. Both seams are internal so tests can shrink them; the defaults
    // are sized from the 200v200 baseline so legitimate input is never deferred
    // there (measured per-tick event counts in docs/reports/P646_*.md).
    internal static long DrainBudgetEvents { get; set; } = 8192;
    internal static int DrainFairShareEvents { get; set; } = 256;
    private long _eventsDrained;
    private long _eventsDeferred;
    /// <summary>P646 — cumulative events handled by <c>Drain</c> (test seam).</summary>
    internal long EventsDrained => Interlocked.Read(ref _eventsDrained);
    /// <summary>P646 — cumulative events deferred (over the per-tick budget /
    /// per-peer fair share, or a decoder not ready at the tick boundary)
    /// instead of handled this tick (test seam). Decode deferral can occur
    /// during normal arrivals too; it does not by itself indicate overload.</summary>
    internal long EventsDeferred => Interlocked.Read(ref _eventsDeferred);
    /// <summary>P646 — release one peer's byte reservation WITHOUT ever
    /// inserting an entry (a departed peer's entry must not be re-created by a
    /// late receive — see OnPeerLeft/PeerLeftEvt ordering). Atomic update of an
    /// existing entry only. P1023 — the peer's queued-event count is retired with
    /// it (same never-insert rule, same bounded-by-live-peers table).</summary>
    internal void RemovePeerAccounting(ConnectionId id)
    {
        _bufferedPerPeer.TryRemove(id.Value, out _);
        _queuedEventsPerPeer.TryRemove(id.Value, out _);
    }
    /// <summary>P646 — number of peers currently holding a buffered-byte
    /// accounting entry (test seam; asserts churn leaves 0).</summary>
    internal int BufferedPeerCount => _bufferedPerPeer.Count;

    /// <summary>RS-H02 — the canonical admission settings the journal header's
    /// config digest covers: format version, decoder mode, the per-peer queue
    /// bounds and the per-event charge. The per-tick drain budget and fair share
    /// are NOT here — they ride in every tick-begin record, so a replay reproduces
    /// them from the tape. The replay hashes the same string from its own host and
    /// reports a mismatch before comparing any record.</summary>
    internal static string JournalConfig(bool decouple) =>
        $"format={InboundJournal.FormatVersion};decouple={(decouple ? 1 : 0)};" +
        $"maxBuffered={MaxBufferedBytesPerPeer};perEvent={PerEventOverheadBytes};" +
        $"maxQueued={MaxQueuedEventsPerPeer}";

    /// <summary>RS-H02 replay seam — the bytes currently reserved for one peer
    /// (payload + per-event overhead). Read-only; never touched by production.</summary>
    internal long BufferedBytesForPeer(ConnectionId id)
        => _bufferedPerPeer.TryGetValue(id.Value, out long bytes) ? bytes : 0;

    /// <summary>RS-H02 replay seam — the carried-over lanes in rotation order:
    /// one (peer, event) row per event still waiting in a lane, peer groups (and
    /// events inside a group) in the order the next drain would service them.
    /// Allocates; used only by the journal replay driver and its tests.</summary>
    internal (uint Peer, ITransportEvent Event)[] PendingLaneSnapshot()
    {
        var rows = new List<(uint, ITransportEvent)>();
        foreach (uint key in _pendingOrder)
            if (_pendingLanes.TryGetValue(key, out var lane))
                foreach (var evt in lane) rows.Add((key, evt));
        return [.. rows];
    }

    // P645 — per-peer PING reply throttle. The native client sends at most one
    // PING per ~6 s (clintlib.cpp CheckServerLag, maxLagCheck=6.0f), so a 1 s
    // minimum reply interval is ~6× headroom for legitimate traffic while
    // stopping a guaranteed-reply amplification flood: excess pings are DROPPED
    // (counted) and never answered, and the [ping] console line is sampled
    // (see PingLogTicket) so a flood cannot spam the log either. Internal so
    // tests can tighten the interval.
    internal static long MinPingReplyIntervalMs { get; set; } = 1000;
    private readonly ConcurrentDictionary<uint, long> _pingLastReplyUtcTicks = new();
    private readonly PerPeerRateLimiter _pingLog = new() { WindowMs = 5_000, MaxPerWindow = 5 };
    private long _pingsAnswered;
    private long _pingsThrottled;

    /// <summary>P645 — decide whether to ANSWER a PING from <paramref name="from"/>.
    /// True = within the reply interval, send the echo (counts as answered);
    /// False = the peer is pinging faster than <see cref="MinPingReplyIntervalMs"/>
    /// — drop and count, do not answer.</summary>
    internal bool ShouldAnswerPing(ConnectionId from)
    {
        long now = DateTime.UtcNow.Ticks;
        long stored = _pingLastReplyUtcTicks.AddOrUpdate(
            from.Value, now,
            (_, old) => (now - old) >= MinPingReplyIntervalMs * TimeSpan.TicksPerMillisecond ? now : old);
        if (stored == now) { Interlocked.Increment(ref _pingsAnswered); return true; }
        Interlocked.Increment(ref _pingsThrottled);
        return false;
    }

    /// <summary>P645 — gate the per-request <c>[ping]</c> console line so a
    /// PING flood cannot force unbounded console I/O (mirrors <see cref="_dropLog"/>).</summary>
    internal (bool Emit, long Suppressed, bool Summarize) PingLogTicket(ConnectionId from)
        => _pingLog.Ticket(from.Value);

    /// <summary>P645 — cumulative answered/throttled PING counts (test seam /
    /// report).</summary>
    internal long PingsAnswered => Interlocked.Read(ref _pingsAnswered);
    internal long PingsThrottled => Interlocked.Read(ref _pingsThrottled);

    /// <summary>The transport this host is bound to; assigned once the pair exists.</summary>
    public IServerTransport? Transport { get; set; }

    /// <summary>The configured bound port, once the transport has been Hosted.</summary>
    public ushort BoundPort => Transport?.BoundPort ?? 0;

    /// <summary>
    /// Optional hook the owning <see cref="Server"/> subscribes to receive every
    /// <c>KillShipEvent</c> the world missions raise (a ship's hull reached zero,
    /// <see cref="Ship.ReceiveDamage"/>, <c>shipIGC.cpp:1317</c>). Null by
    /// default — matching the IIgcSite no-op — so a headless host that has not
    /// installed a broadcaster behaves exactly as before. <see cref="Server"/>
    /// sets this once at boot; the delegate runs on the simulation thread (the
    /// same thread that drives the tick and broadcasts ship states), so it can
    /// reach <see cref="Server"/>'s sim-thread-owned peer map without a lock.
    /// Args are the IIgcSite.KillShipEvent parameters verbatim: now, ship (the
    /// victim), launcher (the credited attacker, null for none), amount,
    /// and the two impact positions.
    /// </summary>
    public Action<double, IShipIgc, IModelIgc?, float, Vector3, Vector3>? ShipKilled;

    /// <summary>
    /// Optional hook the owning <see cref="Server"/> subscribes to receive every
    /// warp transit the world missions perform (a ship crossed an aleph and was
    /// relocated to another sector). Raised by <see cref="HitWarpEvent"/> after
    /// the ship has already been repositioned and reassigned. Null by default,
    /// matching the IIgcSite no-op; a headless host that has not installed a
    /// handler behaves as before. <see cref="Server"/> sets this once at boot;
    /// the delegate runs on the simulation thread (inside the sector tick that
    /// triggered the transit), so it can reach <see cref="Server"/>'s peer map
    /// without a lock. Args: the ship, the sector it left, and the sector it
    /// entered.
    /// </summary>
    public Action<Ship, Sector, Sector>? ShipWarped;

    /// <summary>
    /// Optional hook the owning <see cref="Server"/> subscribes to receive every
    /// <c>IIgcSite.ChangeCluster</c> transition that moves a ship between two
    /// real sectors (FedSrv/FedSrv.CPP:13513-13528). Raised by
    /// <see cref="ChangeCluster"/> only when both the old and new clusters are
    /// non-null and different; the handler sends the <c>SDR_LEFTSECTOR</c>
    /// departure notice to peers still flying in the old sector. Dock, death,
    /// and leave transitions do NOT raise this hook because they carry their
    /// own <c>SHIP_DELETE</c> reasons.</summary>
    public Action<Ship, Sector, Sector>? ShipChangedCluster;

    /// <summary>
    /// Optional hook the owning <see cref="Server"/> subscribes to receive every
    /// <c>IIgcSite.CommandChangedEvent</c> that should be forwarded over the
    /// wire as <c>FM_CS_ORDER_CHANGE(93)</c>
    /// (<c>FedSrv/FedSrv.CPP:13699-13732</c>). The site decides the audience
    /// (side group guaranteed for <c>c_cmdAccepted</c>; sector-flying not
    /// guaranteed for <c>c_cmdCurrent</c> with an AoE weapon) and passes the
    /// already-built <see cref="OrderChange"/> message plus the ship, sector,
    /// and guarantee flag. Null by default.</summary>
    public Action<Ship, Sector?, OrderChange, bool>? CommandChanged;

    /// <summary>
    /// Optional hook the owning <see cref="Server"/> subscribes to receive every
    /// dock the world missions perform (a ship entered a station's dock radius
    /// and was latched docked). Raised by <see cref="DockWithStationEvent"/>
    /// after <see cref="Ship.StationId"/> has been set. Null by default,
    /// matching the IIgcSite no-op; a headless host that has not installed a
    /// handler behaves as before. <see cref="Server"/> sets this once at boot;
    /// the delegate runs on the simulation thread (inside the sector tick's
    /// dock pass), so it can reach <see cref="Server"/>'s peer map without a
    /// Args: the ship that docked, and the station's side id (so the server's
    /// dock-secure leg — P201's flag recovery — can apply the native
    /// <c>pside == psideOld</c> gate, FedSrv.CPP:13111). The station side is
    /// available here at the dock site where <c>ds.Station.SideId</c> is in
    /// scope.
    /// </summary>
    public Action<Ship, short?>? ShipDocked;

    /// <summary>
    /// Optional hook the owning <see cref="Server"/> subscribes to receive
    /// every notable gameplay moment (<see cref="ReportNotable"/>) raised by
    /// the sim/host — dock, mine-start, mine-sell, undock, payday, warp
    /// crossing — as the same human-readable line already printed to the
    /// console at the originating site (never reformatted, so the observer
    /// sees exactly what the log shows). Null by default, matching the
    /// IIgcSite no-op; a headless host that has not installed a handler
    /// behaves as before. <see cref="Server"/> wires this once at boot; the
    /// delegate runs on the simulation thread (the same thread that drives the
    /// tick and owns <see cref="Server"/>'s peer map), so a consumer can reach
    /// the peer map without a lock.
    /// </summary>
    public Action<string>? Notable;


    /// <summary>
    /// Optional hook the owning <see cref="Server"/> subscribes to receive every
    /// <c>PaydayEvent</c> the world missions raise on a payday tick. The args
    /// are the IIgcSite.PaydayEvent parameters verbatim: the side and the income
    /// just accrued for it (<c>fsmission.cpp:2536</c>). The hook only signals —
    /// the actual per-player payout math (player count, <c>delta</c>, the
    /// <c>FM_S_PAYDAY(114)</c> broadcast, and the <c>delta·np</c> deduction)
    /// lives in <see cref="Server"/>'s handler on the simulation thread (the
    /// same thread that drives the tick and owns <see cref="Server"/>'s peer
    /// map), mirroring the reference <c>CFSMission::DoPayday</c>
    /// (<c>fsmission.cpp:2294-2326</c>). Null by default, matching the IIgcSite
    /// no-op; a headless host that has not installed a handler behaves as before.
    /// </summary>
    public Action<ISideIgc, float>? Payday;

    /// <summary>
    /// The world-mission site implementation of <c>PaydayEvent</c>: raise the
    /// <see cref="Payday"/> hook so the owning <see cref="Server"/> can turn a
    /// simulated payday into a wire <c>FM_S_PAYDAY(114)</c> broadcast to the
    /// side's peers. This joins <see cref="KillShipEvent"/> as the second
    /// gameplay callback this host cares about; everything else keeps the
    /// interface default. Declared public (not explicit interface) so the hook
    /// and the site override live together; a class member shadows the
    /// interface default in dispatch.
    /// </summary>
    public void PaydayEvent(ISideIgc pside, float money) =>
        Payday?.Invoke(pside, money);
    /// <summary>
    /// Optional hook the owning <see cref="Server"/> subscribes to receive every
    /// <c>BucketCompleted</c> the world missions raise the instant a
    /// construction bucket becomes fully funded AND fully time-invested — the
    /// P119 completion-<em>detection</em> seam (native gate bucketigc.h:51).
    /// The args are the IIgcSite.BucketCompleted parameters verbatim: the
    /// bucket and the sim time. Null by default, matching the IIgcSite no-op.
    /// This hook only signals — P119 deliberately builds nothing on completion
    /// (bucket-completion effects are the separate follow-up task), so the
    /// Server's handler is pure observation.
    /// </summary>
    public Action<IBucketIgc, double>? BucketCompletedHook;
    /// <summary>P703 native construction wire completion (FedSrv.CPP:11431-11462,12025).</summary>
    // Native Igc/clusterIGC.cpp:357; FedSrv/FedSrv.CPP:13694-13697.
    public Action<Sector>? ClusterUpdated;
    public void ClusterUpdateEvent(IClusterIgc cluster)
    {
        if (cluster is Sector sector) ClusterUpdated?.Invoke(sector);
    }

    public void CreateBuildingEffect(double now, IAsteroidIgc asteroid, IShipIgc ship)
    {
        if (asteroid is not Asteroid rock || ship is not Ship builder
            || builder.BuilderStationType is not { } type || builder.Sector is not { } sector
            || rock.BuildingEffect is not null) return;
        sector.StartBuildingEffect(builder, rock, type, now);
    }

    public Action<Asteroid, Station>? StationConstructed;
    public void BuildStation(IAsteroidIgc asteroid, ISideIgc side, IStationTypeIgc type, double now, bool[] seen)
    {
        if (asteroid is not Asteroid rock || side is not Side owner || type is not DataStationTypeIGC stationType
            || rock.Sector is not { } sector || rock.ConstructedStation is not null) return;
        var station = sector.BuildStation(rock, owner, stationType, now, seen);
        StationConstructed?.Invoke(rock, station);
        // SIM-0643 — native BuildStation's trailing UpgradeDrones(pside)
        // (FedSrv.CPP:11507): the freshly built station may upgrade the drones
        // docked at the side's stations (a new base widens the buyable set).
        UpgradeDrones(owner);
    }

    public void KillBuildingEffectEvent(IBuildingEffectIgc buildingEffect)
    {
        if (buildingEffect is BuildingEffect effect) effect.Target.Sector?.TerminateBuildingEffect(effect);
    }

    // Native side-scoped stale-rock receipt, FedSrv/FedSrv.CPP:12434-12442.
    public Action<short, short, Side>? StaleAsteroidKilled;
    public void KillAsteroidEvent(short asteroidId, short sectorId, ISideIgc side)
    {
        if (side is Side owner) StaleAsteroidKilled?.Invoke(asteroidId, sectorId, owner);
    }

    public Action<Asteroid, Ship, Station>? StationBuilt;
    public void StationBuiltEvent(IAsteroidIgc asteroid, IShipIgc builder, IStationIgc station)
    {
        if (asteroid is Asteroid a && builder is Ship b && station is Station s) StationBuilt?.Invoke(a, b, s);
    }

    /// <summary>
    /// The world-mission site implementation of <c>BucketCompleted</c>: raise
    /// the <see cref="BucketCompletedHook"/> so the owning <see cref="Server"/>
    /// (or a test) can observe it. Declared public (not explicit interface) so
    /// the hook and the site override live together; a class member shadows the
    /// interface default in dispatch.
    /// </summary>
    public void BucketCompleted(IBucketIgc bucket, double now) =>
        BucketCompletedHook?.Invoke(bucket, now);

    // FedSrv/FedSrv.CPP:11327-11340. Native intentionally sends no wire message
    // here; these callbacks deposit stock, not a flying ship or mounted part.
    public void HullTypeCompleted(ISideIgc side, IHullTypeIgc hull)
    {
        if (side is Side owner && hull is DataHullTypeIGC type)
            owner.AddToStockpile(IgcObjectType.HullType, type.HullId);
    }

    public void PartTypeCompleted(ISideIgc side, IPartTypeIgc part)
    {
        if (side is not Side owner) return;
        if (part is DataLauncherTypeIGC launcher)
            owner.AddToStockpile(IgcObjectType.PartType, launcher.PartId, launcher.Amount);
        else if (part is DataPartTypeIGC type)
        {
            bool isLauncher = type.Type.EquipmentType is EquipmentType.ChaffLauncher
                or EquipmentType.Magazine or EquipmentType.Dispenser;
            int amount = isLauncher && owner.Mission?.Core.Launchers.TryGetValue(type.PartId, out var data) == true
                ? data.Amount : 1;
            owner.AddToStockpile(IgcObjectType.PartType, type.PartId, amount);
        }
    }

    // Igc producers also serve host observers. Native FedSrv leaves these
    // notification-only callbacks at their defaults; clintlib.cpp:2859-2880
    // forwards them to the client event source. Keep state changes before events.
    public event Action<BucketChange, Bucket>? BucketChanged;
    public event Action<Side>? BuildingTechChanged;
    public event Action<Station>? StationTypeChanged;

    public void BucketChangeEvent(BucketChange change, IBucketIgc bucket)
    {
        if (bucket is Bucket concrete) BucketChanged?.Invoke(change, concrete);
    }

    public void SideBuildingTechChange(ISideIgc side)
    {
        if (side is Side concrete) BuildingTechChanged?.Invoke(concrete);
    }

    public void StationTypeChange(IStationIgc station)
    {
        if (station is Station concrete) StationTypeChanged?.Invoke(concrete);
    }
    /// <summary>
    /// Optional hook the owning <see cref="Server"/> subscribes to receive every
    /// <see cref="ProjectileCreatedEvent"/> the world missions raise when
    /// <c>Weapon.FireWeapon</c> creates a real <see cref="Projectile"/> model
    /// (<c>Sim/Weapon.cs</c> after <c>sector.Add(projectile)</c>). Null by
    /// default, matching the IIgcSite no-op — a headless host that has not
    /// installed a broadcaster behaves exactly as before. <see cref="Server"/>
    /// sets this once at boot; the delegate runs on the simulation thread
    /// (inside the mission tick that created the projectile), so it can reach
    /// <see cref="Server"/>'s sim-thread-owned peer map without a lock. Arg is
    /// the created <see cref="Projectile"/> itself (its <c>ProjectileType</c>,
    /// <c>Position</c>, <c>Velocity</c>, <c>Forward</c>, <c>Lifespan</c> and
    /// <c>Launcher</c> carry everything the wire message needs). This joins
    /// <see cref="KillShipEvent"/> as another gameplay callback the host
    /// bridges out of the seam; everything else keeps the interface default.
    /// Declared public (not explicit interface) so the hook and the site
    /// override live together; a class member shadows the interface default in
    /// dispatch — exactly the established pattern above.
    /// </summary>
    public Action<Projectile>? ProjectileCreated;

    /// <summary>The world-mission site implementation of
    /// <see cref="IIgcSite.ProjectileCreatedEvent"/>: raise the
    /// <see cref="ProjectileCreated"/> hook so the owning <see cref="Server"/>
    /// can broadcast a real <c>FM_CS_PROJECTILE_INSTANCE(12)</c>.</summary>
    public void ProjectileCreatedEvent(Projectile p) => ProjectileCreated?.Invoke(p);

    /// <summary>
    /// Optional hook the owning <see cref="Server"/> subscribes to receive every
    /// <see cref="MissileCreatedEvent"/> the world missions raise when
    /// <c>Ship.FireMissile</c> creates a real <see cref="Missile"/> model
    /// (<c>Sim/Ship.cs</c> after <c>sector.Add(missile)</c>). Null by default,
    /// matching the IIgcSite no-op — a headless host that has not installed a
    /// broadcaster behaves exactly as before. <see cref="Server"/> sets this once
    /// at boot; the delegate runs on the simulation thread (inside the mission
    /// tick that created the missile), so it can reach <see cref="Server"/>'s
    /// sim-thread-owned peer map without a lock. The <see cref="Missile"/> arg
    /// (its <c>MissileType</c>, <c>Position</c>, <c>Velocity</c>, <c>Forward</c>,
    /// <c>Id</c> and <c>Launcher</c>) carries everything the wire
    /// <c>FM_CS_FIRE_MISSILE(70)</c> needs. The sibling of
    /// <see cref="ProjectileCreated"/>; joins the same host bridges out of the
    /// seam, everything else keeps the interface default.
    /// </summary>
    public Action<Missile>? MissileCreated;
    /// <summary>The world-mission site implementation of
    /// <see cref="IIgcSite.MissileCreatedEvent"/>: raise the
    /// <see cref="MissileCreated"/> hook so the owning <see cref="Server"/>
    /// can broadcast a real <c>FM_CS_FIRE_MISSILE(70)</c>.</summary>
    public void MissileCreatedEvent(Missile m) => MissileCreated?.Invoke(m);

    /// <summary>
    /// Optional hook the owning <see cref="Server"/> subscribes to receive every
    /// <see cref="IIgcSite.MissileDestroyedEvent"/> the missions raise from a
    /// missile's own expiry path (<c>Sim/Missile.cs</c> <c>OnUpdate</c>, alongside
    /// <c>sector.Remove(this)</c>). Null by default, matching the IIgcSite no-op.
    /// Delegate runs on the simulation thread (inside the sector tick that
    /// expired the missile), so it reaches the sim-thread-owned peer map without
    /// a lock. The <see cref="Missile"/> arg's <c>Id</c>, <c>Position</c> (where it
    /// expired, not where it launched) and <c>OwnerSector</c> supply the wire
    /// <c>FM_S_MISSILE_DESTROYED(83)</c>. The destruction sibling of
    /// <see cref="MissileCreated"/>/<see cref="ProjectileCreated"/>.
    /// </summary>
    public Action<Missile>? MissileDestroyed;
    /// <summary>The world-mission site implementation of
    /// <see cref="IIgcSite.MissileDestroyedEvent"/>: raise the
    /// <see cref="MissileDestroyed"/> hook so the owning <see cref="Server"/> can
    /// broadcast a real <c>FM_S_MISSILE_DESTROYED(83)</c>.</summary>
    public void MissileDestroyedEvent(Missile m) => MissileDestroyed?.Invoke(m);

    /// <summary>
    /// Optional hook the owning <see cref="Server"/> subscribes to receive every
    /// <see cref="IIgcSite.ProjectileHitEvent"/> the world missions raise when
    /// <c>Sector.ResolveCombatCollisions</c> resolves a qualifying projectile
    /// strike (P364 — native <c>AddHullHit</c> gate, <c>projectileIGC.cpp:220-226</c>).
    /// Null by default, matching the IIgcSite no-op. Delegate runs on the simulation
    /// thread (inside the sector tick that resolved the hit), so it reaches
    /// <see cref="Server"/>'s sim-thread-owned peer map without a lock. Args are
    /// the struck <see cref="Projectile"/> (for launcher/side scoping of the
    /// broadcast), the world impact position, the world hit-surface normal, the
    /// struck target's collision radius (fixes the spark size), the target's
    /// object id, and the sector id — the data for the wire
    /// <c>FM_S_PROJECTILE_HULL_HIT(213)</c>. The impact sibling of
    /// <see cref="ProjectileCreated"/> / <see cref="MissileDestroyed"/>.
    /// </summary>
    public Action<Projectile, Vector3, Vector3, float, short, short, bool>? ProjectileHit;

    /// <summary>
    /// P762 — native <c>AddHullHit</c> from a non-projectile source (the
    /// drilling builder's contact debris, <c>shipIGC.cpp:888-890</c>). The
    /// host broadcasts the same <c>FM_S_PROJECTILE_HULL_HIT(213)</c> visual
    /// notice as P364, with source id -1; the struck model supplies its id,
    /// cluster and radius for the spark. Runs on the sim thread.
    /// </summary>
    public Action<Asteroid, Vector3, Vector3>? HullHit;

    /// <summary>The world-mission site implementation of
    /// <see cref="IIgcSite.ProjectileHitEvent"/>: raise the
    /// <see cref="ProjectileHit"/> hook so the owning <see cref="Server"/> can
    /// broadcast a real <c>FM_S_PROJECTILE_HULL_HIT(213)</c>.</summary>
    public void ProjectileHitEvent(Projectile p, Vector3 worldImpact, Vector3 worldNormal,
        float targetRadius, short targetId, short clusterId, bool absorbedByShield) =>
        ProjectileHit?.Invoke(p, worldImpact, worldNormal, targetRadius, targetId, clusterId, absorbedByShield);

    /// <summary>
    /// Optional hook the owning <see cref="Server"/> subscribes to receive every
    /// <see cref="IIgcSite.VictimDamagedEvent"/> the world missions raise when a
    /// sector resolver applies real damage to a ship from a ship launcher (P623
    /// — the client's TK_TargetHostile attribution, the port of native's
    /// in-process DamageBucket population). Null by default, matching the IIgcSite
    /// no-op. Delegate runs on the simulation thread (inside the sector tick that
    /// resolved the hit), so it reaches <see cref="Server"/>'s sim-thread-owned
    /// peer map without a lock. Args are the attacking ship's id, the struck
    /// ship's id, and the damage dealt — the data for the targeted unicast
    /// <c>VICTIM_DAMAGED(217)</c>.
    /// </summary>
    public Action<short, short, float>? VictimDamaged;

    /// <summary>The world-mission site implementation of
    /// <see cref="IIgcSite.VictimDamagedEvent"/>: raise the
    /// <see cref="VictimDamaged"/> hook so the owning <see cref="Server"/> can
    /// unicast a <c>VICTIM_DAMAGED(217)</c> to the struck ship's own peer.</summary>
    public void VictimDamagedEvent(short attackerShipId, short victimShipId, float damage) =>
        VictimDamaged?.Invoke(attackerShipId, victimShipId, damage);

    /// <summary>NG2 — receives every <see cref="IIgcSite.ShieldFlareEvent"/> on the simulation thread.</summary>
    public Action<Ship, Vector3>? ShieldFlared;
    public void ShieldFlareEvent(Ship ship, Vector3 deltaP) => ShieldFlared?.Invoke(ship, deltaP);

    /// <summary>
    /// Optional hook the owning <see cref="Server"/> subscribes to receive every
    /// <see cref="IIgcSite.CollisionEvent"/> the world missions raise when a
    /// sector resolver resolves a ship↔ship, ship↔asteroid or ship↔station
    /// collision (P463c). Null by default, matching the IIgcSite no-op. Delegate
    /// runs on the simulation thread (inside the sector tick that resolved the
    /// collision), so it reaches <see cref="Server"/>'s sim-thread-owned peer map
    /// without a lock. Args are the two party ships (party2 null for an
    /// asteroid/station party), the sector id, the world impact point, and each
    /// party's native <c>effectJiggle</c> intensity — the data for the wire
    /// <c>COLLISION_EVENT(216)</c>. The movement sibling of
    /// <see cref="ProjectileHit"/>.
    /// </summary>
    public Action<Ship, Ship?, short, Vector3, float, float>? Collision;

    /// <summary>The world-mission site implementation of
    /// <see cref="IIgcSite.CollisionEvent"/>: raise the <see cref="Collision"/>
    /// hook so the owning <see cref="Server"/> can broadcast a real
    /// <c>COLLISION_EVENT(216)</c>.</summary>
    public void CollisionEvent(Ship party1, Ship? party2, short clusterId, Vector3 impact,
        float jiggle1, float jiggle2) =>
        Collision?.Invoke(party1, party2, clusterId, impact, jiggle1, jiggle2);

    /// <summary>
    /// Optional hook the owning <see cref="Server"/> subscribes to receive every
    /// <see cref="IIgcSite.LoadoutChangeEvent"/> the world missions raise when a
    /// ship's loadout mutates (<c>Sim/Ship.cs</c>: <c>ChangeHull</c>/<c>MountPart</c>/
    /// <c>TryRemovePart</c>/<c>ClearLoadout</c>/<c>AddChildShip</c>/
    /// <c>RemoveChildShip</c>). Null by default, matching the IIgcSite no-op — a
    /// headless host that has not installed a broadcaster behaves exactly as before.
    /// <see cref="Server"/> sets this once at boot; the delegate runs on whatever
    /// thread raised the site event (inside the mission tick that mutated the ship,
    /// or a caller invoking one of those Ship methods directly), so it can reach
    /// <see cref="Server"/>'s sim-thread-owned peer map without a lock. Args are the
    /// changed ship (<c>IShipIgc</c>), the affected part (null for hull-change /
    /// clear / passenger events, matching native's <c>NULL</c> part) and the
    /// <see cref="LoadoutChange"/> kind. Joins the same broadcast seam the
    /// <see cref="ProjectileCreated"/>/<see cref="MissileDestroyed"/> hooks bridge;
    /// everything else keeps the interface default.</summary>
    public Action<IShipIgc, IPartIgc, Allegiance.Core.Sim.LoadoutChange>? LoadoutChange;
    public bool QueueRipcordUse => true;
    public Action<Ship, string>? WeaponReadyNotification;
    public void WeaponReady(Ship ship, string partName) => WeaponReadyNotification?.Invoke(ship, partName);

    public Action<Ship?, ChatMessage>? ChatRequested;
    // Igc/igc.h:4801-4825; FedSrv/FedSrv.CPP:13652-13693.
    public void SendChat(IShipIgc? pshipSender, ChatTarget chatTarget, short oidRecipient,
        short soVoiceOver, string szText, short cid = -1,
        IgcObjectType otTarget = (IgcObjectType)(-1), short oidTarget = -1,
        IModelIgc? pmodelTarget = null, bool bObjectModel = false)
    {
        // P760 — CHAT_ADMIN is NYI in native (FedSrv.CPP:3473-3477); drop it
        // at the site callback so every consumer sees the same gate.
        if (chatTarget == ChatTarget.Admin) return;
        ChatRequested?.Invoke(pshipSender as Ship, new ChatMessage
        {
            Message = szText, SidSender = pshipSender is Ship sender ? sender.Id : (short)-1,
            ChatTarget = (int)chatTarget, OidRecipient = oidRecipient, VoiceOver = soVoiceOver,
            CommandID = cid, OtTarget = (short)otTarget, OidTarget = oidTarget, BObjectModel = bObjectModel,
        });
    }
    /// <summary>The world-mission site implementation of
    /// <see cref="IIgcSite.LoadoutChangeEvent"/>: raise the
    /// <see cref="LoadoutChange"/> hook so the owning <see cref="Server"/> can
    /// broadcast a real <c>FM_S_LOADOUT_CHANGE(96)</c>. Also re-sends the
    /// current target as <c>FM_CS_ORDER_CHANGE</c> when an area-effect weapon is
    /// mounted (<c>FedSrv/FedSrv.CPP:13530-13545</c>).</summary>
    public void LoadoutChangeEvent(IShipIgc pship, IPartIgc ppart, Allegiance.Core.Sim.LoadoutChange lc)
    {
        LoadoutChange?.Invoke(pship, ppart, lc);

        // P760 — re-send current target when an AoE weapon is mounted
        // (FedSrv/FedSrv.CPP:13530-13545).
        // P760b — use the ship's REAL c_cmdCurrent cid (GetCommandID(c_cmdCurrent),
        // FedSrv.CPP:13541) — not an invented CidAttack/CidNone.
        if (lc == Allegiance.Core.Sim.LoadoutChange.Added && ppart is MountedPart mp
            && mp.FunctionalWeapon is { } fw && fw.ProjectileType.BlastRadius > 0f
            && pship is Ship ship)
        {
            CommandChangedEvent(OrderChange.CmdCurrent, ship, ship.CommandTarget, ship.CurrentCommandId);
        }
    }

    /// <summary>
    /// Optional hook the owning <see cref="Server"/> subscribes to receive every
    /// <see cref="IIgcSite.AutoReloadTriggered"/> the world missions raise when a
    /// ship's ammo hits zero and <c>Ship.TryAutoReloadAmmo</c> performs the P361
    /// auto-reload (the port of native <c>CshipIGC::SetAmmo</c>'s zero-transition
    /// block, <c>shipIGC.h:597-621</c>). Null by default, matching the IIgcSite
    /// no-op — a headless host that has not installed a broadcaster behaves
    /// exactly as before. <see cref="Server"/> sets this once at boot; the
    /// delegate runs on the simulation thread (inside the mission tick whose
    /// weapon fire drove the ammo to zero), so it can reach <see cref="Server"/>'s
    /// sim-thread-owned peer map without a lock. Args are the changed ship, the
    /// <c>ReloadData</c> entries applied to the cargo hold (empty iff
    /// <c>success == false</c>), and whether a spare pack was actually consumed
    /// (true → "Reloading ammo...", false → "Ammo depleted."). Joins the same
    /// broadcast seam the <see cref="LoadoutChange"/>/<see cref="ProjectileCreated"/>
    /// hooks bridge; everything else keeps the interface default.</summary>
    public Action<IShipIgc, IReadOnlyList<Allegiance.Core.Wire.ReloadData>, bool>? AutoReload;
    /// <summary>The world-mission site implementation of
    /// <see cref="IIgcSite.AutoReloadTriggered"/>: raise the
    /// <see cref="AutoReload"/> hook so the owning <see cref="Server"/> can relay
    /// the P192 <c>RELOAD(129)</c> message sector-wide on success.</summary>
    public void AutoReloadTriggered(IShipIgc pship,
                                    IReadOnlyList<Allegiance.Core.Wire.ReloadData> entries,
                                    bool success) =>
        AutoReload?.Invoke(pship, entries, success);

    /// <summary>
    /// P787a — optional hook the owning <see cref="Server"/> subscribes to
    /// receive every <see cref="IIgcSite.LauncherReloadFailed"/> the world
    /// missions raise when a fire empties a launcher and <c>Ship.TryAutoReloadLauncher</c>
    /// finds no spare launcher of that equipment type in cargo (the port of
    /// native <c>BaseClient::Reload</c>'s reload-failure leg, which sends
    /// <c>FM_CS_DROP_PART</c> and terminates the empty launcher,
    /// <c>clintlib.cpp:3685-3695</c>). The sim has already dropped the empty
    /// launcher; the owning <see cref="Server"/> broadcasts the <c>DROP_PART(33)</c>
    /// sector-wide so every peer observes the launcher gone and the own-ship
    /// pure-renderer client can play the type-specific depleted cue. Null by
    /// default; <see cref="Server"/> sets it once at boot, running on the sim
    /// thread.</summary>
    public Action<IShipIgc, EquipmentType, byte>? LauncherDepleted;
    /// <summary>The world-mission site implementation of
    /// <see cref="IIgcSite.LauncherReloadFailed"/>: raise the
    /// <see cref="LauncherDepleted"/> hook so the owning <see cref="Server"/>
    /// can relay the <c>DROP_PART(33)</c> sector-wide.</summary>
    public void LauncherReloadFailed(IShipIgc pship, EquipmentType et, byte mount) =>
        LauncherDepleted?.Invoke(pship, et, mount);

    /// <summary>
    /// Optional hook the owning <see cref="Server"/> subscribes to receive every
    /// <see cref="IIgcSite.MineCreatedEvent"/> the world missions raise when
    /// <c>Ship.DeployMine</c> creates a real <see cref="Mine"/> model
    /// (<c>Sim/Ship.cs</c> after <c>sector.Add(mine)</c>). Null by default,
    /// matching the IIgcSite no-op — a headless host that has not installed a
    /// broadcaster behaves exactly as before. <see cref="Server"/> sets this once
    /// at boot; the delegate runs on the simulation thread (inside the mission
    /// tick that created the mine), so it can reach <see cref="Server"/>'s
    /// sim-thread-owned peer map without a lock. The <see cref="Mine"/> arg (its
    /// <c>MineType</c>, <c>Position</c>, <c>Id</c> and <c>Launcher</c>) carries
    /// everything the wire <c>FM_S_EXPORT(26)</c>/<c>OT_mine</c> needs. The
    /// sibling of <see cref="MissileCreated"/>; joins the same host bridges out
    /// of the seam, everything else keeps the interface default.
    /// </summary>
    public Action<Mine>? MineCreated;
    /// <summary>The world-mission site implementation of
    /// <see cref="IIgcSite.MineCreatedEvent"/>: raise the
    /// <see cref="MineCreated"/> hook so the owning <see cref="Server"/> can
    /// broadcast a real <c>FM_S_EXPORT(26)</c>/<c>OT_mine</c>.</summary>
    public void MineCreatedEvent(Mine m) => MineCreated?.Invoke(m);

    /// <summary>
    /// Optional hook the owning <see cref="Server"/> subscribes to receive every
    /// <see cref="IIgcSite.MineDestroyedEvent"/> the missions raise from a
    /// mine's own expiry path (<c>Sim/Mine.cs</c> <c>OnUpdate</c>, alongside
    /// <c>sector.Remove(this)</c>). Null by default, matching the IIgcSite no-op.
    /// Delegate runs on the simulation thread (inside the sector tick that
    /// expired the mine), so it reaches the sim-thread-owned peer map without a
    /// lock. The <see cref="Mine"/> arg's <c>Id</c>, <c>Position</c> and
    /// <c>OwnerSector</c> supply the wire <c>FM_S_MINE_DESTROYED(84)</c>. The
    /// destruction sibling of <see cref="MineCreated"/>.
    /// </summary>
    public Action<Mine>? MineDestroyed;
    /// <summary>The world-mission site implementation of
    /// <see cref="IIgcSite.MineDestroyedEvent"/>: raise the
    /// <see cref="MineDestroyed"/> hook so the owning <see cref="Server"/> can
    /// broadcast a real <c>FM_S_MINE_DESTROYED(84)</c>.</summary>
    public void MineDestroyedEvent(Mine m) => MineDestroyed?.Invoke(m);

    /// <summary>
    /// P574 — optional hook the owning <see cref="Server"/> subscribes to
    /// receive every <see cref="IIgcSite.MineHitEvent"/> the sectors raise when
    /// a live ship's worst mine hit grants the 0.5 s per-ship pop throttle
    /// (raised from <c>Sector.ResolveMineDetonations</c> alongside the damage
    /// application). Null by default, matching the IIgcSite no-op. Delegate runs
    /// on the simulation thread (inside the sector tick that applied the hit), so
    /// it reaches the sim-thread-owned peer map without a lock. The
    /// <see cref="Mine"/> arg (its <c>OwnerSector</c> and current
    /// <c>Fraction</c>) plus the native <c>m_maxMineP2</c> supply the wire
    /// <c>EXPLOSION_EVENT(207)</c> and mine-strength thinning.
    /// </summary>
    public Action<Mine, Vector3, Vector3>? MineHit;
    /// <summary>The world-mission site implementation of
    /// <see cref="IIgcSite.MineHitEvent"/>: raise the <see cref="MineHit"/> hook
    /// so the owning <see cref="Server"/> can broadcast the per-hit
    /// <c>c_etMine</c> pop at P2.</summary>
    public void MineHitEvent(Mine m, Vector3 p1, Vector3 p2) => MineHit?.Invoke(m, p1, p2);

    /// <summary>
    /// Optional hook the owning <see cref="Server"/> subscribes to receive every
    /// <see cref="IIgcSite.ProbeCreatedEvent"/> the world missions raise when
    /// <c>Ship.DeployProbe</c> creates a real <see cref="Probe"/> model
    /// (<c>Sim/Ship.cs</c> after <c>sector.Add(probe)</c>). Null by default,
    /// matching the IIgcSite no-op — a headless host that has not installed a
    /// broadcaster behaves exactly as before. <see cref="Server"/> sets this once
    /// at boot; the delegate runs on the simulation thread (inside the mission
    /// tick that created the probe), so it can reach <see cref="Server"/>'s
    /// sim-thread-owned peer map without a lock. The <see cref="Probe"/> arg (its
    /// <c>ProbeType</c>, <c>Position</c>, <c>Id</c>, <c>SideId</c> and
    /// <c>Launcher</c>) carries everything the wire
    /// <c>FM_S_EXPORT(26)</c>/<c>OT_probe</c> needs. The sibling of
    /// <see cref="MineCreated"/>; joins the same host bridges out of the seam,
    /// everything else keeps the interface default.
    /// </summary>
    // Igc/igc.h:4870; dispenserigc.cpp:118-121. A concrete host executes
    // deployment even without a network server attached.
    public Action<Ship, MountedPart, double>? ExpendableFired;
    public void FireExpendable(IShipIgc ship, IDispenserIgc dispenser, double timeFired)
    {
        if (ship is not Ship s || dispenser is not MountedPart p) return;
        if (ExpendableFired is { } fire) fire(s, p, timeFired);
        else s.FireDispenser(p, timeFired);
    }

    public void HullHitEvent(Asteroid target, Vector3 worldImpact, Vector3 worldNormal) =>
        HullHit?.Invoke(target, worldImpact, worldNormal);

    // Igc/probeigc.cpp:151-154,226-230,341-349. The native server leaves
    // these client notifications at defaults; this host exposes the events
    // so the authoritative simulation can supply the managed client's feedback.
    public Action<Probe>? TeleportProbeActivated;
    public Action<Probe>? TeleportProbeDestroyed;
    public void ActivateTeleportProbe(IProbeIgc probe)
    {
        if (probe is Probe p) TeleportProbeActivated?.Invoke(p);
    }
    public void DestroyTeleportProbe(IProbeIgc probe)
    {
        if (probe is Probe p) TeleportProbeDestroyed?.Invoke(p);
    }

    public Action<Probe>? ProbeCreated;
    /// <summary>The world-mission site implementation of
    /// <see cref="IIgcSite.ProbeCreatedEvent"/>: raise the
    /// <see cref="ProbeCreated"/> hook so the owning <see cref="Server"/> can
    /// broadcast a real <c>FM_S_EXPORT(26)</c>/<c>OT_probe</c>.</summary>
    public void ProbeCreatedEvent(Probe p) => ProbeCreated?.Invoke(p);

    /// <summary>
    /// P725 — optional hook the owning <see cref="Server"/> subscribes to receive
    /// every <see cref="IIgcSite.DroneChatEvent"/> the world missions raise when
    /// a drone/constructor emits an in-flight team-chatter line
    /// (<c>Ship.SendDroneChat</c>, the concrete-Ship analogue of native
    /// <c>GetIgcSite()->SendChat(this, CHAT_TEAM, ...)</c>,
    /// <c>shipIGC.cpp:1895-1901,2171,2199</c>). Null by default, matching the
    /// IIgcSite no-op — a headless host that has not installed a broadcaster
    /// behaves exactly as before. <see cref="Server"/> sets this once at boot;
    /// the delegate runs on the simulation thread (inside the mission tick that
    /// emitted the chatter), so it can reach <see cref="Server"/>'s sim-thread-
    /// owned peer map without a lock. The <see cref="Ship"/> (its
    /// <c>Mission</c>/<c>SideId</c>) plus the resolved <paramref name="sideId"/>
    /// and the native SoundID verbatim supply everything the team-chat broadcast
    /// (as the wire <c>VoiceOver</c>) needs.
    /// </summary>
    // Igc/shipIGC.h:2438: training overrides precede ordinary wingman acquisition.
    // Unbound on every ordinary multiplayer/skirmish/showcase host.
    internal Func<Ship, bool>? TrainingDefaultOrder;
    public bool HandlePickDefaultOrder(IShipIgc ship) =>
        TrainingDefaultOrder is { } choose && ship is Ship concrete && choose(concrete);

    public Action<Ship, short, short, string>? DroneChat;
    /// <summary>The world-mission site implementation of
    /// <see cref="IIgcSite.DroneChatEvent"/>: raise the <see cref="DroneChat"/>
    /// hook so the owning <see cref="Server"/> can broadcast the team chat.</summary>
    public void DroneChatEvent(Ship ship, short sideId, short soundId, string text)
    {
        ship.Mission?.Skills?.Record(sideId, soundId >= 0 ? ShowcaseSkill.Voice : ShowcaseSkill.Chat);
        DroneChat?.Invoke(ship, sideId, soundId, text);
    }

    /// <summary>
    /// Optional hook the owning <see cref="Server"/> subscribes to receive every
    /// <see cref="IIgcSite.ProbeDestroyedEvent"/> the missions raise from a
    /// probe's own expiry path (<c>Sim/Probe.cs</c> <c>OnUpdate</c>, alongside
    /// <c>sector.Remove(this)</c>). Null by default, matching the IIgcSite no-op.
    /// Delegate runs on the simulation thread (inside the sector tick that
    /// expired the probe), so it reaches the sim-thread-owned peer map without a
    /// lock. The <see cref="Probe"/> arg's <c>Id</c>, <c>Position</c> and
    /// <c>OwnerSector</c> supply the wire <c>FM_S_PROBE_DESTROYED(85)</c>. The
    /// destruction sibling of <see cref="ProbeCreated"/> — and of
    /// <see cref="MineDestroyed"/>.
    /// </summary>
    public Action<Probe>? ProbeDestroyed;
    /// <summary>The world-mission site implementation of
    /// <see cref="IIgcSite.ProbeDestroyedEvent"/>: raise the
    /// <see cref="ProbeDestroyed"/> hook so the owning <see cref="Server"/> can
    /// broadcast a real <c>FM_S_PROBE_DESTROYED(85)</c>.</summary>
    public void ProbeDestroyedEvent(Probe p) => ProbeDestroyed?.Invoke(p);

    /// <summary>
    /// P586 — optional hook the owning <see cref="Server"/> subscribes to
    /// receive every <see cref="IIgcSite.TreasureDestroyedEvent"/> the world
    /// missions raise from a treasure's own expiry path (<c>Sim/Treasure.cs</c>
    /// <c>OnUpdate</c>, alongside <c>sector.Remove(this)</c>). Null by default,
    /// matching the IIgcSite no-op. Delegate runs on the simulation thread
    /// (inside the sector tick that expired the treasure), so it reaches
    /// <see cref="Server"/>'s sim-thread-owned peer map without a lock. The
    /// <see cref="Treasure"/> arg's <c>Id</c> and <c>OwnerSector</c> supply the
    /// wire <c>FM_S_DESTROY_TREASURE(30)</c> — the same
    /// <see cref="Server.BroadcastTreasureDestroyed"/> the cash-pickup path
    /// uses (P123). The destruction sibling of <see cref="ProbeDestroyed"/>.
    /// </summary>
    public Action<Treasure>? TreasureDestroyed;
    public Action<Treasure>? TreasureGenerated;
    public void TreasureGeneratedEvent(Treasure t) => TreasureGenerated?.Invoke(t);
    /// <summary>The world-mission site implementation of
    /// <see cref="IIgcSite.TreasureDestroyedEvent"/>: raise the
    /// <see cref="TreasureDestroyed"/> hook so the owning <see cref="Server"/>
    /// can broadcast a real <c>FM_S_DESTROY_TREASURE(30)</c>.</summary>
    public void TreasureDestroyedEvent(Treasure t) => TreasureDestroyed?.Invoke(t);

    /// <summary>
    /// Optional hook the owning <see cref="Server"/> subscribes to receive every
    /// <see cref="IIgcSite.WarpBombEvent"/> the world missions raise when a live
    /// <see cref="Missile"/> hits a warp (<c>Sector.ResolveWarpBombTriggers</c>,
    /// P101). Null by default, matching the IIgcSite no-op. The delegate runs on
    /// the simulation thread (inside the sector tick that triggered the bomb), so
    /// it reaches the sim-thread-owned peer map without a lock. The concrete
    /// <see cref="ResolvedWarp"/> (its <c>Warp.WarpId</c>) and <see cref="Missile"/>
    /// (its <c>MissileType.ExpendableTypeId</c>) supply the wire
    /// <c>FM_S_WARP_BOMB(188)</c>. Unlike every prior ordnance hook
    /// (<c>MissileDestroyed</c>/<c>MineDestroyed</c>/<c>ProbeDestroyed</c> etc.,
    /// all same-side), this one must be broadcast to the WHOLE mission
    /// (<c>GetGroupRealSides()</c>, <c>FedSrv.CPP:12558</c>).
    /// </summary>
    public Action<ResolvedWarp, Missile>? WarpBomb;
    /// <summary>The world-mission site implementation of
    /// <see cref="IIgcSite.WarpBombEvent"/>: raise the <see cref="WarpBomb"/> hook
    /// so the owning <see cref="Server"/> can broadcast a real
    /// <c>FM_S_WARP_BOMB(188)</c>. Mirrors <see cref="HitWarpEvent"/>'s bridge
    /// shape (cast the marker interfaces to the concrete carriers; ignore a
    /// non-ResolvedWarp/non-Missile arg rather than fabricate).</summary>
    public void WarpBombEvent(IWarpIgc warp, IMissileIgc missile)
    {
        if (warp is not ResolvedWarp rw || missile is not Missile m) return;
        WarpBomb?.Invoke(rw, m);
    }

    /// <summary>NG1 — an aleph bomb went off at one mouth: bombed warp, the sector of
    /// this mouth, position, blast radius. See <see cref="IIgcSite.WarpBombExplodedEvent"/>.</summary>
    public Action<ResolvedWarp, Sector, Vector3, float>? WarpBombExploded;
    public void WarpBombExplodedEvent(ResolvedWarp bombed, Sector sector, Vector3 position, float blastRadius) =>
        WarpBombExploded?.Invoke(bombed, sector, position, blastRadius);

    /// <summary>NG1 — a gun round with blast power exploded: round, position, blast
    /// radius. See <see cref="IIgcSite.BlastRoundExplodedEvent"/>.</summary>
    public Action<Projectile, Vector3, float>? BlastRoundExploded;
    public void BlastRoundExplodedEvent(Projectile round, Vector3 position, float blastRadius) =>
        BlastRoundExploded?.Invoke(round, position, blastRadius);

    /// <summary>
    /// Optional hook the owning <see cref="Server"/> subscribes to receive every
    /// <c>KillAsteroidEvent</c> the world missions raise when a real combat hit
    /// crosses an asteroid's <see cref="Asteroid.Fraction"/> to zero
    /// (<c>Model.Sector.ResolveCombatCollisions</c>, P102). Null by default,
    /// matching the IIgcSite no-op. The delegate runs on the simulation thread
    /// (inside the sector tick that killed the rock), so it reaches the
    /// sim-thread-owned peer map without a lock. The concrete <see cref="Asteroid"/>
    /// (its <c>Data.AsteroidId</c> / <c>Data.Name</c>) and the <paramref name="explodeF"/>
    /// flag supply the wire <c>FM_S_ASTEROID_DESTROYED(86)</c> (explodeF=true for
    /// combat death). This broadcast goes to the WHOLE mission
    /// (<c>GetGroupRealSides()</c>, <c>FedSrv.CPP:12418</c>) — the same audience
    /// P101 settled for <c>WARP_BOMB</c>, not a same-side gate.
    /// </summary>
    public Action<Asteroid, bool>? AsteroidKilled;

    /// <summary>The world-mission site implementation of <c>KillAsteroidEvent</c>
    /// (the <c>(IAsteroidIgc, bool)</c> overload). Raises the
    /// <see cref="AsteroidKilled"/> hook so the owning <see cref="Server"/> can
    /// broadcast a real <c>FM_S_ASTEROID_DESTROYED(86)</c>. Mirrors
    /// <see cref="WarpBombEvent"/>'s bridge shape (cast the marker interface to
    /// the concrete carrier; ignore a non-Asteroid arg rather than fabricate).</summary>
    public void KillAsteroidEvent(IAsteroidIgc pasteroid, bool explodeF)
    {
        if (pasteroid is not Asteroid a) return;
        AsteroidKilled?.Invoke(a, explodeF);
        a.Sector?.RemoveAsteroid(a);
    }

    /// <summary>
    /// Optional hook the owning <see cref="Server"/> subscribes to receive every
    /// <c>KillStationEvent</c> the world missions raise when a real combat hit
    /// crosses a station's <see cref="Station.ArmorFraction"/> to zero
    /// (<c>Model.Sector.ResolveCombatCollisions</c>, P125 — the port of the
    /// native <c>pigc-&gt;KillStationEvent(...)</c> at <c>stationIGC.cpp:192</c>).
    /// Null by default, matching the IIgcSite no-op. The delegate runs on the
    /// simulation thread (inside the sector tick that destroyed the base), so it
    /// reaches the sim-thread-owned peer map without a lock. The concrete
    /// <see cref="Station"/> and the credited <see cref="Model"/> launcher (null
    /// when the round had no Ship launcher) supply the wire
    /// <c>FM_S_STATION_DESTROYED(59)</c> — <c>stationID</c> from the station,
    /// <c>launcher</c> from the launcher ship's id or NA (<c>FedSrv.CPP:12277-12278</c>).
    /// This broadcast goes to the WHOLE mission (<c>GetGroupRealSides()</c>,
    /// <c>FedSrv.CPP:12279</c>), and the host also answers with a VacateStation
    /// (eject every ship docked at the dead base, <c>fsmission.cpp:4783</c>).
    /// </summary>
    public Action<Station, Model?>? StationKilled;

    /// <summary>The world-mission site implementation of <c>KillStationEvent</c>
    /// (<c>stationIGC.cpp:192</c> → <c>FedSrvSiteBase::KillStationEvent</c>,
    /// <c>FedSrv.CPP:12237</c>). Raises the <see cref="StationKilled"/> hook so
    /// the owning <see cref="Server"/> can vacate docked ships and broadcast a
    /// real <c>FM_S_STATION_DESTROYED(59)</c>. Mirrors
    /// <see cref="KillAsteroidEvent"/>'s bridge shape (cast the marker interface
    /// to the concrete carrier; ignore a non-Station arg rather than fabricate;
    /// the launcher marker is cast to the concrete <see cref="Model"/> or null).</summary>
    public void KillStationEvent(IStationIgc station, IModelIgc launcher, float amount)
    {
        if (station is not Station s) return;
        // Native FedSrv/FedSrv.CPP:12382-12387: even an unseen destroyed station retires its source rock.
        if (s.ConsumedAsteroid is { } rock && s.Mission is { } mission)
            foreach (var sideId in s.StaleRockSides.ToArray())
                if (!s.SeenBySide(sideId))
                {
                    KillAsteroidEvent(rock.Data.AsteroidId, rock.Data.ClusterId, mission.Sides.Single(side => side.Id == sideId));
                    s.StaleRockSides.Remove(sideId);
                }
        StationKilled?.Invoke(s, launcher as Model);
    }

    /// <summary>
    /// Optional hook the owning <see cref="Server"/> subscribes to receive every
    /// <c>DamageStationEvent</c> the world missions raise when a real damaging hit
    /// reaches a station's <see cref="Station.ReceiveDamage"/>
    /// (<c>Model.Sector.ResolveCombatCollisions</c>, P451 — the port of the native
    /// <c>pigc-&gt;DamageStationEvent(...)</c> at <c>stationIGC.cpp:169</c>). Null by
    /// default, matching the IIgcSite no-op. The delegate runs on the simulation
    /// thread (inside the sector tick that took the hit), so it reaches the
    /// sim-thread-owned peer map without a lock. The concrete <see cref="Station"/>,
    /// the credited <see cref="Model"/> launcher, the raw <c>DamageTypeID</c>
    /// <paramref name="type"/> and the raw <paramref name="amount"/> (post
    /// experience-multiplier, <c>stationIGC.cpp:142-145</c>) supply everything the
    /// host's defensive alert needs: the pre-hit hull fraction (<c>FedSrv.CPP:12199</c>),
    /// the launcher's side and pilot name, the station's type voice ids
    /// (<c>UnderAttackSound</c>/<c>CriticalSound</c>), and the
    /// <c>c_dmgidNoWarn</c> gate (<c>FedSrv.CPP:12185</c>). The host sends at most
    /// one alert per station per 10 s to the DEFENDING side only.</summary>
    public Action<Station, Model?, byte, float>? StationDamaged;

    /// <summary>The world-mission site implementation of <c>DamageStationEvent</c>
    /// (<c>stationIGC.cpp:169</c> → <c>FedSrvSiteBase::DamageStationEvent</c>,
    /// <c>FedSrv.CPP:12183</c>). Raises the <see cref="StationDamaged"/> hook so the
    /// owning <see cref="Server"/> can send the defending team's under-attack /
    /// critically-damaged alert (and the same-side "Watch your fire" line). Mirrors
    /// <see cref="KillStationEvent"/>'s bridge shape (cast the marker interface to
    /// the concrete carrier; ignore a non-Station arg rather than fabricate).</summary>
    public void DamageStationEvent(IStationIgc station, IModelIgc launcher, byte type, float amount)
    {
        if (station is not Station s) return;
        StationDamaged?.Invoke(s, launcher as Model, type, amount);
    }

    /// <summary>
    /// Optional hook the owning <see cref="Server"/> subscribes to receive every
    /// <c>DamageShipEvent</c> the world missions raise when a real damaging hit
    /// reaches a ship's <see cref="Ship.ReceiveDamage"/>
    /// (<c>Model.Sector.ResolveCombatCollisions</c>, P751 — the port of the native
    /// <c>pigc-&gt;DamageShipEvent(...)</c> at <c>shipIGC.cpp:398</c> and
    /// <c>shipIGC.cpp:1312</c>). Null by default, matching the IIgcSite no-op.
    /// The delegate runs on the simulation thread (inside the sector tick that
    /// took the hit), so it reaches the sim-thread-owned peer map without a lock.
    /// The concrete <see cref="Ship"/>, the credited <see cref="Model"/> launcher,
    /// the raw <c>DamageTypeID</c> <paramref name="type"/> and the raw
    /// <paramref name="amount"/> supply everything the host's under-attack /
    /// friendly-fire alert needs. The host sends at most one alert per ship per
    /// 10 s.</summary>
    public Action<Ship, Model?, double, byte, float>? ShipDamaged;
    /// <summary>P1166 — hull loss for the infection meter; set only when a zombie game is configured.</summary>
    public Action<double, Ship, Model?, short, float>? HullDamaged;
    public void HullDamagedEvent(double now, Ship victim, Model? launcher, short weaponPartId, float hullLost)
        => HullDamaged?.Invoke(now, victim, launcher, weaponPartId, hullLost);
    public Action<Ship, Model?, HitSource, byte, float, double>? StrategyDamage;
    public bool StrategyDamageEnabled => StrategyDamage is not null;
    public void StrategyDamageEvent(Ship victim, Model? attacker, HitSource source, byte type, float raw, double removed)
        => StrategyDamage?.Invoke(victim, attacker, source, type, raw, removed);
    public Action<Ship>? StrategyInventory;
    public bool StrategyInventoryEnabled => StrategyInventory is not null;
    public void StrategyInventoryEvent(Ship ship) => StrategyInventory?.Invoke(ship);
    public Action<Ship, double, double>? StrategyOreSold;
    public void StrategyOreSoldEvent(Ship ship, double ore, long credits) => StrategyOreSold?.Invoke(ship, ore, credits);
    public Action<Side, long>? StrategyPayday;
    public bool StrategyEconomyEnabled => StrategyPayday is not null;
    public void StrategyPaydayEvent(Side side, long amount) => StrategyPayday?.Invoke(side, amount);


    /// <summary>The world-mission site implementation of <c>DamageShipEvent</c>
    /// (<c>shipIGC.cpp:398,1312</c> → <c>FedSrvSiteBase::DamageShipEvent</c>,
    /// FedSrv.CPP:12089-12178). Raises the <see cref="ShipDamaged"/> hook so the
    /// owning <see cref="Server"/> can send NPC under-attack warnings and the
    /// same-side/allied "Watch your fire" line. Mirrors
    /// <see cref="DamageStationEvent"/>'s bridge shape (cast the marker interface
    /// to the concrete carrier; ignore a non-Ship arg rather than fabricate).</summary>
    public void DamageShipEvent(double now, IShipIgc ship, IModelIgc? launcher, byte type, float amount, float leakage, Vector3 p1, Vector3 p2)
    {
        if (ship is not Ship sh) return;
        ShipDamaged?.Invoke(sh, launcher as Model, now, type, amount);
    }


    /// <summary>
    /// Optional hook the owning <see cref="Server"/> subscribes to receive every
    /// <c>CaptureStationEvent</c> the world missions raise when a hostile ship
    /// with a <c>c_habmBoard</c> hull docks an enemy station
    /// (<c>Model.Sector.ResolveDockCollisions</c>, P126 — the port of the native
    /// <c>FedSrvSiteBase::CaptureStationEvent</c> → <c>CFSShip::CaptureStation</c>,
    /// <c>FedSrv.CPP:13080-13084</c> / <c>fsship.cpp:577-641</c>). Null by
    /// default, matching the IIgcSite no-op. The delegate runs on the simulation
    /// thread (inside the sector tick that performed the capture) so it reaches
    /// the sim-thread-owned peer map without a lock. The concrete <see cref="Ship"/>
    /// capturer and the concrete <see cref="Station"/> are passed; the sector
    /// raises this seam <em>before</em> re-siding, so
    /// <see cref="Station.SideId"/> still holds the OLD owner when the handler
    /// reads <c>sidOld</c>. The native broadcast goes to the WHOLE mission
    /// (<c>GetGroupRealSides()</c>, <c>fsship.cpp:629</c>) — same audience as
    /// <see cref="StationKilled"/>'s STATION_DESTROYED. The sim-side capture
    /// state (fudge + re-side) is committed by the sector/station after this
    /// hook returns; only the broadcast belongs here.</summary>
    public Action<Ship, Station>? StationCaptured;

    /// <summary>The world-mission site implementation of <c>CaptureStationEvent</c>
    /// (<c>FedSrv.CPP:13080-13084</c> → <c>CFSShip::CaptureStation</c>). Raises
    /// the <see cref="StationCaptured"/> hook so the owning <see cref="Server"/>
    /// can broadcast a real <c>FM_S_STATION_CAPTURE(58)</c>. Mirrors
    /// <see cref="KillStationEvent"/>'s bridge shape (cast the marker interfaces
    /// to the concrete carriers; ignore a non-Ship / non-Station arg rather than
    /// fabricate).</summary>
    public void CaptureStationEvent(IShipIgc ship, IStationIgc station)
    {
        if (ship is not Ship sh) return;
        if (station is not Station s) return;
        StationCaptured?.Invoke(sh, s);
    }


    /// <summary>
    /// Optional hook the owning <see cref="Server"/> subscribes to receive every
    /// P191 <c>VictoryByStationsComputed</c> the world missions raise after a
    /// station capture/kill runs the conquest/territory recompute
    /// (<see cref="Allegiance.Core.Model.Mission.RecomputeConquestAndTerritory"/> — the port of
    /// <c>CFSMission::CheckForVictoryByStationKill</c>,
    /// <c>fsmission.cpp:3568-3710</c>). Null by default, matching the IIgcSite
    /// no-op. The delegate runs on the simulation thread (inside the sector tick
    /// that performed the capture/kill), so it reaches the sim-thread-owned peer
    /// map without a lock. <paramref name="mission"/> scopes the whole-mission
    /// GAME_STATE(155) broadcast and any P178 GameOver to the right mission on a
    /// multi-mission server; <paramref name="changed"/> is the native
    /// <c>bChange</c> gate deciding whether to broadcast at all; a non-null
    /// <paramref name="winner"/> is the side that crossed its win threshold.</summary>
    public Action<Allegiance.Core.Model.Mission, bool, Allegiance.Core.Model.Side?, Allegiance.Core.Model.StationVictory?>? VictoryByStationsComputedHook;

    /// <summary>The world-mission site implementation of
    /// <c>VictoryByStationsComputed</c> (IIgcSite, C#-only — no igc.h member).
    /// Raises the <see cref="VictoryByStationsComputedHook"/> hook so the owning
    /// <see cref="Server"/> can broadcast GAME_STATE(155) and declare the win.
    /// Mirrors <see cref="CaptureStationEvent"/>'s bridge shape (declared public
    /// so the hook and the site override live together; a class member shadows
    /// the interface default in dispatch).</summary>
    public void VictoryByStationsComputed(Allegiance.Core.Model.Mission mission, bool changed, Allegiance.Core.Model.Side? winner, Allegiance.Core.Model.StationVictory? victory = null) =>
        VictoryByStationsComputedHook?.Invoke(mission, changed, winner, victory);

    /// <summary>
    /// P455 — the site seam counterpart of the station-elimination win
    /// (<c>DeactivateSide</c>). The world mission raises
    /// <see cref="IIgcSite.SideLostRestartStation"/> after a side loses a
    /// restart-capable station to a kill or capture; the owning
    /// <see cref="Allegiance.Server.Server"/> consumes it to decide whether that
    /// was the side's LAST restart station and, if so, eliminate the side —
    /// native's station-elimination win (<c>fsmission.cpp:3698-3714</c>),
    /// then the win-by-inactive-sides game-over (<c>fsmission.cpp:5378-5419</c>).
    /// Runs on the simulation thread (inside the sector pass that performed the
    /// kill/capture), like <see cref="VictoryByStationsComputed"/>.</summary>
    public Action<Allegiance.Core.Model.Mission, short>? SideLostRestartStationHook;

    /// <summary>Raises the <see cref="SideLostRestartStationHook"/> hook so the
    /// owning <see cref="Allegiance.Server.Server"/> can act on a side losing a
    /// restart station.</summary>
    public void SideLostRestartStation(Allegiance.Core.Model.Mission mission, short sideId) =>
        SideLostRestartStationHook?.Invoke(mission, sideId);

    /// <summary>
    /// P302 — the site seam counterpart of
    /// <see cref="VictoryByStationsComputed"/> for the prosperity/artifact win
    /// conditions (<see cref="Allegiance.Core.Model.Mission.RecomputeProsperityAndArtifacts"/>):
    /// the world mission raises it after a team-money development completes or
    /// an artifact is secured; the owning <see cref="Allegiance.Server.Server"/>
    /// consumes it to broadcast GAME_STATE and declare the win via the P178 path.</summary>
    public Action<Allegiance.Core.Model.Mission, bool, Allegiance.Core.Model.Side?>? ProsperityArtifactComputedHook;

    /// <summary>Raises the <see cref="ProsperityArtifactComputedHook"/> hook so
    /// the owning <see cref="Allegiance.Server.Server"/> can act on a
    /// prosperity/artifact win.</summary>
    public void ProsperityArtifactComputed(Allegiance.Core.Model.Mission mission, bool changed, Allegiance.Core.Model.Side? winner) =>
        ProsperityArtifactComputedHook?.Invoke(mission, changed, winner);


    /// <summary>
    /// P303 — the site seam counterpart of
    /// <see cref="VictoryByStationsComputed"/> for the flags/kills win conditions
    /// (<see cref="Allegiance.Core.Model.Mission.RecomputeFlagsAndKills"/>): the
    /// world mission raises it after a captured enemy flag is secured or a side
    /// earns a credited kill; the owning <see cref="Allegiance.Server.Server"/>
    /// consumes it to broadcast GAME_STATE and declare the win via the P178 path.</summary>
    public Action<Allegiance.Core.Model.Mission, bool, Allegiance.Core.Model.Side?>? FlagsKillsComputedHook;

    /// <summary>Raises the <see cref="FlagsKillsComputedHook"/> hook so the
    /// owning <see cref="Allegiance.Server.Server"/> can act on a flags/kills
    /// win.</summary>
    public void FlagsKillsComputed(Allegiance.Core.Model.Mission mission, bool changed, Allegiance.Core.Model.Side? winner) =>
        FlagsKillsComputedHook?.Invoke(mission, changed, winner);


    /// <summary>
    /// Optional hook the owning <see cref="Server"/> subscribes to receive every
    /// <c>MineAsteroidEvent</c> the world missions raise on a mining tick (the
    /// P55 analogue of <see cref="Payday"/>). The args are the
    /// IIgcSite.MineAsteroidEvent parameters verbatim: the asteroid just drained
    /// and its new ore fraction (<c>asteroidigc.h:249</c>). The hook only signals —
    /// ore itself already travels wire-visible as <c>ServerShipUpdate</c> byte 45
    /// (<c>OreFraction = Ship.Ore/Ship.MineCapacity</c>), so there is no new wire
    /// message to broadcast; this seam is the "engine observed mining happened"
    /// callback the reference host would use to relay/score. Null by default,
    /// matching the IIgcSite no-op; a headless host that has not installed a
    /// handler behaves as before.
    /// </summary>
    public Action<IAsteroidIgc, float>? Mine;

    /// <summary>The world-mission site implementation of <c>MineAsteroidEvent</c>:
    /// raise the <see cref="Mine"/> hook so the owning <see cref="Server"/> can
    /// react to a simulated mining accrual. Joins <see cref="PaydayEvent"/> /
    /// <see cref="KillShipEvent"/> / <see cref="DockWithStationEvent"/> as the
    /// gameplay callbacks this host bridges out of the seam; everything else
    /// keeps the interface default. Declared public (not explicit interface) so
    /// the hook and the site override live together; a class member shadows the
    /// interface default in dispatch.</summary>
    public void MineAsteroidEvent(IAsteroidIgc pasteroid, float newOre) =>
        Mine?.Invoke(pasteroid, newOre);
    public void ReportNotable(string text) => Notable?.Invoke(text);

    /// <summary>The world-mission site implementation of <c>KillShipEvent</c>: raise the
    /// <see cref="ShipKilled"/> hook so the owning <see cref="Server"/> can turn a
    /// simulated death into a wire <c>FM_S_KILL_SHIP(105)</c> broadcast. This is
    /// the one IIgcSite callback this host cares about — everything else keeps
    /// the interface default (no economy, no other gameplay). Declared public
    /// (not explicit interface) so the hook and the site override live together;
    /// a class member shadows the interface default in dispatch.
    /// </summary>
    public void KillShipEvent(double now, IShipIgc ship, IModelIgc? launcher, float amount, Vector3 p1, Vector3 p2)
    {
        // B-13 — native FedSrvSiteBase::KillShipEvent re-derives the credited model
        // INSIDE the kill handler, before anything else, from the victim's damage
        // track's leading bucket (FedSrv.CPP:11644-11654):
        //     pdmglink = pdt->GetDamageBuckets()->first();
        //     if (pdmglink && pdmglink->data()->model()->GetMission() == pmission)
        //         pcredit = pdmglink->data()->model();
        // Ship.ReceiveDamage already pre-selects the same model for the deaths it
        // raises (shipIGC.cpp:1319-1331), but a death that bypasses ReceiveDamage —
        // the out-of-bounds hull drain (shipIGC.cpp:368-408, raised with a NULL
        // launcher) or the lifepod oxygen timer (shipIGC.cpp:361-363) — would
        // otherwise award NO killer, where native still credits the top damage
        // dealer. Only a parentless ship has a damage-track credit in native (the
        // block sits inside `pshipParent == NULL`), and the bucket's model must
        // belong to this mission.
        if (ship is Ship victim && victim.ParentShip is null
            && victim.DamageTrack is { } track
            && track.TopDealer is Ship topDealer
            && ReferenceEquals(topDealer.Mission, victim.Mission))
            launcher = topDealer;
        ShipKilled?.Invoke(now, ship, launcher, amount, p1, p2);
    }

    /// <summary>
    /// The world-mission site implementation of <c>DockWithStationEvent</c> —
    /// the actual dock <b>state transition</b>, ported from the skeleton of
    /// <c>FedSrvSiteBase::DockWithStationEvent</c>
    /// (<c>FedSrv.CPP:13087-13140</c>). Raised by the sector tick's dock pass
    /// (<see cref="Sector.ResolveDockCollisions"/>) on the sim thread when a
    /// ship arrives within the simplified dock radius of a friendly station.
    /// Sets the ship's <see cref="Ship.StationId"/>, which the existing
    /// per-tick <c>ShipStatus</c> assembly (<see cref="MakeOwnShipStatus"/>) now
    /// reads to populate the wire <c>StationID</c> and <c>State = c_ssDocked</c> —
    /// the whole wire-side change rides the already-implemented
    /// <c>FM_S_SHIP_STATUS(90)</c> broadcast (ShipStatus.cs:62,71,92,128). The
    /// <c>Server</c> needs no hook: it derives the status from the live
    /// <see cref="Ship"/> each broadcast, unlike <see cref="ShipKilled"/>/
    /// <see cref="ShipWarped"/>/<see cref="Payday"/> which broadcast
    /// side-channel events. Only friendly docking is handled — the native
    /// function's interleaved hostile-capture branch
    /// (<c>FedSrv.CPP:13100-13105</c>) is out of scope and absent, matching
    /// the sector pass's friendly-only gate. Returns the permission (true when
    /// docked); after the pass's gates it is effectively always true.
    /// </summary>
    public bool DockWithStationEvent(IShipIgc ship, IStationIgc station)
    {
        if (ship is not Ship sh)
        {
            Console.WriteLine("[dock] DockWithStationEvent with a non-Ship ship — ignored");
            return false;
        }
        if (station is not DockStation ds)
        {
            Console.WriteLine("[dock] DockWithStationEvent with a non-DockStation station — ignored");
            return false;
        }
        if (sh.StationId is not null)
        {
            // Already docked — the sector latch (Sector.ResolveDockCollisions
            // skips docked ships) should prevent this; honour it defensively.
            return true;
        }

        // P760 — route the actual station transition through ChangeStation so
        // launch repair, first-dock tech recovery, dock gates, and NPC upgrade
        // all flow through the native callback (FedSrv/FedSrv.CPP:13179-13311).
        if (!ChangeStation(sh, null, ds))
        {
            Console.WriteLine($"[dock] ship {sh.Id}: ChangeStation refused dock at station {ds.Station.StationId}");
            return false;
        }

        sh.StationId = ds.Station.StationId;

        // SIM-0666 (FedSrv.CPP:13172-13178) — the docked ship's children get the
        // station too: native loops GetChildShips() and calls SetStation(pstation)
        // on each, so a boarded gunner's station state follows its parent's dock.
        // The port's StationId is the whole dock latch (MakeOwnShipStatus reads it
        // for the turret-status row), so setting it here is the port's SetStation.
        foreach (var child in sh.ChildShips)
            child.StationId = ds.Station.StationId;

        // P767c — decide the resupply BEFORE the plan clear below: the
        // PlanTarget/PlanCommandId setters call DronePlanChanged(), which
        // clears the getting-ammo latch (Ship.DronePlanChanged, Ship.cs:7548).
        // The previous gate read sh.IsGettingAmmo AFTER that clear, so it was
        // always false — a latched wingman docked, undocked with 0 ammo and
        // re-tripped forever. Same gate condition as before: the docked
        // station's type must carry the reload ability (c_sabmReload).
        bool resupply = sh.IsNpc && sh.IsGettingAmmo &&
            sh.Sector?.StationRuntimes.FirstOrDefault(s => s.StationId == ds.Station.StationId)
                is { } resupplyStation &&
            resupplyStation.Type.HasCapability(DataStationTypeIGC.SabmReload);

        // P386 — an NPC's return-to-sell PlanTarget is never cleared anywhere
        // else in the codebase (grepped: zero `PlanTarget = null` outside
        // Ship.cs, and even those are decision-cycle locals, never an
        // arrival/consumption reset). Ship.cs:5999 gates the ENTIRE NPC
        // default-order re-decision — the mine-vs-sell cycle that sets
        // PlanTarget for the sell leg at Ship.cs:5137 — on `PlanTarget is
        // null`, so once a miner completes one sell trip its stale PlanTarget
        // ("go to the station I'm now sitting at") permanently stalls the
        // cycle: P381's auto-undock releases it, the already-arrived movement
        // code re-docks it, forever (undock -> instant redock, no warp, no
        // mine, no sell). This dock-arrival transition — the ONE "a ship has
        // just arrived and docked" point for every ship — is where the
        // just-consumed plan is dropped so the next tick re-decides.
        //
        // Cleared unconditionally: PlanTarget is exclusively NPC-produced
        // (Ship.cs:961-963), so it is a safe no-op for real player docks.
        // AcceptedTarget/AcceptedCommandId (the OTHER return-to-base slot,
        // promoted into PlanTarget at Ship.cs:6001-6004) get the same
        // treatment — a stale AcceptedTarget would re-promote into PlanTarget
        // on the very next tick and recreate the identical loop. MiningAsteroidTarget
        // needs no reset here: the sell leg's mutual exclusion (Ship.cs:5139)
        // already nulled it. All four use the existing "unset slot" convention
        // (OrderChange.CidNone default, Ship.cs:971).
        // P652: a repair retreat keeps its paused accepted order until the
        // native ten-second recheck resumes it after repair (shipIGC.cpp:1916-1930).
        if (!sh.IsRunningAway)
        {
            sh.PlanTarget = null;
            sh.PlanCommandId = Allegiance.Core.Wire.OrderChange.CidNone;
            sh.AcceptedTarget = null;
            sh.AcceptedCommandId = Allegiance.Core.Wire.OrderChange.CidNone;
        }
        if (sh.IsNpc)
        {
            var pcNote = $"[npc] ship {sh.Id} arrived at station {ds.Station.StationId} — {(sh.IsRunningAway ? "repair retreat order retained" : "PlanTarget/AcceptedTarget cleared, ready to re-decide next tick")}";
            Console.WriteLine(pcNote);
            ReportNotable(pcNote);                 // spectator event feed (same text as dockNote)
        }

        // P767 / SIM-0100 — the resupply EFFECT of the wingman getting-ammo
        // trip: a latched NPC wingman docking at a c_sabmReload station gets
        // its ammo pool refilled, so the trip actually ends resupplied.
        // Native timing: the offline client (the only mode that latches,
        // igc.h:4923) refills at dock — WinTrekClient::DockWithStationEvent ->
        // CstationIGC::RepairAndRefuel (trekigc.cpp:4124-4128,
        // stationIGC.cpp:480-497, c_sabmReload). The port's launch already
        // refills via ChangeStation -> RepairAndRefuel (FedSrv.CPP:13189,
        // ServerHost.cs ChangeStation, P760); this dock-time ammo set mirrors
        // the offline timing (ammo only, not fuel/packs).
        // Latch clear: the P386 plan clear above already ran
        // DronePlanChanged, which drops the latch + carrier slot — the same
        // effect as native's SetCommand(c_cmdPlan, NULL, c_cidNone) clearing
        // m_bGettingAmmo for a sub-player pilot (shipIGC.h:758-763). If the
        // dock lands while running away (the clear branch above is skipped),
        // the latch survives and the undocked clear-on-ammo pre-plot drops it
        // (shipIGC.cpp:1713-1720, Ship.OnUpdate). Either way the refill leaves
        // Ammo = MaxAmmo, so no Depleted zero-transition — no re-trip on the
        // next ticks; the P381 auto-launch undocks the wingman ~10 s later and
        // the normal decision loop then resumes its default order.
        if (resupply)
        {
            sh.Ammo = sh.HullType.MaxAmmo;
            Console.WriteLine($"[npc] ship {sh.Id} resupplied at reload station {ds.Station.StationId} — ammo {sh.Ammo}/{sh.HullType.MaxAmmo} (SIM-0100 getting-ammo trip)");
        }

        // P551: sell any carried ore at the dock transition — the port of the
        // native dock sale in IShipIGC::SetStation (shipIGC.h:441-449): when a
        // ship sets a station, `if ((m_fOre > 0.0f) &&
        // (s->GetStationType()->HasCapability(c_sabmUnload) && (GetSide() ==
        // s->GetSide())))` it pays the He3 sale (PaydayEvent, side, m_fOre *
        // c_fcidValueHe3 * GA[c_gaMiningYield]) and zeroes m_fOre. The sale is
        // therefore gated on the docked station type carrying c_sabmUnload AND
        // the ship docking at its OWN side's station (#ALLY comment: "Only
        // offload at your own bases"). (The previous port citation pointed at
        // shipIGC.cpp:1969-1990 — that is the separate NPC teleport-offload leg,
        // now implemented in Ship.TryTeleportUnload by P652; this is the
        // dock-sale gate.)
        // Reuse the established credit-then-report shape of Mission.Update's
        // payday pass (Mission.cs:298-300): credit the owning side's treasury,
        // then raise the seam so Server.OnPayday (Server.cs:1413) broadcasts
        // FM_S_PAYDAY(114) to the side's peers. Proceeds scale by the native
        // He3 value c_fcidValueHe3 (FloatConstants[8], default c_fValueHe3 =
        // 80, read from the loaded core) × the per-side attribute-scaled
        // c_gaMiningYield (Ship.EffectiveOreCreditPerUnit, P477/P528) — the
        // port of the native PaydayEvent He3 sale (shipIGC.cpp:1985-1988).
        if (sh.Ore > 0f)
        {
            DataStationTypeIGC? stationType = null;
            if (sh.Mission?.Core is { } core && core.StationTypes.TryGetValue(ds.Station.StationTypeId, out var st))
                stationType = st;
            bool canOffload = stationType is { } stt && stt.HasCapability(DataStationTypeIGC.SabmUnload);   // shipIGC.h:444
            bool ownSide = sh.SideId == ds.Station.SideId;                                                           // shipIGC.h:444

            var side = sh.Mission?.Sides.FirstOrDefault(s => s.Id == sh.SideId);
            if (side is null)
            {
                Console.WriteLine("[mine-sell] could not resolve the owning side to sell ore — skipped");
            }
            else if (!canOffload || !ownSide)
            {
                // P551 native gate (shipIGC.h:444): a non-Unload or enemy
                // station sells nothing — the ore is KEPT (native only zeroes
                // m_fOre inside the guarded branch). The old port sold here
                // unconditionally; NPCs happened to pick SabmUnload stations
                // (Ship.cs:5780), masking the gap.
                Console.WriteLine($"[mine-sell] ship {sh.Id} docked at station {ds.Station.StationId} (side {ds.Station.SideId}, unload={(canOffload ? "yes" : "no")}) — no ore sale (native gate shipIGC.h:444: c_sabmUnload && own side), {sh.Ore:F1} ore kept");
            }
            else
            {
                float proceeds = sh.Ore * sh.EffectiveOreCreditPerUnit();   // shipIGC.cpp:1987-1990 (× GA[c_gaMiningYield])
                StrategyOreSoldEvent(sh, sh.Ore, (long)proceeds);
                side.Money += (long)proceeds;              // credit treasury (conversion)
                PaydayEvent(side, proceeds);               // seam → host payout / FM_S_PAYDAY
                var sellNote = $"[mine-sell] ship {sh.Id} sold {sh.Ore:F1} ore at {sh.EffectiveOreCreditPerUnit():F0}/u = {proceeds:F1} credits to side {side.Id} — ore zeroed";
                Console.WriteLine(sellNote);
                ReportNotable(sellNote);                   // spectator event feed (same text)
                sh.Ore = 0f;
            }
        }

        var dockNote = $"[dock] ship {sh.Id} docked at station {ds.Station.StationId} '{ds.Station.Name}' (side {ds.Station.SideId}) in sector '{sh.Sector?.Name}' — next SHIP_STATUS(90) carries StationID + State=c_ssDocked";
        Console.WriteLine(dockNote);
        ReportNotable(dockNote);                            // spectator event feed (same text)
        // Signal the owning Server so it can send the FM_S_DOCKED(61) notify to
        // the docking peer — the wire trigger that makes the native client's
        // ship.GetStation() resolve (appmsg.cpp:1113). Mirrors how HitWarpEvent
        // raises ShipWarped for per-peer SET_CLUSTER routing (ServerHost.cs:279).
        sh.Mission?.Skills?.Record(sh.SideId, ShowcaseSkill.Dock);
        ShipDocked?.Invoke(sh, ds.Station.SideId);
        return true;
    }

    // ── P754b callback overrides — the native REAL rules ────────────────────
    // P754 added these overrides as bare `Action` hooks nobody subscribed to
    // that returned a constant. Native puts the real work and the real decision
    // inside each site method, so each override below now routes the port's
    // existing production logic (or the rule that logic enforces) and returns
    // its result. Native citations are per member.

    /// <summary>P754 — optional hook for <see cref="IIgcSite.TerminateModelEvent"/>
    /// (<c>src/Igc/modelIGC.cpp:55-61</c>). Raised by <c>Sector.Terminate(model)</c>
    /// (<c>src/Allegiance.Core/Model/Sector.cs</c>) — real termination only, so a
    /// sector move raises nothing (P754b).
    /// Native's server site does not override this (only <c>BaseClient</c> does,
    /// <c>clintlib.cpp:2812</c>), so a host that ignores it is faithful.</summary>
    public Action<Model>? ModelTerminated;
    public void TerminateModelEvent(IModelIgc model)
    {
        if (model is Model m) ModelTerminated?.Invoke(m);
    }

    /// <summary>P754 — optional hook for <see cref="IIgcSite.TerminateMissionEvent"/>
    /// (<c>src/Igc/missionigc.cpp:3082</c>). Raised as Server.Lobby rotates a
    /// mission out after game over, before peers are migrated.</summary>
    public Action<Mission>? MissionTerminated;
    public void TerminateMissionEvent(IMissionIgc pMission)
    {
        if (pMission is Mission m) MissionTerminated?.Invoke(m);
    }

    /// <summary>
    /// P851 — optional hook for <see cref="IIgcSite.SpotterCreditEvent"/>, the
    /// score half of native's spotting rules (<c>FedSrv.CPP:10952-10982</c>,
    /// <c>:11103-11111</c>). <see cref="Model.Sector.ResolveCrossSideVisibility"/>
    /// raises it on the false→true edge of a side's own scanner, having already
    /// applied every native gate (a human spotter, the 50 s high-value latch,
    /// the special-asteroid bit test); the owning <see cref="Server"/> books the
    /// credit on the spotter's <c>PlayerScore</c>.
    /// </summary>
    public Action<Ship, SpotCredit>? SpotterCredit;
    public void SpotterCreditEvent(IShipIgc spotter, SpotCredit credit)
    {
        if (spotter is Ship ship) SpotterCredit?.Invoke(ship, credit);
    }

    /// <summary>
    /// P754b — the production port of <c>FedSrvSiteBase::LandOnCarrierEvent</c>
    /// (<c>FedSrv.CPP:12814-13031</c>). The native body IS the landing (refill the
    /// lander's expendables, buy back the missing loadout parts, place it on a
    /// launch slot and broadcast RELAUNCH_SHIP) and its only return is <c>true</c>
    /// (<c>FedSrv.CPP:13029</c>). The owner wires <see cref="CarrierLanding"/> to
    /// <c>Server.PerformRelaunch</c> — the port's implementation of that body — so
    /// the landing is handled here, inside the callback, exactly as native handles
    /// it; the sector then treats it as consumed and queues no second detection.
    /// </summary>
    public Action<Ship, Ship, float>? CarrierLanding;
    public bool LandOnCarrierEvent(IShipIgc shipCarrier, IShipIgc ship, float tCollision)
    {
        if (shipCarrier is Ship carrier && ship is Ship lander)
            CarrierLanding?.Invoke(carrier, lander, tCollision);
        return true;                       // FedSrv.CPP:13029 — always handled
    }

    /// <summary>
    /// P754b — the production port of <c>FedSrvSiteBase::RescueShipEvent</c>
    /// (<c>FedSrv.CPP:13033-13076</c>). The native return value is
    /// <c>pstation ? DockWithStationEvent(pshipRescued, pstation) : false</c>
    /// (<c>FedSrv.CPP:13073-13075</c>): a rescue only succeeds when a friendly
    /// restart station can be found. The owning Server supplies that exact search
    /// through <see cref="RescueDestination"/> (its <c>FindFriendlyStation</c>, the
    /// port of the <c>FindTarget(... c_sabmRestart)</c> call at
    /// <c>FedSrv.CPP:13060-13064</c>), so the sector queues only rescues the
    /// production rule allows and <c>Server.PerformRescue</c> performs them with
    /// the same search. Unwired (a standalone host) keeps the native interface
    /// default: accepted.
    /// P780 — three callers now ask this: the P115 ship-pickup pass
    /// (<c>Sector.ResolveRescueEvents</c>, with a SHIP rescuer), the P301
    /// station pass (<c>ResolveStationRescueEvents</c>, NULL rescuer), and the
    /// P780 rescue-probe pass (<c>ResolveProbeRescueEvents</c>, NULL rescuer —
    /// a lifepod touching a c_eabmRescue/c_eabmRescueAny probe,
    /// shipIGC.cpp:899-907). All three need the same restart-station answer.
    /// </summary>
    public Func<Ship, bool>? RescueDestination;
    public bool RescueShipEvent(IShipIgc shipRescued, IShipIgc? shipRescuer)
        => shipRescued is not Ship rescuee || RescueDestination is null || RescueDestination(rescuee);

    /// <summary>
    /// P754b — the production port of the top of <c>FedSrvSiteBase::HitTreasureEvent</c>:
    /// the flag refusal gates (<c>FedSrv.CPP:13562-13568</c>). A ship already
    /// carrying a flag (<c>GetFlag() != NA</c>) may not take a second one, and a
    /// side may not pick up its own flag (<c>oid == ship-&gt;GetSide()-&gt;GetObjectID()</c>).
    /// False means refused: the sector does not queue the pickup and the treasure
    /// stays (native returns false before any side effect — no GAIN_FLAG, no
    /// destroy). Every accepted treasure is performed by
    /// <c>Server.PerformTreasurePickup</c> from the sector drain (the port's split
    /// of the remaining native body — cash/part/powerup/flag credit + wire — into
    /// the host).
    /// </summary>
    public bool HitTreasureEvent(double now, IShipIgc ship, ITreasureIgc treasure)
    {
        if (ship is not Ship sh || treasure is not Treasure t) return true;
        if (t.Code != TreasureCode.Flag) return true;
        // The flag's side is carried in the treasure's TreasureId (native
        // oid = treasure->GetTreasureID() IS the original side whose flag this
        // is, shipIGC.h:1349).
        if (sh.Flag is not null) return false;                       // FedSrv.CPP:13565
        if (sh.SideId == t.Data.TreasureId) return false;            // FedSrv.CPP:13565
        return true;
    }

    /// <summary>
    /// P754b — the production port of <c>FedSrvSiteBase::ContinueRipcord</c>
    /// (<c>FedSrv.CPP:13379-13437</c>): the flag/side/LtRipcord legality rule in
    /// <see cref="RipcordRules.AnchorStillLegal"/>. False aborts the ripcord — the
    /// sector clears the state and broadcasts RIPCORD_ABORTED, the native side
    /// effects at <c>FedSrv.CPP:13425-13435</c>.
    /// </summary>
    public bool ContinueRipcord(IShipIgc ship, IModelIgc? pmodel)
        => RipcordRules.AnchorStillLegal(ship, pmodel);

    /// <summary>
    /// P754b — the production port of <c>FedSrvSiteBase::UseRipcord</c>
    /// (<c>FedSrv.CPP:13440-13504</c>): the teleport itself. Native always returns
    /// <c>true</c> — the attempt is consumed, never retried when the anchor later
    /// regains energy (<c>FedSrv.CPP:13451-13460</c>) — so this returns true and
    /// the owner wires <see cref="RipcordUsed"/> to
    /// <c>Server.PerformRipcordTeleport</c>, which IS the port of that body
    /// (station Launch / ship energy cost + placement / cluster move / abort
    /// broadcast). The sector clears the ripcord state on true, exactly as
    /// <c>shipIGC.cpp:285-289</c> does.
    /// </summary>
    public Action<Ship, Model?>? RipcordUsed;
    public bool UseRipcord(IShipIgc ship, IModelIgc? pmodel)
    {
        if (ship is not Ship sh) return true;
        RipcordUsed?.Invoke(sh, pmodel as Model);
        return true;                       // FedSrv.CPP:13504 — always consumed
    }

    /// <summary>P754 — optional hook for <see cref="IIgcSite.FireMissile"/>
    /// (<c>src/Igc/igc.h:4868</c>; <c>src/Igc/magazineigc.cpp:118</c>). Raised
    /// by Ship.TryFireMissile after lock reset and before missile creation.
    /// The port has no mountable magazine model, so the IMagazineIgc argument
    /// is a sentinel marker carried from the caller.</summary>
    public Action<Ship, Model?, double, float>? MissileFired;
    public void FireMissile(IShipIgc pship, IMagazineIgc pmagazine, double timeFired, IModelIgc? pTarget, float lockFraction)
    {
        if (pship is Ship ship) MissileFired?.Invoke(ship, pTarget as Model, timeFired, lockFraction);
    }

    /// <summary>P777 — the exit RNG (<see cref="Core.Model.AlephExit"/> draws
    /// from it: pitch, yaw, roll, up offset, right offset, in native order).
    /// Native uses the process-global <c>rand()</c>; this seam lets tests and
    /// benchmark runs fix the seed (<c>ServerConfig.BenchmarkSeed</c>,
    /// <c>Server.Lifecycle.cs</c>). Accessed only on the simulation thread, so
    /// no synchronization is needed.</summary>
    internal Random WarpExitRandom { get; set; } = new();

    private static double MissionTime(Mission? mission) => mission?.LastUpdate ?? 0.0;

    /// <summary>
    /// The world-mission site implementation of <c>HitWarpEvent</c>
    /// (<c>igc.h:4862</c>) — the actual warp transit, ported from
    /// <c>CFSShip::HitWarp</c> (<c>fsship.cpp:71-137</c>). Called by the sector
    /// tick's proximity pass (<c>Sector.ResolveWarpCollisions</c>) on the sim
    /// thread when a ship's position enters a warp's collision volume. Performs
    /// the full native sequence adapted to this server's data model:
    /// reposition (orientation / position / velocity per the native formula),
    /// reassign <see cref="Ship.Sector"/>, move the model between the two
    /// sectors' model lists, then raise <see cref="ShipWarped"/> so the owning
    /// <see cref="Server"/> can refresh its per-peer <c>LiveShip</c> record and
    /// send a fresh <c>SET_CLUSTER</c>.
    /// </summary>
    /// <remarks>
    /// Faithfulness notes (this repo's honesty-about-simplifications style —
    /// every deviation is explicit):
    /// <list type="bullet">
    /// <item><b>Native wobble.</b> P777 restored the C++ exit randomisation.
    /// The exit frame starts as the destination warp's orientation
    /// (<c>fsship.cpp:90</c>; <c>Orientation o(dataWarp->forward)</c>,
    /// <c>warpIGC.cpp:44-46</c>), is pitched and yawed by
    /// <c>random(−error, error)</c> each (<c>fsship.cpp:113-114</c>) where
    /// <c>error = d/(r·r) + 0.125</c> over the <em>source</em> warp, scaled by
    /// <c>300/mass</c> above 300 kg (<c>fsship.cpp:96-111</c>), and the roll
    /// turn-rate is bumped by <c>random(π·0.5·error, π·1.5·error)</c>
    /// (<c>fsship.cpp:116-118</c>). All of it lives in
    /// <see cref="Core.Model.AlephExit"/>; a stationary ship
    /// (<c>speed2 == 0</c>, <c>fsship.cpp:94</c>) keeps the exact frame and
    /// gets no bump.</item>
    /// <item><b>Orientation from Forward only.</b> Native reads
    /// <c>pwarpDest->GetOrientation()</c> (<c>fsship.cpp:90</c>), built by the
    /// single-argument <c>Orientation::Set(forward)</c>
    /// (<c>orientation.cpp:314-356</c>). The port now does the same
    /// (<see cref="Orientation.Set(Vector3)"/>); the earlier port-only
    /// world-up roll is gone. Not modelled: native's aleph spin about
    /// <c>dataWarp->rotation</c> (<c>warpIGC.cpp:47</c>,
    /// <c>modelIGC.cpp:85-100</c>), so the base frame is the t = 0 one.</item>
    /// <item><b>Mass-limit gate.</b> Native blocks overweight ships
    /// (<c>fsship.cpp:77</c>, <c>pwarp->MassLimit()</c>). <c>DataWarpIGC</c>
    /// now carries a runtime <see cref="DataWarpIGC.MassLimit"/> defaulting to
    /// <c>-1</c> (unlimited). The gate is applied exactly as native: pass if
    /// ship mass ≤ limit, or the ship is an NPC whose limit is positive, or the
    /// limit is negative.</item>
    /// <item><b>Warp-state handshake.</b> Native player ships enter
    /// <c>warpNoUpdate</c> on transit and only re-arm to <c>warpReady</c> after
    /// an accepted ship update and a 2 s fudge (<c>fsship.cpp:81,1185-1191</c>).
    /// This port mirrors that via <see cref="Ship.PlayerWarpState"/>.</item>
    /// <item><b>Loaded exit-speed bonus.</b> See <c>c_fcidExitWarpSpeed</c> (slot 3, fsship.cpp:126).</item>
    /// <item><b>Reverse is in place.</b> <c>Ship.Orientation</c> is a get-only,
    /// mutable class; <c>Orientation.Set</c> mutates it in place, so the ship
    /// keeps its identity (fine — a ship is uniquely owned here).</item>
    /// </list>
    /// Dangling edges (no destination sector / no partner warp) and dead ships
    /// are reported-not-fabricated: no transit occurs.
    /// </remarks>
    public void HitWarpEvent(IShipIgc ship, IWarpIgc warp)
    {
        if (ship is not Ship sh || warp is not ResolvedWarp rw) return;
        var destSector = rw.Destination;
        var partner = rw.Partner();
        if (destSector is null || partner is null || sh.Dead)
        {
            Console.WriteLine($"[warp] transit refused: {sh.Id} vs warp {rw.Warp.WarpId} " +
                              (destSector is null ? "(destination unresolved)" : partner is null ? "(no partner warp)" : "(ship dead)"));
            return;
        }
        var oldSector = sh.Sector;
        if (oldSector is null)
        {
            Console.WriteLine($"[warp] transit refused: ship {sh.Id} has no source sector");
            return;
        }

        // Native fsship.cpp:74: the site callback itself also refuses players
        // awaiting accepted updates, including direct/scripted callback callers.
        if (!sh.WarpReady) return;

        // P760 — Andon aleph mass limit (fsship.cpp:77).
        float massLimit = rw.Warp.MassLimit;
        bool massOk = sh.Mass <= massLimit
                      || massLimit < 0f
                      || (sh.IsNpc && massLimit > 0f);
        if (!massOk)
        {
            Console.WriteLine($"[warp] transit refused: ship {sh.Id} mass {sh.Mass:F1} exceeds warp {rw.Warp.WarpId} limit {massLimit:F1}");
            return;
        }

        // 1-3. The native exit: base frame Orientation(destWarp.Forward)
        //      (fsship.cpp:90; warpIGC.cpp:45), random pitch/yaw and roll bump
        //      from the error over the SOURCE warp (fsship.cpp:96-118),
        //      velocity along the perturbed backward (fsship.cpp:123-127) and
        //      the up/right/backward position offset (fsship.cpp:129-132).
        //      P777 extracted the formula into AlephExit; the orchestration
        //      (gates, sector move, events) stays here.
        float[] fwdSrc = partner.Warp.Forward is { Length: 3 } f ? f : new[] { 0f, 0f, -1f };
        var destForward = new Vector3(fwdSrc[0], fwdSrc[1], fwdSrc[2]);
        var srcPos = rw.Warp.Position is { Length: 3 } sp
            ? new Vector3(sp[0], sp[1], sp[2])
            : Vector3.Zero;
        var destPos = partner.Warp.Position is { Length: 3 } p
            ? new Vector3(p[0], p[1], p[2])
            : Vector3.Zero;
        float shipRadius = 0.5f * sh.HullType.Length;
        var exit = AlephExit.Apply(
            sh.Orientation,
            srcPos, rw.Warp.Radius,
            destPos, destForward,
            sh.Position, sh.Velocity, sh.Mass, shipRadius,
            sh.Mission!.Core.Constants.FloatConstants[3], WarpExitRandom);
        sh.Position = exit.Position;
        sh.Velocity = exit.Velocity;

        // fsship.cpp:116-118 — roll rate only, added to the current rate. Not
        // clamped here: the wire clamps to ±2π (CompactTurnRates,
        // Wire/Compact/Quant.cs:43-53).
        sh.SetTurnRate(ControlData.AxisRoll,
                       sh.TurnRates[ControlData.AxisRoll] + exit.RollRateDelta);

        // P591b — record the warp the ship emerged at (the destination-side
        // partner) so the re-entry guard (Sector.ResolveWarpCollisions) refuses
        // to let it bounce straight back out through the very aleph it just
        // arrived via until it has cleared the transit volume (the measured
        // mine-layer ping-pong; native fsship.cpp:71-137). Cleared by the guard.
        sh.LastArrivalWarpId = partner.Warp.WarpId;

        // P406/P776/P777 — the exit is (shipRadius+5) behind the ship along the
        // perturbed backward, plus up/right jitter (fsship.cpp:129-132). That
        // lands it OUTSIDE the cone for NEAR-CENTRE hits (worst clearance ≈ 3.1 u
        // at r = 50 to 3.8 u at r = 5, measured). Off-centre hits can leave the hull
        // touching the cone — natively too (P777 measured; see the report).
        // Players are covered by the NoUpdate handshake
        // (fsship.cpp:79-82,1185-1191); native NPCs have neither a handshake nor a
        // cooldown — P857 removes the port's NPC cooldown/latch (Sector.ResolveAlephShip),
        // matching native where the cruise-speed transit + exit push (P591c) clears the cone.

        // 4. Sector reassignment — the whole point (C++ GetIGCShip()->SetCluster,
        //    fsship.cpp:134): move the model between the two sectors' lists and
        //    update Ship.Sector so every consumer (BroadcastShipStates,
        //    BroadcastKillShip, SelectChatTargets.AllSector, MakeOwnShipStatus)
        //    reads the new sector.
        oldSector.Remove(sh);
        destSector.Add(sh);
        sh.Sector = destSector;
        // Native shipIGC.h:235-242 rebases the model clock to the destination
        // cluster and stops its guns. A destination updated later this tick
        // must integrate the exit motion before testing its collision sweep.
        sh.InitClock(destSector.LastUpdate);
        sh.StateM &= ~ShipControlState.WeaponsMask;

        // P760 — native warp-state handshake (fsship.cpp:81,1185-1191).
        // Player ships enter NoUpdate immediately; NPCs stay Ready.
        if (!sh.IsNpc)
            sh.PlayerWarpState = WarpState.NoUpdate;
        sh.LastWarpTime = MissionTime(sh.Mission);

        var warpNote = $"[warp] ship {sh.Id} crossed from '{oldSector.Name}' ({oldSector.Id}) " +
                       $"to '{destSector.Name}' ({destSector.Id}) via warp {rw.Warp.WarpId}";
        Console.WriteLine($"{warpNote} t={MissionTime(sh.Mission):F3}");   // sim time: lets rig logs time aleph reversals
        ReportNotable(warpNote);                            // spectator event feed (same text)
        sh.Mission?.Skills?.Record(sh.SideId, ShowcaseSkill.Warp);
        ShipWarped?.Invoke(sh, oldSector, destSector);
        ChangeCluster(sh, oldSector, destSector);
    }

    /// <summary>The world-mission site implementation of <c>ChangeCluster</c>
    /// (<c>igc.h:4879</c>; <c>FedSrv/FedSrv.CPP:13513-13528</c>). Only when a
    /// ship moves from one real cluster to another do we announce its exit with
    /// <c>SDR_LEFTSECTOR</c>; dock, death, and leave transitions carry their own
    /// <c>SHIP_DELETE</c> reasons and do not pass through here.</summary>
    public void ChangeCluster(IShipIgc pship, IClusterIgc pclusterOld, IClusterIgc pclusterNew)
    {
        if (pship is not Ship ship) return;
        if (pclusterOld is not Sector oldSector || pclusterNew is not Sector newSector) return;
        if (oldSector == newSector) return;
        ShipChangedCluster?.Invoke(ship, oldSector, newSector);
    }

    /// <summary>The world-mission site implementation of <c>ChangeStation</c>
    /// (<c>igc.h:4876</c>; <c>FedSrv/FedSrv.CPP:13179-13311</c>). Returns
    /// <c>true</c> when the transition is allowed to complete.
    /// <list type="bullet">
    /// <item><b>Launch (<paramref name="pstationNew"/> == null):</b> repairs and
    /// refuels the ship from the old station, matching native's launch branch
    /// (<c>FedSrv.CPP:13189-13191</c>).</item>
    /// <item><b>First dock at own side:</b> applies tech recovery from the ship's
    /// parts (<c>FedSrv.CPP:13195-13218</c>) and sends <c>GAIN_FLAG</c> notices
    /// for newly secured development techs.</item>
    /// <item><b>Dock gates:</b> refuses a lifepod docking at an enemy station and
    /// refuses a ship with turrets docking at a non-own station
    /// (<c>FedSrv.CPP:13233-13238</c>).</item>
    /// <item><b>NPC upgrade:</b> calls <see cref="UpgradeNpcShipAtStation"/> when
    /// an NPC docks (<c>FedSrv.CPP:13240</c>). Allied rearm/relaunch
    /// (<c>FedSrv.CPP:13242+</c>) remains out of scope and is not claimed.</item>
    /// </list>
    /// </summary>
    public bool ChangeStation(IShipIgc pship, IStationIgc? pstationOld, IStationIgc? pstationNew)
    {
        if (pship is not Ship ship) return false;
        var oldStation = (pstationOld as DockStation)?.Station;
        var newStation = (pstationNew as DockStation)?.Station;

        if (pstationNew is null)
        {
            // Launch branch: native ChangeStation calls RepairAndRefuel then Launch
            // (FedSrv.CPP:13189-13191), gated on STAGE_STARTED and not a turret.
            if (ship.Mission?.Stage != MissionStage.Started || ship.ParentShip is not null)
                return false;
            if (oldStation is { } oldSt && ship.Mission?.Core.StationTypes.TryGetValue(oldSt.StationTypeId, out var stType) == true)
                ship.RepairAndRefuel(stType);
            return true;
        }

        if (newStation is null)
            return false;

        var station = newStation.Value;
        var side = ship.Mission?.Sides.FirstOrDefault(s => s.Id == ship.SideId);

        // First dock at own side: tech recovery (FedSrv.CPP:13195-13218).
        if (pstationOld is null && station.SideId == ship.SideId && side is not null)
        {
            var ttbm = TechTreeBitMask.Empty;
            // P1140 C-05 — native walks pship->GetParts() (FedSrv.CPP:13201-13205),
            // which INCLUDES cargo-mounted parts (a cargo part is an ordinary
            // m_parts member at a negative mount — magazineigc.cpp:65-88 AddPart);
            // a part the ship merely CARRIES in its hold still hands its effect
            // techs to the side on first dock. The port keeps cargo in a separate
            // CargoHold array, so concatenate it into the walk.
            foreach (var part in ship.Parts.Concat(ship.CargoHold.OfType<MountedPart>()))
            {
                var effectTechs = TechTreeBitMask.FromBytes(part.Type.TtbmEffects);
                ttbm = ttbm.Or(effectTechs);
                if (!effectTechs.IsSubsetOf(side.DevelopmentTechs))
                {
                    // P760 — GAIN_FLAG notice: ship secured new tech by docking.
                    GainFlagSent?.Invoke(ship, new GainFlag
                    {
                        SideidFlag = -1,
                        ShipidRecipient = ship.Id,
                        BIsTreasureDocked = true,
                        ParttypeidDocked = part.Type.PartId,
                    });
                }
            }
            if (!ttbm.IsSubsetOf(side.DevelopmentTechs))
            {
                side.DevelopmentTechs = side.DevelopmentTechs.Or(ttbm);
                TechsRecovered?.Invoke(ship);
            }
        }

        // Dock gates (FedSrv.CPP:13233-13238). Native's UpgradeShip call sits
        // AFTER this gate if/else (FedSrv.CPP:13240), so a refused NPC dock is
        // still upgraded — the gates only skip the Dock body itself.
        // SIM-0667 — a lifepod at an ALLIED station is the branch's own case
        // (FedSrv.CPP:13264-13300): native skips the Dock there too, then the
        // allied branch re-homes the pod at its OWN base within the same event.
        // The port accepts the latch so the redirect can run in OnShipDocked —
        // before any wire notify — so the net observable state is native's.
        bool alliedDock = station.SideId != ship.SideId
            && ship.Mission is { } allyProbe
            && allyProbe.AreSidesFriendly(station.SideId, ship.SideId);
        bool docked = true;
        if (ship.HullType.HasCapability(DataHullTypeIGC.HabmLifepod) && station.SideId != ship.SideId)
        {
            if (alliedDock)
            {
                Console.WriteLine($"[changestation] ship {ship.Id}: lifepod docked at ALLIED station {station.StationId} — re-home redirect (FedSrv.CPP:13264-13300)");
            }
            else
            {
                Console.WriteLine($"[changestation] ship {ship.Id}: lifepod dock at enemy station {station.StationId} refused");
                docked = false;
            }
        }
        else if (station.SideId != ship.SideId && (ship.ChildShips.Count > 0 || ship.ParentShip is not null))
        {
            Console.WriteLine($"[changestation] ship {ship.Id}: dock with turrets at non-own station {station.StationId} refused");
            docked = false;
        }

        // NPC upgrade on every dock — refused ones included (FedSrv.CPP:13240).
        if (ship.IsNpc)
            UpgradeNpcShipAtStation(ship, station);

        // SIM-0662/0667 — the #ALLY allied-base branch (FedSrv.CPP:13242-13310):
        // a PLAYER docked at an ALLIED side's station (AlliedSides, same group)
        // is rearmed and relaunched at once; a lifepod is instead deleted from
        // the allied base and re-homed (with its last hull) at its own side's
        // station. Native gate (FedSrv.CPP:13244): IsPlayer && station side !=
        // own side && own side AlliedSides(station side). The body runs through
        // the Server hooks below because the restock/relaunch half is the
        // Server's dock machinery (RestockOnDock/UndockShipState); the dock
        // itself has already been accepted above, exactly like native's
        // pfsShip->Dock(pstationNew) at :13241 before the branch. A turret
        // (ParentShip != null) and a parent with children (:13291-13299) take
        // neither leg — children stay docked.
        if (!ship.IsNpc && alliedDock)
        {
            if (ship.ParentShip is null && ship.HullType.HasCapability(DataHullTypeIGC.HabmLifepod))
                AlliedLifepodDocked?.Invoke(ship, station);
            else if (ship.ParentShip is null)
            {
                Console.WriteLine($"[changestation] ship {ship.Id}: docked at ALLIED station {station.StationId} — AlliedRearm relaunch (FedSrv.CPP:13301-13308)");
                AlliedDockRearm?.Invoke(ship, station);
            }
        }

        return docked;
    }

    /// <summary>SIM-0662/0667 — raised from <see cref="ChangeStation"/>'s
    /// #ALLY allied-base branch (<c>FedSrv.CPP:13242-13310</c>) when a PLAYER
    /// (non-NPC, non-pod, non-turret) docks at an ALLIED side's station. The
    /// Server's handler performs native <c>AlliedRearm(pship, true)</c>'s launch
    /// leg: the restock (its RefillPart + desired-loadout body is the port's
    /// <c>RestockOnDock</c>, run by <c>OnShipDocked</c>), the
    /// <c>BUY_LOADOUT_ACK</c> with <c>fLaunch = true</c> (FedSrv.CPP:12776-12782)
    /// and ship+children <c>SetStation(NULL)</c> (FedSrv.CPP:12800-12810).
    /// Raised after the dock gates but before the dock latches on the Server
    /// side, so the handler defers the launch until <c>OnShipDocked</c>.</summary>
    public Action<Ship, DataStationIGC>? AlliedDockRearm;

    /// <summary>SIM-0667 — raised from <see cref="ChangeStation"/>'s #ALLY
    /// allied-base branch when a PLAYER LIFEPOD docks at an allied station
    /// (<c>FedSrv.CPP:13264-13300</c>): the pod cannot stay there — the Server's
    /// handler deletes it from the allied base (SHIP_DELETE SDR_DOCKED to the
    /// whole mission) and re-homes it, hull-swapped to a buyable hull, docked at
    /// its own side's restart station.</summary>
    public Action<Ship, DataStationIGC>? AlliedLifepodDocked;

    /// <summary>The world-mission site implementation of <c>CommandChangedEvent</c>
    /// (<c>igc.h:4882</c>; <c>FedSrv/FedSrv.CPP:13699-13732</c>). Builds an
    /// <c>FM_CS_ORDER_CHANGE(93)</c> message and forwards it:
    /// <list type="bullet">
    /// <item><c>c_cmdAccepted</c>: to the ship's side group, guaranteed.</item>
    /// <item><c>c_cmdCurrent</c>: to the sector-flying group only when the pilot
    /// is a player flying in a cluster and using an area-effect weapon,
    /// not guaranteed.</item>
    /// </list>
    /// </summary>
    public void CommandChangedEvent(short i, IShipIgc pship, IModelIgc? ptarget, short cid)
    {
        if (pship is not Ship ship) return;
        if (i != OrderChange.CmdAccepted && i != OrderChange.CmdCurrent) return;

        bool current = i == OrderChange.CmdCurrent;
        if (current)
        {
            if (ship.IsNpc || ship.Sector is null || !ship.IsUsingAreaOfEffectWeapon)
                return;
        }

        var targetModel = ptarget as Model;
        var oc = new OrderChange
        {
            Command = i,
            ShipID = ship.Id,
            CommandId = cid,
            ObjectType = targetModel is null ? (IgcObjectType)(-1) : EquipmentTarget.TypeOf(targetModel),
            ObjectID = targetModel?.Id ?? -1,
        };
        CommandChanged?.Invoke(ship, ship.Sector, oc, !current);
    }

    /// <summary>P760 — optional hook raised when a ship recovers tech by docking
    /// at an own-side station (<c>FedSrv.CPP:13218</c>). The server wires this to
    /// a score/achievement callback; the default is no-op.</summary>
    public Action<Ship>? TechsRecovered;

    /// <summary>P760 — optional hook the owning <see cref="Server"/> subscribes to
    /// receive every <c>GAIN_FLAG</c> notice that must be sent to the docking
    /// ship's side group (<c>FedSrv.CPP:13205-13212</c>). The site builds the
    /// message; the server routes it to the correct peers.</summary>
    public Action<Ship, GainFlag>? GainFlagSent;

    /// <summary>P760 — the port of <c>FedSrvSiteBase::UpgradeShip</c>
    /// (<c>FedSrv.CPP:11554-11639</c>). Upgrades the hull to its buyable
    /// successor; when the hull changes, native nukes all the parts, swaps the
    /// hull and BUYS A DEFAULT LOADOUT: for every preferred part type of the
    /// new hull (<c>GetPreferredPartTypes</c>, <c>FedSrv.CPP:11584</c>) that the
    /// station <c>CanBuy</c> (<c>:11586</c>), it mounts the part's buyable
    /// successor (<c>GetSuccessor</c>, <c>:11589</c>) on EVERY free mount —
    /// <c>GetMaxWeapons()</c> sockets for a weapon, 1 for anything else
    /// (<c>:11592-11600</c>), ignoring price (it is included in the drone's
    /// cost). Same-hull docks keep the per-part successor walk and the cargo
    /// purge (<c>:11606-11635</c>). Runs even when the dock gates refused the
    /// dock — native calls it after the gate if/else, unconditionally for NPCs
    /// (<c>FedSrv.CPP:13240</c>).</summary>
    private void UpgradeNpcShipAtStation(Ship ship, DataStationIGC station)
    {
        if (ship.Mission?.Core is not { } core) return;
        var side = ship.Mission.Sides.FirstOrDefault(s => s.Id == ship.SideId);
        if (side is null) return;

        var stationLocal = core.StationTypes.GetValueOrDefault(station.StationTypeId);
        byte[]? stationLocalTechs = stationLocal.TtbmLocal;
        var newHull = SuccessorUpgrade.HullSuccessor(core, ship.HullType, stationLocalTechs, side.DevelopmentTechs);
        if (newHull.HullId != ship.HullType.HullId)
        {
            // Hull changed: nuke all the parts and change hull (FedSrv.CPP:11572-11581).
            ship.ClearLoadout();
            ship.ChangeHull(newHull);
            BuyPreferredLoadout(ship, newHull, stationLocalTechs, side.DevelopmentTechs);
        }
        else
        {
            // Same hull: upgrade mounted parts and remove cargo.
            var parts = ship.Parts.ToArray();
            foreach (var part in parts)
            {
                if (part.MountId < 0)
                {
                    ship.TryRemoveCargoPart(part.MountId, out _);
                    continue;
                }
                var successor = SuccessorUpgrade.PartSuccessor(core, part.Type, stationLocalTechs, side.DevelopmentTechs);
                if (successor.PartId != part.Type.PartId && ship.HullType.CanMountPart(successor, part.MountId))
                {
                    if (ship.TryRemovePart(part.EquipmentType, (byte)part.MountId, out _))
                        ship.MountPart(successor, part.Amount, (byte)part.MountId, ExpandedPartData.FullyMounted, part.FreeSpawn);
                }
            }
        }
    }

    /// <summary>SIM-0636 — the port of <c>FedSrvSiteBase::UpgradeDrones</c>
    /// (<c>FedSrv.CPP:11234-11257</c>): iterate every station owned by
    /// <paramref name="pside"/> and upgrade every NON-PLAYER ship docked there
    /// (<c>!pfsship-&gt;IsPlayer()</c> → <c>UpgradeShip(pship, pstation)</c>,
    /// FedSrv.CPP:11251-11253). Native raises it EAGERLY on a side tech change
    /// (<c>SideDevelopmentTechChange</c> tail, FedSrv.CPP:11312) and on a station
    /// build (<c>BuildStation</c>, FedSrv.CPP:11507) — the dock-time upgrade in
    /// <see cref="ChangeStation"/> is the separate NPC-dock call (FedSrv.CPP:13240),
    /// and this method is its tech-change/build counterpart.</summary>
    public void UpgradeDrones(ISideIgc pside)
    {
        if (pside is not Side side || side.Mission is not { } mission) return;
        int upgraded = 0;
        foreach (var sector in mission.Sectors)
            foreach (var stationRuntime in sector.StationRuntimes)
            {
                if (stationRuntime.SideId != side.Id || stationRuntime.Dead) continue;
                foreach (var ship in sector.Models.OfType<Ship>())
                    if (ship.StationId == stationRuntime.StationId && ship.IsNpc)
                    {
                        UpgradeNpcShipAtStation(ship, stationRuntime.Data);
                        upgraded++;
                    }
            }
        if (upgraded > 0)
            Console.WriteLine($"[upgradedrones] side {side.Id}: upgraded {upgraded} docked NPC ship(s) (FedSrv.CPP:11234-11257)");
    }

    /// <summary>P760b — the "buy a default loadout" half of native
    /// <c>UpgradeShip</c>'s hull-change branch (<c>FedSrv.CPP:11583-11602</c>):
    /// walk the hull's preferred part types; a part the station cannot buy is
    /// skipped (<c>CanBuy</c>, stationIGC.h:383-391 — required techs covered by
    /// station-local ∪ side techs); a buyable one is upgraded to its successor
    /// and mounted on every free mount that accepts it (weapons into all
    /// <c>MaxWeapons</c> hardpoints, everything else into socket 0).
    /// Price is ignored (native comment: included in the cost of the drone).
    /// Mirrors the client shop's <c>DefaultLoadoutFor</c> (ShopModel.cs:612)
    /// with the server's successor resolution.</summary>
    private static void BuyPreferredLoadout(
        Ship ship, DataHullTypeIGC hull, byte[]? stationLocalTechs, TechTreeBitMask sideTechs)
    {
        if (ship.Mission?.Core is not { } core) return;
        foreach (var rawPartId in hull.PreferredPartsTypes)
        {
            if (rawPartId == -1) break;                     // NA terminates the list
            if (!core.PartTypes.TryGetValue(rawPartId, out var ppt)
                && !core.TryBuildExpendableLauncher(rawPartId, out ppt)) continue;
            // pstation->CanBuy(ppt) (stationIGC.h:383-391).
            if (!TechTreeBitMask.RequiredTechsBuyable(ppt.TtbmRequired, stationLocalTechs, sideTechs)) continue;
            var mounted = SuccessorUpgrade.PartSuccessor(core, ppt, stationLocalTechs, sideTechs);
            var et = mounted.EquipmentType;
            int mountMax = et == EquipmentType.Weapon ? hull.MaxWeapons : 1;
            for (int i = 0; i < mountMax; i++)
            {
                // GetMountedPart(et, i) == NULL && pht->CanMount(ppt, i)
                if (ship.Parts.Any(p => p.EquipmentType == et && p.MountId == i)) continue;
                if (!hull.CanMountPart(mounted, i)) continue;
                ship.MountPart(mounted, 0x7fff, (byte)i, ExpandedPartData.FullyMounted);
            }
        }
    }

    /// <summary>P172 — optional hook the owning <see cref="Server"/> subscribes to
    /// receive an <b>NPC</b>-initiated ripcord routed through the IIgcSite seam
    /// (native <c>pigc->RequestRipcord(this, pclusterTarget)</c>,
    /// <c>shipIGC.cpp:4161</c>, <c>igc.h:4865</c>). The ripper is the concrete
    /// <see cref="Ship"/> and the target the concrete <see cref="Sector"/>
    /// (concrete-model pattern, like <see cref="ProjectileCreated"/> — the empty
    /// markers carry no members). No-op default via the absent hook, so a headless
    /// host that has not subscribed behaves exactly as before. The real-player
    /// ripcord path (FM_C_RIPCORD_REQUEST) does NOT route here — it calls
    /// <c>Server.RequestRipcord</c> directly with a real connection; only the IGC-
    /// level (NPC) caller needs this seam.</summary>
    public Action<Ship, Sector?>? RequestRipcordReceived;
    void IIgcSite.RequestRipcord(IShipIgc ship, IClusterIgc pcluster)
        => RequestRipcordReceived?.Invoke((Ship)ship, (Sector)pcluster);

    /// <summary>P751b — production override of <see cref="IIgcSite.GetCluster"/>
    /// (igc.h:4909-4913). Native default returns <c>pship-&gt;CanSee(pmodel) ?
    /// pmodel-&gt;GetCluster() : NULL</c>, where <c>CanSee</c> is
    /// <c>shipIGC.h:380-388</c>: own side OR <c>SeenBySide</c> OR in scanner
    /// range. The concrete host restores the native semantics; the observer's
    /// sector is <b>not</b> required (docked observers still see own-side and
    /// swept-visible models). Warps, treasures and missiles are covered.</summary>
    public IClusterIgc? GetCluster(IShipIgc pship, IModelIgc pmodel)
    {
        if (pship is not Ship ship || pmodel is null) return null;
        if (ship.SideId is not { } side) return null;
        if (pmodel is not Model target) return null;

        // Warp equipment targets are static map objects, known to everyone
        // (EquipmentTarget.CanSee, common.cpp waypoint targets).
        if (target is EquipmentTarget { ObjectType: IgcObjectType.Warp } et)
            return et.OwnerSector;

        // 1. Own side (shipIGC.h:382).
        if (ModelSide(target) == side)
            return ClusterOf(target);

        // 2. Sector visibility sweep (shipIGC.h:383).
        if (target is ISideVisible visible && visible.SeenBySide(side))
            return ClusterOf(target);

        // 3. In scanner range (shipIGC.h:384). Requires the observer to be flying
        //    in the same cluster as the target.
        //    A boarded ship scans nothing itself (shipIGC.h:346).
        if (ship.ParentShip is null && ship.Sector is { } observerSector && ModelSector(target) == observerSector.Id)
        {
            var observerRadius = 0.5f * ship.HullType.Length;
            var observerRange = ship.EffectiveScannerRange();
            if (ModelSightGeometry(target) is { } sight)
            {
                var asteroids = new VisibilityMath.SightBody[observerSector.Mineable.Count];
                for (int i = 0; i < asteroids.Length; i++)
                {
                    var a = observerSector.Mineable[i];
                    var ap = a.Data.Position;
                    var pos = new Vector3(ap[0], ap[1], ap[2]);
                    asteroids[i] = new VisibilityMath.SightBody(pos, a.Data.Radius);
                }

                if (VisibilityMath.InScannerRange(
                        new VisibilityMath.SightBody(ship.Position, observerRadius), observerRange, observerSector.Id,
                        new VisibilityMath.SightBody(target.Position, sight.Radius), sight.Signature, observerSector.Id,
                        asteroids, target is Ship { Flag: not null }, ship.Orientation.GetBackward()))
                    return ClusterOf(target);
            }
        }

        return null;
    }

    /// <summary>P751b — the model's owning cluster, mirroring native
    /// <c>ImodelIGC::GetCluster()</c>. No LINQ. Stations and asteroids reach
    /// this helper only through <see cref="EquipmentTarget"/> wrappers.</summary>
    private static Sector? ClusterOf(Model model)
        => model switch
        {
            Ship s => s.Sector,
            Probe p => p.OwnerSector,
            Mine m => m.OwnerSector,
            Missile mi => mi.OwnerSector,
            Treasure t => t.OwnerSector,
            EquipmentTarget et => et.OwnerSector,
            _ => null,
        };

    /// <summary>P751b — the model's side for <c>CanSee</c> own-side comparison
    /// (shipIGC.h:382). Matches native <c>ImodelIGC::GetSide()</c> for ships,
    /// probes, mines, missiles and stations.</summary>
    private static short? ModelSide(Model model)
        => model switch
        {
            Ship s => s.SideId,
            Probe p => p.SideId,
            Mine m => m.SideId,
            Missile mi => EquipmentTarget.SideOf(mi),
            Treasure => null,
            EquipmentTarget et => EquipmentTarget.SideOf(et),
            _ => null,
        };

    /// <summary>P751b — the model's current cluster id for the same-cluster gate
    /// in <c>InScannerRange</c> (shipIGC.h:384).</summary>
    private static short ModelSector(Model model)
        => model switch
        {
            Ship s => s.Sector?.Id ?? -1,
            Probe p => p.OwnerSector.Id,
            Mine m => m.OwnerSector.Id,
            Missile mi => mi.OwnerSector.Id,
            Treasure t => t.OwnerSector.Id,
            EquipmentTarget et => et.OwnerSector.Id,
            _ => -1,
        };

    private readonly record struct SightGeometry(float Radius, float Signature);

    /// <summary>P751b — scanner-visible radius and signature for the
    /// <c>InScannerRange</c> branch of <c>CanSee</c> (shipIGC.h:384-388).</summary>
    private static SightGeometry? ModelSightGeometry(Model model)
        => model switch
        {
            Ship s => new(0.5f * s.HullType.Length, s.HullType.Signature),
            Probe p => new(p.ProbeType.Radius, p.ProbeType.Signature),
            Mine m => new(m.MineType.Radius, m.MineType.Signature),
            Missile mi => new(mi.MissileType.Radius, mi.MissileType.Signature),
            Treasure => new(Treasure.PickupRadius, 1.5f),
            EquipmentTarget et => EquipmentTargetGeometry(et),
            _ => null,
        };

    private static SightGeometry? EquipmentTargetGeometry(EquipmentTarget et)
    {
        if (et.Radius <= 0f) return null;
        return new SightGeometry(et.Radius, et.Signature);
    }

    /// <summary>P751b — production override of <see cref="IIgcSite.GetRipcordCluster"/>
    /// (igc.h:4915-4921). Native default returns the ship's current cluster if
    /// its base hull (<c>GetBaseHullType()</c>) has the requested capability,
    /// otherwise NULL. The port's <see cref="Ship.HullType"/> is the base hull,
    /// so the check is the same; the concrete host restores the native semantics
    /// using <see cref="DataHullTypeIGC.HasCapability"/> and
    /// <see cref="Ship.Sector"/>.</summary>
    public IClusterIgc? GetRipcordCluster(IShipIgc pship, short habm = 0x0040 /* c_habmIsRipcordTarget */)
    {
        if (pship is not Ship ship) return null;
        return ship.HullType.HasCapability(habm) ? ship.Sector : null;
    }

    /// <summary>P764 / SIM-0233 — production override of
    /// <see cref="IIgcSite.Reload"/> (igc.h:4923) with REAL logic: the
    /// depletion callers (<c>Ship.SiteReload</c>, routed from the
    /// weapon-fire/fuel zero-transition blocks, shipIGC.h:603-616/636-650) ask
    /// the site to reload from cargo, and this host answers by running the
    /// P361/P412 pack-drain machinery (<see cref="Ship.TryAutoReloadAmmo"/> /
    /// <see cref="Ship.TryAutoReloadFuel"/>) — the port of native
    /// <c>BaseClient::Reload</c>'s ET_Weapon/ET_Afterburner cargo scan
    /// (clintlib.cpp:3438-3556), which is the only reloader with a real
    /// implementation in the native tree (FedSrv inherits the
    /// <c>false</c> default; the client one reloads from packs). The success
    /// outcome rides <see cref="AutoReloadTriggered"/> →
    /// <c>Server.HandleReload</c> as before ("Reloading ammo..." vs "Ammo
    /// depleted."). Magazine/dispenser/chaff-launcher reloads (native
    /// clintlib.cpp:3557-3650) have no port-side depletion caller, so they keep
    /// the native default <c>false</c>.</summary>
    public bool Reload(IShipIgc pship, ILauncherIgc plauncher, EquipmentType type)
    {
        if (pship is not Ship ship) return false;
        return type switch
        {
            EquipmentType.Weapon => ship.TryAutoReloadAmmo(ship.LastUpdate) == AutoReloadOutcome.Reloaded,
            EquipmentType.Afterburner => ship.TryAutoReloadFuel(ship.LastUpdate) == AutoReloadOutcome.Reloaded,
            _ => false,
        };
    }

    // ── ITransportSite ──────────────────────────────────────────────────────
    // Transport callbacks publish lifecycle events and reserved receives.
    // With decoupling enabled, schema decoding stays on the peer's reader.
    // RS-H02 — lifecycle publication. With no journal attached this is the
    // original single Enqueue; with one attached the journal assigns the event
    // ordinal inside its gate across the Enqueue, so the recorded order is the
    // queue order even with several transport threads.
    private void EnqueueLifecycle(ITransportEvent evt, uint peer, byte kind, in PeerOrigin origin = default)
    {
        var journal = _journal;
        if (journal is null) _events.Enqueue(evt);
        else journal.EnqueueLifecycle(_events, evt, peer, kind, origin);
    }
    void ITransportSite.OnPeerJoined(ConnectionId id, string name)
    {
        if (ReceiveDecouple) _receivePublications[id.Value] = new ReceivePublication();
        var evt = new PeerJoinedEvt(id, name);
        if (_journal is null) _events.Enqueue(evt);
        else EnqueueLifecycle(evt, id.Value, InboundJournal.EvtJoin,
            PeerOriginProbe?.Invoke(id) ?? PeerOrigin.Unknown);
    }
    void ITransportSite.OnPeerLeft(ConnectionId id)
    {
        // P315: drop the departed peer's buffered-byte accounting and log-gate
        // state so these tables stay bounded by the LIVE peer set, not by every
        // historical connection id (a connect/disconnect-churn attacker must not
        // be able to grow them either).
        // P646 (review finding M2): the _bufferedPerPeer removal is DELIBERATELY
        // deferred to the sim-thread PeerLeftEvt drain (Server.ReleasePeer →
        // RemovePeerAccounting) instead of being done HERE on the transport
        // thread. Doing it here raced a receive queued just before the leave:
        // the receive's later release (formerly AddOrUpdate) re-created the
        // entry for a departed peer, and nothing removed it again — one retained
        // entry per historical connection. The drain releases reservations with
        // a never-insert update (see ReleaseReservation), so it cannot re-create
        // the entry; the ordered PeerLeftEvt (behind this peer's receives in its
        // lane) removes it for good.
        _dropLog.Remove(id.Value);
        // P645 — release the departed peer's PING throttle state so these tables
        // stay bounded by the LIVE peer set (same rationale as _bufferedPerPeer).
        _pingLastReplyUtcTicks.TryRemove(id.Value, out _);
        _pingLog.Remove(id.Value);
        if (ReceiveDecouple && _receivePublications.TryRemove(id.Value, out var publication))
        {
            // Serialize only publication, never decoding. A pending receive is
            // already ahead of this leave, even if a send worker disconnects it.
            lock (publication)
            {
                publication.Closed = true;
                EnqueueLifecycle(new PeerLeftEvt(id), id.Value, InboundJournal.EvtLeave);
            }
        }
        else EnqueueLifecycle(new PeerLeftEvt(id), id.Value, InboundJournal.EvtLeave);
    }
    void ITransportSite.OnSessionLost()
        => EnqueueLifecycle(new SessionLostEvt(), uint.MaxValue, InboundJournal.EvtSessionLost);
    void ITransportSite.OnReceive(ConnectionId from, ReadOnlySpan<byte> data) => Receive(from, data, null);
    void ITransportSite.OnReceiveOwned(ConnectionId from, byte[] body) => Receive(from, body, body);

    /// <summary>
    /// RS-H05 — enqueue a receive whose predecode-ready has NOT landed yet (the
    /// replay of a frame that was still decoding at a drain boundary). The next
    /// drain defers its whole peer lane (<c>pending.ReadySequence &gt; readyThrough</c>),
    /// so the frame is selected one tick later. Called only by the differential
    /// harness; every production path decodes in <see cref="Receive"/>.
    /// </summary>
    internal ReceivedEvt TestQueuePendingReceive(ConnectionId from, byte[] body)
        => EnqueueReceive(from, body, body, pending: true)
           ?? throw new InvalidOperationException("pending receive was refused by the queue budget");

    /// <summary>RS-H05 — publish a pending receive's predecode result at the current
    /// segment and record the late-ready event (the journal, when installed, is the
    /// only cost when no harness uses this).</summary>
    internal void TestCompletePendingReceive(ReceivedEvt evt)
    {
        lock (_decodePublication)
        {
            long sequence = _decodeSequence + 1;
            evt.Complete(InboundPacket.Prepare(evt.Data, decode: true), sequence);
            Volatile.Write(ref _decodeSequence, sequence);
        }
        _journal?.LateReady(evt.From.Value, evt.ReadySequence);
    }

    private void Receive(ConnectionId from, ReadOnlySpan<byte> data, byte[]? ownedBody)
    {
        if (!ReceiveDecouple)
        {
            if (EnqueueReceive(from, data, ownedBody, pending: false) is not null)
                Interlocked.Increment(ref _packetsReceived);
            return;
        }
        // A closed peer cannot publish a late command or recreate accounting.
        if (!_receivePublications.TryGetValue(from.Value, out var publication)) return;
        ReceivedEvt? received;
        lock (publication)
        {
            if (publication.Closed) return;
            received = EnqueueReceive(from, data, ownedBody, pending: true);
        }
        if (received is not null)
        {
            var prepared = InboundPacket.Prepare(received.Data, decode: true);
            lock (_decodePublication)
            {
                long sequence = _decodeSequence + 1;
                received.Complete(prepared, sequence);
                Volatile.Write(ref _decodeSequence, sequence);
            }
            Interlocked.Increment(ref _packetsReceived);
        }
    }

    private ReceivedEvt? EnqueueReceive(ConnectionId from, ReadOnlySpan<byte> data, byte[]? ownedBody, bool pending)
    {
        // P315 (H3): bound the shared receive queue per-peer. Only the tick's
        // ~20 Hz drain consumes _events; a flooding peer must not be able to
        // grow it (and the queued frame bodies) without bound. Reserve this
        // frame's bytes against the peer's budget; when the budget is exceeded,
        // relinquish the reservation and refuse the frame (drop) — keeping the
        // transport read thread moving so framing stays in sync, without the
        // frame ever reaching ProcessDatagram. This trades a peer's excess
        // input for bounded memory, per the task's allowance to "drop that
        // peer's excess traffic".
        //
        // P1023 (R1 finding F3): the reservation is the frame's PAYLOAD plus a
        // fixed PER-EVENT overhead (PerEventOverheadBytes), because every queued
        // event costs the ReceivedEvt object, its array header, its queue slots
        // and its accounting entry no matter how few bytes it carries. Without
        // that charge a 4-byte CRC-only packet reserved 4 B and a zero-length
        // frame reserved nothing at all, so tiny/empty frames queued without
        // limit (and, being 0 B, were never refused). A second, size-independent
        // cap (MaxQueuedEventsPerPeer) bounds the number of un-handled events
        // per peer.
        long charge = data.Length + PerEventOverheadBytes;
        long reserved = _bufferedPerPeer.AddOrUpdate(from.Value, static (_, add) => add,
            static (_, old, add) => old + add, charge);
        if (reserved > MaxBufferedBytesPerPeer)
        {
            ReleaseBytes(from.Value, charge);
            _journal?.PacketRefused(from, data, ownedBody is not null, charge, InboundJournal.ReserveRefusedBytes);
            LogInboundDrop(from, $"inbound buffered > {MaxBufferedBytesPerPeer} B (payload + {PerEventOverheadBytes} B/event)");
            return null;
        }
        int queued = _queuedEventsPerPeer.AddOrUpdate(from.Value, 1, (_, old) => old + 1);
        if (queued > MaxQueuedEventsPerPeer)
        {
            ReleaseQueuedEvent(from.Value);
            ReleaseBytes(from.Value, charge);
            _journal?.PacketRefused(from, data, ownedBody is not null, charge, InboundJournal.ReserveRefusedEvents);
            LogInboundDrop(from, $"has > {MaxQueuedEventsPerPeer} un-handled events queued");
            return null;
        }
        // Publish a placeholder before decoding. Drain never waits: an
        // incomplete head defers its whole peer lane (including leave), while
        // ready peers keep their fair share. Reservation covers all stages.
        var received = new ReceivedEvt(from, ownedBody ?? data.ToArray(), pending);
        var journal = _journal;
        if (journal is null) _events.Enqueue(received);
        else journal.EnqueuePacket(_events, received, data, ownedBody is not null, charge);
        return received;
    }

    /// <summary>P1023 — one rate-limited console line for a frame refused by the
    /// inbound queue bound (P315 byte budget or the per-peer event cap).</summary>
    private void LogInboundDrop(ConnectionId from, string why)
    {
        var t = _dropLog.Ticket(from.Value);
        if (t.Emit)
            Console.WriteLine($"[rx] peer {from} {why} — dropping excess (P315/P1023 queue bound)");
        else if (t.Summarize)
            Console.WriteLine($"[rx] peer {from}: {t.Suppressed} more inbound frames dropped under the P315/P1023 queue bound (rate-limited)");
    }

    /// <summary>
    /// Atomically drain the receive queue, invoking <paramref name="handle"/>
    /// for each event on the calling (simulation) thread. Safe to call every
    /// tick. P646 (review finding H4): the drain is BOUNDED — it services at
    /// most <see cref="DrainBudgetEvents"/> per tick and per-peer at most
    /// <see cref="DrainFairShareEvents"/>, so a self-replenishing flood can
    /// neither run the drain forever (starving simulation/broadcast) nor starve
    /// other peers. P646b: the over-budget/over-fair-share remainder is NOT
    /// re-enqueued to the shared tail (which dropped fair-share-exhausted lanes
    /// and reordered a peer's carried events behind later arrivals); it is kept
    /// in the drain thread's per-peer carry-over lanes (<see cref="_pendingLanes"/>),
    /// so no event is ever dropped and per-peer FIFO (and a peer's
    /// join → receives → leave order) always holds. Deferred counts ride in
    /// <see cref="EventsDrained"/>/<see cref="EventsDeferred"/>.
    /// </summary>
    public int Drain(Action<ITransportEvent> handle)
    {
        long readyThrough = Volatile.Read(ref _decodeSequence);
        long budget = DrainBudgetEvents;
        int fairShare = DrainFairShareEvents;

        // Phase 1 — pull a bounded slice out of the shared FIFO into the
        // per-peer lanes, APPENDED after anything already carried from a
        // previous drain (so a peer's carried events always precede its newer
        // arrivals → per-peer FIFO across drains). A consumed ReceiveEvt's
        // reservation is NOT released here; it is released only when the event
        // is actually HANDLED, so a deferred event keeps its reservation (it is
        // still occupying queue memory). The pull is bounded (the events
        // present when we began) so the drain phase itself is
        // bounded; the carry-over cannot grow without limit anyway, because the
        // per-peer byte reservation bounds how many un-handled receives a
        // flooding peer can have in flight (see _pendingLanes comment).
        long pulled = 0;
        var journal = _journal;   // RS-H02 — one readonly read per drain; null when off
        int snapshot = journal is null
            ? _events.Count
            : journal.TickBegin(_events, readyThrough, budget, fairShare);
        long pullCap = snapshot; // arrivals after this tick snapshot wait for the next boundary
        while (pulled < pullCap && _events.TryDequeue(out var evt))
        {
            uint key = PeerKeyOf(evt);
            if (!_pendingLanes.TryGetValue(key, out var q))
            {
                q = _spareLanes.TryPop(out var spare) ? spare : new Queue<ITransportEvent>();
                _pendingLanes[key] = q;
                _pendingOrder.Add(key);   // new peer joins the end of the rotation
            }
            q.Enqueue(evt);
            pulled++;
        }

        // Select fairly first; apply the selected immutable tick batch in
        // (peer id, per-peer arrival sequence) order. Rotate the starting peer
        // so a small global budget cannot starve higher ids.
        var selected = _selected ?? [];
        _pendingOrder.Sort();

        // Phase 2 — select from the rotating round-robin until the per-tick
        // budget is consumed or every lane is
        // empty / over its fair share. A lane leaves the rotation ONLY when it
        // is empty — never when it merely hits its fair share, so nothing is
        // dropped and a flooding peer's PeerLeftEvt is still carried.
        int processed = 0;
        var handled = _handled;
        int idx = 0;
        if (_pendingOrder.Count > 0)
        {
            int next = _pendingOrder.FindIndex(k => k > _lastSelectedPeer);
            if (next >= 0) idx = next;
        }
        int fairSkips = 0;   // consecutive fair-share skips → stop when nobody can be served
        while (_pendingOrder.Count > 0 && processed < budget)
        {
            uint key = _pendingOrder[idx];
            var q = _pendingLanes[key];
            if ((handled.TryGetValue(key, out int done) && done >= fairShare)
                || (q.Peek() is ReceivedEvt pending && pending.ReadySequence > readyThrough))
            {
                // This peer's share is spent or its head was not decoded at
                // the boundary. Keep its whole FIFO lane for the next drain.
                if (++fairSkips >= _pendingOrder.Count) break;  // everyone over share
                idx = (idx + 1) % _pendingOrder.Count;
                continue;
            }
            fairSkips = 0;
            var evt = q.Dequeue();
            selected.Add((key, processed, evt));
            _lastSelectedPeer = key;
            processed++;
            handled[key] = done + 1;
            if (q.Count == 0)
            {
                _pendingLanes.Remove(key);
                if (_spareLanes.Count < MaxSpareLanes && q.Capacity <= MaxSpareLaneCapacity)
                    _spareLanes.Push(q);
                _pendingOrder.RemoveAt(idx);
                if (_pendingOrder.Count == 0) break;
                if (idx == _pendingOrder.Count) idx = 0;
                fairSkips = 0;
            }
            else
            {
                idx = (idx + 1) % _pendingOrder.Count;
            }
        }

        selected.Sort(static (a, b) => a.Key != b.Key
            ? a.Key.CompareTo(b.Key) : a.Sequence.CompareTo(b.Sequence));
        // RS-H02 — record the frozen selection order and every carried lane
        // BEFORE any handler runs, so handler side effects (or a nested drain)
        // cannot reorder the recorded stream.
        journal?.DrainSelected(selected, _pendingLanes, _pendingOrder);
        handled.Clear();
        if (handled.Capacity > MaxPeerScratchCapacity) handled.TrimExcess();
        // A callback may itself drain. Give it a distinct batch while this one is live.
        _selected = null;
        try
        {
            foreach (var item in selected) HandleDrainedEvent(item.Event, handle);
        }
        finally
        {
            selected.Clear(); // release event/body references, including on handler failure
            if (selected.Capacity > MaxSelectedCapacity) selected.Capacity = MaxSelectedCapacity;
            _selected = selected;
        }
        if (_pendingOrder.Capacity > MaxPeerScratchCapacity && _pendingOrder.Count <= MaxSpareLanes)
            _pendingOrder.TrimExcess();
        if (_pendingLanes.Capacity > MaxPeerScratchCapacity && _pendingLanes.Count <= MaxSpareLanes)
            _pendingLanes.TrimExcess();

        // Phase 3 — count whatever is left sitting in the lanes as deferred
        // (it keeps its byte reservation and is carried to the next drain).
        int deferred = 0;
        foreach (var q in _pendingLanes.Values)
            deferred += q.Count;

        Interlocked.Add(ref _eventsDrained, processed);
        Interlocked.Add(ref _eventsDeferred, deferred);
        journal?.TickEnd(processed, deferred,
            Interlocked.Read(ref _eventsDrained), Interlocked.Read(ref _eventsDeferred));
        return processed;
    }

    private void HandleDrainedEvent(ITransportEvent evt, Action<ITransportEvent> handle)
    {
        if (evt is ReceivedEvt r)
            ReleaseReservation(r);   // a handled receive frees its reserved bytes (never inserts)
        // P654 (H-34) — per-event exception barrier (defence in depth). Every
        // dispatch branch already has its own try/catch, but the remaining
        // throwers (logon-path code after decode, CaptureReceived file I/O on
        // a full disk, ReleasePeer) would previously abort the WHOLE Drain,
        // dropping every event already pulled into the lanes (PeerLeftEvt →
        // ghost ship, byte reservations never released). Wrapping each
        // handle() here means a throwing handler costs only that one event —
        // the rest of the lane keeps its FIFO and the drain completes.
        try
        {
            handle(evt);
        }
        catch (Exception ex)
        {
            // The event is gone from the lane (dequeued above) and its byte
            // reservation already released (for a receive); do not let one
            // bad event take the lane (and the drain) down. Log once.
            var et = _dropLog.Ticket(PeerKeyOf(evt));
            if (et.Emit)
                Console.WriteLine($"[drain] event handler threw for key {PeerKeyOf(evt)}: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>The per-peer bucket key for an event: receives and lifecycle
    /// events bucket by the peer they belong to, so a peer's join → receives →
    /// leave stay ordered in one FIFO lane (the accounting fix depends on the
    /// leave being drained AFTER that peer's receives). SessionLost is global
    /// (rare) and buckets under a key no peer id collides with.</summary>
    private static uint PeerKeyOf(ITransportEvent evt) => evt switch
    {
        ReceivedEvt r => r.From.Value,
        PeerJoinedEvt j => j.Id.Value,
        PeerLeftEvt l => l.Id.Value,
        _ => uint.MaxValue,
    };

    /// <summary>P646 (review finding M2) / P1023 — a handled
    /// <see cref="ReceivedEvt"/> releases its reserved bytes back to the peer's
    /// budget, but ONLY by updating an EXISTING accounting entry (never
    /// inserting). Inserting here is what re-created entries for departed peers
    /// whose receive was queued just before their leave; the peer's entry is
    /// finally removed when its ordered <see cref="PeerLeftEvt"/> drains
    /// (ReleasePeer → RemovePeerAccounting). The reservation released is the
    /// same charge the frame took on arrival: payload + the fixed per-event
    /// overhead (P1023), so the byte and event accounts stay in step.</summary>
    private void ReleaseReservation(ReceivedEvt r)
    {
        ReleaseBytes(r.From.Value, r.Data.Length + PerEventOverheadBytes);
        ReleaseQueuedEvent(r.From.Value);
    }

    /// <summary>P1023 — release <paramref name="charge"/> bytes of one peer's
    /// inbound reservation, updating an existing entry only (never inserting a
    /// departed peer's entry back into the table).</summary>
    private void ReleaseBytes(uint key, long charge)
    {
        for (;;)
        {
            if (!_bufferedPerPeer.TryGetValue(key, out long cur))
                return;                       // entry gone (peer released) — do NOT insert
            long next = Math.Max(0, cur - charge);
            if (_bufferedPerPeer.TryUpdate(key, next, cur))
                return;                       // released
            // lost a race with a concurrent insert — retry
        }
    }

    /// <summary>P1023 — decrement one peer's un-handled event count, never
    /// inserting an entry (same departed-peer rule as <see cref="ReleaseBytes"/>).</summary>
    private void ReleaseQueuedEvent(uint key)
    {
        for (;;)
        {
            if (!_queuedEventsPerPeer.TryGetValue(key, out int cur))
                return;
            if (_queuedEventsPerPeer.TryUpdate(key, cur > 1 ? cur - 1 : 0, cur))
                return;
        }
    }

    /// <summary>Send bytes to <paramref name="target"/> through the bound transport.</summary>
    public void Send(ConnectionId target, ReadOnlySpan<byte> data) => Transport!.Send(target, data, guaranteed: true);

    /// <summary>P606 — send a <b>latest-wins</b> stream frame (ship-state
    /// broadcasts) as non-guaranteed, coalescing per <paramref name="coalesceKey"/>
    /// so a slow client keeps only the newest pending snapshot per key. See
    /// <see cref="ITransport.SendCoalescing"/>.</summary>
    public void SendCoalescing(ConnectionId target, ReadOnlySpan<byte> data, int coalesceKey)
        => Transport!.SendCoalescing(target, data, coalesceKey);

    /// <summary>P608 — coalesce-keyed frame sent guaranteed (see
    /// <see cref="ITransport.SendGuaranteedCoalescing"/>); the owner's own-ship
    /// SingleShipUpdate uses this so it is never superseded by teammate traffic
    /// nor shed under load.</summary>
    public void SendGuaranteedCoalescing(ConnectionId target, ReadOnlySpan<byte> data, int coalesceKey)
        => Transport!.SendGuaranteedCoalescing(target, data, coalesceKey);
}
