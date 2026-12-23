using System;
using System.Collections.Generic;
using System.Linq;
using Allegiance.Core;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// P566 — the pure, GPU-free rules for rendering a hull from its ORIGINAL native
/// <c>.mdl</c> mesh + native texture (instead of the P287 Meshy content models).
/// Everything here is CPU-only math / name resolution so it is unit-testable
/// headless, mirroring how <see cref="ShipRenderScale"/> / <see cref="MdlFile"/>
/// keep their pure parts apart from the graphics device.
///
/// <para><b>Winding.</b> The native <c>.mdl</c> index stream is authored for the
/// DirectX left-handed engine (clockwise front faces); MonoGame's default
/// <c>CullCounterClockwise</c> expects counter-clockwise front faces, so each
/// triangle's indices are reversed (<c>a b c</c> → <c>c b a</c>) — the same
/// reversal the reference OBJ writer proved (wiki
/// <c>allegiance-mdl-model-format</c>: "write each face's three indices in
/// reverse order (c b a instead of a b c)"). The per-vertex normals are already
/// correct (same wiki), so only the winding is touched.</para>
///
/// <para><b>Scale.</b> Native sizes every ship to its gameplay collision radius:
/// <c>ThingGeo::SetRadius</c> sets <c>m_scale = radius / m_radiusMesh</c>
/// (thinggeo.cpp:1185-1187) and the ship passes <c>SetRadius(0.5 * Length)</c>
/// (shipIGC.cpp:1419), where <c>m_radiusMesh</c> is the farthest vertex from the
/// model's origin (<see cref="MaxVertexRadius"/>). So the native uniform scale is
/// <c>(0.5 * HullType.Length) / meshRadius</c> — the .mdl is authored near-native
/// size, so this is ≈1 for a correctly-authored ship (unlike the ~100× Meshy
/// bone bake that <see cref="ShipRenderScale"/> had to compensate).</para>
///
/// <para><b>Orientation.</b> Native renders ships with <c>m_bFlip = (options == 0)</c>
/// (thinggeo.cpp:1029) and ships load with options=0 (shipIGC.cpp:1412), so the mesh
/// is rotated 180° about Y before the orientation/scale (<c>Rotate(Vector(0,1,0),pi)</c>,
/// thinggeo.cpp:1501-1503). The .mdl long/nose axis is model +Z (the P544 beams span
/// their radius along +Z), so after the RY(π) flip the nose lies along −Z — which is
/// exactly this port's forward convention (<see cref="PoseConverter.ToXnaRotation"/>
/// maps local −Z → world forward). Mirroring native's RY(π) therefore reproduces
/// native's nose-forward orientation through the existing world matrix.</para>
///
/// <para><b>Texture.</b> Native resolves a ship's texture as: the hull's
/// <c>TextureName</c> override when it is present/meaningful
/// (<c>LoadModel</c> nulls it when it equals <c>modelName</c> or is non-alpha,
/// trekigc.cpp:1837-1839), else the model's OWN imported texture —
/// <c>m_pgeoMesh-&gt;FindTexture()</c> (thinggeo.cpp:1038-1043). The model's
/// imported texture is its texture namespace (e.g. <c>fig05.mdl</c> imports
/// <c>fig05bmp</c>; <c>wc_gcfig.mdl</c> imports the shared <c>fig07bmp</c>;
/// <c>utl18a.mdl</c> imports the shared <c>utl18bmp</c> — note NOT
/// <c>utl18abmp</c>, the wiki's explicit caution against assuming
/// <c>&lt;modelname&gt;bmp</c>): a texture is its own compiled unit imported by
/// name, shared across model variants.</para>
/// </summary>
public static class NativeShipResolver
{
    /// <summary>
    /// Reverse each triangle's indices (<c>a b c</c> → <c>c b a</c>) so the
    /// DirectX clockwise-front native winding becomes MonoGame
    /// counter-clockwise-front. Odd permutation ⇒ front-face orientation flips;
    /// per-vertex normals are untouched. Degenerate/partial trailing indices are
    /// carried through unchanged (a triangle list is always a whole multiple of 3).
    /// </summary>
    public static ushort[] CorrectWinding(ushort[] indices)
    {
        var outIdx = new ushort[indices.Length];
        int whole = indices.Length - (indices.Length % 3);
        for (int t = 0; t < whole; t += 3)
        {
            outIdx[t] = indices[t + 2];
            outIdx[t + 1] = indices[t + 1];
            outIdx[t + 2] = indices[t];
        }
        for (int k = whole; k < indices.Length; k++)
            outIdx[k] = indices[k];
        return outIdx;
    }

