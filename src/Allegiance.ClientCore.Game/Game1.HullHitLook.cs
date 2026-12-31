using System;
using System.Collections.Generic;
using Allegiance.ClientCore.State;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>HH1 — the desktop side of <c>visuals.hullHits.look</c>: which drawn hull a hit belongs to, how strong its round was, and the pass
/// that draws <see cref="HullHitBursts"/>. Which hits there are is decided before, and is the same for every look.</summary>
public sealed partial class Game1
{
    private readonly HullSurfaces _hullSurfaces = new();
    private readonly List<CollisionEntity> _pendingScrapes = [];
    private HullHitLookRenderer? _hullHitLookRenderer;
    private HullHitQuads.Frames? _hullFrames;
    private Func<HullKind, short, bool>? _keepHullSpot;
    private short _hullHitMe;

    /// <summary>Android stays classic: nobody has measured it there.</summary>
    private bool HullHitLookOn => HullHitShape.Of(_visuals) != HullHitLook.Classic && !OperatingSystem.IsAndroid();

    /// <summary>Takes one hit that reached the hull. False: draw it the classic way. A rock has no plating to throw sparks and no current to
    /// run over it: <see cref="AddRockHit"/> takes those.</summary>
    private bool AddHullHitLook(HullHitEntity hit, short me, Vector3 cameraEye, in Matrix view, in Matrix projection)
    {
        if (!HullHitLookOn && !RockHitsOn) return false;
        var kind = HullOf(hit);
        if (kind is null) return AddRockHit(hit);   // IB1
        if (!HullHitLookOn) return false;
        if (VrRepeatPass) return true;
        BurstAt(kind.Value, hit.TargetId, PoseConverter.ToXna(hit.Position), PoseConverter.ToXna(hit.Normal),
            hit.Radius > 0f ? hit.Radius : HullHitSparkParticles.ShipRadiusDefault, HitStrength(hit), me, cameraEye, view, projection);
        return true;
    }

    /// <summary>A shield took this hit: nothing shows, but the hull behind it will be next, so its model is sorted now.</summary>
    private void ReadyHullHitLook(HullHitEntity hit)
    {
        if (HullHitLookOn && HullOf(hit) is { } kind and not HullKind.None) SurfaceOf(kind, hit.TargetId);
    }

    private void BurstAt(HullKind kind, short id, Vector3 at, Vector3 normal, float radius, float strength, short me, Vector3 cameraEye, in Matrix view, in Matrix projection)
    {
        _hullHitMe = me;
        var bursts = _flightEffects.HullBursts;
        var lens = BeamView.From(view, projection, GraphicsDevice.Viewport.Height);
        bool own = kind == HullKind.Ship && id == me;
        var impact = new HullImpact(kind, id, at, normal, radius, strength, lens.Depth(at - cameraEye) > -radius ? lens.Pixels(at - cameraEye) : 0f,
            own, kind is HullKind.Station or HullKind.Probe);
        if (kind == HullKind.Ship && InsideHull(id, me))
        {
            bursts.AddInside(impact, cameraEye, -lens.Backward, _frame.Ships.TryGetValue(id, out var ridden) ? PoseConverter.ToXna(ridden.Latest.Velocity) : Vector3.Zero);
            return;
        }
        if (kind == HullKind.None || !HullFrameOf(kind, id, out var frame)) { bursts.AddLoose(impact); return; }
        var (surface, scale) = SurfaceOf(kind, id);
        bursts.Add(impact, frame, surface, NativeStationResolver.NoseFlip, scale);
    }

