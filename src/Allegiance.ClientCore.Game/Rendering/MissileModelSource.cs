using System;
using System.Collections.Generic;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.Core;
using Allegiance.Core.Content;
using Allegiance.Core.Model;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// P234/P288 — resolves which real missile model the renderer loads.
///
/// <para><b>P288 real per-type lookup.</b> The port's MonoGame client now parses
/// the real static core (<see cref="ShopCatalog"/> → <see cref="StaticCore"/>)
/// and the wire carries each fired missile's real <c>TypeId</c>
/// (<see cref="ClientCore.State.MissileEntity.TypeId"/> from FIRE_MISSILE(70)),
/// so this can map <c>typeId → ModelName → imported asset</c> the same way the
/// server (<c>DataMissileTypeIGC.ModelName</c>) can. Of the ~3 dozen missile
/// ModelNames in PCore001 only <b>three</b> were imported by P287 —
/// <c>mis05</c> (types 32/33/34/61/62/63), <c>mis400</c> (type 83) and
/// <c>artifact</c> (types 14/31/70/71) — so every other type falls back to the
/// single native <c>.mdl</c> demo model. See the P288 writeup for the type
/// census.</para>
/// </summary>
public static class MissileModelSource
{
    /// <summary>The real <c>.mdl</c> stem for the P234 demo missile type (PCore001
    /// type 34). Kept as the fallback native-model stem for types with no
    /// imported content asset (P234's single-model scope).</summary>
    public const string DemoModelStem = "mis05";

    /// <summary>The configured artwork root (ALLEGIANCE_ARTWORK_PATH, falling
    /// back to the standard dev location), where <c>.mdl</c> assets live — see
    /// <see cref="AssetSources.ResolveRoot"/>.</summary>
    public static string ResolveArtworkDir() => AssetSources.ResolveRoot();

    /// <summary>Parse the demo missile's real <c>.mdl</c> once (from the
    /// default desktop artwork source). Throws if the artwork path is
    /// unavailable — the model is required for rendering.</summary>
    public static MdlFile LoadDemoModel() => LoadDemoModel(AssetSources.Artwork);

    /// <summary>Parse the demo missile's real <c>.mdl</c> once from
    /// <paramref name="assets"/>. Throws if the asset is unavailable — the
    /// model is required for rendering.</summary>
    public static MdlFile LoadDemoModel(IAssetSource assets) =>
        MdlFile.Parse(AssetSources.ReadAllBytes(assets, DemoModelStem + ".mdl"));

    /// <summary>
    /// P593b — the real native-<c>.mdl</c> stem for a fired missile's type: the
    /// type's own <c>ModelName</c> when it is a real model name (alpha-leading,
    /// native <c>missileigc.cpp:49</c>), else the <see cref="DemoModelStem"/>
    /// fallback. <paramref name="missileTypes"/> is the static core's missile
    /// table, null-safe (a missing table yields the demo stem, matching the
    /// renderer's degrade-not-crash rule).
    /// </summary>
    public static string ResolveModelName(short typeId, IReadOnlyDictionary<short, DataMissileTypeIGC>? missileTypes)
    {
        if (missileTypes is not null && missileTypes.TryGetValue(typeId, out var mt)
            && mt.ModelName is { Length: > 0 } mn && char.IsLetter(mn[0]))
            return mn.Trim();
        return DemoModelStem;
    }

    /// <summary>NG4 — the native model and ready time of a missile type, or null when the type is unknown or
    /// is a decal: native gives a decal no <c>ThingGeo</c>, so it has no engine glow
    /// (<c>Igc/missileigc.cpp:49-68</c>, <c>WinTrek/trekigc.cpp:1609-1616</c>).</summary>
    public static (string Model, float ReadyTime)? ResolveEngine(short typeId, IReadOnlyDictionary<short, DataMissileTypeIGC>? missileTypes)
        => missileTypes is not null && missileTypes.TryGetValue(typeId, out var mt)
            && mt.ModelName is { Length: > 0 } name && char.IsLetter(name[0]) ? (name.Trim(), mt.ReadyTime) : null;

    /// <summary>DS1 — what the lit motor adds to a missile's velocity each second (<c>Igc/missileigc.cpp:396</c>).</summary>
    public static float Thrust(short typeId, double age, IReadOnlyDictionary<short, DataMissileTypeIGC>? missileTypes)
        => missileTypes is not null && missileTypes.TryGetValue(typeId, out var mt) && age > mt.ReadyTime + 0.25 ? mt.Acceleration : 0f;

    /// <summary>
    /// P593b — the explicit texture-name override for a missile type (native
    /// <c>Load(0, modelName, textureName, …)</c>, <c>missileigc.cpp:50</c>), or
    /// null when the type has none (then the model's OWN namespace supplies the
    /// texture). Empty/whitespace resolves to null.
    /// </summary>
    public static string? ResolveTextureName(short typeId, IReadOnlyDictionary<short, DataMissileTypeIGC>? missileTypes)
    {
        if (missileTypes is not null && missileTypes.TryGetValue(typeId, out var mt)
            && mt.TextureName is { Length: > 0 } tn)
            return tn.Trim();
        return null;
    }

