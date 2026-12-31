using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.Core;
using Allegiance.Core.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// P566 — renders a hull from its ORIGINAL native <c>.mdl</c> mesh + native
/// texture, parsed at runtime from the artwork source (the same runtime-asset
/// convention as <see cref="ProjectileModelRenderer"/> / <see cref="MissileRenderer"/>).
/// <see cref="NativeShipResolver"/> holds the pure rules (winding correction, native
/// scale, texture-stem resolution); this class owns the GPU geometry/textures and the
/// draw pass.
///
/// <para><b>Winding / culling.</b> The native index stream is DirectX
/// clockwise-front; <see cref="NativeShipResolver.CorrectWinding"/> reverses each
/// triangle so it is MonoGame counter-clockwise-front, which lets this pass use
/// REAL front-face culling (<see cref="RasterizerState.CullCounterClockwise"/>)
/// instead of the Meshy path's <c>CullNone</c>. Culling back faces is what fixes
/// the reported per-ship transparent/missing parts and flat-shading self-occlusion
/// artefacts (a double-drawn shell overdraws/blends incorrectly).</para>
///
/// <para><b>Scale / orientation.</b> Each draw folds in the native uniform scale
/// <c>m_scale = (0.5·Length)/m_radiusMesh</c> (<see cref="NativeShipGeometry.ScaleForLength"/>)
/// and native's <c>RY(π)</c> mesh flip (<c>m_bFlip</c>, thinggeo.cpp:1501-1503)
/// before the caller's world matrix, exactly mirroring native's
/// <c>Orient · Scale · RY(π)</c> chain (thinggeo.cpp:1484-1503, shipIGC.cpp:1419).</para>
///
/// <para><b>Lighting.</b> P530 sector lighting is applied with the native
/// bidirectional ambient (0.25) — but P800 lifts the result to the shared
/// <see cref="ShipRenderer.ShipAmbientFloor"/>: the same floor the Meshy path
/// (<see cref="ShipRenderer.Draw"/>) and the HD/PBR path
/// (<see cref="HdMaterialRenderer"/>) already apply. Measured (P800): the
/// darkest native hull texture (the stealth bomber's <c>sbbmp</c>) averages
/// RGB (13,7,4) — at pure 0.25 ambient its hull renders at ~1–3/255 luminance,
/// effectively invisible in flight, while the SAME hull under the HD path or
/// as a Meshy model was readable. Native itself ships a second, brighter
/// ambient level (0.5, clusterIGC.h <c>GetAmbientLevel</c>, applied by
/// WinTrek.cpp:4935 when bidirectional lighting is off), so a 0.5-class
/// ambient floor stays inside native's own lighting envelope; a
/// componentwise <c>Max</c> leaves every normally-painted hull unchanged.</para>
///
/// <para><b>Looks (MA-019).</b> With a remodel pack, meshes and textures exist once per
/// <see cref="ShipLook"/>, and both may be loaded at once. Everything that says WHERE something is
/// — scale (<see cref="MeshRadius"/>), hardpoint frames (<see cref="FramesFor"/>), engine openings
/// (<see cref="FramesFor"/>) and shield shape (<see cref="ShieldEllipse"/>) — takes no look: it always
/// comes from the classic model, so a swap cannot move it. The live switch for all ships is in
/// <c>NativeShipRenderer.Looks.cs</c> (MA-020).</para>
/// </summary>
public sealed partial class NativeShipRenderer : IDisposable
{
    /// <summary>Native's <c>RY(π)</c> mesh flip (thinggeo.cpp:1501-1503;
    /// m_bFlip = options==0, shipIGC.cpp:1412). A proper rotation — no handedness
    /// change — it swings the .mdl's +Z nose to −Z, this port's forward.</summary>
    private static readonly Matrix NoseFlip = Matrix.CreateRotationY(MathHelper.Pi);

    private readonly GraphicsDevice _gd;
    private readonly Assets.IAssetSource _assets;
    private readonly LookAssetSource? _remodel;
    private readonly HdPackSource? _remodelHd;
    private readonly HashSet<string> _noRemodel = new(StringComparer.OrdinalIgnoreCase);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _remodelTextures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<LookKey, NativeShipGeometry> _models = new();
    private readonly Dictionary<LookKey, MdlFile> _parsed = new();
    private readonly Dictionary<LookKey, List<NativeShipGeometry>> _lodLevels = new();
    private readonly Dictionary<LookKey, int[]> _lodDesc = new();
    private readonly Dictionary<LookKey, Texture2D> _textures = new();
    private readonly AssetMissCache _missingModelLogged;
    private readonly AssetMissCache _missingTextureLogged;
    private readonly BasicEffect _effect;
    private readonly Func<string, Texture2D?> _textureFor, _remodelTextureFor;
    private readonly HdMaterialRenderer _hd;
    private readonly bool _ownsHd;
    public bool HdTexturesEnabled { get; set; } = true;
    public bool HdPbrEnabled { get; set; } = true;
    public void ResetHdResidency() => _hd.ResetResidency();
    public long HdResidentBytes => _hd.ResidentBytes;
    private readonly RasterizerState _cullCcw;

