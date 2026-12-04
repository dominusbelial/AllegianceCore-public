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
/// Shared target HUD computations, captured against each head's rendered camera.
/// Selection, pane, lead and reference values are built by the same methods in both heads.
/// </summary>
public sealed partial class Game1
{
    // Captured by each head alongside the view, projection and eye; no graphics-device reads in the builders.
    private Viewport _targetHudViewport;
    private readonly Orientation _targetHudIdentity = new();

    /// <summary>True once the local ship has a usable real position/orientation
    /// (assigned a ship id AND received at least one update). P343 — also
    /// outputs the ship's real world <paramref name="velocity"/>
    /// (<see cref="ServerShipUpdate.Velocity"/>, already carried by the same
    /// update object) so the player autopilot can brake within stopping
    /// distance.</summary>
    private bool TryOwnPose(out SimVec position, out Orientation orientation, out SimVec velocity)
    {
        position = default;
        orientation = Orientation.Identity;
        velocity = default;
        lock (_session.Gate)
        {
            if (RenderShipId(_session.World) is not { } me) return false;
            if (!_session.World.Ships.TryGetValue(me, out var mine) || mine.Latest is not { } up) return false;
            // P508 — the cameras (chase/cockpit/external), targeting and autopilot all
            // read the own pose through this single seam: the local SIMULATION pose (the
            // client flies its own ship; a control change moves the camera on the same
            // frame, no round trip). Raw server pose otherwise (the --noPrediction debug
            // toggle, or no hull resolved yet).
            if (!LocalSpectating && _ownShipPrediction && _ownSim.HaveHull)
            {
                position = _ownSim.Position;
                orientation = _ownSim.Orientation;
                velocity = _ownSim.Velocity;
            }
            else
            {
                position = up.Position;
                orientation = up.Orientation;
                velocity = up.Velocity;
            }
            return true;
        }
    }

    /// <summary>
    /// P230 — project the server-authoritative lock target (from
    /// <see cref="ClientCore.State.ClientWorld.MissileLock"/>, the owner-only
    /// <c>MISSILE_LOCK_UPDATE(204)</c>) into screen space for the target-box overlay,
    /// or return null when there is no lock target or it lies outside the view
    /// frustum. Same camera-relative projection as <see cref="CollectTargetCandidates"/>
    /// (subtract <paramref name="cameraEye"/>, transform through <c>view*proj</c>, reject
    /// behind-camera and out-of-frustum), then NDC → viewport px.
    /// </summary>
    private LockBracketView? ComputeLockBracket(Matrix view, Matrix proj, Vector3 cameraEye)
    {
        var world = _session.World;
        MissileLockState lockState;
        Vector3 xnaTarget;
        float? lockWorldRadius = null;
        lock (_session.Gate)
        {
            lockState = world.MissileLock;
            if (!lockState.HasTarget) return null;
            // P523 — anchor the lock box to the pose the renderer drew THIS frame
            // for the lock target (_poses), not the server's raw 20 Hz lock-update
            // position, so the box stays glued to the smoothly-drawn hull instead
            // of jittering. Falls back to the wire position only when the target
            // ship was not rendered this frame.
            if (lockState.TargetType == IgcObjectType.Ship && ResolveShipAnchor(_poses, world.Ships, lockState.TargetId, out var lockSimPos))
                xnaTarget = PoseConverter.ToXna(lockSimPos);
            else
                xnaTarget = PoseConverter.ToXna(lockState.TargetPosition);
            // HUD-4 — the lock target's real world radius for the native
            // projected-radius lock flower (radarimage.cpp:296-332).
            lockWorldRadius = lockState.TargetType switch
            {
                IgcObjectType.Ship when world.Ships.TryGetValue(lockState.TargetId, out var lockShip) && HullLength(lockShip.HullId) > 0f => HullLength(lockShip.HullId) * 0.5f,
                IgcObjectType.Station when world.Stations.TryGetValue(lockState.TargetId, out var lockStation) && _shopCatalog?.StationTypes is { } lockStationTypes && lockStationTypes.TryGetValue(lockStation.StationTypeId, out var lockStationType) => lockStationType.Radius,
                IgcObjectType.Asteroid when world.Asteroids.TryGetValue(lockState.TargetId, out var lockAsteroid) && lockAsteroid.Radius > 0 => lockAsteroid.Radius,
                IgcObjectType.Warp when world.Warps.TryGetValue(lockState.TargetId, out var lockWarp) && lockWarp.Radius > 0 => lockWarp.Radius,
                _ => null
            };
        }

        var viewProj = view * proj;
        var rel = xnaTarget - cameraEye;
        var clip = Vector4.Transform(new Vector4(rel.X, rel.Y, rel.Z, 1f), viewProj);
        if (clip.W <= 1e-6f) return null;                                   // behind the camera
        float sx = clip.X / clip.W;
        float sy = clip.Y / clip.W;
        if (MathF.Abs(sx) > 1f || MathF.Abs(sy) > 1f) return null;          // outside the FOV frustum

        var vp = _targetHudViewport;
        var screen = new Vector2((sx * 0.5f + 0.5f) * vp.Width, (0.5f - sy * 0.5f) * vp.Height);
        float? lockScreenRadius = lockWorldRadius is { } lr
            ? ProjectedRadius(xnaTarget, lr, proj, cameraEye)
            : null;
        return new LockBracketView(screen, MissileLockFeedback.Classify(lockState.LockFraction), _nowSeconds, lockState.LockFraction, lockScreenRadius);
    }

