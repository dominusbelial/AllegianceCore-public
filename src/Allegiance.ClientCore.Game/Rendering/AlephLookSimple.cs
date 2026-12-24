using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>AL1 — the cheap form of the looks: the same shapes, colours and motion as plain meshes with one baked texture and
/// <see cref="BasicEffect"/>. For the browser, which cannot load AlephLook.fx, for the Low effects setting, and wherever
/// the shader fails to load. It costs about what the classic funnel costs. The bent look has no bent sky here.</summary>
public sealed class AlephLookSimple : IDisposable
{
    private const int Rings = 18, Sections = 48, Row = Sections + 1;
    private const int Surface = Rings * Row;

    private readonly GraphicsDevice _gd;
    private readonly BasicEffect _effect;
    private readonly Texture2D _strands, _arms, _plain;
    private readonly RasterizerState _cullNone = new() { CullMode = CullMode.None };
    private readonly VertexPositionColorTexture[] _vertices = new VertexPositionColorTexture[Surface];
    private readonly short[] _indices = new short[(Rings - 1) * Sections * 6];
    private readonly float[] _radius = new float[Rings];
    private readonly Vector2[] _circle = new Vector2[Row];

    public AlephLookSimple(GraphicsDevice gd)
    {
        _gd = gd;
        _effect = new BasicEffect(gd) { TextureEnabled = true, VertexColorEnabled = true };
        var noise = AlephNoise.Pixels();
        _strands = Bake(gd, noise, arms: false);
        _arms = Bake(gd, noise, arms: true);
        _plain = new Texture2D(gd, 1, 1);
        _plain.SetData([Color.White]);
        for (int j = 0; j < Row; j++)
            _circle[j] = new(MathF.Cos(MathF.Tau * j / Sections), MathF.Sin(MathF.Tau * j / Sections));
        // Rings crowd towards the middle, where the wall bends.
        for (int i = 0; i < Rings; i++) _radius[i] = MathF.Pow(i / (Rings - 1f), 1.5f);
        int at = 0;
        for (int i = 0; i < Rings - 1; i++)
            for (int j = 0; j < Sections; j++)
            {
                int a = i * Row + j, b = a + Row;
                _indices[at++] = (short)a; _indices[at++] = (short)b; _indices[at++] = (short)(b + 1);
                _indices[at++] = (short)a; _indices[at++] = (short)(b + 1); _indices[at++] = (short)(a + 1);
            }
    }

