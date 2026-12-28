using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.ClientCore.State;
using Allegiance.Core;
using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>PF1 — the pre-lock: the flower in a neutral colour while a missile would reach the target from beyond the lock range
/// (port addition, <c>visuals.hud.preLock</c>, off by default). Reads the world, sends nothing.</summary>
public sealed partial class Game1
{
    private MissilePreLock? _preLock;
    private Collider? _preLockBase;
    private (short Id, short Type, CvhFile? Shape, Vector3 At) _preLockBaseKey;

    /// <summary>The lock state to draw: the server's, or the pre-lock where the server has none. Under the gate, once a picture.</summary>
    private MissileLockFeedback.LockState ShownLockState(ClientWorld world, in MissileLockState lockState)
    {
        var state = MissileLockFeedback.Classify(lockState.LockFraction);
        if (!_visuals.IsOn(VisualFlags.PreLockKey)) { _preLock = null; return state; }
        _preLock ??= new();
        bool shown = _preLock.Update(_nowSeconds, PreLockSceneFor(world, lockState, state != MissileLockFeedback.LockState.None));
#if !SMALLGAME
        if (_preLock.TakeTone()) _sound?.PlayNonCriticalMessage();
#endif
        return shown ? MissileLockFeedback.LockState.PreLock : state;
    }

    /// <summary>What the server asks before it builds a lock (<c>Ship.UpdateMissileLock</c>, <c>Igc/magazineigc.cpp:127-143</c>), but
    /// for the range; null when one of it is missing.</summary>
    private PreLockScene? PreLockSceneFor(ClientWorld world, in MissileLockState lockState, bool locked)
    {
        if (!lockState.HasTarget || !lockState.IsReady || world.RipcordActive || LocalSpectating
            || lockState.TargetType is not (IgcObjectType.Ship or IgcObjectType.Station or IgcObjectType.Probe)
            || world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own) || own.StationId >= 0 || own.ParentId >= 0 || own.IsDead
            || MountedMissile(own) is not { } type || type.HasWarpBombCapability
            || !PreLockPose(out var position, out var nose, out var velocity)) return null;
        Vector3 at, moving = default;
        float radius;
        short ownSide = world.MySideId ?? own.SideId, side;
        Collider? hull = null;
        if (lockState.TargetType == IgcObjectType.Probe)
        {
            // A probe stands still. Its attitude is drawn by lot on the server, so its sphere is asked, a few metres at most from its shape.
            if (!world.Probes.TryGetValue(lockState.TargetId, out var probe) || probe.ClusterId != own.SectorId) return null;
            (side, at) = (probe.SideId, probe.Position);
            radius = _shopCatalog?.ProbeTypes is { } probes && probes.TryGetValue(probe.ProbetypeId, out var kind) ? kind.Radius : 0f;
        }
        else
        {
            if (!TargetPaneModel.SameCluster(world, lockState.TargetType, lockState.TargetId)
                || !TryDrawnTargetPose(world, lockState.TargetType, lockState.TargetId, out at, out moving)) return null;
            radius = TargetRadius(lockState.TargetType, lockState.TargetId);
            if (lockState.TargetType == IgcObjectType.Ship)
            {
                if (!world.Ships.TryGetValue(lockState.TargetId, out var ship) || ship.IsDead || ship.StationId >= 0 || !CanSeeOrderTarget(world, ship)) return null;
                side = ship.SideId;
            }
            else
            {
                if (!world.Stations.TryGetValue(lockState.TargetId, out var station)) return null;
                side = station.SideId;
                hull = PreLockBase(station);
            }
        }
        if (side == ownSide || world.AreAllied(side, ownSide)) return null;
        return new(new(type, world.GlobalAttributesFor(ownSide).Get(GlobalAttributeSet.TurnRateMissile), position, velocity, nose,
            at, moving, radius), lockState.TargetType, lockState.TargetId, locked, hull);
    }

    /// <summary>The pose of <see cref="TryOwnPose"/>, which makes a new orientation on every call; this is asked in every picture.</summary>
    private bool PreLockPose(out Vector3 position, out Vector3 nose, out Vector3 velocity)
    {
        if (_ownShipPrediction && _ownSim.HaveHull)
        {
            (position, nose, velocity) = (_ownSim.Position, _ownSim.Forward, _ownSim.Velocity);
            return true;
        }
        bool known = TryOwnPose(out position, out var orientation, out velocity);
        nose = orientation.GetForward();
        return known;
    }

    /// <summary>The missile in the ship's launcher: the magazine on mount 0, as the server looks for it.</summary>
    private DataMissileTypeIGC? MountedMissile(ShipEntity own)
    {
        if (own.Loadout is not { } parts || _shopCatalog?.MissileTypes is not { } missiles) return null;
        for (int i = 0; i < parts.Count; i++)
            if (parts[i].MountId == 0 && ResolveFlightPart(parts[i].PartId) is { Type: DataPartTypeIGC.MissileLauncher launcher })
                return missiles.TryGetValue(launcher.ExpendableTypeId, out var type) ? type : null;
        return null;
    }

    /// <summary>The base's collision shape where it stands: a missile hits the hull, which can lie far inside the bounding sphere. Null
    /// until the shape has been read, or when the artwork has none (then the simulation hits the sphere too).</summary>
    private Collider? PreLockBase(in DataStationIGC station)
    {
        if (station.Position is not { Length: 3 } p || _shopCatalog?.StationTypes is not { } types
            || !types.TryGetValue(station.StationTypeId, out var type)) return null;
        var shape = (_contactShapes ??= new(ReadCollisionShape)).Get(type.ModelName);
        var key = (station.StationId, station.StationTypeId, shape, new Vector3(p[0], p[1], p[2]));
        if (key == _preLockBaseKey) return _preLockBase;
        _preLockBaseKey = key;
        var facing = new Orientation();
        if (station.Forward is { Length: 3 } f && station.Up is { Length: 3 } u) facing.Set(new(f[0], f[1], f[2]), new(u[0], u[1], u[2]));
        return _preLockBase = shape is null ? null : new(null, key.Item4, Vector3.Zero, facing, shape, type.Radius, isStatic: true);
    }
}
