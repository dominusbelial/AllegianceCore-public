using System;
using System.Collections.Generic;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using XnaVec = Microsoft.Xna.Framework.Vector3;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// P545 — draws projectile hull impacts the native way. Native
/// <c>ThingGeo::AddHullHit</c> (effect/thinggeo.cpp:1322-1340) does <b>two</b>
/// things, both now reproduced (replacing the old two additive white soft
/// blobs — the "distracting white thing on asteroid hits"):
/// <list type="bullet">
/// <item><b>Surface flash</b> — <c>HullHitGeoImpl</c> (efgeo.cpp:655-755)
/// draws a <b>fx11bmp</b> normal decal + <b>f103bmp</b> tangent decal
/// (<c>AWF_EFFECT_NORMAL</c>/<c>AWF_EFFECT_TANGENT</c>, efart.h:16-17),
/// white-tinted, oriented by the hit's normal/forward/right tangent frame,
/// grown <c>scale = 0.1 + 10·age</c> up to <c>maxSize = 2.0</c>
/// (efgeo.cpp:718-725), then removed (~0.19&#8209;s life). Additive decals
/// (DrawDecal default <c>BlendModeAdd</c>).</item>
/// <item><b>Two debris bits</b> — <c>BitsGeo</c> draws small <b>utl10</b>
/// geometry (<c>AWF_EFFECT_BIT</c>, efgeo.cpp:795) per bit, scaled to
/// <c>m_size = radius/2</c>, lit by the scene light, flying at constant
/// velocity <c>0.4·size</c> for 2&#8209;s — real 3D chunks, <b>not glowing
/// sprites</b>.</item>
/// </list>
/// </summary>
/// <remarks>
/// <para><b>Blend.</b> The flash decals are additive (native default). The
/// debris bits are lit opaque geometry (BasicEffect default lighting, as
/// <see cref="ProbeRenderer"/>) — no blend change.</para>
/// <para><b>P609 — the bits are textured.</b> The bits used to be drawn with
/// <c>TextureEnabled = false</c>, so the real <c>utl10</c> chunks (which scale
/// to <c>radius/2</c> of the hit object — big on asteroids) rendered as
/// scene-lit <em>solid white</em> blocks. Native's <c>utl10.mdl</c> is a
/// <c>TextureGeo</c> that imports <c>utl10bmp</c> (the model's texture
/// namespace, <c>xfile.cpp:577</c>), so the bits are now drawn textured with
/// that native <c>utl10bmp</c> (<see cref="BitsTextured"/>), keeping the
/// native scene-lit look while painting the real fragment pattern. If the
/// texture is genuinely unavailable it is logged once and the bits fall back
/// to lit-solid (never invisible).</para>
/// </remarks>
public sealed class HullHitSparkRenderer : IDisposable
{
    /// <summary>Native flash max size and growth (efgeo.cpp:716-724).</summary>
    private const float FlashMaxSize = 2.0f;

    /// <summary>Native debris-bit mesh <c>utl10</c> (<c>AWF_EFFECT_BIT</c>,
    /// efart.h:18 / efgeo.cpp:795).</summary>
    public const string BitModelStem = "utl10";

    /// <summary>The native texture the bit mesh imports: <c>utl10.mdl</c> is a
    /// <c>TextureGeo</c> importing <c>utl10bmp</c> (its texture namespace,
    /// <c>xfile.cpp:577</c>).</summary>
    public const string BitTextureStem = "utl10bmp";

    /// <summary>
    /// P609 — whether the debris bits are drawn with their native texture: the
    /// single rule both the renderer (the constructor decides
    /// <c>TextureEnabled</c>) and the startup audit (<see cref="RenderModelAudit"/>)
    /// share, so the deliberate-untextured blind spot can't reopen. True iff the
    /// native <c>utl10bmp</c> unit resolves in the artwork — the bit mesh's own
    /// imported texture namespace (native <c>m_pgeoMesh-&gt;FindTexture()</c>,
    /// thinggeo.cpp:1038-1043).
    /// </summary>
    public static bool BitsTextured(Func<string, bool> fileExists) =>
        fileExists(BitTextureStem);

