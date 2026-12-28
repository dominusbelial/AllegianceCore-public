using System;
using System.Collections.Generic;
using System.IO;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// P593b — draws every live missile with its OWN real parsed native
/// <c>.mdl</c> mesh AND its native texture, closing the lit-solid "white
/// shard" defect that left most missile types as plain grey-white faceted
/// solids in combat.
///
/// <para><b>Why this exists.</b> The pre-P593b <see cref="MissileRenderer"/>
/// (P233) never decoded textures: it rendered a SINGLE shared <c>mis05</c>
/// mesh lit-solid with a fixed grey diffuse — so of the 56 missile types in
/// PCore001, the 45 whose <c>ModelName</c> is not one of the three P287-imported
/// content assets (<c>mis05</c>/<c>mis400</c>/<c>artifact</c>) all rendered as
/// light-grey faceted solids: the "white shards" seen in combat. Native loads
/// every model missile with its own real mesh + texture:
/// <c>CmissileIGC::Initialize</c> calls <c>Load(0, modelName, textureName,
/// iconName, …)</c> (<c>src/Igc/missileigc.cpp:49-51</c>). This renderer ports
/// that — each type's real <c>.mdl</c>, textured with its resolved native
/// texture — the P593 way.</para>
///
/// <para><b>Texture.</b> The texture stem is resolved exactly as native's
/// <c>Load(0, modelName, textureName, …)</c>: an explicit <c>textureName</c>
/// override when meaningful, else the model's OWN imported texture namespace
/// (<c>m_pgeoMesh-&gt;FindTexture()</c>, <c>thinggeo.cpp:1038-1043</c> /
/// <c>xfile.cpp:577</c>) via <see cref="NativeShipResolver.ResolveTextureStem"/>
/// — the P593/P586b rule, never a <c>&lt;modelName&gt;bmp</c> guess.</para>
///
/// <para><b>Orientation.</b> Almost every missile <c>.mdl</c> is authored
/// nose-forward along model +Z (measured across all 20 distinct missile models:
/// longest axis = Z), matching the existing missile path's convention (the
/// caller builds the world transform with <c>mo.Set(-Forward)</c>, mapping model
/// +Z → the missile's real forward). The lone exception measured is
/// <c>mis404</c> (Kinetic Torpedo), whose nose is along +Y; a per-model
/// nose-alignment prerotation brings its nose onto +Z so it also flies
/// nose-first. <see cref="NoseAlignFor"/> computes the longest axis per model.</para>
///
/// <para><b>Winding/culling.</b> Cull-mode none (double-sided), the
/// <see cref="ProjectileModelRenderer"/> convention — the various missile
/// <c>.mdl</c>s wind inconsistently (P234 measured <c>mis05</c> needing CW cull;
/// <c>mis404</c> differs), and a small missile model rendering both faces costs
/// nothing and guarantees no interior hole or inside-out surface for any
/// winding.</para>
/// </summary>
public sealed class NativeMissileRenderer : IDisposable
{
    private readonly GraphicsDevice _gd;
    private readonly Assets.IAssetSource _assets;
    private readonly AssetStemIndex _diskStems;
    private readonly Dictionary<string, ProjectileModelRenderer.Geometry> _models = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, MdlFile> _parsed = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Texture2D> _textures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Matrix> _noseAlign = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IReadOnlyList<SimVec>> _nozzles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, MissileExhaust> _exhausts = new(StringComparer.OrdinalIgnoreCase);
    private readonly AssetMissCache _missingLogged;
    private readonly HdMaterialRenderer _hd;
    private readonly bool _ownsHd;
    private readonly BasicEffect _effect;
    private readonly RasterizerState _cullNone;

    /// <summary>RM1 — draws the remodel of a model when the player's look has one; null draws the classic models only.</summary>
    public NativeShipRenderer? Remodels { get; set; }

    public NativeMissileRenderer(GraphicsDevice gd, Assets.IAssetSource assets, HdMaterialRenderer? hd = null)
    {
        _gd = gd;
        _hd = hd ?? new HdMaterialRenderer(gd, NativeMaterialParts.NativeReader(assets));
        _ownsHd = hd is null;
        _assets = assets;
        _missingLogged = new(assets);
        _effect = new BasicEffect(gd) { TextureEnabled = true };
        _cullNone = new RasterizerState { CullMode = CullMode.None };
        // P593/P586b — case-insensitive index of every .mdl basename so a
        // model/texture stem resolves to its exact on-disk unit (native runs
        // case-insensitive; Linux File.Exists is not).
        _diskStems = new(assets);

    }

