using System.Buffers.Binary;
using System.Security.Cryptography;
using Allegiance.Core.Determinism;
using Allegiance.Core.Model;
using Allegiance.Core.Transport;
using Allegiance.Core.Wire;

namespace Allegiance.Server;

/// <summary>
/// RS-H04 — state and output hashes for one tick: the canonical per-phase state hash
/// (<see cref="HashStages"/> × <see cref="HashFamilies"/>), the ordered callback
/// sequence hash and the per-recipient offer hash. All three ride the RS-H02/RS-H03
/// opt-in journal (<c>ALLEGIANCE_INBOUND_JOURNAL</c>) as the reserved
/// <c>StateHash</c> (0x0200) and <c>OfferHash</c> (0x0201) records.
/// </summary>
/// <remarks>
/// <para><b>Off costs one null test.</b> <see cref="Server._tickHashes"/> is null on
/// every run without the journal: <c>Mission.PhaseObserver</c> and
/// <c>Sector.Update</c>'s two boundary tests see null, the drain wrapper is the plain
/// method group, and the snapshot/offer hook is skipped. Nothing is allocated, no
/// delegate is created, no interface dispatch happens.</para>
/// <para><b>On is host-thread only.</b> The state and callback hashes are computed on
/// the simulation thread at the phase boundary; the offer hash is computed from the
/// completed snapshot's delivery list before it is published, so no publisher worker
/// order can leak into a digest. Every digest is SHA-256 over the versioned canonical
/// bytes in <see cref="StateCanon"/> / <see cref="OfferCanon"/>.</para>
/// <para><b>AOT safe.</b> Hand-written little-endian writers, no reflection and no
/// serializers (no IL2026/IL3050).</para>
/// </remarks>
public sealed partial class Server
{
    /// <summary>The recorder; <c>null</c> unless the opt-in journal is attached.</summary>
    private TickHashRecorder? _tickHashes;

    /// <summary>RS-H04 — attach the state/offer recorder when the RS-H02 journal is on.
    /// Called once at boot (<see cref="BindHostAndTransport"/>); a boot without the
    /// journal leaves this null and everything below is a single null test.</summary>
    private void ResolveTickHashes()
    {
        _tickHashes = _host.Journal is { } journal ? new TickHashRecorder(journal) : null;
        if (_tickHashes is not null)
            Console.WriteLine("[boot] state/offer hashes = on (RS-H04; StateHash 0x0200 + OfferHash 0x0201 in the journal"
                + (_tickHashes.BytesDebugPath is { } path ? $"; full offer bytes -> '{path}'" : "") + ")");
    }

    /// <summary>The per-stream RNG positions the mission family hashes (RS-H03
    /// ordinals). Streams the host does not hold are reported as -1 (not installed).
    /// </summary>
    private long[] StreamOrdinals()
    {
        long[] ordinals = new long[9];
        Array.Fill(ordinals, -1L);
        ordinals[TapeStreams.Mission - 1] = (_rand as TapedSource)?.OrdinalPosition ?? -1L;
        ordinals[TapeStreams.Warp - 1] = (_host.WarpExitRandom as TapedSource)?.OrdinalPosition ?? -1L;
        return ordinals;
    }

    /// <summary>The journal's current segment, used only by the offer debug dump.</summary>
    private long CurrentSegment => _host.Journal?.Segments ?? 0;

    /// <summary>RS-H04 test seam — flip one byte of one recipient's offered packet for
    /// one tick, in the digest only (the transmitted bytes are untouched). Used by the
    /// sensitivity proof: the resulting OfferHash must name that recipient and tick.</summary>
    internal (uint Tick, uint Peer, int Offset)? TestOfferPerturbation;

    /// <summary>The current mission list in canonical (cookie) order. Allocation happens
    /// only when a recorder is on.</summary>
    private List<Mission> OrderedMissions() => StateCanon.OrderMissions(_missions);

    // ── phase hooks (called from SimPass) ───────────────────────────────────

    /// <summary>Phase "drain": the drain's state hash, then the ordered callback hash.</summary>
    private void HashAfterDrain()
    {
        if (_tickHashes is not { } recorder) return;
        recorder.DrainPhase(OrderedMissions(), StreamOrdinals());
        recorder.CallbackPhase(_host.Journal?.LastSelection);
    }

