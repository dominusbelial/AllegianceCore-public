//! Ship.OnUpdate legs: Server.Lifecycle.cs:953-1007 supplies the site;
//! Core/Sim/Ship.cs:9628-9802 supplies motion and part order. Native
//! Igc/shipIGC.cpp:295-363,2852-3054. No motion arithmetic is copied here.
use super::*;
use crate::{
    data::core_parts::{Equipment, F32, PartTail},
    sim::{
        equipment,
        motion::{Controls, HullStats},
    },
};

impl LiveWorld {
    #[allow(clippy::too_many_arguments)]
    pub fn insert_ship(
        &mut self,
        wire: i16,
        hull: i16,
        side: Option<i16>,
        sector: i16,
        position: Vector,
        now: f64,
        ga: Option<&[F32; 25]>,
    ) -> Result<u64, StartupError> {
        self.state.insert_ship(
            &mut self.stages,
            &mut self.transit,
            wire,
            hull,
            side,
            sector,
            position,
            now,
            ga,
        )
    }

    /// Retire stage membership and all derived histories together. Old opaque
    /// identities never resolve to a newly inserted actor with the same wire ID.
    pub fn retire_ship(&mut self, wire: i16) -> bool {
        let Some(index) = self.state.actors.iter().position(|a| a.wire_id == wire) else {
            return false;
        };
        self.state.retain_ai_target(index);
        let actor = self.state.actors.remove(index);
        if let Some(ship) = self.state.ships.ship(actor.identity) {
            self.state.retired_sources.insert(
                actor.identity,
                RetiredSource::from_ship(actor.wire_id, ship, actor.support.credit),
            );
        }
        self.stages.destroy(actor.handle);
        self.state.object_ids.release(actor.wire_id);
        self.state.server_ship_ids.release(actor.wire_id);
        self.state.jobs.retire_job(actor.identity);
        self.state.ships.retire(actor.identity);
        self.transit.retire(actor.identity);
        true
    }
}

impl State {
    #[allow(clippy::too_many_arguments)]
    pub(super) fn insert_ship(
        &mut self,
        mission: &mut stages::Mission,
        transit: &mut crate::sim::transit::Transit,
        wire: i16,
        hull: i16,
        side: Option<i16>,
        sector: i16,
        position: Vector,
        now: f64,
        ga: Option<&[F32; 25]>,
    ) -> Result<u64, StartupError> {
        if self.actor(wire).is_some() {
            return Err(StartupError("duplicate live ship wire ID".into()));
        }
        let si = mission
            .sectors
            .iter()
            .position(|s| s.id == sector)
            .ok_or_else(|| StartupError("live ship sector is absent from boot".into()))?;
        let hull = self
            .core
            .base
            .hulls
            .get(hull)
            .cloned()
            .ok_or_else(|| StartupError("live ship hull is absent from core".into()))?;
        let stats = HullStats::from_side(&hull, ga);
        let env = equipment::Env::new(&self.core.base.constants.float_constants, ga);
        let mut equipment = equipment::Ship::new(hull, env, now);
        equipment.inputs.controls = Controls {
            throttle: -1.0,
            ..Default::default()
        };
        let identity = self.allocate_identity();
        let mut model = stages::Model::new(wire, now);
        model.position = position;
        model.ship = Some(stages::ShipMotion {
            inputs: equipment.inputs_with(stats),
            kinematics: equipment.kinematics,
            afterburner: equipment.afterburner,
            fuel: equipment.fuel,
        });
        let handle = mission.insert(model, si);
        let model_order = self.allocate_model_order();
        self.model_tails
            .iter_mut()
            .find(|s| s.0 == sector)
            .unwrap()
            .1 = model_order;
        let health = fire::Health {
            fraction: 1.0,
            max_hp: equipment.hull.hit_points.value(),
            defense: equipment.hull.defense_type,
            shield: None,
            threat_to_station: equipment.hull.habm_capabilities.0 & 0x200 != 0,
            track: fire::DamageTrack::new(now, 8),
        };
        let mut ship = dock::Ship::new(identity, equipment);
        ship.mission = Some(self.key.incarnation);
        ship.side = side;
        ship.sector = Some(sector);
        ship.position = position;
        // Ship.cs:244-286; native shipIGC.cpp:1408, igc.h:96.
        ship.endurance = f64::from(self.core.base.constants.float_constants[31].value());
        self.ships.register(ship);
        self.object_ids.retain(wire);
        self.server_ship_ids.retain(wire);
        let visibility = self.visibility.len();
        self.visibility.push(SideVisibility::new(false));
        self.actors.push(Actor {
            wire_id: wire,
            name: String::new(),
            identity,
            handle,
            model_order,
            health,
            visibility,
            stats,
            weapon_scratch: fire::WeaponScratch::new(8),
            mounts: Vec::with_capacity(8),
            navigation: Default::default(),
            autopilot: false,
            warning: 0,
            last_mine_explosion: 0.0,
            killing_hit: Default::default(),
            treasure: Default::default(),
            support: support::SupportState {
                behaviour: 0x22,
                ..Default::default()
            },
        });
        let mut job = jobs_econ::Job::new(identity);
        job.capacity =
            self.core.base.constants.float_constants[7].value() * ga.map_or(1.0, |g| g[19].value());
        job.rate = ga.map_or(1.0, |g| g[17].value());
        job.value =
            self.core.base.constants.float_constants[8].value() * ga.map_or(1.0, |g| g[18].value());
        self.jobs.register(job);
        transit.register(crate::sim::transit::Flight::new(identity));
        transit.bind_identity(crate::sim::transit::AnchorKind::Ship, identity, wire);
        Ok(identity)
    }

