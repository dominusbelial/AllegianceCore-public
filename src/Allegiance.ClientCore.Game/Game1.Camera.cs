using System.Net.Http;
using System.Net.Http.Json;
using System.Linq;
using System.Text;
using System.Text.Json;
using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.ClientCore.Session;
using Allegiance.ClientCore.State;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.QuickChat;
using Allegiance.ClientCore.MonoGame.Capture;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using XnaKeys = Microsoft.Xna.Framework.Input.Keys;
using XnaModel = Microsoft.Xna.Framework.Graphics.Model;
using NumericsVec2 = System.Numerics.Vector2;
using SimVec = Allegiance.Core.Collision.Vector3;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>
/// The camera slice of <see cref="Game1"/> (P384 stage-2 split from <c>Game1.cs</c>).
/// Partial class — shares the <c>Game1</c> type, so private field/method access
/// across the split files is unaffected.
/// </summary>
public sealed partial class Game1
{

    /// <summary>
    /// HUD-8 — accepted/current order turn arrows (indicator.cpp:411-457): the
    /// normalized centre-relative screen offset toward each off-axis order target,
    /// gated on same cluster, non-self/source, and offset² &gt; 108². Current target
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
        direction = default;
        if (!ProjectToScreen(PoseConverter.ToXna(world), view, proj, cameraEye, out Vector2 screen)) return false;
        var vp = GraphicsDevice.Viewport;
        float dx = screen.X - vp.Width / 2f;
        float dy = screen.Y - vp.Height / 2f;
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
                    // gate (TargetVisibility.CanSeeShip), not mere object presence.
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
                default: return false;
            }
        }
    }

    /// <summary>
    /// P295 — the carrier's render pose for the external-turret camera: the
    /// position/rotation of the ship the local pilot is gunning on (its
    /// <see cref="Allegiance.ClientCore.State.ShipEntity.ParentId"/>). Returns
    /// false when not gunning, or when the carrier's pose is not currently
    /// known to the renderer (caller falls back to a normal chase view).
    /// </summary>
    private bool TryGetGunnerCarrierPose(out Vector3 carrierPos, out Matrix carrierRot, out float carrierRadius)
    {
        carrierPos = default;
        carrierRot = Matrix.Identity;
        carrierRadius = 0f;
        short parent;
        var world = _session.World;
        lock (_session.Gate)
        {
            if (world.MyShipId is not { } me) return false;
            if (!world.Ships.TryGetValue(me, out var own)) return false;
            parent = own.ParentId;
            if (parent == -1) return false;   // NA — not docked/turreted
            // P338 — the carrier's real rendered radius (0.5 × its HullType.Length)
            // so the external-turret chase framing matches its class, not ours.
            if (world.Ships.TryGetValue(parent, out var car))
            {
                float len = HullLength(car.HullId);
                carrierRadius = len > 0f ? 0.5f * len : 0f;
            }
        }
        if (!_poses.TryGetValue(parent, out var cp)) return false;
        carrierPos = PoseConverter.ToXna(cp.Position);
        carrierRot = PoseConverter.ToXnaRotation(cp.Orientation);
        return true;
    }

    /// <summary>
    /// P675 — resolve native's source ship last-fired missile and its current
    /// target (or launcher fallback). WinTrek.cpp:7237-7268. The creation wire
    /// already carries launcher/target ids; retain them through motion updates.
    /// </summary>
    private bool TryGetMissileCameraFrame(out Vector3 missileXna, out Vector3 focusXna)
    {
        lock (_session.Gate)
        {
            if (_session.World.MyShipId is { } me && MissileCameraFrame(_session.World, me, out var missile, out var focus))
            {
                missileXna = PoseConverter.ToXna(missile); focusXna = PoseConverter.ToXna(focus); return true;
            }
        }
        missileXna = focusXna = default; return false;
    }

    // WinTrek.cpp:7237-7268: source ship's LAST missile; track its live target,
    // otherwise its launcher. A gunner uses the parent carrier as source.
    internal static bool MissileCameraFrame(ClientWorld world, short me, out SimVec missilePosition, out SimVec focus)
    {
        missilePosition = focus = default;
        if (!world.Ships.TryGetValue(me, out var own)) return false;
        short sourceId = own.ParentId >= 0 ? own.ParentId : me;
        if (!world.Ships.TryGetValue(sourceId, out var source) || source.Latest is not { } pose
            || world.LastMissileFiredBy(sourceId) is not { } missile || missile.ClusterId != source.SectorId) return false;
        missilePosition = missile.Position; focus = pose.Position;
        if (missile.SpoofTargetPosition is { } spoof) { focus = spoof; return true; }
        switch (missile.TargetType)
        {
            case IgcObjectType.Ship when world.Ships.TryGetValue(missile.TargetId, out var ship)
                && !ship.IsNotVisible && ship.SectorId == missile.ClusterId && ship.Latest is { } target:
                focus = target.Position; break;
            case IgcObjectType.Station when world.Stations.TryGetValue(missile.TargetId, out var station) && station.ClusterId == missile.ClusterId:
                focus = Vec(station.Position); break;
            case IgcObjectType.Asteroid when world.Asteroids.TryGetValue(missile.TargetId, out var asteroid) && asteroid.ClusterId == missile.ClusterId:
                focus = Vec(asteroid.Position); break;
            case IgcObjectType.Probe when world.Probes.TryGetValue(missile.TargetId, out var probe) && probe.ClusterId == missile.ClusterId:
                focus = probe.Position; break;
        }
        return true;
    }
}