    /// <summary>The pattern the shader works out per pixel, once: u runs across the streamlines, v along them.</summary>
    private static Texture2D Bake(GraphicsDevice gd, Color[] noise, bool arms)
    {
        const int size = AlephNoise.Size;
        var pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                var broad = noise[y * size + x];
                var fine = noise[y * 2 % size * size + x * 3 % size];
                float value;
                if (arms)
                {
                    float phase = MathF.Tau * x / size + (broad.R / 255f - 0.5f) * 3f;
                    float arm = 0.5f + 0.5f * MathF.Cos(phase);
                    value = arm * arm * (0.25f + 1.1f * fine.R / 255f);
                }
                else
                {
                    float strand = MathHelper.SmoothStep(0f, 1f, Math.Clamp((broad.R / 255f - 0.36f) / 0.38f, 0f, 1f));
                    value = strand * (0.35f + 0.8f * fine.B / 255f);
                }
                value = Math.Clamp(value, 0f, 1f);
                pixels[y * size + x] = new Color(value, value, value, value);
            }
        var texture = new Texture2D(gd, size, size);
        texture.SetData(pixels);
        return texture;
    }

    public void Draw(AlephLook look, in Matrix world, in Matrix view, in Matrix projection, double seconds,
        in AlephPalette palette, float gain, float destabilise, float opacity, float fade)
    {
        gain *= fade; opacity *= fade;
        _effect.View = view;
        _effect.Projection = projection;
        _gd.BlendState = AlephLookRenderer.Over;
        _gd.DepthStencilState = DepthStencilState.DepthRead;
        _gd.RasterizerState = _cullNone;
        var sampler = _gd.SamplerStates[0];
        _gd.SamplerStates[0] = SamplerState.LinearWrap;
        var flow = AlephFlow.Offsets(seconds);
        switch (look)
        {
            case AlephLook.Well:
                Fill(Part.Eye, palette, gain, destabilise, opacity, 0f, 0f); Show(world, _plain);
                Fill(Part.Wall, palette, gain, destabilise, opacity, 0f, flow.X); Show(world, _strands);
                Fill(Part.Mist, palette, gain, destabilise, opacity, 0f, flow.Y); Show(world, _strands);
                break;
            case AlephLook.Spiral:
                float turn = AlephFlow.Arms(seconds) / MathF.Tau;
                Fill(Part.Eye, palette, gain, destabilise, opacity, 0f, 0f); Show(world, _plain);
                Fill(Part.ArmsBelow, palette, gain, destabilise, opacity, turn, flow.X); Show(world, _arms);
                Fill(Part.ArmsAbove, palette, gain, destabilise, opacity, turn, flow.X); Show(world, _arms);
                break;
            case AlephLook.Bent:
                // The dark centre and its ring face the camera, so they are round from every side.
                var facing = Matrix.CreateScale(new Vector3(world.M11, world.M12, world.M13).Length());
                facing *= new Matrix(view.M11, view.M21, view.M31, 0, view.M12, view.M22, view.M32, 0, view.M13, view.M23, view.M33, 0, 0, 0, 0, 1);
                facing.Translation = world.Translation + new Vector3(world.M31, world.M32, world.M33) * 0.19f;
                Fill(Part.Shadow, palette, gain, destabilise, opacity, 0f, 0f); Show(facing, _plain);
                Fill(Part.Streams, palette, gain, destabilise, opacity, 0f, flow.X); Show(world, _strands);
                break;
        }
        _gd.SamplerStates[0] = sampler;
    }

    private enum Part { Wall, Mist, Eye, ArmsBelow, ArmsAbove, Streams, Shadow }

    private void Fill(Part part, in AlephPalette palette, float gain, float destabilise, float opacity, float turn, float flow)
    {
        for (int i = 0; i < Rings; i++)
        {
            float f = _radius[i], r = f, z = 0f, along = 0f, wind = 0f, repeat = 1f;
            Vector3 light = Vector3.Zero;
            float hidden = 0f;
            switch (part)
            {
                case Part.Wall:
                case Part.Mist:
                {
                    bool mist = part == Part.Mist;
                    r = 0.07f + 0.93f * f;
                    float lr = MathF.Log(r + 0.05f);
                    z = AlephLookShape.WellZ(r) - (mist ? 0.085f : 0f);
                    wind = 0.42f * lr - 0.045f / (r + 0.11f);
                    along = lr * 0.20f + flow; repeat = 2f;
                    float band = Smooth(0.05f, 0.34f, r) * (1f - Smooth(0.58f, 0.84f, r)) * (1f - 0.45f * Smooth(0.40f, 0.75f, r));
                    float glow = MathF.Exp(-r * r * 9f);
                    light = (Vector3.Lerp(palette.Mid, palette.Edge, Smooth(0.25f, 0.95f, r)) * band * 1.1f + palette.Mid * glow * 0.5f)
                        * (mist ? 0.6f : 1f);
                    float lip = (r - 0.4f) / 0.05f;
                    if (!mist) light += palette.Core * MathF.Exp(-lip * lip) * 0.35f;
                    float tail = Smooth(0.07f, 0.17f, r);
                    light *= tail * 0.82f;
                    hidden = mist ? 0.25f * band : (1f - Smooth(0.58f, 0.82f, r)) * 0.8f * tail;
                    break;
                }
                case Part.ArmsBelow:
                case Part.ArmsAbove:
                {
                    r = 0.06f + 0.94f * f;
                    float lr = MathF.Log(r + 0.05f), h = 0.05f * Smooth(0.05f, 0.45f, r) * (1f - Smooth(0.55f, 0.85f, r));
                    z = AlephLookShape.SpiralZ(r) + (part == Part.ArmsAbove ? -h : h);
                    wind = 0.27f * lr - 0.030f / (r + 0.12f) - turn / 2f;
                    along = lr * 0.24f + flow; repeat = 2f;
                    float outer = (1f - Smooth(0.52f, 0.84f, r)) * Smooth(0.06f, 0.20f, r), inner = MathF.Exp(-r * r * 13f);
                    light = (Vector3.Lerp(palette.Edge, palette.Mid, 1f - Smooth(0.18f, 0.62f, r)) * 0.75f + palette.Core * inner * 0.6f) * outer;
                    hidden = 0.55f * outer;
                    break;
                }
                case Part.Eye:
                    r = 0.24f * f; z = 0.30f; hidden = 1f - Smooth(0.45f, 1f, f);
                    break;
                case Part.Streams:
                {
                    r = 0.18f + 0.82f * f;
                    z = AlephLookShape.StreamZ(r);
                    float lr = MathF.Log(r + 0.05f);
                    wind = 0.46f * lr - 0.045f / (r + 0.10f);
                    along = lr * 0.16f + flow; repeat = 3f;
                    light = Vector3.Lerp(palette.Mid, palette.Edge, Smooth(0.45f, 0.85f, r)) * Smooth(0.18f, 0.34f, r) * (1f - Smooth(0.55f, 0.86f, r)) * 0.9f;
                    hidden = 0.2f * (1f - Smooth(0.55f, 0.86f, r));
                    break;
                }
                case Part.Shadow:
                {
                    // Rings at the ring of light itself; the rest of the disc is flat.
                    r = i < Rings - 8 ? 0.30f * i / (Rings - 8f) : 0.30f + 0.10f * (i - (Rings - 8)) / 7f;
                    float ring = (r - 0.344f) / 0.016f, halo = (r - 0.35f) / 0.04f;
                    light = Vector3.Lerp(palette.Mid, palette.Core, 0.72f) * (0.08f * MathF.Exp(-ring * ring) + 0.12f * MathF.Exp(-halo * halo));
                    hidden = 1f - Smooth(0.315f, 0.34f, r);
                    if (i == Rings - 1) { light = Vector3.Zero; hidden = 0f; }
                    break;
                }
            }
            hidden *= opacity;
            float peak = MathF.Max(light.X, MathF.Max(light.Y, light.Z));
            light = Vector3.Lerp(light, new Vector3(peak * 1.25f, peak * 0.22f, peak * 0.12f), Math.Clamp(destabilise, 0f, 1f)) * gain;
            var colour = new Color(light.X, light.Y, light.Z, hidden);
            for (int j = 0; j < Row; j++)
                _vertices[i * Row + j] = new(new Vector3(_circle[j].X * r, _circle[j].Y * r, z), colour,
                    new Vector2((j / (float)Sections + wind) * repeat, along));
        }
    }

    private void Show(in Matrix world, Texture2D texture)
    {
        _effect.World = world;
        _effect.Texture = texture;
        _effect.CurrentTechnique.Passes[0].Apply();
        _gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, _vertices, 0, Surface, _indices, 0, _indices.Length / 3);
    }

    private static float Smooth(float from, float to, float v)
    {
        float t = Math.Clamp((v - from) / (to - from), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    public void Dispose()
    {
        _effect.Dispose(); _strands.Dispose(); _arms.Dispose(); _plain.Dispose(); _cullNone.Dispose();
    }
}
