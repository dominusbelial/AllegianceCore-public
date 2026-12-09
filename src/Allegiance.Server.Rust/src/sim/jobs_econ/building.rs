//! C# BuildingEffect/ConstructionPhase, Sector.cs:668-725,5901-6102;
//! native Igc/shipIGC.cpp:209-218,871-893,2262-2303,2810-2827 and
//! FedSrv/FedSrv.CPP:11373-11462. Envelope anchors in C# cite the native
//! buildingeffectigc.h (not present in this lane's partial native corpus).
use super::*;
use crate::sim::{
    motion::{Controls, Orientation},
    orders::{clamp, dot, max},
};
#[derive(Clone, Copy, Debug)]
pub struct StationType {
    pub id: i16,
    pub build_mask: i16,
    pub radius: f32,
    pub capabilities: i16,
}
#[derive(Clone, Copy, Debug)]
pub struct Phase {
    pub position: Vector,
    pub radius: f32,
    pub alpha: f32,
    pub inner: f32,
    pub outer: f32,
    pub expired: bool,
}
impl Phase {
    pub fn at(elapsed: f64, start: Vector, stop: Vector, rock: f32, station: f32) -> Self {
        let maximum = 1.1 * max(rock, station);
        let (position, radius, alpha, intensity, expired) = if elapsed >= 40.0 {
            (stop, station, 0.0, 0.0, true)
        } else if elapsed >= 30.0 {
            let f = ((elapsed - 30.0) / 10.0) as f32;
            (
                stop,
                station * f + maximum * (1.0 - f),
                1.0 - f,
                1.0 - f,
                false,
            )
        } else if elapsed >= 20.0 {
            (
                stop,
                maximum,
                0.5 + 0.5 * ((elapsed - 20.0) / 10.0) as f32,
                1.0,
                false,
            )
        } else if elapsed >= 10.0 {
            let f = ((elapsed - 10.0) / 10.0) as f32;
            (stop, maximum * f + rock * (1.0 - f), 0.5, 1.0, false)
        } else {
            let f = max(0.0, (elapsed / 10.0) as f32);
            (
                stop * f + start * (1.0 - f),
                rock * f + 1.0 - f,
                0.5,
                1.0,
                false,
            )
        };
        Self {
            position,
            radius,
            alpha,
            inner: intensity,
            outer: intensity,
            expired,
        }
    }
}
#[derive(Clone, Debug)]
pub struct Building {
    pub id: u64,
    pub rock: u64,
    pub builder: u64,
    pub side: i16,
    pub sector: i16,
    pub station_type: StationType,
    pub start: f64,
    pub completion: f64,
    pub scale: f64,
    pub position_start: Vector,
    pub position_stop: Vector,
    pub phase: Phase,
    pub completed: bool,
    pub terminated: bool,
}
impl Building {
    pub fn update(&mut self, now: f64, rock_radius: f32) {
        if self.terminated {
            return;
        }
        if now >= self.start + 40.0 / self.scale {
            self.terminated = true;
            return;
        }
        self.phase = Phase::at(
            (now - self.start) * self.scale,
            self.position_start,
            self.position_stop,
            rock_radius,
            self.station_type.radius,
        );
    }
}
impl Jobs {
    pub fn start_build(
        &mut self,
        world: &mut dock::World,
        ship: u64,
        rock: u64,
        now: f64,
        site: &mut impl Site,
    ) -> Option<u64> {
        let (s, j, r) = (world.ship(ship)?, self.job(ship)?, self.rock(rock)?);
        let t = j.build_type?;
        let side = s.side?;
        if s.dead()
            || !s.live
            || s.station.is_some()
            || j.building
            || s.sector != Some(r.sector)
            || !world.members(r.sector).contains(&ship)
            || !r.live
            || r.capabilities & t.build_mask == 0
            || self
                .effects
                .iter()
                .any(|e| e.rock == rock && !e.terminated && !e.completed)
        {
            return None;
        }
        let completion = now + 30.0 / self.time_scale;
        let start = completion - 30.0 / self.time_scale;
        let position_start = s.position
            + s.equipment.kinematics.orientation.forward()
                * (s.equipment.hull.length.value() * 0.5);
        let id = self.next_effect;
        let effect = Building {
            id,
            rock,
            builder: ship,
            side,
            sector: r.sector,
            station_type: t,
            start,
            completion,
            scale: self.time_scale,
            position_start,
            position_stop: r.position,
            phase: Phase {
                position: position_start,
                radius: 1.0,
                alpha: 0.5,
                inner: 1.0,
                outer: 1.0,
                expired: false,
            },
            completed: false,
            terminated: false,
        };
        // Reuse terminal slots; active order is represented by monotonically
        // increasing effect IDs, not physical slot order.
        self.next_effect += 1;
        if let Some(slot) = self.effects.iter_mut().find(|e| e.terminated) {
            *slot = effect;
        } else {
            self.effects.push(effect);
        }
        self.rock_mut(rock).unwrap().effect = Some(id);
        self.job_mut(ship).unwrap().building = true;
        site.event(
            self,
            world,
            Event::BuildStarted {
                ship,
                rock,
                effect: id,
            },
        );
        Some(id)
    }
    pub fn interrupt(&mut self, world: &mut dock::World, id: u64, site: &mut impl Site) {
        let Some(e) = self
            .effects
            .iter_mut()
            .find(|e| e.id == id && !e.terminated)
        else {
            return;
        };
        e.terminated = true;
        let (rock, ship) = (e.rock, e.builder);
        if let Some(r) = self.rock_mut(rock)
            && r.effect == Some(id)
        {
            r.effect = None;
        }
        if let Some(j) = self.job_mut(ship) {
            j.building = false;
        }
        site.event(
            self,
            world,
            Event::BuildInterrupted {
                ship,
                rock,
                effect: id,
            },
        );
    }
    pub fn asteroid_build_update(
        &mut self,
        world: &mut dock::World,
        rock: u64,
        now: f64,
        site: &mut impl Site,
    ) {
        let Some(id) = self.rock(rock).and_then(|r| r.effect) else {
            return;
        };
        let Some(e) = self.effects.iter().find(|e| e.id == id) else {
            return;
        };
        if !e.completed && !e.terminated && now >= e.completion {
            self.complete_build(world, id, now, site);
        }
    }
    pub fn effects_tick(
        &mut self,
        world: &mut dock::World,
        sector: i16,
        now: f64,
        scratch: &mut Scratch,
        site: &mut impl Site,
    ) {
        scratch.effects.clear();
        // C# fading envelopes update first, then a fresh active snapshot.
        scratch.effects.extend(
            self.effects
                .iter()
                .filter(|e| e.sector == sector && e.completed && !e.terminated)
                .map(|e| e.id),
        );
        scratch.effects.sort_unstable();
        for n in 0..scratch.effects.len() {
            let id = scratch.effects[n];
            let e = self.effects.iter_mut().find(|e| e.id == id).unwrap();
            let radius = self.rocks.iter().find(|r| r.id == e.rock).unwrap().radius;
            e.update(now, radius);
        }
        scratch.effects.clear();
        scratch.effects.extend(
            self.effects
                .iter()
                .filter(|e| e.sector == sector && !e.completed && !e.terminated)
                .map(|e| e.id),
        );
        scratch.effects.sort_unstable();
        for n in 0..scratch.effects.len() {
            let id = scratch.effects[n];
            let Some(e) = self.effects.iter().find(|e| e.id == id && !e.terminated) else {
                continue;
            };
            let valid = world.ship(e.builder).is_some_and(|s| {
                s.live
                    && !s.dead()
                    && s.sector == Some(sector)
                    && world.members(sector).contains(&s.id)
            }) && self.rock(e.rock).is_some_and(|r| r.live);
            if !valid {
                self.interrupt(world, id, site);
                continue;
            }
            let rock = e.rock;
            let radius = self.rock(rock).unwrap().radius;
            self.effects
                .iter_mut()
                .find(|e| e.id == id)
                .unwrap()
                .update(now, radius);
            self.asteroid_build_update(world, rock, now, site);
        }
    }
    fn complete_build(&mut self, world: &mut dock::World, id: u64, now: f64, site: &mut impl Site) {
        world.with_snapshot(|world| self.complete_build_inner(world, id, now, site));
    }
    fn complete_build_inner(
        &mut self,
        world: &mut dock::World,
        id: u64,
        now: f64,
        site: &mut impl Site,
    ) {
        let Some(e) = self
            .effects
            .iter()
            .find(|e| e.id == id && !e.completed && !e.terminated)
        else {
            return;
        };
        let (ship, rock, side, sector, requested) =
            (e.builder, e.rock, e.side, e.sector, e.station_type);
        if !world.ship(ship).is_some_and(|s| {
            s.live && !s.dead() && s.sector == Some(sector) && world.members(sector).contains(&ship)
        }) || !self.rock(rock).is_some_and(|r| r.live)
        {
            return;
        }
        self.effects
            .iter_mut()
            .find(|e| e.id == id)
            .unwrap()
            .completed = true;
        self.rock_mut(rock).unwrap().effect = None;
        let mission = world.ship(ship).unwrap().mission.unwrap_or(0);
        let slot = world.index(ship).unwrap();
        world.ships[slot].clear_loadout();
        site.event(self, world, Event::LoadoutCleared { ship });
        let s = &mut world.ships[slot];
        s.equipment.set_ammo(0);
        s.equipment.set_fuel(0.0);
        s.equipment.state_m = 0;
        s.fraction = 0.0;
        if let Some(j) = self.job_mut(ship) {
            j.building = false;
        }
        world.retire(ship);
        let t = site.station_type(requested, side);
        let station = self.next_station;
        self.next_station += 1;
        let r = self.rock(rock).unwrap();
        let mut orientation = Orientation::default();
        orientation.set(Vector([0.0, 0.0, 1.0]), Vector([0.0, 1.0, 0.0]));
        world.stations.push(dock::Station {
            id: station,
            mission,
            sector,
            side,
            position: r.position,
            orientation,
            radius: t.radius,
            capabilities: t.capabilities,
            shield: 0.0,
            dead: false,
            resolved: true,
            launch_position: 0,
            last_launch: f64::NEG_INFINITY,
        });
        let r = self.rock_mut(rock).unwrap();
        r.live = false;
        r.replacement = Some(station);
        site.station_created(self, world, station, rock, now);
        site.event(
            self,
            world,
            Event::BuildCompleted {
                ship,
                rock,
                station,
            },
        );
    }
    /// Collision start is called by H39 only for a drilling constructor whose
    /// contact is its planned rock (Igc/shipIGC.cpp:871-893).
    pub fn builder_contact(
        &mut self,
        world: &mut dock::World,
        ship: u64,
        rock: u64,
        now: f64,
        site: &mut impl Site,
    ) -> bool {
        if !self
            .job(ship)
            .is_some_and(|j| j.drilling && j.builder_target == Some(rock))
        {
            return false;
        }
        self.start_build(world, ship, rock, now, site).is_some()
    }
    pub fn try_start_parked(
        &mut self,
        world: &mut dock::World,
        ship: u64,
        now: f64,
        site: &mut impl Site,
    ) -> bool {
        let (Some(s), Some(j)) = (world.ship(ship), self.job(ship)) else {
            return false;
        };
        if !s.flying()
            || s.pilot_type != BUILDER
            || j.running
            || j.building
            || j.plan.is_some()
            || j.goto
        {
            return false;
        }
        let Some(r) = j.builder_target.and_then(|id| self.rock(id)) else {
            return false;
        };
        let radius = r.radius + s.radius() + 30.0;
        if r.axis.length_squared() > 0.25
            || (s.position - r.position).length_squared() >= radius * radius
            || s.equipment.kinematics.velocity.length_squared() >= 1.0
        {
            return false;
        }
        let rock = r.id;
        if self.start_build(world, ship, rock, now, site).is_none() {
            return false;
        }
        self.job_mut(ship).unwrap().builder_target = None;
        true
    }
    /// Apply after H45's plot. Native mode latches drilling on planner done;
    /// legacy C# additionally uses stopped/on-track/nose-aligned arrival.
    pub fn builder_controls(&mut self, world: &mut dock::World, ship: u64) {
        let (Some(s), Some(j)) = (world.ship(ship), self.job(ship)) else {
            return;
        };
        if !s.flying() || s.pilot_type != BUILDER {
            return;
        }
        if j.building {
            self.job_mut(ship).unwrap().drilling = false;
            world.ship_mut(ship).unwrap().equipment.inputs.controls = Controls {
                axes: [0.0, 0.0, 1.0],
                throttle: -0.8,
            };
            return;
        }
        let Some(r) = j.builder_target.and_then(|id| self.rock(id)) else {
            return;
        };
        if r.effect
            .and_then(|id| self.effects.iter().find(|e| e.id == id))
            .is_some_and(|e| e.builder != ship && !e.terminated)
        {
            let j = self.job_mut(ship).unwrap();
            j.drilling = false;
            j.builder_target = None;
            return;
        }
        if !j.drilling && (j.native || s.equipment.kinematics.velocity.length_squared() >= 1.0) {
            return;
        }
        let dp = s.position - r.position;
        let dot = dot(r.axis, dp);
        let distance2 = dp.length_squared();
        let offset2 = distance2 - dot * dot;
        let radius = s.radius() + r.radius + 25.0;
        if offset2 < 50.0 && distance2 < radius * radius {
            if !j.drilling {
                let facing = r.position - s.position;
                if dock::approach::cos_forward2(s.equipment.kinematics.orientation, facing)
                    <= 0.999 * 0.999
                {
                    let distance = facing.length();
                    if distance > 1e-3 {
                        let dir = facing / distance;
                        let forward = s.equipment.kinematics.orientation.forward();
                        let mut body = s
                            .equipment
                            .kinematics
                            .orientation
                            .times_inverse(forward.cross(dir));
                        if super::super::orders::dot(forward, dir) < 0.0
                            && body.length_squared() < 1e-4
                        {
                            body = Vector([0.0, 1.0, 0.0]);
                        }
                        world.ship_mut(ship).unwrap().equipment.inputs.controls = Controls {
                            axes: [
                                clamp(2.0 * body.0[1], -1.0, 1.0),
                                clamp(2.0 * -body.0[0], -1.0, 1.0),
                                0.0,
                            ],
                            throttle: -1.0,
                        };
                    }
                    return;
                }
            }
            self.job_mut(ship).unwrap().drilling = true;
            world.ship_mut(ship).unwrap().equipment.inputs.controls = Controls {
                axes: [0.0, 0.0, 1.0],
                throttle: 0.0,
            };
        } else {
            self.job_mut(ship).unwrap().drilling = false;
        }
    }
}
