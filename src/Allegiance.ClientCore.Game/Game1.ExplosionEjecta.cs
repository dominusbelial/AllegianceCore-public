using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame;

public sealed partial class Game1
{
    /// <summary>FX1 — this frame's sparks, smoke and debris, or null when
    /// <c>visuals.explosions.ejecta</c> is off or the Volumetric tier is not live.</summary>
    private ExplosionEjecta? GatherExplosionEjecta(short sector, Vector3 eye, Matrix view, long nowMs)
    {
        bool on = _vfxAssets is not null && VisualFlags.ExplosionEjectaActive(_visuals, _effectsQuality);
        if (_flightEffects.SyncEjecta(on) is not { } ejecta) return null;
        _ejectaRenderer ??= new ExplosionEjectaRenderer(GraphicsDevice, _vfxAssets!, _post?.Soft);
        ejecta.Observe(_drawExplosions, nowMs);
        ejecta.Gather(sector, eye, view, _upscaling.Effects,
            _radialViewActive ? _radialViewRange : float.PositiveInfinity, _benchmarkEffectsDensity);
        return ejecta;
    }
}
