using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;
using RsOracle.Runner;

namespace RsOracle.Diff;

/// <summary>RS-H05 — one divergence: the tick, the component that first differed,
/// the stage/family when it is a state hash, the peer/byte when it is an offer, and
/// the RNG span (stream/site/ordinal) when it is a draw.</summary>
public sealed record Divergence(
    long Tick,
    string Component,
    string? Stage,
    uint? Peer,
    string? Field,
    string? Expected,
    string? Actual,
    int? Offset,
    int? Fmid,
    ushort? RngStream,
    ushort? RngSite,
    long? RngOrdinal,
    string? Message)
{
    public string ToJson()
    {
        var sb = new StringBuilder(256);
        sb.Append("{\"tick\":").Append(Tick)
          .Append(",\"component\":\"").Append(Component).Append('"');
        if (Stage is not null) sb.Append(",\"stage\":\"").Append(Stage).Append('"');
        if (Peer is not null) sb.Append(",\"peer\":").Append(Peer);
        if (Field is not null) sb.Append(",\"field\":\"").Append(Field.Replace("\"", "\\\"")).Append('"');
        if (Expected is not null) sb.Append(",\"expected\":\"").Append(Expected.Replace("\"", "\\\"")).Append('"');
        if (Actual is not null) sb.Append(",\"actual\":\"").Append(Actual.Replace("\"", "\\\"")).Append('"');
        if (Offset is not null) sb.Append(",\"offset\":").Append(Offset);
        if (Fmid is not null) sb.Append(",\"fmid\":").Append(Fmid);
        if (RngStream is not null) sb.Append(",\"rngStream\":").Append(RngStream);
        if (RngSite is not null) sb.Append(",\"rngSite\":").Append(RngSite);
        if (RngOrdinal is not null) sb.Append(",\"rngOrdinal\":").Append(RngOrdinal);
        if (Message is not null) sb.Append(",\"message\":\"").Append(Message.Replace("\"", "\\\"")).Append('"');
        return sb.Append('}').ToString();
    }

    /// <summary>The identity a prefix reduction must preserve: the component, stage and
    /// field/peer/offset — the tick may move when earlier ticks are dropped.</summary>
    public string Signature => $"{Component}|{Stage}|{Peer}|{Field}|{Offset}|{Fmid}|{RngStream}|{RngSite}|{RngOrdinal}";
}

/// <summary>RS-H05 — the comparison of two tick lines, in the plan's order:
/// admission first, then the state hashes in stage order, then offers, then
/// callbacks (with the RNG/time/external spans as extra components).</summary>
public static class FirstDiff
{
    public static Divergence? Compare(TickLine left, TickLine right, string leftName, string rightName)
    {
        if (left.Tick != right.Tick) return Diff((long)left.Tick, "tick", null, null,
            left.Tick.ToString(CultureInfo.InvariantCulture), right.Tick.ToString(CultureInfo.InvariantCulture));
        if (left.ManifestDigest != right.ManifestDigest) return Diff((long)left.Tick, "manifest", null, null,
            left.ManifestDigest, right.ManifestDigest);

        if (left.Admission != right.Admission)
            return Diff((long)left.Tick, "admission.selected", null, null, left.Admission, right.Admission,
                message: FirstSelected(left.Selected, right.Selected));
        if (left.Carry != right.Carry) return Diff((long)left.Tick, "admission.carry", null, null, left.Carry, right.Carry);
        if (left.Charges != right.Charges) return Diff((long)left.Tick, "admission.charges", null, null, left.Charges, right.Charges);
        if (left.Counts != right.Counts) return Diff((long)left.Tick, "admission.counts", null, null, left.Counts, right.Counts);

        int stateCount = Math.Max(left.State.Count, right.State.Count);
        for (int i = 0; i < stateCount; i++)
        {
            var a = i < left.State.Count ? left.State[i] : default;
            var b = i < right.State.Count ? right.State[i] : default;
            if (a.Digest != b.Digest || a.Stage != b.Stage)
                return Diff((long)left.Tick, $"state[{i}]", a.Stage ?? b.Stage, null,
                    $"{a.Stage}:{a.Digest}", $"{b.Stage}:{b.Digest}");
        }

        int offerCount = Math.Max(left.Offers.Count, right.Offers.Count);
        for (int i = 0; i < offerCount; i++)
        {
            var a = i < left.Offers.Count ? left.Offers[i] : default;
            var b = i < right.Offers.Count ? right.Offers[i] : default;
            if (a.Peer != b.Peer || a.Stage != b.Stage || a.Digest != b.Digest)
                return Diff((long)left.Tick, $"offers[{i}]", a.Stage ?? b.Stage, a.Peer == 0 ? null : a.Peer,
                    $"{a.Peer}:{a.Stage}:{a.Digest}", $"{b.Peer}:{b.Stage}:{b.Digest}");
        }

        if (!left.Callbacks.SequenceEqual(right.Callbacks))
        {
            int i = 0;
            while (i < Math.Min(left.Callbacks.Count, right.Callbacks.Count) && left.Callbacks[i] == right.Callbacks[i]) i++;
            return Diff((long)left.Tick, $"callbacks[{i}]", "callbacks/whole", null,
                i < left.Callbacks.Count ? left.Callbacks[i] : "(end)",
                i < right.Callbacks.Count ? right.Callbacks[i] : "(end)");
        }

        if (left.Rng != right.Rng) return Diff((long)left.Tick, "rng", null, null, left.Rng, right.Rng);
        if (left.Time != right.Time) return Diff((long)left.Tick, "time", null, null, left.Time, right.Time);
        if (left.Ext != right.Ext)
            return Diff((long)left.Tick, "ext", null, null, left.Ext, right.Ext,
                message: FirstExternal(left.ExtDetail, right.ExtDetail));
        if (left.ExtState != right.ExtState)
            return Diff((long)left.Tick, "extState", null, null, left.ExtState, right.ExtState);
        return null;
    }

