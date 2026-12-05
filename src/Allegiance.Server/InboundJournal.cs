using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Allegiance.Core.Determinism;
using Allegiance.Core.Transport;

namespace Allegiance.Server;

/// <summary>
/// RS-H02 — the opt-in tick-input journal: a deterministic, little-endian,
/// length-delimited record stream of what <see cref="ServerHost"/> admitted and
/// selected each drain, so a second process can replay the same arrivals through
/// the real admission/drain code and compare the selected stream byte for byte
/// (`docs/plans/RUST_SERVER_PLAN.md` §4, "Tick journal";
/// `tools/rs-oracle/journal/README.md` is the format authority).
/// </summary>
/// <remarks>
/// <para><b>Default off, free when off.</b> The only production cost is one
/// <c>_journal is null</c> test on a readonly field per event, taken before any
/// record work; when off nothing is allocated, no lock is taken and no delegate
/// is invoked. All state below exists only when a journal has been created.</para>
/// <para><b>Order.</b> The event ordinal is assigned under <see cref="_gate"/>
/// across the <see cref="ConcurrentQueue{T}.Enqueue"/> call, so the ordinal order
/// IS the queue order even with several receive workers (the journal is a
/// diagnostic: serializing arrival publication when ON is the price of a faithful
/// record; when OFF the original concurrent path is untouched). Every record is
/// written in the order the corresponding decision happened on the simulation
/// thread — the drain record is written before any handler runs, so the recorded
/// selection order cannot be reordered by handler side effects or a nested
/// drain.</para>
/// <para><b>Bounded.</b> A fixed flush buffer (grown only for a single oversized
/// record) is flushed at every tick end, on an overflow and on shutdown; a byte
/// budget stops the tape with an explicit <see cref="RecStop"/> marker instead of
/// growing without bound.</para>
/// <para><b>AOT safe.</b> Hand-written writers only (no reflection, no
/// serializers); every field is written with <see cref="BinaryPrimitives"/>.</para>
/// <para><b>Extension points.</b> <see cref="TimeSample"/>/<see cref="RngDraw"/>
/// (RS-H03) and <see cref="StateHash"/>/<see cref="OfferHash"/> (RS-H04) are
/// typed writers for record kinds already defined in the schema; RS-H02 itself
/// emits none of them (RS-H03 writes the clocks/draws, RS-H04 the state, offer
/// and callback digests — no layout or format-version change).</para>
/// </remarks>
internal sealed partial class InboundJournal : IDisposable, ISimTape
{
    // ── Format ──────────────────────────────────────────────────────────────
    // v2 (RS-H03): TimeSample and RngDraw carry a source/site field, so a sample
    // names the caller as well as the stream. Both layouts were reserved in v1 and
    // no v1 tape carries either kind.
    // v3 (RS-H05): the injected-external records (LateReady, ConsoleCommand,
    // HttpExchange, WriterProgress, CompletionBarrier, TimerFire, Cancellation)
    // are new kinds; every v1/v2 record keeps its layout byte for byte. The
    // reader accepts 1, 2 and 3.
    internal const ushort FormatVersion = 3;
    internal static ReadOnlySpan<byte> Magic => "ALJ1"u8;

    internal const ushort RecPeerJoin = 0x0001;
    internal const ushort RecPeerLeave = 0x0002;
    internal const ushort RecSessionLost = 0x0003;
    internal const ushort RecPacket = 0x0004;
    internal const ushort RecTickBegin = 0x0030;
    internal const ushort RecDrain = 0x0031;
    internal const ushort RecTickEnd = 0x0032;
    internal const ushort RecAdmissionParam = 0x0040;
    internal const ushort RecAdmissionTimeout = 0x0041;
    internal const ushort RecStop = 0x00ff;
    internal const ushort RecTimeSample = 0x0100;   // RS-H03
    internal const ushort RecRngDraw = 0x0101;      // RS-H03
    internal const ushort RecStateHash = 0x0200;    // reserved RS-H04
    internal const ushort RecOfferHash = 0x0201;    // reserved RS-H04
    internal const ushort RecLateReady = 0x0005;    // RS-H05: predecode-ready after the tick boundary
    internal const ushort RecConsoleCommand = 0x0300;   // RS-H05
    internal const ushort RecHttpExchange = 0x0301;     // RS-H05
    internal const ushort RecWriterProgress = 0x0302;   // RS-H05
    internal const ushort RecCompletionBarrier = 0x0303; // RS-H05
    internal const ushort RecTimerFire = 0x0304;        // RS-H05
    internal const ushort RecCancellation = 0x0305;     // RS-H05