    /// <summary>
    /// P345 — project the player's OWN <c>T</c>/<c>G</c> autopilot target
    /// (<see cref="_autoTarget"/>, a purely client-side selection) into screen space
    /// for the selection-bracket overlay, or return null when no target is selected
    /// or it lies outside the view frustum. Mirrors <see cref="ComputeLockBracket"/>'s
    /// camera-relative math exactly (subtract <paramref name="cameraEye"/>, transform
    /// through <c>view*proj</c>, reject behind-camera and out-of-frustum, NDC →
    /// viewport px) via the shared <see cref="ProjectToScreen"/>, reusing
    /// <see cref="ResolveTargetPosition"/> to resolve the target's live world position
    /// (all four kinds: Ship/Station/Asteroid/Warp). Kept a SEPARATE method from
    /// <see cref="ComputeLockBracket"/> on purpose — the two concepts are simultaneously
    /// active and visually distinct (a server missile-lock vs the player's own target)
    /// and must not be conflated.
    /// </summary>
    private TargetSelectionView? ComputeTargetSelectionBracket(Matrix view, Matrix proj, Vector3 cameraEye)
    {
        // Native selpane.cpp:81-120 binds a selected model; consoledata.cpp
        // supplies its name, damageable health and asteroid-only ore. Snapshot
        // that data under the gate, then project outside the lock.
        AutopilotTarget target;
        bool engaged;
        string? charName = null;
        float? hull = null, shield = null;
        bool? isEnemy = null;
        float? ore = null;
        HudColor? sideColor = null;
        float? distance = null, closing = null;
        float? targetRadius = null;
        lock (_session.Gate)
        {
            if (_autoTarget is not { } t) return null;
            target = t;
            engaged = _autoPilotEngaged;
            var kind = target.Kind switch
            {
                TargetKind.Ship => IgcObjectType.Ship,
                TargetKind.Station => IgcObjectType.Station,
                TargetKind.Asteroid => IgcObjectType.Asteroid,
                _ => IgcObjectType.Warp,
            };
            if (SelectionPaneModel.Build(_session.World, kind, target.Id) is not { } info) return null;
            charName = info.Name;
            hull = info.Hull;
            shield = info.Shield;
            isEnemy = info.Enemy;
            ore = info.Ore;
            var world = _session.World;
            if (world.MyShipId is { } mine && world.Ships.TryGetValue(mine, out var own) && own.Latest is { } ownUpdate
                && (target.Kind != TargetKind.Ship || world.Ships.TryGetValue(target.Id, out var rangedShip) && rangedShip.SectorId == own.SectorId)
                && (target.Kind != TargetKind.Station || world.Stations.TryGetValue(target.Id, out var rangedStation) && rangedStation.ClusterId == own.SectorId)
                && ResolveTargetPosition(target, out var targetPosition))
            {
                var delta = targetPosition - ownUpdate.Position;
                distance = delta.Length();
                var targetVelocity = target.Kind == TargetKind.Ship && world.Ships.TryGetValue(target.Id, out var other) && other.Latest is { } otherUpdate
                    ? otherUpdate.Velocity : default;
                // P1037 — the ONE shared closure derivation (positive = separation
                // decreasing), also read by the bottom target pane so an off-screen
                // target keeps the same reading.
                closing = TargetClosingSpeed.Compute(ownUpdate.Position, ownUpdate.Velocity, targetPosition, targetVelocity);
            }
            short? side = target.Kind == TargetKind.Ship && world.Ships.TryGetValue(target.Id, out var selectedShip) ? selectedShip.SideId
                : target.Kind == TargetKind.Station && world.Stations.TryGetValue(target.Id, out var selectedStation) ? selectedStation.SideId : null;
            if (side is { } sideId && world.TryGetSideColor(sideId, out float sr, out float sg, out float sb))
                sideColor = new(sr, sg, sb);
            // HUD-4 — the target's real world radius, for native's
            // projected-radius bracket (radarimage.cpp:296-311: radiusObject
            // = pts->GetScreenRadius(), capped at sqrt2*80).
            targetRadius = target.Kind switch
            {
                TargetKind.Ship when world.Ships.TryGetValue(target.Id, out var radiusShip) && HullLength(radiusShip.HullId) > 0f => HullLength(radiusShip.HullId) * 0.5f,
                TargetKind.Station when world.Stations.TryGetValue(target.Id, out var radiusStation) && _shopCatalog?.StationTypes is { } stationTypes && stationTypes.TryGetValue(radiusStation.StationTypeId, out var stationType) => stationType.Radius,
                TargetKind.Asteroid when world.Asteroids.TryGetValue(target.Id, out var radiusAsteroid) && radiusAsteroid.Radius > 0 => radiusAsteroid.Radius,
                TargetKind.Warp when world.Warps.TryGetValue(target.Id, out var radiusWarp) && radiusWarp.Radius > 0 => radiusWarp.Radius,
                _ => null
            };
        }

        // Resolve the target's live world position (false when it has died/vanished),
        // then reject it when it does not project into this frame's view.
        if (!ResolveTargetPosition(target, out var simPos)) return null;
        if (!ProjectToScreen(PoseConverter.ToXna(simPos), view, proj, cameraEye, out Vector2 screen)) return null;
        float? screenRadius = targetRadius is { } worldRadius
            ? ProjectedRadius(PoseConverter.ToXna(simPos), worldRadius, proj, cameraEye)
            : null;

        return new TargetSelectionView(screen, engaged, charName, hull, shield, isEnemy, ore, distance, closing, sideColor, screenRadius);
    }

    /// <summary>HUD-4 — project a world-space radius to screen pixels at the
    /// object's depth (vertical-FOV scale from the projection matrix), then cap
    /// it at native's sqrt2×80 px (radarimage.cpp:302-306). HUD-13 — the math
    /// itself lives in <see cref="RadarScreenRadius.Project"/> so the radar
    /// contacts' <c>GetScreenRadius()</c> (radarimage.cpp:307-319) and these
    /// lock/selection brackets are guaranteed to use the SAME projection;
    /// that helper also applies native's <c>CmdViewMaxIconScreenSize</c> 7 px
    /// floor (WinTrek/WinTrek.cpp:7931-7941), which changes nothing here
    /// because every caller already floors its bracket at 8 px.</summary>
    private float? ProjectedRadius(Vector3 worldCenter, float worldRadius, Matrix proj, Vector3 cameraEye)
    {
        float distance = (worldCenter - cameraEye).Length();
        if (distance <= 0.001f || worldRadius <= 0f || MathF.Abs(proj.M22) < 1e-6f) return null;
        return RadarScreenRadius.Project(
            worldRadius, distance, _targetHudViewport.Height, proj.M22);
    }

