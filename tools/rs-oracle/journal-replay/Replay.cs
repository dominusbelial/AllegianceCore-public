using System.Buffers.Binary;
using System.Text;
using Allegiance.Core.Determinism;
using Allegiance.Core.Transport;
using Allegiance.Server;

namespace RsOracle.Journal;

/// <summary>RS-H02 — reader and replay for the C# tick-input journal
/// (<c>tools/rs-oracle/journal/README.md</c>, <c>schema.v1.json</c>). The reader is
/// written from the spec, independently of the writer, so a layout drift shows up
/// as a format error rather than a silent pass.</summary>
public sealed record JournalHeader(ushort FormatVersion, ushort Flags, string OracleSha, byte[] ConfigDigest)
{
    public bool Decouple => (Flags & 1) != 0;
}

/// <summary>One arrival in recorded (queue) order: a join/leave/session-lost event
/// or a queued receive with its exact body bytes.</summary>
public sealed record Arrival(ulong Tick, byte Kind, uint Peer, ulong Ordinal, byte[]? Body, byte BodyKind,
    uint Charge, string Name, byte Transport, string Source);

/// <summary>One frame the inbound queue refused (inert for admission replay).</summary>
public sealed record Refusal(ulong Tick, uint Peer, byte Outcome, uint Charge, byte BodyKind, byte[] Body);

public sealed record Entry(byte Kind, uint Peer, ulong Ordinal);
public sealed record Lane(uint Peer, IReadOnlyList<Entry> Entries);
public sealed record TickBegin(ulong Tick, long ReadyThrough, ulong Budget, int FairShare, int Snapshot);
public sealed record DrainRecord(ulong Tick, IReadOnlyList<Entry> Selected, IReadOnlyList<Lane> Lanes);
public sealed record TickEnd(ulong Tick, int Selected, int Deferred, ulong DrainedTotal, ulong DeferredTotal, bool Empty);

/// <summary>RS-H04 — a parsed <c>StateHash</c> (0x0200) record: the drain segment, the
/// composed stage byte and the 256-bit digest as four little-endian words.</summary>
public sealed record StateHashRecord(ulong Tick, byte Stage, ulong A, ulong B, ulong C, ulong D)
{
    public string Digest => $"{A:x16}{B:x16}{C:x16}{D:x16}";
}

/// <summary>RS-H04 — a parsed <c>OfferHash</c> (0x0201) record for one recipient.</summary>
public sealed record OfferHashRecord(ulong Tick, byte Stage, uint Peer, ulong A, ulong B, ulong C, ulong D)
{
    public string Digest => $"{A:x16}{B:x16}{C:x16}{D:x16}";
}
public sealed record Segment(TickBegin Begin, DrainRecord? Drain, TickEnd? End);

/// <summary>RS-H05 — a predecode-ready that landed after the drain boundary saw the
/// frame: the frame is carried at <paramref name="Tick"/> and selected later.</summary>
public sealed record LateReadyRecord(ulong Tick, uint Peer, long Sequence);

/// <summary>RS-H05 — one recorded console command, attributed to the segment whose
/// tick will execute it.</summary>
public sealed record ConsoleRecord(ulong Tick, long Ordinal, string Line);

/// <summary>RS-H05 — one lobby/directory HTTP exchange: the request (with its
/// SHA-256) and the reply the server saw, or the loss/cancellation outcome.</summary>
public sealed record HttpRecord(ulong Tick, long Ordinal, byte Method, string Path,
    byte[] Request, byte[] RequestSha, byte Outcome, ushort Status, byte[] Response)
{
    public bool Ok => Outcome == 0;
}

/// <summary>RS-H05 — one tick's writer progress record.</summary>
public sealed record WriterProgressRecord(ulong Tick, long Ordinal, int Packets, int Bytes,
    long Cumulative, bool Flushed);

/// <summary>RS-H05 — one publisher completion barrier.</summary>
public sealed record BarrierRecord(ulong Tick, long Ordinal, ulong Marker, long Pending);

/// <summary>RS-H05 — one timer fire.</summary>
public sealed record TimerRecord(ulong Tick, long Ordinal, ushort Timer, long Bits);

/// <summary>RS-H05 — one cancellation outcome.</summary>
public sealed record CancelRecord(ulong Tick, long Ordinal, ushort Source, byte Reason);

