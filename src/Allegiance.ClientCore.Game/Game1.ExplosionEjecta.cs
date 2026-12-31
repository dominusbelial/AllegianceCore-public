using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame;

public sealed partial class Game1
{
    /// <summary>FX1 — this frame's sparks, smoke and debris, or null when
    /// <c>visuals.explosions.ejecta</c> is off or the Volumetric tier is not live.</summary>
    private ExplosionEjecta? GatherExplosionEjecta(short sector, Vector3 eye, Matrix view, long nowMs)
    {
        bool on = _vfxAssets is not null && VisualFlags.ExplosionEjectaActive(_visuals, ShownEffects, _upscaling.Effects);
        if (VisualFlags.ExplosionFireActive(_visuals, ShownEffects)) LoadNearVolumes();
        if (_flightEffects.SyncEjecta(on) is not { } ejecta) return null;
        _ejectaRenderer ??= new ExplosionEjectaRenderer(GraphicsDevice, _post?.Soft, _shaders?.Load(SmokeUpscale.ShaderPath));
        ejecta.Solid = _visuals.Choice(VisualFlags.ExplosionDebrisKey) == 1;
        ejecta.Observe(_drawExplosions, nowMs);
        ejecta.Gather(sector, eye, view, _upscaling.Effects,
            _radialViewActive ? _radialViewRange : float.PositiveInfinity, _benchmarkEffectsDensity);
        return ejecta;
    }

    private VolumetricRenderer? _volumetricNearRenderer;
    private bool _volumetricNearTried;

    /// <summary>FX2 — the raymarched fireball of the ejecta look: more detail the closer it is, and
    /// real depth. Loaded the first time the flag is on; if the shader is unusable the stock one stays.</summary>
    private void LoadNearVolumes()
    {
        if (_volumetricNearTried || _volumetricRenderer is null) return;
        _volumetricNearTried = true;
        if (_shaders?.Load(VolumetricNearQuality.ShaderPath) is not { } effect) return;
        var renderer = new VolumetricRenderer(effect, nearQuality: true, _shaders?.Load(SmokeUpscale.ShaderPath));
        if (!renderer.IsUsable) { renderer.Dispose(); return; }
        renderer.Preload(GraphicsDevice);
        _volumetricNearRenderer = renderer;
    }

    private VolumetricRenderer? _volumetricUltraRenderer;
    private bool _volumetricUltraTried;

    /// <summary>UL2 — the fire of the Ultra look, loaded the first time it is chosen; null when it is not or its shader is unusable.</summary>
    private VolumetricRenderer? UltraVolumes()
    {
        if (_visuals.Choice(VisualFlags.ExplosionFireKey) != 1) return null;
        if (!_volumetricUltraTried && _shaders?.Load(VolumetricNearQuality.UltraShaderPath) is { } effect)
        {
            var renderer = new VolumetricRenderer(effect, nearQuality: true, _shaders.Load(SmokeUpscale.ShaderPath));
            if (renderer.IsUsable) { renderer.Preload(GraphicsDevice); _volumetricUltraRenderer = renderer; }
            else renderer.Dispose();
        }
        _volumetricUltraTried = true;
        return _volumetricUltraRenderer;
    }

    /// <summary>The raymarcher for this frame.</summary>
    private VolumetricRenderer? RaymarchedVolumes(bool newFire) =>
        (newFire ? UltraVolumes() ?? _volumetricNearRenderer : null) ?? _volumetricRenderer;
}
