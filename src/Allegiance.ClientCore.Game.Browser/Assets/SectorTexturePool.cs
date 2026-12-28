using System.Diagnostics;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.Browser.Assets;

/// <summary>Only Pump touches graphics, at most eight decoded/uploaded rows per
/// RAF. A completed texture replaces its prior surface atomically. Old entry
/// copies remain usable until then; missing remote textures render lit-solid.</summary>
public sealed class SectorTexturePool : IDisposable
{
    public const int RowsPerFrame = 8;
    public const int MaximumPlanetPosters = 2 * (AlephGlimpseRenderer.MaxGlimpses + 2);   // a planet and a nebula dome for each sector
    private sealed record Ready(string? Hash, Texture2D Texture, int Frames = 0, int ResidentFrames = 0);
    private sealed class Upload(string source, string? hash, CancellationToken token)
    {
        internal readonly string Source = source;
        internal readonly string? Hash = hash;
        internal readonly CancellationToken Token = token;
        internal IncrementalSurface? Surface;
        internal Func<GraphicsDevice, Texture2D>? Fallback;
        internal readonly TaskCompletionSource Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Texture2D? Texture;
        internal byte[]? Rows;
        internal int Frames, QueuedAt;
    }
    private readonly SectorManifest _manifest;
    private readonly StagedAssetSource _base;
    private readonly Dictionary<string, Ready> _ready = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<Upload> _uploads = new(), _posters = new();
    private readonly Dictionary<string, Upload> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _planetNames = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _planetMisses = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, StagedAsset> _declared;
    private int _frame;
    private long _planetContentRevision = -1;
    private short _current = -1;
    private short? _prefetch;
    private bool _disposed;
    public long Revision { get; private set; }
    public double MaximumPumpMilliseconds { get; private set; }
    public int UploadedTextures { get; private set; }
    public int PendingTextures => _uploads.Count + _posters.Count;
    public SectorTexturePool(SectorManifest manifest, StagedAssetSource resident)
    {
        _manifest = manifest; _base = resident;
        _declared = manifest.Sectors.SelectMany(s => s.Assets).DistinctBy(a => StagedManifest.Canonical(a.Source))
            .ToDictionary(a => StagedManifest.Canonical(a.Source), StringComparer.OrdinalIgnoreCase);
        Revision = ++resident.TextureRevision;
        resident.StreamedSources = _declared.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        resident.TextureLookup = Lookup;
    }
    public bool IsResident(short sector) => _manifest.Sectors.FirstOrDefault(s => s.SectorId == sector) is { } pack &&
        pack.Assets.All(a => _ready.TryGetValue(StagedManifest.Canonical(a.Source), out var value) && value.Hash == a.Sha256);
    public bool IsSourceReady(string source) => _ready.ContainsKey(StagedManifest.Canonical(source)) || (!IsPlanet(source) && _base.Contains(source));
    public object Metrics => new { uploadedTextures = UploadedTextures, pendingTextures = PendingTextures, revision = Revision,
        maximumPumpMs = MaximumPumpMilliseconds,
        readySectors = _manifest.Sectors.Where(s => IsResident(s.SectorId)).Select(s => s.SectorId).ToArray(),
        planetInterest = _planetNames.ToArray(), pendingPlanets = _posters.Select(p => p.Source).ToArray(),
        surfaces = _ready.Select(pair => new { source = pair.Key, sha256 = pair.Value.Hash, width = pair.Value.Texture.Width,
            height = pair.Value.Texture.Height, preparationFrames = pair.Value.Frames, residentFrames = pair.Value.ResidentFrames }).ToArray() };
    /// <summary>A sky picture: a planet or the nebula of the dome. Both are 2048x2048 and never decoded in one frame.</summary>
    private static bool IsPlanet(string source) => (source.StartsWith("nebplnt", StringComparison.OrdinalIgnoreCase)
            || source.StartsWith("environment", StringComparison.OrdinalIgnoreCase))
        && source.EndsWith("bmp.mdl", StringComparison.OrdinalIgnoreCase);
    private (bool, Texture2D?) Lookup(string stem, bool colorKey)
    {
        // No file open, decode or upload here, including resident mapgen/base art.
        string name = stem + ".mdl";
        if (_ready.TryGetValue(name, out var ready)) return (true, ready.Texture);
        if (colorKey && (IsPlanet(name) || _planetNames.Contains(name)))
        {
            if (_planetNames.Contains(name)) QueueResidentPlanet(stem, name);
            return (true, null);
        }
        return (_base.StreamedSources?.Contains(name) == true && !_base.Contains(name), null);
    }
    private void QueueResidentPlanet(string stem, string name)
    {
        if (_pending.ContainsKey(name) || (_planetMisses.TryGetValue(name, out long revision) && revision == _base.ContentRevision)) return;
        try
        {
            var job = new Upload(name, _declared.GetValueOrDefault(name)?.Sha256, default);
            var (mdl, png) = HdSkyGuard.NativePlanetTextureStems(stem);
            if (_base.Contains(mdl + ".mdl"))
            {
                byte[] bytes = _base.Bytes(mdl + ".mdl");
                if (NativeStationTexture.ImportedImagePath(bytes) is null) job.Surface = new(bytes);
                else
                {
                    // Preserve the ASCII namespace fallback, but only in Pump.
                    job.Fallback = device =>
                    {
                        var decoded = NativeStationTexture.Decode(device, _base, mdl);
                        return NativeStationTexture.Upload(device, decoded.Width, decoded.Height,
                            Allegiance.Core.MdlTextureDecoder.ToPremultipliedRgba(decoded, 10));
                    };
                }
            }
            else if (_base.Contains(png + ".png"))
                job.Fallback = device => { using var stream = _base.OpenRead(png + ".png"); return Texture2D.FromStream(device, stream); };
            else return; // Byte promotion advances ContentRevision and the sky retries.
            Enqueue(job, poster: true);
        }
        catch (Exception error)
        {
            _planetMisses[name] = _base.ContentRevision;
            Console.WriteLine($"[browser] planet poster '{stem}' unavailable ({error.Message}) — skipping the planet");
        }
    }
    private void Enqueue(Upload job, bool poster)
    {
        job.QueuedAt = _frame;
        _pending.Add(job.Source, job);
        (poster ? _posters : _uploads).Enqueue(job);
    }
    public async Task PrepareAsync(SectorVisualPack batch, StagedAssetSource staged, CancellationToken token)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(SectorTexturePool));
        var tasks = new List<Task>();
        foreach (var asset in batch.Assets)
        {
            string source = StagedManifest.Canonical(asset.Source);
            if (_ready.TryGetValue(source, out var ready) && ready.Hash == asset.Sha256) continue;
            token.ThrowIfCancellationRequested();
            if (!_pending.TryGetValue(source, out var upload))
            {
                upload = new Upload(source, asset.Sha256, token) { Surface = new(staged.Bytes(asset.Source)) };
                Enqueue(upload, IsPlanet(source));
            }
            tasks.Add(upload.Done.Task);
        }
        await Task.WhenAll(tasks).WaitAsync(token);
    }
    /// <summary>Current + prefetch + the six eligible glimpse destinations.
    /// Names come from those clusters, never from the full map's planet library.</summary>
    public void RetainPlanets(IEnumerable<string> stems)
    {
        var names = stems.Where(s => !string.IsNullOrEmpty(s)).Select(s => s + ".mdl").Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaximumPlanetPosters).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool changed = !_planetNames.SetEquals(names);
        if (!changed && _planetContentRevision == _base.ContentRevision) return;
        _planetContentRevision = _base.ContentRevision;
        _planetNames.Clear(); _planetNames.UnionWith(names);
        foreach (string name in _planetMisses.Keys.Where(n => !names.Contains(n)).ToArray()) _planetMisses.Remove(name);
        if (changed) Retain(_current, _prefetch);
        int count = _posters.Count;
        for (int i = 0; i < count; i++)
        {
            var job = _posters.Dequeue();
            if (names.Contains(job.Source)) _posters.Enqueue(job);
            else { job.Texture?.Dispose(); _pending.Remove(job.Source); job.Done.TrySetCanceled(); }
        }
        // Resident bytes for a selected/prefetched sky use the same queue as a
        // poster requested by SetCluster. Promotion can supply those bytes later.
        foreach (string name in names)
            if (!_ready.ContainsKey(name)) QueueResidentPlanet(name[..^4], name);
    }
    public void Retain(short current, short? prefetch)
    {
        _current = current; _prefetch = prefetch;
        var names = _manifest.Sectors.Where(s => s.SectorId == current || s.SectorId == prefetch)
            .SelectMany(s => s.Assets).Select(a => StagedManifest.Canonical(a.Source))
            .Where(n => !IsPlanet(n) || _planetNames.Contains(n)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        names.UnionWith(_planetNames);
        foreach (string name in _ready.Keys.Where(n => !names.Contains(n)).ToArray())
        { _ready[name].Texture.Dispose(); _ready.Remove(name); _base.TextureRevision = ++Revision; }
    }
    public void Pump(GraphicsDevice device)
    {
        // Both kinds share ONE row budget; a poster never adds a second pump.
        _frame++;
        var queue = _posters.Count > 0 ? _posters : _uploads;
        if (!queue.TryPeek(out var upload)) return;
        long start = Stopwatch.GetTimestamp();
        try
        {
            upload.Token.ThrowIfCancellationRequested();
            upload.Frames++;
            if (upload.Fallback is { } fallback) upload.Texture = fallback(device);
            else
            {
                var surface = upload.Surface!;
                if (upload.Texture is null)
                {
                    upload.Texture = new Texture2D(device, surface.Width, surface.Height, false, SurfaceFormat.Color);
                    upload.Rows = new byte[surface.Width * 4 * RowsPerFrame];
                    return; // allocation and decoding never share a frame
                }
                int first = surface.Row;
                int rows = surface.DecodeRows(upload.Rows!, RowsPerFrame, !upload.Source.StartsWith("bgrnd", StringComparison.OrdinalIgnoreCase));
                upload.Texture.SetData(0, new Rectangle(0, first, surface.Width, rows), upload.Rows!, 0, rows * surface.Width * 4);
                if (!surface.Complete) return;
            }
            if (_ready.Remove(upload.Source, out var previous)) previous.Texture.Dispose();
            _ready[upload.Source] = new(upload.Hash, upload.Texture!, upload.Frames, _frame - upload.QueuedAt);
            upload.Texture = null; queue.Dequeue(); _pending.Remove(upload.Source);
            _base.TextureRevision = ++Revision; UploadedTextures++;
            upload.Done.TrySetResult();
        }
        catch (OperationCanceledException) { upload.Texture?.Dispose(); queue.Dequeue(); _pending.Remove(upload.Source); upload.Done.TrySetCanceled(upload.Token); }
        catch (Exception error)
        {
            upload.Texture?.Dispose(); queue.Dequeue(); _pending.Remove(upload.Source);
            if (IsPlanet(upload.Source) || _planetNames.Contains(upload.Source)) _planetMisses[upload.Source] = _base.ContentRevision;
            upload.Done.TrySetException(error);
            Console.WriteLine($"[browser] visual '{upload.Source}' unavailable ({error.Message})");
        }
        finally { MaximumPumpMilliseconds = Math.Max(MaximumPumpMilliseconds, Stopwatch.GetElapsedTime(start).TotalMilliseconds); }
    }
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true; _base.TextureLookup = null; _base.StreamedSources = null;
        _base.TextureRevision = ++Revision;
        foreach (var texture in _ready.Values) texture.Texture.Dispose();
        foreach (var upload in _pending.Values) { upload.Texture?.Dispose(); upload.Done.TrySetCanceled(); }
        _uploads.Clear(); _posters.Clear(); _pending.Clear(); _ready.Clear(); _planetNames.Clear(); _planetMisses.Clear();
    }
}
