using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.Core;
using Allegiance.Core.Imaging;
using Allegiance.Core.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// MA-020 — the live look switch. <see cref="Look"/> is what the player asked for; <see cref="ShownLook"/> is what a
/// ship type is drawn with right now. A type changes over only when its new model, textures and first HD maps are on
/// the GPU, so a switch never waits: files are read and prepared on the thread pool, and the upload runs in slices in
/// the queue the HD maps use (<see cref="HdUploadScheduler"/>), under the same frame budget.
/// Drawing only: scale, hardpoints, nozzles and shield shape stay classic (see the class comment).
/// </summary>
public sealed partial class NativeShipRenderer
{
    /// <summary>Ships prepared or uploading at once. This bounds the prepared copies in main memory.</summary>
    internal const int MaxLookJobs = 3;

    private readonly Dictionary<string, ShipLook> _shown = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HdUploadPriority> _lookQueue = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, LookJob> _lookJobs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<LookKey, string[]> _lookStems = new();

    /// <summary>The look the player asked for. Without a remodel pack every ship is classic anyway.</summary>
    public ShipLook Look { get; set; }

    /// <summary>Goes up when a ship type changes over; for callers that keep resolved art.</summary>
    public int ShownRevision { get; private set; }

    /// <summary>The texture overrides of the hulls that use a model, so a remodel is loaded with all of them.</summary>
    public Func<string, IEnumerable<string?>>? HullTextures { get; set; }

    /// <summary>The HD pack that a look's maps come from; null is the shared one.</summary>
    public HdPackSource? HdSourceOf(ShipLook look) => look == ShipLook.Remodelled ? _remodelHd : null;

    /// <summary>The look to draw this ship type with in this frame. Never waits, except in recorded benchmarks and
    /// captures (no streaming), which need the same picture on every run.</summary>
    public ShipLook ShownLook(string modelStem)
    {
        if (_remodel is null || string.IsNullOrEmpty(modelStem)) return ShipLook.Classic;
        bool seen = _shown.TryGetValue(modelStem, out var shown);
        var wanted = _noRemodel.Contains(modelStem) ? ShipLook.Classic : Look;
        if (seen && shown == wanted) return shown;
        if (wanted == ShipLook.Remodelled)
        {
            if (!_hd.Streaming) wanted = LookFor(modelStem, wanted);
            else if (!_models.ContainsKey(new(wanted, modelStem)))
            {
                if (MeshFor(modelStem) is null) return ShipLook.Classic;   // a look cannot add a ship
                RequestLook(modelStem, HdUploadPriority.Visible);
                if (!seen) _shown[modelStem] = ShipLook.Classic;
                return ShipLook.Classic;
            }
        }
        // Without its HD maps the ship would flash up in its plain texture. Keep the old look until they are there.
        if (seen && !MapsSettled(modelStem, wanted)) return shown;
        _shown[modelStem] = wanted;
        if (seen) ShownRevision++;
        return wanted;
    }

    /// <summary>Load these remodels in the background, after everything that is on screen.</summary>
    public void PreloadLooks(IEnumerable<string> modelStems)
    {
        if (_remodel is null) return;
        foreach (string stem in modelStems) RequestLook(stem, HdUploadPriority.Prewarm);
    }

    /// <summary>Whether it is known if this ship type has a usable remodel.</summary>
    public bool LookDecided(string modelStem)
        => _remodel is null || _noRemodel.Contains(modelStem) || _models.ContainsKey(new(ShipLook.Remodelled, modelStem));

    /// <summary>Its remodel is loaded.</summary>
    public bool HasUsableRemodel(string modelStem) => _models.ContainsKey(new(ShipLook.Remodelled, modelStem));

    /// <summary>The textures whose HD maps a ship type uses in a look that is loaded.</summary>
    public IReadOnlyList<string> TexturesOf(string modelStem, ShipLook wanted)
    {
        var key = new LookKey(LookFor(modelStem, wanted), modelStem);
        if (_lookStems.TryGetValue(key, out var stems)) return stems;
        if (MeshFor(modelStem) is null || !_parsed.TryGetValue(key, out var file)) return [];
        var assets = key.Look == ShipLook.Classic ? _assets : _remodel!;
        stems = HdPrewarm.TextureStems(file, new(modelStem, null), stem => assets.Exists(stem + ".mdl"))
            .Concat(Overrides(modelStem).Select(name => TextureStemFor(modelStem, name, key.Look)).OfType<string>())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return _lookStems[key] = stems;
    }

