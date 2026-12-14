using Allegiance.Core.Collision;
using Allegiance.Core.Model;
using Allegiance.Core.Wire;

namespace Allegiance.Core.Sim;

public sealed partial class Ship
{
    private const short DroneInTransitSound = 1337; // Igc/sounds.h:390 (DEFSOUND ordinal)
    private int _wingmanCheckCooldown;
    private int _wingmanDodgeCooldown;
    // P1141/D-14 — native's per-tick bWingmanUseAfterburner latch
    // (Igc/shipIGC.cpp:2084,2685,2701,2753): set by the defend/resupply legs and
    // applied after movement when the throttle is full (:2832-2835).
    private bool _wingmanUseAfterburner;
    private double? _targetFirstNotSeen;
    private bool _wingmanDodgedThisTick;
    private ControlData _wingmanControlsBeforePlot;
    private int _wingmanDodgeState;
    private Model? _attackStaticTarget;
    private Model? _acceptedWingmanAttackTarget;
    private GotoOrder? _wingmanInterruptedGoto;
    private Model? ActiveWingmanTarget => (Model?)AttackTarget ?? _attackStaticTarget;

    /// <summary>The accepted attack survives a temporary goto used to find it
    /// (Igc/shipIGC.cpp:2707-2758). Direct AttackTarget writes remain plan writes.</summary>
    public void SetWingmanAttackOrder(Model target)
    {
        // Native PlotShipMove attacks model targets, including M8's outpost
        // (training/mission8.cpp:525-530; Igc/shipIGC.cpp:2463-2678).
        if (target is not (Ship or Probe or EquipmentTarget { Body: Station }))
            throw new ArgumentException("Expected ship, probe or station", nameof(target));
        SetGoto(null);
        RepairTarget = null; RepairStationTarget = null;
        PlanTarget = null; PlanCommandId = OrderChange.CidNone;
        AcceptedTarget = null; AcceptedCommandId = OrderChange.CidNone;
        MiningAsteroidTarget = null; LayerAsteroidTarget = null; BuilderAsteroidTarget = null;
        LayerBuildOrder = null; PickupTarget = null;
        DefendTarget = null;
        _acceptedWingmanAttackTarget = target;
        _wingmanInterruptedGoto = null;
        SetWingmanPlanAttack(target);
    }

    // Accepted replacement orders supersede the remembered attack, while a
    // temporary damage-retreat plan preserves it (Igc/shipIGC.h:766-787).
    private void ForgetAcceptedWingmanAttack()
    {
        if (!IsNpc) return;
        AttackTarget = null;
        _acceptedWingmanAttackTarget = null;
        _wingmanInterruptedGoto = null;
        _attackStaticTarget = null;
    }

    private void SetWingmanPlanAttack(Model? target)
    {
        AttackTarget = target as Ship;
        _attackStaticTarget = target is Ship ? null : target;
        CommandTarget = target;
        DronePlanChanged();
    }

    // CshipIGC::CanSee, Igc/shipIGC.h:380-389: (own side) || (seen by side) ||
    // InScannerRange. The side tests do NOT require the target's cluster — a
    // target on another side can be side-visible from a distance (the periodic
    // side sweep, sideigc.cpp) — while the personal scanner does
    // (shipIGC.h:341-343). P1141/D-05 — the old code demanded a same-sector
    // target first, so a cross-sector target that the side can see was
    // "invisible" and got dropped by UpdateWingmanTravel.
    private bool CanSeeWingmanTarget(Model target)
    {
        if (SideId is not { } side) return false;
        if (EquipmentTarget.SideOf(target) == side) return true;          // always see our own side
        if (target is EquipmentTarget equipmentTarget)
        {
            if (EquipmentTarget.CanSee(equipmentTarget, side, equipmentTarget.OwnerSector)) return true;
        }
        else if (target.SeenBySide(side)) return true;                    // pModel->SeenBySide(side)
        if (Sector is not { } sector) return false;
        bool local = target is Ship ship ? ship.Sector == sector && ship.StationId is null
            : EquipmentTarget.IsPresent(target, sector);
        if (!local) return false;                                         // InScannerRange: same cluster (shipIGC.h:344-348)
        if (target is Ship { Flag: not null }) return true;
        float signature = target switch { Ship s => s.EffectiveSignature, Probe p => p.ProbeType.Signature,
            EquipmentTarget { Body: Station station } => station.Type.Signature, _ => 0 };
        float scale = Mission?.Sides.FirstOrDefault(s => s.Id == EquipmentTarget.SideOf(target))?
            .GlobalAttributes.Get(GlobalAttributeSet.Signature) ?? 1;
        if (scale > 0) signature /= scale;
        float radius = TargetRadius(target);
        // P1141/D-11 — native's personal scanner measures the displacement in
        // the SHIP's local frame and multiplies the rear component by four
        // (shipIGC.h:358-363: `deltaP = GetOrientation().TimesInverse(
        // GetPosition() - pModel->GetPosition()); if (deltaP.z < 0)
        // deltaP.z *= 4.0f`), so a target astern is only seen within a quarter
        // of the spherical range. Same rule as <see cref="NativeCanSee"/>
        // (Ship.NativeGotoPlan.cs:349-350).
        float range = VisibilityMath.DetectionRadius(0.5f * HullType.Length, EffectiveScannerRange(), radius, signature);
        Vector3 displacement = Orientation.TimesInverse(Position - target.Position);
        if (displacement.Z < 0) displacement = displacement with { Z = displacement.Z * 4 };
        if (displacement.LengthSquared() > range * range) return false;    // Range check first: most invisible targets are outside the scanner.
        foreach (var rock in sector.Mineable)
        {
            if (rock.Dead || rock.Data.Position is not { Length: 3 } p) continue;
            if (!VisibilityMath.LineOfSightExist(Position, new VisibilityMath.SightBody(target.Position, radius),
                [new(new(p[0], p[1], p[2]), rock.Radius)])) return false;
        }
        return true;
    }

