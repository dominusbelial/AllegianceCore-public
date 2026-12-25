using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>NL1 — draws the lamps of looks A and B with ModelLamp.fx: at most two draw calls for all of them, the light on the
/// hulls and then the lamps. Nothing is allocated once the arrays have grown to the largest scene seen.</summary>
public sealed class ModelLampRenderer : IDisposable
{
    public const string ShaderPath = "Content/Shaders/ModelLamp.ogl.mgfxo";

    /// <summary>A lamp near the camera stops growing on the screen towards this many pixels at 1080 lines (its unit).</summary>
    public const float LargestPixels = 95f;

    private const int MaxQuads = 8000;   // 16-bit indices

    private struct Vertex : IVertexType
    {
        public Vector4 Position, Local, Place, Point, Light;
        public Color Main;

        public static readonly VertexDeclaration Declaration = new(
            new VertexElement(0, VertexElementFormat.Vector4, VertexElementUsage.Position, 0),
            new VertexElement(16, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 0),
            new VertexElement(32, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 1),
            new VertexElement(48, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 2),
            new VertexElement(64, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 3),
            new VertexElement(80, VertexElementFormat.Color, VertexElementUsage.Color, 0));
        readonly VertexDeclaration IVertexType.VertexDeclaration => Declaration;
    }

    /// <summary>What is there, plus itself times the light.</summary>
    private static readonly BlendState OnHull = new()
    {
        ColorSourceBlend = Blend.DestinationColor, ColorDestinationBlend = Blend.One,
        AlphaSourceBlend = Blend.Zero, AlphaDestinationBlend = Blend.One,
    };

    private readonly GraphicsDevice _gd;
    private readonly Effect _effect;
    private readonly EffectParameter _viewProj, _screen, _depth, _texel, _depthTexture;
    private readonly EffectTechnique _real, _cinema, _simple, _pool;
    private readonly Texture2D _farAway;
    private readonly RasterizerState _cullNone = new() { CullMode = CullMode.None };
    private Vertex[] _lamps = new Vertex[4 * 64], _pools = new Vertex[4 * 64];
    private short[] _indices = [];

    public ModelLampRenderer(Effect effect)
    {
        _effect = effect;
        _gd = effect.GraphicsDevice;
        _viewProj = P("ViewProj"); _screen = P("Screen"); _depth = P("Depth"); _texel = P("Texel"); _depthTexture = P("DepthTexture");
        _real = T("LampReal"); _cinema = T("LampCinema"); _simple = T("LampSimple"); _pool = T("Pool");
        _farAway = new Texture2D(_gd, 1, 1);
        _farAway.SetData([Color.White]);
    }

    private EffectParameter P(string name) => _effect.Parameters[name] ?? throw new InvalidOperationException($"ModelLamp shader has no {name}");
    private EffectTechnique T(string name) => _effect.Techniques[name] ?? throw new InvalidOperationException($"ModelLamp shader has no technique {name}");

    /// <summary>Lamps, pools and draw calls of the last <see cref="Draw"/> (for proofs).</summary>
    public (int Lamps, int Pools, int Calls) Last { get; private set; }

    /// <summary>How large a lamp's unit is on the screen when it would be <paramref name="pixels"/>: the same far away, and
    /// never more than <paramref name="largest"/>.</summary>
    public static float ScreenUnit(float pixels, float largest) => pixels / MathF.Sqrt(1f + pixels * pixels / (largest * largest));

