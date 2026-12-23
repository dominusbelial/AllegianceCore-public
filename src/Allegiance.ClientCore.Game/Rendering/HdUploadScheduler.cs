using System.Diagnostics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>PW1 — who asked for an HD upload. Higher values are served first.</summary>
public enum HdUploadPriority
{
    /// <summary>Match-start pre-warm: nothing on screen needs it yet.</summary>
    Prewarm,
    /// <summary>The sector warm-up (P862) expects it soon.</summary>
    Sector,
    /// <summary>A draw asked for it.</summary>
    Visible,
}

public enum HdUploadStep
{
    /// <summary>One slice of work was done.</summary>
    Progress,
    /// <summary>Its file data is not in memory yet; try again next frame.</summary>
    Waiting,
    /// <summary>Complete, failed or deferred: drop the job.</summary>
    Finished,
}

public interface IHdUploadJob
{
    HdUploadPriority Priority { get; }
    /// <summary>The low mips are up, so the material can already be drawn.</summary>
    bool Drawable { get; }
    HdUploadStep Step();
}

/// <summary>PW1 — spreads HD uploads over frames. Each job is a sequence of small
/// slices; a frame runs slices until the next one is expected to pass its budget.
/// Among jobs of equal priority the ones that cannot be drawn yet go first, so every
/// new material gets its low mips before any gets its large ones. Graphics thread only.</summary>
public sealed class HdUploadScheduler(Func<double>? milliseconds = null)
{
    /// <summary>Jobs that may wait for file data in one frame. This bounds the read-ahead
    /// memory: a job only starts reading once it is stepped.</summary>
    public const int MaxWaitingJobs = 8;
    private readonly Func<double> _now = milliseconds ?? (() => Stopwatch.GetTimestamp() * 1000d / Stopwatch.Frequency);
    private readonly List<IHdUploadJob> _jobs = [];
    private readonly HashSet<IHdUploadJob> _waiting = new(ReferenceEqualityComparer.Instance);
    private double _expectedStepMs;

    public int Count => _jobs.Count;
    public double LastFrameMs { get; private set; }
    public void Add(IHdUploadJob job) => _jobs.Add(job);
    /// <summary>Safe from inside a job's own <see cref="IHdUploadJob.Step"/>.</summary>
    public void Remove(IHdUploadJob job) => _jobs.Remove(job);

    /// <summary>Run one frame's slices and return the slices done. The first slice always
    /// runs, so a budget already used up elsewhere cannot stall the queue.</summary>
    public int Pump(double budgetMs)
    {
        double start = _now(), last = start;
        int steps = 0;
        _waiting.Clear();
        while (_waiting.Count < MaxWaitingJobs && Next() is { } job)
        {
            if (steps > 0 && last - start + _expectedStepMs > budgetMs) break;
            var result = job.Step();
            double now = _now(), cost = now - last;
            last = now;
            if (result == HdUploadStep.Finished) _jobs.Remove(job);
            if (result == HdUploadStep.Waiting) { _waiting.Add(job); continue; }
            steps++;
            // Follow a rise at once and a fall slowly: overshoot is the visible error.
            _expectedStepMs = Math.Max(cost, _expectedStepMs * .75 + cost * .25);
        }
        LastFrameMs = last - start;
        return steps;
    }

    private IHdUploadJob? Next()
    {
        IHdUploadJob? best = null;
        foreach (var job in _jobs)
        {
            if (_waiting.Contains(job)) continue;
            if (best is null || job.Priority > best.Priority
                || job.Priority == best.Priority && best.Drawable && !job.Drawable) best = job;
        }
        return best;
    }
}

/// <summary>One upload: whole block rows of one mip level of one map.</summary>
public readonly record struct HdSlice(int Map, int Level, int Y, int Width, int Height, long Offset, int Bytes, bool EndsLevel);

/// <summary>PW1 — the slices of a material, smallest mips of every map first.</summary>
public sealed record HdSlicePlan(IReadOnlyList<HdSlice> Slices, int DrawableAfter)
{
    /// <summary>Well under a millisecond at the 0.4-0.5 MiB/ms measured in b126.</summary>
    public const int SliceBytes = 256 * 1024;
    /// <summary>The first drawable picture: every map up to this many texels wide.</summary>
    public const int FirstPicturePixels = 256;

    public static HdSlicePlan Build(IReadOnlyList<HdDds> maps, IReadOnlyList<int> firstLevels, int sliceBytes = SliceBytes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sliceBytes, 1);
        var levels = new List<(int Map, int Level, int Size)>();
        for (int map = 0; map < maps.Count; map++)
            for (int level = firstLevels[map]; level < maps[map].Levels; level++)
                levels.Add((map, level, Math.Max(maps[map].Width >> level, maps[map].Height >> level)));
        var slices = new List<HdSlice>();
        int drawableAfter = 0;
        foreach (var (map, level, size) in levels.OrderBy(l => l.Size).ThenBy(l => l.Map))
        {
            var dds = maps[map];
            int width = Math.Max(1, dds.Width >> level), height = Math.Max(1, dds.Height >> level);
            int rowBytes = (width + 3) / 4 * dds.BlockBytes, rows = (height + 3) / 4;
            int rowsPerSlice = Math.Max(1, sliceBytes / rowBytes);
            long offset = dds.LevelOffset(level);
            for (int row = 0; row < rows; row += rowsPerSlice)
            {
                int count = Math.Min(rowsPerSlice, rows - row);
                // The last row may cover fewer than four texels; GL requires the exact edge.
                slices.Add(new(map, level, row * 4, width, Math.Min(count * 4, height - row * 4),
                    offset + (long)row * rowBytes, count * rowBytes, row + count == rows));
            }
            if (size <= FirstPicturePixels) drawableAfter = slices.Count;
        }
        return new(slices, drawableAfter);
    }
}
