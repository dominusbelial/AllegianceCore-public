using System.Diagnostics;
using System.Globalization;
using Allegiance.Core;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>PW1 — streamed residency for the compressed (schema 3) pack. A draw that finds
/// no maps, or maps of the wrong detail, only queues a job; <see cref="PumpUploads"/> does
/// the GPU work in slices under a frame budget. Until the low mips are up the caller draws
/// its native material, then the low mips, then each finer mip as it completes. A change of
/// detail keeps the old maps on screen until the new ones are whole.</summary>
public sealed partial class HdMaterialRenderer
{
    /// <summary>Off (the default for tools and proofs): a set is uploaded whole by the draw
    /// that first needs it. PNG packs always work that way.</summary>
    public bool Streaming { get; set; }
    /// <summary>What a pre-warm may plan. The other quarter is for rocks, missiles and the rest.</summary>
    public long PrewarmCapBytes => _budget / 4 * 3;

    private sealed record StreamHeaders(string[] Paths, HdDds[] Maps)
    {
        public int[] First(int quality) => Maps.Select(m => FirstMip(m, quality)).ToArray();
        public long Bytes(int quality) => Maps.Sum(m => m.BytesFrom(FirstMip(m, quality)));
        /// <summary>Two quality steps can select the same mips of a small map.</summary>
        public bool SameMips(int a, int b)
        {
            foreach (var map in Maps) if (FirstMip(map, a) != FirstMip(map, b)) return false;
            return true;
        }
    }

    private readonly HdUploadScheduler _uploads = new();
    private readonly Dictionary<string, StreamJob> _jobs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(HdPackSource Source, string Model, string Texture), (Task Task, float? WarmPixels)> _resolving = [];
    private readonly HashSet<string> _prewarmKeys = new(StringComparer.OrdinalIgnoreCase);
    private Task<(List<HdPrewarm.Candidate> Candidates, bool Unlit)>? _prewarmPlanning;
    private int _prewarmGeneration;
    private long _prewarmStarted;
    private bool _prewarmActive;
    /// <summary>Until then, pre-warmed sets drawn small give their detail back.</summary>
    private double _pressureUntil = double.NegativeInfinity;

    /// <summary>BR1 — a page draws the plain look with the ship's own paint (<see cref="ReadyShip.WriteTexture"/>), not with this map.</summary>
    private static bool Painted(HdPack.Material material, bool unlit) => unlit && material.Sizes is not null;

    private bool Streams(HdPack.Material material) => Streaming && material.Compressed && CompressedAvailable();

    /// <summary>Streaming verifies native files (a SHA-256 of up to 8 MB) off the drawing
    /// thread; the material is null until that is done.</summary>
    private HdPack.Material? Find(string model, string? texture, HdPackSource source, float? warmPixels = null)
    {
        if (!Streaming) return source.Pack.Resolve(model, texture, source.OpenNative);
        if (!source.Pack.TryGetResolved(model, texture, out var material)) StartResolve(model, texture!, source, warmPixels);
        return material;
    }

    /// <summary>Separate from <see cref="Find"/>, which every draw calls: the lambda below
    /// would otherwise allocate its closure there each time.</summary>
    private void StartResolve(string model, string texture, HdPackSource source, float? warmPixels)
    {
        var key = (source, model.ToLowerInvariant(), texture.ToLowerInvariant());
        if (!_resolving.TryGetValue(key, out var pending))
            _resolving[key] = (Task.Run(() => source.Pack.Resolve(model, texture, source.OpenNative)), warmPixels);
        else if (warmPixels is not null) _resolving[key] = (pending.Task, warmPixels);
    }

