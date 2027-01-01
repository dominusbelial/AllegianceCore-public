using System;
using Allegiance.ClientCore.MonoGame.Assets;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.MonoGame.Rendering.Sky;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Model;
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
    /// <summary>The planet of the sector the player will probably see next, loaded ahead.</summary>
    private PlanetRenderer? _nextPlanets;
    private short? _nextPlanetSector;
    private PlanetLook? _nextPlanet;
    private Allegiance.Core.DataClusterIGC? _planetSector;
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
        TryPlanets();
        if (_proceduralSky.Planet is null) _proceduralSky.Planet = _drawPlanet ??= DrawPlanet;

        var planet = _sunLook?.Planet;
        if (_planets is not null)
        {
            _planets.Seconds = _session.World.MissionElapsedSeconds() ?? _nowSeconds;
            _planets.Cheap = _upscaling.Effects == State.EffectsDetail.Low;
            bool arrived = _planetSector != _frame.Sky;
            _planetSector = _frame.Sky;
            if (arrived && planet is { } here && _nextPlanets is { Wanted: { } ahead } && _planets.Wanted != here.World && (ahead == here.World || ahead == here.Older))
            {
                (_planets, _nextPlanets) = (_nextPlanets, _planets);
                (_planets.Seconds, _planets.Cheap) = (_nextPlanets.Seconds, _nextPlanets.Cheap);
            }
            if (arrived || _nextPlanetSector is { } was && was == _planetSector?.ClusterId) (_nextPlanetSector, _nextPlanet) = (null, null);   // the choice is made anew
            _planets.Want(planet?.World, planet?.Older);
            if (arrived)
            {
                _planets.Arrive();
                if (planet is { } seen) Console.WriteLine($"[planet] arrived at {seen.World}: {(_planets.Loaded is null ? "not loaded yet" : "already there")}");
            }
        }
        if (_sunLook is { HasSun: true } look && planet is { } body && _planets is { Loaded: not null } shown)
        {
            float sun = SunOn ? look.Sun.CoreDegrees : ProceduralSun.DiscDegrees;
            _planetSunSeen = 1f - shown.Opacity * (1f - body.SunSeen(look.SunDirection, MathHelper.ToRadians(sun)));
        }
        _proceduralSky.SunSeen = _planetSunSeen;
    }
    private float _planetSunSeen = 1f;

    private void TryPlanets()
    {
        if (_planetsTried) return;
        _planetsTried = true;
        _planets = CreatePlanets();
    }

    /// <summary>Once per frame, also in the hangar: loads the planet of the next sector, so that it is there in the first picture after the
    /// launch or the jump. Its maps take about a second. Not for weak cards, which would hold two planets.</summary>
    private void PrepareNextPlanet()
    {
        if (!ProceduralSkyOn || !_visuals.IsOn(VisualFlags.PlanetsKey) || _upscaling.Effects == State.EffectsDetail.Low)
        {
            _nextPlanets?.Dispose();
            (_nextPlanets, _nextPlanetSector, _nextPlanet) = (null, null, null);
            return;
        }
        lock (_session.Gate)
        {
            var world = _session.World;
            var sector = NextPlanetSector(world, _nextPlanetSector);
            if (sector != _nextPlanetSector)
            {
                _nextPlanetSector = sector;
                _nextPlanet = sector is { } next && world.Clusters.TryGetValue(next, out var cluster) ? SectorLook.From(cluster).Planet : null;
            }
        }
        if (_nextPlanet is not { } planet) return;   // keep what is there: the way back is as likely
        TryPlanets();
        if (_planets is null || _planets.Wanted == planet.World) return;
        _nextPlanets ??= CreatePlanets();
        _nextPlanets?.Want(planet.World, planet.Older);
    }

    /// <summary>Before the match, when the ship has no place yet: the sector of the side's first base. Docked: the sector of the base. While a
    /// ripcord counts down: where it leads. In flight: the one behind the nearest aleph; the one chosen before stays until another aleph is
    /// clearly nearer, or a ship halfway between two would load without end.</summary>
    internal static short? NextPlanetSector(ClientWorld world, short? before)
    {
        if (world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own) || own.StationId < 0 && own.SectorId < 0)
        {
            short? home = null;
            if (world.MySideId is { } side)
                foreach (var (id, station) in world.Stations)
                    if (station.SideId == side && (home is null || id < home)) home = id;
            return home is { } first ? world.Stations[first].ClusterId : null;
        }
        if (own.StationId >= 0) return world.Stations.TryGetValue(own.StationId, out var station) ? station.ClusterId : null;
        if (own.SectorId == before) return before;   // just arrived there, and not one picture of it is drawn yet: keep its planet
        // The beacon can stand in another sector than the one asked for.
        short? cord = world.OwnRipcordAnchor is not { } anchor ? null : (IgcObjectType)anchor.Ot switch
        {
            IgcObjectType.Station when world.Stations.TryGetValue(anchor.Oid, out var landing) => landing.ClusterId,
            IgcObjectType.Probe when world.Probes.TryGetValue(anchor.Oid, out var probe) => probe.ClusterId,
            IgcObjectType.Ship when world.Ships.TryGetValue(anchor.Oid, out var carrier) && carrier.SectorId >= 0 => carrier.SectorId,
            _ => world.RipcordTargetSectorId,
        };
        if (cord is { } there && there != own.SectorId) return there;
        if (own.Latest is not { } latest) return null;
        short? nearest = null;
        float least = float.PositiveInfinity, kept = float.PositiveInfinity;
        foreach (var warp in world.Warps.Values)
        {
            if (warp.ClusterId != own.SectorId || warp.Position is not { Length: 3 } p
                || WarpDestinationResolver.DestinationSector(world.Warps, warp.WarpId) is not { } beyond) continue;
            float away = (new Allegiance.Core.Collision.Vector3(p[0], p[1], p[2]) - latest.Position).Length();
            if (beyond == before) kept = Math.Min(kept, away);
            if (away < least) (least, nearest) = (away, beyond);
        }
        return kept * 0.8f <= least && float.IsFinite(kept) ? before : nearest;
    }

    private PlanetRenderer? CreatePlanets()
    {
        string? why = null;
        if (PlanetPack.Find(AssetSources.RemodelPackRoot, ContentFiles.ComesInPacks ? "/Content" : AppContext.BaseDirectory) is not { } pack) why = "no planets (folder planets beside the game or in the remodel pack)";
        else if (HdCompressedUpload.TryCreate() is not { ReadsBc7: true } upload) why = "this graphics card cannot read the planet pack";
        else if (_shaders is not { } shaders) why = "the planet shader is unavailable";
        else
            try { return new PlanetRenderer(GraphicsDevice, shaders.Load, upload, pack); }
            catch (InvalidOperationException e) { why = e.Message; }
        Console.WriteLine($"[planet] {why}: the map's own planet picture instead");
        return null;
    }

    /// <summary>The sky calls this between the sun's disc and its glow.</summary>
    private void DrawPlanet(SkyDraw sky)
    {
        if (sky.Glimpse) return;
        if (_planets is not null && (sky.Look.Planet is not { } planet || !_planets.Failed(planet))) { _planets.Draw(sky); return; }
        if (_frame.Sky is not { } sector) return;
        _planetPicture ??= new PlanetPoster(GraphicsDevice, _assets) { Preparation = _sectorTextures };
        if (_planetPictureFor != sector) { _planetPictureFor = sector; _planetPicture.SetCluster(sector); }
        GraphicsDevice.BlendState = Microsoft.Xna.Framework.Graphics.BlendState.AlphaBlend;
        _planetPicture.Draw(sky.View, sky.Projection, Vector3.Zero, BlackSkyRenderer.PlanetDist);
    }

    private void ReleasePlanets()
    {
        _planets?.Dispose();
        _nextPlanets?.Dispose();
        (_nextPlanets, _nextPlanetSector, _nextPlanet, _planetSector) = (null, null, null, null);
        _planetPicture?.Dispose();
        (_planets, _planetPicture, _planetPictureFor, _planetsTried) = (null, null, null, false);
        if (_proceduralSky is not null) (_proceduralSky.Planet, _proceduralSky.SunSeen) = (null, 1f);
    }
}
