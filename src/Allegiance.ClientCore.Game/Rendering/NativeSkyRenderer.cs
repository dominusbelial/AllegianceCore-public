using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.ClientCore.MonoGame.Assets;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// The native per-sector sky (P576-A): the <b>seeded star field</b>, the
/// <b>environment dome</b> (globe sky-dome mesh + nebula texture) and the
/// <b>planet poster</b>, each per-cluster, drawn camera-centred at infinity —
/// depth-write off, behind everything, exactly as native composites them on a
/// cluster change (<c>WinTrek/WinTrek.cpp:3622-3640</c> →
/// <c>SetCluster</c>: environment <c>SetGeo</c>, stars <c>SetCount(seed,nStars)</c>,
/// posters via the cluster site).
///
/// Source rules ported (cited in docs/reports/P576_SECTOR_SKY_AND_ALEPH_GLIMPSE.md):
/// <list type="bullet">
/// <item>Stars: <c>StarImage::SetCount</c> (<c>effect/starimage.cpp:32-53</c>) +
/// <c>Vector::RandomDirection</c> (<c>zlib/vector.cpp:37-46</c>) + MSVC
/// <c>rand()</c> (so the field is byte-identical to native), drawn at infinity.</item>
/// <item>Environment dome: <c>clusterIGC.cpp:41-42</c> picks
/// <c>SetEnvironmentGeo(posterName)</c> = <c>globeN</c> sky dome; the dome is a
/// full sphere (radius 7500 for globe1-9, radius 5 for globe10) textured with
/// <c>environmentNbmp</c>, rendered <c>ShadeModeCopy</c> (<c>efgeo.cpp:1029-1052</c>)
/// i.e. unlit; the near-black surround is colour-keyed transparent so the
/// nebula's black reveals the stars beneath (colour-key, modeler.cpp:726 /
/// device3d colorkey path).</item>
/// <item>Planet: <c>clusterIGC.cpp:44-57</c> direction + radius via
/// <c>AddPoster</c> → <c>PosterImage::AddPoster</c> (<c>trekigc.cpp:243-248</c>,
/// <c>efimage.cpp:515-563</c>): a billboarded square at the planet's direction,
/// sized by <c>planetRadius</c>, textured with the planet texture.</item>
/// </list>
/// </summary>
public sealed class NativeSkyRenderer : ISkyRenderer, IDisposable
{
    /// <summary>World radius the star points sit on — just inside the globe
    /// dome's 7500 shell so stars read behind the nebula (native draws stars
    /// before the environment).</summary>
    private const float StarRadius = 7000f;

    private SimStarLayer? _simStars;
    private DataClusterIGC _spaceCluster;
    private readonly SkyEffect _effect;
    private readonly GraphicsDevice _gd;
    private readonly IAssetSource _assets;
    private readonly Dictionary<string, Texture2D> _textures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SkyDome> _domes = new(StringComparer.OrdinalIgnoreCase);
    private readonly AssetMissCache _missing;

    private SpaceStarRenderer? _nativeTails;
    private VertexStar[] _tailStars = [];
    private readonly LensFlareRenderer _simSun;
    /// <summary>The original's own sun flare (WinTrek.cpp:2714, 3218: on by default), when the sim glare is off.</summary>
    public bool SunFlare { get; init; }
    private VertexPositionColor[] _stars = [];
    private uint _starSeed;
    private short _nStars = -1;
#if KNI
    /// <summary>P1073 — expanded one-pixel line dots; the KNI WebGL backend has no
    /// <c>PrimitiveType.PointList</c> (ConcreteGraphicsContext.PrimitiveTypeGL).</summary>
    private VertexPositionColor[] _starDots = [];
#endif

    private SkyDome? _activeDome;
    private string? _activePoster;
    private Texture2D? _activeEnvTexture;
    private long _textureRevision;