    public NativeShipRenderer(GraphicsDevice gd, Assets.IAssetSource assets, HdPack? hdPack = null, ShaderAssetCache? shaders = null, HdMaterialRenderer? hd = null, Func<double>? seconds = null,
        LookAssetSource? remodel = null, HdPack? remodelHdPack = null)
    {
        _gd = gd;
        _assets = assets;
        _missingModelLogged = new(assets);
        _missingTextureLogged = new(assets);
        _effect = new BasicEffect(gd);
        _textureFor = TextureFor;
        _remodelTextureFor = stem => TextureFor(stem, ShipLook.Remodelled);
        _remodel = remodel;
        // Even without HD maps of its own the look needs this, or its textures would get the classic maps.
        if (remodel is not null)
            _remodelHd = new(remodelHdPack ?? new HdPack("", _ => { }), NativeMaterialParts.NativeReader(remodel), RemodelHasTexture);
        _hd = hd ?? new HdMaterialRenderer(gd, NativeMaterialParts.NativeReader(assets), hdPack, shaders: shaders, seconds: seconds);
        _ownsHd = hd is null;
        _cullCcw = new RasterizerState { CullMode = CullMode.CullCounterClockwiseFace };
    }

    /// <summary>P862 — how many hull meshes are resident (diagnostics for the
    /// sector asset warm-up: a warp into a sector full of hulls never seen
    /// before grows this).</summary>
    public int LoadedModelCount => _models.Count;

    /// <summary>P862 — how many native hull textures are resident.</summary>
    public int LoadedTextureCount => _textures.Count;

    /// <summary>MA-019 — whether a remodel pack is configured at all.</summary>
    public bool HasRemodel => _remodel is not null;

    /// <summary>MA-019 — GPU memory of one look's own ship meshes and textures: every vertex, index and
    /// texture buffer made so far. HD maps are counted by <see cref="HdResidentBytes"/>.</summary>
    public (int Models, int Textures, long Bytes) LoadedFor(ShipLook look)
    {
        var models = _models.Where(m => m.Key.Look == look).ToArray();
        var textures = _textures.Where(t => t.Key.Look == look).Select(t => t.Value).ToArray();
        long bytes = models.Sum(m => m.Value.GpuBytes) + textures.Sum(t => 4L * t.Width * t.Height)
            + _lodLevels.Where(l => l.Key.Look == look).SelectMany(l => l.Value).Sum(g => g?.GpuBytes ?? 0);
        return (models.Length, textures.Length, bytes);
    }

    /// <summary>MA-019 — the look a ship can really be drawn with: <paramref name="wanted"/>, or
    /// <see cref="ShipLook.Classic"/> when the pack has no usable remodel of it (logged once per ship).
    /// The first call for a remodel loads its mesh and textures, so afterwards nothing can be missing and a
    /// ship never mixes two looks.</summary>
    public ShipLook LookFor(string modelStem, ShipLook wanted)
    {
        if (wanted == ShipLook.Classic || _remodel is null || string.IsNullOrEmpty(modelStem)) return ShipLook.Classic;
        if (_models.ContainsKey(new(wanted, modelStem))) return wanted;
        if (_noRemodel.Contains(modelStem)) return ShipLook.Classic;
        if (MeshFor(modelStem) is null) return ShipLook.Classic;   // a look cannot add a ship
        LoadLookNow(modelStem);
        return _noRemodel.Contains(modelStem) ? ShipLook.Classic : wanted;
    }

    private bool RemodelHasTexture(string stem)
    {
        // Also asked while a ship is prepared in the background (MA-020).
        if (!_remodelTextures.TryGetValue(stem, out bool has)) _remodelTextures[stem] = has = _remodel!.Provides(stem + ".mdl");
        return has;
    }

    /// <summary>P862 — resolve a hull model's mesh, native texture and every
    /// native LODGeo level into the caches WITHOUT drawing, so the first frame
    /// that actually shows that hull does no decode/upload work. Calls exactly
    /// the loaders <see cref="Draw"/> and <see cref="LodLevel"/> call, so a warmed
    /// model is a plain cache hit afterwards; nothing here is evicted (the
    /// caches live for the match).</summary>
    /// <param name="modelStem">The hull's <c>DataHullTypeIGC.ModelName</c>.</param>
    /// <param name="hullTextureName">The hull's texture-name override (usually
    /// empty — the model's own texture namespace is used).</param>
    /// <returns>1 when at least one new resource was created, 0 when everything
    /// was already resident, -1 when the model is missing/undecodable.</returns>
    /// <param name="wanted">The look to load; a ship without that look is warmed as classic.</param>
    public int Warm(string modelStem, string? hullTextureName, ShipLook wanted = ShipLook.Classic)
    {
        if (string.IsNullOrEmpty(modelStem)) return -1;
        int models = _models.Count, textures = _textures.Count, levels = _lodLevels.Count;
        if (MeshFor(modelStem, wanted) is null) return -1;
        var look = LookFor(modelStem, wanted);
#if !SMALLGAME
        _ = SocketsFor(modelStem, look);
#endif
        if (TextureStemFor(modelStem, hullTextureName, look) is { } texStem) TextureFor(texStem, look);
        int count = LodLevelCount(modelStem, look);
        for (int i = 0; i < count; i++) _ = LodLevel(modelStem, i, look);
        return _models.Count > models || _textures.Count > textures || _lodLevels.Count > levels ? 1 : 0;
    }

