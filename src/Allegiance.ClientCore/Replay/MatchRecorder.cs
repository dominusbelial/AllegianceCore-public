using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using Allegiance.Core.Model;
using Allegiance.Core.Wire;

namespace Allegiance.ClientCore.Replay;

public enum MatchRecorderState { Waiting, Recording, DiskFull, SizeLimit, Failed, Closed }

public sealed record MatchRecorderOptions
{
    public required MatchRecordingLibrary Library { get; init; }
    public required long LimitBytes { get; init; }
    public required string GameVersion { get; init; }
    /// <summary>Texts that must not reach the file: the password typed, the host connected to.</summary>
    public IReadOnlyList<string?> Secrets { get; init; } = [];
    /// <summary>The local player's side, read on the writer thread.</summary>
    public Func<short?>? Side { get; init; }
    /// <summary>The static core the client plays the match with, read on the writer thread.</summary>
    public Func<StaticCore?>? Core { get; init; }
    /// <summary>Map name to use when the server does not name one.</summary>
    public string? MapName { get; init; }
    /// <summary>
    /// RM1 — the map the client has for the mission it is in now (its mission parameters, where MISSIONDEF
    /// puts them: <c>ClientWorld.Mission.Params.SzCustomMapFile</c>), read on the writer thread. Used for a name
    /// that arrives after the file began.
    /// </summary>
    public Func<string?>? Map { get; init; }
    /// <summary>Test seam for a disk that fails.</summary>
    public Func<string, Stream>? Create { get; init; }
}

/// <summary>
/// MA-039 — records the matches of one connection, one file per match.
/// <para>The receive thread only copies each delivery into a growing buffer under a lock that is held for a copy or a
/// swap. A background thread takes the messages apart, drops and cleans what must not be kept
/// (<see cref="MatchRecordingPrivacy"/>), packs and writes. Nothing here can throw into, or wait for, the game: a
/// disk error ends the recording and is reported by <see cref="State"/>.</para>
/// <para>A file begins when the match does. What the server sent before that (the join burst) is held in memory and
/// becomes the first moment of the file. The server sends GAME_OVER, then the stage Over, then the next match's world
/// on the same connection (<c>Server.DeclareGameOver</c>, <c>RotateMissionAfterGameOver</c>; native also queues the
/// result before it sets the stage, <c>Allegiance/src/FedSrv/fsmission.cpp:3437, :3490</c>), so the stage Over closes
/// one file and what follows belongs to the next.</para>
/// </summary>
public sealed class MatchRecorder : IWireRecorder, IDisposable
{
    private const int BlockBytes = 128 * 1024, WakeBytes = 64 * 1024, WakeMs = 500;
    /// <summary>Most the game may be ahead of a stuck disk, and most kept before a match starts.</summary>
    private const int MaxBacklogBytes = 64 * 1024 * 1024;
    /// <summary>Lead-in kept in real time before the start; everything older plays at once.</summary>
    private const long LeadInMicroseconds = 3_000_000;
    private const int EntryHead = 12;

    private readonly MatchRecorderOptions _options;
    private readonly MatchRecordingPrivacy _privacy;
    private readonly long _start = Stopwatch.GetTimestamp();
    private readonly long _startTick = Environment.TickCount64;
    private readonly Lock _sync = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly Thread _thread;
    private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private byte[] _in = new byte[256 * 1024], _out = new byte[256 * 1024];
    private int _inLength;
    private bool _closing;
    private MatchResult _closeAs;
    private volatile int _state = (int)MatchRecorderState.Waiting;
    private volatile int _deleted;
    private volatile string? _lastFile;

    // Writer thread only from here.
    private readonly List<(long Time, byte[] Messages)> _pending = [];
    private long _pendingBytes;
    private readonly SortedDictionary<int, byte[]> _carried = [];
    private bool _started, _sideOut, _mapKnown;
    private short? _winner;
    private string _map = "";
    private byte[] _kept = new byte[64 * 1024];
    private int _keptLength;
    private byte[] _block = new byte[BlockBytes + 64 * 1024], _packed = [];
    private int _blockLength;
    private Stream? _file;
    private MatchRecordingHeader _head = new();
    private readonly HashSet<ushort> _held = [];
    private StaticCore? _core;
    private long _timeBase, _lastTime, _bodyBytes, _otherBytes;
    private int _blocks;

