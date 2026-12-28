using System;
using System.Collections.Generic;
using Allegiance.Core.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>FX1/FX2 — draws an <see cref="ExplosionEjecta"/> frame around the volumetric
/// fireball: <see cref="DrawBehind"/> before it, <see cref="DrawInFront"/> after it.
/// <para>FX2 smoke: every puff takes one of four generated masks whose outline is eaten away by
/// noise, so no disc edge shows. Each corner is coloured by which way it faces: warm towards the
/// blast, sector light elsewhere. All puffs share one texture and so one draw call.</para></summary>
public sealed class ExplosionEjectaRenderer : IDisposable
{
    /// <summary>Streaks and embers are drawn this much brighter than their colour: the hot core
    /// clips to white on an 8-bit target and stays above 1 on the HDR one.</summary>
    public const float SparkIntensity = 2.2f;

    private readonly ParticleBillboardBatcher _batcher;
    private readonly ParticleQuadBuffers _quads = new();
    private readonly SoftParticleRenderer? _soft;
    private readonly Texture2D _spark, _chunk, _puffs;

    /// <param name="soft">Shared; owned by the caller.</param>
    public ExplosionEjectaRenderer(GraphicsDevice gd, SoftParticleRenderer? soft)
    {
        _batcher = new ParticleBillboardBatcher(gd);
        _soft = soft;
        _spark = MakeSpark(gd);
        _chunk = MakeChunk(gd);
        _puffs = MakePuffs(gd);
    }

    public void DrawBehind(ExplosionEjecta ejecta, Matrix view, Matrix projection, SectorLighting? light,
        ParticleNearFade near, ParticleFarFade far, ChaseOccluder occluder, SoftParticleContext? soft) =>
        DrawSmoke(ejecta.SmokeBehind, view, projection, light, near, far, occluder, soft);

    public void DrawInFront(ExplosionEjecta ejecta, Matrix view, Matrix projection, SectorLighting? light,
        ParticleNearFade near, ParticleFarFade far, ChaseOccluder occluder, SoftParticleContext? soft)
    {
        _batcher.DrawAxisQuads(ejecta.Debris, _chunk, view, projection, _batcher.Premultiplied);
        PassMarks.Done("debris");
        DrawSmoke(ejecta.SmokeInFront, view, projection, light, near, far, occluder, soft);
        PassMarks.Done("smoke in front");
        _batcher.DrawAxisQuads(ejecta.Sparks, _spark, view, projection, intensity: SparkIntensity);
        PassMarks.Done("sparks");
    }

    /// <summary>Premultiplied colour of a puff corner lying towards <paramref name="outward"/>
    /// from the puff's centre.</summary>
    public static Vector3 SmokeLight(Vector3 outward, Vector3 toFire, float heat, Vector3 cool, Vector3 toKey)
    {
        // Half-Lambert on both lights: smoke scatters, so the far side is dim rather than black.
        float fire = 0.5f + 0.5f * Vector3.Dot(outward, toFire), key = 0.5f + 0.5f * Vector3.Dot(outward, toKey);
        return cool * (0.30f + 0.56f * key) + FireLight * (heat * (0.22f + 1.75f * fire * fire * fire));
    }

    private static readonly Vector3 FireLight = new(1f, 0.40f, 0.10f);