    /// <summary>Native flash growth rate <c>maxSize·5 = 10</c>/s.</summary>
    private const float FlashGrowthRate = 10.0f;

    private readonly NativeEffectTextures _native;
    private readonly ParticleBillboardBatcher _batcher;

    // The shared utl10 debris-bit mesh (AWF_EFFECT_BIT), built once.
    private readonly VertexBuffer _bitVertices;
    private readonly IndexBuffer _bitIndices;
    private readonly int _bitTriangleCount;
    private readonly Texture2D? _bitTexture;
    private readonly BasicEffect _bitEffect;
    private readonly RasterizerState _bitRasterizer;

    public HullHitSparkRenderer(GraphicsDevice gd, NativeEffectTextures native, IAssetSource assets)
    {
        _native = native;
        _batcher = new ParticleBillboardBatcher(gd);

        // P545 — the real utl10 debris geometry (AWF_EFFECT_BIT, efart.h:18),
        // parsed from the artwork tree and built into shared buffers (the
        // ProbeRenderer pattern, P290). Falls back to a unit cube if missing.
        var mesh = LoadBitMesh(gd, assets);
        _bitVertices = mesh.Vertices;
        _bitIndices = mesh.Indices;
        _bitTriangleCount = mesh.TriangleCount;

        // P609 — the bits are now textured with their native utl10bmp (the
        // utl10 mesh's imported texture namespace), closing the solid-white
        // chunk look. If the texture is unavailable we fall back to the old
        // lit-solid (never invisible, logged once).
        _bitTexture = LoadBitTexture(gd, assets);

        _bitEffect = new BasicEffect(gd)
        {
            AmbientLightColor = new Vector3(0.32f, 0.34f, 0.36f),
            TextureEnabled = _bitTexture != null,
        };
        if (_bitTexture != null) _bitEffect.Texture = _bitTexture;
        _bitRasterizer = new RasterizerState { CullMode = CullMode.CullCounterClockwiseFace };
    }

    /// <summary>
    /// Draw every live surface flash (fx11/f103, additive, growing) and every
    /// live debris bit (utl10, lit). <paramref name="cameraEye"/> is subtracted
    /// so vertex positions stay small (the P207 lesson). <paramref name="lighting"/>: the sector's
    /// light for the bits; null keeps the fixed three-light rig (the Original look).
    /// </summary>
    public void Draw(IReadOnlyList<HullHitSparkView> bits, IReadOnlyList<HullHitFlashView> flashes,
        Vector3 cameraEye, Matrix view, Matrix projection, SectorLighting? lighting = null)
    {
        DrawFlashes(flashes, cameraEye, view, projection);
        DrawBits(bits, cameraEye, view, projection, lighting);
    }

    // ── Surface flash (native HullHitGeoImpl::Render, efgeo.cpp:711-748) ──
    private void DrawFlashes(IReadOnlyList<HullHitFlashView> flashes, Vector3 cameraEye, Matrix view, Matrix projection)
    {
        if (flashes.Count == 0) return;

        var tangent = new List<ParticleBillboardBatcher.AxisQuad>();
        var normal = new List<ParticleBillboardBatcher.AxisQuad>();

        foreach (var f in flashes)
        {
            float scale = Math.Min(FlashMaxSize, FlashGrowthRate * f.AgeSec + 0.1f);
            if (scale <= 0.1f) continue;
            var centre = new XnaVec(f.Position.X, f.Position.Y, f.Position.Z) - cameraEye;
            var n = new XnaVec(f.Normal.X, f.Normal.Y, f.Normal.Z);
            var fw = new XnaVec(f.Forward.X, f.Forward.Y, f.Forward.Z);
            var rt = new XnaVec(f.Right.X, f.Right.Y, f.Right.Z);
            var white = new Color(1f, 1f, 1f, 1f);

            // Tangent decal (f103): a quad in the tangent plane at the hit,
            // spanned by forward·scale and right·scale (efgeo.cpp:733-739).
            tangent.Add(new ParticleBillboardBatcher.AxisQuad(centre, fw * scale, rt * scale, white));

            normal.Add(SparkQuad(centre, n, scale, white));
        }

        // The pictures reach their edges: repeated, the bright root of the sparks shows again as a line at their far end.
        var gd = _bitEffect.GraphicsDevice;
        var sampler = gd.SamplerStates[0];
        gd.SamplerStates[0] = SamplerState.LinearClamp;
        _batcher.DrawAxisQuads(tangent, _native.TextureFor(NativeEffectTextures.HullHitTangentStem) ?? _native.SoftFallback, view, projection);
        _batcher.DrawAxisQuads(normal, _native.TextureFor(NativeEffectTextures.HullHitNormalStem) ?? _native.SoftFallback, view, projection);
        gd.SamplerStates[0] = sampler;
    }

