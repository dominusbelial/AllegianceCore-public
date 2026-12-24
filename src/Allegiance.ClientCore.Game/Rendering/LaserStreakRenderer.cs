using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using XnaVec = Microsoft.Xna.Framework.Vector3;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// P1164 — draws the Crystal Lance beams of <see cref="CrystalLanceBeams"/> (not native).
/// The numbers are the look the owner approved on 2026-11-05; do not tune them without asking.
/// Each streak is a camera-facing ribbon from tail to head with a generated
/// cross-section (thin hot core inside a soft glow). Width is
/// clamped per vertex to a minimum on-screen size, so a far shot stays a crisp
/// thread instead of shrinking away, while a near
/// shot keeps its world-space body. Additive and depth-read only, like the other
/// translucent passes. Positions are camera-relative.
/// </summary>
public sealed class LaserStreakRenderer : IDisposable
{
    private const int Segments = 8;
    private const float StartTaper = 8f;

    private readonly GraphicsDevice _gd;
    private readonly BasicEffect _effect;
    private readonly Texture2D _ribbonTex;
    private readonly Texture2D _coreTex;
    private readonly Texture2D _glintTex;
    private readonly Texture2D _whiteTex;
    private VertexPositionColorTexture[] _ribbon = new VertexPositionColorTexture[4096];
    // Same quads as _ribbon, coloured white-hot: the lightsaber core drawn inside the red glow.
    private VertexPositionColorTexture[] _core = new VertexPositionColorTexture[4096];
    private VertexPositionColorTexture[] _glint = new VertexPositionColorTexture[1024];
    private int[] _ribbonIdx = new int[8192];
    private int[] _glintIdx = new int[1536];
    private int _ribbonVerts, _ribbonIndices, _glintVerts, _glintIndices;
    private float _pixelAtUnit;
    private XnaVec _viewRight, _viewUp;

    public LaserStreakRenderer(GraphicsDevice gd)
    {
        _gd = gd;
        _effect = new BasicEffect(gd) { VertexColorEnabled = true, TextureEnabled = true, LightingEnabled = false };
        _ribbonTex = BuildRibbonTexture(gd);
        _coreTex = BuildCoreTexture(gd);
        _glintTex = BuildGlintTexture(gd);
        _whiteTex = new Texture2D(gd, 1, 1);
        _whiteTex.SetData(new[] { Color.White });
    }

    /// <summary>Keeps the brightest value that is already there or 1, whichever is less.</summary>
    private static readonly BlendState ClampToOne = new()
    {
        ColorSourceBlend = Blend.One, ColorDestinationBlend = Blend.One, ColorBlendFunction = BlendFunction.Min,
        AlphaSourceBlend = Blend.One, AlphaDestinationBlend = Blend.One, AlphaBlendFunction = BlendFunction.Min,
    };

    /// <summary>World width of the glow quad, and the smallest on-screen width of
    /// that quad in pixels. The core is about a fifth of the quad.</summary>
    public const float WorldWidth = 1.5f;
    public const float MinPixels = 5f;
    /// <summary>Colour of the hot centre line.</summary>
    public static readonly XnaVec CoreColor = new(1f, 0.85f, 0.8f);
    /// <summary>P1189 — the same for a blue beam, the Cure Lance's.</summary>
    public static readonly XnaVec BlueCoreColor = new(0.8f, 0.9f, 1f);

    private static XnaVec HotCore(XnaVec beam) => CrystalLanceBeams.IsBlue(beam) ? BlueCoreColor : CoreColor;

    public void Begin(Matrix view, Matrix projection, int viewportHeight)
    {
        _ribbonVerts = _ribbonIndices = _glintVerts = _glintIndices = 0;
        _pixelAtUnit = 2f / (MathF.Max(projection.M22, 1e-4f) * MathF.Max(viewportHeight, 1));
        _viewRight = new XnaVec(view.M11, view.M21, view.M31);
        _viewUp = new XnaVec(view.M12, view.M22, view.M32);
    }

