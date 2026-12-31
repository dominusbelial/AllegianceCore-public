using System.Diagnostics;
using Allegiance.Core;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Vec = System.Numerics.Vector3;

namespace Allegiance.ClientCore.MonoGame.Rendering.Sky;

/// <summary>
/// SK1: the procedural sky (<c>--sky procedural</c>). It computes each sky once, on a background thread, and per frame
/// only draws six finished pictures and the stars. It loads no art.
/// <para><b>No wait, no hitch.</b> Every sector of the map gets a small sky as soon as the map is known; that takes
/// tens of milliseconds and is what an unexpected sector change shows at once. The full sky follows for the sector in
/// view and the one behind the aleph being approached, is uploaded in slices, and fades in over the small one.</para>
/// <para><b>Order</b>, far to near (the same for SK1, SU1, SK2 and SK3B): clouds, stars, <see cref="SunDisc"/>,
/// <see cref="Planet"/>, <see cref="SunGlow"/>; then space dust and the scene, drawn by the client.</para>
/// </summary>
public sealed class ProceduralSkyRenderer : ISkyRenderer
{
    /// <summary>Side of a face of the small sky. The aleph glimpse needs no more for its 256-pixel picture.</summary>
    /// <para>Smaller on a page (BR1), which computes it between the pictures: there a quarter of the work means that it is ready in time.</para>
    internal static int PreviewSize => HostPlatform.HasThreads ? 256 : 128;
    /// <summary>Full skies kept on the graphics card: the one in view, the next one and the one just left.</summary>
    internal const int MaxFull = 3;
    /// <summary>Upload per frame while flying. A full sky then takes about half a second.</summary>
    internal const int UploadBytesPerFrame = 1 << 20;
    private const float FadeSeconds = 0.4f;
    private const float Distance = 5000f;
    private const int StarsPerCall = 65532 / 4;

    private sealed class Entry
    {
        public required SectorLook Look;
        public ProceduralSky? PreviewData, FullData;       // until uploaded
        public Texture2D[]? Preview, Full;
        public int FullRows;                               // rows of FullData already on the card
        public SkyStar[] Stars = [];
        public VertexPositionColorTexture[]? StarVertices;
        public VertexBuffer? StarBuffer;
        public float StarPixel;
        public VertexStar[]? Tails;
        public SkyLight? Light;
        public Vec[] StormPlaces = [];
        public long PreviewShown, FullShown;               // when each was first drawn
        public long Used;
    }

    private readonly GraphicsDevice _gd;
    private readonly int _fullSize, _workers;
    private readonly SkyEffect _effect;
    private readonly BasicEffect _faces;
    private readonly VertexBuffer _cube;
    private readonly IndexBuffer _quads;
    private readonly Texture2D _starShape;
    private readonly ProceduralSun _sun;
    private SpaceStarRenderer? _tails;

    // The worker thread and the game thread share these, under _gate.
    private readonly object _gate = new();
    private readonly Dictionary<SectorLook, Entry> _skies = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly AutoResetEvent _work = new(false);
    private readonly Thread? _thread;   // null on a page: Pump computes, a few milliseconds a frame
    /// <summary>Less while the pictures come slowly: in a battle the sky is not what a player waits for.</summary>
    private double StepMilliseconds => _slow ? 1 : 3;
    private bool _slow;
    private long _lastStep;
    private (Entry Job, int Size, IEnumerator<ProceduralSky?> Steps, double Milliseconds)? _stepping;
    private readonly List<(Entry Job, int Size, IEnumerator<ProceduralSky?> Steps, double Milliseconds)> _waiting = [];
    private Entry? _viewed, _next;
    private float _pixel = 0.0014f;

    private Entry? _drawn;
    private long _clock;

    /// <summary>The sun's disc: behind a planet. SK1's simple one unless <see cref="UseSun"/> gave another.</summary>
    public Action<SkyDraw>? SunDisc { get; set; }
    /// <summary>Between the disc and its glow, so that a planet can cover the sun (SK3B, <see cref="PlanetRenderer"/>). Empty while its flag is off.</summary>
    public Action<SkyDraw>? Planet { get; set; }
    /// <summary>The rocks around the planet: called with true before the planet for those beyond it, with false after it.</summary>
    public Action<SkyDraw, bool>? PlanetGroups { get; set; }
    /// <summary>The rocks that pass the sun (<see cref="SkyBody"/>), over the planet. Empty while their flag is off.</summary>
    public Action<SkyDraw>? Bodies { get; set; }
    /// <summary>The part of the sun's glow that lies in the sky, over a planet.</summary>
    public Action<SkyDraw>? SunGlow { get; set; }

