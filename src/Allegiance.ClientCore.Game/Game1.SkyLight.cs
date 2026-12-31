using System;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Sky;
using Allegiance.Core.Rendering;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// SK2 — the light of the computed sky on solid models in the scene (<c>visuals.space.skyLight</c>). Only the light the models are drawn
/// with changes: the target pane, hangar, menus, cabin and particles keep <see cref="_sectorLighting"/>. Drawing only.
/// </summary>
public sealed partial class Game1
{
    private SkyLight? _hullLightFrom;
    private SectorLighting _hullLightNative, _hullLightFull;
    private float _hullLightStrength;
    private double _hullLightSeconds;
    private short _hullLightSector;

    /// <summary>The flag is on, and this sky and lighting can show it. Models without HD maps then follow, so that a picture has one light;
    /// with HD lighting off the classic look stays as it is.</summary>
    private bool SkyLightOn => ProceduralSkyOn && _upscaling.HdTextures && _upscaling.HdPbr && _visuals.IsOn(VisualFlags.SkyLightKey);

    /// <summary>Once per frame, after <see cref="PrepareSun"/> has found the sector's look.</summary>
    private void PrepareHullLight()
    {
        _hullLighting = Eclipsed(_sectorLighting);
        if (!SkyLightOn || _sunLook is not { } look || _sectorLighting is not { } native)
        {
            (_hullLightFrom, _hullLightStrength) = (null, 0f);
            return;
        }
        float step = (float)Math.Clamp(_nowSeconds - _hullLightSeconds, 0.0, 0.1) / HullLight.FadeSeconds;
        _hullLightSeconds = _nowSeconds;
        bool entered = _hullLightSector != look.SectorId;
        _hullLightSector = look.SectorId;
        if (_proceduralSky?.LightOf(look) is not { } light)
        {
            (_hullLightFrom, _hullLightStrength) = (null, 0f);   // its small sky is still being computed
            return;
        }
        if (_hullLightFrom != light || _hullLightNative != native)
        {
            (_hullLightFrom, _hullLightNative, _hullLightFull) = (light, native, HullLight.For(native, light));
            if (entered) _hullLightStrength = 1f;   // it was ready: the new sector starts with its own light
        }
        _hullLightStrength = Math.Min(1f, _hullLightStrength + step);
        _hullLighting = Eclipsed(_hullLightStrength >= 1f ? _hullLightFull : HullLight.For(native, light, _hullLightStrength));
    }
}