    /// <summary>
    /// HUD-3/HUD-18 — resolve the native bottom target-pane snapshot from the
    /// player's own T/G selection, independent of whether the target projects
    /// into the current view. Values follow <c>WinTrek/consoledata.cpp:40-199</c>:
    /// visible type (or "unknown" — the port has no native last-seen hull), side
    /// name + actual side colour, damageable hull/shield fractions (0 when not
    /// visible/live), same-cluster range (else the native LOCATION: sector
    /// fallback, HUD-18), target speed (0 static, -1 unseen dynamic),
    /// asteroid-only ore, the native GlassHUD TTI (HUD-18), and the
    /// client-computed in-range flag (<c>WinTrek/indicator.cpp:405</c>, HUD-18).
    /// </summary>
    private HudTargetPane? ComputeTargetPane()
    {
        lock (_session.Gate)
        {
            if (_autoTarget is not { } t) return null;
            var kind = t.Kind switch
            {
                TargetKind.Ship => IgcObjectType.Ship,
                TargetKind.Station => IgcObjectType.Station,
                TargetKind.Asteroid => IgcObjectType.Asteroid,
                TargetKind.Warp => IgcObjectType.Warp,
                TargetKind.Probe => IgcObjectType.Probe,
                TargetKind.Cluster => IgcObjectType.Cluster,
                _ => IgcObjectType.Treasure,
            };
            // HUD-18 — the TTI's GetSpeed(Me) is exactly HudFrame.Speed: the
            // local sim's |velocity| while prediction renders, else the server's.
            // P803 — Me is the SOURCE ship (console.cpp:783), so a boarded
            // gunner's pane reads the carrier's speed.
            float? ownSpeed = null;
            if (_session.World.MyShipId is { } me && _session.World.Ships.TryGetValue(me, out var mine)
                && mine.Latest is { } mineUp)
            {
                var speedShip = mine;
                if (mine.ParentId >= 0 && _session.World.Ships.TryGetValue(mine.ParentId, out var speedParent)
                    && speedParent.Latest is { })
                    speedShip = speedParent;
                var speedUp = ReferenceEquals(speedShip, mine) ? mineUp : speedShip.Latest!;
                ownSpeed = _ownShipPrediction && _ownSim.HaveHull && ReferenceEquals(speedShip, mine)
                    ? _ownSim.Velocity.Length()
                    : speedUp.Velocity.Length();
            }
            return TargetPaneModel.Build(_session.World, kind, t.Id, t.Name, _hullById,
                _shopCatalog?.StationTypes, _shopCatalog?.ProbeTypes, ComputeTargetInRange(kind, t.Id), ownSpeed,
                // P786 — the miner shipload the Target ore fill divides by
                // (radarimage.cpp:576-577): FloatConstants[c_fcidCapacityHe3 = 7]
                // (default 90) × the OWN side's GA[c_gaMiningCapacity = 19].
                minerCapacityHe3: _shopCatalog?.Core?.Constants.FloatConstants is { Length: > 7 } fc
                    ? HudWireValues.MinerCapacityHe3(fc[7],
                        _session.World.MySideId is { } side
                            ? _session.World.GlobalAttributesFor(side).Get(Allegiance.Core.Model.GlobalAttributeSet.MiningCapacity)
                            : 0f)
                    : null);
        }
    }

    /// <summary>
    /// HUD-18 — the selected mount's weapon, resolved once per (catalogue, hull,
    /// loadout, selected mount) so the per-frame target-pane path does no
    /// catalogue scan and allocates nothing. This is native
    /// <c>trekClient.GetWeapon()</c> = <c>m_ship-&gt;GetMountedPart(ET_Weapon,
    /// m_selectedWeapon)</c> (<c>clintlib/clintlib.cpp:1585-1588</c>), not the
    /// first weapon in the loadout.
    /// </summary>
    private readonly record struct SelectedWeaponSpec(
        bool Found,
        bool AmmoPerShot,
        bool EnergyWeapon,
        float ProjectileSpeed,
        float ProjectileLifespan,
        float Power,
        bool AbsoluteF,
        SimVec MuzzleOffset);

    private SelectedWeaponSpec? _rangeWeaponSpec;
    private Rendering.ShopCatalog? _rangeWeaponCatalog;
    private short _rangeWeaponHullId = -1;
    private IReadOnlyList<ExpandedPartData>? _rangeWeaponLoadout;
    private int _rangeWeaponMount = -1;

    /// <summary>
    /// HUD-18 — native's in-range flag for the current command target
    /// (<c>WinTrek/indicator.cpp:183-228</c>), computed locally on the client
    /// exactly as native does. The decision is <see cref="TargetWeaponRange.IsInRange"/>,
    /// which since P804 runs through the SAME <see cref="ClientLead.Solve"/> the
    /// lead marker and aim predictor use, so the pane's flag and the reticle
    /// cannot disagree. This method only gathers the native inputs
    /// (<see cref="TryGatherLeadScene"/>):
    /// <list type="bullet">
    /// <item>shooter = the own ship, or — P803, for a boarded gunner — the
    /// PARENT (native pship = pshipParent, indicator.cpp:196-204);
    /// an observer (turret NA) has no weapon and stays false (native
    /// <c>w = NULL</c>, :200-203);</item>
    /// <item>weapon = the selected mount's catalogue weapon, or the TURRET's
    /// weapon — the carrier's mounted part at the gunner's
    /// <c>GetTurretID()</c> mount (indicator.cpp:196-204);</item>
    /// <item>own pose/orientation = the shooter's streamed pose, own velocity =
    /// the shooter's server-update velocity (solveForLead's
    /// <c>shooter-&gt;GetPosition/GetVelocity/GetOrientation</c>,
    /// Igc/common.cpp:135-138);</item>
    /// <item>target pose/velocity/radius for the four kinds
    /// <see cref="TargetPaneModel"/> resolves.</item>
    /// </list>
    /// </summary>
    private bool ComputeTargetInRange(IgcObjectType kind, short id)
        => TryGatherLeadScene(kind, id, out var scene) && TargetWeaponRange.IsInRange(scene.Input);

    /// <summary>
    /// P804/P786 — everything the client-side lead solve reads, gathered from
    /// the wire state exactly as native's <c>RenderLeadIndicator</c> reads it
    /// from the IGC (indicator.cpp:183-224): the local SOURCE ship's pose and
    /// velocity, the selected mount's weapon (projectile speed/lifespan/power/
    /// absolute flag + the hardpoint muzzle), the target's pose/velocity/radius
    /// and the cluster/CanSee/friendly gates. Value-only (+ the entity
    /// reference), so a frame does not allocate.
    /// <para><b>Gunner case (P803).</b> Native solves with the parent ship and its
    /// turret mount (<c>indicator.cpp:194-207</c>): the shooter, its pose/velocity/sector
    /// and the weapon come from the carrier and the gunner's turret mount.</para>
    /// </summary>
    private readonly record struct LeadScene(
        TargetWeaponRangeInput Input,
        SimVec TargetPosition,
        SimVec TargetVelocity,
        float TargetRadius,
        ShipEntity Own,
        short OwnSide,
        short OwnSector,
        float TargetSignature,
        float TargetSideSignatureGa,
        ShipEntity? TargetShip);

