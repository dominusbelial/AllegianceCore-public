using System.Buffers.Binary;
using System.IO.Compression;
using Allegiance.ClientCore.Session;
using Allegiance.Core.Model;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.Replay;

/// <summary>
/// MA-039 — plays one match recording into an offline <see cref="ConnectionSession"/>. The whole file is checked when
/// it is opened, then read block by block, so a long match does not have to fit in memory. Every failure is a
/// <see cref="MatchRecordingRefusedException"/>.
/// <para>MA-039b: a recording of any other game version plays too, if this game reads its messages the same way
/// (<see cref="MatchRecordingLayout"/>) and has the same static core. The core is the only thing about the match that
/// the client loads itself: the server sends the whole map (sectors, stations, asteroids, alephs) as messages, so it is
/// in the file.</para>
/// </summary>
public sealed class MatchReplay : IDisposable
{
    private const int MaxPacketBytes = 16 * 1024 * 1024;
    private readonly FileStream _file;
    private byte[] _block = [], _packed = [], _packet = [];
    private int _blocksRead, _at, _length;
    private long _nextTime;
    private int _nextSize = -1;
    private bool _joined, _coreChecked;
    private readonly bool _otherVersion;
    private readonly HashSet<(string Name, int Version)> _cores = [];

    public MatchRecordingHeader Header { get; }
    public long DurationMicroseconds => Header.DurationMicroseconds;
    public long PositionMicroseconds { get; private set; }
    /// <summary>FS1 — a base was destroyed, by whom (-1: not a ship) and when.</summary>
    public readonly record struct FallenBase(long At, short Station, short Launcher);
    /// <summary>The last base destroyed in this recording.</summary>
    public FallenBase? LastFallenBase { get; private set; }
    /// <summary>FS1 — the clock may run on for this long after the end, so that what the last message began can end.</summary>
    public long Tail { get; set; }
    /// <summary>Everything in the file has been played.</summary>
    public bool Finished => _nextSize < 0 && PositionMicroseconds >= DurationMicroseconds;

