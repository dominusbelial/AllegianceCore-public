using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>BR1 — the original's sky on a web page. Its pictures come over the network when a sector needs them and are made ready
/// a little every frame. Until all of a sector's are there it shows its stars; then nebula and planet come in one picture.
/// The next sector's are fetched ahead.</summary>
public sealed partial class Game1
{
    private const double PageSkyMilliseconds = 3;
    private SlicedSkyTexture? _pageSky;
    private (string Stem, Dictionary<string, Microsoft.Xna.Framework.Graphics.Texture2D> Cache) _pageSkyFor;
    private short? _pageSkyNext;

    /// <summary>Once per frame, also in the hangar.</summary>
    private void StepPageSky()
    {
        if (!ContentFiles.ComesInPacks || ProceduralSkyOn || _nativeSky is null) return;
        if (_pageSky is { } running)
        {
            if (running.Step(PageSkyMilliseconds) is not { } done) return;
            _pageSkyFor.Cache[_pageSkyFor.Stem] = done;
            _pageSky = null;
            return;
        }
        if (_menuSky == _nativeSky && PreparePageSky(OriginalMenuSector)) return;
        if (_frame.Sky is { } here && PreparePageSky(here)) return;
        if (_newSkyComing) return;   // the next sector's would hold up the new sky, which then needs none of them
        DataClusterIGC? next = null;
        lock (_session.Gate)
        {
            var world = _session.World;
            _pageSkyNext = NextPlanetSector(world, _pageSkyNext);
            if (_pageSkyNext is { } id && world.Clusters.TryGetValue(id, out var cluster)) next = cluster;
        }
        if (next is { } ahead) PreparePageSky(ahead);
    }

    /// <summary>True when it has begun one of this sector's pictures.</summary>
    private bool PreparePageSky(DataClusterIGC sector)
    {
        foreach (var (stem, cache) in _nativeSky.PicturesOf(sector))
        {
            if (cache.ContainsKey(stem) || !ContentFiles.ArtworkHere(stem)) continue;
            if (SlicedSkyTexture.Open(GraphicsDevice, _assets, stem) is not { } picture) continue;
            (_pageSky, _pageSkyFor) = (picture, (stem, cache));
            return true;
        }
        return false;
    }

    /// <summary>Asks for nothing: only the next sector's pictures are fetched ahead, not those behind every aleph.</summary>
    private bool GlimpseSkyHere(DataClusterIGC sector) => ProceduralSkyOn || !_newSkyComing && _nativeSky is not null
        && _nativeSky.PicturesOf(sector).All(picture => picture.Item2.ContainsKey(picture.Item1) || !_assets.Exists(picture.Item1 + ".mdl"))
        && (string.IsNullOrEmpty(sector.PosterName) || ContentFiles.ArtworkHere(sector.PosterName));

    /// <summary>The sector as far as it can be shown now. Elsewhere always the whole.</summary>
    private DataClusterIGC SkyToShow(DataClusterIGC sector, out bool whole)
    {
        whole = true;
        if (!ContentFiles.ComesInPacks) return sector;
        foreach (var (stem, cache) in _nativeSky.PicturesOf(sector))
            whole &= cache.ContainsKey(stem) || !_assets.Exists(stem + ".mdl");
        whole &= string.IsNullOrEmpty(sector.PosterName) || ContentFiles.ArtworkHere(sector.PosterName);   // the dome's shape
        return whole ? sector : sector with { PosterName = "", PlanetName = "" };
    }
}
