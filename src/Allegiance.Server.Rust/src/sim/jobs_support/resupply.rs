//! Resupply and pickup support jobs. The resupply latch is the port of
//! native BaseClient::Reload's wingman branch (clintlib.cpp:3700-3717) as
//! C# Ship.cs:8594-8698 (TryStartAmmoResupply / FindResupplyTarget), the
//! pre-plot clear of Ship.TickOrder.cs:59-74 (shipIGC.cpp:1713-1720) and the
//! afterburner rule of shipIGC.cpp:2752-2754,2830-2833. The pickup leg is
//! Ship.cs:6710-6735 (P590 pod intercept) with the setter of Ship.cs:2405-
//! 2415. Zero draws anywhere in this slice.
use super::{Support, chatter};
use crate::sim::{
    motion::{Vector, buttons},
    orders::{
        native,
        slots::{self, Reference, Slots},
    },
};
/// Ship.cs:8594-8599 — the trigger gates: not latched, an NPC wingman, alive,
/// undocked, unparented, and the explicit port gate for native's offline-only
/// branch (Mission.NpcWingmanAmmoResupply; clintlib.cpp:3697).
fn gated(slots: &Slots, f: &Facts) -> bool {
    !slots.getting_ammo
        && f.npc
        && f.pilot == super::wingman::PILOT_WINGMAN
        && !f.dead
        && !f.docked
        && !f.parent
        && f.gate
}
/// One candidate reload station (sector-local scan input).
#[derive(Clone, Copy, Debug)]
pub struct StationFact {
    pub reference: Reference,
    /// c_ttFriendly (common.cpp:269-321): own side or allied.
    pub friendly: bool,
    /// The station type carries c_sabmReload (common.cpp:321).
    pub reload: bool,
    pub position: Vector,
}
/// One candidate carrier (own-sector scan input; the port's documented
/// carrier-only-own-sector reduction, Ship.cs:8657-8664).
#[derive(Clone, Copy, Debug)]
pub struct CarrierFact {
    pub handle: u64,
    /// Strict same-side (ship.SideId == sideId, common.cpp:541-551).
    pub same_side: bool,
    pub dead: bool,
    /// The base hull carries c_habmCarrier.
    pub carrier: bool,
    pub position: Vector,
}
/// The trigger's fact bundle, in the C# read order.
#[derive(Clone, Copy, Debug)]
pub struct Facts<'a> {
    /// Mission.NpcWingmanAmmoResupply (default false = native multiplayer).
    pub gate: bool,
    pub npc: bool,
    pub pilot: u8,
    pub dead: bool,
    pub docked: bool,
    pub parent: bool,
    /// The wingman's own hull can land on a carrier (c_habmLandOnCarrier).
    pub land_on_carrier: bool,
    /// Own handle — the carrier scan skips self.
    pub own: u64,
    /// Own position (squared-distance comparator, common.cpp:575-578).
    pub position: Vector,
    pub stations: &'a [StationFact],
    pub carriers: &'a [CarrierFact],
    /// FindNearestFriendlyStationAnyCluster(c_sabmReload) — the host's
    /// cross-cluster fallback (Ship.cs:8697); None when nothing qualifies.
    pub fallback: Option<Reference>,
}
/// Which target the trip picked.
#[derive(Clone, Copy, Debug, PartialEq)]
pub enum Started {
    None,
    Station(Reference),
    Carrier(u64),
}
/// Ship.cs:8594-8651 TryStartAmmoResupply. Order matters: the plan writes run
/// FIRST under the retreat-plan guard (the accepted slot survives the trip),
/// the manual DronePlanChanged subset runs by hand, then the carrier leg, the
/// latch and the team chat (clintlib.cpp:3711-3716). No target: no plan, no
/// chat, no latch (clintlib.cpp:3711).
pub fn try_start(
    s: &mut Support,
    slots: &mut Slots,
    f: Facts<'_>,
    site: &mut impl slots::Site,
) -> Started {
    if !gated(slots, &f) {
        return Started::None;
    }
    // FindResupplyTarget (Ship.cs:8666-8698): own-sector nearest friendly
    // c_sabmReload station and (land-on-carrier hulls only) nearest strictly
    // same-side living c_habmCarrier ship, strict `<` comparator, the better
    // candidate clearing the other.
    let mut best = f32::MAX;
    let mut station: Option<Reference> = None;
    let mut carrier: Option<u64> = None;
    for st in f.stations {
        if !st.friendly || !st.reload {
            continue;
        }
        let d2 = (st.position - f.position).length_squared();
        if d2 < best {
            best = d2;
            station = Some(st.reference);
            carrier = None;
        }
    }
    if f.land_on_carrier {
        for c in f.carriers {
            if c.handle == f.own || c.dead || !c.same_side || !c.carrier {
                continue;
            }
            let d2 = (c.position - f.position).length_squared();
            if d2 < best {
                best = d2;
                carrier = Some(c.handle);
                station = None;
            }
        }
    }
    if station.is_none() && carrier.is_none() {
        station = f.fallback;
        if station.is_none() {
            return Started::None;
        }
    }
    // Native writes ONLY the plan slot (SetCommand(c_cmdPlan, pmodel,
    // c_cidGoto), clintlib.cpp:3711-3712); the guard suppresses
    // DronePlanChanged, so its new-plan resets run here by hand (P767c,
    // shipIGC.h:758-763) WITHOUT the latch clear — the latch is set below.
    match station {
        Some(reference) => {
            slots.replace_target(slots::PLAN, Some(reference), site);
            slots.commands[slots::PLAN].id = slots::GOTO;
        }
        None => {
            // Carrier leg: the plan slot still gets its goto write with no
            // target so a stale PlanTarget cannot outrank the carrier branch
            // (Ship.cs:8620-8629).
            slots.replace_target(slots::PLAN, None, site);
            slots.commands[slots::PLAN].id = slots::GOTO;
        }
    }
    slots.running_away = false;
    slots.fraction_last_order = slots.fraction;
    slots.time_ran_away = slots.last_update;
    slots.target_first_not_seen = None;
    slots.check_cooldown = 0;
    s.ammo_carrier = carrier; // station leg: null
    slots.getting_ammo = true; // SetGettingAmmo(true) AFTER the plan writes
    match (station, carrier) {
        (Some(reference), None) => Started::Station(reference),
        _ => Started::Carrier(carrier.expect("carrier leg implies a carrier")),
    }
}
/// The resupply plea (Ship.cs:8649): salNoAmmoSound, no arguments. The host
/// broadcasts it exactly when try_start returns a target.
pub fn resupply_chat() -> chatter::Chat {
    chatter::Chat {
        sound: chatter::SAL_NO_AMMO,
        line: chatter::Line::OutOfAmmo,
        target: None,
    }
}
/// Carrier-leg health at pre-plot time.
#[derive(Clone, Copy, Debug)]
pub struct CarrierHealth {
    pub dead: bool,
    /// Gone from space.
    pub gone: bool,
    /// Changed side — native's plan became illegal.
    pub side_changed: bool,
}
/// Ship.TickOrder.cs:59-74 — the getting-ammo clear: an unreachable carrier
/// drops the latch silently; arrived ammo (GetAmmo() > 0) drops the latch and
/// the resupply plan (SetCommand(c_cmdPlan, NULL, c_cidNone),
/// shipIGC.cpp:1717-1718). Docked ships returned earlier, so the latch
/// survives a docked mid-resupply. Returns true when the latch was dropped.
pub fn preplot_clear(
    s: &mut Support,
    slots: &mut Slots,
    ammo: f32,
    parent: bool,
    building: bool,
    carrier: Option<CarrierHealth>,
    site: &mut impl slots::Site,
) -> bool {
    if !slots.getting_ammo || parent || building {
        return false;
    }
    if let Some(c) = carrier
        && (c.dead || c.gone || c.side_changed)
    {
        s.ammo_carrier = None;
        slots.getting_ammo = false;
        return true;
    }
    if ammo > 0.0 {
        slots.getting_ammo = false; // m_bGettingAmmo = false (shipIGC.cpp:1717)
        s.ammo_carrier = None;
        slots.replace_target(slots::PLAN, None, site);
        slots.commands[slots::PLAN].id = slots::NONE;
        return true;
    }
    false
}
/// shipIGC.cpp:2752-2754 + 2830-2833 — the resupply goto burns the
/// afterburner once the plotted throttle is full (full send).
pub fn resupply_afterburner(getting_ammo: bool, throttle: f32, state: i32) -> i32 {
    if getting_ammo && throttle >= 1.0 {
        state | buttons::AFTERBURNER
    } else {
        state
    }
}
/// Ship.cs:2405-2415 PickupTarget setter: equality gate, then
/// DronePlanChanged. The pickup order itself is dispatched by H56.
pub fn set_pickup(s: &mut Support, slots: &mut Slots, target: Option<Reference>) {
    let handle = target.map(|t| t.handle);
    if s.pickup == handle {
        return;
    }
    s.pickup = handle;
    slots.plan_changed();
}
/// The pod leg's live facts (Ship.cs:6710-6735).
#[derive(Clone, Copy, Debug)]
pub struct Pod {
    /// Dead / docked / gone / no longer a lifepod — any clears the goal.
    pub valid: bool,
    pub position: Vector,
    pub velocity: Vector,
    /// HullType.Length of ship and pod (the arrival-radius pair).
    pub ship_length: f32,
    pub pod_length: f32,
}
/// The intercept goal the host steers (P594: fly THROUGH the pod at full
/// speed, brakeOnArrival false).
#[derive(Clone, Copy, Debug)]
pub struct PickupGoal {
    pub position: Vector,
    pub arrival_radius: f32,
    pub brake_start: f32,
}
/// Ship.cs:6075,6085 — the autopilot arrival constants.
pub const ARRIVAL_RADIUS: f32 = 60.0;
pub const BRAKE_START: f32 = 420.0;
/// Ship.cs:6710-6735 — the pickup tick. An invalid pod clears the goal and
/// holds this tick (return to the task cycle); a valid pod is chased at its
/// intercept point (common.cpp:1440-1445, speed = GetMaxSpeed(), radius 0).
pub fn pickup_tick(
    s: &mut Support,
    slots: &mut Slots,
    position: Vector,
    max_speed: f32,
    pod: Option<Pod>,
) -> Option<PickupGoal> {
    s.pickup?;
    let Some(pod) = pod.filter(|p| p.valid) else {
        // Rescued / docked / gone / no longer a pod → done.
        set_pickup(s, slots, None);
        return None;
    };
    let dp = pod.position - position;
    let (t, _) = native::solve_for_impact(dp, pod.velocity, max_speed, 0.0);
    let goal = pod.position + pod.velocity * t;
    let arrival = (0.25 * (pod.ship_length + pod.pod_length)).max(1.0);
    let brake = BRAKE_START.max(arrival + 100.0);
    Some(PickupGoal {
        position: goal,
        arrival_radius: arrival,
        brake_start: brake,
    })
}