    /// <summary>The compiled native geometry for a model stem (parsed + built once,
    /// cached), or null when the file is missing/undecodable (logged once → caller
    /// falls back to Meshy then placeholder).</summary>
    public NativeShipGeometry? MeshFor(string modelStem, ShipLook wanted = ShipLook.Classic)
    {
        if (string.IsNullOrEmpty(modelStem)) return null;
        var key = new LookKey(LookFor(modelStem, wanted), modelStem);
        if (_models.TryGetValue(key, out var g)) return g;
        if (_missingModelLogged.Contains(modelStem)) return null;
        try
        {
            if (!_assets.Exists(modelStem + ".mdl"))
            {
                LogMissingModel(modelStem, "not present");
                return null;
            }
            var file = MdlFile.Parse(AssetSources.ReadAllBytes(_assets, modelStem + ".mdl"));
            _parsed[key] = file;
            var geo = NativeShipGeometry.Build(_gd, file.Meshes, NativeShipResolver.LevelsForRadius(modelStem, file));
            _models[key] = geo;
            return geo;
        }
        catch (Exception ex)
        {
            LogMissingModel(modelStem, ex.Message);
            return null;
        }
    }

    /// <summary>The decoded native texture for a texture stem, cached, or null if
    /// unavailable (logged once → caller renders lit-solid, never invisible).</summary>
    public Texture2D? TextureFor(string textureStem) => TextureFor(textureStem, ShipLook.Classic);

    /// <summary>MA-019 — the same in one look. A texture that a remodel shares with the classic look is
    /// loaded once.</summary>
    public Texture2D? TextureFor(string textureStem, ShipLook look)
    {
        if (string.IsNullOrEmpty(textureStem)) return null;
        bool remodelled = look != ShipLook.Classic && _remodel is not null && RemodelHasTexture(textureStem);
        var key = new LookKey(remodelled ? look : ShipLook.Classic, textureStem);
        if (_textures.TryGetValue(key, out var t)) return t;
        if (remodelled && ContentFiles.ComesInPacks) return WaitingSurface.Of(_gd);   // BR1 — it comes with its ship
        if (remodelled) return _textures[key] = LoadTexture(textureStem, _remodel!);   // normally loaded with its ship
        if (_missingTextureLogged.Contains(textureStem)) return null;
        if (!ContentFiles.ArtworkHere(textureStem)) return WaitingSurface.Of(_gd);
        try
        {
            if (!_assets.Exists(textureStem + ".mdl"))
            {
                LogMissingTexture(textureStem, "not present");
                return null;
            }
            return _textures[key] = LoadTexture(textureStem, _assets);
        }
        catch (Exception ex)
        {
            LogMissingTexture(textureStem, ex.Message);
            return null;
        }
    }

    private Texture2D LoadTexture(string textureStem, IAssetSource assets)
    {
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        var mdlTex = NativeStationTexture.Decode(_gd, assets, textureStem);
        var surf = new Texture2D(_gd, mdlTex.Width, mdlTex.Height, true, SurfaceFormat.Color);
        // P862 — upload the decoder's RGBA bytes straight (SurfaceFormat.Color IS
        // RGBA8, and the decoder already writes alpha 255 for every texel). The
        // old Color[] staging cost a 16.7 MB array plus a 4.2M-iteration loop per
        // 2048² texture — ~33 MB of garbage per texture, and a cold sector loads
        // several in one frame (the P862 transit hitch).
        surf.SetData(mdlTex.Rgba);
        var levels = SmallerLevels(mdlTex);
        for (int i = 0; i < levels.Length; i++) surf.SetData(i + 1, null, levels[i], 0, levels[i].Length);
        AssetLoadLog.Note("ship texture", textureStem, System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds,
            $"{mdlTex.Width}x{mdlTex.Height}");
        return surf;
    }

    /// <summary>The radius a ship's model is scaled by, native <c>m_radiusMesh</c>
    /// (<see cref="NativeShipGeometry.MaxVertexRadius"/>), always the classic model's; 0 when unknown.</summary>
    public float MeshRadius(string modelStem)
        => MeshFor(modelStem) is { } g ? g.MaxVertexRadius : 0f;

    /// <summary>P628 — the number of native <c>LODGeo</c> detail levels a model
    /// carries (0 when the .mdl has no LODGeo or is undecodable). Each is a
    /// lower-triangle-count detail variant chosen by projected screen size —
    /// see <see cref="ShipLod.NativeLodLevelFor"/>.</summary>
    public int LodLevelCount(string modelStem, ShipLook wanted = ShipLook.Classic)
    {
        if (MeshFor(modelStem, wanted) is null) return 0;
        return _parsed.TryGetValue(new(LookFor(modelStem, wanted), modelStem), out var mdl) ? mdl.LodLevels.Count : 0;
    }