public sealed class JournalFormatException(string message) : Exception(message);

/// <summary>A parsed tape: the header, every arrival in recorded order, every
/// refusal and the drain segments in the order they happened.</summary>
public sealed class JournalFile
{
    public JournalHeader Header { get; private set; } = null!;
    public List<Arrival> Arrivals { get; } = [];
    public List<Refusal> Refusals { get; } = [];
    public List<Segment> Segments { get; } = [];
    public int ExtensionRecords { get; private set; }
    /// <summary>Every <c>RngDraw</c> (0x0101) in tape order (RS-H03).</summary>
    public List<RngDrawRecord> Draws { get; } = [];
    /// <summary>Every <c>TimeSample</c> (0x0100) in tape order (RS-H03).</summary>
    public List<(byte Source, ushort Site, long Bits, long Tick)> Times { get; } = [];
    /// <summary>Every <c>StateHash</c> (0x0200) in tape order (RS-H04).</summary>
    public List<StateHashRecord> StateHashes { get; } = [];
    /// <summary>Every <c>OfferHash</c> (0x0201) in tape order (RS-H04).</summary>
    public List<OfferHashRecord> OfferHashes { get; } = [];
    /// <summary>Every <c>LateReady</c> (0x0005) in tape order (RS-H05).</summary>
    public List<LateReadyRecord> LateReady { get; } = [];
    /// <summary>Every <c>ConsoleCommand</c> (0x0300) in tape order (RS-H05).</summary>
    public List<ConsoleRecord> Consoles { get; } = [];
    /// <summary>Every <c>HttpExchange</c> (0x0301) in tape order (RS-H05).</summary>
    public List<HttpRecord> Http { get; } = [];
    /// <summary>Every <c>WriterProgress</c> (0x0302) in tape order (RS-H05).</summary>
    public List<WriterProgressRecord> WriterProgress { get; } = [];
    /// <summary>Every <c>CompletionBarrier</c> (0x0303) in tape order (RS-H05).</summary>
    public List<BarrierRecord> Barriers { get; } = [];
    /// <summary>Every <c>TimerFire</c> (0x0304) in tape order (RS-H05).</summary>
    public List<TimerRecord> Timers { get; } = [];
    /// <summary>Every <c>Cancellation</c> (0x0305) in tape order (RS-H05).</summary>
    public List<CancelRecord> Cancellations { get; } = [];
    public bool Truncated { get; private set; }
    public ulong StopBytes { get; private set; }
    public long Records { get; private set; }

