using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering.Sky;

/// <summary>
/// SU1 — how much of the sun is covered. A tiny camera looks at the sun and nothing else; what stands in front of it is drawn there in
/// black on white, and the picture is averaged down to one texel. That texel is the uncovered share: a true fraction, so the glow
/// shrinks smoothly behind an edge and a few small rocks barely change it. <see cref="SunRenderer"/> multiplies by it on the
/// graphics card. Nothing is read back, so there is nothing to wait for.
/// <para>It needs no depth target. Everything is nearer than the sun, so what covers it needs no depth comparison, and the values
/// in the shared depth target (FO1, VX1) do not matter. It needs no occlusion query either, so it also works on OpenGL ES.</para>
/// </summary>
internal sealed class SunOcclusion : IDisposable
{
    /// <summary>Side of the first picture: a thousand samples in the round part.</summary>
    internal const int Size = 32;
    /// <summary>The picture is this many core radii wide on each side of the middle.</summary>
    internal const float RadiiSeen = 1.6f;
    /// <summary>The glow follows the covered share within about this time, so that passing rocks do not make it flicker.</summary>
    internal const float SettleSeconds = 0.10f;
    /// <summary>What is left of the wide glow when the sun is fully covered.</summary>
    internal const float WideFloor = SunLimits.WideFloor;

    private readonly GraphicsDevice _gd;
    private readonly SpriteBatch _batch;
    private readonly RenderTarget2D[] _steps;           // 32, 16, 8, 4, 2, 1
    private readonly RenderTarget2D _settled, _wide;
    private readonly Texture2D _round, _white;
    private readonly BasicEffect _gain;
    private readonly VertexPositionTexture[] _quad = new VertexPositionTexture[4];
    private readonly float _roundMean;
    private bool _fresh = true;

    private static readonly BlendState Multiply = new()
    {
        ColorSourceBlend = Blend.Zero, ColorDestinationBlend = Blend.SourceColor,
        AlphaSourceBlend = Blend.One, AlphaDestinationBlend = Blend.Zero,   // the silhouettes leave alpha 0
    };

    // Not BlendState.Additive: that multiplies by the texel's alpha, which holds the last settling step and so the frame time.
    private static readonly BlendState Sum = new()
    {
        ColorSourceBlend = Blend.One, ColorDestinationBlend = Blend.One, AlphaSourceBlend = Blend.One, AlphaDestinationBlend = Blend.One,
    };