    /// <summary>
    /// P570 — the index stream shipped to the GPU for a native ship mesh. The
    /// raw DirectX (native) winding is the correct front-face winding under
    /// MonoGame's PERSPECTIVE projection — the projection the real game, the
    /// chase view and the hangar preview all use — so it is shipped unchanged,
    /// letting <c>CullCounterClockwiseFace</c> keep the outside and make ships
    /// solid. (P566 originally routed this through <see cref="CorrectWinding"/>,
    /// whose reversal is correct for roster-capture's ORTHOGRAPHIC sheet but
    /// backwards for the perspective game — the inside-out / \"transparent\"
    /// ships. Verified live: raw winding + CullCounterClockwiseFace is solid.)
    /// Per-vertex normals are unchanged (they were already correct, P566).
    /// </summary>
    public static ushort[] RenderIndices(ushort[] indices) => indices;

    /// <summary>
    /// HUD-21b — the maximum vertex distance from the model origin over a set of
    /// <c>.mdl</c> meshes: native's <c>TMeshGeo::GetRadius</c>
    /// (<c>engine/geometry.cpp:408-418</c>), which is what
    /// <c>m_radiusMesh = m_pgeoMesh-&gt;GetRadius(identity)</c> stores
    /// (<c>effect/thinggeo.cpp:1053</c>) and what <c>TargetGeo::Render</c>
    /// normalises a preview by (<c>thinggeo.cpp:373-381</c>). This is NOT
    /// <see cref="MergedRadius"/> (a bounding-box-sphere merge) — for a round rock the merge over-estimates by up to
    /// √3, which made the HUD-21 preview draw at ~58 % of the pane.
    /// </summary>
    /// <remarks>Claude review: a native LOD model is an <c>LODGeo</c> whose
    /// <c>GetRadius</c> is the max over ALL its children, the base mesh AND every
    /// LOD level (<c>engine/geometry.cpp:1748-1758</c>), so the optional
    /// <paramref name="lods"/> are included (they are parsed with the file).</remarks>
    public static float MaxVertexRadius(IReadOnlyList<MdlMesh> meshes, IReadOnlyList<MdlLodLevel>? lods = null)
    {
        float radiusSquared = Include(0f, meshes);
        if (lods is not null)
            foreach (var lod in lods) radiusSquared = Include(radiusSquared, lod.Meshes);
        return MathF.Sqrt(radiusSquared);

        static float Include(float r2, IReadOnlyList<MdlMesh> group)
        {
            foreach (var m in group)
            {
                var p = m.Positions;
                for (int i = 0; i < p.Length; i += 3)
                    r2 = MathF.Max(r2, p[i] * p[i] + p[i + 1] * p[i + 1] + p[i + 2] * p[i + 2]);
            }
            return r2;
        }
    }

    /// <summary>RZ1 — a deliberate departure from native for one model, the miner <c>utl19</c> (hulls 436-438 and
    /// 836-838). Its coarsest level of detail was made 1.75 times too large. Native counts that level
    /// (<c>engine/geometry.cpp:1748-1758</c>), so it draws the miner at 57 % of its hit shape. Here the level does not count,
    /// so the miner is as large as its hit shape, and <see cref="FittedLevel"/> shrinks the level itself. Do not add other models:
    /// the only other ship with a level more than 10 % too large, <c>bom20</c> (1.11 times), stays as native.</summary>
    public const string MinerWithOversizedLevel = "utl19";