    private Texture2D[]? StreamedMapsFor(HdPack.Material material, string key, int quality, bool unlit)
    {
        if (Painted(material, unlit)) return null;
        if (!_resident.TryGetValue(key, out var hit))
        {
            Request(material, key, quality, unlit, HdUploadPriority.Visible);
            return null;
        }
        double now = _seconds();
        if (quality >= hit.Quality) hit.LastDetailSeconds = now;
        hit.LastUse = ++_clock; hit.LastUseSeconds = now;
        if (quality == hit.Quality) return hit.Maps;
        // Less detail only gives memory back, so a pre-warmed set keeps its maps until
        // something else needs the room.
        if (quality < hit.Quality && (now - hit.LastDetailSeconds < EvictionIdleSeconds
            || _prewarmKeys.Contains(key) && now >= _pressureUntil)) return hit.Maps;
        if (hit.Headers is { } headers && headers.SameMips(quality, hit.Quality)) hit.Quality = quality;
        else Request(material, key, quality, unlit, HdUploadPriority.Visible);
        return hit.Maps;
    }

    private bool RequestWarm(HdPack.Material material, float projectedPixels, bool unlit)
    {
        string key = material.Key + (unlit ? "|unlit" : "");
        return !Painted(material, unlit) && !_resident.ContainsKey(key)
            && Request(material, key, QualityFor(projectedPixels), unlit, HdUploadPriority.Sector);
    }

    /// <summary>MA-020 — the shared pack, for code that prepares a ship off the drawing thread.</summary>
    internal HdPackSource SharedPack => _main;

    /// <summary>MA-020 — whether a draw of this material would find its final kind of maps: they are resident, there
    /// are none, or there is no room for them now. Otherwise they are requested. A pack that does not stream is
    /// uploaded by the draw itself.</summary>
    public bool MapsSettled(string model, string texture, HdPackSource? look)
    {
        if (!Streaming || Mode == HdDrawMode.Off) return true;
        var source = SourceFor(model, texture, look);
        bool unlit = Mode != HdDrawMode.Pbr;
        string lookup = unlit ? "" : model;   // as ClassicColor and TryDraw ask
        // The pack's check may end between these two lines: a material found only now is not "there are none".
        if (Find(lookup, texture, source) is not { } material) return source.Pack.TryGetResolved(lookup, texture, out var late) && late is null;
        if (!Streams(material) || Painted(material, unlit)) return true;
        string key = material.Key + (unlit ? "|unlit" : "");
        if (_resident.ContainsKey(key) || _failed.Contains(key)
            || _deferredUntil.TryGetValue(key, out double until) && _seconds() < until) return true;
        Request(material, key, QualityFor(WarmProjectedPixels), unlit, HdUploadPriority.Visible);
        return false;
    }

    private bool Request(HdPack.Material material, string key, int quality, bool unlit, HdUploadPriority priority)
    {
        if (_jobs.TryGetValue(key, out var job))
        {
            if (priority > job.Priority) job.Priority = priority;
            // Before it starts, a job can still aim higher. Later the next draw asks again.
            if (!job.Started) job.Quality = Math.Max(job.Quality, quality);
            return false;
        }
        if (_failed.Contains(key)) return false;
        if (_deferredUntil.TryGetValue(key, out double until) && _seconds() < until) return false;
        _jobs[key] = job = new StreamJob(this, material, key, unlit) { Quality = quality, Priority = priority };
        _uploads.Add(job);
        return true;
    }

#if !SMALLGAME
    /// <summary>MA-047 — the player's look packs, or null. It is here because every renderer of native objects has this one.</summary>
    public LookPackArt? LookPacks { get; set; }
#endif

    /// <summary>AS2 — other art that shares the queue and its budget per frame (remodelled rocks and, since MA-020, ships).</summary>
    internal void AddUpload(IHdUploadJob job) => _uploads.Add(job);
    internal void RemoveUpload(IHdUploadJob job) => _uploads.Remove(job);

