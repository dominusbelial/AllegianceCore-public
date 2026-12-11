//! H46B repair orders and credit over canonical H43 ships. C# Ship.cs:
//! 8210-8294,5553-5568; Ship.TickOrder.cs:129-141. Native shipIGC.cpp:
//! 2608-2678,1257-1266. Navigation and weapon/damage arithmetic stay in
//! H45/H41; the support owner supplies the post-navigation repair controls.
use super::*;
use crate::sim::{
    jobs_support::{Support, carrier, repair, resupply},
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
    pub combat: crate::sim::orders::combat::Combat,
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
    /// The plan slot's goto target as a travel goal (`SetCommand(c_cmdPlan,
    /// pstation, c_cidGoto)`, clintlib.cpp:3711-3712) — the resupply trip's
    /// destination the shared H45 steer law flies to.
    pub(super) fn plan_goal(&self, index: usize) -> Option<native::Target> {
        let actor = &self.actors[index];
        let plan = actor.support.slots.commands[crate::sim::orders::slots::PLAN];
        let target = plan.target?;
        if plan.id != crate::sim::orders::slots::GOTO {
            return None;
        }
        if target.kind == Type::Station {
            let station = self
                .static_models
                .iter()
                .find(|s| s.identity == target.handle)?;
            return Some(native::Target {
                key: (native::Kind::Station as i32 + 1) * 65536 + i32::from(station.wire_id as u16),
                cluster: station.sector,
                kind: native::Kind::Station,
                position: station.position,
                radius: station.radius,
                velocity: Vector::ZERO,
                present: station.live,
                ..Default::default()
            });
        }
        let ship = self.ships.ship(target.handle)?;
        Some(native::Target {
            key: (native::Kind::Ship as i32 + 1) * 65536 + i32::from(target.wire_id as u16),
            cluster: ship.sector?,
            kind: native::Kind::Ship,
            position: ship.position,
            velocity: ship.equipment.kinematics.velocity,
            radius: ship.radius(),
            present: true,
            ..Default::default()
        })
    }
    pub(super) fn repair_plot(&mut self, index: usize, event: stages::Event) {
        let actor = &self.actors[index];
        if !actor.support.job.has_repair_order() {
            return;
        }
        // Ship.TickOrder.cs:136-141: a getting-ammo wingman is on its resupply
        // goto and skips this plot (native shipIGC.cpp:2752-2762).
        if actor.support.slots.getting_ammo {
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
                    // C# Ship.IsFriendlySide (shipIGC.cpp:1223-1224): own side
                    // or an ally — the same `AreSidesFriendly` rule the sweep uses.
                    friendly: sides_friendly(&self.sides, &self.allied_pairs, ship.side, s.side),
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
                    friendly: sides_friendly(&self.sides, &self.allied_pairs, ship.side, s.side),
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
    /// `Ship.TryStartAmmoResupply`'s target scan (`Ship.cs:8594-8651`,
    /// `FindResupplyTarget` :8666-8698) over the live sector: friendly
    /// c_sabmReload stations, land-on-carrier hulls' same-side carriers, and
    /// the host's cross-cluster reload-station fallback.
    fn resupply_facts(
        &self,
        index: usize,
        sector: i16,
        position: Vector,
    ) -> Option<(
        Vec<resupply::StationFact>,
        Vec<resupply::CarrierFact>,
        Option<Reference>,
    )> {
        let actor = &self.actors[index];
        let ship = self.ships.ship(actor.identity)?;
        let side = ship.side;
        let stations: Vec<resupply::StationFact> = self
            .ships
            .stations
            .iter()
            .filter(|s| s.sector == sector && !s.dead && s.resolved)
            .filter(|s| sides_friendly(&self.sides, &self.allied_pairs, side, Some(s.side)))
            .filter(|s| s.capabilities & carrier::SABM_RELOAD != 0)
            .filter_map(|s| {
                Some(resupply::StationFact {
                    reference: Reference {
                        handle: s.id,
                        kind: Type::Station,
                        wire_id: self
                            .static_models
                            .iter()
                            .find(|m| m.identity == s.id)?
                            .wire_id,
                    },
                    friendly: true,
                    reload: true,
                    position: s.position,
                })
            })
            .collect();
        let carriers: Vec<resupply::CarrierFact> = self
            .ships
            .members(sector)
            .iter()
            .filter_map(|&id| self.ships.ship(id))
            .filter(|s| s.id != actor.identity && s.live && s.side == side)
            .filter(|s| s.equipment.hull.habm_capabilities.0 & carrier::HABM_CARRIER != 0)
            .map(|s| resupply::CarrierFact {
                handle: s.id,
                same_side: true,
                dead: s.dead(),
                carrier: true,
                position: s.position,
            })
            .collect();
        // FindNearestFriendlyStationAnyCluster(c_sabmReload) (Ship.cs:8697):
        // the host's cross-cluster fallback for the station leg.
        let fallback = self
            .ships
            .stations
            .iter()
            .filter(|s| !s.dead && s.resolved && s.capabilities & carrier::SABM_RELOAD != 0)
            .filter(|s| sides_friendly(&self.sides, &self.allied_pairs, side, Some(s.side)))
            .min_by(|a, b| {
                (a.position - position)
                    .length_squared()
                    .total_cmp(&(b.position - position).length_squared())
            })
            .and_then(|s| {
                Some(Reference {
                    handle: s.id,
                    kind: Type::Station,
                    wire_id: self
                        .static_models
                        .iter()
                        .find(|m| m.identity == s.id)?
                        .wire_id,
                })
            });
        Some((stations, carriers, fallback))
    }
    /// The host's resupply trigger (Ship.cs:4015, the launcher reload failure):
    /// `TryStartAmmoResupply` over the live sector, the graph's command entry.
    pub(super) fn resupply_start(&mut self, wire: i16, _now: f64) -> bool {
        let Some(index) = self.actors.iter().position(|a| a.wire_id == wire) else {
            return false;
        };
        let Some(ship) = self.ships.ship(self.actors[index].identity) else {
            return false;
        };
        let Some(sector) = ship.sector else {
            return false;
        };
        let position = ship.position;
        let pilot = ship.pilot_type;
        let dead = ship.dead();
        let docked = ship.station.is_some();
        let parent = ship.parent.is_some();
        let land = ship.equipment.hull.habm_capabilities.0 & carrier::HABM_LAND_ON_CARRIER != 0;
        let fraction = ship.fraction;
        let last_update = ship.equipment.last_update;
        let (stations, carriers, fallback) = self.resupply_facts(index, sector, position).unwrap();
        let gate = self.npc_resupply;
        let actor = &mut self.actors[index];
        actor.support.slots.npc = pilot < 10;
        actor.support.slots.pilot = pilot;
        actor.support.slots.fraction = fraction;
        actor.support.slots.last_update = last_update;
        let own = actor.identity;
        let started = resupply::try_start(
            &mut actor.support.job,
            &mut actor.support.slots,
            resupply::Facts {
                gate,
                npc: pilot < 10,
                pilot,
                dead,
                docked,
                parent,
                land_on_carrier: land,
                own,
                position,
                stations: &stations,
                carriers: &carriers,
                fallback,
            },
            &mut (),
        );
        !matches!(started, resupply::Started::None)
    }
    /// `Ship.TickOrder.cs:59-74` — the pre-plot getting-ammo clear, run before
    /// this tick's plot as C# does (Ship.PreplotMoveCore).
    pub(super) fn resupply_preplot(&mut self, index: usize) {
        let actor = &self.actors[index];
        if !actor.support.slots.getting_ammo {
            return;
        }
        let Some(ship) = self.ships.ship(actor.identity) else {
            return;
        };
        let health = actor
            .support
            .job
            .ammo_carrier
            .and_then(|id| self.ships.ship(id))
            .map(|c| resupply::CarrierHealth {
                dead: c.dead(),
                gone: c.station.is_some() || c.sector.is_none(),
                side_changed: c.side != ship.side,
            });
        let ammo = f32::from(ship.equipment.ammo);
        let parent = ship.parent.is_some();
        let docked = ship.station.is_some();
        if docked {
            // Docked ships returned at the top of OnUpdate: the latch survives
            // a docked mid-resupply (Ship.TickOrder.cs:53-58).
            return;
        }
        let actor = &mut self.actors[index];
        resupply::preplot_clear(
            &mut actor.support.job,
            &mut actor.support.slots,
            ammo,
            parent,
            false,
            health,
            &mut (),
        );
    }
    /// shipIGC.cpp:2752-2754,2830-2833 — the resupply goto's afterburner bit.
    pub(super) fn resupply_afterburner(&mut self, index: usize) {
        let actor = &self.actors[index];
        let ammo = actor.support.slots.getting_ammo;
        let Some(ship) = self.ships.ship_mut(actor.identity) else {
            return;
        };
        ship.equipment.state_m = resupply::resupply_afterburner(
            ammo,
            ship.equipment.inputs.controls.throttle,
            ship.equipment.state_m,
        );
    }
}
