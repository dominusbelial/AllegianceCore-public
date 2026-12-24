using Vector3 = Allegiance.Core.Collision.Vector3;

namespace Allegiance.Core.Recording;

/// <summary>SB1 — plain values of one tick, filled by the simulation and emptied by the writer thread, then used again.</summary>
public sealed class BattleLogFrame
{
    internal BattleLogPose[] Rows;
    internal BattleLogEvent[] Moments = new BattleLogEvent[64];
    internal int RowCount, MomentCount;
    internal uint MissedBefore;
    internal bool HasPoses, MomentsLost;
    public BattleLogTick Tick;

    internal BattleLogFrame(int rows) => Rows = new BattleLogPose[rows];

    /// <summary>The next free row, cleared.</summary>
    public ref BattleLogPose AddPose()
    {
        if (RowCount == Rows.Length) Array.Resize(ref Rows, Rows.Length * 2);
        ref var row = ref Rows[RowCount++];
        row = default;
        return ref row;
    }

    public ref BattleLogEvent AddEvent(BattleLogEventKind kind, double timeMs)
    {
        if (MomentCount == Moments.Length) Array.Resize(ref Moments, Moments.Length * 2);
        ref var e = ref Moments[MomentCount++];
        e = default;
        e.Kind = kind;
        e.TimeMs = timeMs;
        return ref e;
    }

    internal void Clear() { RowCount = MomentCount = 0; MissedBefore = 0; HasPoses = MomentsLost = false; }
}

/// <summary>
/// SB1 — writes one battle log on a thread of its own. The simulation fills <see cref="Current"/> and calls
/// <see cref="Commit"/> once a tick; that takes a lock held for a queue step and never waits for the disk. When every
/// frame is still in the queue the tick's positions are dropped, its events stay for the next tick, and the number of
/// dropped ticks goes into the file. A disk error or the size limit ends the file; the match does not notice.
/// </summary>
public sealed class BattleLogWriter : IDisposable
{
    public const int TicksPerBlock = 40;
    private const int Columns = 14, BlockMs = 2500, MostWaitingEvents = 100_000;

    private readonly Lock _gate = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly Queue<BattleLogFrame> _full;
    private readonly Stack<BattleLogFrame> _free;
    private readonly Thread _thread;
    private readonly Action<string> _say;
    private readonly long _limit;
    private bool _finishing;
    private uint _missedRun;
    private volatile bool _stopped;
    private long _missed, _bytes;

    // Writer thread only from here.
    private readonly Func<Stream> _create;
    private readonly BattleLogMap _map;
    private Stream? _file;
    private readonly byte[] _head = new byte[BattleLogFormat.FileHead];
    private readonly Packer _events = new(), _poses = new();
    private byte[] _packed = [];
    private byte[] _block = new byte[64 * 1024];
    private readonly List<BattleLogTick> _ticks = new(TicksPerBlock);
    private readonly Dictionary<(BattleLogThing, int), Run> _open = [];
    private readonly List<Run> _runs = [];
    private readonly Stack<Run> _spare = [];
    private readonly Dictionary<int, Known> _ships = [];
    private readonly List<int> _left = [];
    private readonly HashSet<int> _died = [];
    private int _eventCount, _sweep;
    private bool _saidMissed;
    private uint _eventFirst, _eventLast, _lastTick;
    private double _eventFrom, _eventTo, _lastMs;
    private long _eventClock, _blockBegan, _good;
    private BattleLogStatus _status;

    private struct Known { public short Side, Type, Sector, Station; public Vector3 Position; public int Seen; }

    private sealed class Run
    {
        public BattleLogThing Thing;
        public int Id, Start, Count;
        public short Side, Type, Sector;
        public readonly int[] Values = new int[TicksPerBlock * Columns];
    }