    private static float TargetRadius(Model target) => target switch { Ship s => 0.5f * s.HullType.Length, Probe p => p.ProbeType.Radius,
        EquipmentTarget { Body: Station station } => station.Radius, _ => 0 };

    /// <summary>P1141/D-05,D-11 test seam (InternalsVisibleTo): the wingman's
    /// native <c>CanSee</c>, so a unit test can assert the side-visibility and
    /// rear-×4 rules without driving a combat tick.</summary>
    internal bool CanSeeForTest(Model target) => CanSeeWingmanTarget(target);
    private static Vector3 TargetVelocity(Model target) => target is Ship s ? s.Velocity : Vector3.Zero;

    private bool IsWingmanEnemy(Model target) => SideId is not null && EquipmentTarget.SideOf(target) is { } side &&
        !IsFriendlySide(side) && EquipmentTarget.IsDamageable(target) &&
        (target is not Ship s || (!s.Dead && s.StationId is null));

    // ModelHasTargetPriority, Igc/shipIGC.cpp:2000-2027. Ordered first match,
    // ships before probes, rather than a nearest-target approximation.
    private bool HasWingmanPriority(Model target)
    {
        if (!IsWingmanEnemy(target) || !CanSeeWingmanTarget(target)) return false;
        if ((WingmanBehaviour & 0x80) != 0) return true;
        var dp = target.Position - Position;
        float distance = dp.Length();
        if (distance >= 800 || distance <= 0) return false;
        float relative = (Velocity - TargetVelocity(target)) * (dp / distance);
        return (relative > 0 && relative < 100) ||
            (distance < 550 && relative > -20 && relative < 150) ||
            (distance < 400 && relative > -100 && relative < 200);
    }

    private Model? FindWingmanPriorityTarget()
    {
        if (Sector is not { } sector) return null;
        foreach (var ship in sector.GetShipUpdateCandidates())
            if (ship != this && HasWingmanPriority(ship)) return ship;
        foreach (var probe in sector.Models.OfType<Probe>())
            if (HasWingmanPriority(probe)) return probe;
        return null;
    }

