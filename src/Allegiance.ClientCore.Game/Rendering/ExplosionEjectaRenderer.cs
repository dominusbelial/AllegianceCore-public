using System;
using Allegiance.Core.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>FX1 — draws an <see cref="ExplosionEjecta"/> frame around the volumetric
/// fireball: <see cref="DrawBehind"/> before it, <see cref="DrawInFront"/> after it.
/// Smoke is an <see cref="EnhancedSmokeField"/> playing the wispy CC0 film, whose ragged
/// edges merge into streamers where the billowy film shows separate discs.</summary>
public sealed class ExplosionEjectaRenderer : IDisposable
{
    private readonly ParticleBillboardBatcher _batcher;
    private readonly EnhancedSmokeField _smoke;
    private readonly Texture2D _spark;
    private readonly Texture2D _chunk;

    /// <param name="vfx">Shared textures; owned by the caller.</param>
    public ExplosionEjectaRenderer(GraphicsDevice gd, VfxAssets vfx, SoftParticleRenderer? soft)
    {
        _batcher = new ParticleBillboardBatcher(gd);
        _spark = vfx.SoftDisc;
        _smoke = new EnhancedSmokeField(gd, vfx, soft, vfx.WispySmoke.Length > 0 ? vfx.WispySmoke : null);
        _chunk = MakeChunk(gd);
    }

    public void DrawBehind(ExplosionEjecta ejecta, Vector3 eye, Matrix view, Matrix projection, SectorLighting? light,
        ParticleNearFade near, ParticleFarFade far, ChaseOccluder occluder, SoftParticleContext? soft) =>
        _smoke.Draw(ejecta.SmokeBehind, eye, view, projection, light, near, far, occluder, soft);

    public void DrawInFront(ExplosionEjecta ejecta, Vector3 eye, Matrix view, Matrix projection, SectorLighting? light,
        ParticleNearFade near, ParticleFarFade far, ChaseOccluder occluder, SoftParticleContext? soft)
    {
        _batcher.DrawAxisQuads(ejecta.Debris, _chunk, view, projection, _batcher.Premultiplied);
        _smoke.Draw(ejecta.SmokeInFront, eye, view, projection, light, near, far, occluder, soft);
        _batcher.DrawAxisQuads(ejecta.Sparks, _spark, view, projection);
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
        _smoke.Dispose();
        _chunk.Dispose();
    }
}
