//! H46B repair orders and credit over canonical H43 ships. C# Ship.cs:
//! 8210-8294,5553-5568; Ship.TickOrder.cs:129-141. Native shipIGC.cpp:
//! 2608-2678,1257-1266. Navigation and weapon/damage arithmetic stay in
//! H45/H41; the support owner supplies the post-navigation repair controls.
use super::*;
use crate::sim::{
    jobs_support::{Support, repair},
    orders::{
        legacy, native, navigation,
        slots::{Reference, Slots, Type},
    },
};

#[derive(Default)]
pub struct SupportState {
    pub job: Support,
    pub slots: Slots,
    pub credit: repair::Credit,
    pub behaviour: i32,
    pub(super) dodge: Vec<native::Obstacle>,
}
impl LiveWorld {
    /// NPC typed order; H56 ingress is still uncomposed. Targets
    /// are resolved to incarnation identities once; wire reuse cannot retarget it.
    pub fn set_repair_order(&mut self, wire: i16, target: Option<(bool, i16)>) -> bool {
        let Some(index) = self.state.actors.iter().position(|a| a.wire_id == wire) else {
            return false;
        };
        let Some(ship) = self.state.ships.ship(self.state.actors[index].identity) else {
            return false;
        };
        if !matches!(ship.pilot_type, 2 | 7) {
            return false;
        }
        let order =
            match target {
                None => None,
                Some((false, wire)) => {
                    let Some(actor) = self.state.actor(wire) else {
                        return false;
                    };
                    Some(repair::Order::Ship(Reference {
                        handle: actor.identity,
                        kind: Type::Ship,
                        wire_id: wire,
                    }))
                }
                Some((true, wire)) => {
                    let Some(station) = self.state.static_models.iter().find(|s| {
                        s.live && s.kind == sight::StaticKind::Station && s.wire_id == wire
                    }) else {
                        return false;
                    };
                    Some(repair::Order::Station(Reference {
                        handle: station.identity,
                        kind: Type::Station,
                        wire_id: wire,
                    }))
                }
            };
        let actor = &mut self.state.actors[index];
        actor.support.slots.npc = true;
        actor.support.slots.pilot = ship.pilot_type;
        actor.support.slots.fraction = ship.fraction;
        actor.support.slots.last_update = ship.equipment.last_update;
        actor.support.slots.autopilot = true;
        repair::set_order(
            &mut actor.support.job,
            &mut actor.support.slots,
            order,
            &mut (),
        );
        // The H46a goals are the remaining host-owned setter writes (:8219).
        if let Some(job) = self.state.jobs.job_mut(actor.identity) {
            job.mining_target = None;
            job.layer_target = None;
            job.builder_target = None;
            job.lay = None;
            job.plan = None;
            job.plan_command = -1;
            job.accepted = None;
            job.accepted_command = -1;
            job.goto = false;
        }
        true
    }
}
impl State {
    pub(super) fn repair_goal(&self, index: usize) -> Option<native::Target> {
        let support = &self.actors[index].support.job;
        if let Some(id) = support.repair {
            let ship = self.ships.ship(id)?;
            let actor = self.actors.iter().find(|a| a.identity == id)?;
            Some(native::Target {
                key: (native::Kind::Ship as i32 + 1) * 65536 + i32::from(actor.wire_id as u16),
                cluster: ship.sector?,
                kind: native::Kind::Ship,
                position: ship.position,
                velocity: ship.equipment.kinematics.velocity,
                radius: ship.radius(),
                present: true,
                ..Default::default()
            })
        } else {
            let id = support.repair_station?;
            let station = self.static_models.iter().find(|s| s.identity == id)?;
            Some(native::Target {
                key: (native::Kind::Station as i32 + 1) * 65536 + i32::from(station.wire_id as u16),
                cluster: station.sector,
                kind: native::Kind::Station,
                position: station.position,
                radius: station.radius,
                present: station.live,
                ..Default::default()
            })
        }
    }
    pub(super) fn repair_plot(&mut self, index: usize, event: stages::Event) {
        let actor = &self.actors[index];
        if !actor.support.job.has_repair_order() {
            return;
        }
        let Some(ship) = self.ships.ship(actor.identity) else {
            return;
        };
        if !matches!(ship.pilot_type, 2 | 7) {
            return;
        }
        let ga = ship
            .side
            .and_then(|id| self.economy.side(id))
            .map_or([1.0; 25], |s| s.ga);
        let mover = navigation::mover(ship, [ga[1], ga[0], ga[2], ga[3]]);
        let weapon = ship
            .equipment
            .parts
            .iter()
            .find(|p| p.mount_id == 0 && p.weapon.is_some())
            .and_then(|p| self.core.base.parts.get(p.part_id))
            .and_then(|part| {
                let crate::data::core_parts::PartTail::Weapon(weapon) = &part.type_ else {
                    return None;
                };
                let projectile = self.core.projectiles.get(weapon.projectile_type_id)?;
                Some(repair::Weapon {
                    power: projectile.power.value(),
                    speed: projectile.speed.value(),
                    lifespan: projectile.lifespan.value()
                        * if weapon.c_ammo_per_shot == 0 {
                            ga[15]
                        } else {
                            1.0
                        },
                    ammo: weapon.c_ammo_per_shot != 0,
                    speed_ammo: ga[14],
                    absolute: projectile.absolute_f,
                })
            });
        let target = if let Some(id) = actor.support.job.repair {
            self.ships
                .ship(id)
                .map(|s| repair::Target {
                    station: false,
                    dead: s.dead(),
                    docked: s.station.is_some(),
                    sector: s.sector,
                    friendly: ship.side.is_some() && s.side == ship.side,
                    live: s.live,
                    present: true,
                    position: s.position,
                    velocity: s.equipment.kinematics.velocity,
                    radius: s.radius(),
                    fraction: s.fraction,
                })
                .or(Some(repair::Target {
                    station: false,
                    dead: true,
                    docked: false,
                    sector: None,
                    friendly: false,
                    live: false,
                    present: false,
                    position: Vector::ZERO,
                    velocity: Vector::ZERO,
                    radius: 0.0,
                    fraction: 0.0,
                }))
        } else {
            actor
                .support
                .job
                .repair_station
                .and_then(|id| self.static_models.iter().find(|s| s.identity == id))
                .map(|s| repair::Target {
                    station: true,
                    dead: !s.live,
                    docked: false,
                    sector: Some(s.sector),
                    friendly: ship.side.is_some() && ship.side == s.side,
                    live: s.live,
                    present: s.live && s.sector == event.sector,
                    position: s.position,
                    velocity: Vector::ZERO,
                    radius: s.radius,
                    fraction: 1.0,
                })
        };
        let input = repair::Input {
            controls: ship.equipment.inputs.controls,
            state: ship.equipment.state_m,
            dt: event.delta as f32,
            dodged: false,
            mine_launcher: false,
            mine_threat: false,
            dead: ship.dead(),
            own_docked: ship.station.is_some(),
            parent: ship.parent.is_some(),
        };
        let identity = actor.identity;
        let side = ship.side;
        let scratch = &mut self.actors[index].support.dodge;
        scratch.clear();
        for &id in self.ships.members(event.sector) {
            if id == identity {
                continue;
            }
            if let Some(ship) = self.ships.ship(id) {
                scratch.push(native::Obstacle {
                    key: 0,
                    kind: native::Kind::Ship,
                    position: ship.position,
                    velocity: ship.equipment.kinematics.velocity,
                    radius: ship.radius(),
                    ignore: side.is_none() || ship.side != side,
                });
            }
        }
        for kind in [sight::StaticKind::Rock, sight::StaticKind::Station] {
            for body in self
                .static_models
                .iter()
                .filter(|s| s.live && s.sector == event.sector && s.kind == kind)
            {
                scratch.push(native::Obstacle {
                    key: 0,
                    kind: if kind == sight::StaticKind::Rock {
                        native::Kind::Asteroid
                    } else {
                        native::Kind::Station
                    },
                    position: body.position,
                    velocity: Vector::ZERO,
                    radius: body.radius,
                    ignore: false,
                });
            }
        }
        let input = repair::Input {
            dodged: legacy::dodge_goal(&mover, scratch).is_some(),
            ..input
        };
        let support = &mut self.actors[index].support;
        let output = repair::plot_repair(
            &mut support.job,
            &mut support.slots,
            &mut (),
            &mover,
            Some(event.sector),
            support.behaviour,
            weapon,
            target,
            input,
        );
        let ship = self.ships.ship_mut(identity).unwrap();
        ship.equipment.inputs.controls = output.controls;
        ship.equipment.state_m = output.state;
    }
}