    /// <param name="gameVersion">This build, only to know whether another one made the file.</param>
    /// <param name="changed">The layouts this game reads; null for <see cref="MatchRecordingLayout.Changed"/>.</param>
    public MatchReplay(string path, string gameVersion, IReadOnlyDictionary<ushort, byte>? changed = null)
    {
        FileStream? file = null;
        try
        {
            file = _file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            Header = MatchRecordingHeader.Read(file, changed: changed);
            _otherVersion = Header.GameVersion != gameVersion;
            Inspect(changed);
            if (file.Position != file.Length) throw MatchRecordingHeader.Damaged();
            Rewind();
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

    /// <summary>Go through the whole body once: every record is sound, and what it holds can be read here.</summary>
    private void Inspect(IReadOnlyDictionary<ushort, byte>? changed)
    {
        var held = new HashSet<ushort>();
        var missions = new List<byte[]>();
        for (Next(); _nextSize >= 0; Next())
        {
            for (int end = _at + _nextSize; _at < end;)
            {
                if (end - _at < FedMessageHeader.HeaderSize) throw MatchRecordingHeader.Damaged();
                int size = BinaryPrimitives.ReadUInt16LittleEndian(_block.AsSpan(_at));
                ushort id = BinaryPrimitives.ReadUInt16LittleEndian(_block.AsSpan(_at + 2));
                if (size < FedMessageHeader.HeaderSize || size > end - _at) throw MatchRecordingHeader.Damaged();
                held.Add(id);
                if (id == StationDestroyed.Fmid && size >= StationDestroyed.FixedSize)
                    LastFallenBase = new(_nextTime, BinaryPrimitives.ReadInt16LittleEndian(_block.AsSpan(_at + 4)), BinaryPrimitives.ReadInt16LittleEndian(_block.AsSpan(_at + 6)));
                if (id == MissionDef.Fmid) missions.Add(_block.AsSpan(_at, size).ToArray());
                _at += size;
            }
        }
        // Format 1 has no list of its messages, so this is where a file of that format is found out.
        if (MatchRecordingLayout.Problem(Header, held, changed) is { } problem) throw new MatchRecordingRefusedException(problem);
        foreach (var message in missions)
        {
            try { var mission = MissionDef.Decode(message); _cores.Add((mission.SzIGCStaticFile, mission.VerIgcCore)); }
            catch (Exception ex) when (ex is ArgumentException or InvalidDataException or IndexOutOfRangeException)
            { throw new MatchRecordingRefusedException(MatchRecordingHeader.Damaged().Message, ex); }
        }
    }

    /// <summary>Find the match's static core on this computer and make sure its numbers still mean the same. Playback
    /// does this itself with the session's own loader; the game asks earlier, before it leaves the list.</summary>
    /// <returns>The core to draw the match with; null when the recording names none.</returns>
    public StaticCore? CheckCore(Func<string, StaticCore?> load)
    {
        StaticCore? found = null;
        foreach (var (name, version) in _cores)
        {
            try { found = load(name); }
            catch (Exception ex)   // whatever a broken core file does to its reader
            { throw new MatchRecordingRefusedException($"This recording needs the game data \"{name}\", which cannot be read.", ex); }
            if (found is null)
                throw new MatchRecordingRefusedException($"This recording needs the game data \"{name}\", which is not installed.");
            // A format 1 file has only the server's version word. A text core and a binary one do not go together in
            // ClientWorld.Apply(JoinedMission) either, whatever they contain.
            bool same = Header.CoreContent == 0 ? found.Version == version
                : MatchRecordingCore.Content(found) == Header.CoreContent
                    && (found.Version == version || StaticCoreCache.TextVersion != found.Version && StaticCoreCache.TextVersion != version);
            if (!same)
                throw new MatchRecordingRefusedException($"This recording used another version of the game data \"{name}\".");
        }
        _coreChecked = true;
        return found;
    }

    /// <summary>Play every delivery up to <paramref name="microseconds"/> and set the session's clock there.</summary>
    public void AdvanceTo(ConnectionSession session, long microseconds)
    {
        if (!_coreChecked) CheckCore(session.World.MissionCoreResolver);
        PositionMicroseconds = Math.Clamp(microseconds, PositionMicroseconds, DurationMicroseconds + Tail);
        while (_nextSize >= 0 && _nextTime <= PositionMicroseconds)
        {
            Deliver(session);
            // The layouts matched, so this cannot happen; if it does, the rest of the picture cannot be trusted.
            if (_otherVersion && session.MalformedMessageCount > 0)
                throw new MatchRecordingRefusedException("This recording does not fit this version of the game, so playback was stopped.");
            Next();
        }
        session.World.NowSeconds = () => PositionMicroseconds / 1_000_000d;
    }

    /// <summary>SD1 — back to the start. The caller plays on into a fresh session: what the old one knows cannot be
    /// taken back.</summary>
    public void Rewind()
    {
        _file.Position = MatchRecordingHeader.Size;
        _blocksRead = _at = _length = 0;
        _nextTime = PositionMicroseconds = 0;
        _joined = false;
        Next();
    }

    /// <summary>FS1 — only the clock goes on; what was recorded in between is not played.</summary>
    public void Pass(ConnectionSession session, long microseconds)
    {
        PositionMicroseconds = Math.Clamp(microseconds, PositionMicroseconds, DurationMicroseconds + Tail);
        session.World.NowSeconds = () => PositionMicroseconds / 1_000_000d;
    }

    private void Deliver(ConnectionSession session)
    {
        if (_packet.Length < _nextSize + FedPacket.CrcWidth) _packet = new byte[_nextSize + FedPacket.CrcWidth];
        int size = 0;
        for (int end = _at + _nextSize; _at < end;)
        {
            var message = _block.AsSpan(_at, BinaryPrimitives.ReadUInt16LittleEndian(_block.AsSpan(_at)));
            _at += message.Length;
            // A newer game may record messages this one does not know, or knows but does not record.
            if (!MatchRecordingPrivacy.Recorded.Contains(BinaryPrimitives.ReadUInt16LittleEndian(message[2..]))) continue;
            message.CopyTo(_packet.AsSpan(size));
            size += message.Length;
        }
        if (size == 0) return;
        if (BinaryPrimitives.ReadUInt16LittleEndian(_packet.AsSpan(2)) == LogonAck.Fmid)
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
