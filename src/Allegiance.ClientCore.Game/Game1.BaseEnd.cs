using System;
using System.Collections.Generic;
using Allegiance.ClientCore.MonoGame.Audio;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>UL2 — the desktop side of <c>visuals.explosions.base</c>.</summary>
public sealed partial class Game1
{
    private BaseEndBlasts? _baseEnd;
    private (ClientWorld? World, long Mission, long View, short Sector) _baseEndScene;

    /// <summary>Call after the frame's real blasts are known. The bases are those the last frame drew, so one that just fell is still among them.</summary>
    private void PrepareBaseEnd(ClientWorld world, short sector, long now)
    {
        if (_visuals.Choice(VisualFlags.ExplosionBaseKey) != 1 || !VisualFlags.ExplosionFireActive(_visuals, ShownEffects)) { _baseEnd?.Reset(); return; }
        _baseEnd ??= new();
        var scene = (world, world.MissionGeneration, world.SectorGeneration, sector);
        if (_baseEndScene != scene) { _baseEnd.Reset(); _baseEndScene = scene; }
        else
            foreach (var station in _drawStations)
            {
                short id = station.StationId;
                if (!world.Stations.ContainsKey(id)) continue;
                float hull = world.StationLive.TryGetValue(id, out var live) ? live.HullFraction : 1f;
                var (at, radius, turn) = (PoseConverter.ToXna(station.Pos), station.Radius, NativeStationResolver.NoseFlip * PoseConverter.ToXnaRotation(station.Ori));
                // Sorts the model at the first damage, on another thread, so that it is ready at the end.
                var (surface, scale) = hull < 0.95f ? SurfaceOf(HullKind.Station, id) : (null, 1f);
                _baseEnd.Observe(new(id, station.Pos, radius, hull, surface is not null, pick => BaseEndBlasts.SpotOn(surface, turn, scale, at, radius, pick)), sector, now);
            }
        _baseEnd.Follow(_sceneExplosions, now);
    }

    private void AddBaseEnd(List<ExplosionEntity> draw, long now, Vector3 eye)
    {
        if (_baseEnd is not { Blasts.Count: > 0 } end) return;
        if (_sound is { BlastCharacter: > 0 } sound)
            foreach (var blast in end.Begun(now))
                sound.PlayBaseStage(BlastSounds.Of(blast.Type), ExplosionSoundCurve.Volume((PoseConverter.ToXna(blast.Position) - eye).Length()), blast.Position);
        foreach (var blast in end.Blasts)
            if (blast.ReceivedLocalMs <= now && !OutsideRadialView(PoseConverter.ToXna(blast.Position), eye)) draw.Add(blast);
    }
}