    // P588 — the native planet poster, shared with the black/HD tiers so all
    // three draw the identical native alien planet billboard.
    private readonly PlanetPoster _planet;
#if !SMALLGAME
    internal PlanetPoster Planet => _planet;
#endif

    public NativeSkyRenderer(GraphicsDevice gd, IAssetSource assets)
    {
        _gd = gd;
        _effect = new(gd);
        _simSun = new LensFlareRenderer(gd, assets);
        _assets = assets;
        _missing = new(assets);
        _planet = new PlanetPoster(gd, assets);
    }

    /// <summary>
    /// A decoded globe sky dome: mesh (positions + texcoords + indices) rebuilt
    /// as a <c>VertexPositionColorTexture</c> user-primitive array (the same
    /// vertex/draw path the planet uses and that provably renders).
    /// </summary>
    private sealed class SkyDome
    {
        public required VertexPositionColorTexture[] Vertices;
        public required short[] Indices;
        public required int VertexCount;
        public required int PrimitiveCount;
        /// <summary>The native dome radius (globe1-9: 7500; globe10: 5).</summary>
        public required float Radius;
    }

    /// <summary>P862 — decode a planet poster texture into this tier's cache
    /// WITHOUT drawing (the sector asset warm-up). Same loader <see cref="SetCluster"/>
    /// uses. Returns 1 when created now, 0 when already resident, -1 when unavailable.</summary>
    public int WarmPlanet(string planetName) => _planet.Warm(planetName);

#if !SMALLGAME
    /// <summary>The large pictures of a sector and where this sky keeps them.</summary>
    internal IEnumerable<(string Stem, Dictionary<string, Texture2D> Cache)> PicturesOf(DataClusterIGC cluster)
    {
        if (EnvironmentStem(cluster.PosterName) is { } nebula) yield return (nebula, _textures);
        if (!string.IsNullOrEmpty(cluster.PlanetName)) yield return (cluster.PlanetName, _planet.Pictures);
    }
#endif

    /// <summary>P862 — how many planet poster textures this tier has resident.</summary>
    public int LoadedPlanetTextures => _planet.LoadedTextureCount;

    /// <summary>
    /// Switch the sky to a new cluster's data (called on sector change / warp
    /// transit). Asset decode is cached per poster/planet name; the star field
    /// is regenerated only when the (seed, nStars) pair changes.
    /// </summary>
    public void SetCluster(DataClusterIGC cluster)
    {
        if (_assets is IResidentTextureSource resident && _textureRevision != resident.TextureRevision)
        { _textureRevision = resident.TextureRevision; _activePoster = null; }
        _spaceCluster = cluster;
        _simSun.SetLightDirection(SimGlare.TowardLight(cluster));
        if (cluster.StarSeed != _starSeed || cluster.Stars != _nStars)
        {
            var stars = NativeSkyMath.GenerateStars(cluster.StarSeed, cluster.Stars);
            _stars = new VertexPositionColor[stars.Length];
            _tailStars = new VertexStar[stars.Length];
            for (int i = 0; i < stars.Length; i++)
            {
                var star = stars[i];
                byte b = (byte)(Math.Clamp(star.Brightness, 0f, 1f) * 255f);
                var color = new Color(b, b, b);
                _stars[i] = new(NativeSkyPlacement.StarShellPosition(star, StarRadius, Vector3.Zero), color);
                _tailStars[i] = new(new Vector3(star.DirX, star.DirY, star.DirZ), color);
            }
            _starSeed = cluster.StarSeed;
            _nStars = cluster.Stars;
        }

        // Environment dome: posterName -> globeN.mdl dome + environmentNbmp.mdl.
        var poster = cluster.PosterName;
        if (!string.IsNullOrEmpty(poster) && !string.Equals(poster, _activePoster, StringComparison.OrdinalIgnoreCase))
        {
            _activeDome = DomeFor(poster);
            _activeEnvTexture = EnvTextureFor(poster);
            _activePoster = poster;
        }
        else if (string.IsNullOrEmpty(poster))
        {
            // P862b — a sector that declares NO poster has no environment dome
            // (native: clusterIGC.cpp:41-42 calls SetEnvironmentGeo(posterName) and
            // an empty name sets none). Clearing here matters because one renderer
            // is now shared by the current sector and the aleph glimpse's
            // destinations: without this, glimpsing a poster-less sector would keep
            // drawing the previous sector's nebula.
            _activeDome = null;
            _activeEnvTexture = null;
            _activePoster = null;
        }

        // Planet poster.
        _planet.SetCluster(cluster);
    }