    private void DrawSmoke(List<ExplosionEjecta.SmokePuff> puffs, Matrix view, Matrix projection, SectorLighting? light,
        ParticleNearFade near, ParticleFarFade far, ChaseOccluder occluder, SoftParticleContext? soft)
    {
        if (puffs.Count == 0) return;
        _quads.Get(puffs.Count, out var verts, out var indices);
        var right = new Vector3(view.M11, view.M21, view.M31);
        var up = new Vector3(view.M12, view.M22, view.M32);
        var cool = EnhancedVfx.LitSmokeTint(light);
        var toKey = light is { } l ? new Vector3(l.KeyDirection.X, l.KeyDirection.Y, l.KeyDirection.Z) : Vector3.Up;
        int n = 0;
        foreach (var p in puffs)
        {
            float dist = p.CentreEye.Length();
            float half = p.Half * ParticleFarFade.SizeFactor(dist, far.Enabled, far.FadeStart, far.FadeEnd, far.FarSizeScale);
            // A puff this big reaches the lens before its centre does.
            float alpha = p.Alpha * ParticleNearFade.Factor(dist - half * 0.5f, near.Enabled, near.FadeStart, near.FadeEnd)
                * ParticleFarFade.AlphaFactor(dist, far.Enabled, far.FadeStart, far.FadeEnd, far.FarAlpha)
                * ChaseOccluder.AlphaFactor(occluder, p.CentreEye, projection);
            if (alpha <= 0.004f) continue;
            float c = MathF.Cos(p.Angle), s = MathF.Sin(p.Angle);
            var x = right * c + up * s;
            var y = up * c - right * s;
            float u = (p.Shape & 1) * 0.5f, v = (p.Shape >> 1) * 0.5f;
            void Corner(int at, float dx, float dy)
            {
                var outward = (x * dx + y * dy) * 0.70710678f;
                var rgb = SmokeLight(outward, p.ToFire, p.Heat, cool, toKey) * alpha;
                verts[n * 4 + at] = new VertexPositionColorTexture(p.CentreEye + (x * dx + y * dy) * half,
                    new Color(rgb.X, rgb.Y, rgb.Z, alpha), new Vector2(u + 0.25f + 0.25f * dx, v + 0.25f - 0.25f * dy));
            }
            Corner(0, -1f, 1f); Corner(1, 1f, 1f); Corner(2, 1f, -1f); Corner(3, -1f, -1f);
            int i = n * 6, first = n * 4;
            indices[i] = (short)first; indices[i + 1] = (short)(first + 1); indices[i + 2] = (short)(first + 2);
            indices[i + 3] = (short)first; indices[i + 4] = (short)(first + 2); indices[i + 5] = (short)(first + 3);
            n++;
        }
        if (n == 0) return;
        if (soft is { } depth && _soft is { IsUsable: true } && _soft.TryDraw(verts, indices, n, _puffs, view, projection, depth)) return;
        _batcher.DrawQuads(verts, indices, n, _puffs, view, projection, _batcher.Premultiplied);
    }

    /// <summary>A streak flying towards +U: white-hot along the core and at the head, orange at
    /// the edges and down the fading tail. Straight alpha, for additive drawing.</summary>
    private static Texture2D MakeSpark(GraphicsDevice gd)
    {
        const int w = 64, h = 16;
        var px = new Color[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float u = (x + 0.5f) / w, v = MathF.Abs((y + 0.5f) / h * 2f - 1f);
                float along = u < 0.82f ? MathF.Pow(u / 0.82f, 1.6f) : 1f - MathF.Pow((u - 0.82f) / 0.18f, 2f);
                float across = MathF.Pow(1f - v, 2f);
                float white = MathHelper.Clamp(along * across * 2.6f - 0.25f, 0f, 1f);
                px[y * w + x] = new Color(1f, MathHelper.Lerp(0.62f, 1f, white), MathHelper.Lerp(0.30f, 1f, white), along * across);
            }
        var tex = new Texture2D(gd, w, h);
        tex.SetData(px);
        return tex;
    }

    private const int PuffSize = 128;

    /// <summary>Four puff masks in a 2 x 2 sheet with mip levels, premultiplied.</summary>
    private static Texture2D MakePuffs(GraphicsDevice gd)
    {
        int size = PuffSize * 2;
        var px = new Color[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                var (shade, a) = PuffTexel(x / PuffSize + y / PuffSize * 2,
                    (x % PuffSize + 0.5f) / PuffSize * 2f - 1f, (y % PuffSize + 0.5f) / PuffSize * 2f - 1f);
                px[y * size + x] = new Color(shade * a, shade * a, shade * a, a);
            }
        var tex = new Texture2D(gd, size, size, true, SurfaceFormat.Color);
        for (int level = 0; ; level++)
        {
            tex.SetData(level, null, px, 0, px.Length);
            if (size == 1) return tex;
            int next = size / 2;
            var smaller = new Color[next * next];
            for (int y = 0; y < next; y++)
                for (int x = 0; x < next; x++)
                {
                    Color a = px[2 * y * size + 2 * x], b = px[2 * y * size + 2 * x + 1];
                    Color c = px[(2 * y + 1) * size + 2 * x], d = px[(2 * y + 1) * size + 2 * x + 1];
                    smaller[y * next + x] = new Color((a.R + b.R + c.R + d.R) / 4, (a.G + b.G + c.G + d.G) / 4,
                        (a.B + b.B + c.B + d.B) / 4, (a.A + b.A + c.A + d.A) / 4);
                }
            (px, size) = (smaller, next);
        }
    }