    /// <summary>What was hit. The message carries an id, but ships, bases, probes and rocks count their ids separately, so place and radius
    /// decide. Null: a rock.</summary>
    private HullKind? HullOf(HullHitEntity hit)
    {
        // Things that stand still are exactly where the server has them.
        bool Fits(in Allegiance.Core.Collision.Vector3 at, float radius) => MathF.Abs(radius - hit.Radius) <= 1f + 0.05f * radius
            && (at - hit.Position).LengthSquared() <= (radius * 1.15f + 3f) * (radius * 1.15f + 3f);
        foreach (var station in _drawStations)
            if (station.StationId == hit.TargetId && Fits(station.Pos, station.Radius)) return HullKind.Station;
        foreach (var (id, probe) in _frame.Probes)
            if (id == hit.TargetId && _shopCatalog?.ProbeTypes?.TryGetValue(probe.ProbetypeId, out var type) == true && Fits(probe.Position, type.Radius))
                return HullKind.Probe;
        foreach (var rock in _drawRooks)
            if (Fits(rock.Pos, rock.Radius)) return null;
        if (_poses.TryGetValue(hit.TargetId, out var pose) && _frame.Ships.TryGetValue(hit.TargetId, out var ship))
        {
            // The drawn ship is up to half a second of flight away from the server's.
            float reach = 40f + 1.5f * hit.Radius + 0.5f * ship.Latest.Velocity.Length();
            if ((pose.Position - hit.Position).LengthSquared() <= reach * reach) return HullKind.Ship;
        }
        return HullKind.None;
    }

    private bool HullFrameOf(HullKind kind, short id, out HullFrame frame)
    {
        frame = default;
        switch (kind)
        {
            case HullKind.Ship:
                if (DrawnHull(id, _hullHitMe) is not { } hull || !_frame.Ships.TryGetValue(id, out var ship)) return false;
                frame = new(PoseConverter.ToXna(hull.Center), PoseConverter.ToXnaRotation(hull.Orientation), PoseConverter.ToXna(ship.Latest.Velocity),
                    _cloakedShips.Contains(id));
                return true;
            case HullKind.Station:
                foreach (var station in _drawStations)
                    if (station.StationId == id) { frame = new(PoseConverter.ToXna(station.Pos), PoseConverter.ToXnaRotation(station.Ori), Vector3.Zero); return true; }
                return false;
            case HullKind.Probe:
                foreach (var (key, probe) in _frame.Probes)
                    if (key == id) { frame = new(PoseConverter.ToXna(probe.Position), NativeScene.ProbeRotation, Vector3.Zero); return true; }
                return false;
            default: return false;
        }
    }

    /// <summary>The model a hull is drawn with, classic or remodelled, and its scale. Null for one without an original model, and for the moment
    /// a large model takes to be sorted: then there are sparks alone.</summary>
    private (RayMesh? Surface, float Scale) SurfaceOf(HullKind kind, short id)
    {
        if (kind == HullKind.Ship)
            return ShipsNativeFor(id) && _nativeShipRefById.TryGetValue(id, out var art) && art?.ModelStem is { } stem
                ? (SurfaceIn(stem, art.Look), art.NativeScale) : (null, 1f);
        if (kind == HullKind.Station)
        {
            foreach (var station in _drawStations)
                if (station.StationId == id && station.ModelStem is { Length: > 0 } model && _nativeStationRenderer.MeshesOf(model) is { } hull)
                    return (Remodelled(model) ? SurfaceIn(model, Assets.ShipLook.Remodelled) : _hullSurfaces.Of(hull), NativeStationResolver.ScaleForRadius(station.Radius, _nativeStationRenderer.MeshRadius(model)));
            return (null, 1f);
        }
        foreach (var (key, probe) in _frame.Probes)
            if (key == id)
            {
                var renderer = ProbeRendererFor(probe.ProbetypeId) ?? _probeRenderer;
                return (Remodelled(renderer.ModelStem) ? SurfaceIn(renderer.ModelStem, Assets.ShipLook.Remodelled) : _hullSurfaces.Of(renderer.Meshes),
                    ProbeScale(probe.ProbetypeId, renderer));
            }
        return (null, 1f);

        bool Remodelled(string model) => _nativeShipRenderer.ShownLook(model) == Assets.ShipLook.Remodelled;
        RayMesh? SurfaceIn(string model, Assets.ShipLook look) => ContentFiles.ComesInPacks && look == Assets.ShipLook.Remodelled ? _hullSurfaces.OfReady(model)
            : _nativeShipRenderer.MeshesOf(model, look) is { } parts
            ? _hullSurfaces.Of(parts, _nativeShipRenderer.MeshReader(model, look)) : null;
    }

