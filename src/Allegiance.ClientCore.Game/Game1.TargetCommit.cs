using Allegiance.Core;
using Allegiance.Core.Model;
using Allegiance.Core.Sim;
using Allegiance.Core.Wire;
using Allegiance.ClientCore.State;
using Allegiance.ClientCore.Flight;
using Allegiance.ClientCore.MonoGame.Flight;
using Allegiance.ClientCore.MonoGame.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using SimVec = Allegiance.Core.Collision.Vector3;
namespace Allegiance.ClientCore.MonoGame;
public sealed partial class Game1
{
    // HUD-8b — the reverse mapping for the native c_cmdCurrent slot: a selected
    // AutopilotTarget becomes a QueuedCommandState so ComputeOrderArrows can reuse
    // the same command-position resolution as the accepted arrow. A plain
    // T-selection carries CommandId=c_cidNone (native SetTarget's
    // `cid == c_cidDefault → GetDefaultOrder` fallback, WinTrek.cpp:8827-8833);
    // the concrete action id is preserved when the selection came from a command
    // (CommandSelection).
    internal static QueuedCommandState? CurrentCommandState(AutopilotTarget? target)
    {
        if (target is not { } t) return null;
        var type = ObjectTypeFor(t.Kind);
        // P1137 — a received order's waypoint buoy is only identified by its
        // sender plus id, so the target's provenance rides into the slot.
        return type is { } ot ? new QueuedCommandState(t.CommandId, ot, t.Id, t.Sender) : null;
    }

    /// <summary>The orderable target kinds → native <c>ObjectType</c>; null for a
    /// cluster rectangle, which is not a model target (WinTrek.cpp:8845-8854).</summary>
    internal static IgcObjectType? ObjectTypeFor(TargetKind kind) => kind switch
    {
        TargetKind.Ship => IgcObjectType.Ship, TargetKind.Station => IgcObjectType.Station,
        TargetKind.Asteroid => IgcObjectType.Asteroid, TargetKind.Warp => IgcObjectType.Warp,
        TargetKind.Buoy => IgcObjectType.Buoy,
        TargetKind.Probe => IgcObjectType.Probe, TargetKind.Treasure => IgcObjectType.Treasure,
        _ => null,
    };

    /// <summary>HUD-11 — the exact <c>c_cmdCurrent</c> payload native
    /// <c>SetTarget</c> sends (WinTrek.cpp:8827-8854). A plain target pick carries
    /// <c>c_cidNone</c> in the <see cref="AutopilotTarget"/>; native treats
    /// <c>c_cidDefault</c> as "resolve GetDefaultOrder(pmodel)" and sends that
    /// concrete id. A target selected from a command keeps its explicit id.</summary>
    internal readonly record struct CurrentCommandSet(short CommandId, IgcObjectType ObjectType, short ObjectId);

    /// <summary>Native <c>GetDefaultOrder</c> switches on <c>m_pilotType</c>
    /// (<c>shipIGC.h:2078-2100</c>); a human is <c>c_ptPlayer</c>, so the
    /// Miner/Builder/Layer branches never apply to the own ship even when its
    /// hull carries those capability bits. The remaining hull bits still feed
    /// the player branch (rescue, lifepod, carrier landing, fighter).</summary>
    internal static short PlayerPilotRoles(short hullRoles) =>
        (short)(hullRoles & ~(DataHullTypeIGC.HabmMiner | DataHullTypeIGC.HabmBuilder));

    internal static CurrentCommandSet? CurrentCommandSetFor(
        AutopilotTarget? target, short ownRoleBits, bool ownIsLayer, bool ownHasParent,
        in CommandTargetProfile profile)
    {
        if (target is not { } t) return null;
        var type = ObjectTypeFor(t.Kind);
        if (type is null) return null;
        // HUD-12b — only a real c_cidDefault resolves; plain picks carry
        // c_cidNone + UseDefault as the port's c_cidDefault marker, while
        // TK_TargetSelf / TK_TargetCommand carry c_cidNone + UseDefault false and
        // are sent with the model and the no-command id, exactly native SetTarget
        // (WinTrek.cpp:8827-8854).
        bool resolveDefault = t.CommandId == OrderChange.CidDefault
            || (t.CommandId == OrderChange.CidNone && t.UseDefault);
        if (!resolveDefault) return new(t.CommandId, type.Value, t.Id);
        var order = CommandOrderResolver.ResolveDefaultOrder(ownRoleBits, ownIsLayer, ownHasParent, profile);
        return order is { } o
            ? new(o.CommandId, o.ObjectType, o.ObjectId)
            : new(OrderChange.CidNone, type.Value, t.Id);
    }