    /// <summary>P628 — the baked LODGeo pixel-radius thresholds for a model in
    /// the order <see cref="ShipLod.NativeLodLevelFor"/> expects: <b>descending</b>
    /// (finest level's threshold first), i.e. the same order native's
    /// <c>LODGeoImpl::AddGeo</c> sorts its <c>m_radii</c> (geometry.cpp:1667-1713)
    /// before <c>Render</c> walks them. Empty when the model has none.</summary>
    public IReadOnlyList<float> LodPixelRadii(string modelStem, ShipLook wanted = ShipLook.Classic)
    {
        var key = new LookKey(LookFor(modelStem, wanted), modelStem);
        var o = DescendingOrder(key);
        if (o.Length == 0) return Array.Empty<float>();
        var f = _parsed[key];
        var r = new float[o.Length];
        for (int i = 0; i < o.Length; i++) r[i] = f.LodLevels[o[i]].PixelRadius;
        return r;
    }

    /// <summary>P628 — the compiled geometry for the LODGeo level at index
    /// <paramref name="index"/> in descending-pixel-radius order (0 = the first
    /// reduced-detail level, i.e. used first as the ship shrinks). Returns null
    /// when the model has no such level or is undecodable. Built+cached on first
    /// access so models without LOD never allocate level buffers.</summary>
    public NativeShipGeometry? LodLevel(string modelStem, int index, ShipLook wanted = ShipLook.Classic)
    {
        var key = new LookKey(LookFor(modelStem, wanted), modelStem);
        var o = DescendingOrder(key);
        if (index < 0 || index >= o.Length) return null;
        if (MeshFor(modelStem) is null) return null;
        var levels = BuildLevels(key);
        return levels[o[index]];
    }

    /// <summary>P628 — file indexes of a model's LODGeo levels in descending
    /// pixel-radius order (native's m_radii sort order).</summary>
    private int[] DescendingOrder(LookKey key)
    {
        if (_lodDesc.TryGetValue(key, out var o)) return o;
        if (!_parsed.TryGetValue(key, out var mdl)) return Array.Empty<int>();
        var idx = Enumerable.Range(0, mdl.LodLevels.Count).ToArray();
        Array.Sort(idx, (a, b) => mdl.LodLevels[b].PixelRadius.CompareTo(mdl.LodLevels[a].PixelRadius));
        _lodDesc[key] = idx;
        return idx;
    }

    /// <summary>P628 — the compiled per-file-order level geometries, built once
    /// (a broken level becomes null → caller falls back to the base mesh).</summary>
    private List<NativeShipGeometry> BuildLevels(LookKey key)
    {
        if (_lodLevels.TryGetValue(key, out var list)) return list;
        var mdl = _parsed[key];
        list = new List<NativeShipGeometry>(mdl.LodLevels.Count);
        foreach (var lev in mdl.LodLevels)
        {
            try { list.Add(NativeShipGeometry.Build(_gd,
                key.Look == ShipLook.Classic ? NativeShipResolver.FittedLevel(key.Stem, mdl, lev) : lev.Meshes)); }
            catch { list.Add(null!); }
        }
        _lodLevels[key] = list;
        return list;
    }

    /// <summary>
    /// P569 — the per-axis half-extents (the shield-ellipse proxy) of a model's
    /// native mesh, or null when the model is undecodable. Fed to the
    /// shield-flare cap math as the struck ship's <c>ellipse</c> — the client's
    /// faithful stand-in for native's hull hit-test
    /// <c>GetEllipseEquation()</c> (<c>shieldIGC.cpp:171</c>); see
    /// <see cref="NativeShipResolver.MergedExtents"/>.
    /// </summary>
    public Vector3? ShieldEllipse(string modelStem)
    {
        if (MeshFor(modelStem) is null) return null;
        if (!_parsed.TryGetValue(new(ShipLook.Classic, modelStem), out var mdl)) return null;
        return NativeShipResolver.MergedExtents(mdl.Meshes);
    }

    /// <summary>P566 — the native hardpoint <c>FrameData</c> points of a model
    /// (engine nozzles / weapon mounts / attach points), parsed from its <c>.mdl</c>
    /// (<see cref="MdlFile.Frames"/>), or null when the model is undecodable. Exposed
    /// so engine-trail / nozzle-glow emitters can anchor at the REAL nozzle points the
    /// artist authored instead of the client's guessed aft-centre.</summary>
    public IReadOnlyList<MdlFrame>? FramesFor(string modelStem)
    {
        if (MeshFor(modelStem) is null) return null;
        return _parsed.TryGetValue(new(ShipLook.Classic, modelStem), out var mdl) ? mdl.Frames : null;
    }

    /// <summary>NL1 — the model's own lights (native <c>FindMember("lights")</c>, thinggeo.cpp:993); empty when it has none. A
    /// remodel keeps the lights of the native model it replaces.</summary>
    public IReadOnlyList<MdlLight> LightsFor(string modelStem)
        => MeshFor(modelStem) is not null && _parsed.TryGetValue(new(ShipLook.Classic, modelStem), out var mdl) ? mdl.Lights : [];

