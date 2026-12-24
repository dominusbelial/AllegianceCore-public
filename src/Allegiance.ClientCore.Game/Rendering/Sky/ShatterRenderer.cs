using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Vec = System.Numerics.Vector3;

namespace Allegiance.ClientCore.MonoGame.Rendering.Sky;

/// <summary>SK3D — draws Shatter and its ring with <c>PlanetShatter.fx</c>, for <see cref="PlanetRenderer"/>, which holds the maps. Order: the
/// far part of the ring, the globe, the near part of the ring.</summary>
internal sealed class ShatterRenderer : IDisposable
{
    public const string ShaderPath = "Content/Shaders/PlanetShatter.ogl.mgfxo";
    private const int RingPieces = 128;
    /// <summary>Steps of a ground pixel toward the sun, normally and for weak cards.</summary>
    private const float ShadowSteps = 34f, FewShadowSteps = 10f;
    /// <summary>How far away the middle of the planet is drawn. Only its direction and width show.</summary>
    private const float Away = 5000f;

    private readonly GraphicsDevice _gd;
    private readonly Effect _effect;
    private readonly EffectParameter _viewProj, _eye, _sun, _sunColour, _rock, _band, _rubble, _show, _colour, _height, _rough, _ringMap;
    private readonly EffectTechnique _ground, _ring, _depth;
    private readonly VertexBuffer _corners, _ringCorners;
    private readonly IndexBuffer _triangles;
    private static readonly VertexDeclaration Layout = new(new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0));
    private static readonly BlendState Unseen = new() { ColorWriteChannels = ColorWriteChannels.None };
    private static readonly DepthStencilState Nearest = new() { DepthBufferEnable = true, DepthBufferWriteEnable = false, DepthBufferFunction = CompareFunction.LessEqual };
    // A hair farther away, so that the second drawing of the same triangle always passes.
    private static readonly RasterizerState Behind = new() { CullMode = CullMode.CullCounterClockwiseFace, DepthBias = 0.00001f };

    public ShatterRenderer(GraphicsDevice gd, Effect effect, Vec[] corners)
    {
        (_gd, _effect) = (gd, effect);
        (_viewProj, _eye, _sun, _sunColour) = (P("ViewProj"), P("Eye"), P("Sun"), P("SunColour"));
        (_rock, _band, _rubble, _show) = (P("Rock"), P("Band"), P("Rubble"), P("Show"));
        (_colour, _height, _rough, _ringMap) = (P("ColourTexture"), P("HeightTexture"), P("RoughTexture"), P("RingTexture"));
        (_ground, _ring, _depth) = (T("Shatter"), T("ShatterRing"), T("ShatterDepth"));

        _corners = new(gd, Layout, corners.Length, BufferUsage.WriteOnly);
        _corners.SetData(corners);
        var triangles = ShatterMesh.Triangles();
        _triangles = new(gd, IndexElementSize.SixteenBits, triangles.Length, BufferUsage.WriteOnly);
        _triangles.SetData(triangles);
        var ring = new Vec[2 * RingPieces + 2];
        // The outer edge a little farther out, so that the straight pieces do not cut into the round band.
        float outer = ShatterRing.Outer / MathF.Cos(MathF.PI / RingPieces);
        for (int i = 0; i <= RingPieces; i++)
        {
            float a = 2f * MathF.PI * (i % RingPieces) / RingPieces;
            var way = new Vec(MathF.Cos(a), 0f, MathF.Sin(a));
            (ring[2 * i], ring[2 * i + 1]) = (way * ShatterRing.Inner, way * outer);
        }
        _ringCorners = new(gd, Layout, ring.Length, BufferUsage.WriteOnly);
        _ringCorners.SetData(ring);
    }

    private EffectParameter P(string name) => _effect.Parameters[name] ?? throw new InvalidOperationException($"the shader of Shatter has no {name}");
    private EffectTechnique T(string name) => _effect.Techniques[name] ?? throw new InvalidOperationException($"the shader of Shatter has no technique {name}");

    /// <summary>What <see cref="PlanetRenderer.Draw"/> has worked out for this frame.</summary>
    /// <param name="Light">Colour of the sun on the planet.</param>
    /// <param name="Pixel">Angle of one pixel.</param>
    internal readonly record struct View((Vec X, Vec Y, Vec Z) Axes, PlanetNumbers Numbers, Vec Light, double Turned, float Pixel, float HalfFace, float Dim, float Opacity, bool Cheap);

    public void Draw(SkyDraw sky, PlanetLook planet, in View view, Texture?[] maps)
    {
        var (x, y, z) = view.Axes;
        Vector3 Local(Vec v) => new(Vec.Dot(v, x), Vec.Dot(v, y), Vec.Dot(v, z));
        float distance = ShatterRing.Ground / MathF.Sin(planet.HalfAngle), scale = Away / distance;
        var middle = planet.Direction * Away;
        // Planet space to the world, whose origin is the viewer.
        var place = new Matrix(x.X * scale, x.Y * scale, x.Z * scale, 0f, y.X * scale, y.Y * scale, y.Z * scale, 0f,
            z.X * scale, z.Y * scale, z.Z * scale, 0f, middle.X, middle.Y, middle.Z, 1f);
        _viewProj.SetValue(place * sky.View * sky.Projection);
        _eye.SetValue(new Vector4(Local(-planet.Direction) * distance, view.Pixel));
        _sun.SetValue(new Vector4(Local(sky.Look.SunDirection), view.Numbers.Sun.X));
        _sunColour.SetValue(new Vector4(view.Light.X, view.Light.Y, view.Light.Z, view.Numbers.Glint));
        _rock.SetValue(new Vector4(view.Numbers.Shape.X, view.HalfFace, view.Numbers.Dusk.W, view.Cheap ? FewShadowSteps : ShadowSteps));
        _band.SetValue(new Vector4(ShatterRing.Inner, ShatterRing.Outer, ShatterRing.Shadow, ShatterRing.Shine));
        _rubble.SetValue(new Vector4(ShatterRing.Rubble.X, ShatterRing.Rubble.Y, ShatterRing.Rubble.Z, ShatterRing.Turned(view.Turned)));
        _colour.SetValue(maps[0]); _height.SetValue(maps[1]); _rough.SetValue(maps[6]); _ringMap.SetValue(maps[7]);

        var (depth, raster) = (_gd.DepthStencilState, _gd.RasterizerState);
        try
        {
            Ring(1f, view);
            _show.SetValue(new Vector4(view.Dim, view.Opacity, 0f, 0f));
            _gd.SetVertexBuffer(_corners);
            _gd.Indices = _triangles;
            // The nearest side of the globe first, without a picture: the long shader then runs once for each pixel.
            (_gd.BlendState, _gd.DepthStencilState, _gd.RasterizerState) = (Unseen, DepthStencilState.Default, Behind);
            Globe(_depth);
            (_gd.BlendState, _gd.DepthStencilState, _gd.RasterizerState) = (BlendState.AlphaBlend, Nearest, RasterizerState.CullCounterClockwise);
            Globe(_ground);
            // Nothing of the sky may hide a ship. The sky is drawn first, so nothing else is in the depth yet.
            _gd.Clear(ClearOptions.DepthBuffer, Color.Transparent, 1f, 0);
            Ring(-1f, view);
        }
        finally
        {
            (_gd.DepthStencilState, _gd.RasterizerState) = (depth, raster);
            _gd.SetVertexBuffer(null);
            _gd.Indices = null;
        }
    }

    private void Ring(float part, in View view)
    {
        _show.SetValue(new Vector4(view.Dim, view.Opacity, part, 0f));
        (_gd.BlendState, _gd.DepthStencilState, _gd.RasterizerState) = (BlendState.AlphaBlend, DepthStencilState.None, RasterizerState.CullNone);
        _effect.CurrentTechnique = _ring;
        _ring.Passes[0].Apply();
        _gd.SetVertexBuffer(_ringCorners);
        _gd.DrawPrimitives(PrimitiveType.TriangleStrip, 0, 2 * RingPieces);
    }

    private void Globe(EffectTechnique technique)
    {
        _effect.CurrentTechnique = technique;
        technique.Passes[0].Apply();
        for (int face = 0; face < 6; face++)
            _gd.DrawIndexedPrimitives(PrimitiveType.TriangleList, face * ShatterMesh.PerFace, 0, ShatterMesh.Cells * ShatterMesh.Cells * 2);
    }

    /// <summary>Let go of the maps before they are freed.</summary>
    public void Forget() { foreach (var map in (ReadOnlySpan<EffectParameter>)[_colour, _height, _rough, _ringMap]) map.SetValue((Texture?)null); }

    public void Dispose()
    {
        Forget();
        _corners.Dispose(); _ringCorners.Dispose(); _triangles.Dispose();   // the effect belongs to the shader cache
    }
}