    /// <summary>SK3B — how much of the present sector's sun its planet leaves uncovered.</summary>
    public float SunSeen { get; set; } = 1f;

    /// <summary>Flashes in the clouds (<see cref="VisualFlags.SkyLightningKey"/>), or null.</summary>
    internal SkyLightningRenderer? Lightning { get; private set; }
    /// <summary>For films and tests: a clock and a chance of their own.</summary>
    internal double? LightningClock { get; set; }
    internal int? LightningSeed { get; set; }
    internal bool AlwaysSprites { get; set; }
    /// <summary>Call before <see cref="Draw"/>.</summary>
    public void SetLightning(bool on, double now)
    {
        if (!on) { Lightning = null; return; }
        (Lightning ??= new SkyLightningRenderer(_gd, LightningSeed ?? Environment.TickCount) { AlwaysSprites = AlwaysSprites }).Now = LightningClock ?? now;
    }

    /// <summary>SU1 — draw this sun instead of SK1's simple one; null brings that back.</summary>
    internal void UseSun(SunRenderer? sun)
    {
        if (_glowingSun == sun) return;
        _glowingSun = sun;
        SunDisc = sun is null ? _sun.DrawDisc : sun.DrawDisc;
        SunGlow = sun is null ? _sun.DrawGlow : sun.DrawGlow;
    }
    private SunRenderer? _glowingSun;