    public static JournalFile ReadFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Read(stream);
    }

    public static JournalFile Read(Stream stream)
    {
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return Parse(buffer.ToArray());
    }

    public static JournalFile Parse(byte[] data)
    {
        if (data.Length < 4 + 2 + 2 || !data.AsSpan(0, 4).SequenceEqual("ALJ1"u8))
            throw new JournalFormatException("not an ALJ1 tape");
        var file = new JournalFile();
        int pos = 4;
        ushort version = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pos)); pos += 2;
        // v1 (RS-H02), v2 (RS-H03: TimeSample/RngDraw carry source/site) and v3
        // (RS-H05: injected externals) differ only in the record kinds they add;
        // every older record keeps its layout.
        if (version is not (1 or 2 or 3)) throw new JournalFormatException($"unsupported format version {version}");
        ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pos)); pos += 2;
        int shaLength = data[pos++];
        string sha = Encoding.ASCII.GetString(data, pos, shaLength); pos += shaLength;
        uint digestLength = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos)); pos += 4;
        byte[] digest = data.AsSpan(pos, checked((int)digestLength)).ToArray(); pos += (int)digestLength;
        var header = new JournalHeader(version, flags, sha, digest);
        file.Header = header;

        SegmentBuilder? open = null;
        while (pos + 6 <= data.Length)
        {
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos));
            ushort kind = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pos + 4));
            int start = pos + 6;
            int end = checked(start + (int)length);
            if (end > data.Length) throw new JournalFormatException($"record at {pos} claims {length} bytes past EOF");
            var payload = data.AsSpan(start, (int)length);
            pos = end;
            file.Records++;
            switch (kind)
            {
                case 0x0001:   // PeerJoin
                {
                    var c = new Cursor(payload);
                    ulong tick = c.U64();
                    uint peer = c.U32();
                    ulong ordinal = c.U64();
                    byte transport = c.U8();
                    string source = c.Str();
                    string name = c.Str();
                    c.Done();
                    file.Arrivals.Add(new Arrival(tick, 1, peer, ordinal, null, 0, 0, name, transport, source));
                    break;
                }
                case 0x0002:   // PeerLeave
                {
                    var c = new Cursor(payload);
                    ulong tick = c.U64(); uint peer = c.U32(); ulong ordinal = c.U64(); c.Done();
                    file.Arrivals.Add(new Arrival(tick, 2, peer, ordinal, null, 0, 0, "", 0, ""));
                    break;
                }
                case 0x0003:   // SessionLost
                {
                    var c = new Cursor(payload);
                    ulong tick = c.U64(); ulong ordinal = c.U64(); c.Done();
                    file.Arrivals.Add(new Arrival(tick, 3, uint.MaxValue, ordinal, null, 0, 0, "", 0, ""));
                    break;
                }
                case 0x0004:   // Packet
                {
                    var c = new Cursor(payload);
                    ulong tick = c.U64();
                    uint peer = c.U32();
                    ulong ordinal = c.U64();
                    byte reservation = c.U8();
                    uint charge = c.U32();
                    byte bodyKind = c.U8();
                    uint bodyLength = c.U32();
                    byte[] body = c.Bytes(bodyLength);
                    c.Done();
                    if (reservation == 0)
                        file.Arrivals.Add(new Arrival(tick, 0, peer, ordinal, body, bodyKind, charge, "", 0, ""));
                    else
                        file.Refusals.Add(new Refusal(tick, peer, reservation, charge, bodyKind, body));
                    break;
                }
                case 0x0030:   // TickBegin
                {
                    var c = new Cursor(payload);
                    ulong tick = c.U64();
                    long ready = c.I64();
                    ulong budget = c.U64();
                    uint fairShare = c.U32();
                    uint snapshot = c.U32();
                    c.Done();
                    if (open is not null && open.Drain is null && open.End is null)
                        throw new JournalFormatException($"segment {open.Begin.Tick} never closed");
                    open = new SegmentBuilder(new TickBegin(tick, ready, budget, (int)fairShare, (int)snapshot));
                    break;
                }
                case 0x0031:   // Drain
                {
                    var c = new Cursor(payload);
                    ulong tick = c.U64();
                    uint selectedCount = c.U32();
                    var selected = new Entry[selectedCount];
                    for (int i = 0; i < selected.Length; i++) selected[i] = ReadEntry(ref c);
                    uint laneCount = c.U32();
                    var lanes = new Lane[laneCount];
                    for (int i = 0; i < lanes.Length; i++)
                    {
                        uint peer = c.U32();
                        uint count = c.U32();
                        var entries = new Entry[count];
                        for (int k = 0; k < entries.Length; k++) entries[k] = ReadEntry(ref c);
                        lanes[i] = new Lane(peer, entries);
                    }
                    c.Done();
                    if (open is null || open.Begin.Tick != tick)
                        throw new JournalFormatException($"drain {tick} outside its segment");
                    open.Drain = new DrainRecord(tick, selected, lanes);
                    break;
                }
                case 0x0032:   // TickEnd
                {
                    var c = new Cursor(payload);
                    ulong tick = c.U64();
                    uint selected = c.U32();
                    uint deferred = c.U32();
                    ulong drainedTotal = c.U64();
                    ulong deferredTotal = c.U64();
                    byte empty = c.U8();
                    c.Done();
                    if (open is null || open.Begin.Tick != tick)
                        throw new JournalFormatException($"tick end {tick} outside its segment");
                    open.End = new TickEnd(tick, (int)selected, (int)deferred, drainedTotal, deferredTotal, empty != 0);
                    file.Segments.Add(open.Build());
                    open = null;
                    break;
                }
                case 0x00ff:   // Stop
                {
                    var c = new Cursor(payload);
                    file.StopBytes = c.U64();
                    c.Done();
                    file.Truncated = true;
                    pos = data.Length;   // nothing follows a stop marker
                    break;
                }
                case 0x0005:   // LateReady (RS-H05, format v3)
                {
                    if (version < 3) throw new JournalFormatException("v2 tape carries a LateReady record");
                    var c = new Cursor(payload);
                    ulong tick = c.U64();
                    uint peer = c.U32();
                    long sequence = c.I64();
                    c.Done();
                    file.LateReady.Add(new LateReadyRecord(tick, peer, sequence));
                    file.ExtensionRecords++;
                    break;
                }
                case 0x0300:   // ConsoleCommand (RS-H05, format v3)
                {
                    if (version < 3) throw new JournalFormatException("v2 tape carries a ConsoleCommand record");
                    var c = new Cursor(payload);
                    ulong tick = c.U64();
                    long ordinal = c.I64();
                    string line = c.Str();
                    c.Done();
                    file.Consoles.Add(new ConsoleRecord(tick, ordinal, line));
                    file.ExtensionRecords++;
                    break;
                }
                case 0x0301:   // HttpExchange (RS-H05, format v3)
                {
                    if (version < 3) throw new JournalFormatException("v2 tape carries an HttpExchange record");
                    var c = new Cursor(payload);
                    ulong tick = c.U64();
                    long ordinal = c.I64();
                    byte method = c.U8();
                    string path = c.Str();
                    uint requestLength = c.U32();      // length of the request body the SHA covers
                    _ = requestLength;
                    byte[] requestSha = c.Bytes(32);
                    byte outcome = c.U8();
                    ushort status = c.U16();
                    uint responseLength = c.U32();
                    byte[] response = c.Bytes(responseLength);
                    c.Done();
                    file.Http.Add(new HttpRecord(tick, ordinal, method, path, [], requestSha, outcome, status, response));
                    file.ExtensionRecords++;
                    break;
                }
                case 0x0302:   // WriterProgress (RS-H05, format v3)
                {
                    if (version < 3) throw new JournalFormatException("v2 tape carries a WriterProgress record");
                    var c = new Cursor(payload);
                    ulong tick = c.U64();
                    long ordinal = c.I64();
                    uint packets = c.U32();
                    uint bytes = c.U32();
                    long cumulative = c.I64();
                    byte flushed = c.U8();
                    c.Done();
                    file.WriterProgress.Add(new WriterProgressRecord(tick, ordinal, (int)packets, (int)bytes, cumulative, flushed != 0));
                    file.ExtensionRecords++;
                    break;
                }
                case 0x0303:   // CompletionBarrier (RS-H05, format v3)
                {
                    if (version < 3) throw new JournalFormatException("v2 tape carries a CompletionBarrier record");
                    var c = new Cursor(payload);
                    ulong tick = c.U64();
                    long ordinal = c.I64();
                    ulong marker = c.U64();
                    long pending = c.I64();
                    c.Done();
                    file.Barriers.Add(new BarrierRecord(tick, ordinal, marker, pending));
                    file.ExtensionRecords++;
                    break;
                }
                case 0x0304:   // TimerFire (RS-H05, format v3)
                {
                    if (version < 3) throw new JournalFormatException("v2 tape carries a TimerFire record");
                    var c = new Cursor(payload);
                    ulong tick = c.U64();
                    long ordinal = c.I64();
                    ushort timer = c.U16();
                    long bits = c.I64();
                    c.Done();
                    file.Timers.Add(new TimerRecord(tick, ordinal, timer, bits));
                    file.ExtensionRecords++;
                    break;
                }
                case 0x0305:   // Cancellation (RS-H05, format v3)
                {
                    if (version < 3) throw new JournalFormatException("v2 tape carries a Cancellation record");
                    var c = new Cursor(payload);
                    ulong tick = c.U64();
                    long ordinal = c.I64();
                    ushort source = c.U16();
                    byte reason = c.U8();
                    c.Done();
                    file.Cancellations.Add(new CancelRecord(tick, ordinal, source, reason));
                    file.ExtensionRecords++;
                    break;
                }
                case 0x0100:   // TimeSample (RS-H03, format v2)
                {
                    if (version < 2) throw new JournalFormatException("v1 tape carries a TimeSample record");
                    var c = new Cursor(payload);
                    ulong tick = c.U64();
                    byte source = c.U8();
                    ushort site = c.U16();
                    long bits = c.I64();
                    c.Done();
                    file.Times.Add((source, site, bits, (long)tick));
                    file.ExtensionRecords++;
                    break;
                }
                case 0x0101:   // RngDraw (RS-H03, format v2)
                {
                    if (version < 2) throw new JournalFormatException("v1 tape carries an RngDraw record");
                    var c = new Cursor(payload);
                    ulong tick = c.U64();
                    ushort stream = c.U16();
                    ushort site = c.U16();
                    long ordinal = (long)c.U64();
                    uint operation = c.U32();
                    long a = c.I64();
                    long b = c.I64();
                    ulong bits = c.U64();
                    c.Done();
                    file.Draws.Add(new RngDrawRecord(stream, site, operation, a, b, bits, ordinal, (long)tick));
                    file.ExtensionRecords++;
                    break;
                }
                case 0x0200:   // StateHash (RS-H04)
                {
                    var c = new Cursor(payload);
                    ulong tick = c.U64();
                    byte stage = c.U8();
                    ulong a = c.U64(), b = c.U64(), cc = c.U64(), d = c.U64();
                    c.Done();
                    file.StateHashes.Add(new StateHashRecord(tick, stage, a, b, cc, d));
                    file.ExtensionRecords++;
                    break;
                }
                case 0x0201:   // OfferHash (RS-H04)
                {
                    var c = new Cursor(payload);
                    ulong tick = c.U64();
                    byte stage = c.U8();
                    uint peer = c.U32();
                    ulong a = c.U64(), b = c.U64(), cc = c.U64(), d = c.U64();
                    c.Done();
                    file.OfferHashes.Add(new OfferHashRecord(tick, stage, peer, a, b, cc, d));
                    file.ExtensionRecords++;
                    break;
                }
                default:
                    // Reserved extension records are structurally opaque to the drain replay.
                    if (kind >= 0x0100) file.ExtensionRecords++;
                    break;
            }
        }
        if (open is not null) file.Segments.Add(open.Build());
        return file;
    }

    private static Entry ReadEntry(ref Cursor c) => new(c.U8(), c.U32(), c.U64());

    private sealed class SegmentBuilder(TickBegin begin)
    {
        public TickBegin Begin { get; } = begin;
        public DrainRecord? Drain { get; set; }
        public TickEnd? End { get; set; }
        public Segment Build() => new(Begin, Drain, End);
    }

    private ref struct Cursor(ReadOnlySpan<byte> data)
    {
        private readonly ReadOnlySpan<byte> _data = data;
        private int _pos;

        public byte U8()
        {
            if (_pos + 1 > _data.Length) throw new JournalFormatException("record truncated");
            return _data[_pos++];
        }
        public uint U32()
        {
            if (_pos + 4 > _data.Length) throw new JournalFormatException("record truncated");
            uint v = BinaryPrimitives.ReadUInt32LittleEndian(_data[_pos..]); _pos += 4; return v;
        }
        public ulong U64()
        {
            if (_pos + 8 > _data.Length) throw new JournalFormatException("record truncated");
            ulong v = BinaryPrimitives.ReadUInt64LittleEndian(_data[_pos..]); _pos += 8; return v;
        }
        public long I64() => (long)U64();
        public string Str()
        {
            int length = U16();
            var bytes = Bytes((uint)length);
            return Encoding.UTF8.GetString(bytes);
        }
        public ushort U16()
        {
            if (_pos + 2 > _data.Length) throw new JournalFormatException("record truncated");
            ushort v = BinaryPrimitives.ReadUInt16LittleEndian(_data[_pos..]); _pos += 2; return v;
        }
        public byte[] Bytes(uint count)
        {
            if (_pos + (int)count > _data.Length) throw new JournalFormatException("record truncated");
            byte[] v = _data.Slice(_pos, (int)count).ToArray(); _pos += (int)count; return v;
        }
        public void Done()
        {
            if (_pos != _data.Length)
                throw new JournalFormatException($"{_data.Length - _pos} unconsumed payload bytes");
        }
    }
}

