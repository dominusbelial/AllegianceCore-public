using System;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Sky;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// SK3B — the sector's planet in the computed sky (<c>visuals.space.planets</c>): which world, when its maps load, and how much of
/// the sun it covers. Without the private planet pack, or with a damaged one, the map's own planet picture is drawn as the old sky
/// tiers draw it. Drawing only: nothing here is read by targeting, detection or bots. With the flag off none of its objects exist.
/// </summary>
public sealed partial class Game1
{
    private PlanetRenderer? _planets;
    private PlanetPoster? _planetPicture;
    private Allegiance.Core.DataClusterIGC? _planetPictureFor;
    private bool _planetsTried;
    private Action<SkyDraw>? _drawPlanet;

    /// <summary>Once per frame, when the sector's look is known and before the sun uses <see cref="_planetSunSeen"/>.</summary>
    private void PreparePlanet()
    {
        _planetSunSeen = 1f;
        if (_proceduralSky is null || !_visuals.IsOn(VisualFlags.PlanetsKey))
        {
            if (_planetsTried) ReleasePlanets();
            return;
        }
        if (!_planetsTried)
        {
            _planetsTried = true;
            _planets = CreatePlanets();
        }
        if (_proceduralSky.Planet is null) _proceduralSky.Planet = _drawPlanet ??= DrawPlanet;

        var planet = _sunLook?.Planet;
        if (_planets is not null)
        {
            _planets.Seconds = _session.World.MissionElapsedSeconds() ?? _nowSeconds;
            _planets.Cheap = _upscaling.Effects == State.EffectsDetail.Low;
            _planets.Want(planet?.World);
        }
        if (_sunLook is { HasSun: true } look && planet is { } body && _planets is { Loaded: not null } shown)
        {
            float sun = SunOn ? look.Sun.CoreDegrees : ProceduralSun.DiscDegrees;
            _planetSunSeen = 1f - shown.Opacity * (1f - body.SunSeen(look.SunDirection, MathHelper.ToRadians(sun)));
        }
        _proceduralSky.SunSeen = _planetSunSeen;
    }
    private float _planetSunSeen = 1f;

    private PlanetRenderer? CreatePlanets()
    {
        string? why = null;
        if (PlanetPack.Find(AssetSources.RemodelPackRoot) is not { } pack) why = "no planet pack (folder planets in the remodel pack)";
        else if (HdCompressedUpload.TryCreate() is not { Bptc: true } upload) why = "this graphics card cannot read the planet pack";
        else if (_shaders?.Load(PlanetRenderer.ShaderPath) is not { } effect) why = "the planet shader is unavailable";
        else
            try { return new PlanetRenderer(GraphicsDevice, effect, upload, pack); }
            catch (InvalidOperationException e) { why = e.Message; }
        Console.WriteLine($"[planet] {why}: the map's own planet picture instead");
        return null;
    }

    /// <summary>The sky calls this between the sun's disc and its glow.</summary>
    private void DrawPlanet(SkyDraw sky)
    {
        if (sky.Glimpse) return;
        if (_planets is not null && (sky.Look.Planet is not { } planet || !_planets.Failed(planet.World))) { _planets.Draw(sky); return; }
        if (_frame.Sky is not { } sector) return;
        _planetPicture ??= new PlanetPoster(GraphicsDevice, _assets) { Preparation = _sectorTextures };
        if (_planetPictureFor != sector) { _planetPictureFor = sector; _planetPicture.SetCluster(sector); }
        GraphicsDevice.BlendState = Microsoft.Xna.Framework.Graphics.BlendState.AlphaBlend;
        _planetPicture.Draw(sky.View, sky.Projection, Vector3.Zero, BlackSkyRenderer.PlanetDist);
    }

    private void ReleasePlanets()
    {
        _planets?.Dispose();
        _planetPicture?.Dispose();
        (_planets, _planetPicture, _planetPictureFor, _planetsTried) = (null, null, null, false);
        if (_proceduralSky is not null) (_proceduralSky.Planet, _proceduralSky.SunSeen) = (null, 1f);
    }
}
