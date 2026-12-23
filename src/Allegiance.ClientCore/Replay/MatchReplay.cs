using System.Buffers.Binary;
using System.IO.Compression;
using Allegiance.ClientCore.Session;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.Replay;

/// <summary>
/// MA-039 — plays one match recording into an offline <see cref="ConnectionSession"/>. The whole file is checked when
/// it is opened, then read block by block, so a long match does not have to fit in memory. Every failure is a
/// <see cref="MatchRecordingRefusedException"/>.
/// </summary>
public sealed class MatchReplay : IDisposable
{
    private const int MaxPacketBytes = 16 * 1024 * 1024;
    private readonly FileStream _file;
    private byte[] _block = [], _packed = [], _packet = [];
    private int _blocksRead, _at, _length;
    private long _nextTime;
    private int _nextSize = -1;
    private bool _joined;

    public MatchRecordingHeader Header { get; }
    public long DurationMicroseconds => Header.DurationMicroseconds;
    public long PositionMicroseconds { get; private set; }
    /// <summary>Everything in the file has been played.</summary>
    public bool Finished => _nextSize < 0 && PositionMicroseconds >= DurationMicroseconds;

    public MatchReplay(string path, string gameVersion)
    {
        FileStream? file = null;
        try
        {
            file = _file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            Header = MatchRecordingHeader.Read(file, gameVersion);
            for (int i = 0; i < Header.Blocks; i++) ReadPacked(out _);
            if (file.Position != file.Length) throw MatchRecordingHeader.Damaged();
            file.Position = MatchRecordingHeader.Size;
            Next();
        }
        catch (Exception ex)
        {
            file?.Dispose();
            if (ex is MatchRecordingRefusedException) throw;
            if (ex is IOException or UnauthorizedAccessException or ArgumentException)
                throw new MatchRecordingRefusedException("This recording cannot be opened.", ex);
            throw;
        }
    }

    /// <summary>Play every delivery up to <paramref name="microseconds"/> and set the session's clock there.</summary>
    public void AdvanceTo(ConnectionSession session, long microseconds)
    {
        PositionMicroseconds = Math.Clamp(microseconds, PositionMicroseconds, DurationMicroseconds);
        while (_nextSize >= 0 && _nextTime <= PositionMicroseconds)
        {
            Deliver(session);
            Next();
        }
        session.World.NowSeconds = () => PositionMicroseconds / 1_000_000d;
    }

    private void Deliver(ConnectionSession session)
    {
        int size = _nextSize;
        if (_packet.Length < size + FedPacket.CrcWidth) _packet = new byte[size + FedPacket.CrcWidth];
        _block.AsSpan(_at, size).CopyTo(_packet);
        _at += size;
        if (size >= FedMessageHeader.HeaderSize && BinaryPrimitives.ReadUInt16LittleEndian(_packet.AsSpan(2)) == LogonAck.Fmid)
        {
            // A second logon in one match is a reconnect: the live client cleared its world and the server sent it again.
            if (_joined) lock (session.Gate) session.World.ResetPreservingMissionIdentity();
            _joined = true;
        }
        BinaryPrimitives.WriteUInt32LittleEndian(_packet.AsSpan(size), FedMsgCrc.Compute(_packet.AsSpan(0, size)));
        session.ReplayPacket(_packet.AsSpan(0, size + FedPacket.CrcWidth), _nextTime / 1000);
    }

    private void Next()
    {
        _nextSize = -1;
        while (_at >= _length)
        {
            if (_blocksRead == Header.Blocks) return;
            NextBlock();
        }
        long delta = ReadVarint(), size = ReadVarint();
        if (delta < 0 || delta > DurationMicroseconds - _nextTime || size is < 1 or > MaxPacketBytes || size > _length - _at)
            throw MatchRecordingHeader.Damaged();
        _nextTime += delta;
        _nextSize = (int)size;
    }

    private void NextBlock()
    {
        int packed, raw;
        try { packed = ReadPacked(out raw); }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        { throw new MatchRecordingRefusedException("This recording can no longer be read.", ex); }
        if (_block.Length < raw) _block = new byte[raw];
        // Decoding into exactly the promised size bounds what a crafted file can unpack to.
        if (!BrotliDecoder.TryDecompress(_packed.AsSpan(0, packed), _block.AsSpan(0, raw), out int got) || got != raw)
            throw MatchRecordingHeader.Damaged();
        _at = 0;
        _length = raw;
        _blocksRead++;
    }

    private int ReadPacked(out int raw)
    {
        Span<byte> head = stackalloc byte[MatchRecordingHeader.BlockHeadSize];
        if (_file.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) < head.Length) throw MatchRecordingHeader.Truncated();
        raw = BinaryPrimitives.ReadInt32LittleEndian(head);
        int packed = BinaryPrimitives.ReadInt32LittleEndian(head[4..]);
        if (raw is < 1 or > MatchRecordingHeader.MaxBlockBytes || packed is < 1 or > MatchRecordingHeader.MaxBlockBytes)
            throw MatchRecordingHeader.Damaged();
        if (packed > _file.Length - _file.Position) throw MatchRecordingHeader.Truncated();
        if (_packed.Length < packed) _packed = new byte[packed];
        _file.ReadExactly(_packed, 0, packed);
        Span<byte> sum = stackalloc byte[8];
        MatchRecordingHeader.Checksum(_packed.AsSpan(0, packed), sum);
        if (!sum.SequenceEqual(head[8..])) throw MatchRecordingHeader.Damaged();
        return packed;
    }

    private long ReadVarint()
    {
        long value = 0;
        for (int shift = 0; shift < 63; shift += 7)
        {
            if (_at >= _length) break;
            byte b = _block[_at++];
            value |= (long)(b & 0x7F) << shift;
            if (b < 0x80) return value;
        }
        throw MatchRecordingHeader.Damaged();
    }

    public void Dispose() => _file.Dispose();
}