    public MatchRecorder(MatchRecorderOptions options)
    {
        _options = options;
        _privacy = new(options.Secrets);
        _thread = new Thread(Run) { IsBackground = true, Name = "match recorder", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    public MatchRecorderState State => (MatchRecorderState)_state;
    /// <summary>Older recordings deleted to make room so far.</summary>
    public int DeletedForRoom => _deleted;
    /// <summary>The last file this recorder finished.</summary>
    public string? LastFile => _lastFile;
    /// <summary>Completes when the last file is closed.</summary>
    public Task Completion => _done.Task;

    public void Write(ReadOnlySpan<byte> packet)
    {
        long time = (long)Stopwatch.GetElapsedTime(_start).TotalMicroseconds;
        bool wake;
        lock (_sync)
        {
            if (_closing || _state >= (int)MatchRecorderState.DiskFull) return;
            int need = _inLength + EntryHead + packet.Length;
            if (need > MaxBacklogBytes) { _state = (int)MatchRecorderState.Failed; return; }
            if (need > _in.Length) Array.Resize(ref _in, Math.Max(need, _in.Length * 2));
            BinaryPrimitives.WriteInt64LittleEndian(_in.AsSpan(_inLength), time);
            BinaryPrimitives.WriteInt32LittleEndian(_in.AsSpan(_inLength + 8), packet.Length);
            packet.CopyTo(_in.AsSpan(_inLength + EntryHead));
            wake = _inLength < WakeBytes && need >= WakeBytes;
            _inLength = need;
        }
        if (wake) _wake.Set();
    }

    /// <summary>Stop taking deliveries and finish the file in the background. A match still running is saved with
    /// <paramref name="result"/>. Only the first call counts.</summary>
    public void Finish(MatchResult result)
    {
        lock (_sync)
        {
            if (_closing) return;
            _closing = true;
            _closeAs = result;
        }
        _wake.Set();
    }

    /// <summary>Finish and wait briefly, so leaving the game does not leave an unfinished file.</summary>
    public void Dispose()
    {
        Finish(MatchResult.Left);
        _done.Task.Wait(TimeSpan.FromSeconds(5));
    }

    private void Run()
    {
        try
        {
            while (true)
            {
                _wake.WaitOne(WakeMs);
                NoteCore();
                int length;
                bool closing;
                lock (_sync)
                {
                    (_in, _out) = (_out, _in);
                    length = _inLength;
                    _inLength = 0;
                    closing = _closing;
                }
                for (int at = 0; at < length && State < MatchRecorderState.DiskFull;)
                {
                    long time = BinaryPrimitives.ReadInt64LittleEndian(_out.AsSpan(at));
                    int size = BinaryPrimitives.ReadInt32LittleEndian(_out.AsSpan(at + 8));
                    Take(time, _out.AsSpan(at + EntryHead, size));
                    at += EntryHead + size;
                }
                // The backlog overflowed on the receive thread: end the file here.
                if (State >= MatchRecorderState.DiskFull && _file is not null) Stop(State, MatchResult.Unknown);
                if (closing) break;
            }
            if (_file is not null) Close(_sideOut ? MatchResult.Lost : _closeAs);
        }
        catch (Exception ex)
        {
            // Whatever went wrong is the recording's problem, never the match's.
            Console.WriteLine($"[recording] stopped: {ex.GetType().Name}");
            Stop(MatchRecorderState.Failed, MatchResult.Unknown);
        }
        finally
        {
            if (State < MatchRecorderState.DiskFull) _state = (int)MatchRecorderState.Closed;
            _done.TrySetResult();
        }
    }

    /// <summary>The client lets go of its core between two matches of one connection and is not told it again
    /// (<c>ClientWorld.BeginNextMission</c>), but the core stays the same, so the last one seen counts.</summary>
    private void NoteCore() => _core = _options.Core?.Invoke() ?? _core;

    /// <summary>
    /// RM1 — the map's name for the finished head. What the server said while the file was being written wins
    /// (a later mission definition may name a different map); a name the file began without is taken from the
    /// mission the client is in now, i.e. from the mission parameters it keeps MISSIONDEF's map field in; nobody
    /// ever naming one keeps "Unknown map".
    /// </summary>
    private string MapForHead()
    {
        if (_map.Length > 0) return _privacy.Clean(_map);
        if (_mapKnown) return _head.Map;
        try
        {
            return MatchRecordingLibrary.MapName(_options.Map?.Invoke()) is { Length: > 0 } late ? _privacy.Clean(late) : _head.Map;
        }
        // The client's own read happens on this thread and may fail; a recording never takes the game down.
        catch (Exception) { return _head.Map; }
    }

    private void Take(long time, Span<byte> packet)
    {
        int end = packet.Length - FedPacket.CrcWidth;
        // The client ignores a damaged delivery (ConnectionSession.OnReceive), so the recording does too.
        if (end < 0 || FedMsgCrc.Compute(packet[..end]) != BinaryPrimitives.ReadUInt32LittleEndian(packet[end..])) return;
        _keptLength = 0;
        for (int at = 0; end - at >= FedMessageHeader.HeaderSize;)
        {
            int size = BinaryPrimitives.ReadUInt16LittleEndian(packet[at..]);
            if (size < FedMessageHeader.HeaderSize || at + size > end) return;
            var message = packet.Slice(at, size);
            at += size;
            ushort fmid = BinaryPrimitives.ReadUInt16LittleEndian(message[2..]);
            if (!_privacy.Clean(fmid, message)) continue;
            if (!Observe(fmid, message, time)) continue;
            // A logon stands alone, so playback can clear the world before it (MatchReplay.Deliver).
            if (fmid == LogonAck.Fmid) Store(time);
            if (_keptLength + size > _kept.Length) Array.Resize(ref _kept, Math.Max(_kept.Length * 2, _keptLength + size));
            message.CopyTo(_kept.AsSpan(_keptLength));
            _keptLength += size;
            if (fmid == LogonAck.Fmid) Store(time);
        }
        Store(time);
        if (_file is null && _started && State < MatchRecorderState.DiskFull && (_options.Side is null || _options.Side() is >= 0 || _pendingBytes > MaxBacklogBytes))
            Open(time);
    }

    /// <summary>Follow the match. False: the message is not kept.</summary>
    private bool Observe(ushort fmid, ReadOnlySpan<byte> message, long time)
    {
        try
        {
            switch (fmid)
            {
                case LogonAck.Fmid:
                    if (!LogonAck.Decode(message).FValidated) return false;
                    Carry(fmid, message);
                    break;
                // Sent once per connection, or not again for the next match (ClientWorld.BeginNextMission keeps them).
                case RankInfo.Fmid: case SideRoster.Fmid: case SetMissionOwner.Fmid:
                    Carry(fmid, message);
                    break;
                case SetTeamInfo.Fmid:
                    Carry(fmid | (SetTeamInfo.Decode(message).SideId << 16), message);
                    break;
                case MissionDef.Fmid:
                    var def = MissionDef.Decode(message);
                    // RM1 — every definition names its own mission's map, so a next match on the same connection
                    // replaces the previous name (an empty field means the server named none).
                    _map = MatchRecordingLibrary.MapName(def.Params?.SzCustomMapFile);
                    if (def.Stage == MissionStageMessage.StageStarted) _started = true;
                    break;
                case GameOver.Fmid:
                    _winner = GameOver.Decode(message).SideWinner;
                    _sideOut = true;   // until the stage Over says the whole match ended
                    break;
                case MissionStageMessage.Fmid:
                    int stage = MissionStageMessage.Decode(message).Stage;
                    if (stage == MissionStageMessage.StageStarted) _started = true;
                    if (stage != MissionStageMessage.StageOver) break;
                    Store(time);
                    if (_file is not null)
                        Close(_winner is not >= 0 ? MatchResult.Draw : _winner == _options.Side?.Invoke() ? MatchResult.Won : MatchResult.Lost);
                    _started = _sideOut = false;
                    _winner = null;
                    _pending.Clear();
                    _pendingBytes = 0;
                    foreach (var kept in _carried.Values) Hold(time, kept);
                    return false;
            }
        }
        // A message the client cannot read either; it contains the failure and so does playback.
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException or FormatException or IndexOutOfRangeException) { }
        return true;
    }

    private void Carry(int key, ReadOnlySpan<byte> message) => _carried[key == LogonAck.Fmid ? -1 : key] = message.ToArray();

    private void Hold(long time, byte[] messages)
    {
        _pending.Add((time, messages));
        _pendingBytes += messages.Length;
    }

    private void Store(long time)
    {
        if (_keptLength == 0) return;
        if (_file is null) Hold(time, _kept.AsSpan(0, _keptLength).ToArray());
        else Append(time, _kept.AsSpan(0, _keptLength));
        _keptLength = 0;
    }

    private void Open(long time)
    {
        try
        {
            // RM1 — the name the file begins with: the server's own (its mission definition), else the one the
            // join already knew (a lobby listing or a discovery answer), else nothing yet.
            string known = _map.Length > 0 ? _map : MatchRecordingLibrary.MapName(_options.MapName);
            string map = _privacy.Clean(known.Length > 0 ? known : "Unknown map");
            _mapKnown = known.Length > 0;
            NoteCore();
            _held.Clear();
            _head = new() { Id = Guid.NewGuid(), StartUtc = DateTime.UtcNow, Map = map, GameVersion = _options.GameVersion,
                CoreContent = _core is { } core ? MatchRecordingCore.Content(core) : 0 };
            _deleted += _options.Library.MakeRoom(_options.LimitBytes, BlockBytes);
            _otherBytes = _options.Library.OwnBytes();
            string path = _options.Library.Claim(_head.Id, _head.StartUtc, map);
            _file = _options.Create?.Invoke(path) ?? new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read);
            _lastFile = path;
            _bodyBytes = _blocks = _blockLength = 0;
            _file.Write(_head.Encode());
            _file.Flush();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Stop(IsDiskFull(ex) ? MatchRecorderState.DiskFull : MatchRecorderState.Failed, MatchResult.Unknown);
            return;
        }
        _state = (int)MatchRecorderState.Recording;
        _timeBase = Math.Max(0, time - LeadInMicroseconds);
        _lastTime = 0;
        foreach (var (at, messages) in _pending) Append(at, messages);
        _pending.Clear();
        _pendingBytes = 0;
    }