    private bool TryGatherLeadScene(IgcObjectType kind, short id, out LeadScene scene)
    {
        scene = default;
        var world = _session.World;
        if (world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var mine)
            || mine.Latest is not { } mineUp)
            return false;
        // P803 — the gunner branch native takes at indicator.cpp:196-204:
        // shooter = the parent ship, weapon = the parent's mounted part at the
        // gunner's turret mount (GetTurretID() != NA, else w = NULL → no
        // indicator). The client stores exactly this pairing (ParentId +
        // BoardTurretId, appmsg.cpp:2035-2079/SetTurretID :2073).
        ShipEntity shooter = mine;
        ServerShipUpdate shooterUp = mineUp;
        int weaponMount = _selectedMount;
        if (mine.ParentId >= 0)
        {
            if (mine.BoardTurretId < 0) return false;   // observer: native w = NULL (indicator.cpp:200-203)
            if (!world.Ships.TryGetValue(mine.ParentId, out var parent)
                || parent.Latest is not { } parentUp)
                return false;
            shooter = parent;
            shooterUp = parentUp;
            weaponMount = mine.BoardTurretId;
        }
        if (kind is not (IgcObjectType.Ship or IgcObjectType.Station
            or IgcObjectType.Asteroid or IgcObjectType.Warp))
            return false;

        var spec = ResolveSelectedWeapon(shooter, weaponMount);
        if (!spec.Found) return false;
        if (!TargetPaneModel.TryTargetPose(world, kind, id, out var targetPos, out var targetVelocity))
            return false;

        // The shooter's streamed pose (the own-shot echo's pose when the local
        // ship IS the shooter; the carrier's server pose for a gunner — native
        // reads the parent IGC ship's position/orientation directly).
        var pose = ReferenceEquals(shooter, mine) && _poses.TryGetValue(me, out var posed)
            ? posed
            : new Flight.PredictedPose(shooterUp.Position, HudWireValues.ReadAttitude(shooterUp));

        short ownSide = world.MySideId ?? mine.SideId;
        ShipEntity? targetShip = kind == IgcObjectType.Ship
            && world.Ships.TryGetValue(id, out var foundShip) ? foundShip : null;
        short? targetSide = kind switch
        {
            IgcObjectType.Ship => targetShip is { HasRealIdentity: true } ? targetShip.SideId : null,
            IgcObjectType.Station => world.Stations.TryGetValue(id, out var targetStation)
                ? targetStation.SideId : null,
            _ => null,   // asteroid / aleph have no side (indicator.cpp:217)
        };
        bool friendly = targetSide is { } side && (side == ownSide || world.AreAllied(side, ownSide));

        var ga = world.GlobalAttributesFor(ownSide);
        // Native indicator.cpp:188-192 — the target must be in the source
        // ship's cluster AND visible. Same cluster is the port's static-model
        // stand-in; a ship target uses the real client-side CanSee scanner gate
        // (P786, TargetVisibility.CanSeeShip), exactly like the target pane.
        bool sameCluster = TargetPaneModel.SameCluster(world, kind, id);
        bool canSee = sameCluster;
        if (kind == IgcObjectType.Ship && targetShip is not null)
            canSee = CanSeeOrderTarget(world, targetShip);