    /// <summary>
    /// Draw the native sky behind everything. Call once per frame with the
    /// flight camera, before any opaque scene geometry. Render states are pinned
    /// (P568 lesson): depth off, additive for stars, alpha-blend (premultiplied)
    /// for the colorkeyed dome and planet.
    /// </summary>
    public void Draw(Matrix view, Matrix projection, Vector3 cameraEye, SpaceVisualFrame frame = default)
    {
        if (_stars.Length == 0 && _activeDome is null && !_planet.HasPlanet && !frame.SimGlare && !SunFlare)
        {
            // Nothing to draw (no cluster yet) — leave the caller's clear colour.
            return;
        }

        // P576b — the sky's OWN projection: the scene camera's far plane
        // (6000, ExternalCameras.cs:45) is nearer than the native dome's 7500
        // shell, so using it would far-clip the sky. The sky has no parallax,
        // so it is re-projected with a large far (80000) and near = 1 keeping
        // the dome/stars inside [near, far]; FOV/aspect are recovered from the
        // incoming projection so the sky still aligns with the scene.
        var skyProj = NativeSkyPlacement.SkyProjection(projection);

        var gd = _gd;
        var prevDepth = gd.DepthStencilState;
        var prevBlend = gd.BlendState;
        var prevRaster = gd.RasterizerState;
        var prevSampler = gd.SamplerStates[0];

        try
        {
            gd.DepthStencilState = DepthStencilState.None;   // backdrop: no depth at all
            // CullNone: the globe dome is a full sphere seen from INSIDE, so its
            // winding (CW outward-facing) would otherwise be back-face culled and
            // the nebula would vanish (cf. P570's native inside-out winding note).
            gd.RasterizerState = RasterizerState.CullNone;

            // 1) Stars — additive points on a shell at StarRadius (native draws
            //    them at infinity; we place them just inside the dome). Drawn
            //    first so the dome's colorkeyed black reveals them.
            if (frame.SimStars)
            {
                _simStars ??= new SimStarLayer(gd);
                _simStars.SetCluster(_spaceCluster);
                _simStars.Draw(view, skyProj, frame);
            }
            else if (_stars.Length > 0)
            {
                DrawStars(view, skyProj);
                if (frame.Streaks || _nativeTails is not null)
                    (_nativeTails ??= new SpaceStarRenderer(gd)).Draw(_tailStars, view, skyProj, frame, drawPoints: false);
            }

            // 2) Environment dome — unlit, colorkeyed-nebula texture (copy mode).
            if (_activeDome is not null && _activeEnvTexture is not null)
                DrawDome(view, skyProj, cameraEye);

            // 3) Planet poster — billboarded square at the planet direction
            //    (shared PlanetPoster, camera-relative).
            _planet.Draw(view, skyProj, cameraEye, StarRadius);
            if (frame.SimGlare || SunFlare) _simSun.Draw(view, skyProj, frame.SimGlare);
        }
        finally
        {
            gd.DepthStencilState = prevDepth;
            gd.BlendState = prevBlend;
            gd.RasterizerState = prevRaster;
            gd.SamplerStates[0] = prevSampler;
        }
    }