    /// <param name="create">Opens the file; called on the writer thread.</param>
    /// <param name="map">Not to be changed after this call.</param>
    /// <param name="say">Takes one line for the server's log, on the writer thread.</param>
    public BattleLogWriter(Func<Stream> create, BattleLogMap map, long limitBytes, Action<string> say, int expectedPoses = 128, int frames = 64)
    {
        _create = create;
        _map = map;
        _limit = limitBytes;
        _say = say;
        _full = new(frames + 1);
        _free = new(frames);
        for (int i = 0; i < frames; i++) _free.Push(new(expectedPoses));
        Current = new(expectedPoses);
        _thread = new Thread(Work) { IsBackground = true, Name = "battle log", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    /// <summary>The frame the simulation is filling.</summary>
    public BattleLogFrame Current { get; private set; }
    /// <summary>True once nothing more will be written.</summary>
    public bool Stopped => _stopped;
    public long MissedTicks => Interlocked.Read(ref _missed);
    /// <summary>Test seam: frames queued.</summary>
    internal int TestWaiting { get { lock (_gate) return _full.Count; } }
    public long BytesWritten => Interlocked.Read(ref _bytes);

    /// <summary>End of a tick: queue <see cref="Current"/> and take a free frame.</summary>
    public void Commit()
    {
        var frame = Current;
        lock (_gate)
        {
            if (_finishing) return;
            if (_free.Count == 0)
            {
                _missedRun++;
                _missed++;
                frame.RowCount = 0;
                if (frame.MomentCount > MostWaitingEvents) { frame.MomentCount = 0; frame.MomentsLost = true; }
                return;
            }
            frame.HasPoses = true;
            frame.MissedBefore = _missedRun;
            _missedRun = 0;
            _full.Enqueue(frame);
            Current = _free.Pop();
            Current.Clear();
        }
        _wake.Set();
    }

    /// <summary>No more ticks: write what is queued and close the file, without waiting for it.</summary>
    public void Finish()
    {
        lock (_gate)
        {
            if (_finishing) return;
            _finishing = true;
            Current.RowCount = 0;
            Current.MissedBefore = _missedRun;
            _full.Enqueue(Current);
        }
        _wake.Set();
    }

    public bool Wait(int milliseconds) => _thread.Join(milliseconds);

    public void Dispose()
    {
        Finish();
        Wait(10_000);
    }

    private void Work()
    {
        try
        {
            _file = _create();
            BattleLogFormat.WriteFileHead(_head, BattleLogStatus.Open, 0, 0, 0, 0);
            _file.Write(_head);
            _good = _head.Length;
            Put(BattleLogBlockKind.Map, _map.ToJson(), 0, 0, 0, 0);
            _file.Flush();
            while (true)
            {
                BattleLogFrame? frame;
                bool finishing;
                lock (_gate) { _full.TryDequeue(out frame); finishing = _finishing; }
                if (frame is null)
                {
                    if (finishing) break;
                    _wake.WaitOne(500);
                }
                else
                {
                    Take(frame);
                    lock (_gate) if (_free.Count < _free.Capacity) _free.Push(frame);
                }
                if (_ticks.Count == TicksPerBlock
                    || (_ticks.Count > 0 || _eventCount > 0) && Environment.TickCount64 - _blockBegan > BlockMs) Flush();
                if (_status != BattleLogStatus.Open) return;
            }
            Flush();
            if (_status == BattleLogStatus.Open) _status = BattleLogStatus.Closed;
        }
        catch (Exception e)
        {
            // A full or missing disk, or a fault in here: either way the match must not feel it.
            _status = BattleLogStatus.DiskError;
            _say($"[battle-log] stopped: {e.Message.ReplaceLineEndings(" ")} — the match goes on, the file ends at {_lastMs / 1000:0} s");
        }
        finally
        {
            _stopped = true;
            End();
        }
    }

    private void End()
    {
        if (_file is null) return;
        try
        {
            if (_file.Length > _good) _file.SetLength(_good);     // a block that was only half written
            Head();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ObjectDisposedException) { }
        try { _file.Dispose(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (_status == BattleLogStatus.Closed)
            _say($"[battle-log] closed: {_lastMs / 1000:0} s of match, {_good / 1048576.0:0.0} MB, {MissedTicks} tick(s) missed");
    }

    /// <summary>The head sits in bytes already on the disk, so the reason for stopping can be written when it is full.</summary>
    private void Head()
    {
        BattleLogFormat.WriteFileHead(_head, _status, (uint)Math.Min(uint.MaxValue, MissedTicks), _lastTick, _lastMs, _good);
        _file!.Position = 0;
        _file.Write(_head);
        _file.Position = _good;
        _file.Flush();
    }

    private void Take(BattleLogFrame frame)
    {
        if (_ticks.Count == 0 && _eventCount == 0) _blockBegan = Environment.TickCount64;
        if (frame.MissedBefore > 0)
        {
            if (!_saidMissed)
            {
                _saidMissed = true;
                _say("[battle-log] the disk is behind: some ticks are left out of the battle log; the match goes on");
            }
            Event(new() { Kind = BattleLogEventKind.TicksMissed, TimeMs = frame.HasPoses ? frame.Tick.TimeMs : _lastMs, Id = (int)frame.MissedBefore, Value = frame.MomentsLost ? 1 : 0 }, frame.Tick.Tick);
        }
        _died.Clear();
        for (int i = 0; i < frame.MomentCount; i++)
        {
            ref var e = ref frame.Moments[i];
            if (e.Kind == BattleLogEventKind.ShipLost && e.Ending != BattleLogEnding.Ejected) _died.Add(e.Id);
            Event(e, frame.HasPoses ? frame.Tick.Tick : _lastTick);
        }
        if (!frame.HasPoses) return;
        int index = _ticks.Count;
        // The clock as the reader will see it, or the two would expect different positions.
        _ticks.Add(frame.Tick with { TimeMs = Math.Round(frame.Tick.TimeMs * 100) / 100.0 });
        _lastTick = frame.Tick.Tick;
        _lastMs = frame.Tick.TimeMs;
        _sweep++;
        for (int i = 0; i < frame.RowCount; i++)
        {
            ref var row = ref frame.Rows[i];
            if (row.Thing == BattleLogThing.Ship) Follow(row, frame.Tick);
            if (row.Station == BattleLogPose.InSpace) Keep(row, index);
        }
        foreach (var (id, known) in _ships) if (known.Seen != _sweep) _left.Add(id);
        foreach (int id in _left)
        {
            var known = _ships[id];
            _ships.Remove(id);
            Event(new()
            {
                Kind = BattleLogEventKind.ShipGone, TimeMs = _lastMs, Id = id, Side = known.Side, Type = known.Type,
                Sector = known.Sector, Position = known.Position, Value = known.Station == BattleLogPose.InSpace ? 1 : 0,
            }, _lastTick);
        }
        _left.Clear();
    }

    /// <summary>Turns one tick's state of a ship into the moments between it and the tick before.</summary>
    private void Follow(in BattleLogPose now, in BattleLogTick tick)
    {
        bool seen = _ships.TryGetValue(now.Id, out var was);
        var e = new BattleLogEvent
        {
            TimeMs = tick.TimeMs, Id = now.Id, Side = now.Side, Type = now.Type, Sector = now.Sector, Position = now.Position,
        };
        if (!seen)
            Event(Station(e, BattleLogEventKind.ShipNew, now.Station, now), tick.Tick);
        else
        {
            if (was.Side != now.Side) Event(e with { Kind = BattleLogEventKind.ShipSide, OtherSide = was.Side }, tick.Tick);
            if (was.Type != now.Type) Event(e with { Kind = BattleLogEventKind.ShipHull, OtherId = was.Type }, tick.Tick);
            if (was.Station != now.Station)
            {
                if (now.Station >= 0)
                {
                    // A pilot who just died sits in a pod at a base; that is not a landing.
                    if (was.Station == BattleLogPose.InSpace && !_died.Contains(now.Id))
                        Event(Station(e, BattleLogEventKind.ShipDock, now.Station, now) with { Sector = was.Sector, Position = was.Position }, tick.Tick);
                }
                else if (now.Station == BattleLogPose.InSpace)
                    Event(Station(e, BattleLogEventKind.ShipLaunch, was.Station, now), tick.Tick);
                else if (now.Station == BattleLogPose.Aboard)
                    Event(Station(e, BattleLogEventKind.ShipBoard, now.Station, now), tick.Tick);
            }
            else if (was.Sector != now.Sector && now.Station == BattleLogPose.InSpace)
                Event(e with { Kind = BattleLogEventKind.ShipSector, OtherId = was.Sector, Velocity = was.Position }, tick.Tick);
        }
        _ships[now.Id] = new()
        {
            Side = now.Side, Type = now.Type, Sector = now.Sector, Station = now.Station, Position = now.Position, Seen = _sweep,
        };
    }

    private static BattleLogEvent Station(BattleLogEvent e, BattleLogEventKind kind, short station, in BattleLogPose now)
    {
        e.Kind = kind;
        if (station >= 0) { e.Other = BattleLogThing.Station; e.OtherId = station; }
        else if (station == BattleLogPose.Aboard) { e.Other = BattleLogThing.Ship; e.OtherId = now.Carrier; }
        return e;
    }

    private void Event(in BattleLogEvent e, uint tick)
    {
        if (_eventCount++ == 0)
        {
            _events.Clear();
            _eventClock = 0;
            _eventFirst = tick;
            _eventFrom = _eventTo = e.TimeMs;
        }
        _eventLast = tick;
        _eventFrom = Math.Min(_eventFrom, e.TimeMs);
        _eventTo = Math.Max(_eventTo, e.TimeMs);
        BattleLogFormat.PutEvent(_events, e, ref _eventClock);
    }

    private void Keep(in BattleLogPose row, int index)
    {
        var key = (row.Thing, row.Id);
        if (!_open.TryGetValue(key, out var run) || run.Start + run.Count != index
            || run.Side != row.Side || run.Type != row.Type || run.Sector != row.Sector)
        {
            run = _spare.Count > 0 ? _spare.Pop() : new Run();
            (run.Thing, run.Id, run.Side, run.Type, run.Sector, run.Start, run.Count) =
                (row.Thing, row.Id, row.Side, row.Type, row.Sector, index, 0);
            _open[key] = run;
            _runs.Add(run);
        }
        var v = run.Values.AsSpan(run.Count++ * Columns, Columns);
        v[0] = BattleLogFormat.Whole(row.Velocity.X, 100);
        v[1] = BattleLogFormat.Whole(row.Velocity.Y, 100);
        v[2] = BattleLogFormat.Whole(row.Velocity.Z, 100);
        v[3] = BattleLogFormat.Whole(row.Position.X, 100);
        v[4] = BattleLogFormat.Whole(row.Position.Y, 100);
        v[5] = BattleLogFormat.Whole(row.Position.Z, 100);
        (v[6], v[7], v[8], v[9]) = BattleLogFormat.PackAttitude(BattleLogFormat.Attitude(row.Forward, row.Up));
        v[10] = BattleLogFormat.Whole(row.Throttle, 1000);
        v[11] = BattleLogFormat.Whole(row.Hull, 1000);
        v[12] = BattleLogFormat.Whole(row.Shield, 1000);
        v[13] = row.Flags;
    }

    private void Flush()
    {
        if (_eventCount > 0)
        {
            Put(BattleLogBlockKind.Events, _events.Written, _eventFirst, _eventLast, _eventFrom, _eventTo);
            _eventCount = 0;
        }
        if (_ticks.Count > 0 && _status == BattleLogStatus.Open)
        {
            PackPoses();
            Put(BattleLogBlockKind.Poses, _poses.Written, _ticks[0].Tick, _ticks[^1].Tick, _ticks[0].TimeMs, _ticks[^1].TimeMs);
        }
        foreach (var run in _runs) _spare.Push(run);
        _runs.Clear();
        _open.Clear();
        _ticks.Clear();
        Head();
    }

    private void PackPoses()
    {
        _poses.Clear();
        _poses.Unsigned((uint)_ticks.Count);
        long time = 0, wall = 0;
        uint tick = 0;
        foreach (var t in _ticks)
        {
            long at = (long)Math.Round(t.TimeMs * 100);
            _poses.Unsigned(t.Tick - tick);
            _poses.Signed(at - time);
            _poses.Signed(t.WallMs - wall);
            _poses.Unsigned((uint)Math.Max(0, BattleLogFormat.Whole(t.TimeScale, 10000)));
            (tick, time, wall) = (t.Tick, at, t.WallMs);
        }
        _poses.Unsigned((uint)_runs.Count);
        foreach (var run in _runs)
        {
            _poses.Byte((byte)run.Thing);
            _poses.Signed(run.Id);
            _poses.Signed(run.Side);
            _poses.Signed(run.Type);
            _poses.Signed(run.Sector);
            _poses.Unsigned((uint)run.Start);
            _poses.Unsigned((uint)run.Count);
        }
        // Column by column over all runs: numbers of one sort lie together, which packs best.
        for (int c = 0; c < Columns; c++)
            foreach (var run in _runs)
                for (int i = 0; i < run.Count; i++)
                    _poses.Signed(run.Values[i * Columns + c] - Expect(run.Values, _ticks, run.Start, i, c));
    }

    /// <summary>What a value should be, from the ticks before it: a position moves with its velocity, the rest stays.</summary>
    internal static int Expect(int[] v, List<BattleLogTick> ticks, int start, int i, int c)
    {
        if (i == 0) return 0;
        int at = i * Columns, before = at - Columns;
        if (c is >= 3 and <= 5)
        {
            double seconds = (ticks[start + i].TimeMs - ticks[start + i - 1].TimeMs) / 1000;
            return (int)Math.Clamp(v[before + c] + Math.Round(v[at + c - 3] * seconds), int.MinValue, int.MaxValue);
        }
        if (c is >= 7 and <= 9)
        {
            if (v[at + 6] != v[before + 6]) return 0;
            return i > 1 && v[before + 6] == v[before - Columns + 6] ? 2 * v[before + c] - v[before - Columns + c] : v[before + c];
        }
        return v[before + c];
    }

    private void Put(BattleLogBlockKind kind, ReadOnlySpan<byte> raw, uint firstTick, uint lastTick, double fromMs, double toMs)
    {
        int packed = BattleLogFormat.Pack(raw, ref _packed);
        int size = BattleLogFormat.BlockHead + packed;
        if (_good + size > _limit && kind != BattleLogBlockKind.Map)
        {
            if (_status == BattleLogStatus.Open)
                _say($"[battle-log] stopped: the file reached its size limit of {_limit / 1048576.0:0.#} MB at {_lastMs / 1000:0} s — the match goes on");
            _status = BattleLogStatus.SizeLimit;
            return;
        }
        if (_block.Length < size) _block = new byte[size + size / 4];
        var payload = _packed.AsSpan(0, packed);
        BattleLogFormat.WriteBlockHead(_block, new(kind, _good, packed, raw.Length, firstTick, lastTick, fromMs, toMs, BattleLogFormat.Checksum(payload)));
        payload.CopyTo(_block.AsSpan(BattleLogFormat.BlockHead));
        _file!.Write(_block, 0, size);
        _good += size;
        Interlocked.Exchange(ref _bytes, _good);
    }
}
