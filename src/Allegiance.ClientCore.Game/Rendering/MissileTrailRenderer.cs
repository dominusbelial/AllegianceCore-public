using System.Collections.Generic;
using Allegiance.Core.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using XnaVec = Microsoft.Xna.Framework.Vector3;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// P545 — draws the missile exhaust trail the native way: real <b>smoke</b>
/// and <b>fire</b> artwork textures (<c>e_smokebmp</c> / <c>e_firebmp</c>,
/// loaded through <see cref="NativeEffectTextures"/>) tinted by native's exact
/// colour/alpha/size curves (<see cref="NativeParticleCurves"/>) and drawn
/// with native's additive particle-decal blend. Replaces the old procedurally
/// generated <b>white</b> soft blob, whose bright stacked quads summed to a
/// solid white patch wherever fire concentrated.
/// </summary>
/// <remarks>
/// <para><b>Native (particlegeo.cpp).</b> Missiles reuse the afterburner
/// exhaust: <c>AddFire</c> (<c>FireBehavior::Render</c>,
/// particlegeo.cpp:68-129) and <c>AddSmoke</c> (<c>SmokeBehavior::Render</c>,
/// particlegeo.cpp:24-66). Smoke is tinted <c>(0.25c, 0.2c, 0.25c, 0.25c)</c>
/// (max alpha 0.25) and grows 0.75→3.0×; fire ramps up white then yellow→red
/// while shrinking. Both are drawn with the default <c>DrawDecal</c> blend
/// <c>BlendModeAdd</c> (engine/context.h:929) — additive — with a per-particle
/// rotation angle. The real grey smoke texture + dim tint means stacked puffs
/// stay grey, never blowing out to white.</para>
/// <para><b>Sizes (DS1).</b> <c>m_fSize</c> is HALF a decal's side: its corners lie that far along each axis
/// (<c>engine/context.cpp:211-224</c>). Until DS1 the port halved it once more, so every puff had a quarter of its area.</para>
/// <para><b>P546 Enhanced smoke.</b> When constructed with an
/// <see cref="EnhancedSmokeField"/> (Enhanced mode), the <em>smoke</em> puffs
/// are drawn through that field instead — animated CC0 smoke, premultiplied,
/// sector-lit (P530) and near-camera-faded (see
/// <see cref="Draw(IReadOnlyList{TrailParticleView}, Vector3, Matrix, Matrix, SectorLighting?, ParticleNearFade)"/>).
/// The <em>fire</em> puffs always stay on the native additive (capped) fire art.
/// With <c>null</c> (Native mode) the behaviour is byte-for-byte the P545
/// additive smoke path.</para>
/// </remarks>
public sealed class MissileTrailRenderer : IDisposable
{
    private readonly NativeEffectTextures _native;
    private readonly ParticleBillboardBatcher _batcher;
    private readonly List<ParticleBillboard> _fire = [];
    private readonly List<ParticleBillboard> _smoke = [];
    private readonly List<EnhancedSmokeField.Puff> _smokePuffs = [];
    private readonly EnhancedSmokeField? _enhancedSmoke;

    /// <summary>WL1 — draw the original's picture smoke even where the enhanced smoke is there.</summary>
    public bool Classic { get; set; }

    private EnhancedSmokeField? EnhancedSmoke => Classic ? null : _enhancedSmoke;

    public MissileTrailRenderer(GraphicsDevice gd, NativeEffectTextures native,
        EnhancedSmokeField? enhancedSmoke = null)
    {
        _native = native;
        _batcher = new ParticleBillboardBatcher(gd);
        _enhancedSmoke = enhancedSmoke;
    }

    /// <summary>
    /// Draw every live particle as a textured, rotated billboard with native
    /// colour/size curves. <paramref name="cameraEye"/> is the camera's true
    /// world position (subtracted so vertex positions stay small, the P207
    /// lesson); <paramref name="view"/>/<paramref name="projection"/> are the
    /// frame's real camera matrices (supplying the billboard basis).
    /// <paramref name="sectorLight"/>/<paramref name="near"/> are used only in
    /// Enhanced mode (sector-tint + near-camera-fade the smoke).
    /// </summary>
    public void Draw(IReadOnlyList<TrailParticleView> particles, Vector3 cameraEye, Matrix view, Matrix projection,
        SectorLighting? sectorLight = null, ParticleNearFade near = default, ParticleFarFade far = default,
        ChaseOccluder occ = default, SoftParticleContext? soft = null)
    {
        if (particles.Count == 0) return;

        var fire = ParticleStaging.Begin(_fire, particles.Count);
        var smoke = ParticleStaging.Begin(_smoke, particles.Count);
        var smokePuffs = EnhancedSmoke is null ? null : ParticleStaging.Begin(_smokePuffs, particles.Count);

        for (int i = 0; i < particles.Count; i++)
        {
            var p = particles[i];
            float rem = MathHelper.Clamp(p.RemainingFrac, 0f, 1f);
            var centre = new XnaVec(p.Position.X, p.Position.Y, p.Position.Z) - cameraEye;
            float angle = NativeSmoke.Angle(p.Seed);
            if (p.Kind == TrailParticleKind.Fire)
            {
                var f = NativeParticleCurves.ComputeFire(1f - rem);   // lifeFrac
                fire.Add(new ParticleBillboard(centre, p.Size * f.SizeScale,
                    new Color(f.R, f.G, f.B, f.A), angle));
            }
            else if (EnhancedSmoke is not null)
            {
                // Enhanced: animated CC0 smoke, premultiplied, sector-lit, near/far faded, own-ship occluded. DS1: one puff
                // for each native particle; at native's density they overlap without P561's split into three.
                smokePuffs!.Add(EnhancedSmokeSizing.NativePuff(new XnaVec(p.Position.X, p.Position.Y, p.Position.Z), p.Size, rem, p.Seed));
            }
            else
            {
                var sc = NativeParticleCurves.SmokeColor(rem);
                smoke.Add(new ParticleBillboard(centre, p.Size * NativeParticleCurves.SmokeSizeScale(rem),
                    new Color(sc.R, sc.G, sc.B, sc.A), angle));
            }
        }

        // The enhanced smoke covers what is behind it; the fire goes on top, as native's smoke never dims it (both only add light).
        if (EnhancedSmoke is { } es && smokePuffs!.Count > 0)
            es.Draw(smokePuffs, cameraEye, view, projection, sectorLight, near, far, occ, soft);
        else if (smoke.Count > 0)
            _batcher.Draw(smoke, _native.TextureFor(NativeEffectTextures.SmokeStem) ?? _native.SoftFallback, view, projection);
        if (fire.Count > 0)
            _batcher.Draw(fire, _native.TextureFor(NativeEffectTextures.FireStem) ?? _native.SoftFallback, view, projection);
    }

    /// <summary>RS1 — soft round lights that only add to the picture.</summary>
    public void DrawGlow(IReadOnlyList<ParticleBillboard> lights, Matrix view, Matrix projection)
    {
        if (lights.Count > 0) _batcher.Draw(lights, _native.SoftFallback, view, projection);
    }

    public void Dispose() => _batcher.Dispose();
}