    // Igc/shipIGC.cpp:2707-2790: accepted attack near the destination mouth
    // becomes a cluster buoy; goto periodically reacquires or attacks priority.
    private void UpdateWingmanTravel(double now)
    {
        // P767 / SIM-0100 — a getting-ammo wingman keeps its resupply goto and
        // skips the periodic in-range target scan / interrupted-goto restore
        // (native shipIGC.cpp:2752-2762: the c_cidGoto plan branch with
        // m_bGettingAmmo does nothing but set bWingmanUseAfterburner).
        if (_isGettingAmmo)
        {
            // P1141/D-14 — native shipIGC.cpp:2752-2754: the resupply goto burns
            // the afterburner (`if (m_bRunningAway || m_bGettingAmmo)
            // bWingmanUseAfterburner = true;`), applied after movement when the
            // throttle is full (:2832-2835).
            _wingmanUseAfterburner = true;
            return;
        }
        // P1141/D-05 — native enters this branch on "plan is c_cidAttack and the
        // target is NOT visible" (Igc/shipIGC.cpp:2706-2707: `!CanSee(...)`),
        // not on a bare cluster difference: a cross-sector enemy the side can
        // see stays a live attack, and only an unseen target is followed
        // through an aleph or dropped. Same-sector-but-unseen targets also take
        // the native path (no aleph within reach → unset), as native does.
        if (ActiveWingmanTarget is Ship target && !CanSeeWingmanTarget(target))
        {
            bool follow = false;
            if (ReferenceEquals(_acceptedWingmanAttackTarget, target) && target.Sector is { } destination &&
                !target.Dead && EffectiveScannerRange() > 100)
            {
                var nearest = destination.Warps.Where(w => w.Warp.Position is { Length: 3 })
                    .MinBy(w => (new Vector3(w.Warp.Position[0], w.Warp.Position[1], w.Warp.Position[2]) - target.Position).LengthSquared());
                if (nearest is not null && nearest.Destination == Sector && nearest.Warp.Position is { Length: 3 } p &&
                    (new Vector3(p[0], p[1], p[2]) - target.Position).LengthSquared() < 800 * 800)
                {
                    var acceptedOrder = _acceptedWingmanAttackTarget;
                    SetGoto(new(GotoKind.Cluster, destination.Id, Vector3.Zero));
                    _acceptedWingmanAttackTarget = acceptedOrder;
                    follow = true;
                }
            }
            if (!follow)
            {
                if (ReferenceEquals(_acceptedWingmanAttackTarget, target)) _acceptedWingmanAttackTarget = null;
                SetWingmanPlanAttack(null);
            }
        }
        if (ActiveWingmanTarget is EquipmentTarget { Body: Station station } stationTarget
            && station.ClusterId != Sector?.Id && ReferenceEquals(_acceptedWingmanAttackTarget, stationTarget) && !station.Dead)
        {
            // Recover the accepted static attack after a native retreat, just
            // as PreplotShipMove restores c_cmdAccepted (shipIGC.cpp:1934-1943).
            var heldStationOrder = _acceptedWingmanAttackTarget;
            SetGoto(new(GotoKind.Cluster, station.ClusterId, Vector3.Zero));
            _acceptedWingmanAttackTarget = heldStationOrder;
        }
        if (GotoWaypoint is null) return;
        if (_wingmanCheckCooldown > 0) { _wingmanCheckCooldown--; return; }
        if (_acceptedWingmanAttackTarget is { } accepted && CanSeeWingmanTarget(accepted) && IsWingmanEnemy(accepted))
        {
            GotoWaypoint = null;
                SetWingmanPlanAttack(accepted);
        }
        if ((WingmanBehaviour & (0x40 | 0x80)) != 0 && _timeRanAway + 10 <= now &&
            FindWingmanPriorityTarget() is { } priority)
        {
            _wingmanInterruptedGoto = GotoWaypoint;
            GotoWaypoint = null;
            if ((WingmanBehaviour & 0x80) != 0)
            {
                _acceptedWingmanAttackTarget = priority;
                _wingmanInterruptedGoto = null;
                WingmanBehaviour &= ~0x80;
            }
            SetWingmanPlanAttack(priority);
            SendDroneChat(DroneInTransitSound, $"Attacking {priority.Id}");
        }
        _wingmanCheckCooldown = 100;
    }

    private void ReleaseWingmanTarget(Model target)
    {
        if (ReferenceEquals(_acceptedWingmanAttackTarget, target)) _acceptedWingmanAttackTarget = null;
        SetWingmanPlanAttack(null);
        if (_wingmanInterruptedGoto is { } previous)
        {
            GotoWaypoint = previous;
            _wingmanInterruptedGoto = null;
        }
    }

    // Igc/shipIGC.cpp:2410-2460: reduced lead skill through three seconds,
    // preserve turn/throttle through five, then investigate or drop the order.
    private bool PlotUnseenWingmanTarget(Model target, ref float shootSkill, ref int state)
    {
        if (CanSeeWingmanTarget(target)) return false;
        if (!_wingmanDodgedThisTick) state |= ShipControlState.ForwardButton;
        if (_targetFirstNotSeen is null) { _targetFirstNotSeen = LastUpdate; return false; }
        double elapsed = LastUpdate - _targetFirstNotSeen.Value;
        if (elapsed > 5)
        {
            if (ReferenceEquals(_acceptedWingmanAttackTarget, target))
            {
                float limit = (target.Position - Position).Length() * 1.5f;
                bool investigate = !Sector!.GetShipUpdateCandidates().Any(s =>
                    s != this && IsWingmanEnemy(s) && CanSeeWingmanTarget(s) && (s.Position - Position).Length() < limit);
                _acceptedWingmanAttackTarget = null;
                if (investigate)
                {
                    SetGoto(new(GotoKind.Waypoint, Sector.Id, target.Position));
                    WingmanBehaviour |= 0x80;
                }
                else ReleaseWingmanTarget(target);
            }
            else ReleaseWingmanTarget(target);
            return true;
        }
        if (elapsed > 3)
        {
            Controls = _wingmanControlsBeforePlot;
            StateM = (StateM & ShipControlState.SelectedWeaponMask) | state;
            return true;
        }
        shootSkill = 0.5f;
        return false;
    }