    /// <summary>The levels of detail that count for a ship model's radius: all of them, as in native, except for
    /// <see cref="MinerWithOversizedLevel"/>.</summary>
    public static IReadOnlyList<MdlLodLevel>? LevelsForRadius(string modelStem, MdlFile model) =>
        string.Equals(modelStem, MinerWithOversizedLevel, StringComparison.OrdinalIgnoreCase) ? null : model.LodLevels;

    /// <summary>A level of detail as it is drawn: unchanged, except that a level of <see cref="MinerWithOversizedLevel"/>
    /// that reaches further than the closest mesh is shrunk to its reach.</summary>
    public static IReadOnlyList<MdlMesh> FittedLevel(string modelStem, MdlFile model, MdlLodLevel level)
    {
        if (!string.Equals(modelStem, MinerWithOversizedLevel, StringComparison.OrdinalIgnoreCase)) return level.Meshes;
        float fit = MaxVertexRadius(model.Meshes) / MaxVertexRadius(level.Meshes);
        return fit >= 1f ? level.Meshes : [.. level.Meshes.Select(m => new MdlMesh
        {
            Positions = Array.ConvertAll(m.Positions, p => p * fit), TexCoords = m.TexCoords, Normals = m.Normals,
            Indices = m.Indices, TextureStem = m.TextureStem,
        })];
    }

