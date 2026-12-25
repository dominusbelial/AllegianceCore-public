using Allegiance.ClientCore.State;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Allegiance.Core;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using SimVec = Allegiance.Core.Collision.Vector3;
using NumericsVec2 = System.Numerics.Vector2;
namespace Allegiance.ClientCore.MonoGame;
public sealed partial class Game1
{
    /// <summary>
    /// HUD-8 — accepted/current order turn arrows (indicator.cpp:411-457): the
    /// normalized centre-relative screen offset toward each off-axis order target,
    /// gated on same cluster, non-self/source, and offset² &gt; 108². RD1 — also for a
    /// target outside the view or behind the camera. Current target
    /// is the native <c>c_cmdCurrent</c> TARGET COMMAND
    /// (<see cref="ClientWorld.MyCurrentCommand"/>, set by <c>SetTarget</c>),
    /// NOT the client-local autopilot target (<c>_autoTarget</c>); accepted is
    /// <see cref="ClientWorld.MyAcceptedCommand"/>.
    /// </summary>
    private HudOrderArrows? ComputeOrderArrows(Matrix view, Matrix proj, Vector3 cameraEye)
    {
        var world = _session.World;
        QueuedCommandState? currentCommand;
        QueuedCommandState? accepted;
        short mySector;
        short me;
        lock (_session.Gate)
        {
            if (world.MyShipId is not { } myShip) return null;
            me = myShip;
            if (!world.Ships.TryGetValue(me, out var own)) return null;
            // Native's pshipSource: a gunner sits in the carrier's sector, and the carrier is "me" (indicator.cpp:413-420).
            if (own.ParentId >= 0 && world.Ships.TryGetValue(own.ParentId, out var carrier)) { own = carrier; me = carrier.ShipId; }
            mySector = own.SectorId;
            currentCommand = world.MyCurrentCommand;
            accepted = world.MyAcceptedCommand;
        }

        HudPoint currentDirection = default;
        HudPoint? resolvedCurrentDirection = null;
        if (currentCommand is { } current
            && (current.TargetType != IgcObjectType.Ship || current.TargetId != me)
            && TryResolveCommandPosition(current, out var currentPosition, out var currentCluster)
            && currentCluster == mySector
            && TryProjectOrderOffset(currentPosition, view, proj, cameraEye, out currentDirection))
        {
            resolvedCurrentDirection = currentDirection;
        }

        HudPoint acceptedDirection = default;
        HudPoint? resolvedAcceptedDirection = null;
        if (accepted is { } acceptedOrder
            && (acceptedOrder.TargetType != IgcObjectType.Ship || acceptedOrder.TargetId != me)
            && TryResolveCommandPosition(acceptedOrder, out var acceptedPosition, out var acceptedCluster)
            && acceptedCluster == mySector
            && TryProjectOrderOffset(acceptedPosition, view, proj, cameraEye, out acceptedDirection))
        {
            resolvedAcceptedDirection = acceptedDirection;
        }

        HudPoint? currentDirectionResult = resolvedCurrentDirection;
        HudPoint? acceptedDirectionResult = resolvedAcceptedDirection;
        if (currentDirectionResult is null && acceptedDirectionResult is null) return null;
        bool sameTarget = currentCommand is { } ct && accepted is { } ac && SameCommandObject(ct, ac);
        return new HudOrderArrows(acceptedDirectionResult, currentDirectionResult, sameTarget);
    }

    private static bool SameCommandObject(QueuedCommandState current, QueuedCommandState accepted) =>
        current.TargetType == accepted.TargetType && current.TargetId == accepted.TargetId;

    private bool TryProjectOrderOffset(SimVec world, Matrix view, Matrix proj, Vector3 cameraEye, out HudPoint direction)
    {
        // RD1 — native reads the radar's own screen position (GetScreenPosition, indicator.cpp:422), and that one always
        // exists: outside the view and behind the camera it is the edge point in the target's eye-space direction
        // (WinTrek.cpp:7881-7946). Inside the view it lies on the same ray, so the arrow does not jump at the edge.
        direction = default;
        var vp = _targetHudViewport;
        var site = RadarProjection.Project(PoseConverter.ToXna(world), cameraEye, view, proj, vp.Width, vp.Height,
            RadarBracketLayout.NativeBorderSide, _hudSettings.RoundRadar);
        float dx = site.Point.X - vp.Width / 2f;
        float dy = site.Point.Y - vp.Height / 2f;
        float lengthSquared = dx * dx + dy * dy;
        if (lengthSquared <= 108f * 108f) return false;   // native radiusRing gate, indicator.cpp:425
        float inv = 1f / MathF.Sqrt(lengthSquared);
        direction = new HudPoint(dx * inv, dy * inv);
        return true;
    }

    private bool TryResolveCommandPosition(QueuedCommandState command, out SimVec position, out short clusterId)
    {
        position = default;
        clusterId = -1;
        var world = _session.World;
        lock (_session.Gate)
        {
            switch (command.TargetType)
            {
                case IgcObjectType.Ship when world.Ships.TryGetValue(command.TargetId, out var ship) && !ship.IsDead:
                    // P786 — native gates the turn arrows on
                    // pshipSource->CanSee(pmodelTarget) (indicator.cpp:417-419);
                    // for a ship target that is now the real client-side scanner
                    // answer (ShipEntity.Seen), not mere object presence.
                    if (!CanSeeOrderTarget(world, ship)) return false;
                    if (!ResolveShipAnchor(_poses, world.Ships, command.TargetId, out position)) return false;
                    clusterId = ship.SectorId;
                    return clusterId >= 0;
                case IgcObjectType.Station when world.Stations.TryGetValue(command.TargetId, out var station):
                    position = Vec(station.Position); clusterId = station.ClusterId; return true;
                case IgcObjectType.Asteroid when world.Asteroids.TryGetValue(command.TargetId, out var asteroid):
                    position = Vec(asteroid.Position); clusterId = asteroid.ClusterId; return true;
                case IgcObjectType.Warp when world.Warps.TryGetValue(command.TargetId, out var warp):
                    position = Vec(warp.Position); clusterId = warp.ClusterId; return true;
                case IgcObjectType.Probe when world.Probes.TryGetValue(command.TargetId, out var probe):
                    position = probe.Position; clusterId = probe.ClusterId; return true;
                case IgcObjectType.Treasure when world.Treasures.TryGetValue(command.TargetId, out var treasure):
                    position = treasure.Position; clusterId = treasure.ClusterId; return true;
                case IgcObjectType.Mine when world.Mines.TryGetValue(command.TargetId, out var mine):
                    position = mine.Position; clusterId = mine.ClusterId; return true;
                // RD1 — a waypoint. A buoy has no side sight, so whoever knows it sees it (Igc/buoyigc.cpp:38-42).
                case IgcObjectType.Buoy when world.TryCommandBuoy(command, out var buoy):
                    position = Vec(buoy.Position); clusterId = buoy.ClusterId; return true;
                default: return false;
            }
        }
    }


}