    /// <summary>RS-H05 — the selected-event-only comparison: the scheduler is common
    /// (its selection was applied directly), so only the simulated state and the
    /// offers it produced are compared.</summary>
    public static Divergence? CompareSelected(TickLine left, TickLine right)
    {
        int stateCount = Math.Max(left.State.Count, right.State.Count);
        for (int i = 0; i < stateCount; i++)
        {
            var a = i < left.State.Count ? left.State[i] : default;
            var b = i < right.State.Count ? right.State[i] : default;
            if (a.Digest != b.Digest || a.Stage != b.Stage)
                return Diff((long)left.Tick, $"state[{i}]", a.Stage ?? b.Stage, null,
                    $"{a.Stage}:{a.Digest}", $"{b.Stage}:{b.Digest}");
        }
        int offerCount = Math.Max(left.Offers.Count, right.Offers.Count);
        for (int i = 0; i < offerCount; i++)
        {
            var a = i < left.Offers.Count ? left.Offers[i] : default;
            var b = i < right.Offers.Count ? right.Offers[i] : default;
            if (a.Peer != b.Peer || a.Digest != b.Digest)
                return Diff((long)left.Tick, $"offers[{i}]", a.Stage ?? b.Stage, a.Peer == 0 ? null : a.Peer,
                    $"{a.Peer}:{a.Stage}:{a.Digest}", $"{b.Peer}:{b.Stage}:{b.Digest}");
        }
        return null;
    }

    private static string FirstSelected(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        int count = Math.Min(a.Count, b.Count);
        for (int i = 0; i < count; i++)
            if (a[i] != b[i]) return $"event #{i}: {a[i]} != {b[i]}";
        return a.Count == b.Count ? "(same prefix)" : $"selected count {a.Count} != {b.Count}";
    }

    private static string FirstExternal(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        int count = Math.Min(a.Count, b.Count);
        for (int i = 0; i < count; i++)
            if (a[i] != b[i]) return $"external #{i}: {a[i]} != {b[i]}";
        return a.Count == b.Count ? "(same prefix)" : $"external count {a.Count} != {b.Count}";
    }

    private static Divergence Diff(long tick, string component, string? stage, uint? peer,
        string expected, string actual, string? message = null)
        => new(tick, component, stage, peer, null, expected, actual, null, null, null, null, null, message);

    /// <summary>RS-H05 — the RNG caller divergence (a skipped draw): the exception the
    /// playback provider raised names the tick, stream, site and ordinal.</summary>
    public static Divergence FromRng(long tick, ushort stream, ushort site, long ordinal,
        string expected, string actual, string message, string? stage = null)
        => new(tick, "rng.draw", stage, null, $"site {site}", expected, actual, null, null,
            stream, site, ordinal, message);

    // ── state drill-down ──────────────────────────────────────────────────