    /// <summary>
    /// The merged bounding-sphere radius of a set of <c>.mdl</c> meshes — the
    /// bounding-box sphere merge ships were drawn with until SZ1 and asteroids until RZ1 (same
    /// technique as <see cref="ShipRenderScale.RenderRadius"/>), applied to the
    /// RAW native coordinates (no bone bake — native draws them at identity).
    /// Native's own <c>m_radiusMesh</c> is <see cref="MaxVertexRadius"/>
    /// (<c>engine/geometry.cpp:408-418</c>). This merge ignores where the origin is, so it can be larger or
    /// smaller. Nothing is drawn with it any more; proof tools use it as the old size.
    /// </summary>
    public static float MergedRadius(IReadOnlyList<MdlMesh> meshes)
    {
        BoundingSphere? acc = null;
        foreach (var m in meshes)
        {
            if (m.VertexCount == 0) continue;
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
        return acc?.Radius ?? 0f;
    }

    /// <summary>
    /// P569 — the per-axis half-extents of the merged native meshes (the
    /// native-mesh proxy for the hull's hit-test shield ellipsoid). Merges the
    /// bounding box like <see cref="MergedRadius"/> and returns half the box diagonal lengths
    /// per axis — a real, per-hull anisotropic estimate of native's
    /// <c>GetHitTest()-&gt;GetEllipseEquation()</c> (<c>shieldIGC.cpp:171</c>).
    /// The native hit-test ellipse is the hull's collision-box extent; the
    /// render mesh's extent is the faithful proxy the client has (the client
    /// has no collision hull for arbitrary targets — see P545's documented
    /// sphere approximation, now upgraded to real per-hull proportions).
    /// </summary>
    public static Vector3 MergedExtents(IReadOnlyList<MdlMesh> meshes)
    {
        Vector3 min = new(float.MaxValue), max = new(float.MinValue);
        bool any = false;
        foreach (var m in meshes)
        {
            if (m.VertexCount == 0) continue;
            var p = m.Positions;
            for (int v = 0; v < m.VertexCount; v++)
            {
                var pt = new Vector3(p[3 * v], p[3 * v + 1], p[3 * v + 2]);
                min = Vector3.Min(min, pt);
                max = Vector3.Max(max, pt);
                any = true;
            }
        }
        if (!any) return Vector3.Zero;
        return (max - min) * 0.5f;
    }

    /// <summary>
    /// P569 — the native uniform scale for a ship: <c>m_scale = radius / m_radiusMesh</c>
    /// (thinggeo.cpp:1187) with <c>radius = 0.5 * HullType.Length</c>
    /// (shipIGC.cpp:1419). <paramref name="meshRadius"/> is <see cref="MaxVertexRadius"/>. Guarded: non-positive length or radius → 1 (no scaling),
    /// matching the codebase's degrade-not-crash rule.
    /// </summary>
    public static float NativeScaleForLength(float hullLength, float meshRadius)
    {
        if (hullLength <= 0f || meshRadius <= 0f) return 1f;
        return (0.5f * hullLength) / meshRadius;
    }

    /// <summary>
    /// The native texture STEM (the <c>.mdl</c> basename to decode, e.g.
    /// <c>fig05bmp</c>) for a hull, resolving exactly as native:
    /// <list type="number">
    ///   <item>the hull <c>TextureName</c> override, when it is a meaningful
    ///   texture name (present, alpha-leading, differs from <c>modelName</c>)
    ///   and its texture unit exists — mirroring <c>LoadModel</c>'s override +
    ///   null-out (trekigc.cpp:1837-1845);</item>
    ///   <item>else the model's OWN imported texture namespace
    ///   (<c>m_pgeoMesh-&gt;FindTexture()</c>, thinggeo.cpp:1038-1043) — the
    ///   first namespace of <c>model</c> whose <c>&lt;ns&gt;.mdl</c> texture
    ///   unit exists. This is the faithful rule (the wiki's caution: do NOT
    ///   assume <c>&lt;modelname&gt;bmp</c> — e.g. <c>utl18a → utl18bmp</c>,
    ///   <c>wc_gcfig → fig07bmp</c>, shared textures).</item>
    /// </list>
    /// Returns null when no texture unit can be resolved → caller renders
    /// untextured/lit-solid (never invisible). <paramref name="fileExists"/> tests
    /// whether <c>&lt;stem&gt;.mdl</c> exists in the artwork source.
    /// </summary>
    public static string? ResolveTextureStem(
        MdlFile model, string? hullTextureName, string modelName, Func<string, bool> fileExists)
    {
        // Native LoadModel: a texture override is honoured only when it is a real
        // alpha-leading name that differs from the model (trekigc.cpp:1837-1839).
        string? hullTex = NormaliseTextureName(hullTextureName, modelName);
        if (hullTex is not null && fileExists(hullTex))
            return hullTex;

        // Fall back to the model's own imported texture namespace: the first
        // namespace whose <ns>.mdl texture unit exists (its real import).
        foreach (var ns in model.Namespaces)
        {
            if (fileExists(ns))
                return ns;
            // Alliance WEAPON .mdl textures are inconsistent about the doubled
            // 'b': some imports are "<name>bbmp" with a "<name>bbmp.mdl" unit on
            // disk, others import "<name>bbmp" while the unit is "<name>bmp"
            // (native's "<name>bmp" convention, xfile.cpp:577 / <modelName>bmp
            // elsewhere). Probe the one-'b'-shorter "<name>bmp" candidate so a
            // weapon model still resolves a real texture unit instead of
            // rendering lit-solid.
            if (ns.Length > 4 && ns.EndsWith("bbmp", StringComparison.OrdinalIgnoreCase))
            {
                var cand = ns.Substring(0, ns.Length - 4) + "bmp";   // "wep08bbmp" → "wep08bmp"
                if (fileExists(cand))
                    return cand;
            }
        }
        return null;
    }

    /// <summary>Normalise a hull TextureName to a usable override stem, or null
    /// (native nulls it when non-alpha or equal to the model name,
    /// trekigc.cpp:1837-1839).</summary>
    private static string? NormaliseTextureName(string? name, string modelName)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var t = name.Trim();
        if (t.Length == 0) return null;
        if (!char.IsLetter(t[0])) return null;                  // !isalpha(textureName[0])
        if (string.Equals(t, modelName, StringComparison.OrdinalIgnoreCase)) return null;
        return t;
    }
}
