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
    private readonly Dictionary<LookKey, HdUploadPriority> _lookQueue = new();
    private readonly Dictionary<LookKey, LookJob> _lookJobs = new();
    private readonly HashSet<string> _classicPrepared = new(StringComparer.OrdinalIgnoreCase);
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

    /// <summary>MA-022 — false when it is already certain that this ship has no remodel. Looks into the pack: ask once per ship.</summary>
    public bool MayHaveRemodel(string modelStem)
        => _remodel is not null && !_noRemodel.Contains(modelStem) && (HasUsableRemodel(modelStem) || _remodel.Provides(modelStem + ".mdl"));

    /// <summary>MA-022 — whether both looks of a ship can be drawn now without loading anything. What is missing is
    /// requested and arrives in the background. The classic look needs this too: a player who flies the remodels may
    /// never have drawn it. Leaves <see cref="Look"/> and the shown looks alone.</summary>
    public bool BothLooksReady(string modelStem)
    {
        if (_remodel is null || _noRemodel.Contains(modelStem) || MeshFor(modelStem) is null) return false;
        if (!_hd.Streaming) return LookFor(modelStem, ShipLook.Remodelled) == ShipLook.Remodelled;
        bool classic = _classicPrepared.Contains(modelStem);
        if (!classic) Request(new(ShipLook.Classic, modelStem), HdUploadPriority.Visible);
        RequestLook(modelStem, HdUploadPriority.Visible);
        if (!classic || !HasUsableRemodel(modelStem)) return false;
        return MapsSettled(modelStem, ShipLook.Classic) & MapsSettled(modelStem, ShipLook.Remodelled);   // ask for both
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
            var (key, priority) = _lookQueue.MaxBy(q => q.Value);
            _lookQueue.Remove(key);
            var overrides = Overrides(key.Stem);
            var job = new LookJob(this, key, Task.Run(() => Prepare(key, overrides))) { Priority = priority };
            _lookJobs[key] = job;
            _hd.AddUpload(job);
        }
    }

    private string[] Overrides(string modelStem)
        => HullTextures?.Invoke(modelStem).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray() ?? [];

    private void RequestLook(string stem, HdUploadPriority priority)
    {
        if (!LookDecided(stem)) Request(new(ShipLook.Remodelled, stem), priority);
    }

    private void Request(LookKey key, HdUploadPriority priority)
    {
        if (_lookJobs.TryGetValue(key, out var job)) { if (priority > job.Priority) job.Priority = priority; }
        else if (!_lookQueue.TryGetValue(key, out var queued) || priority > queued) _lookQueue[key] = priority;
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
        var key = new LookKey(ShipLook.Remodelled, stem);
        _lookQueue.Remove(key);
        if (_lookJobs.TryGetValue(key, out var running)) { _hd.RemoveUpload(running); running.Dispose(); }
        var overrides = Overrides(stem);
        var read = new Task<PreparedShip>(() => Prepare(key, overrides));
        read.RunSynchronously();   // the task keeps a failure for the job to report
        using var job = new LookJob(this, key, read);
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
    private sealed record PreparedTexture(LookKey Key, MdlTexture? Pixels)
    {
        public Rgba32[][] Smaller { get; } = Pixels is null ? [] : SmallerLevels(Pixels);
    }

    /// <summary>Every smaller size of a texture. Without them a distant ship takes single texels at random and its paint breaks up into
    /// bright dots; native makes them too (<c>SetEnableMipMapGeneration(true)</c>, trekigc.cpp:4936).</summary>
    private static Rgba32[][] SmallerLevels(MdlTexture texture)
    {
        int width = texture.Width, height = texture.Height;
        var levels = new Rgba32[MipmapChain.LevelCount(width, height) - 1][];
        var from = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, Rgba32>(texture.Rgba.AsSpan(0, texture.ByteCount));
        for (int i = 0; i < levels.Length; i++)
        {
            from = levels[i] = MipmapChain.Downsample(from, width, height);
            MipmapChain.NextLevelSize(width, height, out width, out height);
        }
        return levels;
    }

    private sealed record PreparedShip(MdlFile File, PreparedMesh Mesh, PreparedMesh?[] Levels, PreparedTexture[] Textures, string[] Stems, double Milliseconds,
        IReadOnlyList<EngineSocket>? Sockets = null);

    private PreparedShip Prepare(LookKey key, string[] overrides)
        => key.Look == ShipLook.Classic ? PrepareClassic(key.Stem, overrides) : Prepare(key.Stem, overrides);

    /// <summary>MA-022 — what the first classic draw of a ship would load or build: its textures and HD vertex buffers.
    /// The mesh itself is there already. A texture that cannot be read is left to that draw, which reports it.</summary>
    private PreparedShip PrepareClassic(string stem, string[] overrides)
    {
        long started = Stopwatch.GetTimestamp();
        bool Exists(string texture) => _assets.Exists(texture + ".mdl");
        var file = MdlFile.Parse(AssetSources.ReadAllBytes(_assets, stem + ".mdl"));
        var names = HdPrewarm.TextureStems(file, new(stem, null), Exists)
            .Concat(overrides.Where(Exists)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var textures = new List<PreparedTexture>();
        foreach (string texture in names)
            try { textures.Add(new(new(ShipLook.Classic, texture), DecodeOffThread(_assets, texture))); }
            catch (Exception) { }
        var listed = names.Where(t => _hd.SharedPack.Pack.Lists(stem, t)).ToLookup(_hd.SharedPack.HasReversedRows);
        var mesh = PrepareMesh(file.Meshes, null, listed[false].Any(), listed[true].Any());
        return new(file, mesh, [], [.. textures], names, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }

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
        var mesh = PrepareMesh(file.Meshes, NativeShipResolver.LevelsForRadius(stem, file), plain, reversed);
        var levels = file.LodLevels.Select(level =>
        {
            try { return PrepareMesh(level.Meshes, null, plain, reversed); }
            catch (Exception) { return null; }
        }).ToArray();
        // EG1 — while the mesh is still in memory. The frames and the wider openings are the classic model's, as for every glow.
        IReadOnlyList<EngineSocket>? sockets = null;
        if (_assets.Exists(stem + ".mdl"))
        {
            var classic = MdlFile.Parse(AssetSources.ReadAllBytes(_assets, stem + ".mdl"));
            sockets = EngineSockets.Measure(file.Meshes, classic.Frames, EngineSockets.Measure(classic));
        }
        return new(file.WithoutGeometry(), mesh, levels, [.. textures], names, Stopwatch.GetElapsedTime(started).TotalMilliseconds, sockets);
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

    /// <summary>One remodel, or what the classic look still lacks (MA-022), on its way to the GPU. Nothing is visible to the caches until it is complete.</summary>
    private sealed class LookJob(NativeShipRenderer owner, LookKey own, Task<PreparedShip> prepared) : IHdUploadJob, IDisposable
    {
        public HdUploadPriority Priority { get; set; } = HdUploadPriority.Visible;
        public bool Drawable => false;
        private readonly string stem = own.Stem;
        private bool Classic => own.Look == ShipLook.Classic;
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
                if (Classic) owner._classicPrepared.Add(stem);
                Console.WriteLine($"[look] '{stem}' {(Classic ? "classic look" : "remodel")} ready: prepared in {_read:F0} ms, uploaded in {_milliseconds:F1} ms, {_slices} slices, worst {_worst:F1} ms");
            }
            catch (Exception) when (Classic)
            {
                owner._classicPrepared.Add(stem);   // the draw loads what it can and reports the rest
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
                var smaller = ship.Textures[i].Smaller;
                ship.Textures[i] = null!;   // released as soon as it is uploaded
                if (owner._textures.ContainsKey(key)) continue;
                if (pixels is null) smaller = SmallerLevels(pixels = NativeStationTexture.Decode(gd, Classic ? owner._assets : owner._remodel!, key.Stem));
                var texture = textures[key] = Made(new Texture2D(gd, pixels.Width, pixels.Height, true, SurfaceFormat.Color));
                int stride = pixels.Width * 4, rows = Math.Max(1, HdSlicePlan.SliceBytes / stride);
                for (int y = 0; y < pixels.Height; y += rows)
                {
                    int count = Math.Min(rows, pixels.Height - y);
                    texture.SetData(0, new Rectangle(0, y, pixels.Width, count), pixels.Rgba, y * stride, count * stride);
                    yield return true;
                }
                int width = pixels.Width, height = pixels.Height;
                for (int level = 0; level < smaller.Length; level++)
                {
                    MipmapChain.NextLevelSize(width, height, out width, out height);
                    rows = Math.Max(1, HdSlicePlan.SliceBytes / (width * 4));
                    for (int y = 0; y < height; y += rows)
                    {
                        int count = Math.Min(rows, height - y);
                        texture.SetData(level + 1, new Rectangle(0, y, width, count), smaller[level], y * width, count * width);
                        if (width > 256) yield return true;   // the small ones go together
                    }
                }
            }
            if (Classic)
            {
                VertexBuffer? pbr = null, legacyPbr = null, legacyClassic = null;
                foreach (bool _ in Fill(ship.Mesh.Pbr, b => pbr = b)) yield return true;
                foreach (bool _ in Fill(ship.Mesh.LegacyPbr, b => legacyPbr = b)) yield return true;
                foreach (bool _ in Fill(ship.Mesh.LegacyClassic, b => legacyClassic = b)) yield return true;
                // Whatever a draw has made in the meantime stays; the spare one goes with this job.
                Keep(textures);
                foreach (var used in owner._models[own].Materials.Adopt(pbr, legacyPbr, legacyClassic)) _made.Remove(used);
                yield break;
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
            Keep(textures);
            owner._parsed[own] = ship.File;
            if (ship.Sockets is { } sockets) owner._sockets[own] = sockets;
            owner._lookStems[own] = ship.Stems;
            owner._lodLevels[own] = levels;
            owner._models[own] = mesh!;
            _made.RemoveAll(r => r is not Texture2D);
        }

        /// <summary>Another ship may have brought a shared texture in the meantime; the spare one goes with this job.</summary>
        private void Keep(Dictionary<LookKey, Texture2D> textures)
        {
            foreach (var (key, texture) in textures)
                if (owner._textures.TryAdd(key, texture)) _made.Remove(texture);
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
            foreach (bool _ in Fill(mesh.Pbr, b => pbr = b)) yield return true;
            // A PbrVertex begins with the plain vertex, so the plain draws can read the same buffers: 400 MiB less for two factions.
            if (pbr is not null) vertices = pbr;
            else foreach (bool _ in Fill(mesh.Vertices, b => vertices = b)) yield return true;
            foreach (bool _ in Fill(mesh.LegacyPbr, b => legacyPbr = b)) yield return true;
            if (legacyPbr is not null) legacyClassic = legacyPbr;
            else foreach (bool _ in Fill(mesh.LegacyClassic, b => legacyClassic = b)) yield return true;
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
            if (owner._lookJobs.TryGetValue(own, out var listed) && ReferenceEquals(listed, this)) owner._lookJobs.Remove(own);
            foreach (var resource in _made) resource.Dispose();
            _made.Clear();
            _upload = null; _prepared = null;
        }
    }
}