    private void PlotWingmanCombat(float dt)
    {
        int previousState = StateM;
        StateM &= ~(ShipControlState.WeaponsMask | ShipControlState.MissileFire | ShipControlState.MineFire);
        if (ActiveWingmanTarget is not { } target) return;
        // P699c: an idle combat plot must preserve the native docking/travel
        // controls computed by ApplyNpcAutopilot (common.cpp:1287-1540).
        StateM &= ~(ShipControlState.MoveButtonsMask | ShipControlState.AfterburnerButton);
        bool local = target is Ship s ? s.Sector == Sector : Sector is { } sector && EquipmentTarget.IsPresent(target, sector);
        if (!local || !IsWingmanEnemy(target)) { ReleaseWingmanTarget(target); return; }
        var weapon = Weapons.FirstOrDefault(w => w.MountId == 0);
        if (weapon is null) return;
        float skill = WingmanShootSkill;
        if (DefendTarget is null && _wingmanCheckCooldown > 0) _wingmanCheckCooldown--;
        int state = _wingmanDodgedThisTick ? _wingmanDodgeState : 0;
        if (PlotUnseenWingmanTarget(target, ref skill, ref state)) return;
        float speed = weapon.ProjectileType.Speed;
        if (weapon.Type.CAmmoPerShot != 0) speed *= GlobalAttributeFactor(GlobalAttributeSet.SpeedAmmo);
        var delta = TargetVelocity(target) * skill;
        if (!weapon.ProjectileType.AbsoluteF) delta -= Velocity;
        float t = SolveForImpact(target.Position - Position, delta, speed, TargetRadius(target), out var direction);
        if (direction.LengthSquared() < 1e-6f) return;
        float angle = TurnWingmanToFace(direction, dt, 0.75f);
        Controls = Controls with { Throttle = 0.5f + (MathF.PI - angle) / (2 * MathF.PI) };
        if (_wingmanDodgedThisTick) _wingmanDodgeCooldown = 100;
        else if (_wingmanDodgeCooldown > 0)
        {
            _wingmanDodgeCooldown--;
            state = previousState & ~(ShipControlState.WeaponsMask | ShipControlState.MissileFire | ShipControlState.MineFire);
        }
        else if (angle < MathF.PI * 0.5f)
        {
            state |= WingmanRangeState(target, t, weapon.GetLifespan(), previousState, LastUpdate + dt);
            // Igc/shipIGC.cpp:2578-2593. The magazine's normal update owns
            // mount, load, ammo, lock construction, and actual firing.
            if ((WingmanBehaviour & 2) != 0 && MissileLock >= 1 &&
                _parts.FirstOrDefault(p => p.EquipmentType == EquipmentType.Magazine && p.MountId == 0)?.Type.Type
                    is DataPartTypeIGC.MissileLauncher launcher &&
                Mission!.Core.MissileTypes.TryGetValue(launcher.ExpendableTypeId, out var missile))
            {
                var velocity = Orientation.TimesInverse(TargetVelocity(target));
                float transverse = MathF.Sqrt(velocity.X * velocity.X + velocity.Y * velocity.Y);
                if (transverse < 20 + missile.MaxLock * 30)
                {
                    CommandTarget = target;
                    state |= ShipControlState.MissileFire;
                }
            }
        }
        else if (t <= weapon.GetLifespan() * 0.95f && (WingmanBehaviour & 1) != 0)
            state |= ShipControlState.LeftButton;
        if (angle <= 0.10f && t <= weapon.GetLifespan() * 0.95f) state |= ShipControlState.AllWeapons;
        StateM = (StateM & ShipControlState.SelectedWeaponMask) | state;
    }