    /// <summary>Start waiting jobs. Call once per frame before <see cref="HdMaterialRenderer.PumpUploads"/>.</summary>
    public void PumpLooks()
    {
        while (_lookQueue.Count > 0 && _lookJobs.Count < MaxLookJobs)
        {
            var (stem, priority) = _lookQueue.MaxBy(q => q.Value);
            _lookQueue.Remove(stem);
            var overrides = Overrides(stem);
            var job = new LookJob(this, stem, Task.Run(() => Prepare(stem, overrides))) { Priority = priority };
            _lookJobs[stem] = job;
            _hd.AddUpload(job);
        }
    }

    private string[] Overrides(string modelStem)
        => HullTextures?.Invoke(modelStem).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray() ?? [];

    private void RequestLook(string stem, HdUploadPriority priority)
    {
        if (LookDecided(stem)) return;
        if (_lookJobs.TryGetValue(stem, out var job)) { if (priority > job.Priority) job.Priority = priority; }
        else if (!_lookQueue.TryGetValue(stem, out var queued) || priority > queued) _lookQueue[stem] = priority;
    }

    private bool MapsSettled(string modelStem, ShipLook look)
    {
        bool settled = true;
        foreach (string texture in TexturesOf(modelStem, look)) settled &= _hd.MapsSettled(modelStem, texture, HdSourceOf(look));
        return settled;
    }

    /// <summary>The same work without waiting for a frame: the Hull Inspector, tools and recorded benchmarks.</summary>
    private void LoadLookNow(string stem)
    {
        _lookQueue.Remove(stem);
        if (_lookJobs.TryGetValue(stem, out var running)) { _hd.RemoveUpload(running); running.Dispose(); }
        var overrides = Overrides(stem);
        var read = new Task<PreparedShip>(() => Prepare(stem, overrides));
        read.RunSynchronously();   // the task keeps a failure for the job to report
        using var job = new LookJob(this, stem, read);
        while (job.Step() != HdUploadStep.Finished) { }
    }

    private void CancelLooks()
    {
        _lookQueue.Clear();
        foreach (var job in _lookJobs.Values.ToArray()) { _hd.RemoveUpload(job); job.Dispose(); }
    }

    // ── on the thread pool ──────────────────────────────────────────────

    /// <summary>One mesh with every vertex buffer a draw can ask for, still in main memory.</summary>
    private sealed record PreparedMesh(VertexPositionNormalTexture[] Vertices, uint[] Indices, NativeMaterialParts Parts,
        PbrVertex[]? Pbr, PbrVertex[]? LegacyPbr, VertexPositionNormalTexture[]? LegacyClassic, float MeshRadius, float MaxVertexRadius);

    /// <param name="Pixels">Null when only the graphics device can decode the image.</param>
    private sealed record PreparedTexture(LookKey Key, MdlTexture? Pixels);

    private sealed record PreparedShip(MdlFile File, PreparedMesh Mesh, PreparedMesh?[] Levels, PreparedTexture[] Textures, string[] Stems, double Milliseconds);