    internal const byte TransportUnknown = 0;
    internal const byte TransportTcp = 1;
    internal const byte TransportUdp = 2;
    internal const byte TransportWs = 3;

    internal const byte BodyOwned = 0;
    internal const byte BodyBorrowed = 1;

    internal const byte ReserveQueued = 0;
    internal const byte ReserveRefusedBytes = 1;
    internal const byte ReserveRefusedEvents = 2;

    internal const byte EvtReceive = 0;
    internal const byte EvtJoin = 1;
    internal const byte EvtLeave = 2;
    internal const byte EvtSessionLost = 3;
    internal const byte EvtUnknown = 0xff;

    private const byte FlagDecouple = 0x01;
    private const int EntryBytes = 1 + 4 + 8;   // kind + peer + event ordinal

    private readonly Stream _sink;
    private readonly object _gate = new();
    private readonly long _maxBytes;
    private readonly bool _decouple;
    private readonly Dictionary<ITransportEvent, long> _ordinals =
        new(ReferenceEqualityComparer.Instance);
    private byte[] _buffer;
    private int _pos;
    private int _recordStart;
    private ushort _recordKind;
    private long _flushed;
    private bool _stopped;
    private long _eventOrdinal;
    private long _segment;
    private long _packets;
    private long _refused;
    private long _lastSnapshot;
    private long _records;
    private List<(byte Kind, uint Peer, long Ordinal)>? _lastSelection;

    /// <summary>The oracle C# SHA the recorder was built from (informational; the
    /// replay only warns when it differs from its own build).</summary>
    internal string OracleSha { get; }

    /// <summary>SHA-256 over the canonical admission settings captured at boot
    /// (decoder mode, drain budget/share, queue caps, per-event overhead).</summary>
    internal byte[] ConfigDigest { get; }

    internal bool ReceiveDecouple => _decouple;
    /// <summary>The build's informational version (the SDK stamps the git commit
    /// as <c>&lt;version&gt;+&lt;hash&gt;</c>), recorded as the tape's oracle SHA.</summary>
    internal static string BuildVersion => PoolSizingProfileStore.CurrentVersion;
    internal long RecordsWritten => Interlocked.Read(ref _records);
    internal long BytesFlushed => Interlocked.Read(ref _flushed);
    internal long PacketsRecorded => Interlocked.Read(ref _packets);
    internal long PacketsRefused => Interlocked.Read(ref _refused);
    internal long Segments => Interlocked.Read(ref _segment);
    internal bool Truncated => Volatile.Read(ref _stopped);

    internal InboundJournal(Stream sink, string oracleSha, byte[] configDigest, bool decouple,
        int bufferBytes = 256 * 1024, long maxBytes = 64L * 1024 * 1024)
    {
        _sink = sink;
        OracleSha = oracleSha;
        ConfigDigest = configDigest;
        _decouple = decouple;
        _maxBytes = maxBytes;
        _buffer = new byte[Math.Max(4096, bufferBytes)];
        WriteHeader();
    }

    /// <summary>Canonical digest for the admission-relevant boot settings. The
    /// recorded header and the replay's own hash must agree for a run to be
    /// comparable at all.</summary>
    internal static byte[] Digest(string canonical)
        => SHA256.HashData(Encoding.UTF8.GetBytes(canonical));

    /// <summary>The tape a bare <c>1</c>/<c>true</c> switch writes, in the
    /// working directory.</summary>
    internal const string DefaultTapePath = "inbound-journal.alj";

    /// <summary>RS-H02 — resolve the recorder switch: the config property first,
    /// then the <c>ALLEGIANCE_INBOUND_JOURNAL</c> override. <c>1</c>/<c>true</c>/
    /// <c>on</c> enables with the default tape path, <c>0</c>/<c>false</c>/<c>off</c>
    /// disables, any other non-blank value is the tape path, and a blank value is
    /// ignored (an unset compose variable). The resolved path is returned even
    /// when disabled, so callers can log it.</summary>
    internal static (bool Enabled, string Path) ResolveSwitch(JournalConfig? config, string? environment)
    {
        bool enabled = config?.Enabled == true;
        string? path = config?.Path;
        if (!string.IsNullOrWhiteSpace(environment))
        {
            if (environment is "0" or "false" or "off") { enabled = false; path = null; }
            else if (environment is "1" or "true" or "on") { enabled = true; path = null; }
            else { enabled = true; path = environment; }
        }
        return (enabled, string.IsNullOrWhiteSpace(path) ? DefaultTapePath : path);
    }

