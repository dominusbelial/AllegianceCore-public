using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>AS2 — remodelled asteroids (<c>visuals.asteroids.remodel</c>): the flag, and which mesh each rock is
/// drawn with. Everything else about a rock stays as it is.</summary>
public sealed partial class Game1
{
    /// <summary>Makes the pack's rocks; null without a remodel pack.</summary>
    private Func<HdMaterialRenderer, RemodelledRocks>? _rockRemodel;

    private void SyncRockRemodel()
    {
        if (_nativeAsteroidRenderer?.Remodel is { } remodel)
            remodel.Enabled = _asteroidsNative && _visuals.IsOn(VisualFlags.AsteroidRemodelKey);
    }

    /// <summary>The mesh for one rock in this frame. Both passes, and both eyes in VR, use this answer.</summary>
    private RockDetail RockDetailNow(short id, string modelStem, float radius, Vector3 fromEye)
    {
        if (_nativeAsteroidRenderer.Remodel is not { Enabled: true }) return RockDetail.Classic;
        _rockDetails.TryGetValue(id, out var detail);
        if (!VrRepeatPass)
            // The window's height, not a scaled-down scene's: the limits are about what the pilot sees.
            _rockDetails[id] = detail = RockDetailRule.Next(detail, RockDetailRule.Pixels(radius, fromEye.Length(),
                _frameCamera.Projection.M22, GraphicsDevice.PresentationParameters.BackBufferHeight));
        // Not in VR: the two eyes see a little more than either one.
        if (!VrEyePass && !RockDetailRule.InView(Vector3.TransformNormal(fromEye, _frameCamera.View), radius, _frameCamera.Projection))
            return RockDetail.Classic;
        return _nativeAsteroidRenderer.DetailFor(modelStem, detail);
    }
}