    /// <summary>One labelled canonical span from a dump file.</summary>
    public sealed record DumpEntry(string Name, int Offset, int Length, string Hex);

    public static IReadOnlyList<DumpEntry> ReadDump(string path)
    {
        var entries = new List<DumpEntry>();
        foreach (string line in File.ReadLines(path))
        {
            if (line.Length == 0 || line[0] == '#') continue;
            var parts = line.Split('\t');
            if (parts.Length != 4) continue;
            entries.Add(new DumpEntry(parts[0], int.Parse(parts[1], CultureInfo.InvariantCulture),
                int.Parse(parts[2], CultureInfo.InvariantCulture), parts[3]));
        }
        return entries;
    }

    /// <summary>
    /// RS-H05 — drill into a differing state hash: compare the labelled canonical
    /// spans of both sides in writer order and report the first field that differs,
    /// its absolute canonical byte offset, the first differing byte inside it, and the
    /// old/new bytes (and their integer/float readings when the width allows).
    /// </summary>
    public static Divergence? DrillDown(string leftDump, string rightDump, long tick, string stage)
    {
        var a = ReadDump(leftDump);
        var b = ReadDump(rightDump);
        int count = Math.Max(a.Count, b.Count);
        for (int i = 0; i < count; i++)
        {
            var ea = i < a.Count ? a[i] : null;
            var eb = i < b.Count ? b[i] : null;
            if (ea is null || eb is null || ea.Name != eb.Name || ea.Hex != eb.Hex)
            {
                string name = ea?.Name ?? eb?.Name ?? "(missing)";
                byte[] ba = ea is null ? [] : Convert.FromHexString(ea.Hex);
                byte[] bb = eb is null ? [] : Convert.FromHexString(eb.Hex);
                int diffAt = 0;
                int limit = Math.Min(ba.Length, bb.Length);
                while (diffAt < limit && ba[diffAt] == bb[diffAt]) diffAt++;
                return new Divergence(tick, "state.field", stage, null, name,
                    Describe(ba), Describe(bb),
                    (ea?.Offset ?? eb?.Offset ?? 0) + diffAt,
                    null, null, null, null,
                    $"field '{name}' first differs at byte {diffAt} of {Math.Max(ba.Length, bb.Length)}"
                    + $" (canonical offset {(ea?.Offset ?? eb?.Offset ?? 0) + diffAt}): {Describe(ba)} != {Describe(bb)}");
            }
        }
        return null;
    }

    private static string Describe(byte[] bytes)
    {
        if (bytes.Length == 0) return "(none)";
        string hex = Convert.ToHexString(bytes);
        if (bytes.Length == 4)
        {
            uint u = BinaryPrimitives.ReadUInt32LittleEndian(bytes);
            float f = BitConverter.Int32BitsToSingle((int)u);
            return $"{hex} u32={u} f32={f.ToString("R", CultureInfo.InvariantCulture)}";
        }
        if (bytes.Length == 8)
        {
            ulong u = BinaryPrimitives.ReadUInt64LittleEndian(bytes);
            double d = BitConverter.Int64BitsToDouble((long)u);
            return $"{hex} u64={u} f64={d.ToString("R", CultureInfo.InvariantCulture)}";
        }
        if (bytes.Length == 2)
            return $"{hex} i16={BinaryPrimitives.ReadInt16LittleEndian(bytes)}";
        return hex;
    }

    // ── offer byte drill-down ─────────────────────────────────────────────

    public sealed record OfferPacket(ulong Tick, uint Peer, int Key, bool Guaranteed, byte[] Bytes);

