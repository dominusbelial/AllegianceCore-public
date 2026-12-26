using System;
using Allegiance.Core.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>HH1 — draws <see cref="HullHitBursts"/>: at most three draw calls a frame, with one small picture made in code. Hulls in front hide
/// everything. Nothing is allocated per frame.</summary>
public sealed class HullHitLookRenderer : IDisposable
{
    private const int PictureSize = 256;

    private readonly GraphicsDevice _gd;
    private readonly BasicEffect _effect;
    private readonly Texture2D _picture;
    private readonly RasterizerState _cullNone = new() { CullMode = CullMode.None };
    // Light that only adds, and light that shows the hull's own paint: picture x hull + hull. Both leave the target's alpha alone.
    private readonly BlendState _add = Blending(Blend.One), _lit = Blending(Blend.DestinationColor);
    private readonly HullHitQuads _quads = new();
    private readonly short[] _order = new short[HullHitQuads.MostQuads * 6];

    public HullHitLookRenderer(GraphicsDevice gd)
    {
        _gd = gd;
        _effect = new BasicEffect(gd) { TextureEnabled = true, VertexColorEnabled = true };
        _picture = new Texture2D(gd, PictureSize, PictureSize, true, SurfaceFormat.Color);
        var level = Picture();
        int width = PictureSize, height = PictureSize;
        for (int i = 0; i < _picture.LevelCount; i++)
        {
            _picture.SetData(i, null, level, 0, level.Length);
            if (i == _picture.LevelCount - 1) break;
            level = MipmapChain.Downsample(level, width, height);
            MipmapChain.NextLevelSize(width, height, out width, out height);
        }
        for (int q = 0; q < HullHitQuads.MostQuads; q++)
        {
            int i = q * 6, v = q * 4;
            _order[i] = (short)v; _order[i + 1] = (short)(v + 1); _order[i + 2] = (short)(v + 2);
            _order[i + 3] = (short)(v + 2); _order[i + 4] = (short)(v + 1); _order[i + 5] = (short)(v + 3);
        }
    }

    private static BlendState Blending(Blend source) => new()
    {
        ColorSourceBlend = source, ColorDestinationBlend = Blend.One, AlphaSourceBlend = Blend.Zero, AlphaDestinationBlend = Blend.One,
    };

    /// <summary>What the last <see cref="Draw"/> did, for proofs.</summary>
    public int DrawCalls { get; private set; }
    public int LastArcs => _quads.Arcs;
    public int LastQuads => _quads.Count + _quads.OnHullCount;

    /// <param name="simple">Low effects: sparks alone.</param>
    /// <param name="inside">The camera is inside the own hull: the middle of the view stays clear.</param>
    public void Draw(HullHitBursts bursts, HullHitQuads.Frames frames, Vector3 cameraEye, in Matrix view, in Matrix projection, bool simple, bool inside)
    {
        DrawCalls = 0;
        _quads.Build(bursts, frames, cameraEye, view, projection, _gd.Viewport.Height, simple, inside);
        if (LastQuads == 0) return;
        var (blend, depth, raster, sampler) = (_gd.BlendState, _gd.DepthStencilState, _gd.RasterizerState, _gd.SamplerStates[0]);
        _gd.DepthStencilState = DepthStencilState.DepthRead;
        _gd.RasterizerState = _cullNone;
        _gd.SamplerStates[0] = SamplerState.LinearClamp;
        _effect.Texture = _picture;
        _effect.World = Matrix.Identity; _effect.View = view; _effect.Projection = projection;
        Pass(_quads.OnHull, _quads.OnHullCount, _lit, 1f);
        Pass(_quads.OnHull, _quads.OnHullCount, _add, 0.16f);
        Pass(_quads.Corners, _quads.Count, _add, 1f);
        _gd.BlendState = blend; _gd.DepthStencilState = depth; _gd.RasterizerState = raster; _gd.SamplerStates[0] = sampler;
    }

    private void Pass(VertexPositionColorTexture[] corners, int quads, BlendState blend, float strength)
    {
        if (quads == 0) return;
        _gd.BlendState = blend;
        _effect.DiffuseColor = new Vector3(HullHitShape.Brightest * strength);
        _effect.CurrentTechnique.Passes[0].Apply();
        _gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, corners, 0, quads * 4, _order, 0, quads * 2);
        DrawCalls++;
    }

    /// <summary>Four pictures in one: a round light, a streak with its head to the right, a line seen across, a small star.</summary>
    internal static Rgba32[] Picture()
    {
        const int half = PictureSize / 2;
        var pixels = new Rgba32[PictureSize * PictureSize];
        for (int y = 0; y < PictureSize; y++)
            for (int x = 0; x < PictureSize; x++)
            {
                float u = (x % half + 0.5f) / half * 2f - 1f, v = (y % half + 0.5f) / half * 2f - 1f, r = MathF.Sqrt(u * u + v * v), light;
                float rim = 1f - EffectLooks.Smooth(0.72f, 0.97f, r);
                if (y < half && x < half) light = (0.35f * MathF.Exp(-r * r * 16f) + 0.65f * MathF.Exp(-r * r * 4.5f)) * rim;
                else if (y < half)
                {
                    float along = u < 0.45f ? EffectLooks.Smooth(-1f, 0.45f, u) : 1f - EffectLooks.Smooth(0.45f, 0.95f, u);
                    float thin = MathHelper.Lerp(22f, 7f, EffectLooks.Smooth(-1f, 0.4f, u));
                    light = along * MathF.Exp(-v * v * thin) * (1f - EffectLooks.Smooth(0.78f, 0.98f, MathF.Abs(v)));
                }
                else if (x < half) light = MathF.Exp(-v * v * 7f) * (1f - EffectLooks.Smooth(0.78f, 0.98f, MathF.Abs(v)));
                else
                {
                    float angle = MathF.Atan2(v, u), rays = 0f;
                    for (int i = 0; i < 7; i++)
                    {
                        float off = MathF.Abs(MathF.IEEERemainder(angle - i * 0.8976f - 0.5f * HullHitShape.Chance(i, 3), MathHelper.TwoPi)) * r;
                        rays += MathF.Exp(-off * off * 900f) * MathF.Exp(-r * (2.2f + 3.5f * HullHitShape.Chance(i, 5)));
                    }
                    light = MathF.Min(1f, 1.1f * MathF.Exp(-r * r * 40f) + rays * 0.85f) * rim;
                }
                byte b = (byte)(Math.Clamp(light, 0f, 1f) * 255f + 0.5f);
                pixels[y * PictureSize + x] = new Rgba32(b, b, b, 255);
            }
        return pixels;
    }

    public void Dispose()
    {
        _effect.Dispose(); _picture.Dispose(); _cullNone.Dispose(); _add.Dispose(); _lit.Dispose();
    }
}