    /// <summary>How strong the round was. The message does not say, so it is the shooter's round that is nearest to the hit.</summary>
    private float HitStrength(HullHitEntity hit)
    {
        float nearest = 400f * 400f;
        short type = -1;
        for (int i = 0; i < _drawShotMoments.Count; i++)
        {
            if (_drawShotMoments[i].Launcher != hit.SourceId) continue;
            float d = (_drawBolts[i].Pos - hit.Position).LengthSquared();
            if (d < nearest) (nearest, type) = (d, _drawShotMoments[i].Type);
        }
        return type >= 0 && _projectileTypes is { } types && types.TryGetValue(type, out var round) ? HullHitShape.Strength(round.Power) : HullHitShape.UnknownStrength;
    }

    /// <summary>Keeps this frame's collisions for <see cref="DrawHullHitLook"/>. The sound pass owns that queue.</summary>
    private void NoteScrapes(List<CollisionEntity> collisions)
    {
        if (!HullHitLookOn) return;
        foreach (var c in collisions) if (_pendingScrapes.Count < 16) _pendingScrapes.Add(c);
    }

    /// <summary>A ship without any shield left that hits something scrapes metal on metal. With a shield nothing shows: the message does not say
    /// who took the damage.</summary>
    private void AddScrapes(short me, Vector3 cameraEye, in Matrix view, in Matrix projection)
    {
        foreach (var c in _pendingScrapes)
        {
            if (c.ClusterId != _frame.Identity.Sector) continue;
            Scrape(c, c.Party1Id, c.Jiggle1, me, cameraEye, view, projection);
            if (c.Party2Id >= 0) Scrape(c, c.Party2Id, c.Jiggle2, me, cameraEye, view, projection);
        }
        _pendingScrapes.Clear();
    }

    private void Scrape(in CollisionEntity c, short id, float jiggle, short me, Vector3 cameraEye, in Matrix view, in Matrix projection)
    {
        if (!(jiggle > 0f) || !_frame.Ships.TryGetValue(id, out var ship) || ship.Latest.ShieldFraction > 0f || !_poses.TryGetValue(id, out var pose)) return;
        var way = PoseConverter.ToXna(c.Position) - PoseConverter.ToXna(pose.Position);
        if (way.LengthSquared() < 1e-4f) return;
        float radius = _shipRadiusById.TryGetValue(id, out float known) && known > 0f ? known : HullHitSparkParticles.ShipRadiusDefault;
        BurstAt(HullKind.Ship, id, PoseConverter.ToXna(c.Position), Vector3.Normalize(way), radius, Math.Clamp(jiggle, 0.1f, 0.6f), me, cameraEye, view, projection);
    }

    private void DrawHullHitLook(short me, Vector3 cameraEye, in Matrix view, in Matrix projection)
    {
        var bursts = _flightEffects.HullBursts;
        if (!HullHitLookOn)
        {
            _pendingScrapes.Clear();
            if (!bursts.Empty) bursts.Reset();
            return;
        }
        _hullHitMe = me;
        if (!VrRepeatPass) AddScrapes(me, cameraEye, view, projection);
        if (bursts.Empty) return;
        bursts.Keep(_keepHullSpot ??= (kind, id) => HullFrameOf(kind, id, out var hull) && !hull.Bare);
        _hullHitLookRenderer ??= new HullHitLookRenderer(GraphicsDevice);
        _hullHitLookRenderer.Draw(bursts, _hullFrames ??= HullFrameOf, cameraEye, view, projection, _upscaling.Effects == EffectsDetail.Low, EyeInOwnShip);
    }

    /// <summary>The cockpit's cabin gives way to the spots, as it does to the classic flash.</summary>
    private void ProtectHullHits(CockpitFootprints into, Vector3 eye)
    {
        var bursts = _flightEffects.HullBursts;
        for (int i = 0; i < bursts.SpotCount; i++)
        {
            ref readonly var spot = ref bursts.SpotAt(i);
            if (HullFrameOf(spot.Kind, spot.Id, out var hull))
                into.AddSphere(hull.Centre + Vector3.TransformNormal(spot.Patch.At, hull.Turn) - eye, spot.Patch.Reach + spot.Unit);
        }
    }
}