    /// <summary>Run this frame's share of upload work. Call once per frame, before drawing.</summary>
    public void PumpUploads(double budgetMs, bool flying = false)
    {
        if (!Streaming && _uploads.Count == 0) return;
        FinishResolves();
        FinishPrewarmPlan();
        if (_uploads.Count > 0)
        {
            _uploads.Pump(budgetMs);
            // MonoGame leaves an index buffer bound after its upload, and does not bind the old one again when the next draw uses the same
            // as the last one did: that mesh would be drawn with the corners of the uploaded one, mostly as nothing (LA1).
            _gd.Indices = null;
            Uploads.Frame(_uploads.LastFrameMs, ResidentBytes, flying);
        }
        if (_prewarmActive && _prewarmPlanning is null && !_jobs.Values.Any(j => j.Prewarm))
        {
            _prewarmActive = false;
            var ready = _prewarmKeys.Where(_resident.ContainsKey).ToArray();
            Log($"prewarm complete in {Stopwatch.GetElapsedTime(_prewarmStarted).TotalSeconds:F1} s: {ready.Length}/{_prewarmKeys.Count} materials, "
                + $"{Mib(ready.Sum(k => _resident[k].Bytes))} MiB; total {Mib(ResidentBytes)}/{Mib(_budget, 0)} MiB");
        }
        if (Uploads.SummaryDue(_seconds())) LogTotals();
    }

    private void LogTotals()
        => Log($"uploads: {Uploads}; total {Mib(ResidentBytes)}/{Mib(_budget, 0)} MiB, peak {Mib(Uploads.PeakResidentBytes)}");

    /// <summary>Totals since start, logged once a minute while there is upload work, and at exit.</summary>
    public HdUploadTotals Uploads { get; } = new();

    private void FinishResolves()
    {
        if (_resolving.Count == 0) return;
        foreach (var (key, (task, warmPixels)) in _resolving.Where(r => r.Value.Task.IsCompleted).ToArray())
        {
            _resolving.Remove(key);
            if (task.IsFaulted)
            {
                // Resolve reports expected problems itself. Anything else must not retry every frame.
                Log($"'{key.Texture}' could not be checked ({task.Exception!.InnerException!.Message}); using native material");
                key.Source.Pack.Reject(key.Model, key.Texture);
                continue;
            }
            if (warmPixels is { } pixels && Mode != HdDrawMode.Off) Warm(key.Model, key.Texture, pixels, key.Source);
        }
    }

    /// <summary>Upload the maps of a match's hulls and stations before they are first seen.
    /// <paramref name="textures"/> runs on the thread pool and names (model, texture) pairs.
    /// Replaces an earlier pre-warm. <paramref name="lookTextures"/> (MA-020) come from the pack of the active
    /// look, <paramref name="look"/>.</summary>
    public void BeginPrewarm(Func<IReadOnlyList<(string Model, string Texture)>> textures,
        IReadOnlyList<(string Model, string Texture)>? lookTextures = null, HdPackSource? look = null)
    {
        CancelPrewarm();
        if (!Streaming || Mode == HdDrawMode.Off || !CompressedAvailable()) return;
        bool unlit = Mode != HdDrawMode.Pbr;
        string[] names = MapNames(unlit);
        int generation = _prewarmGeneration;
        _prewarmStarted = Stopwatch.GetTimestamp();
        _prewarmActive = true;
        _prewarmPlanning = Task.Run(() =>
        {
            var found = new Dictionary<string, HdPrewarm.Candidate>(StringComparer.OrdinalIgnoreCase);
            foreach (var (model, texture, source) in (lookTextures ?? []).Select(t => (t.Model, t.Texture, SourceFor(t.Model, t.Texture, look)))
                .Concat(textures().Select(t => (t.Model, t.Texture, _main))))
            {
                if (Volatile.Read(ref _prewarmGeneration) != generation) break;
                if (source.Pack.Resolve(model, texture, source.OpenNative) is not { Compressed: true } material || found.ContainsKey(material.Key) || Painted(material, unlit)) continue;
                try
                {
                    var headers = new StreamHeaders([], ReadHeaders(material, names));
                    found[material.Key] = new(material, Enumerable.Range(MinQuality, MaxQuality - MinQuality + 1).Select(headers.Bytes).ToArray());
                }
                catch (Exception e) when (IsMapError(e)) { } // the first draw reports it
            }
            return (found.Values.ToList(), unlit);
        });
    }

