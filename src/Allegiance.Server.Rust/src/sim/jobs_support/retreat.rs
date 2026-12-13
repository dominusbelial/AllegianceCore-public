//! Damage retreat, C# Sim/Ship.cs:8502-8506,9167-9200,9215-9307;
//! native Igc/shipIGC.cpp:1709-1798,1873-1943. C# policy: ordered BFS,
//! typed job snapshots and restoration, with a miner re-deciding after travel.
use super::{Goto, Support, chatter};
use crate::sim::{
    jobs_econ::{self, Job, LayGoal},
    motion::Vector,
    orders::slots::{self, Command, Reference, Slots},
    transit::Warp,
};

#[derive(Clone, Copy, Debug)]
pub struct Goal {
    pub sector: i16,
    pub position: Vector,
}
/// Ordered live facts. Stations require a resolved repair type; ships require
/// the *0x40* hull bit (IsRipcordTarget), not the 0x400 carrier bit. The host
/// supplies friendly/allied classification and excludes the deciding ship.
#[derive(Clone, Copy, Debug)]
pub struct Destination {
    pub reference: Reference,
    pub goal: Goal,
    pub friendly: bool,
    pub repair: bool,
}
/// FindRetreatRepairDestination. Caller reserves one scratch entry per sector;
/// reusing it makes the steady-state search allocation-free. Station wins ties;
/// sectors are visited breadth-first in warp registration order.
pub fn destination(
    own_sector: Option<i16>,
    position: Vector,
    land_on_carrier: bool,
    candidates: &[Destination],
    warps: &[Warp],
    scratch: &mut Vec<i16>,
) -> Option<Destination> {
    scratch.clear();
    scratch.push(own_sector?);
    let mut next = 0;
    while next < scratch.len() {
        let sector = scratch[next];
        next += 1;
        let mut best = None;
        let mut distance = f32::MAX;
        for ship in [false, true] {
            if ship && !land_on_carrier {
                continue;
            }
            for d in candidates {
                if d.goal.sector != sector
                    || !d.friendly
                    || !d.repair
                    || (d.reference.kind == slots::Type::Ship) != ship
                {
                    continue;
                }
                if !matches!(d.reference.kind, slots::Type::Station | slots::Type::Ship) {
                    continue;
                }
                let d2 = (d.goal.position - position).length_squared();
                if d2 < distance {
                    distance = d2;
                    best = Some(*d);
                }
            }
        }
        if best.is_some() {
            return best;
        }
        for warp in warps.iter().filter(|w| w.sector == sector) {
            if let Some(to) = warp.destination
                && !scratch.contains(&to)
            {
                scratch.push(to);
            }
        }
    }
    None
}
/// The fields of C# DroneOrder, not a duplicate equipment/world snapshot.
#[derive(Clone, Copy, Debug)]
pub struct Order {
    pub plan: Command,
    pub mine: Option<u64>,
    pub build: Option<u64>,
    pub layer: Option<u64>,
    pub goto: Option<Goto>,
    pub lay: Option<LayGoal>,
    pub attack: Option<u64>,
    pub defend: Option<u64>,
    pub pickup: Option<u64>,
}
#[derive(Clone, Debug)]
pub struct State {
    pub previous: Option<Order>,
    pub repair_ship: Option<u64>,
    pub interval: f32,
}
impl Default for State {
    fn default() -> Self {
        Self {
            previous: None,
            repair_ship: None,
            interval: 31.0,
        }
    }
}
impl State {
    /// Companion of H45 Slots::plan_changed (Ship.cs:8534-8548). Call on an
    /// ordinary NPC goal change, alongside its existing latch reset. The
    /// check interval survives; tick also discards a cancelled snapshot.
    pub fn plan_changed(&mut self) {
        self.previous = None;
        self.repair_ship = None;
    }
}
/// Live reads for UpdateDamageRetreat. The host resolves current build/lay
/// geometry (falling back to State.previous), and the old miner cluster from
/// previous.mine, previous.plan, previous.goto, in that order.
#[derive(Clone, Copy, Debug)]
pub struct Facts {
    pub parent: bool,
    pub building: bool,
    pub docked: bool,
    pub dead: bool,
    pub ripcording: bool,
    pub sector: Option<i16>,
    pub position: Vector,
    pub behaviour: i32,
    pub nanite_primary: bool,
    pub accepted_station: bool,
    pub shield: Option<f32>,
    pub build: Option<Goal>,
    pub local_repair: Option<Vector>,
    pub destination: Option<Destination>,
    pub old_miner_sector: Option<i16>,
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Action {
    None,
    Started,
    Restored,
    MinerRedecide,
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Chat {
    pub constructor: bool,
}
impl Chat {
    pub fn sound(self) -> i16 {
        if self.constructor {
            chatter::CONSTRUCTOR_RUNNING
        } else {
            chatter::TOO_MUCH_DAMAGE
        }
    }
    pub fn text(self) -> &'static str {
        if self.constructor {
            "Constructor heading for cover."
        } else {
            "Forget this. I have to go get repaired."
        }
    }
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Outcome {
    pub action: Action,
    pub chat: Option<Chat>,
}
fn attack(s: &mut Support, slots: &mut Slots, target: Option<u64>) {
    // Guarded AttackTarget property: the plan-change resets are suppressed.
    if s.attack == target {
        return;
    }
    s.attack = target;
    if slots.npc && matches!(slots.pilot, 2 | 11) {
        if s.command_target != target {
            slots.missile_lock = 0.0;
        }
        s.command_target = target;
    }
    if target.is_some() {
        s.attack_static = None;
        s.repair = None;
        s.repair_station = None;
    }
}
/// Call before flight planning. No plan-changed callback is invoked inside
/// this transaction: C# _changingRetreatPlan suppresses ALL those resets.
#[allow(clippy::too_many_arguments)]
pub fn tick(
    state: &mut State,
    s: &mut Support,
    slots: &mut Slots,
    job: &mut Job,
    f: Facts,
    now: f64,
    site: &mut impl slots::Site,
) -> Outcome {
    let mut out = Outcome {
        action: Action::None,
        chat: None,
    };
    // A new ordinary plan cancels the saved retreat (DronePlanChanged).
    if !slots.running_away {
        state.plan_changed();
    }
    if !slots.npc
        || slots.pilot >= 10
        || slots.pilot == 9
        || f.parent
        || f.building
        || f.docked
        || f.dead
        || (f.ripcording && !slots.running_away)
        || now < slots.time_ran_away + f64::from(state.interval)
    {
        return out;
    }
    let run = match slots.pilot {
        jobs_econ::BUILDER | jobs_econ::LAYER => {
            let mut run = slots.fraction < slots.fraction_last_order;
            if run && let Some(build) = f.build {
                run = f.local_repair.is_some_and(|repair| {
                    f.sector != Some(build.sector)
                        || (f.position - build.position).length_squared()
                            > (f.position - repair).length_squared()
                });
            }
            run
        }
        2 => {
            !f.nanite_primary
                && !f.accepted_station
                && (slots.fraction < slots.fraction_last_order || slots.running_away)
                && if f.behaviour & 0x20 != 0 {
                    slots.fraction < 0.6
                } else {
                    f.behaviour & 0x10 != 0 && slots.fraction < 0.3
                }
        }
        _ => {
            let safe = slots.fraction >= 0.95
                || (!slots.running_away
                    && slots.fraction >= slots.fraction_last_order
                    && slots.fraction > 0.5);
            !safe || f.shield.is_some_and(|shield| shield < 0.75)
        }
    };
    if run && !slots.running_away {
        let Some(destination) = f.destination else {
            return out;
        };
        state.previous = Some(Order {
            plan: slots.commands[slots::PLAN],
            mine: job.mining_target,
            build: job.builder_target,
            layer: job.layer_target,
            goto: s.goto,
            lay: job.lay,
            attack: s.attack,
            defend: s.defend,
            pickup: s.pickup,
        });
        job.departing = job.mining_target;
        job.mining_target = None;
        job.mining = None;
        job.is_mining = false;
        job.builder_target = None;
        job.layer_target = None;
        job.lay = None;
        s.goto = None;
        attack(s, slots, None);
        s.defend = None;
        s.pickup = None;
        let station =
            (destination.reference.kind == slots::Type::Station).then_some(destination.reference);
        state.repair_ship = (destination.reference.kind == slots::Type::Ship)
            .then_some(destination.reference.handle);
        slots.replace_target(slots::PLAN, station, site);
        slots.commands[slots::PLAN].id = slots::GOTO;
        job.plan = station.map(|r| r.handle);
        job.plan_command = slots::GOTO;
        job.goto = false;
        slots.fraction_last_order = slots.fraction;
        slots.running_away = true;
        slots.time_ran_away = now;
        state.interval = 10.0;
        job.running = true;
        out.action = Action::Started;
        out.chat = Some(Chat {
            constructor: slots.pilot == jobs_econ::BUILDER,
        });
    } else if !run && slots.running_away {
        slots.replace_target(slots::PLAN, None, site);
        slots.commands[slots::PLAN].id = slots::NONE;
        s.goto = None;
        let restore = state.previous.is_some()
            && !(slots.pilot == jobs_econ::MINER
                && f.old_miner_sector.is_some_and(|old| Some(old) != f.sector));
        out.action = Action::Restored;
        if let Some(previous) = state.previous.filter(|_| restore) {
            slots.replace_target(slots::PLAN, previous.plan.target, site);
            slots.commands[slots::PLAN].id = previous.plan.id;
            job.mining_target = previous.mine;
            job.builder_target = previous.build;
            job.layer_target = previous.layer;
            job.lay = previous.lay;
            s.goto = previous.goto;
            attack(s, slots, previous.attack);
            if s.defend != previous.defend {
                s.defend = previous.defend;
                if previous.defend.is_some() {
                    attack(s, slots, None);
                    s.accepted_attack = None;
                    s.interrupted_goto = None;
                    s.attack_static = None;
                    s.repair = None;
                    s.repair_station = None;
                }
            }
            s.pickup = previous.pickup;
        } else if slots.pilot == jobs_econ::MINER {
            // C# clears the economy's station-typed accepted pair, not the
            // independent AcceptedShipTarget model/wire slot (Ship.cs:9301).
            job.accepted = None;
            job.accepted_command = slots::NONE;
            out.action = Action::MinerRedecide;
        }
        job.plan = slots.commands[slots::PLAN].target.map(|r| r.handle);
        job.plan_command = slots.commands[slots::PLAN].id;
        job.goto = s.goto.is_some();
        slots.running_away = false;
        job.running = false;
        state.previous = None;
        state.repair_ship = None;
        slots.fraction_last_order = slots.fraction;
        slots.time_ran_away = now;
    }
    out
}