    /// <summary>P1073 — a verified pack was promoted; forget cached misses so the
    /// environment dome and planet poster retry on the next SetCluster.</summary>
    public void InvalidateMissingArt()
    {
        _missing.Clear();
        _activePoster = null;
        _activeDome = null;
        _activeEnvTexture = null;
        _planet.InvalidateMissingArt();
    }

    private void DrawStars(Matrix view, Matrix projection)
    {
        var gd = _gd;
        gd.BlendState = BlendState.Additive;

        var effect = _effect.Prepare(null, Vector3.One, view, projection, Matrix.Identity);
        for (int passIndex = 0; passIndex < effect.CurrentTechnique.Passes.Count; passIndex++)
        {
            var pass = effect.CurrentTechnique.Passes[passIndex];
            pass.Apply();
#if KNI
            gd.DrawUserPrimitives(PrimitiveType.LineList, BrowserStarDots.Expand(_stars, ref _starDots), 0, _stars.Length);
#else
            gd.DrawUserPrimitives(PrimitiveType.PointList, _stars, 0, _stars.Length);
#endif
        }
    }

    private void DrawDome(Matrix view, Matrix projection, Vector3 cameraEye)
    {
        var dome = _activeDome!;
        var gd = _gd;
        gd.BlendState = BlendState.AlphaBlend;   // premultiplied colorkeyed texture

        var effect = _effect.Prepare(_activeEnvTexture, Vector3.One, view, projection, NativeSkyPlacement.DomeWorld(cameraEye));
        for (int i = 0; i < effect.CurrentTechnique.Passes.Count; i++)
        {
            effect.CurrentTechnique.Passes[i].Apply();
            gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, dome.Vertices, 0, dome.VertexCount, dome.Indices, 0, dome.PrimitiveCount);
        }
    }

    /// <summary>P862 — resolve a poster's sky dome and its environment texture into
    /// the caches WITHOUT drawing (the sector asset warm-up), so a warp into a
    /// sector whose nebula dome has never been seen does not decode/upload it in
    /// the transit frame. Returns 1 when a new texture was created, 0 when it was
    /// already resident, -1 when the poster has no dome art.</summary>
    public int Warm(string poster)
    {
        if (string.IsNullOrEmpty(poster)) return -1;
        if (!TryPosterIndex(poster, out int n)) return -1;
        string stem = $"environment{n}bmp";
        if (_textures.ContainsKey(stem)) return 0;
        return TextureFor(stem) is null ? -1 : 1;
    }

    /// <summary>LA1 — give back the pictures and domes; the next <see cref="SetCluster"/> reads what it needs again.</summary>
    public void ReleasePictures()
    {
        foreach (var picture in _textures.Values) picture.Dispose();
        _textures.Clear();
        _domes.Clear();
        (_activeDome, _activePoster, _activeEnvTexture) = (null, null, null);
    }

    /// <summary>P862 — how many native sky textures are resident.</summary>
    public int LoadedTextureCount => _textures.Count;

    private SkyDome? DomeFor(string poster)
    {
        if (!TryPosterIndex(poster, out int n)) return null;
        if (_domes.TryGetValue($"globe{n}", out var d)) return d;
        string stem = $"globe{n}";
        if (_missing.Contains(stem)) return null;
        try
        {
            if (!_assets.Exists(stem + ".mdl")) { Missing(stem); return null; }
            var mdl = MdlFile.Parse(AssetSources.ReadAllBytes(_assets, stem + ".mdl"));
            if (mdl.Meshes.Count == 0) { Missing(stem); return null; }
            var mesh = mdl.Meshes[0];
            var verts = new VertexPositionColorTexture[mesh.VertexCount];
            var white = new Color(255, 255, 255, 255);
            for (int i = 0; i < mesh.VertexCount; i++)
            {
                verts[i] = new VertexPositionColorTexture(
                    new Vector3(mesh.Positions[3 * i], mesh.Positions[3 * i + 1], mesh.Positions[3 * i + 2]),
                    white,
                    new Vector2(mesh.TexCoords[2 * i], mesh.TexCoords[2 * i + 1]));
            }
            var shorts = new short[mesh.Indices.Length];
            for (int i = 0; i < mesh.Indices.Length; i++) shorts[i] = (short)mesh.Indices[i];

            float radius = 0f;
            for (int i = 0; i < mesh.VertexCount; i++)
            {
                float l = mesh.Positions[3 * i] * mesh.Positions[3 * i]
                        + mesh.Positions[3 * i + 1] * mesh.Positions[3 * i + 1]
                        + mesh.Positions[3 * i + 2] * mesh.Positions[3 * i + 2];
                if (l > radius) radius = l;
            }
            radius = MathF.Sqrt(radius);

            var dome = new SkyDome
            {
                Vertices = verts,
                Indices = shorts,
                VertexCount = verts.Length,
                PrimitiveCount = mesh.Indices.Length / 3,
                Radius = radius,
            };
            _domes[stem] = dome;
            return dome;
        }
        catch (Exception ex) { Missing(stem, ex.Message); return null; }
    }

    private Texture2D? EnvTextureFor(string poster)
    {
        return EnvironmentStem(poster) is { } stem ? TextureFor(stem) : null;
    }

    /// <summary>The nebula picture of a sector's dome ("globe3" uses "environment3bmp"); null without a dome.</summary>
    internal static string? EnvironmentStem(string? poster)
        => !string.IsNullOrEmpty(poster) && TryPosterIndex(poster, out int n) ? $"environment{n}bmp" : null;

    private Texture2D? TextureFor(string stem)
    {
        if (_assets is IResidentTextureSource resident && resident.TryGetTexture(stem, true, out var prepared)) return prepared;
        if (_textures.TryGetValue(stem, out var t)) return t;
        if (_missing.Contains(stem)) return null;
        try
        {
            if (!_assets.Exists(stem + ".mdl"))
            {
                Missing(stem);
                return null;
            }
            var mdlTex = MdlTextureDecoder.Decode(AssetSources.ReadAllBytes(_assets, stem + ".mdl"), flipVertical: false);
            // Colour-key the black surround (the nebula art sits on a
            // black backing; native keys it transparent via the surface colorkey).
            var rgba = MdlTextureDecoder.ToSkyRgba(mdlTex);
            var surf = new Texture2D(_gd, mdlTex.Width, mdlTex.Height, false, SurfaceFormat.Color);
            // P862 — upload the premultiplied RGBA bytes straight (RGBA8 surface).
            surf.SetData(rgba);
            _textures[stem] = surf;
            return surf;
        }
        catch (Exception ex) { Missing(stem, ex.Message); return null; }
    }

    /// <summary>Extract the numeric index from "globe3" / "globe10" etc.</summary>
    private static bool TryPosterIndex(string poster, out int n)
    {
        n = 0;
        if (string.IsNullOrEmpty(poster)) return false;
        int digits = 0;
        for (int i = 0; i < poster.Length; i++)
            if (char.IsAsciiDigit(poster[i])) digits++;
        if (digits == 0) return false;
        int num = 0;
        for (int i = 0; i < poster.Length; i++)
            if (char.IsAsciiDigit(poster[i])) num = num * 10 + (poster[i] - '0');
        if (num <= 0) return false;
        n = num;
        return true;
    }

    private void Missing(string stem, string? why = null)
    {
        if (_missing.Add(stem))
            Console.WriteLine($"[monogame] native sky asset '{stem}' unavailable{(why is null ? "" : $" ({why})")} — skipping that component");
    }

    public void Dispose()
    {
        _effect.Dispose();
        _simStars?.Dispose(); _nativeTails?.Dispose(); _simSun.Dispose();
        _planet.Dispose();
        foreach (var t in _textures.Values) t.Dispose();
        _textures.Clear();
        _domes.Clear();
    }
}