    /// <summary>Queue one streak.</summary>
    public void Add(XnaVec tail, XnaVec head, XnaVec baseColor)
    {
        var axis = head - tail;
        float length = axis.Length();
        if (length < 1e-3f) return;
        var dir = axis / length;

        Reserve(ref _ribbon, _ribbonVerts + (Segments + 1) * 2);
        Reserve(ref _core, _ribbonVerts + (Segments + 1) * 2);
        Reserve(ref _ribbonIdx, _ribbonIndices + Segments * 6);
        int start = _ribbonVerts;
        var core = HotCore(baseColor);
        for (int i = 0; i <= Segments; i++)
        {
            // Ring 1 sits a few units out, so the taper below stays short on a long beam.
            float t = i == 0 ? 0f : i == 1 ? MathF.Min(StartTaper / length, 0.5f / Segments)
                : (i - 1) / (float)(Segments - 1);         // 0 tail, 1 head
            var p = tail + axis * t;
            var side = XnaVec.Cross(dir, p);
            float sideLen = side.Length();
            side = sideLen > 1e-3f ? side / sideLen : _viewRight;
            float half = 0.5f * MathF.Max(WorldWidth, MinPixels * _pixelAtUnit * p.Length());

            // A constant light: the same energy along the whole beam.
            // The start fades in rather than narrowing: a tapered quad skews the
            // cross-section between its two triangles and kinks the core into an S.
            var color = new Color(i == 0 ? XnaVec.Zero : baseColor);
            var hot = new Color(i == 0 ? XnaVec.Zero : core);
            _core[_ribbonVerts] = new VertexPositionColorTexture(p - side * half, hot, new Vector2(t, 0f));
            _ribbon[_ribbonVerts++] = new VertexPositionColorTexture(p - side * half, color, new Vector2(t, 0f));
            _core[_ribbonVerts] = new VertexPositionColorTexture(p + side * half, hot, new Vector2(t, 1f));
            _ribbon[_ribbonVerts++] = new VertexPositionColorTexture(p + side * half, color, new Vector2(t, 1f));
        }
        for (int i = 0; i < Segments; i++)
        {
            int a = start + i * 2;
            _ribbonIdx[_ribbonIndices++] = a;
            _ribbonIdx[_ribbonIndices++] = a + 1;
            _ribbonIdx[_ribbonIndices++] = a + 2;
            _ribbonIdx[_ribbonIndices++] = a + 1;
            _ribbonIdx[_ribbonIndices++] = a + 3;
            _ribbonIdx[_ribbonIndices++] = a + 2;
        }
    }

    /// <summary>A soft flash, used at impacts.</summary>
    public void AddGlint(XnaVec centre, float worldSize, float minPixels, XnaVec color)
    {
        float half = 0.5f * MathF.Max(worldSize, minPixels * _pixelAtUnit * centre.Length());
        var r = _viewRight * half;
        var u = _viewUp * half;
        var c = new Color(color);
        Reserve(ref _glint, _glintVerts + 4);
        Reserve(ref _glintIdx, _glintIndices + 6);
        int v = _glintVerts;
        _glint[v] = new VertexPositionColorTexture(centre - r + u, c, new Vector2(0f, 0f));
        _glint[v + 1] = new VertexPositionColorTexture(centre + r + u, c, new Vector2(1f, 0f));
        _glint[v + 2] = new VertexPositionColorTexture(centre + r - u, c, new Vector2(1f, 1f));
        _glint[v + 3] = new VertexPositionColorTexture(centre - r - u, c, new Vector2(0f, 1f));
        _glintVerts += 4;
        _glintIdx[_glintIndices++] = v;
        _glintIdx[_glintIndices++] = v + 1;
        _glintIdx[_glintIndices++] = v + 2;
        _glintIdx[_glintIndices++] = v;
        _glintIdx[_glintIndices++] = v + 2;
        _glintIdx[_glintIndices++] = v + 3;
        _glintVerts = v + 4;
    }