    pub(super) fn prepare(&mut self, mission: &mut stages::Mission, sector: i16) {
        self.ships.mission_time = mission.last_update;
        for actor in &mut self.actors {
            let Some(ship) = self
                .ships
                .ship_mut(actor.identity)
                .filter(|s| s.sector == Some(sector))
            else {
                continue;
            };
            let ga = ship
                .side
                .and_then(|id| self.economy.side(id))
                .map(|s| s.ga.map(|v| F32(v.to_bits())));
            actor.stats = HullStats::from_side(&ship.equipment.hull, ga.as_ref());
            ship.equipment.env =
                equipment::Env::new(&self.core.base.constants.float_constants, ga.as_ref());
            actor.health.max_hp =
                ship.equipment.hull.hit_points.value() * ga.as_ref().map_or(1.0, |g| g[8].value());
            if let Some(job) = self.jobs.job_mut(actor.identity) {
                job.capacity = self.core.base.constants.float_constants[7].value()
                    * ga.as_ref().map_or(1.0, |g| g[19].value());
                job.rate = ga.as_ref().map_or(1.0, |g| g[17].value());
                job.value = self.core.base.constants.float_constants[8].value()
                    * ga.as_ref().map_or(1.0, |g| g[18].value());
            }
            let parent = ship.parent;
            let parent_docked = parent
                .and_then(|id| self.ships.ship(id))
                .is_some_and(|s| s.station.is_some());
            let ship = self.ships.ship(actor.identity).unwrap();
            let Some(model) = mission.model_mut(actor.handle) else {
                continue;
            };
            model.dead = ship.dead();
            model.docked = ship.station.is_some();
            model.parent = ship.parent.is_some();
            model.parent_docked = parent_docked;
            model.position = ship.position;
            model.oxygen_deadline = ship.deadline;
            if let Some(sm) = &mut model.ship {
                sm.inputs = ship.equipment.inputs_with(actor.stats);
                sm.kinematics = ship.equipment.kinematics;
                sm.afterburner = ship.equipment.afterburner;
                sm.fuel = ship.equipment.fuel;
            }
        }
    }

    pub(super) fn ship_phase(
        &mut self,
        mission: &mut stages::Mission,
        e: stages::Event,
        sector: &mut combat::Sector,
    ) {
        let Some(index) = self.actors.iter().position(|a| a.wire_id == e.object) else {
            return;
        };
        if e.stage == "weapons" {
            self.fire_weapons(mission, index, e, sector);
            return;
        }
        let actor = &mut self.actors[index];
        let Some(model) = mission.model_mut(actor.handle) else {
            return;
        };
        let Some(ship) = self.ships.ship_mut(actor.identity) else {
            return;
        };
        let eq = &mut ship.equipment;
        let dt = e.delta as f32;
        match e.stage {
            "energy" => {
                // ExecuteMove's prediction and the fuel pass share one
                // afterburner runtime. Adopt before recharge/mounts/cloak.
                if let Some(sm) = &model.ship {
                    eq.kinematics = sm.kinematics;
                    if let (Some(predicted), Some(actual)) = (sm.afterburner, &mut eq.afterburner) {
                        actual.power = predicted.power;
                        actual.active = predicted.active;
                    }
                }
                ship.position = model.position;
                eq.recharge_energy(dt);
            }
            "mounts" => eq.advance_flight_mounts(dt),
            "cloak" => eq.update_cloak(dt),
            "shield" => eq.update_shield(dt),
            "afterburner" => {
                eq.update_afterburner(dt, true);
                if let Some(sm) = &mut model.ship {
                    sm.afterburner = eq.afterburner;
                    sm.fuel = eq.fuel;
                }
            }
            _ => {}
        }
        actor.health.shield = ready_shield(&self.core, eq);
    }