    public void CancelPrewarm()
    {
        Interlocked.Increment(ref _prewarmGeneration);
        _prewarmPlanning = null;
        _prewarmActive = false;
        _prewarmKeys.Clear();
        foreach (var job in _jobs.Values.Where(j => j.Priority == HdUploadPriority.Prewarm).ToArray()) Cancel(job);
        foreach (var job in _jobs.Values) job.Prewarm = false;
    }

    private void FinishPrewarmPlan()
    {
        if (_prewarmPlanning is not { IsCompleted: true } planning) return;
        _prewarmPlanning = null;
        if (planning.IsFaulted)
        {
            _prewarmActive = false;
            Log($"prewarm skipped ({planning.Exception!.InnerException!.Message}); maps load on demand");
            return;
        }
        var (candidates, unlit) = planning.Result;
        var choices = HdPrewarm.Fit(candidates, PrewarmCapBytes, QualityFor(WarmProjectedPixels) - MinQuality);
        int full = 0;
        foreach (var choice in choices)
        {
            string key = choice.Material.Key + (unlit ? "|unlit" : "");
            _prewarmKeys.Add(key);
            if (choice.Bytes == candidates.First(c => c.Material == choice.Material).BytesByQuality[^1]) full++;
        }
        foreach (var choice in choices)
        {
            string key = choice.Material.Key + (unlit ? "|unlit" : "");
            int quality = MinQuality + choice.Step;
            if (_resident.TryGetValue(key, out var hit)
                && (hit.Quality >= quality || hit.Headers?.SameMips(hit.Quality, quality) == true)) continue;
            Request(choice.Material, key, quality, unlit, HdUploadPriority.Prewarm);
            if (_jobs.TryGetValue(key, out var job)) job.Prewarm = true;
        }
        Log($"prewarm: {choices.Count}/{candidates.Count} materials, {Mib(choices.Sum(c => c.Bytes))} MiB of {Mib(PrewarmCapBytes, 0)} MiB, "
            + $"{full} at full detail, planned in {Stopwatch.GetElapsedTime(_prewarmStarted).TotalMilliseconds:F0} ms");
    }

    private const int MinQuality = 6;
    private static string[] MapNames(bool unlit) => unlit ? ["basecolor"] : HdPack.MapNames;

    /// <summary>Room for a set under the existing rules: evict the least recently used one,
    /// never one drawn in the last <see cref="EvictionIdleSeconds"/>. A pre-warm only
    /// displaces sets the current match does not list.</summary>
    private bool Reserve(StreamJob job, long bytes)
    {
        if (bytes > _budget) throw new InvalidDataException("material exceeds texture memory budget");
        bool prewarm = job.Priority == HdUploadPriority.Prewarm;
        while (ResidentBytes + bytes > _budget)
        {
            var oldest = _resident.Where(r => !prewarm || !_prewarmKeys.Contains(r.Key))
                .OrderBy(r => r.Value.LastUse).FirstOrDefault();
            if (oldest.Value is null || _seconds() - oldest.Value.LastUseSeconds < EvictionIdleSeconds)
            {
                if (prewarm) return false;
                _pressureUntil = _seconds() + EvictionIdleSeconds;
                // Giving detail back is what frees memory, so it may drop its own old maps first.
                if (_resident.TryGetValue(job.Key, out var own) && own.Bytes > bytes) { Drop(job.Key, own); continue; }
                _deferredUntil[job.Key] = _seconds() + .5;
                return false;
            }
            if (oldest.Key.Equals(job.Key, StringComparison.OrdinalIgnoreCase)) Drop(oldest.Key, oldest.Value);
            else Evict(oldest.Key, oldest.Value);
        }
        ResidentBytes += bytes;
        return true;
    }