    private void WriteHeader()
    {
        int shaBytes = Encoding.ASCII.GetByteCount(OracleSha);
        Magic.CopyTo(_buffer.AsSpan(_pos)); _pos += 4;
        WriteU16(FormatVersion);
        WriteU16(_decouple ? FlagDecouple : (ushort)0);
        WriteU8((byte)shaBytes);
        WriteBytes(Encoding.ASCII.GetBytes(OracleSha));
        WriteU32((uint)ConfigDigest.Length);
        WriteBytes(ConfigDigest);
        FlushBuffer();
    }

    // ── Arrival path (transport threads) ────────────────────────────────────

    /// <summary>Record one queued receive and enqueue it under the ordinal gate
    /// (ordinal order == queue order). <paramref name="body"/> must be written
    /// before the call returns: a borrowed span's producer may overwrite it.</summary>
    internal void EnqueuePacket(ConcurrentQueue<ITransportEvent> queue, ReceivedEvt evt,
        ReadOnlySpan<byte> body, bool owned, long charge)
    {
        lock (_gate)
        {
            long ordinal = ++_eventOrdinal;
            queue.Enqueue(evt);
            _ordinals[evt] = ordinal;
            if (_stopped) return;
            _packets++;
            int kind = owned ? BodyOwned : BodyBorrowed;
            if (!StartRecord(RecPacket, 8 + 4 + 8 + 1 + 4 + 1 + 4 + body.Length)) return;
            WriteU64(_segment);
            WriteU32(evt.From.Value);
            WriteU64((long)ordinal);
            WriteU8(ReserveQueued);
            WriteU32((uint)charge);
            WriteU8((byte)kind);
            WriteU32((uint)body.Length);
            WriteBytes(body);
            EndRecord();
        }
    }

    /// <summary>Record a frame the inbound queue bound refused. The reservation
    /// was released, so this record is inert for admission replay.</summary>
    internal void PacketRefused(ConnectionId peer, ReadOnlySpan<byte> body, bool owned,
        long charge, byte outcome)
    {
        lock (_gate)
        {
            if (_stopped) return;
            _refused++;
            if (!StartRecord(RecPacket, 8 + 4 + 8 + 1 + 4 + 1 + 4 + body.Length)) return;
            WriteU64(_segment);
            WriteU32(peer.Value);
            WriteU64(-1L);                      // 0xFF..FF: never entered the queue
            WriteU8(outcome);
            WriteU32((uint)charge);
            WriteU8((byte)(owned ? BodyOwned : BodyBorrowed));
            WriteU32((uint)body.Length);
            WriteBytes(body);
            EndRecord();
        }
    }

    /// <summary>Record a lifecycle event and enqueue it under the ordinal gate.</summary>
    internal void EnqueueLifecycle(ConcurrentQueue<ITransportEvent> queue, ITransportEvent evt,
        uint peer, byte kind, in PeerOrigin origin)
    {
        lock (_gate)
        {
            long ordinal = ++_eventOrdinal;
            queue.Enqueue(evt);
            _ordinals[evt] = ordinal;
            if (_stopped) return;
            switch (kind)
            {
                case EvtJoin:
                {
                    string name = evt is PeerJoinedEvt j ? j.Name : "";
                    if (!StartRecord(RecPeerJoin, 8 + 4 + 8 + 1 + StrBytes(origin.Source) + StrBytes(name))) return;
                    WriteU64(_segment);
                    WriteU32(peer);
                    WriteU64((long)ordinal);
                    WriteU8(origin.Transport);
                    WriteString(origin.Source);
                    WriteString(name);
                    break;
                }
                case EvtLeave:
                    if (!StartRecord(RecPeerLeave, 8 + 4 + 8)) return;
                    WriteU64(_segment);
                    WriteU32(peer);
                    WriteU64((long)ordinal);
                    break;
                default:
                    if (!StartRecord(RecSessionLost, 8 + 8)) return;
                    WriteU64(_segment);
                    WriteU64((long)ordinal);
                    break;
            }
            EndRecord();
        }
    }