    // HUD-8b — native SetTarget sends ORDER_CHANGE command=c_cmdCurrent
    // (WinTrek.cpp:8838-8844); the server writes Ship.CommandTarget, which drives
    // the lead predictor (indicator.cpp:199-360). The local Apply installs the
    // client-side MyCurrentCommand slot the red order arrow reads.
    private void SendCurrentCommandToServer(AutopilotTarget? target)
    {
        short? me;
        short ownRoles = 0;
        bool ownIsLayer = false, ownHasParent = false;
        CommandTargetProfile profile = default;
        lock (_session.Gate)
        {
            var world = _session.World;
            me = world.MyShipId;
            if (me is { } shipId)
            {
                if (world.Ships.TryGetValue(shipId, out var own))
                {
                    // Native GetDefaultOrder is evaluated on the SHIP (SetTarget,
                    // WinTrek.cpp:8830-8831): the own hull's role decides the
                    // default command, not the commandee's.
                    ownRoles = PlayerPilotRoles(ShipRoleBits(own.HullId));
                    ownIsLayer = false;   // a human is c_ptPlayer, never c_ptLayer
                    ownHasParent = own.ParentId != -1;
                }
                if (target is { } t) profile = BuildTargetProfile(world, t);
            }
        }
        if (me is not { } myId) return;
        // HUD-11 — native SetTarget resolves c_cidDefault through
        // GetDefaultOrder(pmodel); HUD-12b keeps the concrete id for default
        // picks and sends c_cidNone WITH the model for TK_TargetSelf /
        // TK_TargetCommand (WinTrek.cpp:8827-8854,10410,10442).
        SendCurrentCommand(myId, target, ownRoles, ownIsLayer, ownHasParent, profile,
            (shipId, commandId, command, objectType, objectId) =>
                _session.SendOrderChange(shipId, commandId, command, objectType, objectId));
    }

    /// <summary>HUD-12b — the send half of <c>SetTarget</c>, split out so a test
    /// can drive the exact payload through a recording sink. Native sends the
    /// model whenever one is selected, even with <c>c_cidNone</c>; only a null
    /// (or non-model cluster) target becomes <c>OT_invalid/NA</c>
    /// (<c>WinTrek.cpp:8846-8854</c>).</summary>
    internal static void SendCurrentCommand(
        short myId, AutopilotTarget? target, short ownRoles, bool ownIsLayer, bool ownHasParent,
        in CommandTargetProfile profile,
        Action<short, short, short, IgcObjectType, short> send)
    {
        if (CurrentCommandSetFor(target, ownRoles, ownIsLayer, ownHasParent, profile) is { } cmd)
            send(myId, cmd.CommandId, OrderChange.CmdCurrent, cmd.ObjectType, cmd.ObjectId);
        else
            send(myId, OrderChange.CidNone, OrderChange.CmdCurrent, (IgcObjectType)(-1), -1);
    }
    private void AnchorCommandCandidates(List<CandidateObject> candidates)
    {
        lock (_session.Gate)
        {
            for (int i = candidates.Count - 1; i >= 0; i--)
                if (candidates[i].Kind == TargetKind.Ship)
                {
                    if (_session.World.Ships.TryGetValue(candidates[i].Id, out var ship) && (ship.Unknown || ship.ParentId >= 0))
                        candidates.RemoveAt(i);
                    else if (_poses.TryGetValue(candidates[i].Id, out var pose))
                        candidates[i] = candidates[i] with { Position = pose.Position };
                }
        }
    }