    /// <summary>The exact on-disk basename (without .mdl) for a stem, resolved
    /// case-insensitively, or null when no such file exists.</summary>
    private string? ExactStem(string stem) =>
        _diskStems.TryGetValue(stem, out var exact) ? exact : null;

    /// <summary>
    /// P593b — the native texture-stem resolution for a missile model, factored
    /// as a pure testable static (the exact logic <see cref="TextureStemFor"/>
    /// uses). Honors an explicit missile-type <c>textureName</c> override
    /// (native <c>Load(0, modelName, textureName, …)</c>,
    /// <c>missileigc.cpp:50</c>) then falls back to the model's OWN imported
    /// texture namespace (<c>thinggeo.cpp:1038-1043</c>/<c>xfile.cpp:577</c>) —
    /// the P593 rule, never a <c>&lt;modelName&gt;bmp</c> guess.
    /// <paramref name="fileExists"/> is the case-insensitive disk-stem probe.
    /// </summary>
    public static string? ResolveTextureStemFor(MdlFile mdl, string? overrideTextureName, string modelName, Func<string, bool> fileExists)
        => NativeShipResolver.ResolveTextureStem(mdl, overrideTextureName, modelName, fileExists);

    /// <summary>The compiled mesh for a model stem (parsed + built once, cached,
    /// reusing <see cref="ProjectileModelRenderer.Geometry.Build"/>), or null if
    /// missing/undecodable (logged once). Also computes + caches the per-model
    /// nose-alignment so the missile flies nose-first.</summary>
    public ProjectileModelRenderer.Geometry? MeshFor(string modelName)
    {
        if (string.IsNullOrEmpty(modelName)) return null;
        if (_models.TryGetValue(modelName, out var g)) return g;
        if (!TryParse(modelName, out var file)) return null;
        try
        {
            _noseAlign[modelName] = NoseAlignFor(file);
            var geo = ProjectileModelRenderer.Geometry.Build(_gd, file.Meshes);
            _models[modelName] = geo;
            return geo;
        }
        catch (Exception ex)
        {
            LogMissing(modelName, ex.Message);
            return null;
        }
    }

    /// <summary>NG4 — the model's "thrust" frames (native glow points, <c>effect/thinggeo.cpp:1426-1443</c>)
    /// in the space the mesh is drawn in, i.e. after its nose alignment. Empty when it has none or is
    /// unavailable.</summary>
    public IReadOnlyList<SimVec> NozzlesFor(string modelName)
    {
        if (_nozzles.TryGetValue(modelName, out var nozzles)) return nozzles;
        if (!TryParse(modelName, out var file)) return [];
        return _nozzles[modelName] = Nozzles(file);
    }

    /// <summary>The scale native draws a missile type's model with, and the places of its nozzles.</summary>
    public float ScaleOf(short typeId, IReadOnlyDictionary<short, DataMissileTypeIGC>? types)
    {
        if (types is null || !types.TryGetValue(typeId, out var type)) return 1f;
        string model = MissileModelSource.ResolveModelName(typeId, types);
        if (!_radii.TryGetValue(model, out float mesh))
            _radii[model] = mesh = TryParse(model, out var file) ? NativeModelSize.MeshRadius(file) : 0f;
        return NativeModelSize.Scale(type.Radius, mesh);
    }

    private readonly Dictionary<string, float> _radii = [];

    /// <summary>The pure part of <see cref="NozzlesFor"/>.</summary>
    public static IReadOnlyList<SimVec> Nozzles(MdlFile file) => FramePoints(file, NativeFrameAnchors.IsThrust);

    internal static List<SimVec> FramePoints(MdlFile file, Func<MdlFrame, bool> wanted)
    {
        var align = NoseAlignFor(file);
        var points = new List<SimVec>();
        foreach (var frame in file.Frames)
        {
            if (!wanted(frame)) continue;
            var point = Vector3.Transform(new Vector3(frame.Position[0], frame.Position[1], frame.Position[2]), align);
            points.Add(new SimVec(point.X, point.Y, point.Z));
        }
        return points;
    }