    private void Append(long time, ReadOnlySpan<byte> messages)
    {
        if (_file is null) return;
        long arrived = time;
        time = Math.Max(_lastTime, time - _timeBase);
        int need = _blockLength + 20 + messages.Length;
        if (need > _block.Length) Array.Resize(ref _block, need);
        WriteVarint(time - _lastTime);
        WriteVarint(messages.Length);
        for (int at = 0; at < messages.Length; at += BinaryPrimitives.ReadUInt16LittleEndian(messages[at..]))
            _held.Add(BinaryPrimitives.ReadUInt16LittleEndian(messages[(at + 2)..]));
        messages.CopyTo(_block.AsSpan(_blockLength));
        RebasePings(_block.AsSpan(_blockLength, messages.Length), arrived, time);
        _blockLength += messages.Length;
        _lastTime = time;
        if (_blockLength >= BlockBytes) FlushBlock();
    }

    /// <summary>SC1 — our own time in the answer to our ping counts from the start of this computer, and playback has
    /// another clock. Write it on the recording's clock, so playback finds the same round trip.</summary>
    private void RebasePings(Span<byte> messages, long arrived, long time)
    {
        for (int at = 0; at < messages.Length; at += BinaryPrimitives.ReadUInt16LittleEndian(messages[at..]))
        {
            var message = messages[at..];
            if (BinaryPrimitives.ReadUInt16LittleEndian(message[2..]) != Ping.Fmid) continue;
            uint sent = BinaryPrimitives.ReadUInt32LittleEndian(message[4..]);
            if (sent == 0) continue;                 // the server's own clock broadcast
            uint trip = unchecked((uint)(_startTick + arrived / 1000) - sent);
            if (trip > int.MaxValue) trip = 0;       // two clocks, a millisecond apart
            uint rebased = unchecked((uint)(time / 1000) - trip);
            BinaryPrimitives.WriteUInt32LittleEndian(message[4..], rebased == 0 ? uint.MaxValue : rebased);
        }
    }

