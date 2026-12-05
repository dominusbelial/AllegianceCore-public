using System.Buffers.Binary;

namespace RsOracle.Diff;

/// <summary>RS-H05 — one raw record of an ALJ tape (framing plus its payload), kept
/// independent of the typed reader so the prefix reducer can rewrite a tape without
/// understanding every record's payload.</summary>
public sealed record AljRecord(int Index, ushort Kind, ulong Tick, uint? Peer, byte[] Payload);

/// <summary>
/// RS-H05 — the raw tape splitter used by the prefix reducer. It keeps the header
/// byte-for-byte and rebuilds the record stream with a caller-supplied filter, so a
/// minimized tape is still a valid tape the replay hosts accept.
/// </summary>
public sealed class AljTape
{
    public byte[] Header { get; }
    public IReadOnlyList<AljRecord> Records { get; }

    private AljTape(byte[] header, List<AljRecord> records)
    {
        Header = header;
        Records = records;
    }

    public static AljTape Read(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        if (data.Length < 13 || !data.AsSpan(0, 4).SequenceEqual("ALJ1"u8))
            throw new InvalidDataException("not an ALJ1 tape");
        int pos = 4;
        pos += 2;                       // format version
        pos += 2;                       // flags
        int shaLength = data[pos++];
        pos += shaLength;
        uint digestLength = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos));
        pos += 4 + (int)digestLength;
        byte[] header = data.AsSpan(0, pos).ToArray();
        var records = new List<AljRecord>();
        int index = 0;
        while (pos + 6 <= data.Length)
        {
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos));
            ushort kind = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pos + 4));
            int start = pos + 6;
            int end = start + (int)length;
            if (end > data.Length) break;
            byte[] payload = data.AsSpan(start, (int)length).ToArray();
            ulong tick = payload.Length >= 8 ? BinaryPrimitives.ReadUInt64LittleEndian(payload) : 0;
            uint? peer = kind switch
            {
                0x0001 or 0x0002 or 0x0004 or 0x0005 when payload.Length >= 12
                    => BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(8)),
                _ => null,
            };
            records.Add(new AljRecord(index++, kind, tick, peer, payload));
            pos = end;
        }
        return new AljTape(header, records);
    }

    public byte[] Rebuild(Func<AljRecord, bool> keep)
    {
        using var buffer = new MemoryStream();
        buffer.Write(Header);
        Span<byte> framing = stackalloc byte[6];
        foreach (var record in Records)
        {
            if (!keep(record)) continue;
            BinaryPrimitives.WriteUInt32LittleEndian(framing, (uint)record.Payload.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(framing[4..], record.Kind);
            buffer.Write(framing);
            buffer.Write(record.Payload);
        }
        return buffer.ToArray();
    }

    /// <summary>The console command ordinals an external trace can name.</summary>
    public IEnumerable<long> ConsoleOrdinals => Records
        .Where(r => r.Kind == 0x0300 && r.Payload.Length >= 16)
        .Select(r => (long)BinaryPrimitives.ReadUInt64LittleEndian(r.Payload.AsSpan(8)));

    /// <summary>The peers that appear in the tape (join/leave/packet/late-ready).</summary>
    public IEnumerable<uint> Peers => Records.Where(r => r.Peer is not null).Select(r => r.Peer!.Value).Distinct();
}