    /// <summary>EG1 — the seats of the lit half spheres on the model that is drawn (<see cref="EngineSockets"/>). A remodel's are
    /// measured while it is prepared; the classic model's in the background too, from the first time it is warmed or asked for.
    /// Null until they are there: up to a fifth of a second for the largest models.</summary>
    public IReadOnlyList<EngineSocket>? SocketsFor(string modelStem, ShipLook wanted)
    {
        var key = new LookKey(LookFor(modelStem, wanted), modelStem);
        if (_sockets.TryGetValue(key, out var sockets)) return sockets;
        if (key.Look != ShipLook.Classic) return SocketsFor(modelStem, ShipLook.Classic);
        if (!HostPlatform.HasThreads) return _sockets[key] = [];   // BR1 — in a page the game would stand still for it, 1.4 s for one ship
        if (!_measuring.TryGetValue(key, out var work))
        {
            if (MeshFor(modelStem) is null || !_parsed.TryGetValue(key, out var mdl)) return null;
            _measuring[key] = Task.Run(() => EngineSockets.Measure(mdl));
            return null;
        }
        if (!work.IsCompleted) return null;
        _measuring.Remove(key);
        return _sockets[key] = work.IsCompletedSuccessfully ? work.Result : [];
    }
    private readonly Dictionary<LookKey, Task<IReadOnlyList<EngineSocket>>> _measuring = new();
    private readonly Dictionary<LookKey, IReadOnlyList<EngineSocket>> _sockets = new();

    /// <summary>EG1 — <see cref="ExhaustsFor"/> with every flame moved onto the seat of its engine's half sphere.</summary>
    public IReadOnlyList<ExhaustPort> SeatedExhaustsFor(string modelStem, ShipLook wanted)
    {
        var key = new LookKey(LookFor(modelStem, wanted), modelStem);
        if (_seated.TryGetValue(key, out var seated)) return seated;
        var ports = ExhaustsFor(modelStem, wanted);
        if (ports.Count == 0 || SocketsFor(modelStem, wanted) is not { } sockets) return ports;
        return _seated[key] = EngineSockets.Seated(ports, sockets);
    }
    private readonly Dictionary<LookKey, IReadOnlyList<ExhaustPort>> _seated = new();

    /// <summary>BP1 — where the booster's exhaust leaves the model that is drawn (<see cref="ShipExhaust.Measure"/>), measured once
    /// for each look. A remodel without any engine frame uses the classic model's; empty when that has none either.</summary>
    public IReadOnlyList<ExhaustPort> ExhaustsFor(string modelStem, ShipLook wanted)
    {
        var key = new LookKey(LookFor(modelStem, wanted), modelStem);
        if (_exhausts.TryGetValue(key, out var ports)) return ports;
        if (MeshFor(modelStem, wanted) is null || !_parsed.TryGetValue(key, out var mdl)) return [];
        ports = ShipExhaust.Measure(mdl.Meshes, mdl.Frames);
        if (ports.Count == 0 && key.Look != ShipLook.Classic) ports = ExhaustsFor(modelStem, ShipLook.Classic);
        return _exhausts[key] = ports;
    }
    private readonly Dictionary<LookKey, IReadOnlyList<ExhaustPort>> _exhausts = new();

    /// <summary>FX3 — how far in front of its middle the drawn model ends on the ship's own axis, in model units: the place
    /// where a mining beam leaves the hull. Measured once for each look on the mesh that is drawn; 0 when unknown.</summary>
    public float NoseOf(string modelStem, ShipLook wanted)
    {
        var key = new LookKey(LookFor(modelStem, wanted), modelStem);
        if (_noses.TryGetValue(key, out float nose)) return nose;
        if (MeshFor(modelStem, wanted) is null || !_parsed.TryGetValue(key, out var mdl)) return 0f;
        return _noses[key] = ShipNose.Measure(mdl.Meshes);
    }
    private readonly Dictionary<LookKey, float> _noses = new();

    /// <summary>HH1 — the parts of the model that is drawn in this look, in the file's units; null when it is undecodable.</summary>
    public IReadOnlyList<MdlMesh>? MeshesOf(string modelStem, ShipLook wanted)
        => MeshFor(modelStem, wanted) is not null && _parsed.TryGetValue(new(LookFor(modelStem, wanted), modelStem), out var mdl) ? mdl.Meshes : null;

    /// <summary>RM1 — how to read those parts again when only the graphics card has them; null when they are in memory.</summary>
    public Func<IReadOnlyList<MdlMesh>>? MeshReader(string modelStem, ShipLook wanted)
    {
        if (LookFor(modelStem, wanted) != ShipLook.Remodelled || MeshesOf(modelStem, wanted) is not { } parts || parts.Any(p => p.VertexCount > 0)) return null;
        var remodel = _remodel!;
        return () => MdlFile.Parse(AssetSources.ReadAllBytes(remodel, modelStem + ".mdl")).Meshes;
    }