    pub(super) fn finish_models(&mut self, mission: &stages::Mission, sector: i16, _now: f64) {
        for actor in &self.actors {
            let Some(ship) = self
                .ships
                .ship_mut(actor.identity)
                .filter(|s| s.sector == Some(sector))
            else {
                continue;
            };
            let Some(model) = mission.model(actor.handle) else {
                continue;
            };
            ship.position = model.position;
            if let Some(sm) = &model.ship {
                ship.equipment.kinematics = sm.kinematics;
                if model.docked || model.parent_docked {
                    // C# Ship.cs:9636-9644 clears held flight input in hangar.
                    ship.equipment.inputs.controls = sm.inputs.controls;
                    ship.equipment.state_m = 0;
                }
            }
            // Model.Update stamps even docked/parent bodies after OnUpdate.
            ship.equipment.last_update = model.last_update;
        }
    }
    pub(super) fn publish(
        &mut self,
        mission: &mut stages::Mission,
        sector: i16,
        transit: &mut crate::sim::transit::Transit,
    ) {
        for actor in &mut self.actors {
            let Some(ship) = self.ships.ship(actor.identity) else {
                // C# Sector.cs:5951-5959 consumes the ship before registering
                // the station. Old projectile.Launcher references still denote
                // that object (Ship.cs:1132-1144,9004-9008), not a reused wire ID.
                if !self.retired_sources.contains_key(&actor.identity) {
                    if let Some(ship) = self.ships.ships.iter().find(|s| s.id == actor.identity) {
                        self.retired_sources.insert(
                            actor.identity,
                            RetiredSource::from_ship(actor.wire_id, ship, actor.support.credit),
                        );
                    }
                    self.object_ids.release(actor.wire_id);
                    self.server_ship_ids.release(actor.wire_id);
                }
                mission.destroy(actor.handle);
                transit.retire(actor.identity);
                self.jobs.retire_job(actor.identity);
                continue;
            };
            let target = ship
                .sector
                .and_then(|sector| mission.sectors.iter().position(|s| s.id == sector));
            if let Some(from) = mission.model(actor.handle).and_then(|m| m.sector)
                && let Some(to) = target
                && from != to
            {
                mission.transfer(from, to, actor.handle);
                actor.model_order = self.next_model_order;
                self.next_model_order = self
                    .next_model_order
                    .checked_add(1)
                    .expect("model registration order exhausted");
                self.model_tails
                    .iter_mut()
                    .find(|s| s.0 == ship.sector.unwrap())
                    .unwrap()
                    .1 = actor.model_order;
                mission.model_mut(actor.handle).unwrap().last_update = ship.equipment.last_update;
            }
            if ship.sector != Some(sector) && target.is_none() {
                continue;
            }
            if let Some(model) = mission.model_mut(actor.handle) {
                model.position = ship.position;
                model.dead = ship.dead();
                model.docked = ship.station.is_some();
                if let Some(sm) = &mut model.ship {
                    sm.kinematics = ship.equipment.kinematics;
                }
            }
        }
        self.actors
            .retain(|a| self.ships.ship(a.identity).is_some());
    }
}

pub(super) fn ready_shield(core: &StaticCore, eq: &equipment::Ship) -> Option<fire::Shield> {
    let part = eq.parts.iter().find(|p| {
        p.equipment == Equipment::Shield && p.mount_id == 0 && p.mounted_fraction >= 1.0
    })?;
    let ty = part.shield_type?;
    let PartTail::Shield(data) = &core.base.parts.get(part.part_id)?.type_ else {
        return None;
    };
    Some(fire::Shield {
        max_strength: ty.max_strength * eq.env.ga[1],
        defense: data.defense_type,
    })
}
impl State {
    pub(super) fn synchronize_model_clock(
        &mut self,
        mission: &stages::Mission,
        id: u64,
        handle: Handle,
    ) {
        // Model.Update stamps after each body, before the next model observes
        // its state time. C# Model.cs:119-125; Sector.cs:1083-1092.
        if let Some(ship) = self.ships.ship_mut(id)
            && let Some(model) = mission.model(handle)
        {
            ship.equipment.last_update = model.last_update;
        }
    }
    pub(super) fn adopt_predictions(&mut self, mission: &stages::Mission, sector: i16) {
        // Native global Execute precedes ALL model bodies (Sector.cs:1069-1075).
        for actor in &self.actors {
            if let Some(ship) = self
                .ships
                .ship_mut(actor.identity)
                .filter(|s| s.sector == Some(sector))
                && let Some(model) = mission.model(actor.handle).and_then(|m| m.ship.as_ref())
            {
                ship.equipment.kinematics = model.kinematics;
                if let (Some(predicted), Some(actual)) =
                    (model.afterburner, &mut ship.equipment.afterburner)
                {
                    actual.power = predicted.power;
                    actual.active = predicted.active;
                }
            }
        }
    }
}