    private void WriteVarint(long value)
    {
        for (ulong v = (ulong)value; ; v >>= 7)
        {
            if (v < 0x80) { _block[_blockLength++] = (byte)v; return; }
            _block[_blockLength++] = (byte)(v | 0x80);
        }
    }

    private void FlushBlock()
    {
        if (_file is null || _blockLength == 0) return;
        int most = MatchRecordingHeader.BlockHeadSize + BrotliEncoder.GetMaxCompressedLength(_blockLength);
        if (_packed.Length < most) _packed = new byte[most];
        var body = _packed.AsSpan(MatchRecordingHeader.BlockHeadSize);
        if (!BrotliEncoder.TryCompress(_block.AsSpan(0, _blockLength), body, out int packed, quality: 4, window: 18))
            throw new InvalidOperationException("Block did not compress");
        BinaryPrimitives.WriteInt32LittleEndian(_packed, _blockLength);
        BinaryPrimitives.WriteInt32LittleEndian(_packed.AsSpan(4), packed);
        MatchRecordingHeader.Checksum(body[..packed], _packed.AsSpan(8, 8));
        int size = MatchRecordingHeader.BlockHeadSize + packed;

        long mine = MatchRecordingHeader.Size + _bodyBytes + size;
        if (_otherBytes + mine > _options.LimitBytes)
        {
            _deleted += _options.Library.MakeRoom(_options.LimitBytes, mine, _lastFile);
            _otherBytes = _options.Library.OwnBytes(_lastFile);
            if (_otherBytes + mine > _options.LimitBytes) { Stop(MatchRecorderState.SizeLimit, MatchResult.SizeLimit); return; }
        }
        try
        {
            _file.Write(_packed.AsSpan(0, size));
            _file.Flush();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            bool full = IsDiskFull(ex);
            Stop(full ? MatchRecorderState.DiskFull : MatchRecorderState.Failed, full ? MatchResult.DiskFull : MatchResult.Unknown);
            return;
        }
        _bodyBytes += size;
        _blocks++;
        _head = _head with { DurationMicroseconds = _lastTime };
        _blockLength = 0;
    }