    /// <summary>
    /// Map a fired missile's real <c>TypeId</c> to the P287-imported content
    /// asset (<c>mis05</c>/<c>mis400</c>/<c>artifact</c>), or null when that
    /// type's model has no imported art (→ caller uses the native demo model /
    /// fallback). <paramref name="missileTypes"/> is the static core's missile
    /// table (<see cref="ShopCatalog.MissileTypes"/>), null-safe: a missing
    /// table yields null → fallback, matching the renderer's degrade-not-crash
    /// rule.
    /// </summary>
    public static string? ResolveImportedAsset(short typeId, IReadOnlyDictionary<short, DataMissileTypeIGC>? missileTypes)
    {
        if (missileTypes is null || !missileTypes.TryGetValue(typeId, out var mt))
            return null;
        var model = mt.ModelName?.Trim();
        if (string.IsNullOrEmpty(model)) return null;
        // Only the three P287-imported missile meshes have content art.
        return Array.IndexOf(HullModelResolver.MissileAssets, model) >= 0 ? model : null;
    }

    /// <summary>
    /// P336 — the real, native-rendered size of an imported missile model's
    /// asset, measured as the merged-bounding-sphere radius of its real
    /// <c>.mdl</c> file parsed straight from disk. This is the size the
    /// native-<c>.mdl</c> render path (<see cref="MissileRenderer"/>, which draws
    /// raw <c>.mdl</c> coordinates at identity scale) actually renders that model
    /// at, so it is the correct reference to make the imported content path
    /// agree with the native path.
    ///
    /// <para><b>Why not <c>DataMissileTypeIGC.Radius</c>.</b> The task brief's
    /// preferred real dimension — the per-type <c>radius</c> field on the static
    /// core — does not track the mesh's visual size (measured across PCore001:
    /// mis05 types have <c>Radius=2</c> but the 5.8-unit <c>mis05.mdl</c>; type 83
    /// has <c>Radius=18</c> yet its own <c>mis400.mdl</c> is only ~4.5 units),
    /// so it is not a clean visual reference and normalizing to it would make the
    /// imported and native paths diverge further. The review's documented
    /// fallback — match the native-<c>.mdl</c> path's rendered size — is used
    /// instead. Measured merged radii: mis05 ≈ 5.80, mis400 ≈ 4.52, artifact ≈ 13.33.</para>
    ///
    /// <para>Measurement matches <see cref="ShipRenderScale.RenderRadius"/>'s
    /// merge technique, applied to raw <c>.mdl</c> meshes (no bone bake — the
    /// native path draws them at identity). Result is cached per asset; a missing
    /// <c>.mdl</c> yields 0 so the caller degrades to no scaling.</para>
    /// </summary>
    public static float NativeMdlRadius(string assetName) =>
        NativeMdlRadius(AssetSources.Artwork, assetName);

    /// <summary>
    /// The real, native-rendered size of an imported missile model's asset,
    /// measured as the merged-bounding-sphere radius of its real <c>.mdl</c>
    /// file read through <paramref name="assets"/>.
    ///
    /// <para>Same contract as <see cref="NativeMdlRadius(string)"/>; the
    /// IAssetSource overload is what Game1 uses so a recording/manifest source
    /// captures every artwork open.</para>
    /// </summary>
    public static float NativeMdlRadius(IAssetSource assets, string assetName)
    {
        if (string.IsNullOrWhiteSpace(assetName)) return 0f;
        // P1049 — per-thread ([ThreadStatic]): parallel test threads measured
        // different assets through one unsynchronised static Dictionary.
        var cache = _nativeRadiusCache ??= new Dictionary<string, float>(StringComparer.Ordinal);
        if (cache.TryGetValue(assetName, out var cached)) return cached;

        float radius = 0f;
        try
        {
            var mdl = MdlFile.Parse(AssetSources.ReadAllBytes(assets, assetName + ".mdl"));
            BoundingSphere? acc = null;
            foreach (var m in mdl.Meshes)
            {
                var p = m.Positions;
                Vector3 min = new(float.MaxValue), max = new(float.MinValue);
                for (int v = 0; v < m.VertexCount; v++)
                {
                    var pt = new Vector3(p[3 * v], p[3 * v + 1], p[3 * v + 2]);
                    min = Vector3.Min(min, pt);
                    max = Vector3.Max(max, pt);
                }
                var sph = BoundingSphere.CreateFromBoundingBox(new BoundingBox(min, max));
                acc = acc is null ? sph : BoundingSphere.CreateMerged(acc.Value, sph);
            }
            radius = acc?.Radius ?? 0f;
        }
        catch
        {
            radius = 0f; // degrade-not-crash: caller leaves the model unscaled
        }
        cache[assetName] = radius;
        return radius;
    }

    /// <summary>
    /// P336 — the uniform scale that makes an imported content missile model
    /// render at the real native-<c>.mdl</c> size: scale so the model's true
    /// rendered merged-sphere radius (<see cref="ShipRenderScale.RenderRadius"/>,
    /// the ~100× bone bake included) equals <paramref name="nativeRadius"/>
    /// (<see cref="NativeMdlRadius"/>). Guarded: non-positive either side → 1
    /// (no scaling), matching the renderer's degrade-not-crash rule.
    /// </summary>
    public static float ScaleForNativeSize(float nativeRadius, float importedRenderRadius)
    {
        if (nativeRadius <= 0f || importedRenderRadius <= 0f) return 1f;
        return nativeRadius / importedRenderRadius;
    }

    /// <summary>Native-<c>.mdl</c> merged-radius cache keyed by asset stem — each
    /// imported asset maps to exactly one <c>.mdl</c>, so the stem is a stable
    /// key.</summary>
    [ThreadStatic] private static Dictionary<string, float>? _nativeRadiusCache;
}