    /// <summary>DS1 — where this model's smoke and fire leave it; <see cref="MissileExhaust.None"/> when it has no "rocket"
    /// frame or is unavailable.</summary>
    public MissileExhaust ExhaustFor(string modelName)
    {
        if (_exhausts.TryGetValue(modelName, out var exhaust)) return exhaust;
        if (!TryParse(modelName, out var file)) return MissileExhaust.None;
        return _exhausts[modelName] = MissileExhaust.Read(file, _assets, ExactStem(modelName));
    }

    /// <summary>Parse + cache the <c>.mdl</c> for a model stem (case-insensitive
    /// on-disk lookup), so mesh + texture resolution share one parse.</summary>
    private bool TryParse(string modelName, out MdlFile file)
    {
        if (_parsed.TryGetValue(modelName, out file!)) return true;
        if (_missingLogged.Contains(modelName)) { file = null!; return false; }
        var exact = ExactStem(modelName);
        if (exact is null)
        {
            file = null!;
            LogMissing(modelName, "not present");
            return false;
        }
        try
        {
            file = MdlFile.Parse(AssetSources.ReadAllBytes(_assets, exact + ".mdl"));
            _parsed[modelName] = file;
            return true;
        }
        catch (Exception ex)
        {
            file = null!;
            LogMissing(modelName, ex.Message);
            return false;
        }
    }

    /// <summary>The resolved texture stem for a missile model — honoring the
    /// type's real <c>textureName</c> override (native
    /// <c>Load(0, modelName, textureName, …)</c>) else the model's OWN imported
    /// namespace — or null when none resolves (logged once).</summary>
    public string? TextureStemFor(string modelName, string? overrideTextureName)
    {
        if (!TryParse(modelName, out var mdl)) return null;
        var stem = ResolveTextureStemFor(mdl, overrideTextureName, modelName, s => ExactStem(s) is not null);
        if (stem is null)
            LogMissing(modelName + " (texture)", "no import namespace resolves a texture unit");
        return stem;
    }

    /// <summary>The decoded diffuse texture for a missile model — resolved via
    /// <see cref="TextureStemFor"/> and decoded from the exact on-disk unit — or
    /// null when unavailable (logged once → caller keeps the solid fallback,
    /// never an invisible missile).</summary>
    public Texture2D? TextureFor(string modelName, string? overrideTextureName)
    {
        if (string.IsNullOrEmpty(modelName)) return null;
        var stem = TextureStemFor(modelName, overrideTextureName);
        if (stem is null) return null;
        if (_textures.TryGetValue(stem, out var t)) return t;
        var exact = ExactStem(stem);
        if (exact is null) { LogMissing(stem, "not present"); return null; }
        if (!ContentFiles.ArtworkHere(exact)) return null;
        try
        {
            var mdlTex = NativeStationTexture.Decode(_gd, _assets, exact);
            var surf = new Texture2D(_gd, mdlTex.Width, mdlTex.Height);
            surf.SetData(MdlTextureDecoder.ToPremultipliedRgba(mdlTex));
            _textures[stem] = surf;
            return surf;
        }
        catch (Exception ex)
        {
            LogMissing(exact, ex.Message);
            return null;
        }
    }

    /// <summary>
    /// P593b — the per-model nose-alignment: a prerotation that brings the
    /// model's longest (nose) axis onto +Z, so a Y-forward missile like
    /// <c>mis404</c> still flies nose-first under the caller's +Z→forward world
    /// transform. Identity for the dominant Z-forward models.
    /// </summary>
    private static Matrix NoseAlignFor(MdlFile file)
    {
        float minX = float.MaxValue, maxX = float.MinValue;
        float minY = float.MaxValue, maxY = float.MinValue;
        float minZ = float.MaxValue, maxZ = float.MinValue;
        foreach (var m in file.Meshes)
            for (int v = 0; v < m.VertexCount; v++)
            {
                float x = m.Positions[3 * v], y = m.Positions[3 * v + 1], z = m.Positions[3 * v + 2];
                minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
                minZ = Math.Min(minZ, z); maxZ = Math.Max(maxZ, z);
            }
        float ex = maxX - minX, ey = maxY - minY, ez = maxZ - minZ;
        if (ey >= ex && ey >= ez) return Matrix.CreateRotationX(MathHelper.PiOver2);   // +Y → +Z (mis404)
        if (ex >= ey && ex >= ez) return Matrix.CreateRotationY(-MathHelper.PiOver2);  // +X → +Z (defensive)
        return Matrix.Identity;                                                          // +Z forward (dominant)
    }