    private void Close(MatchResult result)
    {
        FlushBlock();
        if (_file is null) return;   // the last block did not fit
        Seal(result);
        _state = (int)MatchRecorderState.Waiting;
    }

    private void Stop(MatchRecorderState state, MatchResult result)
    {
        Seal(result);
        _pending.Clear();
        _state = (int)state;
        lock (_sync) { _inLength = 0; }
    }

    /// <summary>Cut the file after the last whole block and write its finished head over the first one, which needs
    /// no new space. A file without a single block is removed: this recorder has just made it.</summary>
    private void Seal(MatchResult result)
    {
        var file = _file;
        _file = null;
        _blockLength = 0;
        if (file is null) return;
        string created = _head.Map, map = MapForHead();
        _head = _head with
        {
            BodyBytes = _bodyBytes, Blocks = _blocks, Result = result, Finished = true, Messages = [.. _held], Map = map,
            Layouts = _held.Where(MatchRecordingLayout.Changed.ContainsKey).ToDictionary(id => id, id => MatchRecordingLayout.Of(id)),
        };
        try
        {
            using (file)
            {
                file.SetLength(MatchRecordingHeader.Size + _bodyBytes);
                file.Position = 0;
                file.Write(_head.Encode());
            }
            // RM1 — the map was named after the file began: the head written just above already says it, and the
            // file is closed now, so it can also take the name it would have had (on Windows an open file cannot
            // be renamed, a closed one can). If the name cannot be given, the head still carries it.
            if (_blocks > 0 && _lastFile is { } old && map != created)
            {
                try { _lastFile = _options.Library.Rename(old, _head.StartUtc, map); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            if (_blocks > 0 || _lastFile is null) return;
            File.Delete(_lastFile);
            _lastFile = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"[recording] could not finish the file: {ex.GetType().Name}");
        }
    }

    /// <summary>ENOSPC and EDQUOT, or Windows' ERROR_HANDLE_DISK_FULL and ERROR_DISK_FULL.</summary>
    private static bool IsDiskFull(Exception ex)
        => (ex.HResult & 0xFFFF) is 28 or 122 or 39 or 112;
}