        float radius = TargetRadius(kind, id);
        scene = new LeadScene(
            new TargetWeaponRangeInput(
                SameCluster: sameCluster,
                CanSee: canSee,
                HasWeapon: true,
                ChaseCamera: _cameraMode is Rendering.CameraMode.Chase or Rendering.CameraMode.ExternalMissile,
                FriendlyOrAllied: friendly,
                ProjectilePower: spec.Power,
                AbsoluteF: spec.AbsoluteF,
                AmmoPerShot: spec.AmmoPerShot,
                EnergyWeapon: spec.EnergyWeapon,
                ProjectileSpeed: spec.ProjectileSpeed,
                ProjectileLifespan: spec.ProjectileLifespan,
                SpeedAmmoGa: ga.Get(GlobalAttributeSet.SpeedAmmo),
                LifespanEnergyGa: ga.Get(GlobalAttributeSet.LifespanEnergy),
                MyPosition: pose.Position,
                MyOrientation: pose.Orientation,
                MyVelocity: shooterUp.Velocity,
                MountPosition: spec.MuzzleOffset,
                TargetRadius: radius,
                TargetPosition: targetPos,
                TargetVelocity: targetVelocity),
            targetPos, targetVelocity, radius, mine, ownSide, shooter.SectorId,
            TargetSignature(world, kind, id),
            targetSide is { } ts and >= 0
                ? world.GlobalAttributesFor(ts).Get(GlobalAttributeSet.Signature) : 0f,
            targetShip);
        return true;
    }

    /// <summary>The target's native <c>GetSignature()</c> for the relay
    /// scanner's range test: a hull's signature for a ship, the type's for a
    /// station, the export's for an asteroid/aleph.</summary>
    private float TargetSignature(ClientWorld world, IgcObjectType kind, short id)
    {
        switch (kind)
        {
            case IgcObjectType.Ship:
                return world.Ships.TryGetValue(id, out var ship)
                    && _hullById.TryGetValue(ship.HullId, out var hull) ? hull.Signature : 0f;
            case IgcObjectType.Station:
                return world.Stations.TryGetValue(id, out var station)
                    && _shopCatalog?.StationTypes is { } stations
                    && stations.TryGetValue(station.StationTypeId, out var st) ? st.Signature : 0f;
            case IgcObjectType.Asteroid:
                return world.Asteroids.TryGetValue(id, out var asteroid) ? asteroid.Signature : 0f;
            case IgcObjectType.Warp:
                return world.Warps.TryGetValue(id, out var warp) ? warp.Signature : 0f;
            default:
                return 0f;
        }
    }

    /// <summary>
    /// P804 — native's lead-reticle capability gate (<c>indicator.cpp:286-320</c>),
    /// now computed on the CLIENT from the same IGC state native reads: the
    /// shooter's own hull carries <c>c_habmLeadIndicator</c> (0x800), OR a
    /// FRIENDLY relay — a same-side station with
    /// <c>c_sabmRemoteLeadIndicator</c> or a same-side non-boarded ship with
    /// <c>c_habmRemoteLeadIndicator</c> — has the target in its scanner range
    /// (<c>ps-&gt;InScannerRange(targetModel)</c>). The relay walk mirrors the
    /// native loops exactly: only the SOURCE ship's cluster is scanned
    /// (<c>pcluster-&gt;GetStations()</c> <c>:280-294</c>, <c>GetShips()</c>
    /// <c>:294-315</c>), the ship leg skips parented (turret) ships
    /// (<c>GetParentShip() == NULL</c>), and no allied-side term exists (the
    /// native code compares <c>ps-&gt;GetSide() == pside</c>).
    /// </summary>
    private bool LeadGranted(ClientWorld world, in LeadScene scene)
    {
        if (_hullById.TryGetValue(scene.Own.HullId, out var ownHull)
            && ownHull.HasCapability(DataHullTypeIGC.HabmLeadIndicator))
            return true;

        short sector = scene.OwnSector;
        short mySide = scene.OwnSide;
        if (sector < 0) return false;
        FillOrderOccluders(world, sector);
        float targetSignature = scene.TargetSignature;
        float targetSideGa = scene.TargetSideSignatureGa;
        SimVec targetPos = scene.TargetPosition;
        float targetRadius = scene.TargetRadius;

        // Friendly relay STATIONS (indicator.cpp:280-294).
        foreach (var station in new HudWorldValues<DataStationIGC>(world.Stations))
        {
            if (station.SideId != mySide || station.ClusterId != sector) continue;
            if (_shopCatalog?.StationTypes is not { } stationTypes
                || !stationTypes.TryGetValue(station.StationTypeId, out var st)) continue;
            if (!st.HasCapability(DataStationTypeIGC.SabmRemoteLeadIndicator)) continue;
            var scanner = new TargetVisibility.SideScanner(
                new SimVec(station.Position[0], station.Position[1], station.Position[2]),
                st.Radius, st.ScannerRange, IsShip: false, default);
            if (TargetVisibility.InScannerRange(scanner, targetPos, targetRadius,
                    targetSignature, targetSideGa, _orderOccluders))
                return true;
        }

        // Friendly relay SHIPS — same side, unboarded, relay bit (indicator.cpp:294-315).
        foreach (var ship in new HudWorldValues<ShipEntity>(world.Ships))
        {
            if (ship.SideId != mySide || ship.ParentId >= 0 || ship.SectorId != sector) continue;
            if (!_hullById.TryGetValue(ship.HullId, out var hull)
                || !hull.HasCapability(DataHullTypeIGC.HabmRemoteLeadIndicator)) continue;
            if (ship.Latest is not { } up) continue;
            var scanner = new TargetVisibility.SideScanner(
                up.Position, 0.5f * hull.Length, hull.ScannerRange,
                IsShip: true, HudWireValues.ReadAttitude(up).GetForward());
            if (TargetVisibility.InScannerRange(scanner, targetPos, targetRadius,
                    targetSignature, targetSideGa, _orderOccluders))
                return true;
        }
        return false;
    }

    /// <summary>HUD-18 — the target's contact radius: 0.5 × hull Length for a
    /// ship (<c>Game1.FlightInput.cs</c> own/remote radius rule), the static
    /// model's exported Radius for a station/asteroid/aleph.</summary>
    private float TargetRadius(IgcObjectType kind, short id)
    {
        var world = _session.World;
        switch (kind)
        {
            case IgcObjectType.Ship:
                return world.Ships.TryGetValue(id, out var ship)
                    ? 0.5f * MathF.Max(0f, HullLength(ship.HullId)) : 0f;
            case IgcObjectType.Station:
                return world.Stations.TryGetValue(id, out var station)
                    && _shopCatalog?.StationTypes is { } stations
                    && stations.TryGetValue(station.StationTypeId, out var stationType)
                    ? stationType.Radius : 0f;
            case IgcObjectType.Asteroid:
                return world.Asteroids.TryGetValue(id, out var asteroid) ? asteroid.Radius : 0f;
            case IgcObjectType.Warp:
                return world.Warps.TryGetValue(id, out var warp) ? warp.Radius : 0f;
            default:
                return 0f;
        }
    }

    private SelectedWeaponSpec ResolveSelectedWeapon(ShipEntity shooter)
        => ResolveSelectedWeapon(shooter, _selectedMount);

    private SelectedWeaponSpec ResolveSelectedWeapon(ShipEntity shooter, int mount)
    {
        var cached = _rangeWeaponSpec;
        if (cached is { } spec0
            && ReferenceEquals(_rangeWeaponCatalog, _shopCatalog)
            && _rangeWeaponHullId == shooter.HullId
            && ReferenceEquals(_rangeWeaponLoadout, shooter.Loadout)
            && _rangeWeaponMount == mount)
            return spec0;

        var spec = ResolveSelectedWeaponUncached(shooter, mount);
        _rangeWeaponSpec = spec;
        _rangeWeaponCatalog = _shopCatalog;
        _rangeWeaponHullId = shooter.HullId;
        _rangeWeaponLoadout = shooter.Loadout;
        _rangeWeaponMount = mount;
        return spec;
    }

    private SelectedWeaponSpec ResolveSelectedWeaponUncached(ShipEntity shooter, int mount)
    {
        var miss = new SelectedWeaponSpec(false, false, false, 0f, 0f, 0f, false, default);
        var catalog = _shopCatalog;
        if (catalog?.ProjectileTypes is not { } projectiles || shooter.Loadout is not { } loadout)
            return miss;

        // GetMountedPart(ET_Weapon, mount): the weapon on the resolved mount —
        // the pilot's SELECTED fixed mount, or (P803) the carrier's turret
        // mount the gunner mans (indicator.cpp:196-204).
        if (Rendering.SelectedMountWeapon.Resolve(loadout, catalog.Parts, mount) is not { } resolved
            || !projectiles.TryGetValue(resolved.ProjectileTypeId, out var projectile))
            return miss;

        // w->GetPosition(): the hardpoint muzzle in the shooter's local frame; a
        // missing hull/cvh degrades to the ship centre (zero offset), exactly
        // like the own-shot echo (Game1.FlightInput.MuzzleOffsetsFor).
        SimVec muzzle = default;
        if (_hullById.TryGetValue(shooter.HullId, out var hull) && hull.Hardpoints.Length > 0
            && MuzzleOffsetsFor(hull) is { } muzzles
            && (uint)mount < (uint)muzzles.Length)
            muzzle = muzzles[mount];

        return new SelectedWeaponSpec(
            Found: true,
            AmmoPerShot: resolved.CAmmoPerShot != 0,
            EnergyWeapon: resolved.EnergyPerShot != 0f,
            ProjectileSpeed: projectile.Speed,
            ProjectileLifespan: projectile.Lifespan,
            Power: projectile.Power,
            AbsoluteF: projectile.AbsoluteF,
            MuzzleOffset: muzzle);
    }

    /// <summary>
    /// P359 — the screen-space unit DIRECTION from the camera toward the selected
    /// autopilot target, regardless of whether that target projects into the view
    /// frustum (the bearing arrow's whole point is telling the pilot which way to
    /// turn when the target is OFF-SCREEN). Works for every targetable object kind
    /// (ship/station/asteroid/warp) since it is pure directional math with no
    /// pilot-specific data involved. Returns the target's relative bearing as a
    /// normalized 2-D vector in viewport-y-down screen space (right = +X, up = -Y),
    /// or null when no target is selected / it cannot be resolved.
    /// </summary>
    /// <remarks>
    /// Direction math: the world-space offset (target − camera eye) is treated as a
    /// pure DIRECTION (w=0) and transformed through <c>view*proj</c> — the resulting
    /// homogeneous clip point maps to where that direction pierces the infinite view
    /// plane, so the divided <c>(x, -y)</c> IS the correct perspective azimuth/
    /// elevation screen offset, and the sign of <c>clip.W</c> folds the "behind the
    /// camera" case into the mirrored direction (turn-around) with no separate branch.
    /// This mirrors the per-point <see cref="ProjectToScreen"/> but deliberately does
    /// NOT reject out-of-frustum / behind-camera results.
    /// </remarks>
    private Vector2? ComputeTargetBearing(Matrix view, Matrix proj, Vector3 cameraEye)
    {
        AutopilotTarget target;
        lock (_session.Gate)
        {
            if (_autoTarget is not { } t) return null;
            target = t;
        }

        if (!ResolveTargetPosition(target, out var simPos)) return null;

        var rel = PoseConverter.ToXna(simPos) - cameraEye;
        var viewProj = view * proj;
        var clip = Vector4.Transform(new Vector4(rel.X, rel.Y, rel.Z, 0f), viewProj);

        Vector2 dir;
        if (MathF.Abs(clip.W) > 1e-6f)
            dir = new Vector2(clip.X / clip.W, -clip.Y / clip.W);
        else
            dir = new Vector2(0f, 1f);   // degenerate (dead-ahead / dead-behind): fall back upward

        if (dir.LengthSquared() < 1e-6f)
            dir = new Vector2(0f, 1f);
        dir.Normalize();
        return dir;
    }

    /// <summary>
    /// P804 — native's lead marker and aim predictors, solved on the CLIENT from
    /// the IGC state the client already holds
    /// (<c>WinTrek/indicator.cpp:183-405</c>). Replaces the P266
    /// server-solved <c>LEAD_INDICATOR_UPDATE(210)</c> stand-in outright.
    /// <para><b>Flow (native order).</b> The target is the current TARGET
    /// COMMAND (<c>GetCommandTarget(c_cmdCurrent)</c>, the client's
    /// <see cref="ClientWorld.MyCurrentCommand"/>). With a target in the source
    /// ship's cluster, seen, and a weapon passing the healing/friendly gate, the
    /// shared Core <see cref="LeadSolver"/> solves the lead
    /// (<see cref="ClientLead.Solve"/>). In the cockpit the lead DIRECTION is
    /// projected (<c>TransformDirectionToImage(vecLeadPosition)</c>, :283) and
    /// the centre crosshair's green ramp comes from the screen-space distance to
    /// that point (:334-357); in chase/missile the forward-projected aim point
    /// <c>shipPos + forward·|target−ship|</c> is projected (:246-265) with the
    /// native forward-projected hit ramp (:271). When no lead applies (no
    /// target, gate failure, or no solution) the chase/missile no-target grey
    /// marker is staged instead (:367-405) — exactly native's <c>else if</c>.
    /// The cockpit lead surface additionally needs the hull/relay capability
    /// (<see cref="LeadGranted"/>, :286-320).</para>
    /// </summary>
    private void ComputeLeadIndicators(Matrix view, Matrix proj, Vector3 cameraEye,
        out LeadIndicatorView? lead, out Vector2? chaseAim)
    {
        lead = null;
        chaseAim = null;
        var world = _session.World;
        int viewportHeight = _targetHudViewport.Height;
        float halfW = _targetHudViewport.Width * 0.5f;
        float halfH = viewportHeight * 0.5f;

        lock (_session.Gate)
        {
            // indicator.cpp:186 — GetCommandTarget(c_cmdCurrent); any model kind
            // with a position/velocity/radius can be led.
            if (world.MyCurrentCommand is { } command
                && command.TargetType is IgcObjectType.Ship or IgcObjectType.Station
                    or IgcObjectType.Asteroid or IgcObjectType.Warp
                && TryGatherLeadScene(command.TargetType, command.TargetId, out var scene))
            {
                var result = ClientLead.Solve(scene.Input);
                if (result.GatePassed)
                {
                    bool chase = _cameraMode is Rendering.CameraMode.Chase
                        or Rendering.CameraMode.ExternalMissile;
                    // indicator.cpp:246-265 — chase/missile aim along the ship's
                    // nose at the target's range; cockpit aims at the solved lead.
                    Vector3 aimDirection = chase
                        ? PoseConverter.ToXna(result.TrackingPoint) - cameraEye
                        : PoseConverter.ToXna(result.Direction);
                    if (TryProjectDirection(aimDirection, view, proj, out var screen, out bool inside))
                    {
                        Vector2 targetScreen = screen;
                        bool targetOnScreen = ProjectToScreen(
                            PoseConverter.ToXna(scene.TargetPosition), view, proj, cameraEye, out var targetPx);
                        if (targetOnScreen) targetScreen = targetPx;

                        float green = result.Green;
                        if (!chase)
                        {
                            // indicator.cpp:340-357 — l = px distance between the
                            // view centre and the projected lead, r = the
                            // target's native GetScreenRadius().
                            float toTarget = (PoseConverter.ToXna(scene.TargetPosition) - cameraEye).Length();
                            float screenRadius = RadarScreenRadius.Project(
                                scene.TargetRadius, toTarget, viewportHeight, proj.M22);
                            green = ClientLead.CockpitGreen(screen.X, screen.Y, halfW, halfH, screenRadius);
                        }

                        lead = new LeadIndicatorView(
                            screen, targetScreen, result.InRange, green, _nowSeconds,
                            LeadGranted(world, scene), inside, targetOnScreen);
                    }
                }
            }
        }

        // indicator.cpp:325-405 — the no-target (or gate-failed) chase/missile
        // marker. Native reaches this branch both with no target and when a
        // target exists but no weapon/gate passes; the port stages it whenever
        // no lead view was produced.
        if (lead is null && _cameraMode is Rendering.CameraMode.Chase
                or Rendering.CameraMode.ExternalMissile)
            chaseAim = ComputeChaseAim(view, proj, cameraEye);
    }

    /// <summary>
    /// P266 (shared with the target-pick / lock-bracket projection) — the
    /// world→screen projection used for the target's current centre: subtract the
    /// camera eye, transform through <c>view*proj</c>, reject a point behind the
    /// camera or outside the FOV frustum, then map NDC to viewport pixels.
    /// Returns false (and nothing in <paramref name="screen"/>) when the point is
    /// not visible.
    /// </summary>
    private bool ProjectToScreen(Vector3 world, Matrix view, Matrix proj, Vector3 cameraEye, out Vector2 screen)
    {
        screen = default;
        var viewProj = view * proj;
        var rel = world - cameraEye;
        var clip = Vector4.Transform(new Vector4(rel.X, rel.Y, rel.Z, 1f), viewProj);
        if (clip.W <= 1e-6f) return false;                 // behind the camera
        float sx = clip.X / clip.W;
        float sy = clip.Y / clip.W;
        if (MathF.Abs(sx) > 1f || MathF.Abs(sy) > 1f) return false;   // outside the FOV frustum
        var vp = _targetHudViewport;
        screen = new Vector2((sx * 0.5f + 0.5f) * vp.Width, (0.5f - sy * 0.5f) * vp.Height);
        return true;
    }

    /// <summary>
    /// P804 — native <c>Camera::TransformDirectionToImage</c>
    /// (<c>engine/camera.cpp</c>): a world-space DIRECTION (w=0) through the view
    /// and projection, mapped to viewport px. Returns false only when the
    /// direction is NOT in front of the eye (native's <c>vecEye.Z() &gt;= 0</c>);
    /// an in-front direction that lands outside the view rectangle still yields
    /// a pixel with <paramref name="inside"/> = false. Native uses the pixel
    /// regardless (the draw is clipped), but the cockpit green ramp needs the
    /// screen distance even for an off-screen lead, so this is exactly the
    /// native contract.
    /// </summary>
    private bool TryProjectDirection(Vector3 direction, Matrix view, Matrix proj,
        out Vector2 screen, out bool inside)
    {
        screen = default;
        inside = false;
        if (direction.LengthSquared() < 1e-12f) return false;
        var clip = Vector4.Transform(new Vector4(direction.X, direction.Y, direction.Z, 0f), view * proj);
        if (clip.W <= 1e-6f) return false;                 // behind the eye (native :false)
        float sx = clip.X / clip.W;
        float sy = clip.Y / clip.W;
        var vp = _targetHudViewport;
        screen = new Vector2((sx * 0.5f + 0.5f) * vp.Width, (0.5f - sy * 0.5f) * vp.Height);
        inside = MathF.Abs(sx) <= 1f && MathF.Abs(sy) <= 1f;
        return true;
    }

    /// <summary>
    /// HUD-8 — project a world-space DIRECTION (w=0) to viewport px, mirroring
    /// native <c>Camera::TransformDirectionToImage</c> + <c>rect.TransformNDCToImage</c>
    /// (indicator.cpp:140-143). Returns null when the direction does not land
    /// inside the view rect (native <c>rect.Inside</c>, indicator.cpp:144).
    /// </summary>
    private Vector2? TransformDirectionToScreen(Vector3 direction, Matrix view, Matrix proj)
        => TryProjectDirection(direction, view, proj, out var screen, out bool inside) && inside
            ? screen : null;

    /// <summary>
    /// HUD-8 — the velocity-direction marker: project the own source ship's
    /// velocity DIRECTION into the view (cockpit only; the zero-speed and camera
    /// gates are applied by <see cref="HudModel.VelocityMarkerVisible"/>).
    /// P803 — native reads the velocity through
    /// <c>GetSourceShip()</c> (indicator.cpp:130), so a boarded gunner projects
    /// the CARRIER's velocity (the child's own stream carries no pose — the
    /// carrier is what moves); the own ship otherwise.
    /// </summary>
    private Vector2? ComputeVelocityMarker(Matrix view, Matrix proj)
    {
        if (!TrySourcePose(out _, out _, out var velocity)) return null;
        if ((int)(velocity.Length() + 0.5f) == 0) return null;
        return TransformDirectionToScreen(PoseConverter.ToXna(velocity), view, proj);
    }

    /// <summary>
    /// P1036 — the Jet flight reference (P972 §4.2): the own SOURCE ship's
    /// attitude and velocity, plus the sector reference plane. It reads the pose
    /// <see cref="TrySourcePose"/> already resolves for the velocity marker and
    /// the cameras, so a boarded gunner gets the carrier's attitude exactly as
    /// native's <c>GetSourceShip()</c> does (<c>WinTrek/indicator.cpp:130</c>).
    /// The plane is the native command-grid plane: <c>z = 0</c>, normal +Z
    /// (<c>WinTrek/WinTrek.cpp:3099</c> passes <c>zGrid = 0.0f</c>;
    /// <c>WinTrek/cmdview.cpp:17-115</c> builds the XY grid on it). No world read
    /// happens here beyond the pose this client already tracks.
    /// </summary>
    private HudFlightReference? ComputeFlightReference()
    {
        if (!TrySourcePose(out _, out var orientation, out var velocity)) return null;
        return HudFlightReference.FromSim(orientation, velocity, HudFlightReference.SectorUp);
    }

    /// <summary>
    /// P803 — the native <c>GetSourceShip()</c> pose (parent ship when boarded,
    /// else the own ship), resolved from the same client state the HUD already
    /// carries (<c>ShipEntity.ParentId</c> + the parent's <c>Latest</c>). No own-sim
    /// substitution: the local prediction sim flies the OWN hull only, and a
    /// boarded gunner's HUD values read the carrier's server pose exactly as
    /// native reads the parent IGC ship's. Falls back to the own pose when the
    /// parent is not (yet) known.
    /// </summary>
    private bool TrySourcePose(out SimVec position, out Orientation orientation, out SimVec velocity)
    {
        position = default;
        orientation = _targetHudIdentity;
        velocity = default;
        lock (_session.Gate)
        {
            if (RenderShipId(_session.World) is not { } me) return false;
            if (!_session.World.Ships.TryGetValue(me, out var mine) || mine.Latest is not { } up) return false;
            if (mine.ParentId >= 0 && _session.World.Ships.TryGetValue(mine.ParentId, out var parent)
                && parent.Latest is { } parentUp)
            {
                position = parentUp.Position;
                orientation = HudWireValues.ReadAttitude(parentUp);
                velocity = parentUp.Velocity;
                return true;
            }
            position = up.Position;
            orientation = HudWireValues.ReadAttitude(up);
            velocity = up.Velocity;
            return true;
        }
    }

    /// <summary>
    /// HUD-8/P804 — chase weapon aim without a target (indicator.cpp:367-405):
    /// project the selected weapon's forward range point
    /// <c>shipPosition + forward · pt-&gt;GetSpeed() · w-&gt;GetLifespan()</c> from the
    /// real camera as a direction. Native's <c>pWeapon</c> is
    /// <c>trekClient.GetWeapon()</c> — the weapon on the SELECTED mount — and a
    /// boarded gunner draws none (<c>!pship-&gt;GetParentShip()</c>). Returns null
    /// when the loadout/weapon cannot be resolved, which is native's
    /// <c>if (pWeapon)</c> guard.
    /// </summary>
    private Vector2? ComputeChaseAim(Matrix view, Matrix proj, Vector3 cameraEye)
    {
        var world = _session.World;
        lock (_session.Gate)
        {
            if (world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own))
                return null;
            if (own.ParentId >= 0) return null;            // native !GetParentShip()
            var spec = ResolveSelectedWeapon(own);
            if (!spec.Found) return null;
            var pose = _poses.TryGetValue(me, out var posed)
                ? posed
                : own.Latest is { } up
                    ? new Flight.PredictedPose(up.Position, HudWireValues.ReadAttitude(up))
                    : default(Flight.PredictedPose?);
            if (pose is not { } ship) return null;

            short ownSide = world.MySideId ?? own.SideId;
            var ga = world.GlobalAttributesFor(ownSide);
            // weaponIGC.h:165-171 — GetLifespan() folds c_gaLifespanEnergy;
            // indicator.cpp:391-393 multiplies by the RAW pt->GetSpeed().
            float lifespan = spec.ProjectileLifespan;
            if (spec.EnergyWeapon) lifespan *= ga.Get(GlobalAttributeSet.LifespanEnergy);
            float range = spec.ProjectileSpeed * lifespan;
            if (range <= 0f) return null;

            var shipPosition = PoseConverter.ToXna(ship.Position);
            var forward = PoseConverter.ToXna(ship.Orientation.GetForward());
            var tracking = shipPosition + forward * range;
            var aim = tracking - cameraEye;
            if (aim.LengthSquared() < 1e-6f) return null;
            return TransformDirectionToScreen(aim, view, proj);
        }
    }

    /// <summary>P786 — the order-arrow <c>CanSee</c> gate for a ship target
    /// (indicator.cpp:417-419): same side is always seen; otherwise the real
    /// client-side scanner gate (<see cref="TargetVisibility.CanSeeShip"/>,
    /// shipIGC.h:380-389) with the target sector's asteroids as occluders and
    /// — P786B — the friendly side scanners (the SeenBySide leg,
    /// trekigc.cpp:2057-2120). Static targets (station/asteroid/warp/probe/
    /// treasure) are sticky-side seen — the P797 wire only ever exports them
    /// once the side has seen them — so their resolution stays ungated,
    /// exactly like native's <c>SeenBySide</c> leg. Uses the port's 0.5 ×
    /// hull-length ship radius convention. False when the own/target hull data
    /// is missing.</summary>
    private readonly List<VisibilityMath.SightBody> _orderOccluders = new();

    // P786B — the friendly-scanner list, gathered once per frame/cluster (not
    // per order row) and reused across the frame's CanSee evaluations.
    private readonly List<TargetVisibility.SideScanner> _orderSideScanners = new();
    private short _orderScannerSector = -1;
    private uint _orderScannerFrame = uint.MaxValue;

    private IReadOnlyList<TargetVisibility.SideScanner> SideScannersFor(ClientWorld world, short sector)
    {
        if (_orderScannerFrame == _hudFrame && _orderScannerSector == sector) return _orderSideScanners;
        _orderScannerFrame = _hudFrame;
        _orderScannerSector = sector;
        return TargetVisibility.FriendlyScanners(
            world, world.MySideId ?? -1, sector, _hullById,
            _shopCatalog?.ProbeTypes, _shopCatalog?.StationTypes, _orderSideScanners);
    }

    /// <summary>P786/P804 — fill the shared per-frame occluder scratch with
    /// <paramref name="sector"/>'s asteroids (the only occluders native's
    /// <c>LineOfSightExist</c> considers, <c>common.cpp:2349</c>), reused by
    /// every CanSee / relay-scanner evaluation in the frame.</summary>
    private void FillOrderOccluders(ClientWorld world, short sector)
    {
        _orderOccluders.Clear();
        foreach (var ast in new HudWorldValues<DataAsteroidIGC>(world.Asteroids))
        {
            if (ast.ClusterId != sector) continue;
            _orderOccluders.Add(new VisibilityMath.SightBody(
                new SimVec(ast.Position[0], ast.Position[1], ast.Position[2]), ast.Radius));
        }
    }

    private bool CanSeeOrderTarget(ClientWorld world, ShipEntity target)
    {
        // shipIGC.h:383 — same side always seen.
        if (world.MySideId is { } mySide && target.SideId == mySide) return true;
        if (world.MyShipId is not { } me || !world.Ships.TryGetValue(me, out var own)
            || own.Latest is null) return false;
        if (!_hullById.TryGetValue(own.HullId, out var ownHull)
            || !_hullById.TryGetValue(target.HullId, out var targetHull)) return false;
        float targetSideGa = target.SideId is { } ts and >= 0
            ? world.GlobalAttributesFor(ts).Get(Allegiance.Core.Model.GlobalAttributeSet.Signature)
            : 0f;
        short sector = target.SectorId;
        FillOrderOccluders(world, sector);
        return TargetVisibility.CanSeeShip(
            own, target, ownHull, 0.5f * ownHull.Length,
            targetHull, 0.5f * targetHull.Length,
            world.MySideId ?? -1, targetSideGa, _orderOccluders,
            SideScannersFor(world, sector));
    }

}
