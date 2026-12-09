//! Repair support jobs — Ship.cs:8211-8294 SetRepairOrder / UpdateWingmanRepair
//! (native Igc/shipIGC.cpp:2608-2678) and the P299 launcher-side nanite
//! repair credit (Ship.cs:166-190, 5553-5568; native shipIGC.h:1882-1884,
//! shipIGC.cpp:1257-1266). The repair trip's travel leg (goto / cross-cluster
//! warp) is the host's ApplyNpcAutopilot repair branch (Ship.cs:6461-6471);
//! this slice owns the order write, the nanite-beam plot state machine and
//! the credit rule. Zero draws.
use super::Support;
use crate::sim::{
    motion::{Controls, Vector, buttons},
    orders::{
        combat,
        native::{self, Mover},
        slots::{self, Reference, Slots},
    },
};
/// ShipControlState.AllWeapons (ShipControlState.cs:71; igc.h:826).
pub const ALL_WEAPONS: i32 = 0x8000;
/// ShipControlState.SelectedWeaponMask (ShipControlState.cs:55).
pub const SELECTED: i32 = 3;
/// ShipControlState.WeaponsMask = 3 * OneWeapon (ShipControlState.cs:80;
/// igc.h:827).
const WEAPONS_MASK: i32 = 0xc000;
/// ShipControlState.MineFire (ShipControlState.cs:14; igc.h:831).
const MINE_FIRE: i32 = 0x20000;
/// The repair order's target (Ship.cs:8206-8208: a ship OR a station).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Order {
    Ship(Reference),
    Station(Reference),
}
fn clear_slot(slots: &mut Slots, slot: usize, site: &mut impl slots::Site) {
    slots.replace_target(slot, None, site);
    slots.commands[slot].id = slots::NONE;
}
/// Ship.cs:8211-8225 SetRepairOrder — every other goal slot is cleared (the
/// H46a mining/layer/builder slots ride with the host's copy of this write),
/// the repair pair is set and DronePlanChanged runs. SetRepairOrder(null)
/// clears the order (used by the plot's invalid-target branch).
pub fn set_order(
    s: &mut Support,
    slots: &mut Slots,
    order: Option<Order>,
    site: &mut impl slots::Site,
) {
    // The C# clear writes AttackTarget through its property setter
    // (Ship.cs:2340-2348): the CommandTarget mirror resets only when the
    // attack slot actually changes.
    if s.attack.is_some() {
        s.command_target = None;
    }
    s.attack_static = None;
    s.accepted_attack = None;
    s.interrupted_goto = None;
    s.attack = None;
    s.defend = None;
    s.goto = None;
    clear_slot(slots, slots::PLAN, site);
    clear_slot(slots, slots::ACCEPTED, site);
    s.pickup = None;
    match order {
        Some(Order::Ship(reference)) => {
            s.repair = Some(reference.handle);
            s.repair_station = None;
        }
        Some(Order::Station(reference)) => {
            s.repair = None;
            s.repair_station = Some(reference.handle);
        }
        None => {
            s.repair = None;
            s.repair_station = None;
        }
    }
    slots.plan_changed(); // DronePlanChanged
}
/// The mount-0 nanite gun (Ship.cs:8232: ProjectileType.Power < 0 selects
/// the repair beam; ammo guns scale by c_gaSpeedAmmo).
#[derive(Clone, Copy, Debug)]
pub struct Weapon {
    pub power: f32,
    pub speed: f32,
    pub lifespan: f32,
    /// The gun consumes ammo (CAmmoPerShot != 0).
    pub ammo: bool,
    /// The side's c_gaSpeedAmmo factor.
    pub speed_ammo: f32,
    /// ProjectileType.AbsoluteF.
    pub absolute: bool,
}
/// The repair target's live facts, in the C# read order.
#[derive(Clone, Copy, Debug)]
pub struct Target {
    pub station: bool,
    pub dead: bool,
    /// Docked (ship) / parented — invalidates a ship target.
    pub docked: bool,
    /// Ship sector / station cluster.
    pub sector: Option<i16>,
    /// IsFriendlySide.
    pub friendly: bool,
    /// Station: IsLiveRepairStation (Ship.cs:8296-8303).
    pub live: bool,
    /// Station: present in the sector's StationRuntimes.
    pub present: bool,
    pub position: Vector,
    pub velocity: Vector,
    /// 0.5 * HullType.Length (ship) or Station.Radius (station).
    pub radius: f32,
    /// Ship hull fraction — needsRepair is `Fraction != 1f`
    /// (shipIGC.cpp:2669-2671); stations always need repair.
    pub fraction: f32,
}
/// The plot's incoming controls/state and host facts.
#[derive(Clone, Copy, Debug)]
pub struct Input {
    pub controls: Controls,
    pub state: i32,
    pub dt: f32,
    /// TryComputeDodgeGoal outcome (Ship.cs:8272).
    pub dodged: bool,
    /// A MineLauncher part rides mount 0 (Ship.cs:8277-8280).
    pub mine_launcher: bool,
    /// HasNearbyMineThreat(Sector) (Ship.cs:8305+).
    pub mine_threat: bool,
    /// Own ship gates: dead / docked / parented.
    pub dead: bool,
    pub own_docked: bool,
    pub parent: bool,
}
/// The plot's decisions. `fire` means the AllWeapons bit was set with a
/// repair need — the host fires the negative-power gun through H41, whose
/// damage path awards the nanite credit; `deploy_mine` is the
/// TryDeployRepairMine hook (Ship.cs:8292).
#[derive(Clone, Copy, Debug, Default)]
pub struct Plot {
    pub controls: Controls,
    pub state: i32,
    pub fire: bool,
    pub deploy_mine: bool,
    /// The target went invalid: SetRepairOrder(null) ran.
    pub cleared: bool,
    pub intercept: f32,
    pub angle: f32,
    pub needs_repair: bool,
}
/// UpdateWingmanRepair (Ship.cs:8228-8294). Every strict boundary — the
/// power sign, the 0.25/0.95 lifespan fractions, the 0.10 rad alignment and
/// the ally-side mine-threat test — is native (shipIGC.cpp:2612-2677).
#[allow(clippy::too_many_arguments)] // the native plot boundary's own fact set
pub fn plot_repair(
    s: &mut Support,
    slots: &mut Slots,
    site: &mut impl slots::Site,
    mover: &Mover,
    sector: Option<i16>,
    behaviour: i32,
    weapon: Option<Weapon>,
    target: Option<Target>,
    input: Input,
) -> Plot {
    // shipIGC.cpp:2673-2677 replaces all non-selection inputs, including
    // missile and boost inputs from the preceding attack plot.
    let mut out = Plot {
        controls: input.controls,
        state: input.state & SELECTED,
        ..Plot::default()
    };
    if input.dead || input.own_docked || input.parent {
        return out;
    }
    let Some(weapon) = weapon else {
        return out;
    };
    if weapon.power >= 0.0 || sector.is_none() {
        return out;
    }
    let Some(target) = target else {
        return out;
    };
    let (position, velocity, radius, needs);
    if !target.station {
        if target.dead || target.docked || target.sector.is_none() || !target.friendly {
            set_order(s, slots, None, site);
            out.cleared = true;
            return out;
        }
        if target.sector != sector {
            return out; // travel leg owns cross-cluster repair
        }
        position = target.position;
        velocity = target.velocity;
        radius = target.radius;
        needs = target.fraction != 1.0;
    } else {
        if !target.friendly || !target.live {
            set_order(s, slots, None, site);
            out.cleared = true;
            return out;
        }
        if !target.present {
            return out;
        }
        position = target.position;
        velocity = Vector::ZERO;
        radius = target.radius;
        needs = true; // native tests full health only for OT_ship
    }
    let mut speed = weapon.speed;
    if weapon.ammo {
        speed *= weapon.speed_ammo;
    }
    // common.cpp:121-149 with skill = 1.
    let delta = if weapon.absolute {
        velocity
    } else {
        velocity - mover.velocity
    };
    let (time, direction) =
        native::solve_for_impact(position - mover.position, delta, speed, radius);
    out.intercept = time;
    if direction.length_squared() < 1e-6 {
        return out;
    }
    // shipIGC.cpp:2612-2627 — full-skill turn-to-face.
    let (mut controls, angle) =
        combat::turn_to_face(mover, direction, input.dt, 1.0, input.controls);
    out.angle = angle;
    controls.throttle = 0.5 + (std::f32::consts::PI - angle) / (2.0 * std::f32::consts::PI);
    out.controls = controls;
    let mut state = 0;
    if !input.dodged && time <= weapon.lifespan * 0.25 {
        if behaviour & 1 != 0 {
            state |= buttons::LEFT;
        }
        if angle < std::f32::consts::PI * 0.5 {
            state |= if angle > 0.10 {
                buttons::BACKWARD
            } else {
                buttons::FORWARD
            };
        }
    }
    // Native deliberately tests different sides here, including allies, and
    // only wingmen / player pilots (shipIGC.cpp:2653-2665).
    if behaviour & 4 != 0 && input.mine_launcher && input.mine_threat {
        state |= MINE_FIRE;
    }
    if angle <= 0.10 && time <= weapon.lifespan * 0.95 && needs {
        state |= ALL_WEAPONS;
    }
    out.fire = state & ALL_WEAPONS != 0;
    out.deploy_mine = state & MINE_FIRE != 0;
    out.needs_repair = needs;
    // StateM already holds only the selected-weapon bits; the mask removes
    // move/weapon/mine bits and ORs the new state (Ship.cs:8290-8292).
    out.state = (out.state & !(buttons::MOVE | WEAPONS_MASK | MINE_FIRE)) | state;
    out
}
/// P299 — the launcher-side nanite repair credit rule (Ship.cs:5553-5568;
/// native shipIGC.cpp:1257-1266): the clipped restored fraction, DOUBLED
/// when the target's base hull carries c_habmThreatToStation ("double points
/// for nanning a bomber/htt"). The hull restoration itself is never doubled.
/// Production damage awards this through H41's DamageSite::repaired seam
/// (fire/damage.rs); this slice exposes the rule for the support-job host
/// wiring and the differential's credit comparison.
pub fn repair_credit(restored: f32, threat_to_station: bool) -> f32 {
    let mut credit = restored;
    if threat_to_station {
        credit *= 2.0;
    }
    credit
}
/// The cumulative launcher statistic (Ship.Repair / AddRepair,
/// Ship.cs:174-190; native CshipIGC::m_repair, shipIGC.h:1882-1884).
#[derive(Clone, Copy, Debug, Default)]
pub struct Credit {
    pub total: f32,
}
impl Credit {
    /// Ship.AddRepair — m_repair += repair (shipIGC.h:1882-1884).
    pub fn add(&mut self, repair: f32) {
        self.total += repair;
    }
    /// Award one repair round through the P299 rule.
    pub fn award(&mut self, restored: f32, threat_to_station: bool) {
        self.add(repair_credit(restored, threat_to_station));
    }
}