    public SunOcclusion(GraphicsDevice gd)
    {
        _gd = gd;
        _batch = new SpriteBatch(gd);
        var format = SurfaceFormat.HalfVector4;
        try { using var probe = new RenderTarget2D(gd, 1, 1, false, format, DepthFormat.None); }
        catch (Exception) { format = SurfaceFormat.Color; }   // whatever a driver says to a format it does not have
        _steps = new RenderTarget2D[6];
        for (int i = 0, size = Size; size >= 1; i++, size /= 2)
            _steps[i] = new RenderTarget2D(gd, size, size, false, i == 0 ? SurfaceFormat.Color : format, i == 0 ? DepthFormat.Depth24 : DepthFormat.None);
        _settled = new RenderTarget2D(gd, 1, 1, false, format, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
        _wide = new RenderTarget2D(gd, 1, 1, false, format, DepthFormat.None);
        _white = new Texture2D(gd, 1, 1);
        _white.SetData([Color.White]);
        // The middle of the sun counts most and the corners of the square not at all.
        var texels = new Color[Size * Size];
        double sum = 0;
        for (int i = 0; i < texels.Length; i++)
        {
            float x = (2f * (i % Size) + 1f) / Size - 1f, y = (2f * (i / Size) + 1f) / Size - 1f;
            texels[i] = new Color(new Vector3(Weight(MathF.Sqrt(x * x + y * y))));
            sum += texels[i].R / 255.0;
        }
        _roundMean = (float)(sum / texels.Length);
        _round = new Texture2D(gd, Size, Size);
        _round.SetData(texels);
        _gain = new BasicEffect(gd) { TextureEnabled = true, DiffuseColor = new Vector3(1f / _roundMean) };
        for (int i = 0; i < 4; i++) _quad[i] = new(new Vector3((i & 1) * 2 - 1, 1 - (i >> 1) * 2, 0f), new Vector2(i & 1, i >> 1));
    }

    /// <summary>How much a point of the picture counts, by its distance from the middle (1 = the picture's edge).</summary>
    internal static float Weight(float r) { float t = Math.Clamp(1f - r, 0f, 1f); return t * t * (3f - 2f * t); }

    /// <summary>One texel: the uncovered share, 0..1.</summary>
    public Texture2D Visible => _settled;
    /// <summary>One texel: the same with a floor of <see cref="WideFloor"/>.</summary>
    public Texture2D VisibleWide => _wide;

    /// <summary>The next result replaces the last one at once: another sector, or the sun was not tested for a while.</summary>
    public void Forget() => _fresh = true;

    /// <summary>The tiny camera. The viewer stands at the origin.</summary>
    internal static (Matrix View, Matrix Projection) Camera(Vector3 toward, float coreDegrees)
        => (Matrix.CreateLookAt(Vector3.Zero, toward, Math.Abs(toward.Z) > 0.9f ? Vector3.UnitX : Vector3.UnitZ),
            Matrix.CreatePerspectiveFieldOfView(2f * MathHelper.ToRadians(coreDegrees * RadiiSeen), 1f, 0.5f, 100000f));

    /// <summary>Could a ball at <paramref name="at"/> (from the viewer) cover any of the picture? Everything else is not drawn.</summary>
    internal static bool Covers(Vector3 at, float radius, Vector3 toward, float coreDegrees)
    {
        float along = Vector3.Dot(at, toward);
        if (along < -radius) return false;
        // Corner of the square picture.
        float reach = Math.Max(along, 0f) * MathF.Tan(MathHelper.ToRadians(coreDegrees * RadiiSeen)) * 1.4143f + radius * 1.05f;
        return at.LengthSquared() - along * along <= reach * reach;
    }

    /// <summary>Bind and clear the first picture. The caller draws what is in front, black, with <see cref="Camera"/>.</summary>
    public void Begin()
    {
        _gd.SetRenderTarget(_steps[0]);
        _gd.Clear(ClearOptions.Target | ClearOptions.DepthBuffer, Color.White, 1f, 0);
    }

    /// <summary>Average the picture down and let the result settle. The render target is left changed; the caller binds its own.</summary>
    public void End(float seconds)
    {
        Put(_round, Size, Multiply, Color.White);
        for (int i = 1; i < _steps.Length; i++)
        {
            _gd.SetRenderTarget(_steps[i]);
            if (i < _steps.Length - 1) { Put(_steps[i - 1], _steps[i].Width, BlendState.Opaque, Color.White); continue; }
            // The last step also divides by the mean weight, so that an uncovered sun is exactly 1.
            _gd.BlendState = BlendState.Opaque; _gd.DepthStencilState = DepthStencilState.None; _gd.RasterizerState = RasterizerState.CullNone;
            _gain.Texture = _steps[i - 1];
            _gain.CurrentTechnique.Passes[0].Apply();
            _gd.SamplerStates[0] = SamplerState.LinearClamp;
            _gd.DrawUserPrimitives(PrimitiveType.TriangleStrip, _quad, 0, 2);
        }
        float share = _fresh ? 1f : Settle(seconds);
        _fresh = false;
        _gd.SetRenderTarget(_settled);
        Put(_steps[^1], 1, share >= 1f ? BlendState.Opaque : BlendState.NonPremultiplied, new Color(1f, 1f, 1f, share));
        _gd.SetRenderTarget(_wide);
        _gd.Clear(new Color(WideFloor, WideFloor, WideFloor, 1f));
        Put(_settled, 1, Sum, new Color(1f - WideFloor, 1f - WideFloor, 1f - WideFloor, 1f));
        _gd.Textures[0] = null;
    }

    /// <summary>How far the shown value moves toward the new one in this time.</summary>
    internal static float Settle(float seconds) => 1f - MathF.Exp(-Math.Clamp(seconds, 0f, 1f) / SettleSeconds);

    private void Put(Texture2D what, int size, BlendState blend, Color colour)
    {
        _batch.Begin(SpriteSortMode.Immediate, blend, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone);
        _batch.Draw(what, new Rectangle(0, 0, size, size), colour);
        _batch.End();
    }

    public void Dispose()
    {
        foreach (var step in _steps) step.Dispose();
        _settled.Dispose(); _wide.Dispose(); _round.Dispose(); _white.Dispose(); _gain.Dispose(); _batch.Dispose();
    }
}
