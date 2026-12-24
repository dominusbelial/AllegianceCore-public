using System.Runtime.InteropServices;
using Allegiance.ClientCore.MonoGame.LookPacks;
using Allegiance.Core;
using Allegiance.Core.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// MA-047 — the models and textures of the active look packs on the graphics card. <see cref="NativeMaterialParts.Draw"/>,
/// through which every native object is drawn, asks here first. Nothing else does: scale, mounts, nozzles, shield and hit shape
/// are read from the original art, which never sees a pack.
///
/// <para>Files are read on one worker and uploaded in slices in the HD maps' queue, under its budget per frame. Until a pack's
/// art is complete, what was on screen stays. Turning a pack off shows the art below it at once when that is the original.</para>
/// </summary>
public sealed class LookPackArt : IDisposable
{
    public const long DefaultGraphicsBytes = 512L << 20;
    public long MaxGraphicsBytes { get; init; } = DefaultGraphicsBytes;
    private const int SliceBytes = 256 * 1024;
    /// <summary>Art that was not drawn for this long makes room when the memory is full, and what did not fit is tried again.</summary>
    private const long IdleMilliseconds = 10_000;

    /// <param name="Model">Null: a texture for the parts of an original model.</param>
    /// <param name="Texture">Of a model: the object's own texture, when the model has parts that wear it.</param>
    private readonly record struct Key(string? Model, string? Texture);

    private sealed class KeyComparer : IEqualityComparer<Key>
    {
        public bool Equals(Key a, Key b) => string.Equals(a.Model, b.Model, StringComparison.OrdinalIgnoreCase)
            && string.Equals(a.Texture, b.Texture, StringComparison.OrdinalIgnoreCase);
        public int GetHashCode(Key k) => HashCode.Combine(
            k.Model is null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(k.Model),
            k.Texture is null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(k.Texture));
    }

    private sealed class Slot
    {
        public Loaded? Shown;
        public Job? Loading;
        /// <summary>What the active packs want here.</summary>
        public string Identity = "";
        public long LastUse, RetryAt;
    }

    private readonly GraphicsDevice _gd;
    private readonly HdMaterialRenderer _hd;
    private readonly Action<string> _log;
    private readonly Dictionary<Key, Slot> _slots = new(new KeyComparer());
    /// <summary>The slot that last drew a model, for the depth pass, which does not know textures.</summary>
    private readonly Dictionary<string, Slot> _drawn = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SharedTexture> _textures = new(StringComparer.Ordinal);
    private Task _worker = Task.CompletedTask;
    private LookPackSet? _set;

    public LookPackArt(GraphicsDevice gd, HdMaterialRenderer hd, Action<string>? log = null)
    {
        _gd = gd; _hd = hd; _log = log ?? Console.WriteLine;
    }

    /// <summary>The player wants no simpler models in the distance (visuals ships.fullDetail).</summary>
    public bool FullDetail { get; set; }
    public long GraphicsBytes { get; private set; }
    public int Loading => _slots.Values.Count(s => s.Loading is not null);
    /// <summary>Models and textures of packs that are on screen or ready to be.</summary>
    public int Ready => _slots.Values.Count(s => s.Shown is not null);

    /// <summary>Draw with these packs from now on; null is none.</summary>
    public void Use(LookPackSet? set)
    {
        _set = set;
        foreach (var (key, slot) in _slots.ToArray())
        {
            string? wanted = IdentityOf(key);
            if (wanted == slot.Identity) continue;
            Cancel(slot);
            if (wanted is null)
            {
                Release(slot);
                _slots.Remove(key);
            }
            else
            {
                slot.Identity = wanted;
                slot.RetryAt = 0;
                if (slot.Shown?.Identity != wanted) Start(key, slot);
            }
        }
        foreach (string model in _drawn.Where(d => !_slots.ContainsValue(d.Value)).Select(d => d.Key).ToArray()) _drawn.Remove(model);
    }