    private void Evict(string key, Resident resident)
    {
        Drop(key, resident);
        Uploads.Evictions++;
        if (_jobs.TryGetValue(key, out var job)) Cancel(job);
    }

    private void Drop(string key, Resident resident)
    {
        foreach (var map in resident.Maps) map.Dispose();
        ResidentBytes -= resident.Bytes;
        _resident.Remove(key);
    }

    private void Cancel(StreamJob job)
    {
        _uploads.Remove(job);
        _jobs.Remove(job.Key);
        job.Dispose();
    }

    private void ResetStreaming()
    {
        CancelPrewarm();
        foreach (var job in _jobs.Values.ToArray()) Cancel(job);
        _pressureUntil = double.NegativeInfinity;
    }

    private static bool IsMapError(Exception e) => e is IOException or InvalidDataException or UnauthorizedAccessException
        or ArgumentException or InvalidOperationException or NotSupportedException or OverflowException;
    private static string Mib(long bytes, int digits = 2) => (bytes / 1048576.0).ToString("F" + digits, CultureInfo.InvariantCulture);
    private static void Log(string message) => Console.WriteLine("[hd] " + message);

    /// <summary>One material set on its way to the GPU: headers, reservation, then slices.</summary>
    private sealed class StreamJob(HdMaterialRenderer owner, HdPack.Material material, string key, bool unlit) : IHdUploadJob, IDisposable
    {
        public string Key => key;
        public required HdUploadPriority Priority { get; set; }
        public required int Quality { get; set; }
        public bool Prewarm { get; set; }
        public bool Started => _headers is not null;
        public bool Drawable => _stream?.Drawable == true;
        private Task<StreamHeaders>? _headers;
        private HdCompressedUpload.Streamed? _target;
        private HdMapStream? _stream;
        private Resident? _published;
        private long _bytes;
        private double _workMs, _worstSliceMs;
        private int _slices;

        public HdUploadStep Step()
        {
            long started = Stopwatch.GetTimestamp();
            try
            {
                if (_headers is null)
                {
                    string[] names = MapNames(unlit);
                    // The current maps of this key already carry their headers.
                    _headers = owner._resident.TryGetValue(key, out var hit) && hit.Headers is { } known
                        ? Task.FromResult(known)
                        : Task.Run(() => new StreamHeaders(names.Select(n => owner.MapPath(material, n)).ToArray(), owner.ReadHeaders(material, names)));
                }
                if (!_headers.IsCompleted) return HdUploadStep.Waiting;
                var headers = _headers.GetAwaiter().GetResult();
                if (_stream is null)
                {
                    if (!FilesHere(headers.Paths)) return HdUploadStep.Waiting;
                    long bytes = headers.Bytes(Quality);
                    if (!owner.Reserve(this, bytes)) { owner._jobs.Remove(key); return HdUploadStep.Finished; }
                    _bytes = bytes;
                    int[] first = headers.First(Quality);
                    _target = new(owner._compressed!, owner._gd, headers.Maps, first, colorSrgb: !unlit, opaque: ReadsOpaque(material, unlit));
                    _stream = new(headers.Paths, HdSlicePlan.Build(headers.Maps, first), _target);
                }
                if (!_stream.Step()) return HdUploadStep.Waiting;
                double ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                _workMs += ms; _worstSliceMs = Math.Max(_worstSliceMs, ms); _slices++;
                if (_published is null && (_stream.Complete || _stream.Drawable && !owner._resident.ContainsKey(key))) Publish(headers);
                if (!_stream.Complete) return HdUploadStep.Progress;
                _stream.Dispose();
                LetGo(headers.Paths);
                owner._jobs.Remove(key);
                owner.Uploads.Set(_bytes);
                Log($"'{key}' resident: {Mib(_bytes)} MiB; total {Mib(owner.ResidentBytes)}/{Mib(owner._budget, 0)} MiB (all mips); "
                    + $"{(Prewarm ? "prewarm" : "streamed")} {_workMs:F1} ms in {_slices} slices, worst {_worstSliceMs:F1} ms");
                return HdUploadStep.Finished;
            }
            catch (Exception e) when (IsMapError(e))
            {
                if (_published is not null) { owner._resident.Remove(key); _published = null; }
                Dispose();
                owner._jobs.Remove(key);
                owner._failed.Add(key);
                Log($"'{key}' maps unavailable ({e.Message}); using native material");
                return HdUploadStep.Finished;
            }
        }