public sealed record ReplayMismatch(ulong Tick, string Field, string Expected, string Actual)
{
    public override string ToString() => $"tick {Tick} {Field}: expected {Expected}, actual {Actual}";
}

public sealed class ReplayResult
{
    public bool Ok => First is null;
    public ReplayMismatch? First { get; init; }
    public int Segments { get; init; }
    public long ArrivalsFed { get; init; }
    public long SelectedChecks { get; init; }
    public long CarryChecks { get; init; }
    public long ChargeChecks { get; init; }
    public long RefusalChecks { get; init; }
    public long EmptyDrains { get; init; }
    public bool OraclesMatch { get; init; }
}

/// <summary>The replay: feed the recorded arrivals back through the real
/// admission/drain code and compare the selected stream, reservation charges and
/// carry-over with the tape, per segment. The first disagreement stops the run
/// with its tick and field.</summary>
public static class DrainReplay
{
    public static ReplayResult Verify(JournalFile journal)
    {
        var header = journal.Header;
        byte[] digest = Allegiance.Server.InboundJournal.Digest(
            Allegiance.Server.ServerHost.JournalConfig(header.Decouple));
        if (!digest.AsSpan().SequenceEqual(header.ConfigDigest))
            return Fail(0, "header.config_digest", Hex(digest), Hex(header.ConfigDigest));

        bool oracles = header.OracleSha.Length == 0
            || header.OracleSha == Allegiance.Server.InboundJournal.BuildVersion;
        long budget = Allegiance.Server.ServerHost.DrainBudgetEvents;
        int share = Allegiance.Server.ServerHost.DrainFairShareEvents;

        var byOrdinal = new Dictionary<ulong, Arrival>();
        foreach (var arrival in journal.Arrivals)
        {
            if (arrival.Kind == 0 && !byOrdinal.TryAdd(arrival.Ordinal, arrival))
                return Fail(arrival.Tick, "arrival.ordinal", "unique", $"duplicate {arrival.Ordinal}");
        }
        var peers = journal.Arrivals.Where(a => a.Kind == 1).Select(a => a.Peer).Distinct().ToArray();

        var host = new Allegiance.Server.ServerHost { ReceiveDecouple = header.Decouple };
        ITransportSite site = host;
        long selectedChecks = 0, carryChecks = 0, chargeChecks = 0, refusalChecks = 0, fed = 0, emptyDrains = 0;
        var consumed = new HashSet<ulong>();
        try
        {
            for (int index = 0; index < journal.Segments.Count; index++)
            {
                var segment = journal.Segments[index];
                var begin = segment.Begin;
                if (segment.Drain is null || segment.End is null)
                    return Fail(begin.Tick, "segment.complete", "tick begin/drain/end", "missing record");
                var drain = segment.Drain;
                Allegiance.Server.ServerHost.DrainBudgetEvents = (long)begin.Budget;
                Allegiance.Server.ServerHost.DrainFairShareEvents = begin.FairShare;

                // Arrivals recorded during segment tick-1 are exactly the queue
                // contents this segment pulls; the tape's snapshot must agree.
                var arrivals = journal.Arrivals.Where(a => a.Tick == begin.Tick - 1).ToArray();
                if (arrivals.Length != begin.Snapshot)
                    return Fail(begin.Tick, "tick.events",
                        begin.Snapshot.ToString(), arrivals.Length.ToString());
                foreach (var arrival in arrivals)
                {
                    Feed(site, arrival);
                    fed++;
                    if (arrival.Kind == 0) consumed.Add(arrival.Ordinal);
                }
                foreach (var refusal in journal.Refusals.Where(r => r.Tick == begin.Tick - 1))
                {
                    long before = host.PacketsReceived;
                    FeedRefusal(site, refusal);
                    refusalChecks++;
                    if (host.PacketsReceived != before)
                        return Fail(begin.Tick, "refused.outcome", $"refused({refusal.Outcome})", "accepted");
                }

                var observed = new List<ITransportEvent>(drain.Selected.Count);
                int processed = host.Drain(observed.Add);
                if (processed != drain.Selected.Count)
                    return Fail(begin.Tick, "drain.selected_count",
                        drain.Selected.Count.ToString(), processed.ToString());
                if (drain.Selected.Count != segment.End.Selected)
                    return Fail(begin.Tick, "tickend.selected",
                        segment.End.Selected.ToString(), drain.Selected.Count.ToString());
                if (observed.Count != drain.Selected.Count)
                    return Fail(begin.Tick, "drain.selected_observed",
                        drain.Selected.Count.ToString(), observed.Count.ToString());

                for (int i = 0; i < observed.Count; i++)
                {
                    var (kind, peer) = Describe(observed[i]);
                    var expected = drain.Selected[i];
                    if (kind != expected.Kind)
                        return Fail(begin.Tick, $"selected[{i}].kind", expected.Kind.ToString(), kind.ToString());
                    if (peer != expected.Peer)
                        return Fail(begin.Tick, $"selected[{i}].peer", expected.Peer.ToString(), peer.ToString());
                    if (kind == 0)
                    {
                        if (!byOrdinal.TryGetValue(expected.Ordinal, out var fedArrival))
                            return Fail(begin.Tick, $"selected[{i}].ordinal", "known ordinal", expected.Ordinal.ToString());
                        var body = ((ReceivedEvt)observed[i]).Data;
                        if (!body.AsSpan().SequenceEqual(fedArrival.Body))
                            return Fail(begin.Tick, $"selected[{i}].body",
                                Convert.ToHexString(fedArrival.Body!), Convert.ToHexString(body));
                    }
                    selectedChecks++;
                }

                // Carry-over: lanes in rotation order, FIFO inside a lane.
                var pending = host.PendingLaneSnapshot();
                int expectedRows = drain.Lanes.Sum(l => l.Entries.Count);
                if (pending.Length != expectedRows)
                    return Fail(begin.Tick, "carry.count", expectedRows.ToString(), pending.Length.ToString());
                int row = 0;
                foreach (var lane in drain.Lanes)
                {
                    foreach (var entry in lane.Entries)
                    {
                        var (kind, peer) = Describe(pending[row].Event);
                        if (pending[row].Peer != lane.Peer)
                            return Fail(begin.Tick, $"carry[{row}].peer", lane.Peer.ToString(), pending[row].Peer.ToString());
                        if (peer != entry.Peer)
                            return Fail(begin.Tick, $"carry[{row}].peer", entry.Peer.ToString(), peer.ToString());
                        if (kind != entry.Kind)
                            return Fail(begin.Tick, $"carry[{row}].kind", entry.Kind.ToString(), kind.ToString());
                        if (kind == 0)
                        {
                            if (!byOrdinal.TryGetValue(entry.Ordinal, out var fedArrival))
                                return Fail(begin.Tick, $"carry[{row}].ordinal", "known ordinal", entry.Ordinal.ToString());
                            var body = ((ReceivedEvt)pending[row].Event).Data;
                            if (!body.AsSpan().SequenceEqual(fedArrival.Body))
                                return Fail(begin.Tick, $"carry[{row}].body",
                                    Convert.ToHexString(fedArrival.Body!), Convert.ToHexString(body));
                        }
                        row++;
                        carryChecks++;
                    }
                }
                int deferred = segment.End.Deferred;
                if (deferred != pending.Length)
                    return Fail(begin.Tick, "tickend.deferred", deferred.ToString(), pending.Length.ToString());
                if (segment.End.Empty != (drain.Selected.Count == 0 && pending.Length == 0))
                    return Fail(begin.Tick, "tickend.empty",
                        segment.End.Empty.ToString(), (drain.Selected.Count == 0 && pending.Length == 0).ToString());
                if (segment.End.Empty) emptyDrains++;
            }

            // Every queued arrival was fed exactly once, and the tape's last
            // segment left both the queue and every lane empty.
            if (fed != journal.Arrivals.Count)
                return Fail(0, "tape.arrivals", journal.Arrivals.Count.ToString(), fed.ToString());
            if (consumed.Count != byOrdinal.Count)
                return Fail(0, "tape.ordinals", byOrdinal.Count.ToString(), consumed.Count.ToString());
            if (host.PendingLaneSnapshot().Length != 0)
                return Fail(journal.Segments.Count > 0 ? journal.Segments[^1].Begin.Tick : 0,
                    "tape.lanes", "empty", "carried work remains");

            // Reservation charges: every recorded packet's charge is its body
            // length plus the fixed per-event overhead (P1023), for queued and
            // refused frames alike; and every peer's reserved bytes return to
            // zero once its events are handled.
            var overhead = Allegiance.Server.ServerHost.PerEventOverheadBytes;
            foreach (var arrival in journal.Arrivals.Where(a => a.Kind == 0))
            {
                chargeChecks++;
                long expectedCharge = arrival.Body!.Length + overhead;
                if (arrival.Charge != expectedCharge)
                    return Fail(arrival.Tick, "packet.charge", expectedCharge.ToString(), arrival.Charge.ToString());
            }
            foreach (var refusal in journal.Refusals)
            {
                chargeChecks++;
                long expectedCharge = refusal.Body.Length + overhead;
                if (refusal.Charge != expectedCharge)
                    return Fail(refusal.Tick, "refused.charge", expectedCharge.ToString(), refusal.Charge.ToString());
            }
            foreach (var peer in peers)
            {
                long reserved = host.BufferedBytesForPeer(new ConnectionId(peer));
                if (reserved != 0)
                    return Fail(journal.Segments.Count > 0 ? journal.Segments[^1].Begin.Tick : 0,
                        "reservation.released", "0", reserved.ToString());
            }

            return new ReplayResult
            {
                Segments = journal.Segments.Count,
                ArrivalsFed = fed,
                SelectedChecks = selectedChecks,
                CarryChecks = carryChecks,
                ChargeChecks = chargeChecks,
                RefusalChecks = refusalChecks,
                EmptyDrains = emptyDrains,
                OraclesMatch = oracles,
            };
        }
        finally
        {
            Allegiance.Server.ServerHost.DrainBudgetEvents = budget;
            Allegiance.Server.ServerHost.DrainFairShareEvents = share;
        }
    }

