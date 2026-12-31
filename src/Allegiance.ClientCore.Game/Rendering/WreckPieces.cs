using System;
using System.Collections.Generic;
using Allegiance.Core.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>UL2 — one piece of a torn hull this frame, camera-relative. <paramref name="Heat"/> (0..1) is that of its torn edge,
/// <paramref name="Fire"/> how strongly the blast still lights it from <paramref name="ToFire"/>.</summary>
public readonly record struct WreckPiece(Vector3 CentreEye, Matrix Turn, float Half, int Shape, float Heat, float Fire, Vector3 ToFire, float Alpha);

/// <summary>UL2 — draws the pieces an explosion throws out as solid, lit bodies whose torn edges glow (<c>visuals.explosions.debris</c>).
/// The bodies are made here from noise: bent plates and beams with a ragged outline.</summary>
public sealed class WreckPieces : IDisposable
{
    public const int ShapeCount = 6;
    private const int Around = 11;
    /// <summary>Points and corners of one body.</summary>
    public const int Points = 2 + 4 * Around, Corners = 3 * 8 * Around;
    /// <summary>Everything is drawn this much brighter than its colour, so that a white-hot edge glows on the HDR target.</summary>
    private const float Intensity = 2.4f;

    /// <summary>Half a piece by its distance: below this it is about a pixel, and left out.</summary>
    private const float TooSmall = 0.0006f;

    /// <summary>A body between -1 and 1. <c>Edge</c>: how much of the heat a point has, up to 1 on the torn rim. It is uneven, or the rim would look drawn.</summary>
    public sealed record Body(Vector3[] At, Vector3[] Normal, float[] Edge);

    public static readonly Body[] Bodies = MakeBodies();
    internal static readonly short[] Order = MakeOrder();

    private readonly BasicEffect _effect;
    private readonly Texture2D _plate;
    private VertexPositionColorTexture[] _points = [];
    private short[] _corners = [];

    public WreckPieces(GraphicsDevice gd)
    {
        _plate = MakePlate(gd);
        _effect = new BasicEffect(gd) { VertexColorEnabled = true, LightingEnabled = false, TextureEnabled = true, Texture = _plate, DiffuseColor = new(Intensity) };
        Grow(64);
    }

    private static Body[] MakeBodies()
    {
        var all = new Body[ShapeCount];
        for (int shape = 0; shape < ShapeCount; shape++)
        {
            uint s = EnhancedVfx.Hash((uint)shape * 7331u + 17u) | 1u;
            float wide = shape < 4 ? 0.75f + 0.1f * shape : 0.24f + 0.08f * (shape - 4), thick = shape < 4 ? 0.07f : 0.13f, bend = shape < 4 ? 0.32f : 0.12f;
            var at = new Vector3[Points]; var normal = new Vector3[Points]; var edge = new float[Points];
            float Bent(float x, float z) => bend * (x * x - 0.3f) + 0.12f * MathF.Sin(3f * z + shape);
            for (int side = 0; side < 2; side++)
            {
                float up = side == 0 ? 1f : -1f; int first = side * (Points / 2);
                at[first] = new(0f, Bent(0f, 0f) + up * thick, 0f); normal[first] = new(0f, up, 0f);
            }
            for (int i = 0; i < Around; i++)
            {
                float a = MathHelper.TwoPi * (i + 0.5f * EnhancedVfx.Rand01(ref s)) / Around;
                float r = MathHelper.Lerp(i % 2 == 0 ? 0.78f : 0.42f, i % 2 == 0 ? 1f : 0.86f, EnhancedVfx.Rand01(ref s)), inside = r * MathHelper.Lerp(0.66f, 0.84f, EnhancedVfx.Rand01(ref s));
                float torn = EnhancedVfx.Rand01(ref s); torn = 0.25f + 0.75f * torn * torn;
                for (int side = 0; side < 2; side++)
                    for (int ring = 0; ring < 2; ring++)
                    {
                        float up = side == 0 ? 1f : -1f, away = ring == 0 ? inside : r, x = away * MathF.Cos(a), z = away * MathF.Sin(a) * wide;
                        int n = side * (Points / 2) + 1 + ring * Around + i;
                        at[n] = new(x, Bent(x, z) + up * thick * (ring == 0 ? 1f : 0.45f), z);
                        normal[n] = Vector3.Normalize(new(-2f * bend * x * up + ring * MathF.Cos(a), up, ring * MathF.Sin(a)));
                        edge[n] = ring == 1 ? torn : 0.35f * torn * torn;
                    }
            }
            all[shape] = new(at, normal, edge);
        }
        return all;
    }

