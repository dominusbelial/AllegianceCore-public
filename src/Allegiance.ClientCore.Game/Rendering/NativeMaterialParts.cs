using Allegiance.Core;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.Core.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>How a native-object material participates in the HD texture pack
/// (HD-5). <see cref="Off"/> ignores the pack entirely and draws the native
/// texture with native lighting. <see cref="Classic"/> (the HD-5 default)
/// samples the pack's <b>basecolor</b> (UNORM / sRGB-encoded, so the encoded
/// samples feed BasicEffect exactly like a native texture) through the SAME
/// native classic shading, lighting and blending the native path uses — only
/// the sampled texture is sharper. <see cref="Pbr"/> uses the estimated
/// roughness/metallic full PBR material (experimental; tuned separately in
/// HD-6).</summary>
public enum HdDrawMode
{
    Off = 0,
    Classic = 1,
    Pbr = 2,
}

/// <summary>TextureGeo scopes survive buffer merging. Tangents allocate only
/// on the first successful HD draw; native and depth buffers stay unchanged.</summary>
public sealed class NativeMaterialParts : IDisposable
{
    public static Func<string, Stream> NativeReader(IAssetSource assets)
    {
        Dictionary<string, string>? names = null;
        var revision = new AssetContentRevision(assets);
        var gate = new object();   // PW1: the HD pack also verifies native files off the draw thread
        return path =>
        {
            lock (gate)
            {
                if (revision.Changed()) names = null;
                if (!assets.Exists(path))
                {
                    names ??= assets.Enumerate(".").ToDictionary(p => p, p => p, StringComparer.OrdinalIgnoreCase);
                    path = names.GetValueOrDefault(path, path);
                }
            }
            return assets.OpenRead(path);
        };
    }
    private VertexPositionNormalTexture[]? _vertices;
    private uint[]? _indices;
    /// <summary>MA-020 — reads the arrays again when they were released after the upload.</summary>
    private readonly Func<(VertexPositionNormalTexture[] Vertices, uint[] Indices)>? _reread;
    private readonly NativeStationPart[] _parts;
    private VertexBuffer? _pbr, _legacyPbr, _legacyClassic;
    private VertexPositionNormalTexture[]? _legacyVertices;
    private readonly float _radius;
    /// <summary>The plain draw reads this HD buffer too, so it is counted once.</summary>
    internal bool Shares(VertexBuffer vertices) => ReferenceEquals(vertices, _pbr);
    public long GpuBytes => NativeShipRenderer.NativeShipGeometry.Size(_pbr) + NativeShipRenderer.NativeShipGeometry.Size(_legacyPbr)
        + (ReferenceEquals(_legacyClassic, _legacyPbr) ? 0 : NativeShipRenderer.NativeShipGeometry.Size(_legacyClassic));

    public NativeMaterialParts(IReadOnlyList<MdlMesh> meshes, VertexPositionNormalTexture[] vertices, uint[] indices)
    {
        _vertices = vertices; _indices = indices;
        _radius = vertices.Length == 0 ? 1 : vertices.Max(v => v.Position.Length());
        int offset = 0;
        _parts = meshes.Select(m =>
        {
            var part = new NativeStationPart(m.TextureStem, offset, m.TriangleCount);
            offset += m.Indices.Length;
            return part;
        }).ToArray();
    }

    /// <summary>MA-020 — parts whose vertex buffers are already on the GPU. The arrays are not kept;
    /// <paramref name="reread"/> fetches them if a buffer that was not expected is needed after all.</summary>
    internal NativeMaterialParts(NativeMaterialParts cpu, VertexBuffer? pbr, VertexBuffer? legacyPbr, VertexBuffer? legacyClassic,
        Func<(VertexPositionNormalTexture[], uint[])> reread)
    {
        _parts = cpu._parts; _radius = cpu._radius;
        _pbr = pbr; _legacyPbr = legacyPbr; _legacyClassic = legacyClassic;
        _reread = reread;
    }

    /// <summary>BR1 — the same from a ready file, which has the vertices with reversed rows only.</summary>
    internal NativeMaterialParts(NativeStationPart[] parts, float radius, VertexBuffer reversed, Func<(VertexPositionNormalTexture[], uint[])> reread)
    {
        _parts = parts; _radius = radius;
        _legacyPbr = _legacyClassic = reversed;
        _reread = reread;
    }