    /// <param name="small">Smaller skies: Android and <c>--sky-lowres</c>. Machines with few cores get them too.</param>
    public ProceduralSkyRenderer(GraphicsDevice gd, bool small)
    {
        _gd = gd;
        _fullSize = small || Environment.ProcessorCount < 4 ? ProceduralSky.SmallFaceSize : ProceduralSky.FaceSize;
        // Half the cores at most: the game and the graphics driver need the others.
        _workers = Math.Clamp(Environment.ProcessorCount / 2, 1, 6);
        _effect = new SkyEffect(gd);
        _faces = new BasicEffect(gd) { TextureEnabled = true, LightingEnabled = false, VertexColorEnabled = false };
        _cube = MakeCube(gd);
        var indices = new ushort[StarsPerCall * 6];
        for (int i = 0; i < StarsPerCall; i++)
        {
            int v = i * 4, n = i * 6;
            (indices[n], indices[n + 1], indices[n + 2]) = ((ushort)v, (ushort)(v + 1), (ushort)(v + 2));
            (indices[n + 3], indices[n + 4], indices[n + 5]) = ((ushort)(v + 2), (ushort)(v + 1), (ushort)(v + 3));
        }
        _quads = new IndexBuffer(gd, IndexElementSize.SixteenBits, indices.Length, BufferUsage.WriteOnly);
        _quads.SetData(indices);
        // Reaches zero at the edge of the quad; the radius in SkyStar is where it has fallen to 1/e.
        _starShape = RadialTexture(gd, 16, r => MathF.Max(0f, MathF.Exp(-r * r * 5.3f) - 0.005f));
        _sun = new ProceduralSun(gd, _effect);
        SunDisc = _sun.DrawDisc;
        SunGlow = _sun.DrawGlow;
        // One thread that outlives the skies; lower priority, so that the frame always comes first.
        if (!HostPlatform.HasThreads) return;
        _thread = new Thread(Work) { IsBackground = true, Name = "procedural sky", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    // ── what is wanted ───────────────────────────────────────────────────────

    /// <summary>The map is known: prepare a small sky for every sector and drop those of an older map.</summary>
    public void KnowSectors(IEnumerable<DataClusterIGC> clusters)
    {
        lock (_gate)
        {
            var keep = new HashSet<Entry>();
            foreach (var cluster in clusters) keep.Add(EntryFor(SectorLook.From(cluster)));
            if (keep.Count == 0) return;
            foreach (var old in _skies.Values.Where(e => !keep.Contains(e) && e != _viewed && e != _next && e != _drawn).ToList())
            {
                Release(old);
                _skies.Remove(old.Look);
            }
        }
        _work.Set();
    }

    /// <summary>The sector the player sees now.</summary>
    public void View(DataClusterIGC cluster)
    {
        lock (_gate)
        {
            _viewed = EntryFor(SectorLook.From(cluster));
            if (_next == _viewed) _next = null;
            // What was ready before the viewer came is simply there; only what is late fades in.
            if (_viewed is { PreviewShown: 0 } && (_viewed.Preview is not null || _viewed.PreviewData is not null)) _viewed.PreviewShown = 1;
            if (_viewed is { FullShown: 0, Full: not null, FullData: null }) _viewed.FullShown = 1;
        }
        SetCluster(cluster);
    }

    /// <summary>This sky will not be needed again (LA1, the one behind the menu).</summary>
    public void Forget(DataClusterIGC cluster)
    {
        lock (_gate)
        {
            if (!_skies.Remove(SectorLook.From(cluster), out var entry)) return;
            if (_viewed == entry) _viewed = null;
            if (_next == entry) _next = null;
            if (_drawn == entry) _drawn = null;
            Release(entry);
            (entry.PreviewData, entry.FullData) = (null, null);
        }
    }

    /// <summary>The sector the player is likely to enter next.</summary>
    public void Expect(DataClusterIGC cluster)
    {
        lock (_gate)
        {
            var entry = EntryFor(SectorLook.From(cluster));
            if (entry == _next || entry == _viewed) return;
            _next = entry;
        }
        _work.Set();
    }

    /// <summary>Choose the sky <see cref="Draw"/> shows, without asking for its full size (the aleph glimpse switches
    /// to a destination and back).</summary>
    public void SetCluster(DataClusterIGC cluster)
    {
        lock (_gate) _drawn = EntryFor(SectorLook.From(cluster));
        _work.Set();
    }

    /// <inheritdoc/>
    public bool Ready(DataClusterIGC cluster)
    {
        lock (_gate)
        {
            var entry = EntryFor(SectorLook.From(cluster));
            if (entry.Preview is not null || entry.PreviewData is not null) return true;
        }
        _work.Set();
        return false;
    }

    bool ISkyRenderer.FillsGlimpse => true;

    /// <summary>The look of the sector being drawn, for everything that wants its colours.</summary>
    public SectorLook? Look => _drawn?.Look;
    /// <summary>Average light of the sky being drawn, stars and clouds without the sun (for SK2). Always taken from the
    /// small sky, which every machine computes alike whatever its full size is. Null until that is ready.</summary>
    public SkyLight? Light => _drawn?.Light;
    /// <summary>SK2 — the same for a sector that need not be the one being drawn (the aleph glimpse switches). Null until its small sky is ready.</summary>
    public SkyLight? LightOf(SectorLook look)
    {
        lock (_gate) return _skies.TryGetValue(look, out var entry) ? entry.Light : null;
    }
    /// <summary>Multiplies the space dust, so that it belongs to the sector.</summary>
    public Vector3 DustTint
    {
        get
        {
            if (_drawn is not { } entry) return Vector3.One;
            var c = Vec.Lerp(Vec.One, Vec.SquareRoot(Vec.Lerp(entry.Look.SunColour, entry.Look.CloudColour, 0.5f)), 0.65f);
            return new Vector3(c.X, c.Y, c.Z);
        }
    }

    internal int FullSkies { get { lock (_gate) return _skies.Values.Count(e => e.Full is not null); } }
    internal int KnownSkies { get { lock (_gate) return _skies.Count; } }
    /// <summary>The sky in view is complete, faded in and drawn at full size (proof tools wait for this).</summary>
    public bool Settled => _drawn is { FullShown: > 0 } e && Stopwatch.GetElapsedTime(e.FullShown).TotalSeconds > FadeSeconds;
    /// <summary>Graphics memory held by skies, in bytes (measurements).</summary>
    public long TextureBytes
    {
        get
        {
            lock (_gate)
                return _skies.Values.Sum(e => Bytes(e.Preview) + Bytes(e.Full) + (e.StarBuffer is { } b ? (long)b.VertexCount * b.VertexDeclaration.VertexStride : 0));
            static long Bytes(Texture2D[]? faces) => faces?.Sum(f => f is null ? 0L : 4L * f.Width * f.Height) ?? 0;
        }
    }

    private Entry EntryFor(SectorLook look)
    {
        if (!_skies.TryGetValue(look, out var entry)) _skies[look] = entry = new Entry { Look = look };
        entry.Used = ++_clock;
        return entry;
    }

    // ── the worker ───────────────────────────────────────────────────────────

    private void Work()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                Entry? job;
                int size;
                lock (_gate) (job, size) = NextJob();
                if (job is null) { _work.WaitOne(); continue; }
                var watch = Stopwatch.StartNew();
                // Give up on a full sky nobody waits for any more.
                bool Wanted() => !_stop.IsCancellationRequested && StillWanted(job, size);
                var sky = ProceduralSky.Create(job.Look, size, _workers, Wanted);
                if (sky is null) continue;
                Take(job, size, sky);
                if (size != PreviewSize)
                    Console.WriteLine($"[sky] sector {job.Look.SectorId}: {job.Look.Family} sky, 6 x {size}, computed in {watch.ElapsedMilliseconds} ms on {_workers} background thread(s)");
            }
        }
        catch (ObjectDisposedException) { }   // Dispose during a wait
        catch (Exception e)
        {
            // A sky is decoration: without this thread new sectors stay black, but the game goes on.
            Console.WriteLine($"[sky] the procedural sky stopped: {e}");
        }
    }

    private bool StillWanted(Entry job, int size) => size == PreviewSize || job == _viewed || job == _next;

    /// <summary>The worker of a machine without threads: some rows of a sky in every frame.</summary>
    private void Step()
    {
        var watch = Stopwatch.StartNew();
        double since = _lastStep == 0 ? 0 : Stopwatch.GetElapsedTime(_lastStep).TotalMilliseconds;
        _lastStep = Stopwatch.GetTimestamp();
        _slow = since > 25 && _drawn is not { Preview: null, PreviewData: null };
        if (_stepping is { } old && !StillWanted(old.Job, old.Size)) _stepping = null;
        // A small sky somebody may see soon goes first; what was begun waits and goes on afterwards.
        lock (_gate)
            if (_stepping is { } begun && NextJob() is ({ } urgent, var urgentSize) && urgentSize == PreviewSize && (urgent != begun.Job || urgentSize != begun.Size)
                && (begun.Size != PreviewSize || urgent == _drawn || urgent == _viewed || urgent == _next))
            {
                _waiting.Add(begun);
                _stepping = null;
            }
        _waiting.RemoveAll(w => !StillWanted(w.Job, w.Size));
        if (_stepping is null)
        {
            var (next, wantedSize) = NextJob();
            if (next is null) return;
            int before = _waiting.FindIndex(w => w.Job == next && w.Size == wantedSize);
            _stepping = before >= 0 ? _waiting[before] : (next, wantedSize, ProceduralSky.CreateInSteps(next.Look, wantedSize).GetEnumerator(), 0);
            if (before >= 0) _waiting.RemoveAt(before);
        }
        var (job, size, steps, spent) = _stepping.Value;
        do steps.MoveNext();
        while (steps.Current is null && watch.Elapsed.TotalMilliseconds < StepMilliseconds);
        spent += watch.Elapsed.TotalMilliseconds;
        _stepping = (job, size, steps, spent);
        if (steps.Current is not { } sky) return;
        _stepping = null;
        Take(job, size, sky);
        Console.WriteLine($"[sky] sector {job.Look.SectorId}: {job.Look.Family} sky, 6 x {size}, computed in {spent:0} ms between frames");
    }

    private void Take(Entry job, int size, ProceduralSky sky)
    {
        var vertices = size == PreviewSize ? StarQuads(sky.Stars, _pixel) : null;
        var storm = size == PreviewSize ? SkyStorm.PlacesOf(sky) : [];
        lock (_gate)
        {
            if (size == PreviewSize)
            {
                job.Stars = sky.Stars;
                (job.StarVertices, job.StarPixel) = (vertices, _pixel);
                job.Light = sky.Light;
                job.StormPlaces = storm;
                job.PreviewData = sky;
            }
            else (job.FullData, job.FullRows) = (sky, 0);
        }
    }

    private (Entry?, int) NextJob()
    {
        static bool NoPreview(Entry? e) => e is { PreviewData: null, Preview: null };
        static bool NoFull(Entry? e) => e is { FullData: null, Full: null };
        if (NoPreview(_drawn)) return (_drawn, PreviewSize);
        if (NoPreview(_viewed)) return (_viewed, PreviewSize);
        if (_thread is null && NoPreview(_next)) return (_next, PreviewSize);
        if (_thread is null && _skies.Values.FirstOrDefault(NoPreview) is { } unseen) return (unseen, PreviewSize);   // a page needs long for a full one
        if (NoFull(_viewed)) return (_viewed, _fullSize);
        if (NoPreview(_next)) return (_next, PreviewSize);
        if (NoFull(_next)) return (_next, _fullSize);
        foreach (var entry in _skies.Values)
            if (NoPreview(entry)) return (entry, PreviewSize);
        return (null, 0);
    }

    // ── the graphics card ────────────────────────────────────────────────────

    /// <summary>Move finished skies to the graphics card, at most a slice per call. Call once per frame.</summary>
    public void Pump()
    {
        if (_thread is null) Step();
        Entry? full;
        lock (_gate)
        {
            full = _viewed is { FullData: not null } ? _viewed : _next is { FullData: not null } ? _next : null;
            if (full is null)
            {
                // A small sky is 1.6 MB: one per frame.
                var preview = _skies.Values.FirstOrDefault(e => e.PreviewData is not null);
                if (preview is not null) UploadPreview(preview);
                return;
            }
            if (full.FullRows == 0) MakeRoom(full);
        }
        var sky = full.FullData!;
        int stride = sky.Stride, rows = Math.Max(1, UploadBytesPerFrame / (stride * 4));
        int face = full.FullRows / stride, row = full.FullRows % stride;
        rows = Math.Min(rows, stride - row);
        full.Full ??= new Texture2D[6];
        var texture = full.Full[face] ??= new Texture2D(_gd, stride, stride, false, SurfaceFormat.Color);
        texture.SetData(0, new Rectangle(0, row, stride, rows), sky.Faces[face], row * stride, rows * stride);
        full.FullRows += rows;
        if (full.FullRows == 6 * stride) lock (_gate) full.FullData = null;
    }

    private void UploadPreview(Entry entry)
    {
        var sky = entry.PreviewData!;
        var faces = new Texture2D[6];
        for (int i = 0; i < 6; i++)
        {
            faces[i] = new Texture2D(_gd, sky.Stride, sky.Stride, false, SurfaceFormat.Color);
            faces[i].SetData(sky.Faces[i]);
        }
        (entry.Preview, entry.PreviewData) = (faces, null);
    }

    /// <summary>Drop the full skies used longest ago.</summary>
    private void MakeRoom(Entry forThis)
    {
        var old = _skies.Values.Where(e => e.Full is not null && e != forThis && e != _viewed && e != _drawn).OrderByDescending(e => e.Used).ToList();
        int others = _skies.Values.Count(e => e.Full is not null && e != forThis) - old.Count;
        foreach (var entry in old.Skip(Math.Max(0, MaxFull - 1 - others)))
        {
            foreach (var texture in entry.Full!) texture?.Dispose();
            (entry.Full, entry.FullData, entry.FullRows, entry.FullShown) = (null, null, 0, 0);
        }
    }

    private static void Release(Entry entry)
    {
        foreach (var texture in (entry.Preview ?? []).Concat(entry.Full ?? [])) texture?.Dispose();
        entry.StarBuffer?.Dispose();
        (entry.Preview, entry.Full, entry.StarBuffer) = (null, null, null);
    }

    // ── drawing ──────────────────────────────────────────────────────────────

    public void Draw(Matrix view, Matrix projection, Vector3 cameraEye, SpaceVisualFrame frame = default)
    {
        if (_drawn is not { } entry) return;
        lock (_gate) if (entry.Preview is null && entry.PreviewData is not null) UploadPreview(entry);
        if (entry.Preview is null) return;   // black for the few frames until it is there

        var skyProjection = NativeSkyPlacement.SkyProjection(projection);
        // The camera stands still for the sky: only its direction counts.
        view.Translation = Vector3.Zero;
        var gd = _gd;
        var (depth, blend, raster, sampler) = (gd.DepthStencilState, gd.BlendState, gd.RasterizerState, gd.SamplerStates[0]);
        try
        {
            gd.DepthStencilState = DepthStencilState.None;
            gd.RasterizerState = RasterizerState.CullNone;
            gd.SamplerStates[0] = SamplerState.LinearClamp;

            bool glimpse = !frame.AdvanceHistory;   // a still picture: no fades
            bool fullReady = entry.Full is not null && entry.FullData is null;
            float full = !fullReady ? 0f : glimpse ? 1f : Fade(ref entry.FullShown);
            // A sky that was not ready in time fades in from black instead of jumping.
            float all = glimpse ? 1f : Fade(ref entry.PreviewShown);
            if (full < 1f) DrawFaces(entry.Preview, view, skyProjection, all, opaque: all >= 1f);
            if (full > 0f) DrawFaces(entry.Full!, view, skyProjection, full * all, opaque: full * all >= 1f);
            if (Lightning is { } lightning && !glimpse) lightning.Draw(entry.StormPlaces, full >= 1f ? entry.Full! : entry.Preview, _effect, view, skyProjection, Distance);
            DrawStars(entry, view, skyProjection, all, keep: glimpse);
            if (frame.Streaks && !glimpse) DrawTails(entry, view, skyProjection, frame);

            var body = new SkyDraw(view, skyProjection, entry.Look, entry.Light!, glimpse, glimpse ? 1f : SunSeen);
            SunDisc?.Invoke(body);
            PlanetGroups?.Invoke(body, true);
            Planet?.Invoke(body);
            PlanetGroups?.Invoke(body, false);
            Bodies?.Invoke(body);
            SunGlow?.Invoke(body);
        }
        finally
        {
            gd.Textures[0] = null;
            (gd.DepthStencilState, gd.BlendState, gd.RasterizerState, gd.SamplerStates[0]) = (depth, blend, raster, sampler);
        }
    }

    private static float Fade(ref long since)
    {
        if (since == 0) since = Stopwatch.GetTimestamp();
        float t = Math.Clamp((float)Stopwatch.GetElapsedTime(since).TotalSeconds / FadeSeconds, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private void DrawFaces(Texture2D[] faces, Matrix view, Matrix projection, float strength, bool opaque)
    {
        _gd.BlendState = opaque ? BlendState.Opaque : BlendState.AlphaBlend;
        _gd.SetVertexBuffer(_cube);
        _faces.View = view;
        _faces.Projection = projection;
        _faces.DiffuseColor = new Vector3(ProceduralSky.Scale);
        _faces.Alpha = strength;
        // The border is the same number of texels at both sizes, so the picture starts elsewhere on the texture.
        for (int i = 0; i < 6; i++)
        {
            _faces.Texture = faces[i];
            _faces.CurrentTechnique.Passes[0].Apply();
            _gd.DrawPrimitives(PrimitiveType.TriangleStrip, (faces[i].Width == PreviewSize + 2 * ProceduralSky.Border ? 0
                : faces[i].Width == ProceduralSky.SmallFaceSize + 2 * ProceduralSky.Border ? 24 : 48) + i * 4, 2);
        }
    }

    private static VertexBuffer MakeCube(GraphicsDevice gd)
    {
        var corners = new List<VertexPositionTexture>(72);
        foreach (int size in new[] { PreviewSize, ProceduralSky.SmallFaceSize, ProceduralSky.FaceSize })
        {
            float low = ProceduralSky.Border / (float)(size + 2 * ProceduralSky.Border), high = 1f - low;
            foreach (var (middle, right, down) in ProceduralSky.Sides)
                for (int i = 0; i < 4; i++)
                {
                    int u = i & 1, v = i >> 1;
                    var p = (middle + right * (2 * u - 1) + down * (2 * v - 1)) * Distance;
                    corners.Add(new(new Vector3(p.X, p.Y, p.Z), new Vector2(u == 0 ? low : high, v == 0 ? low : high)));
                }
        }
        var buffer = new VertexBuffer(gd, typeof(VertexPositionTexture), corners.Count, BufferUsage.WriteOnly);
        buffer.SetData(corners.ToArray());
        return buffer;
    }

    private void DrawStars(Entry entry, Matrix view, Matrix projection, float strength, bool keep)
    {
        // Angle of one pixel in the middle of the picture. Points keep their size in pixels at every resolution and zoom;
        // the vertices are only rebuilt once that angle has changed by a tenth. An aleph's small
        // picture never rebuilds them: that would cost a second time on entering the sector.
        float pixel = 2f / (projection.M22 * Math.Max(1, _gd.Viewport.Height)) * MathF.Max(1f, MathF.Sqrt(_gd.Viewport.Height / 1080f));
        if (!keep && Math.Abs(pixel / entry.StarPixel - 1f) > 0.1f)
        {
            if (_viewed == entry) _pixel = pixel;
            entry.StarVertices = StarQuads(entry.Stars, pixel);
            entry.StarPixel = pixel;
        }
        // With FSR a pixel of the scene covers several of the screen: fainter, or the stars come out fat and bright.
        if (!keep) strength *= Math.Min(1f, _gd.Viewport.Height / (float)Math.Max(1, _gd.PresentationParameters.BackBufferHeight));
        if (entry.StarVertices is { } vertices)
        {
            entry.StarBuffer ??= new VertexBuffer(_gd, typeof(VertexPositionColorTexture), vertices.Length, BufferUsage.WriteOnly);
            entry.StarBuffer.SetData(vertices);
            entry.StarVertices = null;
        }
        if (entry.StarBuffer is null) return;
        _gd.BlendState = BlendState.Additive;
        _gd.SetVertexBuffer(entry.StarBuffer);
        _gd.Indices = _quads;
        var effect = _effect.Prepare(_starShape, new Vector3(strength), view, projection, Matrix.Identity);
        effect.CurrentTechnique.Passes[0].Apply();
        for (int first = 0; first < entry.Stars.Length; first += StarsPerCall)
            _gd.DrawIndexedPrimitives(PrimitiveType.TriangleList, first * 4, 0, Math.Min(StarsPerCall, entry.Stars.Length - first) * 2);
    }

    /// <summary>A square for each star, facing the middle of the sky, wide enough for the whole soft point.</summary>
    internal static VertexPositionColorTexture[] StarQuads(SkyStar[] stars, float pixel)
    {
        var vertices = new VertexPositionColorTexture[stars.Length * 4];
        for (int i = 0; i < stars.Length; i++)
        {
            var star = stars[i];
            var side = Vec.Normalize(Vec.Cross(Math.Abs(star.Direction.Z) > 0.9f ? Vec.UnitX : Vec.UnitZ, star.Direction));
            var top = Vec.Cross(star.Direction, side);
            // 2.3 radii: where the shape in the texture has faded out.
            float half = star.Size * 2.3f * pixel;
            var colour = new Color(star.Colour.X, star.Colour.Y, star.Colour.Z);
            for (int k = 0; k < 4; k++)
            {
                float u = k & 1, v = k >> 1;
                var p = (star.Direction + side * ((2 * u - 1) * half) + top * ((2 * v - 1) * half)) * Distance;
                vertices[i * 4 + k] = new(new Vector3(p.X, p.Y, p.Z), colour, new Vector2(u, v));
            }
        }
        return vertices;
    }

    private void DrawTails(Entry entry, Matrix view, Matrix projection, SpaceVisualFrame frame)
    {
        // visuals.starStreaks, for the brighter stars only: thousands of streaks would be a veil.
        entry.Tails ??= entry.Stars.OrderByDescending(s => s.Colour.Y * s.Size).Take(1500)
            .Select(s => new VertexStar(new Vector3(s.Direction.X, s.Direction.Y, s.Direction.Z), new Color(s.Colour.X, s.Colour.Y, s.Colour.Z))).ToArray();
        (_tails ??= new SpaceStarRenderer(_gd)).Draw(entry.Tails, view, projection, frame, drawPoints: false);
    }

    /// <summary>A round texture, premultiplied, from its strength at radius 0..1.</summary>
    internal static Texture2D RadialTexture(GraphicsDevice gd, int size, Func<float, float> strength)
    {
        var texels = new Color[size * size];
        for (int i = 0; i < texels.Length; i++)
        {
            float x = (2f * (i % size) + 1f) / size - 1f, y = (2f * (i / size) + 1f) / size - 1f;
            // Alpha stays 1: the additive blend multiplies by it.
            float s = Math.Clamp(strength(MathF.Sqrt(x * x + y * y)), 0f, 1f);
            texels[i] = new Color(s, s, s, 1f);
        }
        var texture = new Texture2D(gd, size, size, false, SurfaceFormat.Color);
        texture.SetData(texels);
        return texture;
    }

    public void Dispose()
    {
        _stop.Cancel();
        _work.Set();
        _thread?.Join(TimeSpan.FromSeconds(5));
        lock (_gate)
        {
            foreach (var entry in _skies.Values) Release(entry);
            _skies.Clear();
        }
        _work.Dispose();
        _tails?.Dispose(); _sun.Dispose(); _starShape.Dispose(); _cube.Dispose(); _quads.Dispose(); _faces.Dispose(); _effect.Dispose();
    }
}