    private Allegiance.Core.Collision.Vector3[] MuzzleOffsetsFor(DataHullTypeIGC hull)
    {
        if (_muzzleOffsetsById.TryGetValue(hull.HullId, out var cached)) return cached;

        Allegiance.Core.Collision.Vector3[] offsets;
        try
        {
            var rel = hull.ModelName + ".cvh";
            var model = _assets.Exists(rel)
                ? Allegiance.Core.Collision.CvhReader.Parse(Assets.AssetSources.ReadAllText(_assets, rel))
                : null;
            offsets = Allegiance.Core.Collision.HullWeaponPositions.Compute(hull, model);
        }
        catch
        {
            offsets = new Allegiance.Core.Collision.Vector3[hull.Hardpoints.Length];
        }
        _muzzleOffsetsById[hull.HullId] = offsets;
        return offsets;
    }
    /// <summary>Re-resolve a stored target's live world position. False when the
    /// object is gone, or the ship has died (you cannot steer at a corpse).</summary>
    private bool ResolveTargetPosition(AutopilotTarget tgt, out SimVec pos)
    {
        var world = _session.World;
        lock (_session.Gate)
        {
            switch (tgt.Kind)
            {
                case TargetKind.Buoy:
                    if (world.TryCommandBuoy(tgt.Sender, tgt.Id, out var buoy))
                    { pos = Vec(buoy.Position); return true; }
                    break;
                case TargetKind.Ship:
                    // P523 — anchor to the pose the renderer drew THIS frame
                    // (_poses: own local sim for self, P448b dead-reckoned for
                    // remotes), not the raw 20 Hz ServerShipUpdate pose — else
                    // the bracket/label/bearing jitter around the smooth hull.
                    if (ResolveShipAnchor(_poses, world.Ships, tgt.Id, out pos))
                        return true;
                    break;
                case TargetKind.Station:
                    if (world.Stations.TryGetValue(tgt.Id, out var st))
                    {
                        pos = Vec(st.Position);
                        return true;
                    }
                    break;
                case TargetKind.Asteroid:
                    if (world.Asteroids.TryGetValue(tgt.Id, out var ast))
                    {
                        pos = Vec(ast.Position);
                        return true;
                    }
                    break;
                case TargetKind.Treasure:
                    if (world.Treasures.TryGetValue(tgt.Id, out var treasure))
                    {
                        pos = treasure.Position;
                        return true;
                    }
                    break;
                case TargetKind.Warp:
                    if (world.Warps.TryGetValue(tgt.Id, out var wp))
                    {
                        pos = Vec(wp.Position);
                        return true;
                    }
                    break;
                case TargetKind.Probe:
                    // P540 — a rescue probe can be the eject autopilot's target
                    // (native's c_ttProbe in the eject FindTarget); probes never
                    // move, so the live world position is the single stored one.
                    if (world.Probes.TryGetValue(tgt.Id, out var pb))
                    {
                        pos = pb.Position;
                        return true;
                    }
                    break;
                case TargetKind.Cluster:
                    // P541 — a cluster "goto" target resolves to the live
                    // waypoint the client autopilot must steer toward right now:
                    // the connecting warp's mouth toward the next route hop (or
                    // arrival, handled by the caller before this is reached).
                    if (TryResolveClusterWaypoint(world, tgt.Id, out pos))
                        return true;
                    break;
            }
        }
        pos = default;
        return false;
    }
    /// <summary>
    /// P541 — resolve the client autopilot's current steering waypoint for a
    /// cross-cluster "goto" to <paramref name="targetCluster"/>: the position of
    /// the warp in the ship's CURRENT sector that leads toward the target, found
    /// by routing over the REAL warp table (<c>world.Warps</c>) via the pure
    /// <see cref="Flight.StarmapGotoRouter"/> (BFS over actual warp connectivity —
    /// so the next hop always has a real warp). Returns false when already in the
    /// target sector (arrival — the caller disengages) or when unreachable.
    /// Re-resolved every frame so the waypoint advances as the ship transits.
    /// </summary>
    private bool TryResolveClusterWaypoint(ClientWorld world, short targetCluster, out SimVec pos)
        => TryResolveClusterWaypoint(world, targetCluster, out pos, null);

