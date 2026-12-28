using System.Collections.Generic;
using Allegiance.Core.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using XnaVec = Microsoft.Xna.Framework.Vector3;

namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>
/// P545 — draws the ship engine-thrust trail the native way: real <b>smoke</b>
/// and <b>fire</b> artwork (<c>e_smokebmp</c> / <c>e_firebmp</c>) tinted by
/// native's exact colour/alpha/size curves (<see cref="NativeParticleCurves"/>)
/// with native's additive particle-decal blend — replacing the procedural
/// white soft blob. Native FireBehavior (particlegeo.cpp:68-129) gives the
/// bright orange/white nozzle flame; SmokeBehavior (particlegeo.cpp:24-66)
/// gives the dim grey expanding plume. See
/// <see cref="ShipEngineTrailParticles"/> for the emitter's native size/velocity
/// math; this renderer draws each particle at that native base size times the
/// native Fire/Smoke size curves.
/// </summary>
/// <remarks>
/// <para><b>P546 Enhanced smoke.</b> Constructed with an
/// <see cref="EnhancedSmokeField"/> (Enhanced mode), the <em>smoke</em> puffs
/// are drawn through that field (animated CC0 smoke, premultiplied,
/// sector-lit P530, near-faded); fire always stays native additive (capped).
/// With <c>null</c> (Native mode) the behaviour is byte-for-byte the P545 path.</para>
/// </remarks>
public sealed class ShipEngineTrailRenderer : IDisposable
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

    public ShipEngineTrailRenderer(GraphicsDevice gd, NativeEffectTextures native,
        EnhancedSmokeField? enhancedSmoke = null)
    {
        _native = native;
        _batcher = new ParticleBillboardBatcher(gd);
        _enhancedSmoke = enhancedSmoke;
    }

    /// <summary>Draw every live particle as a textured, rotated billboard with
    /// native colour/size curves (see <see cref="MissileTrailRenderer.Draw"/>
    /// for the camera-relative / view conventions).
    /// <paramref name="sectorLight"/>/<paramref name="near"/> are used only in
    /// Enhanced mode (sector-tint + near-camera-fade the smoke).</summary>
    public void Draw(IReadOnlyList<TrailParticleView> particles, Vector3 cameraEye, Matrix view, Matrix projection,
        SectorLighting? sectorLight = null, ParticleNearFade near = default, ParticleFarFade far = default,
        ChaseOccluder occ = default, SoftParticleContext? soft = null)
    {
        if (particles.Count == 0) return;

        var fire = ParticleStaging.Begin(_fire, particles.Count);
        var smoke = ParticleStaging.Begin(_smoke, particles.Count);
        var smokePuffs = EnhancedSmoke is null ? null : ParticleStaging.Begin(_smokePuffs, particles.Count, EnhancedSmokeSizing.TrailSubPuffs);

        for (int i = 0; i < particles.Count; i++)
        {
            var p = particles[i];
            float rem = MathHelper.Clamp(p.RemainingFrac, 0f, 1f);
            var centre = new XnaVec(p.Position.X, p.Position.Y, p.Position.Z) - cameraEye;
            float angle = ParticleBillboardBatcher.RotationSeed(centre);
            if (p.Kind == TrailParticleKind.Fire)
            {
                var f = NativeParticleCurves.ComputeFire(1f - rem);
                fire.Add(new ParticleBillboard(centre, p.Size * 0.5f * f.SizeScale,
                    new Color(f.R, f.G, f.B, f.A), angle));
            }
            else if (EnhancedSmoke is not null)
            {
                // Enhanced: P561 native-derived size (≤1.5× native) split into
                // overlapping sub-puffs for a continuous plume.
                uint seed = EnhancedVfx.Hash((uint)((long)(p.Position.X * 9973f) ^
                                                     (long)(p.Position.Y * 8191f) ^
                                                     (long)(p.Position.Z * 65537f)));
                EnhancedSmokeSizing.SplatTrailPuffs(
                    new XnaVec(p.Position.X, p.Position.Y, p.Position.Z), p.Size, rem, seed, smokePuffs!);
            }
            else
            {
                var sc = NativeParticleCurves.SmokeColor(rem);
                smoke.Add(new ParticleBillboard(centre, p.Size * 0.5f * NativeParticleCurves.SmokeSizeScale(rem),
                    new Color(sc.R, sc.G, sc.B, sc.A), angle));
            }
        }

        if (fire.Count > 0)
            _batcher.Draw(fire, _native.TextureFor(NativeEffectTextures.FireStem) ?? _native.SoftFallback, view, projection);
        if (EnhancedSmoke is { } es && smokePuffs!.Count > 0)
            es.Draw(smokePuffs, cameraEye, view, projection, sectorLight, near, far, occ, soft);
        else if (smoke.Count > 0)
            _batcher.Draw(smoke, _native.TextureFor(NativeEffectTextures.SmokeStem) ?? _native.SoftFallback, view, projection);
    }

    public void Dispose() => _batcher.Dispose();
}