    /// <summary>Draw everything queued since <see cref="Begin"/>. <paramref name="floatTarget"/>: the scene
    /// goes to the HDR target, which does not stop at 1 the way an 8-bit one does. Without the clamp the red
    /// layers add up to 3 and the output curve scales the white core down to pink.</summary>
    public void Draw(Matrix view, Matrix projection, bool floatTarget)
    {
        if (_ribbonIndices == 0 && _glintIndices == 0) return;
        _effect.View = view;
        _effect.Projection = projection;
        _effect.World = Matrix.Identity;
        _gd.BlendState = BlendState.Additive;
        _gd.DepthStencilState = DepthStencilState.DepthRead;
        _gd.RasterizerState = RasterizerState.CullNone;
        _gd.SamplerStates[0] = SamplerState.LinearClamp;

        if (_ribbonIndices > 0)
        {
            _effect.Texture = _ribbonTex;
            _effect.CurrentTechnique.Passes[0].Apply();
            // Twice, additively: colour bytes clamp at 1, so this is what lets the
            // glow saturate to a hot red rather than sit at the core's value.
            _gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, _ribbon, 0, _ribbonVerts, _ribbonIdx, 0, _ribbonIndices / 3);
            _gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, _ribbon, 0, _ribbonVerts, _ribbonIdx, 0, _ribbonIndices / 3);
            _effect.Texture = _coreTex;
            _effect.CurrentTechnique.Passes[0].Apply();
            _gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, _core, 0, _ribbonVerts, _ribbonIdx, 0, _ribbonIndices / 3);
        }
        if (_glintIndices > 0)
        {
            _effect.Texture = _glintTex;
            _effect.CurrentTechnique.Passes[0].Apply();
            _gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, _glint, 0, _glintVerts, _glintIdx, 0, _glintIndices / 3);
        }
        if (floatTarget)
        {
            // Every layer only adds, so one clamp at the end equals the 8-bit clamp after each.
            _gd.BlendState = ClampToOne;
            _effect.VertexColorEnabled = false;
            _effect.Texture = _whiteTex;
            _effect.CurrentTechnique.Passes[0].Apply();
            if (_ribbonIndices > 0)
                _gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, _ribbon, 0, _ribbonVerts, _ribbonIdx, 0, _ribbonIndices / 3);
            if (_glintIndices > 0)
                _gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, _glint, 0, _glintVerts, _glintIdx, 0, _glintIndices / 3);
            _effect.VertexColorEnabled = true;
        }

        _gd.BlendState = BlendState.Opaque;
        _gd.DepthStencilState = DepthStencilState.Default;
        _gd.RasterizerState = RasterizerState.CullCounterClockwise;
    }

    private static void Reserve<T>(ref T[] buffer, int needed)
    {
        if (needed > buffer.Length) Array.Resize(ref buffer, Math.Max(needed, buffer.Length * 2));
    }

    private static Texture2D BuildRibbonTexture(GraphicsDevice gd)
    {
        const int size = 64;
        var pixels = new Color[size];
        for (int y = 0; y < size; y++)
        {
            float v = (y + 0.5f) / size * 2f - 1f;
            float core = MathF.Exp(-v * v / (0.16f * 0.16f));
            float glow = 0.5f * MathF.Exp(-v * v / (0.5f * 0.5f));
            float edge = Math.Clamp((1f - MathF.Abs(v)) * 6f, 0f, 1f);
            pixels[y] = new Color(new XnaVec(Math.Clamp((core + glow) * edge, 0f, 1f)));
        }
        var tex = new Texture2D(gd, 1, size);
        tex.SetData(pixels);
        return tex;
    }

    /// <summary>The white-hot centre line: a narrow profile, a third of the red core.</summary>
    private static Texture2D BuildCoreTexture(GraphicsDevice gd)
    {
        const int size = 64;
        var pixels = new Color[size];
        for (int y = 0; y < size; y++)
        {
            float v = (y + 0.5f) / size * 2f - 1f;
            pixels[y] = new Color(new XnaVec(MathF.Exp(-v * v / (0.06f * 0.06f))));
        }
        var tex = new Texture2D(gd, 1, size);
        tex.SetData(pixels);
        return tex;
    }

    private static Texture2D BuildGlintTexture(GraphicsDevice gd)
    {
        const int size = 64;
        var pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) / size * 2f - 1f;
                float dy = (y + 0.5f) / size * 2f - 1f;
                float r2 = dx * dx + dy * dy;
                float core = MathF.Exp(-r2 / 0.012f);
                float glow = 0.3f * MathF.Exp(-r2 / 0.14f);
                // Four thin spikes: a crystal glint rather than a round spark.
                float spike = 0.7f * (MathF.Exp(-dy * dy / 0.0006f) * MathF.Exp(-MathF.Abs(dx) * 3.5f)
                                      + MathF.Exp(-dx * dx / 0.0006f) * MathF.Exp(-MathF.Abs(dy) * 3.5f));
                float edge = Math.Clamp((1f - MathF.Sqrt(r2)) * 4f, 0f, 1f);
                pixels[y * size + x] = new Color(new XnaVec(Math.Clamp((core + glow + spike) * edge, 0f, 1f)));
            }
        var tex = new Texture2D(gd, size, size);
        tex.SetData(pixels);
        return tex;
    }

    public void Dispose()
    {
        _ribbonTex.Dispose();
        _coreTex.Dispose();
        _whiteTex.Dispose();
        _glintTex.Dispose();
        _effect.Dispose();
    }
}