    /// <summary>
    /// P593b — startup self-check: resolve mesh + texture for every distinct
    /// missile model in the core and report any that would render lit-solid
    /// (mesh or texture unresolved). Returns the number of lit-solid fallbacks
    /// (0 on the real 221 core). Mirrors P593's
    /// <see cref="ProjectileModelRenderer.AuditDistinctModelTextures"/>.
    /// </summary>
    public int AuditDistinctModelTextures(IEnumerable<string> modelNames, Action<string>? log = null)
    {
        int litSolid = 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in modelNames)
        {
            if (string.IsNullOrWhiteSpace(m) || !seen.Add(m.Trim())) continue;
            var stem = m.Trim();
            var geo = MeshFor(stem);
            var tex = TextureStemFor(stem, null);
            if (geo is null || tex is null)
            {
                litSolid++;
                log?.Invoke($"[monogame] P593b missile model '{stem}' mesh={(geo is null ? "MISSING" : "ok")} texture={(tex is null ? "LIT-SOLID" : "ok")}");
            }
        }
        return litSolid;
    }

    private void LogMissing(string key, string why)
    {
        if (_missingLogged.Add(key))
            Console.WriteLine($"[monogame] missile model '{key}.mdl' unavailable ({why}) — lit-solid fallback");
    }

    /// <summary>
    /// Draw a missile at the caller's world transform (nose-aligned +
    /// camera-relative translation), textured with the model's real native
    /// texture when resolved, else lit-solid. Sector-lit via
    /// <see cref="SectorLightingEffect"/> when <paramref name="lighting"/> is
    /// supplied (P530), matching the missile path's native bidirectional light.
    /// Restores render state after (the P529 discipline).
    /// </summary>
    public void Draw(Matrix world, Matrix view, Matrix projection, string modelName,
        Texture2D? texture, SectorLighting? lighting = null)
    {
        if (!_models.TryGetValue(modelName, out var geo))
        {
            geo = MeshFor(modelName);
            if (geo is null) return;
        }
        var nose = _noseAlign.TryGetValue(modelName, out var na) ? na : Matrix.Identity;

        var gd = _gd;
        if (Remodels?.TryDrawOther(modelName, null, nose * world, view, projection, lighting) == true)
        {
            gd.RasterizerState = RasterizerState.CullCounterClockwise;
            return;
        }
        gd.BlendState = BlendState.Opaque;
        gd.DepthStencilState = DepthStencilState.Default;
        gd.RasterizerState = _cullNone;
        gd.SamplerStates[0] = SamplerState.LinearClamp;

        _effect.World = nose * world;
        _effect.View = view;
        _effect.Projection = projection;
        _effect.Texture = texture;
        _effect.TextureEnabled = texture is not null;
        if (lighting is { } lp)
            SectorLightingEffect.Apply(_effect, lp);
        else if (texture is not null)
        {
            _effect.EnableDefaultLighting();
            _effect.AmbientLightColor = new Vector3(0.32f, 0.34f, 0.36f);
        }
        else
        {
            _effect.EnableDefaultLighting();
            _effect.AmbientLightColor = new Vector3(0.4f, 0.42f, 0.45f);
        }
        geo.Materials.Draw(gd, _hd, modelName, TextureStemFor(modelName, null),
            texture, stem => TextureFor(modelName, stem), _effect, geo.Vertices, geo.Indices, nose * world, view, projection,
            1, lighting);

        gd.BlendState = BlendState.Opaque;
        gd.DepthStencilState = DepthStencilState.Default;
        gd.RasterizerState = RasterizerState.CullCounterClockwise;
    }

    public void Dispose()
    {
        foreach (var g in _models.Values) g.Dispose();
        foreach (var t in _textures.Values) t.Dispose();
        if (_ownsHd) _hd.Dispose();
        _effect.Dispose();
        _cullNone.Dispose();
    }
}