    /// <summary>Brightness and opacity of puff mask <paramref name="shape"/> at
    /// (<paramref name="x"/>, <paramref name="y"/>) in [-1, 1]. Opacity falls smoothly from the
    /// middle and noise eats into it, so the outline is ragged, and it is 0 before the quad's edge.</summary>
    public static (float Shade, float Alpha) PuffTexel(int shape, float x, float y)
    {
        float r = MathF.Sqrt(x * x + y * y);
        if (r >= 1f) return (0f, 0f);
        float ox = 17.3f * shape + 5f, oy = 9.1f * shape + 3f;
        // Bend the lookup so the lumps curl.
        float bx = Noise(x * 2f + ox + 40f, y * 2f + oy) - 0.5f, by = Noise(x * 2f + ox, y * 2f + oy + 40f) - 0.5f;
        float lumps = Fbm(x * 2.6f + bx * 1.3f + ox, y * 2.6f + by * 1.3f + oy);
        float body = (1f - r) * (1f - r * r) * 1.9f + (lumps - 0.5f) * 1.5f * (1f - r * 0.6f);
        float a = MathHelper.Clamp(body, 0f, 1f);
        a = a * a * (3f - 2f * a) * MathHelper.Clamp((1f - r) * 4f, 0f, 1f);
        return (MathHelper.Clamp(0.50f + (lumps - 0.40f) * 2.2f, 0.25f, 1f), a);
    }

    private static float Fbm(float x, float y) =>
        (Noise(x, y) * 8f + Noise(x * 2.03f, y * 2.03f) * 4f + Noise(x * 4.1f, y * 4.1f) * 2f + Noise(x * 8.3f, y * 8.3f)) / 15f;

    private static float Noise(float x, float y)
    {
        int xi = (int)MathF.Floor(x), yi = (int)MathF.Floor(y);
        float fx = x - xi, fy = y - yi;
        fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy);
        static float At(int x, int y) => (EnhancedVfx.Hash((uint)x * 0x9E3779B1u ^ (uint)y * 0x85EBCA77u) & 0xFFFF) / 65535f;
        return MathHelper.Lerp(MathHelper.Lerp(At(xi, yi), At(xi + 1, yi), fx),
            MathHelper.Lerp(At(xi, yi + 1), At(xi + 1, yi + 1), fx), fy);
    }

    /// <summary>A small jagged plate, premultiplied, with a brighter upper edge.</summary>
    private static Texture2D MakeChunk(GraphicsDevice gd)
    {
        const int size = 32;
        ReadOnlySpan<float> rim = [0.95f, 0.62f, 0.88f, 0.70f, 1.0f, 0.55f, 0.82f, 0.74f];
        var px = new Color[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) / size * 2f - 1f, dy = (y + 0.5f) / size * 2f - 1f;
                float at = (MathF.Atan2(dy, dx) / MathF.Tau + 1f) % 1f * rim.Length;
                int i = (int)at % rim.Length;
                float edge = MathHelper.Lerp(rim[i], rim[(i + 1) % rim.Length], at - (int)at);
                float a = MathHelper.Clamp((edge - MathF.Sqrt(dx * dx + dy * dy)) * size * 0.4f, 0f, 1f);
                float shade = (0.72f - 0.28f * dy) * a;
                px[y * size + x] = new Color(shade, shade, shade, a);
            }
        var tex = new Texture2D(gd, size, size);
        tex.SetData(px);
        return tex;
    }

    public void Dispose()
    {
        _batcher.Dispose();
        _spark.Dispose();
        _chunk.Dispose();
        _puffs.Dispose();
    }
}