        /// <summary>BR1 — a page asks for them all at once and waits.</summary>
        private static bool FilesHere(string[] paths)
        {
            if (!ContentFiles.ComesInPacks) return true;
            bool here = true;
            foreach (string path in paths) here &= ContentFiles.Here(path[ContentRoot.Length..]);
            return here;
        }

        private static void LetGo(string[] paths)
        {
            if (ContentFiles.ComesInPacks) foreach (string path in paths) ContentFiles.LetGo(path[ContentRoot.Length..]);
        }

        private const string ContentRoot = "/Content/";

        private void Publish(StreamHeaders headers)
        {
            double detail = owner._seconds();
            if (owner._resident.TryGetValue(key, out var old)) owner.Drop(key, old);
            _published = new Resident(_target!.Textures, _bytes, Quality)
            {
                Headers = headers, LastUse = ++owner._clock, LastUseSeconds = detail, LastDetailSeconds = detail,
            };
            owner._resident[key] = _published;
            owner._deferredUntil.Remove(key);
        }

        /// <summary>Abandon the upload. Published maps belong to the resident set.</summary>
        public void Dispose()
        {
            _stream?.Dispose();
            if (_published is not null) return;
            _target?.Dispose();
            owner.ResidentBytes -= _bytes;
            _bytes = 0;
        }
    }
}

/// <summary>PW1 — upload totals for the log: the numbers the acceptance run reads.</summary>
public sealed class HdUploadTotals
{
    public const double SummarySeconds = 60;
    public int Sets { get; private set; }
    public long Bytes { get; private set; }
    public double WorstFrameMs { get; private set; }
    public double WorstFlyingMs { get; private set; }
    public int FramesOver8Ms { get; private set; }
    public int FramesOver20Ms { get; private set; }
    public int Evictions { get; set; }
    public long PeakResidentBytes { get; private set; }
    private bool _changed;
    private double _nextSummary = double.NegativeInfinity;

    public void Set(long bytes) { Sets++; Bytes += bytes; }
    public void Frame(double ms, long residentBytes, bool flying = false)
    {
        if (flying) WorstFlyingMs = Math.Max(WorstFlyingMs, ms);
        WorstFrameMs = Math.Max(WorstFrameMs, ms);
        if (ms > 8) FramesOver8Ms++;
        if (ms > 20) FramesOver20Ms++;
        PeakResidentBytes = Math.Max(PeakResidentBytes, residentBytes);
        _changed = true;
    }
    public bool SummaryDue(double seconds)
    {
        if (!_changed) return false;
        if (double.IsNegativeInfinity(_nextSummary)) _nextSummary = seconds + SummarySeconds;
        if (seconds < _nextSummary) return false;
        _nextSummary = seconds + SummarySeconds;
        _changed = false;
        return true;
    }
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Sets} sets, {Bytes / 1048576.0:F2} MiB, worst frame {WorstFrameMs:F1} ms (flying {WorstFlyingMs:F1}), "
            + $"{FramesOver8Ms} over 8 ms, {FramesOver20Ms} over 20 ms, {Evictions} evictions");
}