    /// <summary>MA-022 — take HD vertex buffers that were built ahead, except those a draw has made already. Returns
    /// the ones taken.</summary>
    internal IEnumerable<VertexBuffer> Adopt(VertexBuffer? pbr, VertexBuffer? legacyPbr, VertexBuffer? legacyClassic)
    {
        if (_pbr is null && pbr is not null) yield return _pbr = pbr;
        if (_legacyPbr is null && legacyPbr is not null) yield return _legacyPbr = legacyPbr;
        if (_legacyClassic is null && legacyClassic is not null) yield return _legacyClassic = legacyClassic;
    }

    /// <summary>MA-020 — the arrays while a buffer is built. Released again at once when they can be reread.</summary>
    private (VertexPositionNormalTexture[] Vertices, uint[] Indices) Source()
        => _vertices is not null ? (_vertices, _indices!) : _reread!();

    /// <summary>
    /// Draw the material's parts. <paramref name="mode"/> defaults to the shared
    /// <see cref="HdMaterialRenderer.Mode"/> (so every renderer follows the single
    /// global HD setting); pass an explicit value to override (e.g. the ship
    /// renderer's inspector HD compare). In <see cref="HdDrawMode.Pbr"/> the pack's
    /// full PBR material is tried first with native fallback; in
    /// <see cref="HdDrawMode.Classic"/> the pack's HD basecolor is sampled through
    /// the SAME native BasicEffect lighting/blending the native path uses (native
    /// fallback when the material is missing); <see cref="HdDrawMode.Off"/> never
    /// touches the pack. <paramref name="wear"/> (DW1) shows only in PBR, on materials with masks.
    /// <paramref name="packs"/> (MA-019) is the HD pack of the look being drawn; null is the shared one.
    /// </summary>
    public void Draw(GraphicsDevice gd, HdMaterialRenderer hd, string? model, string? inheritedStem,
        Texture2D? inheritedTexture, Func<string, Texture2D?> textureFor, BasicEffect native,
        VertexBuffer vertices, IndexBuffer indices, Matrix world, Matrix view, Matrix projection,
        float opacity, SectorLighting? lighting, HdDrawMode? mode = null, HullWearLook wear = default,
        HdPackSource? packs = null)
    {
#if !SMALLGAME
        // MA-047 — a look pack's model takes the place of either ship look; only the picture changes, the caller's transform stays.
        if (hd.LookPacks is { } looks)
        {
            if (looks.DrawModel(model, inheritedStem, inheritedTexture, native, world, view, projection)) return;
            // A remodel's textures are painted for its own coordinates, so a pack's texture is not for them.
            if (packs is null && ChangedByPack(looks, inheritedStem))
            {
                DrawHd(gd, hd, model, inheritedStem, inheritedTexture, textureFor, native,
                    vertices, indices, world, view, projection, opacity, lighting, mode, wear, packs, looks);
                return;
            }
        }
#endif
        if ((mode ?? hd.Mode) == HdDrawMode.Off)
        {
            // The preview shares the native scene renderer. Keep the native
            // path outside the HD lazy-buffer closures, which otherwise create
            // a display class even when HD is disabled (P1125 WebGL allocation
            // measurement). The material order and draw calls are identical.
            foreach (var part in _parts)
            {
                var texture = part.TextureStem is { } own &&
                    !string.Equals(own, inheritedStem, StringComparison.OrdinalIgnoreCase)
                    ? textureFor(own) : inheritedTexture;
                native.Texture = texture;
                native.TextureEnabled = texture is not null;
                native.CurrentTechnique.Passes[0].Apply();
                gd.SetVertexBuffer(vertices); gd.Indices = indices;
                gd.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, part.StartIndex, part.TriangleCount);
            }
            return;
        }
        DrawHd(gd, hd, model, inheritedStem, inheritedTexture, textureFor, native,
            vertices, indices, world, view, projection, opacity, lighting, mode, wear, packs);
    }

#if !SMALLGAME
    private bool ChangedByPack(LookPackArt looks, string? inheritedStem)
    {
        bool changed = false;
        foreach (var part in _parts) changed |= looks.Texture(part.TextureStem ?? inheritedStem) is not null;
        return changed;
    }