    /// <summary>Read a remodel whole, or not at all: a mesh without its texture would wear the classic one, which does
    /// not fit it. Touches no graphics object and nothing the drawing thread changes.</summary>
    private PreparedShip Prepare(string stem, string[] overrides)
    {
        var remodel = _remodel!;
        long started = Stopwatch.GetTimestamp();
        if (!remodel.Provides(stem + ".mdl")) throw new InvalidDataException("not in the pack");
        bool Exists(string texture) => remodel.Exists(texture + ".mdl");
        var file = MdlFile.Parse(AssetSources.ReadAllBytes(remodel, stem + ".mdl"));
        var names = HdPrewarm.TextureStems(file, new(stem, null), Exists)
            .Concat(overrides.Where(RemodelHasTexture)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var textures = new List<PreparedTexture>();
        foreach (string texture in names)
        {
            bool own = RemodelHasTexture(texture);
            if (!own && _remodelHd!.Pack.Lists(stem, texture)) throw new InvalidDataException($"it has HD maps for '{texture}' but no '{texture}.mdl'");
            if (!Exists(texture)) throw new InvalidDataException($"texture '{texture}' is missing");
            try { textures.Add(new(new(own ? ShipLook.Remodelled : ShipLook.Classic, texture), DecodeOffThread(remodel, texture))); }
            catch (Exception) { throw new InvalidDataException($"texture '{texture}' is damaged"); }
        }
        bool plain = false, reversed = false;
        foreach (string texture in names)
        {
            var maps = _remodelHd!.Owns(stem, texture) ? _remodelHd : _hd.SharedPack;
            if (!maps.Pack.Lists(stem, texture)) continue;
            if (maps.HasReversedRows(texture)) reversed = true; else plain = true;
        }
        var mesh = PrepareMesh(file.Meshes, file.LodLevels, plain, reversed);
        var levels = file.LodLevels.Select(level =>
        {
            try { return PrepareMesh(level.Meshes, null, plain, reversed); }
            catch (Exception) { return null; }
        }).ToArray();
        return new(file.WithoutGeometry(), mesh, levels, [.. textures], names, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }

    private static PreparedMesh PrepareMesh(IReadOnlyList<MdlMesh> meshes, IReadOnlyList<MdlLodLevel>? lods, bool plain, bool reversed)
    {
        NativeShipGeometry.Merge(meshes, out var vertices, out var indices);
        var legacy = reversed ? NativeMaterialParts.ReverseTextureV(vertices) : null;
        return new(vertices, indices, new(meshes, vertices, indices), plain ? PbrVertex.Build(vertices, indices) : null,
            legacy is null ? null : PbrVertex.Build(legacy, indices), legacy,
            NativeShipResolver.MergedRadius(meshes), NativeShipResolver.MaxVertexRadius(meshes, lods));
    }

    /// <summary>As <see cref="NativeStationTexture.Decode"/>, but without the graphics device; null when that is needed
    /// (an image that is not a plain PNG).</summary>
    private static MdlTexture? DecodeOffThread(IAssetSource assets, string stem)
    {
        byte[] data = AssetSources.ReadAllBytes(assets, stem + ".mdl");
        if (NativeStationTexture.ImportedImagePath(data) is not { } image) return MdlTextureDecoder.Decode(data, flipVertical: false);
        if (!assets.Exists(image)) throw new FileNotFoundException(image);
        try
        {
            var png = RgbPng.Decode(AssetSources.ReadAllBytes(assets, image), maxDimension: 8192, texture: true);
            return new(png.Width, png.Height, png.Rgba);
        }
        catch (Exception) { return null; }
    }

    // ── on the drawing thread ───────────────────────────────────────────

    /// <summary>One remodel on its way to the GPU. Nothing is visible to the caches until it is complete.</summary>
    private sealed class LookJob(NativeShipRenderer owner, string stem, Task<PreparedShip> prepared) : IHdUploadJob, IDisposable
    {
        public HdUploadPriority Priority { get; set; } = HdUploadPriority.Visible;
        public bool Drawable => false;
        private Task<PreparedShip>? _prepared = prepared;
        private IEnumerator<bool>? _upload;
        private readonly List<GraphicsResource> _made = [];
        private double _read, _milliseconds, _worst;
        private int _slices;

        public HdUploadStep Step()
        {
            if (_prepared is { IsCompleted: false }) return HdUploadStep.Waiting;
            long started = Stopwatch.GetTimestamp();
            try
            {
                _upload ??= Upload(_prepared!.GetAwaiter().GetResult());
                _prepared = null;   // from here only the upload holds the copy in main memory
                bool more = _upload.MoveNext();
                double ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                _milliseconds += ms; _worst = Math.Max(_worst, ms); _slices++;
                if (more) return HdUploadStep.Progress;
                Console.WriteLine($"[look] '{stem}' remodel ready: prepared in {_read:F0} ms, uploaded in {_milliseconds:F1} ms, {_slices} slices, worst {_worst:F1} ms");
            }
            catch (Exception e)
            {
                owner._noRemodel.Add(stem);
                Console.WriteLine($"[look] no remodel for '{stem}' ({e.Message}); drawing the classic model");
            }
            Dispose();
            return HdUploadStep.Finished;
        }

        private T Made<T>(T resource) where T : GraphicsResource { _made.Add(resource); return resource; }

        private IEnumerator<bool> Upload(PreparedShip ship)
        {
            _read = ship.Milliseconds;
            var gd = owner._gd;
            var textures = new Dictionary<LookKey, Texture2D>();
            for (int i = 0; i < ship.Textures.Length; i++)
            {
                var (key, pixels) = ship.Textures[i];
                ship.Textures[i] = null!;   // released as soon as it is uploaded
                if (owner._textures.ContainsKey(key)) continue;
                pixels ??= NativeStationTexture.Decode(gd, owner._remodel!, key.Stem);
                var texture = textures[key] = Made(new Texture2D(gd, pixels.Width, pixels.Height));
                int stride = pixels.Width * 4, rows = Math.Max(1, HdSlicePlan.SliceBytes / stride);
                for (int y = 0; y < pixels.Height; y += rows)
                {
                    int count = Math.Min(rows, pixels.Height - y);
                    texture.SetData(0, new Rectangle(0, y, pixels.Width, count), pixels.Rgba, y * stride, count * stride);
                    yield return true;
                }
            }
            NativeShipGeometry? mesh = null;
            foreach (bool _ in Buffers(ship.Mesh, -1, made => mesh = made)) yield return true;
            var levels = new List<NativeShipGeometry>();
            for (int i = 0; i < ship.Levels.Length; i++)
            {
                NativeShipGeometry? level = null;
                if (ship.Levels[i] is { } prepared)
                    foreach (bool _ in Buffers(prepared, i, made => level = made)) yield return true;
                levels.Add(level!);   // null: the caller uses the base mesh
            }
            var own = new LookKey(ShipLook.Remodelled, stem);
            // Another ship may have brought a shared texture in the meantime; the spare one goes with this job.
            foreach (var (key, texture) in textures)
                if (owner._textures.TryAdd(key, texture)) _made.Remove(texture);
            owner._parsed[own] = ship.File;
            owner._lookStems[own] = ship.Stems;
            owner._lodLevels[own] = levels;
            owner._models[own] = mesh!;
            _made.RemoveAll(r => r is not Texture2D);
        }

        private IEnumerable<bool> Buffers(PreparedMesh mesh, int level, Action<NativeShipGeometry> done)
        {
            var gd = owner._gd;
            var indices = Made(new IndexBuffer(gd, IndexElementSize.ThirtyTwoBits, mesh.Indices.Length, BufferUsage.WriteOnly));
            int part = HdSlicePlan.SliceBytes / sizeof(uint);
            for (int i = 0; i < mesh.Indices.Length; i += part)
            {
                indices.SetData(i * sizeof(uint), mesh.Indices, i, Math.Min(part, mesh.Indices.Length - i));
                yield return true;
            }
            VertexBuffer? vertices = null, pbr = null, legacyPbr = null, legacyClassic = null;
            foreach (bool _ in Fill(mesh.Vertices, b => vertices = b)) yield return true;
            foreach (bool _ in Fill(mesh.Pbr, b => pbr = b)) yield return true;
            foreach (bool _ in Fill(mesh.LegacyPbr, b => legacyPbr = b)) yield return true;
            foreach (bool _ in Fill(mesh.LegacyClassic, b => legacyClassic = b)) yield return true;
            var remodel = owner._remodel!;
            string name = stem;
            done(NativeShipGeometry.Uploaded(vertices!, indices, new(mesh.Parts, pbr, legacyPbr, legacyClassic, () =>
            {
                var file = MdlFile.Parse(AssetSources.ReadAllBytes(remodel, name + ".mdl"));
                NativeShipGeometry.Merge(level < 0 ? file.Meshes : file.LodLevels[level].Meshes, out var v, out var order);
                return (v, order);
            }), mesh.MeshRadius, mesh.MaxVertexRadius));
        }

        private IEnumerable<bool> Fill<T>(T[]? data, Action<VertexBuffer> done) where T : struct, IVertexType
        {
            if (data is null) yield break;
            var buffer = Made(new VertexBuffer(owner._gd, typeof(T), data.Length, BufferUsage.WriteOnly));
            int stride = Marshal.SizeOf<T>(), part = HdSlicePlan.SliceBytes / stride;
            for (int i = 0; i < data.Length; i += part)
            {
                buffer.SetData(i * stride, data, i, Math.Min(part, data.Length - i), stride);
                yield return true;
            }
            done(buffer);
        }

        /// <summary>Drop what did not make it into the caches.</summary>
        public void Dispose()
        {
            if (owner._lookJobs.TryGetValue(stem, out var listed) && ReferenceEquals(listed, this)) owner._lookJobs.Remove(stem);
            foreach (var resource in _made) resource.Dispose();
            _made.Clear();
            _upload = null; _prepared = null;
        }
    }
}
