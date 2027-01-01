using System.Buffers;
using System.Collections.Concurrent;
using Microsoft.Win32.SafeHandles;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>The GPU side of a streamed material (faked in unit tests).</summary>
public interface IHdMapTarget : IDisposable
{
    /// <summary>Create the storage of one map; no texel data.</summary>
    void Allocate(int map);
    /// <summary>Change the data of a slice before it waits for its upload. On the reading thread.</summary>
    void Prepare(in HdSlice slice, byte[] data) { }
    void Upload(in HdSlice slice, byte[] data);
    /// <summary>Levels from <paramref name="level"/> down to the smallest are complete:
    /// sample only those.</summary>
    void SetFinestLevel(int map, int level);
}

/// <summary>PW1 — uploads one material slice by slice. Files are read ahead on the
/// thread pool, so the graphics thread never waits for the disk.</summary>
public sealed class HdMapStream(IReadOnlyList<string> paths, HdSlicePlan plan, IHdMapTarget target) : IDisposable
{
    private readonly SliceReader _reader = new(paths, plan.Slices, target);
    private int _allocated, _uploaded;

    public bool Drawable => _uploaded >= plan.DrawableAfter && _uploaded > 0;
    public bool Complete => _uploaded == plan.Slices.Count;

    /// <summary>One allocation or one slice. False when the file data is not ready.</summary>
    /// <exception cref="IOException">The background read failed.</exception>
    public bool Step()
    {
        _reader.Fill();
        if (_allocated < paths.Count) { target.Allocate(_allocated++); return true; }
        if (Complete) return true;
        if (!_reader.TryTake(out var data)) return false;
        try
        {
            var slice = plan.Slices[_uploaded];
            target.Upload(slice, data);
            if (slice.EndsLevel) target.SetFinestLevel(slice.Map, slice.Level);
            _uploaded++;
        }
        finally { ArrayPool<byte>.Shared.Return(data); }
        return true;
    }

    /// <summary>Stops reading. The target belongs to the caller.</summary>
    public void Dispose() => _reader.Dispose();

    private sealed class SliceReader(IReadOnlyList<string> paths, IReadOnlyList<HdSlice> slices, IHdMapTarget target) : IDisposable
    {
        private const long ReadAheadBytes = 2 * 1024 * 1024;
        private readonly ConcurrentQueue<(byte[] Data, int Bytes)> _ready = new();
        private readonly SafeFileHandle?[] _files = new SafeFileHandle?[paths.Count];
        private Task _reading = Task.CompletedTask;
        private long _buffered;
        private int _next;
        private volatile bool _disposed;

        /// <summary>Start the next batch when none is running and half the buffer is free.</summary>
        public void Fill()
        {
            // A fault surfaces in TryTake, after the slices read before it.
            if (_disposed || !_reading.IsCompletedSuccessfully || _next == slices.Count
                || Interlocked.Read(ref _buffered) > ReadAheadBytes / 2) return;
            _reading = Task.Run(Read);
        }

        private void Read()
        {
            while (!_disposed && _next < slices.Count && Interlocked.Read(ref _buffered) < ReadAheadBytes)
            {
                var slice = slices[_next];
                var file = _files[slice.Map] ??= File.OpenHandle(paths[slice.Map]);
                byte[] data = ArrayPool<byte>.Shared.Rent(slice.Bytes);
                for (int done = 0; done < slice.Bytes;)
                {
                    int read = RandomAccess.Read(file, data.AsSpan(done, slice.Bytes - done), slice.Offset + done);
                    if (read == 0) throw new EndOfStreamException("HD map is shorter than its header says");
                    done += read;
                }
                target.Prepare(slice, data);
                Interlocked.Add(ref _buffered, slice.Bytes);
                _ready.Enqueue((data, slice.Bytes));
                _next++;
            }
        }

        public bool TryTake(out byte[] data)
        {
            // Read the state before the queue: a batch that ends in between is seen next time.
            bool failed = _reading.IsFaulted;
            if (_ready.TryDequeue(out var item))
            {
                Interlocked.Add(ref _buffered, -item.Bytes);
                data = item.Data;
                return true;
            }
            if (failed) _reading.GetAwaiter().GetResult();
            data = [];
            return false;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _reading.ContinueWith(task =>
            {
                _ = task.Exception; // observed: the job is gone
                foreach (var file in _files) file?.Dispose();
                while (_ready.TryDequeue(out var item)) ArrayPool<byte>.Shared.Return(item.Data);
            }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }
}