    /// <summary>
    /// The native texture STEM for a hull's model, resolved from the model's own
    /// imported texture namespace(s) — see <see cref="NativeShipResolver.ResolveTextureStem"/>.
    /// Returns null when the model is undecodable or has no resolvable texture unit →
    /// caller renders lit-solid. <paramref name="hullTextureName"/> is the hull's
    /// <c>TextureName</c> override (may be null).
    /// </summary>
    public string? TextureStemFor(string modelStem, string? hullTextureName, ShipLook wanted = ShipLook.Classic)
    {
        if (MeshFor(modelStem, wanted) is null) return null;   // undecodable → no texture either
        var look = LookFor(modelStem, wanted);
        if (!_parsed.TryGetValue(new(look, modelStem), out var mdl)) return null;
        var assets = look == ShipLook.Classic ? _assets : _remodel!;
        // A hull's own texture override is painted for the classic mesh. On a remodel with its own
        // texture it applies only when the pack has a version of it.
        if (look != ShipLook.Classic && hullTextureName is not null && !RemodelHasTexture(hullTextureName.Trim())
            && mdl.Namespaces.Any(RemodelHasTexture)) hullTextureName = null;
        // fileExists operates on the bare texture STEM (e.g. "fig05bmp"); the
        // asset source wants the full relative path "fig05bmp.mdl".
        return NativeShipResolver.ResolveTextureStem(mdl, hullTextureName, modelStem, stem => assets.Exists(stem + ".mdl"));
    }

    /// <summary>P800 — the sector lighting with its ambient component lifted to
    /// <see cref="ShipRenderer.ShipAmbientFloor"/> (componentwise Max, so only
    /// sub-floor ambients change). The native ship path now shares the floor the
    /// Meshy and HD paths already apply; see the class doc for the native cite.</summary>
    internal static SectorLighting WithShipAmbientFloor(SectorLighting l)
    {
        var a = Sky.HullLight.ShipAmbient(l);
        return l with { Ambient = new Allegiance.Core.Collision.Vector3(a.X, a.Y, a.Z) };
    }

    private void LogMissingModel(string stem, string why)
    {
        if (_missingModelLogged.Add(stem))
            Console.WriteLine($"[monogame] native ship model '{stem}.mdl' unavailable ({why}) — falling back to Meshy/placeholder");
    }

    private void LogMissingTexture(string stem, string why)
    {
        if (_missingTextureLogged.Add(stem))
            Console.WriteLine($"[monogame] native ship texture '{stem}.mdl' unavailable ({why}) — rendering lit-solid");
    }

    /// <summary>
    /// Draw a native ship mesh. <paramref name="world"/> is the caller's camera-
    /// relative world matrix (PoseConverter orientation · translation, the same one
    /// the Meshy path passes <see cref="ShipRenderer.Draw"/>). The native flip and
    /// uniform <paramref name="nativeScale"/> are folded in before it. <paramref name="opacity"/>
    /// in (0,1] alpha-blends the whole hull (a cloaked native ship renders
    /// translucent, back faces still culled so it never self-occludes into holes).
    /// </summary>
    public void Draw(NativeShipGeometry geo, Texture2D? texture, Matrix world,
        Matrix view, Matrix projection, float opacity, float nativeScale, SectorLighting? lighting,
        string? modelStem = null, string? textureStem = null, bool? hdOverride = null, HullWearLook wear = default,
        ShipLook wanted = ShipLook.Classic)
    {
        bool remodelled = modelStem is not null && LookFor(modelStem, wanted) == ShipLook.Remodelled;
        bool translucent = opacity < 0.999f;
        var gd = _gd;
        gd.BlendState = translucent ? BlendState.AlphaBlend : BlendState.Opaque;
        // P564 — a translucent (cloaked) hull must NOT write depth: with depth-write
        // ON, the hull's own far-side faces lose the test against the already-written
        // near side, so the ship shows holes ("some parts of the mesh are kind of
        // transparent or invisible") instead of a uniform fade. Matching native's
        // translucent-object handling (fade/alpha with depth-write off), a cloaked
        // native ship fades as a whole. Opaque ships keep depth-write on (depth
        // occlusion still correct).
        gd.DepthStencilState = translucent
            ? DepthStencilState.DepthRead
            : DepthStencilState.Default;
        gd.RasterizerState = _cullCcw;
        gd.SamplerStates[0] = SamplerState.LinearClamp;

        var local = NoseFlip * Matrix.CreateScale(nativeScale) * world;

        _effect.World = local;
        _effect.View = view;
        _effect.Projection = projection;
        if (lighting is { } lp)
        {
            // P800 — ambient floor lift, shared with the Meshy path
            // (ShipRenderer.ShipAmbientFloor) and the HD/PBR path
            // (HdMaterialRenderer.cs:130). Componentwise Max: normally-painted
            // hulls (albedo ≫ floor) are untouched; the darkest native art
            // (stealth bomber sbbmp, measured avg RGB (13,7,4)) stops
            // disappearing under the 0.25 bidirectional ambient.
            SectorLightingEffect.Apply(_effect, WithShipAmbientFloor(lp));
        }
        else
        {
            _effect.EnableDefaultLighting();
            _effect.AmbientLightColor = new Vector3(0.32f, 0.34f, 0.36f);
        }
        _effect.Texture = texture;
        _effect.TextureEnabled = texture is not null;
        _effect.Alpha = translucent ? opacity : 1f;

        // HD-5 — the pack participation mode. Normally the ship follows the shared
        // HdMaterialRenderer.Mode (the single global setting every renderer obeys).
        // The inspector HD-compare override forces HD on (respecting the lighting
        // choice) or forces native off, regardless of the texture gate.
        var drawMode = hdOverride switch
        {
            false => HdDrawMode.Off,
            true => HdPbrEnabled ? HdDrawMode.Pbr : HdDrawMode.Classic,
            _ => _hd.Mode,
        };
        geo.Materials.Draw(gd, _hd, modelStem, textureStem,
            texture, remodelled ? _remodelTextureFor : _textureFor, _effect, geo.Vertices, geo.Indices, local, view, projection,
            opacity, lighting, drawMode, wear, remodelled ? _remodelHd : null);

        if (translucent)
            gd.BlendState = BlendState.Opaque;
    }