    /// <summary>Read an <c>ALLEGIANCE_RSH04_OFFER_BYTES</c> side file: 31-byte header
    /// (u32 payload len, u64 tick, u32 peer, u8 lane, u8 guarantee, i32 key, u32 byte
    /// length, u32 category, 1 pad byte) then the packet bytes.</summary>
    public static List<OfferPacket> ReadOffers(string path)
    {
        var list = new List<OfferPacket>();
        byte[] data = File.ReadAllBytes(path);
        int pos = 0;
        while (pos + 31 <= data.Length)
        {
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos));
            ulong tick = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(pos + 4));
            uint peer = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos + 12));
            byte guarantee = data[pos + 17];
            int key = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(pos + 18));
            uint byteLength = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos + 22));
            int start = pos + 31;
            int end = start + (int)byteLength;
            if (end > data.Length) break;
            list.Add(new OfferPacket(tick, peer, key, guarantee != 0, data.AsSpan(start, (int)byteLength).ToArray()));
            pos = end;
        }
        return list;
    }

    /// <summary>
    /// RS-H05 — drill into a differing offer: pair the packets of the divergent
    /// (tick, peer) in delivery order, find the first differing byte, decode the FMID
    /// of the message that byte falls in, and return the old/new byte.
    /// </summary>
    public static Divergence? OfferDrillDown(string leftPath, string rightPath, long tick, uint peer)
    {
        var left = ReadOffers(leftPath).Where(p => (long)p.Tick == tick && p.Peer == peer).ToList();
        var right = ReadOffers(rightPath).Where(p => (long)p.Tick == tick && p.Peer == peer).ToList();
        int count = Math.Min(left.Count, right.Count);
        for (int i = 0; i < count; i++)
        {
            var a = left[i];
            var b = right[i];
            if (a.Bytes.AsSpan().SequenceEqual(b.Bytes)) continue;
            int offset = 0;
            int limit = Math.Min(a.Bytes.Length, b.Bytes.Length);
            while (offset < limit && a.Bytes[offset] == b.Bytes[offset]) offset++;
            int fmid = DecodeFmid(a.Bytes, offset, out int messageOffset);
            return new Divergence(tick, "offer.byte", "offers/whole", peer, $"fmid {fmid}",
                $"0x{a.Bytes[offset]:X2} at offset {offset}", $"0x{b.Bytes[offset]:X2} at offset {offset}",
                offset, fmid, null, null, null,
                $"offer packet #{i} (key {a.Key}) first differs at byte offset {offset}"
                + (messageOffset >= 0 ? $" inside the message at +{messageOffset}" : "") + $", FMID {fmid}");
        }
        if (left.Count != right.Count)
            return new Divergence(tick, "offer.count", "offers/whole", peer, null,
                left.Count.ToString(CultureInfo.InvariantCulture), right.Count.ToString(CultureInfo.InvariantCulture),
                null, null, null, null, null, "offer packet count differs");
        return null;
    }

    /// <summary>Decode the FMID of the message that contains <paramref name="offset"/>.
    /// A packet is a flat concatenation of messages, each starting with u16 cbmsg and
    /// u16 fmid (Messages.cpp framing). Returns -1 when the offset is not inside a
    /// well-formed message.</summary>
    public static int DecodeFmid(byte[] packet, int offset, out int messageOffset)
    {
        int pos = 0;
        while (pos + 4 <= packet.Length)
        {
            int cbmsg = BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(pos));
            if (cbmsg < 4 || pos + cbmsg > packet.Length) break;
            if (offset >= pos && offset < pos + cbmsg)
            {
                messageOffset = pos;
                return BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(pos + 2));
            }
            pos += cbmsg;
        }
        messageOffset = -1;
        return -1;
    }
}

/// <summary>RS-H05 — read the child's tick line JSON back into a <see cref="TickLine"/>.</summary>
public static class TickLines
{
    public static TickLine Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var state = root.GetProperty("state").EnumerateArray()
            .Select(e => new StateLine(0, e.GetProperty("stage").GetString()!, e.GetProperty("digest").GetString()!)).ToList();
        var offers = root.GetProperty("offers").EnumerateArray()
            .Select(e => new OfferLine(e.GetProperty("peer").GetUInt32(), 0,
                e.GetProperty("stage").GetString()!, e.GetProperty("digest").GetString()!)).ToList();
        return new TickLine(
            root.GetProperty("tick").GetUInt64(),
            root.GetProperty("manifestDigest").GetString() ?? "",
            root.GetProperty("admission").GetString() ?? "",
            root.GetProperty("carry").GetString() ?? "",
            root.GetProperty("charges").GetString() ?? "",
            root.GetProperty("counts").GetString() ?? "",
            root.GetProperty("selected").EnumerateArray().Select(e => e.GetString()!).ToList(),
            state, offers,
            root.GetProperty("callbacks").EnumerateArray().Select(e => e.GetString()!).ToList(),
            root.GetProperty("rng").GetString() ?? "",
            root.GetProperty("time").GetString() ?? "",
            root.GetProperty("ext").GetString() ?? "",
            root.GetProperty("extState").GetString() ?? "",
            root.GetProperty("extDetail").EnumerateArray().Select(e => e.GetString()!).ToList());
    }
}