    /// <summary>The picture of the sparks (fx11): it stands on the hull at the hit, its lower edge there and its upper edge away from the
    /// hull (engine/context.cpp:205-243: forward is the top of the picture), and turns about the normal to face the viewer, as native's
    /// decal without a right vector is meant to (engine/context.cpp:2277-2324). <see cref="NativeEffectTextures"/> has the rows of the file
    /// turned over, so the lower edge of the picture is V = 0 here.</summary>
    internal static ParticleBillboardBatcher.AxisQuad SparkQuad(XnaVec hitEye, XnaVec n, float scale, Color colour)
    {
        var across = XnaVec.Cross(n, hitEye);
        if (across.LengthSquared() < 1e-6f * hitEye.LengthSquared()) across = XnaVec.Cross(n, Math.Abs(n.Y) < 0.9f ? XnaVec.Up : XnaVec.UnitX);
        return new(hitEye + n * scale, XnaVec.Normalize(across) * scale, n * scale, colour);
    }

    // ── Debris bits (native BitsGeo, efgeo.cpp:795-846; utl10 geometry) ─────
    private void DrawBits(IReadOnlyList<HullHitSparkView> bits, Vector3 cameraEye, Matrix view, Matrix projection, SectorLighting? lighting)
    {
        if (bits.Count == 0 || _bitTriangleCount == 0) return;

        foreach (var b in bits)
        {
            var pos = new XnaVec(b.Position.X, b.Position.Y, b.Position.Z) - cameraEye;
            float size = b.Size;
            // Native scales the bit geo to m_size and spins it about a random
            // axis (efgeo.cpp:813,841); the port scales uniformly and rolls by a
            // deterministic seed + a continuous spin over the 2-s life.
            float rem = MathHelper.Clamp(b.RemainingFrac, 0f, 1f);
            float spin = ParticleBillboardBatcher.RotationSeed(pos) + (1f - rem) * MathHelper.TwoPi;
            var world = Matrix.CreateScale(size)
                        * Matrix.CreateRotationY(spin)
                        * Matrix.CreateRotationX(spin * 0.618034f)
                        * Matrix.CreateTranslation(pos);

            _bitEffect.DiffuseColor = new Vector3(1f, 1f, 1f);
            _bitEffect.World = world;
            _bitEffect.View = view;
            _bitEffect.Projection = projection;
            if (lighting is { } sector) SectorLightingEffect.Apply(_bitEffect, sector);
            else _bitEffect.EnableDefaultLighting();
            _bitEffect.CurrentTechnique.Passes[0].Apply();

            var gd = _bitEffect.GraphicsDevice;
            gd.RasterizerState = _bitRasterizer;
            gd.SetVertexBuffer(_bitVertices);
            gd.Indices = _bitIndices;
            gd.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, _bitTriangleCount);
        }
        // Restore the rasterizer so nothing leaks into later passes.
        _bitEffect.GraphicsDevice.RasterizerState = RasterizerState.CullCounterClockwise;
    }

    private static (VertexBuffer Vertices, IndexBuffer Indices, int TriangleCount) LoadBitMesh(GraphicsDevice gd, IAssetSource assets)
    {
        IReadOnlyList<MdlMesh> meshes;
        try
        {
            meshes = MdlFile.Parse(AssetSources.ReadAllBytes(assets, "utl10.mdl")).Meshes;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[monogame] hull-hit bit mesh 'utl10.mdl' unavailable ({ex.Message}) — unit-cube fallback");
            return BuildCube(gd);
        }

        int vertexTotal = 0, indexTotal = 0;
        foreach (var m in meshes) { vertexTotal += m.VertexCount; indexTotal += m.Indices.Length; }
        if (vertexTotal == 0 || indexTotal == 0)
        {
            Console.WriteLine("[monogame] hull-hit bit mesh 'utl10.mdl' has no geometry — unit-cube fallback");
            return BuildCube(gd);
        }

        var verts = new VertexPositionNormalTexture[vertexTotal];
        var indices = new uint[indexTotal];
        int vCursor = 0, iCursor = 0;
        foreach (var m in meshes)
        {
            int vertBase = vCursor;
            for (int v = 0; v < m.VertexCount; v++)
                verts[vCursor++] = new VertexPositionNormalTexture(
                    new Vector3(m.Positions[3 * v], m.Positions[3 * v + 1], m.Positions[3 * v + 2]),
                    new Vector3(m.Normals[3 * v], m.Normals[3 * v + 1], m.Normals[3 * v + 2]),
                    new Vector2(m.TexCoords[2 * v], m.TexCoords[2 * v + 1]));
            for (int i = 0; i < m.Indices.Length; i++)
                indices[iCursor++] = (uint)(m.Indices[i] + vertBase);
        }
        var vb = new VertexBuffer(gd, typeof(VertexPositionNormalTexture), verts.Length, BufferUsage.WriteOnly);
        vb.SetData(verts);
        var ib = new IndexBuffer(gd, IndexElementSize.ThirtyTwoBits, indices.Length, BufferUsage.WriteOnly);
        ib.SetData(indices);
        return (vb, ib, indices.Length / 3);
    }

    /// <summary>A small unit cube fallback when utl10 is missing (so bits never
    /// disappear entirely) — solid lit, size scaled per bit.</summary>
    private static (VertexBuffer, IndexBuffer, int) BuildCube(GraphicsDevice gd)
    {
        var verts = new[]
        {
            new VertexPositionNormalTexture(new Vector3(-1,-1,-1), new Vector3(0,0,-1), Vector2.Zero),
            new VertexPositionNormalTexture(new Vector3( 1,-1,-1), new Vector3(0,0,-1), Vector2.Zero),
            new VertexPositionNormalTexture(new Vector3( 1, 1,-1), new Vector3(0,0,-1), Vector2.Zero),
            new VertexPositionNormalTexture(new Vector3(-1, 1,-1), new Vector3(0,0,-1), Vector2.Zero),
        };
        uint[] idx = { 0,1,2, 0,2,3 };
        var vb = new VertexBuffer(gd, typeof(VertexPositionNormalTexture), verts.Length, BufferUsage.WriteOnly);
        vb.SetData(verts);
        var ib = new IndexBuffer(gd, IndexElementSize.ThirtyTwoBits, idx.Length, BufferUsage.WriteOnly);
        ib.SetData(idx);
        return (vb, ib, idx.Length / 3);
    }

    /// <summary>
    /// P609 — decode the native bit texture (<c>utl10bmp.mdl</c>, a binary
    /// RGB565 <c>.mdl</c>) and upload it premultiplied for BasicEffect — the
    /// same <c>MdlTextureDecoder</c> pipeline as <see cref="NativeMissileRenderer"/>
    /// / <see cref="NativeAsteroidRenderer"/> — or null when unavailable
    /// (logged once → the bits keep their lit-solid fallback, never invisible).
    /// </summary>
    private static Texture2D? LoadBitTexture(GraphicsDevice gd, IAssetSource assets)
    {
        if (!BitsTextured(s => assets.Exists(s + ".mdl"))) return null;
        try
        {
            var mdlTex = NativeStationTexture.Decode(gd, assets, BitTextureStem);
            var surf = new Texture2D(gd, mdlTex.Width, mdlTex.Height);
            surf.SetData(MdlTextureDecoder.ToPremultipliedRgba(mdlTex));
            return surf;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[monogame] hull-hit bit texture '{BitTextureStem}.mdl' unavailable ({ex.Message}) — lit-solid fallback");
            return null;
        }
    }

    public void Dispose()
    {
        _batcher.Dispose();
        _bitVertices.Dispose();
        _bitIndices.Dispose();
        _bitTexture?.Dispose();
        _bitEffect.Dispose();
        _bitRasterizer.Dispose();
    }
}
