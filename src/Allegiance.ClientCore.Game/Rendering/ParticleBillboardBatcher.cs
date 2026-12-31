using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>One camera-facing billboard quad to draw: its eye-relative centre
/// (world minus camera eye — the P207 small-coordinates lesson), half-extent,
/// per-vertex RGBA colour and a screen-plane rotation in radians (native
/// <c>DrawDecal</c>'s <c>angle</c>, applied about the view/forward axis).</summary>
public readonly record struct ParticleBillboard(Vector3 CentreEye, float Half, Color Col, float Angle);

/// <summary>One world-oriented patch quad to draw (P545 shield flare): its
/// eye-relative centre, an explicit surface <see cref="Normal"/>, half-extent,
/// colour and a roll about that normal. Drawn in a tangent plane so it lies
/// flush on a curved surface at the hit — native's <c>TextureGeo</c> flare
/// patch on the shield (trekigc.cpp:1624-1645).</summary>
public readonly record struct ParticlePatch(Vector3 CentreEye, Vector3 Normal, float Half, Color Col, float Roll);

/// <summary>
/// P545 — the shared batched billboard drawer for the native-effect particle
/// renderers. Owns the <see cref="BasicEffect"/>, the additive blend state
/// (native's particle-decal blend — see <see cref="NativeEffectTextures"/>
/// remarks) and the cull-none rasterizer once, and packs every live particle
/// into a single <c>DrawUserIndexedPrimitives</c> call (the previous
/// per-renderer batching), drawing a real <see cref="Texture2D"/> (native art
/// or the soft-sprite fallback) with optional per-quad screen-plane rotation.
/// Render-state hygiene is the P339/P525/P529 lesson: the three states we set
/// (blend, depth-read/no-write, cull-none) are restored afterwards so nothing
/// leaks into the passes that draw after this one.
/// </summary>
public sealed class ParticleBillboardBatcher : IDisposable
{
    private readonly BasicEffect _effect;
    private readonly BlendState _additive;
    private readonly BlendState _premul;
    private readonly RasterizerState _cullNone;

    public ParticleBillboardBatcher(GraphicsDevice gd)
    {
        _effect = new BasicEffect(gd)
        {
            TextureEnabled = true,
            VertexColorEnabled = true,
        };
        // Additive soft-alpha (native BlendModeAdd): SRCALPHA/ONE — the sprite's
        // black surround contributes 0 and only the painted pixels add.
        _additive = new BlendState
        {
            ColorSourceBlend = Blend.SourceAlpha,
            AlphaSourceBlend = Blend.SourceAlpha,
            ColorDestinationBlend = Blend.One,
            AlphaDestinationBlend = Blend.One,
            ColorBlendFunction = BlendFunction.Add,
            AlphaBlendFunction = BlendFunction.Add,
        };
        // P546 — premultiplied-alpha (ONE, INVSRCALPHA): used by the enhanced
        // smoke, whose vertex colours are already premultiplied (rgb scaled by
        // the puff alpha) so overlapping smoke accumulates translucency instead
        // of clipping to white.
        _premul = new BlendState
        {
            ColorSourceBlend = Blend.One,
            AlphaSourceBlend = Blend.One,
            ColorDestinationBlend = Blend.InverseSourceAlpha,
            AlphaDestinationBlend = Blend.InverseSourceAlpha,
        };
        _cullNone = new RasterizerState { CullMode = CullMode.None };
    }

    /// <summary>The shared premultiplied-alpha blend state (ONE/INVSRCALPHA),
    /// owned here so every enhanced-smoke pass uses the same one.</summary>
    public BlendState Premultiplied => _premul;

    /// <summary>The additive blend state every native decal uses (SRCALPHA/ONE).</summary>
    internal BlendState Additive => _additive;

    public GraphicsDevice GraphicsDevice => _effect.GraphicsDevice;

    /// <summary>
    /// A deterministic, stable-per-position screen-plane rotation for a
    /// particle at <paramref name="pos"/> — the port's stand-in for native's
    /// per-particle <c>m_fAngle</c> (seeded randomly at spawn; see the
    /// Smoke/Fire behaviors' <c>DrawDecal(…, angle)</c>). A cheap hash spreads
    /// particles across all orientations so a smoky texture reads as churning,
    /// not as a static aligned stamp. Returns radians in [0, 2π].
    /// </summary>
    public static float RotationSeed(Vector3 pos) =>
        (pos.X * 12.9898f + pos.Y * 78.233f + pos.Z * 37.719f) % MathF.Tau
        + ((pos.X * 12.9898f + pos.Y * 78.233f + pos.Z * 37.719f) < 0 ? MathF.Tau : 0f);

