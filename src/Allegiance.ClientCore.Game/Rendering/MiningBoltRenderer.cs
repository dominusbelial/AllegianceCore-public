using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>One mining ship's bolt for this frame: the native nose and tip in world units.</summary>
/// <param name="ShipId">The ship the bolt hangs off (native's per-<c>ThingSite</c> geo).</param>
/// <param name="Nose"><c>p1</c> — <see cref="MiningBoltGeometry.Endpoints"/>.</param>
/// <param name="Tip"><c>p2</c> — 100 units past the nose (<c>trekigc.cpp:2295</c>).</param>
public readonly record struct MiningBoltView(short ShipId, SimVec Nose, SimVec Tip);

/// <summary>
/// MB1 — draws native's mining lightning bolt (<c>effect/efgeo.cpp:858-980</c>
/// <c>BoltGeo</c>) as the additive, screen-space textured ribbon the original
/// game draws: the <c>lightningbmp</c> surface stretched along a midpoint-displaced
/// strip whose wobble is re-randomised every frame, 4 pixels wide, blended additively.
/// </summary>
/// <remarks>
/// <para><b>Why screen space.</b> Native draws the strip with
/// <c>SetLineWidth(4)</c> and <c>DrawLineStrip</c> (<c>efgeo.cpp:972-978</c>).
/// With a width other than the default the engine expands every segment into a
/// quad in <b>backbuffer pixels</b> (<c>engine/device3d.cpp:976-994</c> picks
/// <c>DrawLinesWithPolygons</c>, <c>:2494-2545</c> offsets each corner by
/// <c>0.5 &#183; width</c> pixels), so the bolt keeps a constant on-screen thickness
/// at any range. This renderer reproduces that exactly: the displaced world-space
/// strip is projected to pixels, the same quads are built there
/// (<see cref="MiningBoltGeometry.BuildQuads"/>), and one draw call covers every
/// visible miner with an orthographic pixel-space projection.</para>
/// <para><b>Amplitude and LOD.</b> <see cref="MiningBoltGeometry"/> carries the
/// native numbers: <c>size = 0.125 &#183; length</c>, halved per subdivision level,
/// with the level chosen by the projected image radius of that amplitude
/// (<c>efgeo.cpp:906-924</c>) and the flat vertex colour
/// <c>bright = min(1, lengthImage / 128)</c> (<c>:926-933</c>).</para>
/// <para><b>Texture.</b> <c>lightningbmp</c> resolved through the shared native
/// effect-texture cache (<see cref="NativeEffectTextures.LightningStem"/> — the
/// corpus' 16&#215;16 RGB565 <c>lightningbmp.mdl</c>); if it cannot be decoded the
/// shared soft sprite stands in, so the bolt is never invisible (logged once by
/// the cache).</para>
/// <para><b>Render state.</b> Additive SRCALPHA/ONE (native <c>BlendModeAdd</c>,
/// <c>engine/context.h:929</c>, <c>engine/RasterD3D9.cpp:295-302</c>), no depth
/// test (the strip is an additive overlay in front of the scene), cull-none.
/// Blend/depth/raster/sampler are restored afterwards so nothing leaks into the
/// passes that follow (P339 B2 / P568).</para>
/// </remarks>
public sealed class MiningBoltRenderer : IDisposable
{
    /// <summary>A hard ceiling on bolts per frame; native has one per visible miner.</summary>
    public const int MaxBolts = 64;

    private readonly GraphicsDevice _gd;
    private readonly NativeEffectTextures _native;
    private readonly BasicEffect _effect;
    private readonly BlendState _additive;
    private readonly DepthStencilState _noDepth;
    private readonly RasterizerState _cullNone;
    private readonly Random _random = new();

    // Per-frame scratch (never reallocated): the displaced strip, its projected
    // points, the native quad corners and the GPU buffers they expand into.
    private readonly SimVec[] _strip = new SimVec[MiningBoltGeometry.VertexCount(6)];
    private readonly MiningBoltGeometry.ScreenPoint[] _screen = new MiningBoltGeometry.ScreenPoint[MiningBoltGeometry.VertexCount(6)];
    private readonly MiningBoltGeometry.QuadVertex[] _quads = new MiningBoltGeometry.QuadVertex[MaxBolts * 64 * 4];
    private readonly ushort[] _quadIndices = new ushort[64 * 6];
    private VertexPositionColorTexture[] _verts = Array.Empty<VertexPositionColorTexture>();
    private short[] _indices = Array.Empty<short>();

    public MiningBoltRenderer(GraphicsDevice gd, NativeEffectTextures native)
    {
        _gd = gd;
        _native = native;
        _effect = new BasicEffect(gd) { TextureEnabled = true, VertexColorEnabled = true };
        _additive = new BlendState
        {
            ColorSourceBlend = Blend.SourceAlpha,
            AlphaSourceBlend = Blend.SourceAlpha,
            ColorDestinationBlend = Blend.One,
            AlphaDestinationBlend = Blend.One,
            ColorBlendFunction = BlendFunction.Add,
            AlphaBlendFunction = BlendFunction.Add,
        };
        _noDepth = new DepthStencilState { DepthBufferEnable = false, DepthBufferWriteEnable = false };
        _cullNone = new RasterizerState { CullMode = CullMode.None };
    }

    /// <summary>How many bolts the last <see cref="Draw"/> actually drew (proof/telemetry seam).</summary>
    public int LastDrawn { get; private set; }