    private static void Feed(ITransportSite site, Arrival arrival)
    {
        switch (arrival.Kind)
        {
            case 1: site.OnPeerJoined(new ConnectionId(arrival.Peer), arrival.Name); break;
            case 2: site.OnPeerLeft(new ConnectionId(arrival.Peer)); break;
            case 3: site.OnSessionLost(); break;
            default:
                if (arrival.BodyKind == 0) site.OnReceiveOwned(new ConnectionId(arrival.Peer), arrival.Body!);
                else site.OnReceive(new ConnectionId(arrival.Peer), arrival.Body);
                break;
        }
    }

    private static void FeedRefusal(ITransportSite site, Refusal refusal)
    {
        if (refusal.BodyKind == 0) site.OnReceiveOwned(new ConnectionId(refusal.Peer), refusal.Body);
        else site.OnReceive(new ConnectionId(refusal.Peer), refusal.Body);
    }

    private static (byte Kind, uint Peer) Describe(ITransportEvent evt) => evt switch
    {
        ReceivedEvt r => ((byte)0, r.From.Value),
        PeerJoinedEvt j => ((byte)1, j.Id.Value),
        PeerLeftEvt l => ((byte)2, l.Id.Value),
        SessionLostEvt => ((byte)3, uint.MaxValue),
        _ => ((byte)0xff, uint.MaxValue),
    };