    private string? IdentityOf(Key key)
    {
        if (_set is not { } set) return null;
        if (key.Model is null) return set.HasTexture(key.Texture!) ? set.Identity(key.Texture!) : null;
        if (!set.HasModel(key.Model) || key.Texture is not null && !set.TexturesOfModel(key.Model).Contains("")) return null;
        return string.Join('|', TexturesOf(key).Select(t => set.Identity(t) ?? "").Prepend(set.Identity(key.Model)));
    }

    private IEnumerable<string> TexturesOf(Key key)
        => key.Model is null ? [key.Texture!] : _set!.TexturesOfModel(key.Model).Select(t => t.Length == 0 ? key.Texture : t)
            .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase);

    // ── drawing ─────────────────────────────────────────────────────────

    /// <summary>Draw the packs' model in place of the original. False: they have none, or it is not loaded yet.</summary>
    internal bool DrawModel(string? model, string? inheritedStem, Texture2D? inherited, BasicEffect native, in Matrix world, in Matrix view, in Matrix projection)
    {
        if (_set is not { } set || model is null || !set.HasModel(model)) return false;
        bool wears = false;
        foreach (string texture in set.TexturesOfModel(model)) wears |= texture.Length == 0;
        if (Find(new(model, wears ? inheritedStem : null)) is not { } slot || slot.Shown is not { Levels.Length: > 0 } art) return false;
        _drawn[model] = slot;
        var mesh = art.Levels[Level(art, world, view, projection)];
        _gd.SetVertexBuffer(mesh.Vertices);
        _gd.Indices = mesh.Indices;
        foreach (var part in mesh.Parts)
        {
            string? stem = part.TextureStem ?? inheritedStem;
            native.Texture = stem is not null && art.Textures.TryGetValue(stem, out var own) ? own.Texture : inherited;
            native.TextureEnabled = native.Texture is not null;
            native.CurrentTechnique.Passes[0].Apply();
            _gd.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, part.StartIndex, part.TriangleCount);
        }
        return true;
    }

    /// <summary>Whether the packs' model is what a draw of this model shows now.</summary>
    internal bool ShowsModel(string? model) => model is not null && _drawn.TryGetValue(model, out var slot) && slot.Shown is not null;

    /// <summary>The same model for the depth pass; the effect is already applied. <paramref name="world"/> holds the scale.</summary>
    internal bool DrawDepth(string? model, in Matrix world, in Matrix view, in Matrix projection)
    {
        if (model is null || !_drawn.TryGetValue(model, out var slot) || slot.Shown is not { } art) return false;
        var mesh = art.Levels[Level(art, world, view, projection)];
        _gd.SetVertexBuffer(mesh.Vertices);
        _gd.Indices = mesh.Indices;
        _gd.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, mesh.Indices!.IndexCount / 3);
        return true;
    }

    /// <summary>The packs' texture for a part of an original model, or null.</summary>
    public Texture2D? Texture(string? stem)
        => stem is not null && _set?.HasTexture(stem) == true && Find(new(null, stem))?.Shown is { } art ? art.Textures[stem].Texture : null;

    private Slot? Find(Key key)
    {
        long now = Environment.TickCount64;
        if (!_slots.TryGetValue(key, out var slot))
        {
            if (IdentityOf(key) is not { } identity) return null;
            _slots[key] = slot = new Slot { Identity = identity };
            Start(key, slot);
        }
        else if (slot.RetryAt > 0 && now >= slot.RetryAt)
        {
            slot.RetryAt = 0;
            Start(key, slot);
        }
        slot.LastUse = now;
        return slot;
    }

    /// <summary>The level of detail by native's rule (<see cref="ShipLod.NativeLodLevelFor"/>), from the size on screen.</summary>
    private int Level(Loaded art, in Matrix world, in Matrix view, in Matrix projection)
    {
        if (FullDetail || art.PixelRadii.Length == 0) return 0;
        float scale = Math.Max(world.Right.Length(), Math.Max(world.Up.Length(), world.Backward.Length()));
        float radius = art.Radius * scale * Math.Abs(projection.M22) * _gd.Viewport.Height / 2;
        if (projection.M44 != 1) radius /= Math.Max(.001f, Math.Abs(Vector3.Transform(world.Translation, view).Z));
        return ShipLod.NativeLodLevelFor(radius, art.PixelRadii);
    }

    // ── loading ─────────────────────────────────────────────────────────

    private void Start(Key key, Slot slot)
    {
        var job = slot.Loading = new Job(this, key, slot, TexturesOf(key).ToArray());
        // Recorded runs and captures (no streaming) need the same picture every time.
        if (_hd.Streaming) _hd.AddUpload(job);
        else job.Finish();
    }

    private void Cancel(Slot slot)
    {
        if (slot.Loading is not { } job) return;
        slot.Loading = null;
        _hd.RemoveUpload(job);
        job.Dispose();
    }

    private void Release(Slot slot)
    {
        slot.Shown?.Dispose();
        slot.Shown = null;
    }

    private bool MakeRoom(long bytes)
    {
        long now = Environment.TickCount64;
        foreach (var slot in _slots.Values.Where(s => s.Shown is not null && now - s.LastUse > IdleMilliseconds).OrderBy(s => s.LastUse))
        {
            if (GraphicsBytes + bytes <= MaxGraphicsBytes) break;
            Release(slot);
            slot.RetryAt = 1;   // loaded again when it is drawn
        }
        return GraphicsBytes + bytes <= MaxGraphicsBytes;
    }

    public void Dispose()
    {
        foreach (var slot in _slots.Values) { Cancel(slot); Release(slot); }
        _slots.Clear();
        _drawn.Clear();
        _set = null;
    }

    /// <summary>A texture that several models may share.</summary>
    private sealed class SharedTexture(LookPackArt owner, string identity, Texture2D texture, long bytes)
    {
        public Texture2D Texture => texture;
        private int _users;
        public SharedTexture Use() { _users++; return this; }
        public void Drop()
        {
            if (--_users > 0) return;
            if (owner._textures.TryGetValue(identity, out var known) && known == this) owner._textures.Remove(identity);
            texture.Dispose();
            owner.GraphicsBytes -= bytes;
        }
    }

    private sealed class Mesh
    {
        public required NativeStationPart[] Parts;
        public VertexBuffer? Vertices;
        public IndexBuffer? Indices;
    }

    /// <summary>Everything a slot draws with. Its textures stay as long as it does.</summary>
    private sealed class Loaded(LookPackArt owner, string identity) : IDisposable
    {
        public string Identity => identity;
        public readonly Dictionary<string, SharedTexture> Textures = new(StringComparer.OrdinalIgnoreCase);
        public Mesh[] Levels = [];
        public float[] PixelRadii = [];
        public float Radius;
        public long MeshBytes;
        public void Dispose()
        {
            foreach (var texture in Textures.Values) texture.Drop();
            foreach (var mesh in Levels) { mesh.Vertices?.Dispose(); mesh.Indices?.Dispose(); }
            owner.GraphicsBytes -= MeshBytes;
            Textures.Clear();
            MeshBytes = 0;
        }
    }

    private sealed record PreparedMesh(NativeStationPart[] Parts, VertexPositionNormalTexture[] Vertices, uint[] Indices);
    /// <param name="Levels">All mip levels; null when only the graphics device can decode the picture.</param>
    private sealed record PreparedTexture(string Stem, string Identity, int Width, int Height, List<Rgba32[]>? Levels);
    private sealed record Prepared(PreparedMesh[] Meshes, float[] PixelRadii, float Radius, PreparedTexture[] Textures);

    private sealed class Job(LookPackArt owner, Key key, Slot slot, string[] textures) : IHdUploadJob, IDisposable
    {
        private readonly LookPackSet _set = owner._set!;
        private Loaded? _art = new(owner, slot.Identity);
        private Task<Prepared>? _preparing;
        private IEnumerator<bool>? _upload;
        private Texture2D? _unfinished;
        private volatile bool _cancelled;
        public HdUploadPriority Priority => HdUploadPriority.Visible;
        public bool Drawable => slot.Shown is not null;

        public HdUploadStep Step()
        {
            if (_cancelled) return HdUploadStep.Finished;
            try
            {
                if (_preparing is null) Read();
                if (!_preparing!.IsCompleted) return HdUploadStep.Waiting;
                _upload ??= Upload(_preparing.GetAwaiter().GetResult());
                if (_upload.MoveNext()) return HdUploadStep.Progress;
                owner.Release(slot);
                slot.Shown = _art;
                _art = null;
            }
            catch (NoRoom)
            {
                owner._log($"[packs] no graphics memory left for '{key.Model ?? key.Texture}' ({owner.MaxGraphicsBytes >> 20} MB for all packs)");
                slot.RetryAt = Environment.TickCount64 + IdleMilliseconds;
                owner.Release(slot);
            }
            catch (Exception e)
            {
                // Checked before, so this means that the files changed since. The original art is drawn.
                owner._log($"[packs] '{key.Model ?? key.Texture}' cannot be loaded ({e.Message}); drawing the original");
                owner.Release(slot);
            }
            slot.Loading = null;
            Dispose();
            return HdUploadStep.Finished;
        }

        public void Finish()
        {
            Read();
            ((IAsyncResult)_preparing!).AsyncWaitHandle.WaitOne();
            while (Step() == HdUploadStep.Progress) { }
        }

        private void Read()
        {
            var missing = new List<(string Stem, string Identity)>();
            foreach (string stem in textures)
            {
                string identity = _set.Identity(stem) ?? "game/" + stem.ToLowerInvariant();
                if (owner._textures.TryGetValue(identity, out var known)) _art!.Textures[stem] = known.Use();
                else missing.Add((stem, identity));
            }
            var set = _set;
            string? model = key.Model;
            // One at a time: many at once would hold every decoded texture in memory together.
            _preparing = owner._worker.ContinueWith(_ => _cancelled ? throw new OperationCanceledException() : Prepare(set, model, missing), TaskScheduler.Default);
            owner._worker = _preparing.ContinueWith(static t => { _ = t.Exception; }, TaskScheduler.Default);
        }

        private void Reserve(long bytes)
        {
            if (!owner.MakeRoom(bytes)) throw new NoRoom();
            owner.GraphicsBytes += bytes;
        }

        private IEnumerator<bool> Upload(Prepared data)
        {
            var gd = owner._gd;
            var art = _art!;
            foreach (var picture in data.Textures)
            {
                // Another job may have brought it in the meantime.
                if (owner._textures.TryGetValue(picture.Identity, out var known)) { art.Textures[picture.Stem] = known.Use(); continue; }
                var (width, height, levels) = (picture.Width, picture.Height, picture.Levels);
                if (levels is null)
                {
                    var decoded = NativeStationTexture.Decode(gd, _set.Art, picture.Stem);
                    (width, height, levels) = (decoded.Width, decoded.Height, MipLevels(decoded));
                }
                long bytes = levels.Sum(l => (long)l.Length * 4);
                Reserve(bytes);
                try { _unfinished = new Texture2D(gd, width, height, true, SurfaceFormat.Color); }
                catch { owner.GraphicsBytes -= bytes; throw; }
                var shared = art.Textures[picture.Stem] = new SharedTexture(owner, picture.Identity, _unfinished, bytes).Use();
                for (int level = 0; level < levels.Count; level++)
                {
                    int rows = Math.Max(1, SliceBytes / (width * 4));
                    for (int row = 0; row < height; row += rows)
                    {
                        var area = new Rectangle(0, row, width, Math.Min(rows, height - row));
                        _unfinished.SetData(level, area, levels[level], area.Y * width, width * area.Height);
                        yield return true;
                    }
                    levels[level] = [];
                    MipmapChain.NextLevelSize(width, height, out width, out height);
                }
                owner._textures.TryAdd(picture.Identity, shared);
            }
            int stride = VertexPositionNormalTexture.VertexDeclaration.VertexStride;
            long meshBytes = data.Meshes.Sum(m => (long)m.Vertices.Length * stride + (long)m.Indices.Length * sizeof(uint));
            Reserve(meshBytes);
            art.MeshBytes = meshBytes;
            art.Radius = data.Radius;
            art.PixelRadii = data.PixelRadii;
            art.Levels = data.Meshes.Select(m => new Mesh { Parts = m.Parts }).ToArray();
            for (int i = 0; i < data.Meshes.Length; i++)
            {
                var (mesh, from) = (art.Levels[i], data.Meshes[i]);
                mesh.Vertices = new VertexBuffer(gd, typeof(VertexPositionNormalTexture), from.Vertices.Length, BufferUsage.WriteOnly);
                for (int at = 0, part = SliceBytes / stride; at < from.Vertices.Length; at += part)
                {
                    mesh.Vertices.SetData(at * stride, from.Vertices, at, Math.Min(part, from.Vertices.Length - at), stride);
                    yield return true;
                }
                // Filling an index buffer binds it in GL behind MonoGame's back, see RemodelledRocks.
                gd.Indices = mesh.Indices = new IndexBuffer(gd, IndexElementSize.ThirtyTwoBits, from.Indices.Length, BufferUsage.WriteOnly);
                for (int at = 0, part = SliceBytes / sizeof(uint); at < from.Indices.Length; at += part)
                {
                    mesh.Indices.SetData(at * sizeof(uint), from.Indices, at, Math.Min(part, from.Indices.Length - at));
                    gd.Indices = mesh.Indices;
                    yield return true;
                }
            }
        }

        public void Dispose()
        {
            _cancelled = true;
            _art?.Dispose();
            _art = null;
            _upload = null;
        }
    }

    private sealed class NoRoom : Exception;

    // ── on the worker: files and numbers only ───────────────────────────

    private static Prepared Prepare(LookPackSet set, string? model, List<(string Stem, string Identity)> textures)
    {
        var pictures = textures.Select(t => set.ReadTexture(t.Stem) is { } texture
            ? new PreparedTexture(t.Stem, t.Identity, texture.Width, texture.Height, MipLevels(texture))
            : new PreparedTexture(t.Stem, t.Identity, 0, 0, null)).ToArray();
        if (model is null) return new([], [], 0, pictures);
        var file = MdlFile.Parse(Assets.AssetSources.ReadAllBytes(set.Art, model + ".mdl"));
        var lods = file.LodLevels.Where(l => l.Meshes.Sum(m => m.TriangleCount) > 0).OrderByDescending(l => l.PixelRadius).ToArray();
        return new(lods.Select(l => l.Meshes).Prepend(file.Meshes).Select(PrepareMesh).ToArray(), lods.Select(l => l.PixelRadius).ToArray(),
            NativeShipResolver.MaxVertexRadius(file.Meshes, file.LodLevels), pictures);
    }

    private static PreparedMesh PrepareMesh(IReadOnlyList<MdlMesh> meshes)
    {
        // Every kind of native object draws its triangles in the file's own order, so one merge serves them all.
        NativeShipRenderer.NativeShipGeometry.Merge(meshes, out var vertices, out var indices);
        int at = 0;
        var parts = meshes.Select(m => new NativeStationPart(m.TextureStem, (at += m.Indices.Length) - m.Indices.Length, m.TriangleCount))
            .Where(p => p.TriangleCount > 0).ToArray();
        return new(parts, vertices, indices);
    }

    private static List<Rgba32[]> MipLevels(MdlTexture texture)
    {
        var levels = new List<Rgba32[]> { MemoryMarshal.Cast<byte, Rgba32>(texture.Rgba.AsSpan(0, texture.ByteCount)).ToArray() };
        int width = texture.Width, height = texture.Height;
        for (int count = MipmapChain.LevelCount(width, height); levels.Count < count; MipmapChain.NextLevelSize(width, height, out width, out height))
            levels.Add(MipmapChain.Downsample(levels[^1], width, height));
        return levels;
    }
}
