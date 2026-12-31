using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.Core;
using Allegiance.Core.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// AS2 — the remodelled asteroids of a remodel pack (<see cref="LookAssetSource"/>), drawn by
/// <see cref="NativeAsteroidRenderer"/> in place of the native mesh. Looks only: the caller keeps the native
/// position, spin and scale, and nothing outside the drawing reads these meshes.
///
/// <para><b>Pack.</b> <c>bgrnd03.mdl</c> is the close mesh, <c>bgrnd03_lod.mdl</c> the distance mesh, and the
/// texture the close mesh names (<c>bgrnd03bmp.mdl</c>) belongs to both. <c>hd/</c> holds the HD maps of that
/// texture. A rock is used whole or not at all: anything missing or damaged means the native rock and one log
/// line.</para>
///
/// <para><b>Loading.</b> Files are read and prepared on one worker, one rock at a time. The graphics work is cut
/// into slices that run in the HD maps' upload queue, under its budget per frame
/// (<see cref="HdMaterialRenderer.PumpUploads"/>). Until a rock is complete the native one is drawn. Like native
/// rocks, a loaded rock stays for the match; switching the flag off frees them all. HD maps follow their own
/// memory budget.</para>
/// </summary>
public sealed class RemodelledRocks : IDisposable
{
    private const int SliceBytes = 256 * 1024;
    private const int MaxTextureSize = 2048;
    private readonly GraphicsDevice _gd;
    private readonly LookAssetSource _pack;
    private readonly HdMaterialRenderer _hd;
    private readonly HdPackSource _maps;
    private readonly Action<string> _log;
    private readonly Dictionary<string, Rock> _rocks = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _unusable = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Every rock the warm-up or a draw has asked for, with its native radius: what to load when the
    /// flag is switched on in the middle of a match.</summary>
    private readonly Dictionary<string, float> _wanted = new(StringComparer.OrdinalIgnoreCase);
    private Task _worker = Task.CompletedTask;
    private bool _enabled;

    public RemodelledRocks(GraphicsDevice gd, LookAssetSource pack, HdMaterialRenderer hd, HdPack? hdPack = null, Action<string>? log = null)
    {
        _gd = gd; _pack = pack; _hd = hd;
        _maps = new(hdPack ?? new HdPack("", _ => { }), NativeMaterialParts.NativeReader(pack));
        _log = log ?? Console.WriteLine;
        HasRocks = PackHasRocks(pack);
    }

    /// <summary>Whether the pack has any remodelled rock, so the option is worth showing.</summary>
    public bool HasRocks { get; }

    public static bool PackHasRocks(LookAssetSource pack) => pack.Enumerate(".").Select(Path.GetFileNameWithoutExtension)
        .Any(stem => stem!.StartsWith("bgrnd", StringComparison.OrdinalIgnoreCase)
            && pack.Provides(stem + ".mdl") && (ContentFiles.ComesInPacks || pack.Provides(stem + "_lod.mdl")));