    private static string Hex(byte[] bytes) => Convert.ToHexString(bytes);

    private static ReplayResult Fail(ulong tick, string field, string expected, string actual)
        => new() { First = new ReplayMismatch(tick, field, expected, actual) };
}

/// <summary>
/// RS-H03 — the tape as playback providers see it: the recorded draws in tape
/// order, grouped by generator stream, exposed through
/// <see cref="IDrawSource"/> so <see cref="PlaybackRandom"/> can serve the exact
/// recorded bit patterns. A stream's draws keep their recorded ordinal, so a
/// skipped or extra draw at a caller is a stream/site/ordinal mismatch at that
/// caller; the caller that asks past the end of a stream gets a
/// <see cref="TapeDivergenceException"/> naming the site it asked for.
/// </summary>
public sealed class TapePlayback : IDrawSource
{
    private readonly Dictionary<ushort, List<RngDrawRecord>> _byStream = new();
    private readonly Dictionary<ushort, int> _cursor = new();

    public TapePlayback(JournalFile file)
    {
        foreach (var draw in file.Draws)
        {
            if (!_byStream.TryGetValue(draw.Stream, out var list)) _byStream[draw.Stream] = list = [];
            list.Add(draw);
        }
    }

    /// <summary>The recorded clock samples, ready for <see cref="PlaybackClock"/>.</summary>
    public static IEnumerable<(byte Source, ushort Site, long Bits)> Times(JournalFile file)
        => file.Times.Select(t => (t.Source, t.Site, t.Bits));

    public int Count(ushort stream) => _byStream.TryGetValue(stream, out var list) ? list.Count : 0;

    public RngDrawRecord Next(ushort stream)
    {
        int index = _cursor.TryGetValue(stream, out int c) ? c : 0;
        if (!_byStream.TryGetValue(stream, out var list) || index >= list.Count)
            throw new TapeDivergenceException(
                $"RngDraw missing at stream {stream}: the tape has {Count(stream)} draws, the caller asked for one more",
                stream, 0, index, "end of stream", "one more draw");
        _cursor[stream] = index + 1;
        return list[index];
    }
}