    /// <summary>P566 — depth-only pass for soft-particle intersections, using the
    /// same native flip+scale+world transform as <see cref="Draw"/> and the same
    /// CullCounterClockwise winding fix. The caller owns <paramref name="depthEffect"/>.</summary>
    public void DrawDepth(NativeShipGeometry geo, Matrix world, Matrix view, Matrix projection,
        float nativeScale, Effect depthEffect, float near, float far, bool trueDepth = false,
        string? modelStem = null)
    {
        var gd = _gd;
        gd.BlendState = BlendState.Opaque;
        gd.DepthStencilState = DepthStencilState.Default;
        gd.RasterizerState = _cullCcw;
        var m = NoseFlip * Matrix.CreateScale(nativeScale) * world;
        depthEffect.Parameters["WorldView"].SetValue(LinearDepth.DepthWorldView(m * view, trueDepth));
        depthEffect.Parameters["WorldViewProj"].SetValue(m * view * projection);
        depthEffect.Parameters["Near"].SetValue(near);
        depthEffect.Parameters["InvRange"].SetValue(LinearDepth.InvRange(near, far));
        depthEffect.CurrentTechnique.Passes[0].Apply();
#if !SMALLGAME
        if (_hd.LookPacks?.DrawDepth(modelStem, m, view, projection) == true) return;   // MA-047
#endif
        gd.SetVertexBuffer(geo.Vertices);
        gd.Indices = geo.Indices;
        gd.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, geo.TriangleCount);
    }

    /// <summary>A compiled native ship model: one vertex/index buffer across all
    /// meshes (vertex offsets carried into the index stream), with per-vertex
    /// position/normal/texcoord and the WINDING CORRECTED indices
    /// (<see cref="NativeShipResolver.CorrectWinding"/>).</summary>
    public sealed class NativeShipGeometry : IDisposable
    {
        public NativeMaterialParts Materials { get; private init; } = null!;
        public required VertexBuffer Vertices { get; init; }
        public required IndexBuffer Indices { get; init; }
        public required int TriangleCount { get; init; }
        private VertexBuffer? _pbrVertices;
        private IReadOnlyList<MdlMesh> _source = [];
        /// <summary>Every buffer made so far, the HD ones included.</summary>
        public long GpuBytes => (Materials.Shares(Vertices) ? 0 : Size(Vertices)) + Size(_pbrVertices) + Materials.GpuBytes + (long)Indices.IndexCount * sizeof(uint);
        internal static long Size(VertexBuffer? buffer) => buffer is null ? 0 : (long)buffer.VertexCount * buffer.VertexDeclaration.VertexStride;
        public VertexBuffer PbrVertices(GraphicsDevice gd)
        {
            if (_pbrVertices is not null) return _pbrVertices;
            Merge(_source, out var verts, out var indices);
            var pbr = PbrVertex.Build(verts, indices);
            _pbrVertices = new VertexBuffer(gd, typeof(PbrVertex), pbr.Length, BufferUsage.WriteOnly);
            _pbrVertices.SetData(pbr);
            return _pbrVertices;
        }

        /// <summary>Merged-bounding-sphere radius of the raw native mesh, for audits and proof tools. It is not native's
        /// <c>m_radiusMesh</c>, so nothing is drawn with it: ships use <see cref="ScaleForLength"/>, asteroids
        /// <see cref="ScaleForRadius"/>.</summary>
        public required float MeshRadius { get; init; }

        /// <summary>HUD-21b — native <c>m_radiusMesh</c>: the maximum vertex
        /// distance from the model origin, computed ONCE here at load
        /// (<see cref="NativeShipResolver.MaxVertexRadius"/>,
        /// <c>engine/geometry.cpp:408-418</c>, <c>effect/thinggeo.cpp:1053</c>).
        /// The target-pane preview normalises by this so the farthest vertex
        /// lands on radius 1 (<c>thinggeo.cpp:373-381</c>), and ships are drawn with it
        /// (<see cref="ScaleForLength"/>).</summary>
        public required float MaxVertexRadius { get; init; }

        /// <summary>SZ1 — the scale a ship of this model is drawn at, native's <c>m_scale</c>: its farthest vertex
        /// lies at half the hull's length (<c>effect/thinggeo.cpp:1053,1187</c>, <c>Igc/shipIGC.cpp:1419</c>).
        /// Ask the classic model, also when a remodel is drawn.</summary>
        public float ScaleForLength(float hullLength) => NativeShipResolver.NativeScaleForLength(hullLength, MaxVertexRadius);

        /// <summary>RZ1 — the scale an asteroid of this model is drawn at, native's <c>m_scale</c>: its farthest vertex, levels
        /// of detail included, lies at the rock's radius (<c>effect/thinggeo.cpp:1053,1187</c>, <c>Igc/asteroidigc.cpp:39</c>).
        /// Ask the classic model, also when a remodel is drawn.</summary>
        public float ScaleForRadius(float radius) => NativeAsteroidResolver.ScaleForRadius(radius, MaxVertexRadius);

        /// <param name="lods">The file's LOD levels (optional): native
        /// <c>m_radiusMesh</c> is the max over the whole LODGeo, so they feed
        /// <see cref="MaxVertexRadius"/> only (the buffers stay the base mesh).</param>
        public static NativeShipGeometry Build(GraphicsDevice gd, IReadOnlyList<MdlMesh> meshes,
            IReadOnlyList<MdlLodLevel>? lods = null)
        {
            Merge(meshes, out var verts, out var indices);
            var vbuf = new VertexBuffer(gd, typeof(VertexPositionNormalTexture), verts.Length, BufferUsage.WriteOnly);
            vbuf.SetData(verts);
            var ibuf = new IndexBuffer(gd, IndexElementSize.ThirtyTwoBits, indices.Length, BufferUsage.WriteOnly);
            ibuf.SetData(indices);
            return new NativeShipGeometry
            {
                _source = meshes,
                Materials = new(meshes, verts, indices),
                Vertices = vbuf,
                Indices = ibuf,
                TriangleCount = indices.Length / 3,
                MeshRadius = NativeShipResolver.MergedRadius(meshes),
                MaxVertexRadius = NativeShipResolver.MaxVertexRadius(meshes, lods),
            };
        }

        /// <summary>MA-020 — a ship whose buffers were filled slice by slice. It keeps no copy in main memory.</summary>
        internal static NativeShipGeometry Uploaded(VertexBuffer vertices, IndexBuffer indices, NativeMaterialParts materials,
            float meshRadius, float maxVertexRadius) => new()
        {
            Materials = materials, Vertices = vertices, Indices = indices, TriangleCount = indices.IndexCount / 3,
            MeshRadius = meshRadius, MaxVertexRadius = maxVertexRadius,
        };

        internal static void Merge(IReadOnlyList<MdlMesh> meshes,
            out VertexPositionNormalTexture[] verts, out uint[] indices)
        {
            int vertexTotal = 0, indexTotal = 0;
            foreach (var m in meshes) { vertexTotal += m.VertexCount; indexTotal += m.Indices.Length; }
            if (vertexTotal == 0 || indexTotal == 0)
                throw new InvalidDataException("native ship model has no geometry");

            verts = new VertexPositionNormalTexture[vertexTotal];
            indices = new uint[indexTotal];
            int vc = 0, ic = 0;
            foreach (var m in meshes)
            {
                int vb = vc;
                for (int v = 0; v < m.VertexCount; v++)
                    verts[vc++] = new VertexPositionNormalTexture(
                        new Vector3(m.Positions[3 * v], m.Positions[3 * v + 1], m.Positions[3 * v + 2]),
                        new Vector3(m.Normals[3 * v], m.Normals[3 * v + 1], m.Normals[3 * v + 2]),
                        new Vector2(m.TexCoords[2 * v], m.TexCoords[2 * v + 1]));
                // P570 — ship the RAW native winding so CullCounterClockwiseFace
                // keeps the outside under MonoGame's PERSPECTIVE projection (the
                // real game + hangar preview). See NativeShipResolver.RenderIndices
                // for why P566's reversal was inside-out in the real game.
                var renderIdx = NativeShipResolver.RenderIndices(m.Indices);
                for (int i = 0; i < renderIdx.Length; i++)
                    indices[ic++] = (uint)(renderIdx[i] + vb);
            }
        }

        public void Dispose()
        {
            _pbrVertices?.Dispose();
            Materials.Dispose();
            Vertices.Dispose();
            Indices.Dispose();
        }
    }

    public void Dispose()
    {
        CancelLooks();
        foreach (var g in _models.Values) g.Dispose();
        foreach (var list in _lodLevels.Values)
            foreach (var g in list) g?.Dispose();
        foreach (var t in _textures.Values) t.Dispose();
        if (_ownsHd) _hd.Dispose();
        _effect.Dispose();
        _cullCcw.Dispose();
    }
}