#endif

    private void DrawHd(GraphicsDevice gd, HdMaterialRenderer hd, string? model, string? inheritedStem,
        Texture2D? inheritedTexture, Func<string, Texture2D?> textureFor, BasicEffect native,
        VertexBuffer vertices, IndexBuffer indices, Matrix world, Matrix view, Matrix projection,
        float opacity, SectorLighting? lighting, HdDrawMode? mode, HullWearLook wear, HdPackSource? packs
#if !SMALLGAME
        , LookPackArt? looks = null
#endif
        )
    {
        var drawMode = mode ?? hd.Mode;
        // Classic HD mirrors the PBR path's screen-footprint mip selection so an
        // up-close hull samples its full-resolution basecolor (native stays
        // smaller/resident-cheaper). Computed once per draw; all parts share it.
        float projectedPixels = 0f;
        if (drawMode == HdDrawMode.Classic)
        {
            var center = Vector3.Transform(Vector3.Zero, world * view);
            float scale = Math.Max(world.Right.Length(), Math.Max(world.Up.Length(), world.Backward.Length()));
            projectedPixels = 2 * _radius * scale * Math.Abs(projection.M22) * gd.Viewport.Height / Math.Max(.001f, 2 * Math.Abs(center.Z));
        }
        string? hdStem = null;
        foreach (var part in _parts)
        {
            string? stem = part.TextureStem ?? inheritedStem;
            hdStem = stem;
#if !SMALLGAME
            if (looks?.Texture(stem) is { } packTexture)
            {
                native.Texture = packTexture;
                native.TextureEnabled = true;
                native.CurrentTechnique.Passes[0].Apply();
                gd.SetVertexBuffer(vertices); gd.Indices = indices;
                gd.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, part.StartIndex, part.TriangleCount);
                continue;
            }
#endif
            if (drawMode == HdDrawMode.Pbr && model is not null && hd.TryDraw(model, stem, Pbr, indices,
                part.TriangleCount, world, view, projection, opacity, lighting, part.StartIndex, _radius, wear, packs)) continue;
            var texture = part.TextureStem is { } own &&
                !string.Equals(own, inheritedStem, StringComparison.OrdinalIgnoreCase)
                ? textureFor(own) : inheritedTexture;
            bool legacyClassic = false;
            if (drawMode == HdDrawMode.Classic)
            {
                var hdBase = hd.ClassicColor(stem, projectedPixels, packs);
                if (hdBase is not null) { texture = hdBase; legacyClassic = stem is not null && hd.ReverseMeshV(stem, packs); }
            }
            native.Texture = texture;
            native.TextureEnabled = texture is not null;
            native.CurrentTechnique.Passes[0].Apply();
            gd.SetVertexBuffer(legacyClassic ? LegacyClassic() : vertices); gd.Indices = indices;
            gd.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, part.StartIndex, part.TriangleCount);
        }

        VertexBuffer LegacyClassic()
        {
            if (_legacyClassic is not null) return _legacyClassic;
            var reversed = Reversed(Source().Vertices);
            _legacyClassic = new VertexBuffer(gd, typeof(VertexPositionNormalTexture), reversed.Length, BufferUsage.WriteOnly);
            _legacyClassic.SetData(reversed);
            return _legacyClassic;
        }

        VertexBuffer Pbr()
        {
            bool reverseV = hdStem is not null && hd.ReverseMeshV(hdStem, packs);
            ref var buffer = ref (reverseV ? ref _legacyPbr : ref _pbr);
            if (buffer is not null) return buffer;
            // Rebuild tangent handedness in the map's UV convention as well:
            // reflecting V reverses the bitangent, including normal-map green.
            var (source, order) = Source();
            var data = PbrVertex.Build(reverseV ? Reversed(source) : source, order);
            buffer = new VertexBuffer(gd, typeof(PbrVertex), data.Length, BufferUsage.WriteOnly);
            buffer.SetData(data);
            return buffer;
        }
    }

    private VertexPositionNormalTexture[] Reversed(VertexPositionNormalTexture[] source)
        => _vertices is null ? ReverseTextureV(source) : _legacyVertices ??= ReverseTextureV(source);

    /// <summary>Adapt legacy HD map rows at the material boundary. Source mesh
    /// positions, normals, UVs, indices and native/depth buffers stay intact.</summary>
    public static VertexPositionNormalTexture[] ReverseTextureV(VertexPositionNormalTexture[] source)
    {
        var result = (VertexPositionNormalTexture[])source.Clone();
        for (int i = 0; i < result.Length; i++) result[i].TextureCoordinate.Y = 1f - result[i].TextureCoordinate.Y;
        return result;
    }

    public void Dispose()
    {
        _pbr?.Dispose(); _legacyPbr?.Dispose(); _legacyClassic?.Dispose();
    }
}