    /// <summary>Record a timeout that removes a peer from admission (the pre-logon
    /// deadline closes the connection through the transport, which then raises
    /// its leave record).</summary>
    internal void AdmissionTimeout(ConnectionId peer, long deadlineSeconds)
    {
        lock (_gate)
        {
            if (_stopped) return;
            if (!StartRecord(RecAdmissionTimeout, 8 + 4 + 8)) return;
            WriteU64(_segment);
            WriteU32(peer.Value);
            WriteU64((long)deadlineSeconds);
            EndRecord();
        }
    }

    /// <summary>Record an explicit runtime change of an admission parameter
    /// (drain budget / fair share). The per-tick values also ride in every
    /// tick-begin record, so a replay reproduces the limits without this row.</summary>
    internal void AdmissionParam(string name, long from, long to)
    {
        lock (_gate)
        {
            if (_stopped) return;
            if (!StartRecord(RecAdmissionParam, 8 + StrBytes(name) + 8 + 8)) return;
            WriteU64(_segment);
            WriteString(name);
            WriteU64((long)from);
            WriteU64((long)to);
            EndRecord();
        }
    }

    // ── Drain path (simulation thread) ──────────────────────────────────────

    /// <summary>Open one drain segment: advance the segment counter and take the
    /// queue snapshot under the ordinal gate, so every event recorded later gets
    /// the new segment and every event counted in the snapshot was recorded
    /// earlier. Returns the snapshot the drain pulls from.</summary>
    internal int TickBegin(ConcurrentQueue<ITransportEvent> queue, long readyThrough, long budget,
        int fairShare)
    {
        lock (_gate)
        {
            long segment = ++_segment;
            int snapshot = queue.Count;
            _lastSnapshot = snapshot;
            if (_stopped) return snapshot;
            if (!StartRecord(RecTickBegin, 8 + 8 + 8 + 4 + 4)) return snapshot;
            WriteU64(segment);
            WriteU64(readyThrough);
            WriteU64(budget);
            WriteU32((uint)fairShare);
            WriteU32((uint)snapshot);
            EndRecord();
            return snapshot;
        }
    }

    /// <summary>Record the selected order (after the (peer, sequence) sort) and
    /// every carried-over lane, before any handler runs. Selected receives are
    /// described by their event ordinal; their bytes live once, in the packet
    /// record the replay fed them from.</summary>
    internal void DrainSelected(List<(uint Key, int Sequence, ITransportEvent Event)> selected,
        Dictionary<uint, Queue<ITransportEvent>> lanes, List<uint> order)
    {
        lock (_gate)
        {
            // RS-H04 — the selection the drain is about to run, with each event's queue
            // ordinal captured BEFORE the handled ones are retired below. The callback
            // sequence hash reads this list; it is the exact handler order.
            _lastSelection ??= new List<(byte, uint, long)>(selected.Count);
            _lastSelection.Clear();
            foreach (var item in selected)
                _lastSelection.Add((KindOf(item.Event), item.Key,
                    _ordinals.TryGetValue(item.Event, out long selectedOrdinal) ? selectedOrdinal : 0L));
            if (_stopped) return;
            int size = 8 + 4 + selected.Count * EntryBytes + 4;
            for (int i = 0; i < order.Count; i++)
                if (lanes.TryGetValue(order[i], out var lane)) size += 4 + 4 + lane.Count * EntryBytes;
            if (!StartRecord(RecDrain, size)) return;
            WriteU64(_segment);
            WriteU32((uint)selected.Count);
            foreach (var item in selected) WriteEntry(item.Key, item.Event);
            WriteU32((uint)order.Count);
            foreach (uint key in order)
            {
                if (!lanes.TryGetValue(key, out var lane)) continue;
                WriteU32(key);
                WriteU32((uint)lane.Count);
                foreach (var e in lane) WriteEntry(key, e);
            }
            EndRecord();
            // A handled event's ordinal is retired here (the event has left its
            // lane); carried events keep theirs for the next drain.
            foreach (var item in selected) _ordinals.Remove(item.Event);
        }
    }

