using System;
using System.Collections.Generic;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>FX3 — draws the new looks of the mining beam: every miner's quads (<see cref="MiningBeamShape"/>) in one call, with one
/// small picture made in code. Hulls and rocks in front hide them. Nothing is allocated per draw.</summary>
public sealed class MiningBeamRenderer : IDisposable
{
    private const int MostQuads = 8000;   // 32,000 corners: a 16-bit index holds them
    private const int PictureSize = 256;

    private readonly GraphicsDevice _gd;
    private readonly BasicEffect _effect;
    private readonly Texture2D _picture;
    private readonly RasterizerState _cullNone = new() { CullMode = CullMode.None };
    private readonly MiningBeamShape _shape = new(MostQuads);
    private readonly short[] _order = new short[MostQuads * 6];

    public MiningBeamRenderer(GraphicsDevice gd)
    {
        _gd = gd;
        _effect = new BasicEffect(gd) { TextureEnabled = true, VertexColorEnabled = true };
        _picture = CreatePicture(gd);
        for (int q = 0; q < MostQuads; q++)
        {
            int i = q * 6, v = q * 4;
            _order[i] = (short)v; _order[i + 1] = (short)(v + 1); _order[i + 2] = (short)(v + 2);
            _order[i + 3] = (short)(v + 2); _order[i + 4] = (short)(v + 1); _order[i + 5] = (short)(v + 3);
        }
    }

    /// <summary>Beams (not leftovers) and quads of the last <see cref="Draw"/>, for proofs.</summary>
    public int LastDrawn { get; private set; }
    public int LastQuads { get; private set; }

    public void Draw(MiningBeamLook look, List<MiningBeam> beams, double now, in Matrix view, in Matrix projection, EffectsDetail detail)
    {
        LastDrawn = LastQuads = 0;
        if (beams.Count == 0) return;
        var (blend, depth, raster) = (_gd.BlendState, _gd.DepthStencilState, _gd.RasterizerState);
        var sampler = _gd.SamplerStates[0];
        _gd.BlendState = BlendState.AlphaBlend;   // premultiplied: light has no alpha and only adds
        _gd.DepthStencilState = DepthStencilState.DepthRead;
        _gd.RasterizerState = _cullNone;
        _gd.SamplerStates[0] = SamplerState.LinearClamp;
        _effect.Texture = _picture;
        _effect.World = Matrix.Identity; _effect.View = view; _effect.Projection = projection;
        _effect.CurrentTechnique.Passes[0].Apply();
        var camera = BeamView.From(view, projection, _gd.Viewport.Height);
        _shape.Clear();
        for (int i = 0; i < beams.Count; i++)
        {
            if (_shape.Full) Flush();
            _shape.Add(look, beams[i], camera, now, detail);
            if (beams[i].Active) LastDrawn++;
        }
        Flush();
        _gd.BlendState = blend; _gd.DepthStencilState = depth; _gd.RasterizerState = raster; _gd.SamplerStates[0] = sampler;
    }

    private void Flush()
    {
        if (_shape.Quads > 0)
            _gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, _shape.Corners, 0, _shape.Quads * 4, _order, 0, _shape.Quads * 2);
        LastQuads += _shape.Quads;
        _shape.Clear();
    }

    /// <summary>Four pictures in one: a round glow, a puff of dust, a line seen across, a spark. Smaller copies are included, or
    /// a beam two pixels wide would flicker.</summary>
    internal static Rgba32[] Picture()
    {
        const int half = PictureSize / 2;
        var pixels = new Rgba32[PictureSize * PictureSize];
        var noise = AlephNoise.Pixels();
        for (int y = 0; y < PictureSize; y++)
            for (int x = 0; x < PictureSize; x++)
            {
                float u = (x % half + 0.5f) / half * 2f - 1f, v = (y % half + 0.5f) / half * 2f - 1f;
                float r = MathF.Sqrt(u * u + v * v), light;
                if (y < half && x < half)
                    light = (0.55f * MathF.Exp(-r * r * 14f) + 0.45f * MathF.Exp(-r * r * 4.2f)) * (1f - EffectLooks.Smooth(0.70f, 0.97f, r));
                else if (y < half)
                {
                    float cloud = noise[y * 2 * AlephNoise.Size + (x - half) * 2].R / 255f;
                    light = MathF.Max(0f, 1f - r * 1.05f);
                    light = light * light * (3f - 2f * light) * (0.45f + 0.75f * cloud);
                }
                else if (x < half)
                    // Half its height at a third of the quad's width (MiningBeamShape.LineShare).
                    light = MathF.Exp(-v * v * 6.24f) * (1f - EffectLooks.Smooth(0.75f, 0.98f, MathF.Abs(v)));
                else
                    light = MathF.Exp(-v * v * 6f) * MathF.Exp(-u * u * 3f) * (1f - EffectLooks.Smooth(0.7f, 0.97f, r));
                byte b = (byte)(Math.Clamp(light, 0f, 1f) * 255f + 0.5f);
                pixels[y * PictureSize + x] = new Rgba32(b, b, b, b);
            }
        return pixels;
    }

    private static Texture2D CreatePicture(GraphicsDevice gd)
    {
        var texture = new Texture2D(gd, PictureSize, PictureSize, true, SurfaceFormat.Color);
        var level = Picture();
        int width = PictureSize, height = PictureSize;
        for (int i = 0; i < texture.LevelCount; i++)
        {
            texture.SetData(i, null, level, 0, level.Length);
            if (i == texture.LevelCount - 1) break;
            level = MipmapChain.Downsample(level, width, height);
            MipmapChain.NextLevelSize(width, height, out width, out height);
        }
        return texture;
    }

    public void Dispose()
    {
        _effect.Dispose(); _picture.Dispose(); _cullNone.Dispose();
    }
}