    /// <summary>Phase "visibility": after the post-update detection/visibility sweeps.</summary>
    private void HashAfterVisibility()
    {
        if (_tickHashes is not { } recorder) return;
        recorder.WholePhase(HashStages.Visibility, OrderedMissions(), StreamOrdinals());
    }

    /// <summary>Phase "encode": after the snapshot was built and published.</summary>
    private void HashAfterEncode()
    {
        if (_tickHashes is not { } recorder) return;
        recorder.WholePhase(HashStages.Encode, OrderedMissions(), StreamOrdinals());
    }

    /// <summary>RS-H04 test seam — the recorder-off cost: every phase/offer hook, called
    /// with no journal attached, must allocate zero bytes. Returns the allocation of
    /// <paramref name="iterations"/> complete hook passes.</summary>
    internal long TestHashHookAllocation(int iterations = 10_000)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < iterations; i++)
        {
            HashAfterDrain();
            HashAfterVisibility();
            HashAfterEncode();
            HashOffers(null, 0);
        }
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    /// <summary>Offer hashes for the completed snapshot (before it is published), plus the
    /// opt-in full-bytes dump. No publisher worker order can reach the digest.</summary>
    private void HashOffers(BroadcastSnapshot? snapshot, uint tick)
    {
        if (_tickHashes is not { } recorder || snapshot is null) return;
        recorder.OfferPhase(snapshot.Deliveries, tick, TestOfferPerturbation);
    }
}

/// <summary>
/// RS-H04 — the recorder behind <see cref="Server._tickHashes"/>. Implements
/// <see cref="ITickPhaseObserver"/> so the mission/sector boundaries write themselves;
/// owns one reusable <see cref="CanonicalBytes"/> per family stream and one
/// <see cref="IncrementalHash"/> per callback sequence.
/// </summary>
internal sealed class TickHashRecorder : ITickPhaseObserver
{
    private readonly InboundJournal _journal;
    private readonly CanonicalBytes _canon = new();
    private readonly CanonicalBytes _callbacks = new();
    private readonly CanonicalBytes _offers = new();
    private readonly List<long> _ordinals = new(9);
    private readonly FileStream? _bytesSink;
    private readonly Dictionary<uint, List<byte>> _offerMarkers = new();
    private bool _flushMarked;