    /// <param name="simple">Low effects: the lamp and a small halo only.</param>
    public void Draw(ModelLightsLook look, List<LampView> lamps, in Matrix view, in Matrix projection, SoftParticleContext? soft, bool simple)
    {
        Last = default;
        if (lamps.Count == 0 || look == ModelLightsLook.Classic) return;
        if (_lamps.Length < lamps.Count * 4)
        {
            int want = Math.Max(lamps.Count * 4, _lamps.Length * 2);
            _lamps = new Vertex[want]; _pools = new Vertex[want];
        }
        // Without true depth (Enhanced holds something else there, LinearDepth.DepthWorldView) the hull cuts the light sharply,
        // and there is no light on the hull.
        var scene = !simple && soft is { TrueDepth: true, Depth: not null } ? soft : null;
        int width = _gd.Viewport.Width, height = _gd.Viewport.Height;
        // The world is camera-relative; an eye of a headset sits a little beside its origin.
        var axes = CameraAxes.From(view);
        Vector3 right = axes.Right, up = axes.Up, forward = -axes.Backward;
        var eye = -(right * view.M41 + up * view.M42 + axes.Backward * view.M43);
        float pixelAtUnit = 2f / (MathF.Max(projection.M22, 1e-4f) * Math.Max(height, 1));
        float largest = LargestPixels * height / 1080f;
        bool cinema = look == ModelLightsLook.Cinema;
        float reachX = simple ? 0.98f : cinema ? 2.75f : 1.28f, reachY = simple ? 0.98f : cinema ? 1.95f : 1.28f;
        float poolRadius = ModelLamp.PoolRadius(look), poolLight = cinema ? 2.1f : 1.7f;
        int quads = 0, pools = 0;
        for (int i = 0; i < lamps.Count; i++)
        {
            var lamp = lamps[i];
            var to = lamp.Position - eye;
            float away = Vector3.Dot(to, forward);
            float fade = EffectLooks.Smooth(0.7f, 2.4f, away / lamp.Unit) * lamp.Alpha;
            if (fade <= 0f) continue;
            float x = Vector3.Dot(to, right) / away, y = Vector3.Dot(to, up) / away;
            float pixel = pixelAtUnit * away, pixels = lamp.Unit / pixel;
            float ndcX = x * projection.M11 - projection.M31, ndcY = y * projection.M22 - projection.M32;
            var place = new Vector2(ndcX * 0.5f + 0.5f, 0.5f - ndcY * 0.5f);
            var main = new Color(lamp.Rgb.X, lamp.Rgb.Y, lamp.Rgb.Z, 1f);

            float unit = ScreenUnit(pixels, largest) * pixel;
            // The quad never gets smaller than a few pixels, or a lamp far away would be cut to a square.
            float half = MathF.Max(1f, 2.2f * pixel / (unit * reachY));
            float fine = EffectLooks.Smooth(5f, 16f, pixels);
            float wide = cinema && !simple ? MathHelper.Lerp(reachY, reachX, lamp.Flash > 0f && fine > 0f ? 1f : 0f) : reachX;
            if (OnScreen(ndcX, ndcY, wide * half * unit * projection.M11 / away, reachY * half * unit * projection.M22 / away))
                Quad(_lamps, quads++, lamp.Position, wide * half * unit, reachY * half * unit, unit, Depth(lamp.Position - forward * (unit * (scene is null ? 0.6f : 1.4f)), view, projection),
                    new Vector4(lamp.Light * fade, lamp.Flash * fade, fine, MathHelper.Lerp(0.35f, 1f, lamp.Pool)), 0f);

            float shine = EffectLooks.Smooth(3f, 8f, pixels) * EffectLooks.Smooth(1f, 2f, away / (lamp.Unit * poolRadius));
            if (scene is null || shine <= 0f) continue;
            float size = lamp.Unit * poolRadius * 1.15f;
            if (OnScreen(ndcX, ndcY, size * projection.M11 / away, size * projection.M22 / away))
                Quad(_pools, pools++, lamp.Position, size, size, lamp.Unit, 0f, new Vector4(0f, 0f, fine, lamp.Light * fade * shine * lamp.Pool * poolLight), poolRadius);

            void Quad(Vertex[] into, int quad, Vector3 centre, float halfX, float halfY, float unitSize, float deep, Vector4 light, float radius)
            {
                for (int c = 0; c < 4; c++)
                {
                    float sx = (c & 1) == 0 ? -halfX : halfX, sy = c < 2 ? halfY : -halfY;
                    ref var v = ref into[quad * 4 + c];
                    v.Position = new Vector4(centre + right * sx + up * sy, deep);
                    v.Local = new Vector4(sx / unitSize, sy / unitSize, pixel / unitSize, away);
                    v.Place = new Vector4(place.X, place.Y, unitSize, radius);
                    v.Point = new Vector4(x + sx / away, y + sy / away, x, y);
                    v.Light = light;
                    v.Main = main;
                }
            }
        }
        if (quads == 0 && pools == 0) return;

        var (blend, depthState, raster) = (_gd.BlendState, _gd.DepthStencilState, _gd.RasterizerState);
        var sampler = _gd.SamplerStates[0];
#if BROWSER
        bool mirrored = DepthTextureBinding.RowsMirrored(_gd);
#else
        bool mirrored = _gd.RenderTargetCount == 0;   // DepthTextureBinding.RowsMirrored, which allocates
#endif
        _viewProj.SetValue(view * projection);
        _screen.SetValue(new Vector4(DepthTextureBinding.InvViewport(width, height, mirrored), 0f, mirrored ? 1f : 0f));
        _depth.SetValue(scene is { } s ? new Vector4(s.Near, s.Far - s.Near, 1f, 0f) : new Vector4(0f, 1e9f, 0f, 0f));
        _texel.SetValue(new Vector4(1f / width, 1f / height, 2f / (width * projection.M11), 2f / (height * projection.M22)));
        _depthTexture.SetValue(scene?.Depth ?? _farAway);
        _gd.RasterizerState = _cullNone;
        int calls = 0;
        Batch(_pool, _pools, pools, OnHull, DepthStencilState.None);
        Batch(simple ? _simple : cinema ? _cinema : _real, _lamps, quads, ShieldHitRenderer.Screen, DepthStencilState.DepthRead);
        _gd.BlendState = blend;
        _gd.DepthStencilState = depthState;
        _gd.RasterizerState = raster;
        if (scene is { } bound) DepthTextureBinding.UnbindDepth(_gd, bound.Depth);   // or the next depth pass reads what it writes
        _gd.SamplerStates[0] = sampler;
        Last = (quads, pools, calls);

        void Batch(EffectTechnique technique, Vertex[] vertices, int count, BlendState mix, DepthStencilState test)
        {
            if (count == 0) return;
            Indices(Math.Min(count, MaxQuads));
            _gd.BlendState = mix;
            _gd.DepthStencilState = test;
            _effect.CurrentTechnique = technique;
            technique.Passes[0].Apply();
            for (int first = 0; first < count; first += MaxQuads)
            {
                int part = Math.Min(count - first, MaxQuads);
                _gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, vertices, first * 4, part * 4, _indices, 0, part * 2, Vertex.Declaration);
                calls++;
            }
        }
    }

    private static bool OnScreen(float x, float y, float halfX, float halfY) => MathF.Abs(x) < 1f + halfX && MathF.Abs(y) < 1f + halfY;

    /// <summary>Normalised depth of a point; the near plane for one in front of it.</summary>
    private static float Depth(Vector3 p, in Matrix view, in Matrix projection)
    {
        float z = p.X * view.M13 + p.Y * view.M23 + p.Z * view.M33 + view.M43;
        return z >= -1e-3f ? 0f : Math.Clamp((z * projection.M33 + projection.M43) / -z, 0f, 1f);
    }

    private void Indices(int quads)
    {
        int have = _indices.Length / 6;
        if (have >= quads) return;
        int want = Math.Min(MaxQuads, Math.Max(quads, Math.Max(have * 2, 64)));
        Array.Resize(ref _indices, want * 6);
        for (int q = have; q < want; q++)
        {
            int i = q * 6, v = q * 4;
            _indices[i] = (short)v; _indices[i + 1] = (short)(v + 1); _indices[i + 2] = (short)(v + 2);
            _indices[i + 3] = (short)(v + 2); _indices[i + 4] = (short)(v + 1); _indices[i + 5] = (short)(v + 3);
        }
    }

    public void Dispose()
    {
        _farAway.Dispose();
        _cullNone.Dispose();
    }
}