    private bool TryResolveClusterWaypoint(ClientWorld world, short targetCluster, out SimVec pos,
        PodReturnNavigation.Workspace? navigation)
    {
        pos = default;
        if (world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own)) return false;
        short cur = own.SectorId;
        if (cur == targetCluster) return false;              // arrived

        DataHullTypeIGC podHull = default;
        if (_shopCatalog is { } catalog)
            for (int i = 0; i < catalog.Hulls.Count; i++)
                if (catalog.Hulls[i].HullId == own.HullId) { podHull = catalog.Hulls[i]; break; }
        if (podHull.HasCapability(DataHullTypeIGC.HabmLifepod) && own.Latest is { } pose)
        {
            SimVec? destination = _autoTarget is { Kind: TargetKind.Station } target
                && world.Stations.TryGetValue(target.Id, out var station) ? Vec(station.Position) : null;
            var next = navigation is null
                ? PodReturnNavigation.NextWarp(world.Warps, cur, targetCluster, pose.Position, destination)
                : PodReturnNavigation.NextWarp(world.Warps, cur, targetCluster, pose.Position, destination, navigation);
            if (next is not { } mouth)
                return false;
            pos = Vec(mouth.Position);
            return true;
        }

        var warps = AllWarps(world);

        if (!Flight.StarmapGotoRouter.TryNextWaypointFromWarps(cur, targetCluster, warps, out var wp))
            return false;
        pos = new SimVec(wp.X, wp.Y, wp.Z);
        return true;
    }
    /// <summary>P540b — flatten the world's warp table into the router's
    /// ground-truth records (mouth position, source sector, DESTINATION SECTOR),
    /// resolving the destination from the warp's PARTNER. A warp's raw
    /// <c>DestinationId</c> is the id of its PARTNER warp (native
    /// <c>warpIGC.h:129-141</c>; <c>Mission.cs:519</c>), NOT the destination
    /// sector — routing by the raw id aimed at a phantom sector the server never
    /// transits to (the P540b oscillation). The partner warp's <c>ClusterId</c>
    /// is the destination sector, exactly the resolution the server's transit
    /// performs and the MCP bot's <c>TryBuildWarpDestMap</c> uses. The same shape
    /// P541's <see cref="TryResolveClusterWaypoint"/> used; shared so the cluster-
    /// goto and the cross-sector autopilot route over the SAME data.
    ///
    /// <para>P797/P859 — the input is the DISCOVERED aleph table, so this is the
    /// port's <c>pship-&gt;CanSee(pwarp)</c> filter: since native map discovery a
    /// side only receives the alephs it has seen (<c>fsmission.cpp:4175-4186</c>,
    /// <c>shipIGC.h:380-390</c>), and native <c>FindPath</c>
    /// (<c>Igc/common.cpp:894-1009</c>) only expands hops through warps the ship
    /// can see. An aleph whose partner record has not arrived is therefore an
    /// edge the route may not use. Internal so the fast tier can pin that rule
    /// (<c>P859RegressionProofTests</c>).</para></summary>
    internal static List<Flight.StarmapGotoRouter.AllWarp> AllWarps(ClientWorld world)
    {
        var warps = new List<Flight.StarmapGotoRouter.AllWarp>();
        foreach (var w in world.Warps.Values)
        {
            if (w.Position is not { Length: 3 }) continue;
            // P540c — destination sector from the PARTNER warp (never guess):
            // if the partner warp isn't known yet, skip this edge rather than
            // feed a warp id in as a sector id (which aimed at a phantom sector
            // the server never transits to). Native warpIGC.h:129-141.
            if (WarpDestinationResolver.DestinationSector(world.Warps, w.WarpId) is not { } destSector) continue;
            warps.Add(new Flight.StarmapGotoRouter.AllWarp(
                new System.Numerics.Vector3(w.Position[0], w.Position[1], w.Position[2]),
                w.ClusterId, destSector));
        }
        return warps;
    }
}