    internal TickHashRecorder(InboundJournal journal)
    {
        _journal = journal;
        // Debug-only opt-in: the full offered bytes of each packet, in offer order.
        // Off by default (a path switch, not a second recorder).
        string? path = Environment.GetEnvironmentVariable("ALLEGIANCE_RSH04_OFFER_BYTES");
        if (!string.IsNullOrWhiteSpace(path))
        {
            try
            {
                _bytesSink = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read,
                    1 << 16, FileOptions.SequentialScan);
                BytesDebugPath = path;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[boot] RS-H04 offer-bytes dump disabled: cannot open '{path}' ({e.GetType().Name}: {e.Message})");
            }
        }
    }

    internal string? BytesDebugPath { get; }

    // ── phase boundaries ────────────────────────────────────────────────────

    /// <summary>Boundary "model"/"resolution": one sector-scoped hash per family. The
    /// sector is written in world coordinates with ids as the only ordering key.</summary>
    public void Phase(byte stage, Mission mission, Sector? sector)
    {
        if (stage == HashStages.Rules)
        {
            _ordinals.Clear();
            var positions = MissionStreamOrdinals(mission);
            foreach (byte family in new byte[] { HashFamilies.Whole, HashFamilies.Sides, HashFamilies.Mission })
            {
                StateCanon.WriteMission(_canon, mission, family, positions);
                var (a, b, c, d) = StateCanon.Digest(_canon);
                _journal.StateHash(HashStages.Compose(stage, family), a, b, c, d);
            }
            return;
        }
        if (sector is null) return;
        int sides = mission.Sides.Count;
        foreach (byte family in SectorFamilies)
        {
            StateCanon.WriteSector(_canon, sector, family, sides);
            var digest = StateCanon.Digest(_canon);
            _journal.StateHash(HashStages.Compose(stage, family), digest.A, digest.B, digest.C, digest.D);
        }
    }

    private static readonly byte[] SectorFamilies =
        [HashFamilies.Whole, HashFamilies.Ships, HashFamilies.Stations, HashFamilies.Rocks,
         HashFamilies.Ordnance, HashFamilies.Treasures, HashFamilies.Warps];

    /// <summary>Boundary "drain": the whole world, every family.</summary>
    internal void DrainPhase(IReadOnlyList<Mission> missions, long[] ordinals)
        => WholePhase(HashStages.Drain, missions, ordinals);

    /// <summary>A whole-world hash per family (drain, visibility, encode).</summary>
    internal void WholePhase(byte stage, IReadOnlyList<Mission> missions, long[] ordinals)
    {
        foreach (byte family in AllFamilies)
        {
            StateCanon.WriteWorld(_canon, missions, family, ordinals);
            var (a, b, c, d) = StateCanon.Digest(_canon);
            _journal.StateHash(HashStages.Compose(stage, family), a, b, c, d);
        }
    }

    private static readonly byte[] AllFamilies =
        [HashFamilies.Whole, HashFamilies.Ships, HashFamilies.Stations, HashFamilies.Rocks,
         HashFamilies.Ordnance, HashFamilies.Treasures, HashFamilies.Warps, HashFamilies.Sides,
         HashFamilies.Mission];

    /// <summary>The mission generator's ordinal (the one stream a Core mission owns).
    /// The host's stream table is hashed by the mission family separately.</summary>
    private long[] MissionStreamOrdinals(Mission mission)
    {
        _ordinals.Clear();
        _ordinals.Add(mission.Random is TapedSource taped ? taped.OrdinalPosition : -1L);
        return _ordinals.ToArray();
    }

    // ── callback sequence ───────────────────────────────────────────────────

    /// <summary>The ordered handler sequence this drain actually ran: kind, peer and the
    /// queue ordinal of the selected event. A reordered handler changes this digest even
    /// when the final world state agrees.</summary>
    internal void CallbackPhase(IReadOnlyList<(byte Kind, uint Peer, long Ordinal)>? selection)
    {
        _callbacks.Reset();
        _callbacks.U16(StateCanon.FormatVersion);
        _callbacks.U8(HashStages.Compose(HashStages.Callbacks, HashFamilies.Whole));
        _callbacks.U32((uint)(selection?.Count ?? 0));
        if (selection is not null)
            foreach (var entry in selection)
            {
                _callbacks.U8(entry.Kind);
                _callbacks.U32(entry.Peer);
                _callbacks.I64(entry.Ordinal);
            }
        var (a, b, c, d) = StateCanon.Digest(_callbacks);
        _journal.StateHash(HashStages.Compose(HashStages.Callbacks, HashFamilies.Whole), a, b, c, d);
    }

    // ── offers ──────────────────────────────────────────────────────────────

    /// <summary>RS-H04 — a peer's close-after-flush request this tick (native
    /// <c>DPNSEND</c> close ordering): folded into the peer's offer digest so a reordered
    /// close is caught even when the byte stream is identical.</summary>
    internal void PeerClosing(uint peer)
    {
        if (!_offerMarkers.TryGetValue(peer, out var markers))
            _offerMarkers.Add(peer, markers = new List<byte>(2));
        markers.Add(1);
    }

    /// <summary>RS-H04 — the publisher drained/flushed its queue during this tick
    /// (marker 2, appended to every recipient's digest).</summary>
    internal void PublisherFlush() => _flushMarked = true;

    /// <summary>One <c>OfferHash</c> record per (tick, recipient): the rolling digest of
    /// every packet offered to that peer in this tick, in delivery order, with the
    /// per-offer lane, guarantee, coalesce key, padding+CRC byte length and bytes; the
    /// count is folded in as the final <c>u32</c>. Keys are emitted in ascending peer
    /// order so the record sequence is stable.</summary>
    /// <summary>RS-H05 — the completed snapshot's deterministic offer shape for the
    /// tick (packets and byte lengths over every recipient), exposed for the replay
    /// driver's writer-progress record.</summary>
    internal int LastOfferPackets { get; private set; }
    internal int LastOfferBytes { get; private set; }

    internal void OfferPhase(List<BroadcastDelivery> deliveries, uint tick,
        (uint Tick, uint Peer, int Offset)? perturbation = null)
    {
        LastOfferPackets = 0;
        LastOfferBytes = 0;
        // Preserve delivery order per peer, then emit peers in id order.
        var peers = new SortedDictionary<uint, List<BroadcastDelivery>>();
        foreach (var delivery in deliveries)
        {
            if (!peers.TryGetValue(delivery.Peer.Value, out var list))
                peers.Add(delivery.Peer.Value, list = new List<BroadcastDelivery>());
            list.Add(delivery);
        }
        foreach (var (peer, list) in peers)
        {
            _offers.Reset();
            _offers.U16(StateCanon.FormatVersion);
            _offers.U8(HashStages.Compose(HashStages.Offers, HashFamilies.Whole));
            _offers.U32(peer);
            _offers.U32((uint)list.Count);
            foreach (var delivery in list)
            {
                // The production publisher path: pooled pose packets override
                // EncodeMemory (with the CRC written at Seal), not Encode.
                byte[] bytes = delivery.Packet.EncodeMemory().ToArray();
                if (perturbation is { } p && p.Tick == tick && p.Peer == peer
                    && p.Offset >= 0 && p.Offset < bytes.Length)
                {
                    bytes = (byte[])bytes.Clone();
                    bytes[p.Offset] ^= 0x5A;   // digest-only perturbation (not transmitted)
                }
                LastOfferPackets++;
                LastOfferBytes += bytes.Length;
                _offers.U8(Lane(delivery.Key, delivery.Guaranteed));
                _offers.U8((byte)(delivery.Guaranteed ? 1 : 0));
                _offers.I32(delivery.Key);
                _offers.I32(delivery.SplitBytes);
                _offers.U32((uint)delivery.Category);
                _offers.U32((uint)bytes.Length);
                _offers.Bytes(bytes);
                WriteOfferBytes(tick, peer, delivery, bytes);
            }
            // Flush/close order: this peer's close marker(s) then the tick's publisher
            // flush, in the order they happened.
            if (_offerMarkers.TryGetValue(peer, out var peerMarkers))
                foreach (byte marker in peerMarkers) _offers.U8(marker);
            if (_flushMarked) _offers.U8(2);
            _offers.U8(0xFF);   // end of this recipient's offer stream
            var (a, b, c, d) = StateCanon.Digest(_offers);
            _journal.OfferHash(HashStages.Compose(HashStages.Offers, HashFamilies.Whole), peer, a, b, c, d);
        }
        _offerMarkers.Clear();
        _flushMarked = false;
    }

    /// <summary>The send lane a delivery uses (wire lane, native <c>DPNSEND_*</c>):
    /// 0 ordered reliable (key 0), 1 guaranteed coalescing, 2 best-effort coalescing,
    /// 3 unkeyed best-effort.</summary>
    private static byte Lane(int key, bool guaranteed) =>
        key == 0 ? (guaranteed ? (byte)0 : (byte)3) : (guaranteed ? (byte)1 : (byte)2);

    /// <summary>Opt-in debug dump of the raw offer (never written unless the switch is
    /// set): <c>u32 payloadBytes, u64 tick, u32 peer, u8 lane, u8 guarantee, i32 key,
    /// u32 byteLength, bytes</c>. It is a side file, not a journal record, so the tape
    /// layout never changes.</summary>
    private void WriteOfferBytes(uint tick, uint peer, BroadcastDelivery delivery, byte[] bytes)
    {
        if (_bytesSink is null) return;
        Span<byte> header = stackalloc byte[31];
        BinaryPrimitives.WriteUInt32LittleEndian(header, (uint)(27 + bytes.Length));
        BinaryPrimitives.WriteUInt64LittleEndian(header[4..], tick);
        BinaryPrimitives.WriteUInt32LittleEndian(header[12..], peer);
        header[16] = Lane(delivery.Key, delivery.Guaranteed);
        header[17] = (byte)(delivery.Guaranteed ? 1 : 0);
        BinaryPrimitives.WriteInt32LittleEndian(header[18..], delivery.Key);
        BinaryPrimitives.WriteUInt32LittleEndian(header[22..], (uint)bytes.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(header[26..], (uint)delivery.Category);
        _bytesSink.Write(header);
        _bytesSink.Write(bytes);
    }

    internal void Flush()
    {
        _bytesSink?.Flush();
    }
}
