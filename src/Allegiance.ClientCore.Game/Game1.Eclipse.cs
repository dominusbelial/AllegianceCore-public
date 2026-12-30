using System;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Sky;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>Eclipses (<c>visuals.space.eclipses</c>): huge rocks that circle in the sky and pass the sun, see <see cref="SkyBody"/>. Drawing only: nothing
/// here is read by targeting, detection or bots. With the flag off none of its objects exist.</summary>
public sealed partial class Game1
{
    /// <summary>What is left of the sun's light on ships and bases in a full eclipse: they must stay readable.</summary>
    internal const float EclipseLight = 0.30f;
    private SkyBodiesRenderer? _skyBodies;
    private Action<SkyDraw>? _drawSkyBodies;
    private Action<SkyDraw, bool>? _drawPlanetGroups;

    /// <summary>How much of the sun the rocks cover now, 0..1.</summary>
    private float SunEclipsed => _skyBodies?.Covered ?? 0f;

    /// <summary>Once per frame, when the sector's look is known and before the sun uses it.</summary>
    private void PrepareEclipse()
    {
        if (_proceduralSky is null || !SunOn || !_visuals.IsOn(VisualFlags.EclipsesKey) || _sunLook is not { HasSun: true } look)
        {
            _skyBodies?.Dispose();
            _skyBodies = null;
            if (_proceduralSky is not null) (_proceduralSky.Bodies, _proceduralSky.PlanetGroups) = (null, null);
            return;
        }
        _skyBodies ??= new SkyBodiesRenderer(GraphicsDevice, _shaders?.Load(SkyRockGround.ShaderPath), _assets, Assets.AssetSources.RemodelOver(_assets));
        _skyBodies.Prepare(look, EclipseClock ?? _session.World.MissionElapsedSeconds() ?? _nowSeconds, MathHelper.ToRadians(look.Sun.CoreDegrees));
        _proceduralSky.PlanetGroups = !_visuals.IsOn(VisualFlags.PlanetsKey) ? null : _drawPlanetGroups ??= (sky, behind) => _skyBodies?.DrawGroups(sky, behind);
        _proceduralSky.Bodies = _drawSkyBodies ??= sky =>
        {
            _sun?.DrawCorona(sky, SunEclipsed);
            _skyBodies?.Draw(sky);
        };
    }

    /// <summary>For films and tests.</summary>
    internal double? EclipseClock { get; set; }

    private Allegiance.Core.Rendering.SectorLighting? Eclipsed(Allegiance.Core.Rendering.SectorLighting? light)
        => SunEclipsed <= 0f || light is not { } full ? light : full with { KeyColor = full.KeyColor * (1f - (1f - EclipseLight) * SunEclipsed) };
}
