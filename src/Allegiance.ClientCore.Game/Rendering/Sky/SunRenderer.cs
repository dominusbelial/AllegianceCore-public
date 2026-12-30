using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Graphics.PackedVector;

namespace Allegiance.ClientCore.MonoGame.Rendering.Sky;

/// <summary>
/// SU1 — draws a sector's sun (<see cref="SunLook"/>): a core brighter than white, a halo and a glow across half the sky, and the
/// faint light over whatever stands in front of it. Three round pictures in float precision, so there are no steps, on squares at
/// the sun's direction. It uses only effects that MonoGame brings along, so it is the same on every head.
/// <para>How much of the sun is covered (<see cref="Visibility"/>) is a texture of one texel that the graphics card made itself
/// and multiplies in itself: the processor never asks for it and so never waits.</para>
/// </summary>
internal sealed class SunRenderer : IDisposable
{
    private struct Corner(Vector3 position, Vector2 uv) : IVertexType
    {
        public Vector3 Position = position;
        public Vector2 Picture = uv;
        public Vector2 Seen = new(0.5f);
        private static readonly VertexDeclaration Layout = new(
            new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0),
            new VertexElement(12, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 0),
            new VertexElement(20, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 1));
        readonly VertexDeclaration IVertexType.VertexDeclaration => Layout;
    }

    // Adds light but never past white: for what lies over the scene. Not for the sky: over the core, which is brighter than white,
    // the factor is below 0 and the glow would take its own colour out of the sun (a gold sun got a cyan middle).
    private static readonly BlendState Screen = new()
    {
        ColorSourceBlend = Blend.InverseDestinationColor, ColorDestinationBlend = Blend.One,
        AlphaSourceBlend = Blend.Zero, AlphaDestinationBlend = Blend.One,
    };
    private static readonly BlendState Add = new()
    {
        ColorSourceBlend = Blend.One, ColorDestinationBlend = Blend.One, AlphaSourceBlend = Blend.Zero, AlphaDestinationBlend = Blend.One,
    };

    // Takes light away: dest * (1 - source).
    private static readonly BlendState Darken = new()
    {
        ColorSourceBlend = Blend.Zero, ColorDestinationBlend = Blend.InverseSourceColor, AlphaSourceBlend = Blend.Zero, AlphaDestinationBlend = Blend.One,
    };

    private readonly GraphicsDevice _gd;
    private readonly DualTextureEffect _effect;
    private readonly Texture2D _white, _core, _halo, _wide, _veil, _shade;
    private readonly Corner[] _quad = new Corner[4];

    public SunRenderer(GraphicsDevice gd)
    {
        _gd = gd;
        _effect = new DualTextureEffect(gd) { VertexColorEnabled = false, FogEnabled = false, World = Matrix.Identity };
        _white = new Texture2D(gd, 1, 1);
        _white.SetData([Color.White]);
        _core = Round(gd, 128, r => SunProfile.Core(r * SunProfile.CoreEnd));
        _halo = Round(gd, 256, r => SunProfile.Halo(r * SunProfile.HaloEnd));
        _wide = Round(gd, 256, r => SunProfile.Wide(Degrees(r, SunProfile.WideEnd)));
        _veil = Round(gd, 256, r => SunProfile.Veil(Degrees(r, SunProfile.VeilEnd)));
        _shade = Round(gd, 64, r => { float t = Math.Clamp((1f - r) / 0.55f, 0f, 1f); return t * t * (3f - 2f * t); });
        // The square is flat, so distance on it is the tangent of the angle.
        static float Degrees(float r, float end) => MathHelper.ToDegrees(MathF.Atan(r * MathF.Tan(MathHelper.ToRadians(end))));
    }

    public SunGlare Glare { get; set; } = SunGlare.Normal;
    /// <summary>The cheap form for weak cards and the browser: disc and halo only, nothing that fills the screen.</summary>
    public bool Cheap { get; set; }
    /// <summary>One texel: how much of the sun is uncovered. Null: not tested, so everything shows.</summary>
    public Texture2D? Visibility { get; set; }
    /// <summary>The same, but never quite dark: the wide glow is light scattered all over the sky and stays when the sun is covered.</summary>
    public Texture2D? WideVisibility { get; set; }

    /// <summary>SK3B — how much of the present sector's sun its planet leaves uncovered, for what is drawn after the sky.</summary>
    public float Seen { get; set; } = 1f;

    /// <summary>The core. It takes no part in the test: what covers it is drawn over it.</summary>
    public void DrawDisc(SkyDraw sky)
    {
        if (!sky.Look.HasSun) return;
        var sun = sky.Look.Sun;
        Draw(sky.View, sky.Projection, Toward(sky.Look), _core, _white, SunProfile.CoreEnd * sun.CoreDegrees,
            Xna(SunProfile.CoreColour(sun.Glow)), Add);   // the picture itself goes above 1: the effect cuts its colour off there
    }

    /// <summary>The glow in the sky, behind the scene.</summary>
    public void DrawGlow(SkyDraw sky)
    {
        float share = SunLimits.GlowShare(Glare);
        if (!sky.Look.HasSun || share <= 0f) return;
        var sun = sky.Look.Sun;
        // The look through an aleph gets the halo only: a glow across the sky would be a coloured disc in the opening.
        if (!Cheap && !sky.Glimpse)
            Draw(sky.View, sky.Projection, Toward(sky.Look), _wide, WideVisibility ?? _white, SunProfile.WideEnd, Xna(sun.Glow) * (sun.Wide * share * MathHelper.Lerp(SunLimits.WideFloor, 1f, sky.SunSeen)), Add);
        Draw(sky.View, sky.Projection, Toward(sky.Look), _halo, sky.Glimpse ? _white : Visibility ?? _white,
            SunProfile.HaloEnd * sun.CoreDegrees, Xna(sun.Glow) * (sun.Halo * share * sky.SunSeen), Add);
    }

    /// <summary>The ring of light around whatever hides the sun: the more of it is covered, the more it shows. Drawn before the thing that covers.</summary>
    public void DrawCorona(SkyDraw sky, float covered)
    {
        if (!sky.Look.HasSun || sky.Glimpse || covered < 0.35f) return;
        float t = (covered - 0.35f) / 0.65f;
        var sun = sky.Look.Sun;
        Draw(sky.View, sky.Projection, Toward(sky.Look), _halo, _white, SunProfile.HaloEnd * sun.CoreDegrees * 1.15f, Xna(sun.Glow) * (0.9f * sun.Halo * t * t * (3f - 2f * t)), Add);
    }

    /// <summary>The part of the glow that lies over the scene. Only with a test of what covers the sun: without one it would shine
    /// through a station.</summary>
    public void DrawVeil(Matrix view, Matrix projection, SectorLook look)
    {
        float share = SunLimits.GlowShare(Glare);
        if (!look.HasSun || share <= 0f || Cheap || Visibility is not { } seen) return;
        var sun = look.Sun;
        view.Translation = Vector3.Zero;
        var (depth, blend, raster, sampler, second) = (_gd.DepthStencilState, _gd.BlendState, _gd.RasterizerState, _gd.SamplerStates[0], _gd.SamplerStates[1]);
        _gd.DepthStencilState = DepthStencilState.None;
        _gd.RasterizerState = RasterizerState.CullNone;
        Draw(view, NativeSkyPlacement.SkyProjection(projection), Toward(look), _veil, seen, SunProfile.VeilEnd, Xna(sun.Glow) * (SunLimits.Veil(sun) * share * Seen), Screen);
        (_gd.DepthStencilState, _gd.BlendState, _gd.RasterizerState, _gd.SamplerStates[0], _gd.SamplerStates[1]) = (depth, blend, raster, sampler, second);
    }

    /// <summary>A soft dark spot on the finished picture, under a HUD mark that stands on the burnt-out sun: Classic adds its marks to
    /// the picture, as native does, and white plus anything is white.</summary>
    public void DrawShade(Vector2 at, float radius, float strength, Viewport viewport)
    {
        for (int i = 0; i < 4; i++)
        {
            int u = i & 1, v = i >> 1;
            _quad[i] = new(new Vector3(at.X + (2 * u - 1) * radius, at.Y + (2 * v - 1) * radius, 0f), new Vector2(u, v));
        }
        var (depth, blended, raster, sampler, second) = (_gd.DepthStencilState, _gd.BlendState, _gd.RasterizerState, _gd.SamplerStates[0], _gd.SamplerStates[1]);
        _gd.DepthStencilState = DepthStencilState.None;
        _gd.RasterizerState = RasterizerState.CullNone;
        Put(Matrix.Identity, Matrix.CreateOrthographicOffCenter(0, viewport.Width, viewport.Height, 0, -1, 1), _shade, Visibility ?? _white, new Vector3(strength * Seen), Darken);
        (_gd.DepthStencilState, _gd.BlendState, _gd.RasterizerState, _gd.SamplerStates[0], _gd.SamplerStates[1]) = (depth, blended, raster, sampler, second);
    }

    private void Draw(Matrix view, Matrix projection, Vector3 toward, Texture2D picture, Texture2D seen, float degrees, Vector3 colour, BlendState blend)
    {
        const float distance = 5000f;
        var side = Vector3.Normalize(Vector3.Cross(Math.Abs(toward.Z) > 0.9f ? Vector3.UnitX : Vector3.UnitZ, toward));
        var top = Vector3.Cross(toward, side);
        float half = MathF.Tan(MathHelper.ToRadians(degrees));
        for (int i = 0; i < 4; i++)
        {
            int u = i & 1, v = i >> 1;
            _quad[i] = new((toward + side * ((2 * u - 1) * half) + top * ((2 * v - 1) * half)) * distance, new Vector2(u, v));
        }
        Put(view, projection, picture, seen, colour, blend);
    }

    private void Put(Matrix view, Matrix projection, Texture2D picture, Texture2D seen, Vector3 colour, BlendState blend)
    {
        _gd.BlendState = blend;
        _effect.View = view;
        _effect.Projection = projection;
        _effect.Texture = picture;
        _effect.Texture2 = seen;
        _effect.DiffuseColor = colour * 0.5f;   // the effect doubles the product of its two textures
        _effect.CurrentTechnique.Passes[0].Apply();
        _gd.SamplerStates[0] = _gd.SamplerStates[1] = SamplerState.LinearClamp;
        _gd.DrawUserPrimitives(PrimitiveType.TriangleStrip, _quad, 0, 2);
        _gd.Textures[0] = _gd.Textures[1] = null;   // the texel is a render target: it must not stay bound
    }

    private static Vector3 Toward(SectorLook look) => Xna(look.SunDirection);
    private static Vector3 Xna(System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);

    /// <summary>A round picture from its strength at radius 0..1, 16 bits per channel where the card has that.</summary>
    private static Texture2D Round(GraphicsDevice gd, int size, Func<float, float> strength)
    {
        var values = new float[size * size];
        for (int i = 0; i < values.Length; i++)
        {
            float x = (2f * (i % size) + 1f) / size - 1f, y = (2f * (i / size) + 1f) / size - 1f;
            values[i] = strength(MathF.Sqrt(x * x + y * y));
        }
        try
        {
            var fine = new Texture2D(gd, size, size, false, SurfaceFormat.HalfVector4);
            fine.SetData(Array.ConvertAll(values, v => new HalfVector4(v, v, v, 1f)));
            return fine;
        }
        catch (Exception)   // whatever a driver says to a format it does not have: 8 bits, with slightly visible steps
        {
            var coarse = new Texture2D(gd, size, size, false, SurfaceFormat.Color);
            coarse.SetData(Array.ConvertAll(values, v => new Color(v, v, v, 1f)));
            return coarse;
        }
    }

    public void Dispose()
    {
        _effect.Dispose(); _white.Dispose(); _core.Dispose(); _halo.Dispose(); _wide.Dispose(); _veil.Dispose(); _shade.Dispose();
    }
}