    private static short[] MakeOrder()
    {
        var order = new List<short>(Corners);
        const int half = Points / 2;
        void Three(int a, int b, int c) { order.Add((short)a); order.Add((short)b); order.Add((short)c); }
        void Four(int a, int b, int c, int d) { Three(a, b, c); Three(a, c, d); }
        for (int i = 0; i < Around; i++)
        {
            int j = (i + 1) % Around;
            for (int side = 0; side < 2; side++)
            {
                int o = side * half;
                Three(o, o + 1 + i, o + 1 + j);                                                       // the middle
                Four(o + 1 + i, o + 1 + Around + i, o + 1 + Around + j, o + 1 + j);                   // out to the rim
            }
            Four(1 + Around + i, half + 1 + Around + i, half + 1 + Around + j, 1 + Around + j);       // the torn edge
        }
        return [.. order];
    }

    /// <summary>The glow of torn metal: white-hot, then orange, then dark red, then nothing.</summary>
    public static Vector3 Glow(float heat)
    {
        heat = MathHelper.Clamp(heat, 0f, 1f);
        return new Vector3(1f, 0.10f + 0.80f * heat * heat, 0.02f + 0.60f * heat * heat * heat * heat) * (1.5f * MathF.Pow(heat, 1.2f));   // the plating darkens it again
    }

    /// <summary>Colour of a point before <see cref="Intensity"/>: metal under the key light, the sky and the fire, and the glow of its edge.</summary>
    public static Vector3 Colour(Vector3 normal, float edge, float heat, float fire, Vector3 toFire, Vector3 toKey, Vector3 key, Vector3 around)
    {
        float lit = MathF.Max(0f, Vector3.Dot(normal, toKey)), hot = 0.05f + 0.95f * MathF.Max(0f, Vector3.Dot(normal, toFire));
        return Metal * (key * lit + around + FireLight * (fire * hot)) / Intensity + Glow(heat * edge);
    }

    private static readonly Vector3 Metal = new(0.42f, 0.43f, 0.47f), FireLight = new(3.4f, 2.0f, 1.0f);