    /// <summary>End-of-drain marker — written for every drain, including an empty
    /// one (the flag names that case explicitly). Flushes the tape.</summary>
    internal void TickEnd(int selected, int deferred, long drainedTotal, long deferredTotal)
    {
        lock (_gate)
        {
            if (_stopped) return;
            if (!StartRecord(RecTickEnd, 8 + 4 + 4 + 8 + 8 + 1)) return;
            WriteU64(_segment);
            WriteU32((uint)selected);
            WriteU32((uint)deferred);
            WriteU64((long)drainedTotal);
            WriteU64((long)deferredTotal);
            WriteU8((byte)(selected == 0 && deferred == 0 ? 1 : 0));
            EndRecord();
            FlushBuffer();
        }
    }

    /// <summary>Snapshot count recorded at the most recent tick begin (report).</summary>
    internal long LastSnapshot => Interlocked.Read(ref _lastSnapshot);

    /// <summary>RS-H04 — the events the most recent drain selected, in handler order, as
    /// (kind, peer, queue ordinal). Read by the callback-sequence hash; it is written
    /// before any handler runs, so it is the exact order the drain will execute.
    /// Empty until the first drain selects anything.</summary>
    internal IReadOnlyList<(byte Kind, uint Peer, long Ordinal)> LastSelection =>
        _lastSelection ?? (IReadOnlyList<(byte, uint, long)>)Array.Empty<(byte, uint, long)>();

    // ── Typed extension points (RS-H03 time/RNG, RS-H04 state/offers) ──────

    /// <summary>RS-H03 — one clock sample: source (<see cref="TimeSources"/>), site
    /// (<see cref="TapeSites"/>) and the raw bits the site read (monotonic ticks,
    /// UTC ticks, or the IEEE-754 pattern of a sim dt/time-scale value).</summary>
    public void Time(byte source, ushort site, long valueBits)
    {
        lock (_gate)
        {
            if (_stopped) return;
            if (!StartRecord(RecTimeSample, 8 + 1 + 2 + 8)) return;
            WriteU64(_segment);
            WriteU8(source);
            WriteU16(site);
            WriteU64(valueBits);
            EndRecord();
        }
    }

    /// <summary>RS-H03 — one random draw: generator stream, call site, per-stream
    /// call ordinal, operation, its two integer arguments (bounds, or the two
    /// 64-bit halves of a GUID) and the returned bit pattern.</summary>
    public void Rng(ushort stream, ushort site, long ordinal, uint operation, long argumentA,
        long argumentB, ulong resultBits)
    {
        lock (_gate)
        {
            if (_stopped) return;
            if (!StartRecord(RecRngDraw, 8 + 2 + 2 + 8 + 4 + 8 + 8 + 8)) return;
            WriteU64(_segment);
            WriteU16(stream);
            WriteU16(site);
            WriteU64(ordinal);
            WriteU32(operation);
            WriteU64(argumentA);
            WriteU64(argumentB);
            WriteU64((long)resultBits);
            EndRecord();
        }
    }

    /// <summary>RS-H04 — one 256-bit canonical state hash for a stage.</summary>
    internal void StateHash(byte stage, ulong a, ulong b, ulong c, ulong d)
    {
        lock (_gate)
        {
            if (_stopped) return;
            if (!StartRecord(RecStateHash, 8 + 1 + 32)) return;
            WriteU64(_segment);
            WriteU8(stage);
            WriteU64((long)a); WriteU64((long)b); WriteU64((long)c); WriteU64((long)d);
            EndRecord();
        }
    }

    /// <summary>RS-H04 — one per-peer offer hash for a stage.</summary>
    internal void OfferHash(byte stage, uint peer, ulong a, ulong b, ulong c, ulong d)
    {
        lock (_gate)
        {
            if (_stopped) return;
            if (!StartRecord(RecOfferHash, 8 + 1 + 4 + 32)) return;
            WriteU64(_segment);
            WriteU8(stage);
            WriteU32(peer);
            WriteU64((long)a); WriteU64((long)b); WriteU64((long)c); WriteU64((long)d);
            EndRecord();
        }
    }

    // ── Plumbing ────────────────────────────────────────────────────────────