    /// <summary>
    /// Draw every visible miner's bolt additively over the scene.
    /// <paramref name="cameraEye"/> is the camera's world position (subtracted so
    /// the vertices stay small, the P207 convention);
    /// <paramref name="view"/>/<paramref name="projection"/> are this frame's
    /// camera matrices. Every bolt re-randomises its displacement this frame, so a
    /// stationary miner's bolt flickers exactly like native's.
    /// </summary>
    public void Draw(IReadOnlyList<MiningBoltView> bolts, Vector3 cameraEye, Matrix view, Matrix projection)
    {
        LastDrawn = 0;
        if (bolts.Count == 0) return;

        var texture = _native.TextureFor(NativeEffectTextures.LightningStem) ?? _native.SoftFallback;
        int width = _gd.Viewport.Width;
        int height = _gd.Viewport.Height;
        if (width <= 0 || height <= 0) return;

        var eye = new SimVec(cameraEye.X, cameraEye.Y, cameraEye.Z);
        var cameraRight = new SimVec(view.M11, view.M21, view.M31);   // eye-space +X in world

        int verts = 0, indices = 0, drawn = 0;
        int count = Math.Min(bolts.Count, MaxBolts);
        for (int b = 0; b < count; b++)
        {
            var bolt = bolts[b];
            SimVec nose = bolt.Nose - eye;                 // camera-relative (P207 / P612b)
            SimVec tip = bolt.Tip - eye;
            SimVec forward = tip - nose;
            float length = forward.Length();               // efgeo.cpp:894
            if (length <= 1e-4f) continue;

            float size = MiningBoltGeometry.NativeSize * length;                 // efgeo.cpp:893
            float imageRadius = MathF.Max(
                MiningBoltGeometry.ImageRadius(nose, size, cameraRight, view, projection, width, height),
                MiningBoltGeometry.ImageRadius(tip, size, cameraRight, view, projection, width, height));
            int levels = MiningBoltGeometry.DisplacementLevels(imageRadius);     // efgeo.cpp:906-924
            int vertexCount = MiningBoltGeometry.VertexCount(levels);
            var strip = _strip.AsSpan(0, vertexCount);
            MiningBoltGeometry.Displace(nose, tip, size, levels, NextAngle, strip);

            // Project the strip; a bolt reaching behind the near plane is dropped
            // rather than smeared (native clips such geometry away).
            var screen = _screen.AsSpan(0, vertexCount);
            bool visible = true;
            for (int i = 0; i < vertexCount; i++)
            {
                if (MiningBoltGeometry.Project(strip[i], view, projection, width, height, out screen[i])) continue;
                visible = false;
                break;
            }
            if (!visible) continue;

            int quadStart = verts;
            int added = MiningBoltGeometry.BuildQuads(screen, MiningBoltGeometry.HalfWidthPixels,
                _quads.AsSpan(quadStart), _quadIndices);
            if (added == 0) continue;
            int addedIndices = added / 4 * 6;

            // Native's flat per-bolt colour (efgeo.cpp:926-933).
            float bright = MiningBoltGeometry.Brightness(imageRadius);
            var colour = new Color(bright, bright, bright, 1f);
            EnsureCapacity(verts + added, indices + addedIndices);
            for (int k = 0; k < added; k++)
            {
                var q = _quads[quadStart + k];
                _verts[verts + k] = new VertexPositionColorTexture(
                    new Vector3(q.X, q.Y, 0f), colour, new Vector2(q.U, q.V));
            }
            for (int k = 0; k < addedIndices; k++)
                _indices[indices + k] = (short)(_quadIndices[k] + quadStart);
            verts += added;
            indices += addedIndices;
            drawn++;
        }
        if (drawn == 0) return;

        _effect.Texture = texture;
        _effect.World = Matrix.Identity;
        _effect.View = Matrix.Identity;
        _effect.Projection = Matrix.CreateOrthographicOffCenter(0f, width, height, 0f, -1f, 1f);   // pixels, y down
        _effect.CurrentTechnique.Passes[0].Apply();

        var previousBlend = _gd.BlendState;
        var previousDepth = _gd.DepthStencilState;
        var previousRaster = _gd.RasterizerState;
        var previousSampler = _gd.SamplerStates[0];

        _gd.BlendState = _additive;
        _gd.DepthStencilState = _noDepth;
        _gd.RasterizerState = _cullNone;
        _gd.SamplerStates[0] = SamplerState.LinearClamp;
        _gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, _verts, 0, verts, _indices, 0, indices / 3);

        // Restore (P339 B2 — don't leak render state).
        _gd.BlendState = previousBlend;
        _gd.DepthStencilState = previousDepth;
        _gd.RasterizerState = previousRaster;
        _gd.SamplerStates[0] = previousSampler;
        LastDrawn = drawn;
    }

    /// <summary>Native <c>random(0, 2&#960;)</c> for one displaced vertex (<c>efgeo.cpp:951</c>).</summary>
    private float NextAngle() => _random.NextSingle() * MathF.PI * 2f;

    private void EnsureCapacity(int vertexCount, int indexCount)
    {
        if (_verts.Length < vertexCount) _verts = new VertexPositionColorTexture[Math.Max(vertexCount, _verts.Length * 2)];
        if (_indices.Length < indexCount) _indices = new short[Math.Max(indexCount, _indices.Length * 2)];
    }

    public void Dispose()
    {
        _effect.Dispose();
        _additive.Dispose();
        _noDepth.Dispose();
        _cullNone.Dispose();
    }
}
