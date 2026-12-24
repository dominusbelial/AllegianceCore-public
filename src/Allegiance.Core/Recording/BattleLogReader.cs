using System.Buffers.Binary;
using System.IO.Compression;

namespace Allegiance.Core.Recording;

/// <summary>SB1 — the ships and missiles of one block, about two seconds of match.</summary>
public sealed record BattleLogPoses(IReadOnlyList<BattleLogTick> Ticks, IReadOnlyList<BattleLogRun> Runs);

/// <summary>SB1 — reads a battle log. Opening it walks the block heads only, so an unread part costs nothing. A file cut
/// off anywhere gives every block before the cut.</summary>
public sealed class BattleLogReader : IDisposable
{
    private readonly Stream _file;
    private readonly List<BattleLogBlock> _blocks = [];
    private readonly long _written;             // the length the writer noted last

    public BattleLogReader(string path) : this(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16)) { }

    public BattleLogReader(Stream file)
    {
        _file = file;
        try
        {
            Span<byte> head = stackalloc byte[BattleLogFormat.FileHead];
            if (!Fill(head) || !head[..8].SequenceEqual(BattleLogFormat.Magic)) throw new InvalidDataException("not a battle log");
            ushort version = BinaryPrimitives.ReadUInt16LittleEndian(head[8..]);
            if (version != BattleLogFormat.Version) throw new InvalidDataException($"battle log version {version} is not known to this program");
            if (BinaryPrimitives.ReadUInt32LittleEndian(head[60..]) == BattleLogFormat.Checksum(head[..60]))
            {
                Status = (BattleLogStatus)head[10];
                MissedTicks = BinaryPrimitives.ReadUInt32LittleEndian(head[12..]);
                _written = BinaryPrimitives.ReadInt64LittleEndian(head[32..]);
            }
            long at = BattleLogFormat.FileHead;
            Span<byte> blockHead = stackalloc byte[BattleLogFormat.BlockHead];
            while (true)
            {
                _file.Position = at;
                if (!Fill(blockHead) || !BattleLogFormat.TryReadBlockHead(blockHead, at, out var block)) break;
                long next = at + BattleLogFormat.BlockHead + block.PackedBytes;
                if (next > _file.Length) break;
                _blocks.Add(block);
                at = next;
            }
            BytesLost = _file.Length - at;
            if (_blocks.Count == 0 || _blocks[0].Kind != BattleLogBlockKind.Map) throw new InvalidDataException("the battle log has no map; it was cut off at its very start");
            Map = BattleLogMap.FromJson(Read(_blocks[0]));
        }
        catch { file.Dispose(); throw; }
    }

    public BattleLogMap Map { get; }
    public BattleLogStatus Status { get; }
    public uint MissedTicks { get; }
    /// <summary>Bytes at the end that belong to no whole block.</summary>
    public long BytesLost { get; }
    /// <summary>False for a file that was closed at the end of the match and is whole.</summary>
    public bool CutOff => Status == BattleLogStatus.Open || BytesLost > 0 || Length < _written;
    public long Length => _file.Length;
    public IReadOnlyList<BattleLogBlock> Blocks => _blocks;
    /// <summary>Match time of the last tick in the file. The tick that ends a match has events but no places any more, so
    /// a whole file goes on to the last of those.</summary>
    public double EndMs
    {
        get
        {
            double poses = _blocks.LastOrDefault(b => b.Kind == BattleLogBlockKind.Poses).ToMs;
            // Rounded as the events' own times are.
            double events = Math.Round(_blocks.LastOrDefault(b => b.Kind == BattleLogBlockKind.Events).ToMs * 100) / 100;
            return Status == BattleLogStatus.Closed && !CutOff ? Math.Max(poses, events) : poses;
        }
    }

    public static bool IsBattleLog(string path)
    {
        using var file = File.OpenRead(path);
        Span<byte> head = stackalloc byte[8];
        return file.ReadAtLeast(head, 8, throwOnEndOfStream: false) == 8 && head.SequenceEqual(BattleLogFormat.Magic);
    }

    public void ReadEvents(in BattleLogBlock block, List<BattleLogEvent> into)
    {
        var from = new Unpacker(Read(block));
        long time = 0;
        while (!from.AtEnd) into.Add(BattleLogFormat.TakeEvent(ref from, ref time));
    }

    public BattleLogPoses ReadPoses(in BattleLogBlock block)
    {
        const int columns = 14;
        var from = new Unpacker(Read(block));
        var ticks = new List<BattleLogTick>();
        long time = 0, wall = 0;
        uint tick = 0;
        for (int n = from.Count(BattleLogWriter.TicksPerBlock); n > 0; n--)
        {
            tick += (uint)from.Unsigned();
            time += from.Signed();
            wall += from.Signed();
            ticks.Add(new(tick, time / 100.0, wall, from.Unsigned() / 10000f));
        }
        var runs = new BattleLogRun[from.Count(1 << 20)];
        var values = new int[runs.Length][];
        for (int r = 0; r < runs.Length; r++)
        {
            var run = runs[r] = new()
            {
                Thing = (BattleLogThing)from.Byte(), Id = (int)from.Signed(), Side = (short)from.Signed(),
                Type = (short)from.Signed(), Sector = (short)from.Signed(), Start = from.Count(ticks.Count),
            };
            run.Samples = new BattleLogSample[from.Count(ticks.Count - run.Start)];
            values[r] = new int[run.Samples.Length * columns];
        }
        for (int c = 0; c < columns; c++)
            for (int r = 0; r < runs.Length; r++)
                for (int i = 0; i < runs[r].Samples.Length; i++)
                    values[r][i * columns + c] = (int)(from.Signed() + BattleLogWriter.Expect(values[r], ticks, runs[r].Start, i, c));
        for (int r = 0; r < runs.Length; r++)
            for (int i = 0; i < runs[r].Samples.Length; i++)
            {
                var v = values[r].AsSpan(i * columns, columns);
                runs[r].Samples[i] = new(new(v[3] / 100f, v[4] / 100f, v[5] / 100f), new(v[0] / 100f, v[1] / 100f, v[2] / 100f),
                    BattleLogFormat.UnpackAttitude(v[6], v[7], v[8], v[9]), v[10] / 1000f, v[11] / 1000f, v[12] / 1000f, (byte)v[13]);
            }
        return new(ticks, runs);
    }

    private byte[] Read(in BattleLogBlock block)
    {
        var packed = new byte[block.PackedBytes];
        _file.Position = block.Offset + BattleLogFormat.BlockHead;
        _file.ReadExactly(packed);
        if (BattleLogFormat.Checksum(packed) != block.Checksum) throw new InvalidDataException($"the battle log is damaged at byte {block.Offset}");
        var raw = new byte[block.RawBytes];
        if (!BrotliDecoder.TryDecompress(packed, raw, out int written) || written != raw.Length)
            throw new InvalidDataException($"the battle log is damaged at byte {block.Offset}");
        return raw;
    }

    private bool Fill(Span<byte> into) => _file.ReadAtLeast(into, into.Length, throwOnEndOfStream: false) == into.Length;

    public void Dispose() => _file.Dispose();
}