    internal void Flush()
    {
        lock (_gate) FlushBuffer();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            FlushBuffer();
            _sink.Flush();
            _stopped = true;
        }
        _sink.Dispose();
    }

    private static int StrBytes(string s) => 2 + Encoding.UTF8.GetByteCount(s);

    private void WriteEntry(uint peer, ITransportEvent evt)
    {
        WriteU8(KindOf(evt));
        WriteU32(peer);
        WriteU64(_ordinals.TryGetValue(evt, out long ordinal) ? ordinal : 0L);
    }

    private static byte KindOf(ITransportEvent evt) => evt switch
    {
        ReceivedEvt => EvtReceive,
        PeerJoinedEvt => EvtJoin,
        PeerLeftEvt => EvtLeave,
        SessionLostEvt => EvtSessionLost,
        _ => EvtUnknown,
    };

    /// <summary>Reserve one record's bytes. False once the tape is stopped or the
    /// byte budget cannot hold the whole record; the caller then writes nothing,
    /// so the stream never carries a partial record after the stop marker.</summary>
    private bool StartRecord(ushort kind, int payloadBytes)
    {
        int need = payloadBytes + 6;
        if (_stopped) return false;
        if (_flushed + _pos + need > _maxBytes)
        {
            FlushBuffer();
            Stop();
            return false;
        }
        if (_pos + need > _buffer.Length)
        {
            if (need <= _buffer.Length - 8) FlushBuffer();     // flush between records
            else
            {
                int size = _buffer.Length;
                while (size < _pos + need) size <<= 1;         // one oversized record
                Array.Resize(ref _buffer, size);
            }
            if (_stopped) return false;
        }
        _recordStart = _pos;
        _recordKind = kind;
        BinaryPrimitives.WriteUInt32LittleEndian(_buffer.AsSpan(_pos), (uint)payloadBytes);
        BinaryPrimitives.WriteUInt16LittleEndian(_buffer.AsSpan(_pos + 4), kind);
        _pos += 6;
        _records++;
        return true;
    }

    private void EndRecord()
        // payloadBytes excludes the 4-byte length and the 2-byte kind.
    {
        BinaryPrimitives.WriteUInt32LittleEndian(_buffer.AsSpan(_recordStart), (uint)(_pos - _recordStart - 6));
        TestRecordTap?.Invoke(_recordKind, _buffer.AsSpan(_recordStart + 6, _pos - _recordStart - 6));
    }

    private void FlushBuffer()
    {
        if (_pos > 0)
        {
            _sink.Write(_buffer, 0, _pos);
            _flushed += _pos;
            _pos = 0;
        }
        if (_flushed >= _maxBytes) Stop();
    }

    private void Stop()
    {
        if (_stopped) return;
        _stopped = true;
        Span<byte> rec = stackalloc byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(rec, 10);
        BinaryPrimitives.WriteUInt16LittleEndian(rec[4..], RecStop);
        BinaryPrimitives.WriteUInt64LittleEndian(rec[6..], (ulong)_flushed);
        _sink.Write(rec);
        _sink.Flush();
    }

    private void WriteU8(byte value)
    {
        _buffer[_pos] = value;
        _pos += 1;
    }

    private void WriteU16(ushort value)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(_buffer.AsSpan(_pos), value);
        _pos += 2;
    }

    private void WriteU32(uint value)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(_buffer.AsSpan(_pos), value);
        _pos += 4;
    }

    /// <summary>Little-endian 64-bit field. Signed values are written as their
    /// two's-complement bit pattern (identical bytes; ordinals/counts are never
    /// negative even though the C# fields are <c>long</c>).</summary>
    private void WriteU64(long value)
    {
        BinaryPrimitives.WriteUInt64LittleEndian(_buffer.AsSpan(_pos), (ulong)value);
        _pos += 8;
    }

    private void WriteBytes(ReadOnlySpan<byte> bytes)
    {
        bytes.CopyTo(_buffer.AsSpan(_pos));
        _pos += bytes.Length;
    }

    private void WriteString(string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        WriteU16((ushort)bytes.Length);
        WriteBytes(bytes);
    }
}

/// <summary>RS-H02 — the source/transport a peer joined over, filled by the
/// harness's origin probe once per join (never per packet).</summary>
internal readonly record struct PeerOrigin(byte Transport, string Source)
{
    internal static readonly PeerOrigin Unknown = new(InboundJournal.TransportUnknown, "");
    internal static PeerOrigin Tcp(string source) => new(InboundJournal.TransportTcp, source);
    internal static PeerOrigin Udp(string source) => new(InboundJournal.TransportUdp, source);
    internal static PeerOrigin Ws(string source) => new(InboundJournal.TransportWs, source);
}