    /// <summary>Far to near is not needed: they write depth.</summary>
    public void Draw(List<WreckPiece> pieces, Matrix view, Matrix projection, SectorLighting? light, BlendState premultiplied)
    {
        int count = Math.Min(pieces.Count, ExplosionEjecta.MaxDebris);
        if (count == 0) return;
        if (_points.Length < count * Points) Grow(count);
        var toKey = light is { } l ? -new Vector3(l.KeyDirection.X, l.KeyDirection.Y, l.KeyDirection.Z) : Vector3.Up;   // KeyDirection is the way the light travels
        var key = light is { } k ? new Vector3(k.KeyColor.X, k.KeyColor.Y, k.KeyColor.Z) : Vector3.One;
        var around = light is { } m ? new Vector3(m.Ambient.X, m.Ambient.Y, m.Ambient.Z) : new Vector3(0.25f);
        int drawn = 0;
        for (int i = 0; i < count; i++)
        {
            var p = pieces[i];
            if (p.Half < TooSmall * p.CentreEye.Length()) continue;
            var body = Bodies[p.Shape];
            // The lights turned into the body's own space: cheaper than turning every normal out of it.
            Vector3 x = p.Turn.Right, y = p.Turn.Up, z = p.Turn.Backward;
            Vector3 fireIn = new(Vector3.Dot(p.ToFire, x), Vector3.Dot(p.ToFire, y), Vector3.Dot(p.ToFire, z)), keyIn = new(Vector3.Dot(toKey, x), Vector3.Dot(toKey, y), Vector3.Dot(toKey, z));
            (x, y, z) = (x * p.Half, y * p.Half, z * p.Half);
            var shift = new Vector2(0.37f, 0.61f) * p.Shape;
            for (int n = 0; n < Points; n++)
            {
                var rgb = Colour(body.Normal[n], body.Edge[n], p.Heat, p.Fire, fireIn, keyIn, key, around) * p.Alpha;
                var at = body.At[n];
                _points[drawn * Points + n] = new(p.CentreEye + x * at.X + y * at.Y + z * at.Z, new Color(rgb.X, rgb.Y, rgb.Z, p.Alpha),
                    shift + new Vector2(at.X, at.Z) * 0.5f);
            }
            drawn++;
        }
        if (drawn == 0) return;
        var gd = _effect.GraphicsDevice;
        gd.BlendState = premultiplied;
        gd.DepthStencilState = DepthStencilState.Default;
        gd.RasterizerState = RasterizerState.CullNone;
        gd.SamplerStates[0] = SamplerState.AnisotropicWrap;
        (_effect.View, _effect.Projection) = (view, projection);
        foreach (var pass in _effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, _points, 0, drawn * Points, _corners, 0, drawn * Corners / 3);
        }
        gd.BlendState = BlendState.Opaque;
        gd.RasterizerState = RasterizerState.CullCounterClockwise;
    }

    private void Grow(int count)
    {
        count = Math.Min(ExplosionEjecta.MaxDebris, count * 2);
        _points = new VertexPositionColorTexture[count * Points];
        _corners = new short[count * Corners];
        for (int i = 0; i < count; i++)
            for (int n = 0; n < Corners; n++) _corners[i * Corners + n] = (short)(i * Points + Order[n]);
    }

    private const int PlateSize = 256;

    /// <summary>Hull plating that repeats: panels of unlike brightness, dark joints, ribs and soot. It only darkens.</summary>
    private static Texture2D MakePlate(GraphicsDevice gd)
    {
        int size = PlateSize;
        var px = new float[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++) px[y * size + x] = PlateTexel(x, y);
        var tex = new Texture2D(gd, size, size, true, SurfaceFormat.Color);
        for (int level = 0; ; level++)
        {
            tex.SetData(level, null, Array.ConvertAll(px, v => new Color(v, v, v, 1f)), 0, px.Length);
            if (size == 1) return tex;
            int next = size / 2;
            var smaller = new float[next * next];
            for (int y = 0; y < next; y++)
                for (int x = 0; x < next; x++)
                    smaller[y * next + x] = (px[2 * y * size + 2 * x] + px[2 * y * size + 2 * x + 1] + px[(2 * y + 1) * size + 2 * x] + px[(2 * y + 1) * size + 2 * x + 1]) / 4f;
            (px, size) = (smaller, next);
        }
    }

    internal static float PlateTexel(int x, int y)
    {
        // Rows of panels, each row cut at other places.
        int row = y / 64, shift = (int)(EnhancedVfx.Hash((uint)row + 91u) % 64), along = (x + shift) % PlateSize, wide = row % 2 == 0 ? 64 : 128;
        uint panel = EnhancedVfx.Hash((uint)(row * 16 + along / wide) + 7u);
        float shade = 0.62f + 0.30f * ((panel & 0xFFFF) / 65535f);
        int dx = Math.Min(along % wide, wide - 1 - along % wide), dy = Math.Min(y % 64, 63 - y % 64);
        if (Math.Min(dx, dy) < 2) return 0.22f;                                    // joint
        if (Math.Min(dx, dy) < 4) shade += 0.08f;                                  // worn edge of the panel
        if (panel % 3 == 0 && along % 16 < 4) shade *= 0.6f;                       // ribs
        float u = MathF.Tau * x / PlateSize, v = MathF.Tau * y / PlateSize;
        float soot = 0.5f + 0.25f * MathF.Sin(2f * u + 1.3f * MathF.Sin(v)) + 0.25f * MathF.Sin(3f * v + 1.7f * MathF.Sin(2f * u));
        return MathHelper.Clamp(shade * (0.45f + 0.55f * soot), 0f, 1f);
    }

    public void Dispose() { _effect.Dispose(); _plate.Dispose(); }
}