    // Igc/shipIGC.cpp:2483-2576: every strict intercept-time and relative-speed
    // boundary is native. Manual thrust buttons coexist with base throttle.
    private int WingmanRangeState(Model target, float t, float life, int previous, double now)
    {
        float own = Orientation.GetForward() * Velocity;
        float theirs = Orientation.GetForward() * TargetVelocity(target);
        float relative = own - theirs;
        int state = 0;
        if (t < life * 0.45f)
        {
            if (relative < -20) state |= ShipControlState.ForwardButton;
            else if (relative > 20) state |= ShipControlState.BackwardButton;
            else Controls = Controls with { Throttle = theirs >= EffectiveMaxSpeed() ? 1 :
                theirs <= 0 ? -1 : 2 * theirs / EffectiveMaxSpeed() - 1 };
        }
        else if (t < life * 0.9f)
        {
            if (relative > 50) state |= ShipControlState.BackwardButton;
            else if (relative < 10)
            {
                state |= ShipControlState.ForwardButton;
                if (relative < -30 || (relative < -15 && (previous & ShipControlState.AfterburnerButton) != 0))
                    state |= ShipControlState.AfterburnerButton;
            }
        }
        else if (t < life * 1.5f)
        {
            if (relative > 120) state |= ShipControlState.BackwardButton;
            else if (relative < 80)
            {
                state |= ShipControlState.ForwardButton;
                if (relative < 20) state |= ShipControlState.AfterburnerButton;
            }
        }
        else if ((WingmanBehaviour & 0x40) != 0 && _timeRanAway + 10 <= now &&
                 FindWingmanPriorityTarget() is { } priority)
        {
            SetWingmanPlanAttack(priority);
            SendDroneChat(DroneInTransitSound, $"Switching target to {priority.Id}");
        }
        else state |= ShipControlState.AfterburnerButton;
        return state;
    }

    // Native Ignore for the no-target ripcord scan (Igc/common.cpp:1648-1682).
    private bool IgnoreRipcordShip(Ship other)
    {
        if (!IsFriendlySide(other.SideId)) return PilotType < PilotTypePlayer;
        if (other.Id < Id && PilotType < PilotTypePlayer && other.PilotType < PilotTypePlayer &&
            (other.StateM & ShipControlState.MiningMask) == 0 && !other.IsRipcordActive) return true;
        return (HullType.HasCapability(DataHullTypeIGC.HabmLifepod) && other.HullType.HasCapability(DataHullTypeIGC.HabmRescue)) ||
            (HullType.HasCapability(DataHullTypeIGC.HabmRescue) && other.HullType.HasCapability(DataHullTypeIGC.HabmLifepod)) ||
            (HullType.HasCapability(DataHullTypeIGC.HabmCarrier) && other.HullType.HasCapability(DataHullTypeIGC.HabmLandOnCarrier));
    }

    // Native getDirection, Igc/common.cpp:1580-1644, for the existing Dodge
    // escape vector. Keep only the dominant axis when it is twice the next.
    private int WingmanDodgeButtons(Vector3 away)
    {
        var local = Orientation.TimesInverse(away);
        Span<float> magnitudes = stackalloc float[] { MathF.Abs(local.X), MathF.Abs(local.Y), MathF.Abs(local.Z) };
        Span<int> buttons = stackalloc int[] {
            local.X >= 0 ? ShipControlState.RightButton : ShipControlState.LeftButton,
            local.Y >= 0 ? ShipControlState.UpButton : ShipControlState.DownButton,
            local.Z <= 0 ? ShipControlState.ForwardButton : ShipControlState.BackwardButton };
        for (int i = 0; i < 2; i++)
            for (int j = i + 1; j < 3; j++)
                if (magnitudes[j] > magnitudes[i])
                {
                    (magnitudes[i], magnitudes[j]) = (magnitudes[j], magnitudes[i]);
                    (buttons[i], buttons[j]) = (buttons[j], buttons[i]);
                }
        return magnitudes[0] > 2 * magnitudes[1] ? buttons[0] :
            magnitudes[0] > 2 * magnitudes[2] ? buttons[0] | buttons[1] : buttons[0] | buttons[1] | buttons[2];
    }

    // Igc/shipIGC.cpp:2249-2260: mining keeps facing the rock, with a roll,
    // kill throttle and no motion/weapon inputs. Only NPC mining owns controls.
    private void ApplyMiningControls(Asteroid rock, float dt)
    {
        var p = rock.Data.Position;
        var direction = new Vector3(p[0], p[1], p[2]) - Position;
        if (direction.LengthSquared() > 0) TurnWingmanToFace(direction.Normalize(), dt, 1);
        Controls = Controls with { Roll = 1, Throttle = -1 };
        StateM &= ShipControlState.SelectedWeaponMask | ShipControlState.MiningMask;
    }
}