    /// <summary>
    /// Build the camera-facing, per-quad-rotated billboard vertex+index arrays
    /// (P207 small-coordinates convention, native <c>DrawDecal</c> angle about
    /// the view axis) shared by the BasicEffect batcher and the P547
    /// soft-particle path. Pure, so both draws use identical geometry.
    /// </summary>
    public static void BuildBillboardArrays(IReadOnlyList<ParticleBillboard> items, Matrix view,
        out VertexPositionColorTexture[] verts, out short[] indices)
    {
        verts = new VertexPositionColorTexture[items.Count * 4];
        indices = new short[items.Count * 6];
        FillBillboardArrays(items, 0, items.Count, view, verts, indices);
    }

    /// <summary>
    /// P781 — the non-allocating core of <see cref="BuildBillboardArrays"/>:
    /// write quads <paramref name="start"/> … <paramref name="start"/> +
    /// <paramref name="count"/> − 1 of <paramref name="items"/> into the
    /// caller's (reused) arrays, from index 0. The arrays must hold at least
    /// <c>count·4</c> vertices / <c>count·6</c> indices, and <paramref name="count"/>
    /// must not exceed <see cref="MaxQuadsPerDraw"/> (16-bit indices).
    /// </summary>
    public static void FillBillboardArrays(IReadOnlyList<ParticleBillboard> items, int start, int count,
        Matrix view, VertexPositionColorTexture[] verts, short[] indices)
    {
        var (camRight, camUp, _) = CameraAxes.From(view);

        // Number by number instead of with Vector3: the same results, but the web page's interpreter pays for every small struct
        // (BR1: a quarter of the picture's time in a large battle).
        float rightX = camRight.X, rightY = camRight.Y, rightZ = camRight.Z, upX = camUp.X, upY = camUp.Y, upZ = camUp.Z;
        var quads = verts.AsSpan(0, count * 4);
        var triangles = indices.AsSpan(0, count * 6);
        for (int n = 0; n < count; n++)   // indexed: no boxed IReadOnlyList enumerator
        {
            var b = items[start + n];
            float half = b.Half, x = b.CentreEye.X, y = b.CentreEye.Y, z = b.CentreEye.Z;

            // Rotate the quad about the view axis by b.Angle (native DrawDecal angle).
            float c = MathF.Cos(b.Angle), s = MathF.Sin(b.Angle);
            float rx = (rightX * c + upX * s) * half, ry = (rightY * c + upY * s) * half, rz = (rightZ * c + upZ * s) * half;
            float ux = (upX * c - rightX * s) * half, uy = (upY * c - rightY * s) * half, uz = (upZ * c - rightZ * s) * half;

            var colour = b.Col;
            var quad = quads.Slice(n * 4, 4);
            Corner(ref quad[0], x - rx + ux, y - ry + uy, z - rz + uz, colour, 0f, 0f);
            Corner(ref quad[1], x + rx + ux, y + ry + uy, z + rz + uz, colour, 1f, 0f);
            Corner(ref quad[2], x + rx - ux, y + ry - uy, z + rz - uz, colour, 1f, 1f);
            Corner(ref quad[3], x - rx - ux, y - ry - uy, z - rz - uz, colour, 0f, 1f);

            int v = n * 4;
            var six = triangles.Slice(n * 6, 6);
            six[0] = six[3] = (short)v;
            six[1] = (short)(v + 1);
            six[2] = six[4] = (short)(v + 2);
            six[5] = (short)(v + 3);
        }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static void Corner(ref VertexPositionColorTexture corner, float x, float y, float z, Color colour, float u, float v)
    {
        corner.Position.X = x;
        corner.Position.Y = y;
        corner.Position.Z = z;
        corner.Color = colour;
        corner.TextureCoordinate.X = u;
        corner.TextureCoordinate.Y = v;
    }

    /// <summary>P781 — the most quads one draw call carries: 16-bit indices
    /// address at most 32 767 vertices, i.e. 8191 four-vertex quads. Larger
    /// batches are split into several calls.</summary>
    public const int MaxQuadsPerDraw = 8191;

    private readonly ParticleQuadBuffers _geometry = new();

    /// <summary>
    /// Draw every billboard in one batched call under <paramref name="tex"/>
    /// with additive blending (or <paramref name="blend"/> when supplied).
    /// <paramref name="view"/>/<paramref name="projection"/>
    /// are the frame's real camera matrices, which also supply the billboard
    /// right/up basis (<see cref="CameraAxes"/>).
    /// </summary>
    public void Draw(IReadOnlyList<ParticleBillboard> items, Texture2D tex, Matrix view, Matrix projection,
        BlendState? blend = null)
    {
        if (items.Count == 0) return;

        _geometry.Get(Math.Min(items.Count, MaxQuadsPerDraw), out var verts, out var indices);

        _effect.Texture = tex;
        _effect.World = Matrix.Identity;
        _effect.View = view;
        _effect.Projection = projection;
        _effect.CurrentTechnique.Passes[0].Apply();

        var gd = _effect.GraphicsDevice;
        gd.BlendState = blend ?? _additive;
        gd.RasterizerState = _cullNone;
        gd.DepthStencilState = DepthStencilState.DepthRead;   // test, never write (P339 B2)
        for (int start = 0; start < items.Count; start += MaxQuadsPerDraw)
        {
            int n = Math.Min(MaxQuadsPerDraw, items.Count - start);
            FillBillboardArrays(items, start, n, view, verts, indices);
            gd.DrawUserIndexedPrimitives(
                PrimitiveType.TriangleList, verts, 0, n * 4, indices, 0, n * 2);
        }

        // Restore all three states we touched (P339 B2 — ExplosionRenderer pattern).
        gd.BlendState = BlendState.Opaque;
        gd.DepthStencilState = DepthStencilState.Default;
        gd.RasterizerState = RasterizerState.CullCounterClockwise;
    }

    /// <summary>
    /// Draw every oriented patch quad in one batched additive call, each laid
    /// flat in the tangent plane of its surface <see cref="ParticlePatch.Normal"/>
    /// at the hit (rolled by <see cref="ParticlePatch.Roll"/> about that normal)
    /// — the native shield-flare <c>TextureGeo</c> on the shield. Centres are
    /// eye-relative. Same single-draw batching and state hygiene as
    /// <see cref="Draw"/>.
    /// </summary>
    public void DrawPatches(IReadOnlyList<ParticlePatch> items, Texture2D tex, Matrix view, Matrix projection)
    {
        if (items.Count == 0) return;

        _geometry.Get(items.Count, out var verts, out var indices);

        int v = 0, idxBase = 0;
        for (int i = 0; i < items.Count; i++)
        {
            var p = items[i];
            var n = Vector3.Normalize(p.Normal);
            // A tangent basis perpendicular to the surface normal (native orients
            // the flare geo along the hit direction; here the quad lies in the
            // tangent plane). Avoid a degenerate cross when normal ≈ Y.
            var up = Math.Abs(n.Y) < 0.995f ? Vector3.Up : Vector3.UnitX;
            var right = Vector3.Normalize(Vector3.Cross(up, n));
            up = Vector3.Normalize(Vector3.Cross(n, right));

            // Roll about the normal by p.Roll.
            float c = MathF.Cos(p.Roll), s = MathF.Sin(p.Roll);
            var rAxis = right * c + up * s;
            var uAxis = up * c - right * s;

            float half = p.Half;
            var tl = p.CentreEye - rAxis * half + uAxis * half;   // uv (0,0)
            var tr = p.CentreEye + rAxis * half + uAxis * half;   // uv (1,0)
            var br = p.CentreEye + rAxis * half - uAxis * half;   // uv (1,1)
            var bl = p.CentreEye - rAxis * half - uAxis * half;   // uv (0,1)

            var col = p.Col;
            verts[v] = new VertexPositionColorTexture(tl, col, new Vector2(0f, 0f));
            verts[v + 1] = new VertexPositionColorTexture(tr, col, new Vector2(1f, 0f));
            verts[v + 2] = new VertexPositionColorTexture(br, col, new Vector2(1f, 1f));
            verts[v + 3] = new VertexPositionColorTexture(bl, col, new Vector2(0f, 1f));

            indices[idxBase] = (short)v;
            indices[idxBase + 1] = (short)(v + 1);
            indices[idxBase + 2] = (short)(v + 2);
            indices[idxBase + 3] = (short)v;
            indices[idxBase + 4] = (short)(v + 2);
            indices[idxBase + 5] = (short)(v + 3);

            v += 4;
            idxBase += 6;
        }

        _effect.Texture = tex;
        _effect.World = Matrix.Identity;
        _effect.View = view;
        _effect.Projection = projection;
        _effect.CurrentTechnique.Passes[0].Apply();

        var gd = _effect.GraphicsDevice;
        gd.BlendState = _additive;
        gd.RasterizerState = _cullNone;
        gd.DepthStencilState = DepthStencilState.DepthRead;
        gd.DrawUserIndexedPrimitives(
            PrimitiveType.TriangleList, verts, 0, items.Count * 4, indices, 0, items.Count * 2);

        gd.BlendState = BlendState.Opaque;
        gd.DepthStencilState = DepthStencilState.Default;
        gd.RasterizerState = RasterizerState.CullCounterClockwise;
    }

    /// <summary>One quad spanned by two arbitrary world axes (P545 hull-hit
    /// flash decals): <see cref="CentreEye"/>, axis A / B half-vectors, colour.
    /// Generalises the billboard/patch forms — lets a quad lie along any
    /// surface frame (tangent decal) or with one edge along the surface normal
    /// (normal decal), exactly as native's <c>DrawDecal(…, forward, right)</c>.</summary>
    public readonly record struct AxisQuad(Vector3 CentreEye, Vector3 AxisA, Vector3 AxisB, Color Col);

    /// <summary>
    /// Draw every axis-spanning quad in one batched call, additive unless
    /// <paramref name="blend"/> says otherwise, each a
    /// parallelogram spanned by <see cref="AxisQuad.AxisA"/> × half and
    /// <see cref="AxisQuad.AxisB"/> × half (native's forward/right decal
    /// convention, engine/context.cpp Decal::GetVertices). Centres are
    /// eye-relative. Same single-draw batching and state hygiene as
    /// <see cref="Draw"/>.
    /// <paramref name="intensity"/> (FX2) scales the colour, past 1 for glowing particles.
    /// </summary>
    public void DrawAxisQuads(IReadOnlyList<AxisQuad> items, Texture2D tex, Matrix view, Matrix projection,
        BlendState? blend = null, float intensity = 1f)
    {
        if (items.Count == 0) return;

        _geometry.Get(items.Count, out var verts, out var indices);

        int v = 0, idxBase = 0;
        for (int i = 0; i < items.Count; i++)
        {
            var q = items[i];
            var tl = q.CentreEye - q.AxisA - q.AxisB;   // uv (0,0)
            var tr = q.CentreEye + q.AxisA - q.AxisB;   // uv (1,0)
            var br = q.CentreEye + q.AxisA + q.AxisB;   // uv (1,1)
            var bl = q.CentreEye - q.AxisA + q.AxisB;   // uv (0,1)

            var col = q.Col;
            verts[v] = new VertexPositionColorTexture(tl, col, new Vector2(0f, 0f));
            verts[v + 1] = new VertexPositionColorTexture(tr, col, new Vector2(1f, 0f));
            verts[v + 2] = new VertexPositionColorTexture(br, col, new Vector2(1f, 1f));
            verts[v + 3] = new VertexPositionColorTexture(bl, col, new Vector2(0f, 1f));

            indices[idxBase] = (short)v;
            indices[idxBase + 1] = (short)(v + 1);
            indices[idxBase + 2] = (short)(v + 2);
            indices[idxBase + 3] = (short)v;
            indices[idxBase + 4] = (short)(v + 2);
            indices[idxBase + 5] = (short)(v + 3);

            v += 4;
            idxBase += 6;
        }

        _effect.Texture = tex;
        _effect.World = Matrix.Identity;
        _effect.View = view;
        _effect.Projection = projection;
        _effect.DiffuseColor = new Vector3(intensity);
        _effect.CurrentTechnique.Passes[0].Apply();
        _effect.DiffuseColor = Vector3.One;

        var gd = _effect.GraphicsDevice;
        gd.BlendState = blend ?? _additive;
        gd.RasterizerState = _cullNone;
        gd.DepthStencilState = DepthStencilState.DepthRead;
        gd.DrawUserIndexedPrimitives(
            PrimitiveType.TriangleList, verts, 0, items.Count * 4, indices, 0, items.Count * 2);

        gd.BlendState = BlendState.Opaque;
        gd.DepthStencilState = DepthStencilState.Default;
        gd.RasterizerState = RasterizerState.CullCounterClockwise;
    }

    /// <summary>FX2 — draw ready-made quads (per-corner colours) with the same state hygiene.</summary>
    internal void DrawQuads(VertexPositionColorTexture[] verts, short[] indices, int quads, Texture2D tex,
        Matrix view, Matrix projection, BlendState blend) => DrawTriangles(verts, quads * 4, indices, quads * 2, tex, view, projection, blend);

    /// <summary>EG1, HX1 — the same for any indexed triangles.</summary>
    internal void DrawTriangles(VertexPositionColorTexture[] verts, int vertices, short[] indices, int triangles, Texture2D tex,
        Matrix view, Matrix projection, BlendState blend)
    {
        _effect.Texture = tex;
        _effect.World = Matrix.Identity;
        _effect.View = view;
        _effect.Projection = projection;
        _effect.CurrentTechnique.Passes[0].Apply();

        var gd = _effect.GraphicsDevice;
        gd.BlendState = blend;
        gd.RasterizerState = _cullNone;
        gd.DepthStencilState = DepthStencilState.DepthRead;
        gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, verts, 0, vertices, indices, 0, triangles);

        gd.BlendState = BlendState.Opaque;
        gd.DepthStencilState = DepthStencilState.Default;
        gd.RasterizerState = RasterizerState.CullCounterClockwise;
    }

    public void Dispose()
    {
        _effect.Dispose();
        _additive.Dispose();
        _premul.Dispose();
        _cullNone.Dispose();
    }
}