    /// <summary>The flag. Off frees every loaded rock.</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            if (value) foreach (var (stem, radius) in _wanted) Request(stem, radius);
            else Release();
        }
    }

    /// <summary>Rocks ready to draw, and the graphics memory of their meshes and base textures (the HD maps are
    /// counted by <see cref="HdMaterialRenderer.ResidentBytes"/>).</summary>
    public (int Rocks, long Bytes) Loaded => (_rocks.Values.Count(r => r.Ready), _rocks.Values.Where(r => r.Ready).Sum(r => r.Bytes));
    public int Loading => _rocks.Values.Count(r => !r.Ready);

    /// <summary>Start loading a rock unless it is loaded, on its way or unusable.</summary>
    /// <param name="nativeRadius">The largest vertex distance of the native mesh.</param>
    public void Request(string stem, float nativeRadius, HdUploadPriority priority = HdUploadPriority.Sector)
    {
        _wanted[stem] = nativeRadius;
        if (!_enabled || _unusable.Contains(stem)) return;
        if (!_rocks.TryGetValue(stem, out var rock))
        {
            _rocks[stem] = rock = new Rock(this, stem, nativeRadius);
            // Recorded runs and captures (no streaming) need the same picture every time.
            if (!_hd.Streaming) { rock.Finish(); return; }
            _hd.AddUpload(rock);
        }
        if (priority > rock.Priority) rock.Priority = priority;
    }

    /// <summary>The mesh to draw now: <paramref name="wanted"/>, or the native one until it is loaded.</summary>
    public RockDetail DetailFor(string stem, float nativeRadius, RockDetail wanted)
    {
        if (!_enabled || wanted == RockDetail.Classic) return RockDetail.Classic;
        if (!_rocks.ContainsKey(stem)) Request(stem, nativeRadius, HdUploadPriority.Visible);
        if (!_rocks.TryGetValue(stem, out var rock)) return RockDetail.Classic;   // unusable
        if (rock.Ready) return wanted;
        rock.Priority = HdUploadPriority.Visible;
        return RockDetail.Classic;
    }

    /// <summary>Draw a rock that <see cref="DetailFor"/> has just allowed. The caller has set the render states
    /// and the transform and lighting of <paramref name="native"/>, exactly as for a native rock.</summary>
    public bool Draw(string stem, RockDetail detail, BasicEffect native, in Matrix world, in Matrix view, in Matrix projection, SectorLighting? lighting)
    {
        if (!_rocks.TryGetValue(stem, out var rock) || !rock.Ready) return false;
        var mesh = rock.Mesh(detail);
        // The HD path picks its mip from the size in a perspective view. The target pane is orthographic
        // (M44 = 1), where size does not fall with distance, so the distance is multiplied back in.
        float depth = Math.Abs(Vector3.Transform(world.Translation, view).Z);
        float radius = projection.M44 == 1 ? mesh.Radius * depth : mesh.Radius;
        if (_hd.Mode == HdDrawMode.Pbr && _hd.TryDraw(stem, rock.TextureStem, mesh.VertexSource, mesh.Indices!, mesh.Triangles,
            world, view, projection, 1, lighting, 0, radius, default, _maps)) return true;
        Texture2D? texture = null;
        if (_hd.Mode == HdDrawMode.Classic)
            texture = _hd.ClassicColor(rock.TextureStem, radius * world.Right.Length() * Math.Abs(projection.M22)
                * _gd.Viewport.Height / Math.Max(.001f, depth), _maps);
        native.Texture = texture ?? rock.Texture;
        native.TextureEnabled = true;
        native.CurrentTechnique.Passes[0].Apply();
        DrawMesh(mesh);
        return true;
    }

    /// <summary>The same mesh for the depth pass; the effect is already applied.</summary>
    public bool DrawDepth(string stem, RockDetail detail)
    {
        if (!_rocks.TryGetValue(stem, out var rock) || !rock.Ready) return false;
        DrawMesh(rock.Mesh(detail));
        return true;
    }

    /// <summary>FX3 — the surface of a loaded rock's light mesh. The full mesh differs from it by far less than the glow that
    /// is put on it.</summary>
    public RayMesh? SurfaceOf(string stem) => _rocks.TryGetValue(stem, out var rock) && rock.Ready ? rock.Surface : null;

    /// <summary>IB1 — where the texture of a loaded rock comes from.</summary>
    public (IAssetSource Source, string Texture)? SkinOf(string stem) => _rocks.TryGetValue(stem, out var rock) && rock.Ready && !ContentFiles.ComesInPacks ? (_pack, rock.TextureStem) : null;

    private void DrawMesh(Mesh mesh)
    {
        _gd.SetVertexBuffer(mesh.Vertices);
        _gd.Indices = mesh.Indices;
        _gd.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, mesh.Triangles);
    }

    private void Release()
    {
        foreach (var rock in _rocks.Values)
        {
            _hd.RemoveUpload(rock);
            rock.Dispose();
        }
        _rocks.Clear();
    }

    public void Dispose() => Release();

    private void Fail(Rock rock, string why)
    {
        rock.Dispose();
        _rocks.Remove(rock.Stem);
        _unusable.Add(rock.Stem);
        _log($"[look] no remodelled rock for '{rock.Stem}' ({why}); drawing the classic rock");
    }

    /// <summary>One mesh. The vertices carry tangents for the HD shader; the other effects ignore them, so every
    /// lighting mode and the depth pass share one buffer.</summary>
    private sealed class Mesh
    {
        public required PbrVertex[]? Points;
        public required uint[]? Order;
        public required int Triangles;
        public required float Radius;
        public VertexBuffer? Vertices;
        public IndexBuffer? Indices;
        public Func<VertexBuffer> VertexSource { get; }
        public Mesh() => VertexSource = () => Vertices!;
    }

    private sealed record Prepared(Mesh Close, Mesh Distance, string TextureStem, int Width, int Height, List<Rgba32[]> Levels, RayMesh Surface);

    /// <summary>One rock: first the worker's result, then upload slices, then ready.</summary>
    private sealed class Rock(RemodelledRocks owner, string stem, float nativeRadius) : IHdUploadJob, IDisposable
    {
        private Task<Prepared>? _preparing;
        private readonly Queue<Action> _slices = new();
        private Mesh? _close, _distance;
        public string Stem => stem;
        public string TextureStem { get; private set; } = "";
        public Texture2D? Texture { get; private set; }
        public RayMesh? Surface { get; private set; }
        public bool Ready { get; private set; }
        public long Bytes { get; private set; }
        public Mesh Mesh(RockDetail detail) => detail == RockDetail.Close ? _close! : _distance!;
        public HdUploadPriority Priority { get; set; }
        public bool Drawable => false;

        private IEnumerator<HdUploadStep>? _ready;

        public HdUploadStep Step()
        {
            try
            {
                if (ContentFiles.ComesInPacks)
                {
                    _ready ??= FromReady().GetEnumerator();
                    if (_ready.MoveNext()) return _ready.Current;
                    Ready = true;
                    owner._hd.Warm(stem, TextureStem, HdMaterialRenderer.WarmProjectedPixels, owner._maps);
                    return HdUploadStep.Finished;
                }
                if (_preparing is null) Start();
                if (!_preparing!.IsCompleted) return HdUploadStep.Waiting;
                if (_close is null) PlanSlices(_preparing.GetAwaiter().GetResult());
                _slices.Dequeue()();
                if (_slices.Count > 0) return HdUploadStep.Progress;
                Ready = true;
                _preparing = null;   // frees the prepared copy in main memory
                owner._hd.Warm(stem, TextureStem, HdMaterialRenderer.WarmProjectedPixels, owner._maps);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException
                or InvalidOperationException or NotSupportedException or OverflowException or IndexOutOfRangeException)
            {
                owner.Fail(this, e.Message);
            }
            return HdUploadStep.Finished;
        }

        public void Finish()
        {
            Start();
            ((IAsyncResult)_preparing!).AsyncWaitHandle.WaitOne();
            while (Step() == HdUploadStep.Progress) { }
        }

        private void Start()
        {
            var pack = owner._pack;
            // One at a time: seven at once would hold every decoded texture in memory together.
            _preparing = owner._worker.ContinueWith(_ => Prepare(pack, stem, nativeRadius), CancellationToken.None,
                TaskContinuationOptions.None, TaskScheduler.Default);
            owner._worker = _preparing.ContinueWith(static t => { _ = t.Exception; }, TaskScheduler.Default);
        }

        /// <summary>BR1 — a page's rock (<see cref="WriteReady"/>), a block for each step.</summary>
        private IEnumerable<HdUploadStep> FromReady()
        {
            string path = $"remodel/{stem.ToLowerInvariant()}.mdl";
            while (!ContentFiles.Here(path)) yield return HdUploadStep.Waiting;
            using var from = ContentFiles.Open("Content/" + path);
            var (texture, meshes) = ReadReady(from);
            TextureStem = texture;
            string paint = $"remodel/{texture.ToLowerInvariant()}.mdl";
            while (!ContentFiles.Here(paint)) yield return HdUploadStep.Waiting;
            _ = owner._maps.ReverseMeshV(texture);   // reads the file, and remembers
            foreach (bool _ in ReadyShip.Upload(owner._gd, "Content/" + paint, t => Texture = t)) yield return HdUploadStep.Progress;
            Bytes += (long)Texture!.Width * Texture.Height * 2 / 3;
            var corners = new uint[ReadyShip.IndexBlock];
            var points = new PbrVertex[ReadyShip.VertexBlock];
            byte[] bytes = ReadyShip.VertexBytes(), packed = [];
            for (int m = 0; m < 2; m++)
            {
                var (vertexCount, indexCount, radius) = meshes[m];
                var mesh = new Mesh { Points = null, Order = null, Triangles = indexCount / 3, Radius = radius };
                if (m == 0) _distance = mesh; else _close = mesh;
                int stride = PbrVertex.Declaration.VertexStride;
                Bytes += (long)vertexCount * stride + (long)indexCount * sizeof(uint);
                var order = m == 0 ? new uint[indexCount] : null;
                Vector3[]? places = m == 0 ? new Vector3[vertexCount] : null, normals = m == 0 ? new Vector3[vertexCount] : null;
                mesh.Indices = new IndexBuffer(owner._gd, IndexElementSize.ThirtyTwoBits, indexCount, BufferUsage.WriteOnly);
                int last = 0;
                for (int at = 0, n; at < indexCount; at += n)
                {
                    n = ReadyShip.ReadIndices(from, indexCount - at, corners, ref packed, ref last);
                    mesh.Indices.SetData(at * sizeof(uint), corners, 0, n);
                    owner._gd.Indices = mesh.Indices;   // as in PlanSlices
                    if (order is not null) corners.AsSpan(0, n).CopyTo(order.AsSpan(at));
                    yield return HdUploadStep.Progress;
                }
                mesh.Vertices = new VertexBuffer(owner._gd, PbrVertex.Declaration, vertexCount, BufferUsage.WriteOnly);
                for (int at = 0, n; at < vertexCount; at += n)
                {
                    n = ReadyShip.ReadVertices(from, vertexCount - at, points, bytes);
                    mesh.Vertices.SetData(at * stride, points, 0, n, stride);
                    for (int i = 0; places is not null && i < n; i++) { places[at + i] = points[i].Position; normals![at + i] = points[i].Normal; }
                    yield return HdUploadStep.Progress;
                }
                if (order is not null) Surface = new(places!, normals!, order);
            }
            ContentFiles.LetGo(path);
            ContentFiles.LetGo(paint);
        }

        private void PlanSlices(Prepared data)
        {
            var gd = owner._gd;
            TextureStem = data.TextureStem;
            _close = data.Close; _distance = data.Distance; Surface = data.Surface;
            _slices.Enqueue(() => Texture = new Texture2D(gd, data.Width, data.Height, true, SurfaceFormat.Color));
            int width = data.Width, height = data.Height;
            for (int level = 0; level < data.Levels.Count; level++)
            {
                var pixels = data.Levels[level];
                int rows = Math.Max(1, SliceBytes / (width * 4));
                for (int row = 0; row < height; row += rows)
                {
                    var (l, area) = (level, new Rectangle(0, row, width, Math.Min(rows, height - row)));
                    _slices.Enqueue(() => Texture!.SetData(l, area, pixels, area.Y * area.Width, area.Width * area.Height));
                }
                Bytes += (long)width * height * 4;
                MipmapChain.NextLevelSize(width, height, out width, out height);
            }
            foreach (var mesh in new[] { data.Distance, data.Close })
            {
                Bytes += (long)mesh.Points!.Length * PbrVertex.Declaration.VertexStride + (long)mesh.Order!.Length * sizeof(uint);
                int stride = PbrVertex.Declaration.VertexStride, points = mesh.Points.Length, corners = mesh.Order.Length;
                _slices.Enqueue(() => mesh.Vertices = new VertexBuffer(gd, PbrVertex.Declaration, points, BufferUsage.WriteOnly));
                for (int at = 0; at < points; at += SliceBytes / stride)
                {
                    var (first, count) = (at, Math.Min(SliceBytes / stride, points - at));
                    _slices.Enqueue(() => mesh.Vertices!.SetData(first * stride, mesh.Points!, first, count, stride));
                }
                // Creating or filling an index buffer binds it in GL behind MonoGame's back: a next draw with the
                // indices of the last one would use these instead. Naming them makes that draw bind its own again.
                _slices.Enqueue(() => gd.Indices = mesh.Indices = new IndexBuffer(gd, IndexElementSize.ThirtyTwoBits, corners, BufferUsage.WriteOnly));
                for (int at = 0; at < corners; at += SliceBytes / sizeof(uint))
                {
                    var (first, count) = (at, Math.Min(SliceBytes / sizeof(uint), corners - at));
                    _slices.Enqueue(() =>
                    {
                        mesh.Indices!.SetData(first * sizeof(uint), mesh.Order!, first, count);
                        gd.Indices = mesh.Indices;
                    });
                }
                _slices.Enqueue(() => { mesh.Points = null; mesh.Order = null; });
            }
        }

        public void Dispose()
        {
            Ready = false;
            _ready?.Dispose();   // closes its file
            _ready = null;
            _slices.Clear();
            Texture?.Dispose();
            foreach (var mesh in new[] { _close, _distance }) { mesh?.Vertices?.Dispose(); mesh?.Indices?.Dispose(); }
        }
    }

    // ── on the worker: files and numbers only ─────────────────────────────────

    private static Prepared Prepare(LookAssetSource pack, string stem, float nativeRadius)
    {
        var (close, file) = ReadMesh(pack, stem, nativeRadius);
        var (distance, _) = ReadMesh(pack, stem + "_lod", nativeRadius);
        // Never the classic texture: it is painted for other texture coordinates.
        string texture = NativeAsteroidResolver.ResolveTextureStem(file, null, stem, name => pack.Provides(name + ".mdl"))
            ?? throw new InvalidDataException("its texture is missing");
        byte[] bytes = AssetSources.ReadAllBytes(pack, texture + ".mdl");
        if (NativeStationTexture.ImportedImagePath(bytes) is not null) throw new InvalidDataException($"texture '{texture}' is not a binary .mdl");
        // HD maps of a binary texture are stored bottom row first (HdMaterialRenderer.ReverseMeshV). Turning the
        // base texture the same way lets one set of texture coordinates serve both.
        var pixels = MdlTextureDecoder.Decode(bytes, flipVertical: true, MaxTextureSize * MaxTextureSize * 4);
        var levels = new List<Rgba32[]> { System.Runtime.InteropServices.MemoryMarshal.Cast<byte, Rgba32>(pixels.Rgba.AsSpan(0, pixels.ByteCount)).ToArray() };
        int width = pixels.Width, height = pixels.Height;
        for (int count = MipmapChain.LevelCount(width, height); levels.Count < count; MipmapChain.NextLevelSize(width, height, out width, out height))
            levels.Add(MipmapChain.Downsample(levels[^1], width, height));
        return new(close, distance, texture, pixels.Width, pixels.Height, levels, Surface(distance));
    }

    /// <summary>BR1 — the far and the close mesh of a rock in one file (<see cref="ReadyShip"/>), checked against the native rock's size.</summary>
    internal static void WriteReady(Stream to, LookAssetSource pack, string stem, float nativeRadius)
    {
        var data = Prepare(pack, stem, nativeRadius);
        using var w = new BinaryWriter(to, System.Text.Encoding.UTF8, leaveOpen: true);
        w.Write(data.TextureStem);
        foreach (var mesh in new[] { data.Distance, data.Close }) { w.Write(mesh.Points!.Length); w.Write(mesh.Order!.Length); w.Write(mesh.Radius); }
        foreach (var mesh in new[] { data.Distance, data.Close }) { ReadyShip.WriteIndices(w, mesh.Order!); ReadyShip.WriteVertices(w, mesh.Points!); }
    }

    private static (string Texture, (int Vertices, int Indices, float Radius)[] Meshes) ReadReady(Stream from)
    {
        using var r = new BinaryReader(from, System.Text.Encoding.UTF8, leaveOpen: true);
        return (r.ReadString(), [(r.ReadInt32(), r.ReadInt32(), r.ReadSingle()), (r.ReadInt32(), r.ReadInt32(), r.ReadSingle())]);
    }

    private static RayMesh Surface(Mesh mesh) => new(Array.ConvertAll(mesh.Points!, p => p.Position), Array.ConvertAll(mesh.Points!, p => p.Normal), mesh.Order!);

    private static (Mesh Mesh, MdlFile File) ReadMesh(LookAssetSource pack, string stem, float nativeRadius)
    {
        if (!pack.Provides(stem + ".mdl")) throw new FileNotFoundException($"'{stem}.mdl' is not in the pack");
        MdlFile file;
        try { file = MdlFile.Parse(AssetSources.ReadAllBytes(pack, stem + ".mdl")); }
        catch (Exception e) { throw new InvalidDataException($"'{stem}.mdl' is damaged: {e.Message}"); }
        var points = new VertexPositionNormalTexture[file.Meshes.Sum(m => m.VertexCount)];
        var order = new uint[file.Meshes.Sum(m => m.Indices.Length)];
        int v = 0, i = 0;
        float radius = 0;
        foreach (var mesh in file.Meshes)
        {
            int first = v;
            foreach (ushort index in mesh.Indices)
            {
                if (index >= mesh.VertexCount) throw new InvalidDataException($"'{stem}.mdl' is damaged: a triangle has no such corner");
                order[i++] = (uint)(first + index);
            }
            for (int p = 0; p < mesh.VertexCount; p++, v++)
            {
                var at = new Vector3(mesh.Positions[3 * p], mesh.Positions[3 * p + 1], mesh.Positions[3 * p + 2]);
                points[v] = new(at, new(mesh.Normals[3 * p], mesh.Normals[3 * p + 1], mesh.Normals[3 * p + 2]),
                    new(mesh.TexCoords[2 * p], 1f - mesh.TexCoords[2 * p + 1]));
                radius = float.IsFinite(at.LengthSquared()) ? Math.Max(radius, at.Length()) : float.NaN;
                if (float.IsNaN(radius)) throw new InvalidDataException($"'{stem}.mdl' is damaged: a corner is nowhere");
            }
        }
        if (order.Length == 0) throw new InvalidDataException($"'{stem}.mdl' has no triangles");
        // The collision hull and the radius stay native, so a rock of another size would mislead the pilot.
        if (nativeRadius > 0 && radius / nativeRadius is < .8f or > 1.05f)
            throw new InvalidDataException($"'{stem}.mdl' is {radius / nativeRadius:P0} of the native size");
        return (new Mesh { Points = PbrVertex.Build(points, order), Order = order, Triangles = order.Length / 3, Radius = radius }, file);
    }
}
