//! Native FedSrv.CPP:7717-7723,13319-13504; shipIGC.cpp:3775-3930.
//! C# tier omissions, peer enumeration, countdown clamp and deferred queues
//! remain explicit policies. Eligibility inputs resolve through existing owners.
use super::*;
use crate::sim::dock::{Ship, Station};
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum AnchorKind {
    Ship,
    Station,
    Probe,
}
impl AnchorKind {
    pub fn object_type(self) -> i16 {
        match self {
            Self::Ship => 0,
            Self::Station => 1,
            Self::Probe => 4,
        }
    }
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Anchor {
    pub kind: AnchorKind,
    pub id: u64,
    pub wire_id: i16,
    pub sector: i16,
}
#[derive(Clone, Copy, Debug)]
pub struct Probe {
    pub id: u64,
    pub sector: i16,
    pub side: Option<i16>,
    pub position: Vector,
    pub radius: f32,
    pub deploy: f64,
    pub expire: f64,
    pub delay: f32,
    pub live: bool,
}
impl Probe {
    pub fn can_ripcord(self, now: f64, speed: f32) -> bool {
        self.delay >= 0.0
            && now - self.deploy >= self.delay as f64
            && now + (speed + 1.0) as f64 <= self.expire
    }
}
impl Transit {
    fn friendly(&self, a: Option<i16>, b: Option<i16>, site: &impl Site) -> bool {
        a.is_some()
            && b.is_some()
            && (a == b || (self.allow_allied && site.friendly(a.unwrap(), b.unwrap())))
    }
    fn selection_friendly(&self, a: Option<i16>, b: Option<i16>, site: &impl Site) -> bool {
        a.is_some()
            && b.is_some()
            && (a == b || (self.allow_allied && site.allied(a.unwrap(), b.unwrap())))
    }
    pub fn ripcord_speed(&self, world: &World, id: u64) -> Option<f32> {
        let s = world.ship(id)?;
        Some(s.equipment.hull.ripcord_speed.value() / self.flight(id)?.ripcord_factor)
    }
    /// Native `GetRipcordDebt()` (`Igc/shipIGC.h:1852-1855`), derived from the
    /// live ripcord models: `SetRipcordModel` adds the ripper's `RipcordCost` to
    /// a ship anchor and removes it again when the anchor is swapped or cleared
    /// (`Igc/shipIGC.h:1836-1849`), so the counter equals the sum of the costs of
    /// every ship currently anchored to the candidate. Deriving it keeps the
    /// quantity exact across hull changes, where the native counter keeps a stale
    /// cost until the clear subtracts the new one.
    fn ripcord_debt(&self, world: &World, target: u64) -> f32 {
        let mut debt = 0.0;
        for s in &world.ships {
            let anchor = self.flight(s.id).and_then(|f| f.ripcord);
            if anchor.is_some_and(|a| a.kind == AnchorKind::Ship && a.id == target) {
                debt += s.equipment.hull.ripcord_cost.value();
            }
        }
        debt
    }
    /// Original FindRipcordModel order: command probe, station (nearest), player
    /// probe, mission ship (lowest ripcord debt). Command-target ship priority is
    /// deliberately absent in C#.
    pub fn find_anchor(
        &self,
        world: &World,
        id: u64,
        target: i16,
        site: &impl Site,
    ) -> Option<Anchor> {
        let s = world.ship(id)?;
        let f = self.flight(id)?;
        let speed = self.ripcord_speed(world, id)?;
        let now = world.mission_time;
        let goal = f.goal.filter(|g| g.0 == target).map(|g| g.1);
        let valid = |p: &Probe| {
            p.live
                && p.sector == target
                && self.selection_friendly(s.side, p.side, site)
                && p.can_ripcord(now, speed)
        };
        if let Some(p) = f
            .command_probe
            .and_then(|id| self.probes.iter().find(|p| p.id == id))
            .filter(|p| valid(p))
        {
            return Some(Anchor {
                kind: AnchorKind::Probe,
                id: p.id,
                wire_id: self.object_id(AnchorKind::Probe, p.id),
                sector: target,
            });
        }
        // Native FindTarget picks the NEAREST friendly c_sabmRipcord station
        // (`Igc/shipIGC.cpp:3835-3838`): `c_ttNearest` is present with a goal and
        // added by FindTarget itself otherwise (`Igc/common.cpp:492-493`), and the
        // origin is the goal position or else the searching ship's own position
        // (`Igc/common.cpp:534-541`). The winner is the smallest squared distance
        // under a strict `<` scan, so an exact tie keeps the first in list order
        // (`Igc/common.cpp:585-588,622-630`).
        let origin = goal.unwrap_or(s.position);
        let mut station: Option<&Station> = None;
        let mut distance = f32::MAX;
        for st in &world.stations {
            if st.sector != target
                || st.capabilities & 8 == 0
                || !self.selection_friendly(s.side, Some(st.side), site)
            {
                continue;
            }
            let d = (st.position - origin).length_squared();
            if station.is_none() || d < distance {
                station = Some(st);
                distance = d;
            }
        }
        if let Some(st) = station {
            return Some(Anchor {
                kind: AnchorKind::Station,
                id: st.id,
                wire_id: self.object_id(AnchorKind::Station, st.id),
                sector: st.sector,
            });
        }
        if s.pilot_type >= 10 {
            let mut best: Option<&Probe> = None;
            let mut distance = f64::MAX;
            for p in self.probes.iter().filter(|p| valid(p)) {
                if let Some(goal) = goal {
                    let d = (p.position - goal).length_squared() as f64;
                    if best.is_none() || d < distance {
                        best = Some(p);
                        distance = d;
                    }
                } else if best.is_none_or(|b| p.deploy > b.deploy) {
                    best = Some(p);
                }
            }
            if let Some(p) = best {
                return Some(Anchor {
                    kind: AnchorKind::Probe,
                    id: p.id,
                    wire_id: self.object_id(AnchorKind::Probe, p.id),
                    sector: target,
                });
            }
        }
        // Native's candidate list (`Igc/shipIGC.cpp:3724-3770`) is every mission
        // ship except `GetSourceShip()` (self, or the parent of a turret/passenger,
        // `Igc/shipIGC.h:1481-1484`), on the friendly side, whose base hull can host
        // the ripcord, in the searched cluster (`Igc/shipIGC.cpp:3905`). The mission
        // ship order is the world's registration order; the port's `peers` list is a
        // connection concept native lacks and dropped every NPC hull.
        // The pick is the LOWEST ripcord debt, tie-broken by squared distance to the
        // goal (`Igc/shipIGC.cpp:3898-3930`).
        let mask = if s.has(0x2000) { 0x1040 } else { 0x40 };
        let mut best: Option<&Ship> = None;
        let mut debt_min = f32::MAX;
        let mut distance = f32::MAX;
        for p in world.ships.iter().filter(|p| p.live) {
            if p.id == id
                || s.parent == Some(p.id)
                || p.sector != Some(target)
                || !self.selection_friendly(s.side, p.side, site)
                || !p.has(mask)
            {
                continue;
            }
            let debt = self.ripcord_debt(world, p.id);
            let d = goal.map_or(f32::MAX, |g| (p.position - g).length_squared());
            let better = match goal {
                Some(_) => debt < debt_min || (debt == debt_min && d < distance),
                None => debt < debt_min,
            };
            if better {
                debt_min = debt;
                distance = d;
                best = Some(p);
            }
        }
        if let Some(p) = best {
            return Some(Anchor {
                kind: AnchorKind::Ship,
                id: p.id,
                wire_id: self.object_id(AnchorKind::Ship, p.id),
                sector: target,
            });
        }
        None
    }
    /// FM_C_RIPCORD_REQUEST's original gates, including flag cancellation guard.
    pub fn request(
        &mut self,
        world: &mut World,
        id: u64,
        target: Option<i16>,
        site: &mut impl Site,
    ) -> bool {
        let Some(s) = world.ship(id) else {
            return false;
        };
        let reason = if s.mission.is_none() {
            Some(Denial::NoMission)
        } else if !self.started {
            Some(Denial::NotStarted)
        } else if s.side.is_none_or(|s| s < 0) {
            Some(Denial::NoSide)
        } else if s.parent.is_some() {
            Some(Denial::Boarded)
        } else if s.sector.is_none() {
            Some(Denial::NoSector)
        } else if s.station.is_some() {
            Some(Denial::Docked)
        } else if self.flight(id).is_some_and(|s| s.flag) {
            Some(Denial::Flag)
        } else if s.has(0x20) {
            Some(Denial::NoRipcord)
        } else {
            None
        };
        if let Some(r) = reason {
            return self.deny(world, site, id, r);
        }
        self.request_core(world, id, target, site)
    }
    /// Connection-agnostic native RequestRipcord (NPC callers bypass wire gates).
    pub fn request_core(
        &mut self,
        world: &mut World,
        id: u64,
        target: Option<i16>,
        site: &mut impl Site,
    ) -> bool {
        let Some(f) = self.flight(id).copied() else {
            return false;
        };
        let target = target.filter(|t| self.sectors.iter().any(|s| s.0 == *t));
        let Some(target) = target else {
            if f.ripcord.is_some() {
                self.clear_ripcord(world, id);
                self.emit(world, site, Event::Cancel { ship: id });
            }
            return true;
        };
        if f.ripcord.is_some_and(|a| a.sector == target) {
            return true;
        }
        let Some(anchor) = self.find_anchor(world, id, target, site) else {
            return self.deny(world, site, id, Denial::NoAnchor);
        };
        let speed = self.ripcord_speed(world, id).unwrap();
        let flight = self.flight_mut(id).unwrap();
        flight.ripcord = Some(anchor);
        flight.time_left = speed;
        self.emit(
            world,
            site,
            Event::Start {
                ship: id,
                anchor,
                requested: target,
                first: f.ripcord.is_none(),
            },
        );
        true
    }
    pub fn clear_ripcord(&mut self, world: &mut World, id: u64) {
        if let Some(f) = self.flight_mut(id) {
            f.ripcord = None;
        }
        if let Some(s) = world.ship_mut(id) {
            s.equipment.state_m &= !DRONE_RIP;
        }
    }
    /// Resolve by identity in mission-sector order, following a moving anchor.
    /// The C# target stores an object-type/wire-ID value. Rebinding that key
    /// after ID reuse is deliberate; the resolved handle still carries generation.
    pub fn resolve_anchor(&self, world: &World, a: Anchor) -> Option<Anchor> {
        for &(sector, _) in &self.sectors {
            let id = match a.kind {
                AnchorKind::Ship => world.sectors.iter().find(|s| s.0 == sector).and_then(|s| {
                    s.1.iter().copied().find(|&id| {
                        self.object_id(a.kind, id) == a.wire_id
                            && world.ship(id).is_some_and(|s| s.sector == Some(sector))
                    })
                }),
                AnchorKind::Station => world
                    .stations
                    .iter()
                    .find(|s| s.sector == sector && self.object_id(a.kind, s.id) == a.wire_id)
                    .map(|s| s.id),
                AnchorKind::Probe => self
                    .probes
                    .iter()
                    .find(|p| {
                        p.sector == sector && p.live && self.object_id(a.kind, p.id) == a.wire_id
                    })
                    .map(|p| p.id),
            };
            if let Some(id) = id {
                return Some(Anchor { id, sector, ..a });
            }
        }
        None
    }
    pub fn anchor_legal(&self, world: &World, id: u64, a: Anchor, site: &impl Site) -> bool {
        let Some(s) = world.ship(id) else {
            return false;
        };
        if s.mission.is_none() {
            return true;
        }
        if self.flight(id).is_some_and(|f| f.flag) {
            return false;
        }
        match a.kind {
            AnchorKind::Ship => world.ship(a.id).is_some_and(|p| {
                p.flying()
                    && self.friendly(s.side, p.side, site)
                    && p.has(if s.has(0x2000) { 0x1040 } else { 0x40 })
            }),
            AnchorKind::Station => world
                .stations
                .iter()
                .find(|p| p.id == a.id)
                .is_some_and(|p| self.friendly(s.side, Some(p.side), site)),
            AnchorKind::Probe => self
                .probes
                .iter()
                .find(|p| p.id == a.id && p.live)
                .is_some_and(|p| self.friendly(s.side, p.side, site)),
        }
    }
    pub fn countdown(
        &mut self,
        world: &mut World,
        sector: i16,
        dt: f32,
        scratch: &mut Scratch,
        rng: &mut impl super::Random,
        site: &mut impl Site,
    ) {
        scratch.ships.clear();
        if let Some((_, members)) = world.sectors.iter().find(|s| s.0 == sector) {
            scratch.ships.extend_from_slice(members);
        }
        world.with_snapshot(|world| {
            for &id in &scratch.ships {
                if world.ship(id).is_none_or(|s| s.parent.is_some()) {
                    continue;
                }
                let Some(old) = self.flight(id).and_then(|f| f.ripcord) else {
                    continue;
                };
                let anchor = self.resolve_anchor(world, old);
                if let Some(a) = anchor {
                    self.flight_mut(id).unwrap().ripcord = Some(a);
                }
                if let Some(a) = anchor.filter(|&a| self.anchor_legal(world, id, a, site)) {
                    let f = self.flight_mut(id).unwrap();
                    f.time_left -= dt;
                    if f.time_left <= 0.0 {
                        f.time_left = 0.0;
                    }
                    if f.time_left <= 0.0 {
                        let action = site.use_ripcord(self, world, id, a);
                        match action {
                            Use::Immediate => {
                                self.teleport(world, id, rng, site);
                                self.clear_ripcord(world, id);
                            }
                            Use::Consumed => self.clear_ripcord(world, id),
                            Use::Retry | Use::Queue => {
                                if let Some(f) = self.flight_mut(id) {
                                    f.time_left -= f.time_left;
                                    if f.time_left <= 0.0 {
                                        f.time_left = 0.0;
                                    }
                                }
                                if action == Use::Queue
                                    && !self.pending_teleports.contains(&(sector, id))
                                {
                                    self.pending_teleports.push((sector, id));
                                }
                            }
                        }
                    }
                } else {
                    self.clear_ripcord(world, id);
                    self.pending_aborts.push(id);
                    self.emit(
                        world,
                        site,
                        Event::Abort {
                            ship: id,
                            reason: Denial::IllegalAnchor,
                        },
                    );
                }
            }
        });
    }
    /// Host drain re-reads current state; a request cancelled on the teleport
    /// tick consumes its queued entry without moving or drawing anything.
    pub fn drain_teleports(
        &mut self,
        world: &mut World,
        rng: &mut impl super::Random,
        site: &mut impl Site,
    ) {
        let mut pending = self.drain_scratch.pop().unwrap_or_default();
        for sector_index in 0..self.sectors.len() {
            let sector = self.sectors[sector_index].0;
            pending.clear();
            pending.extend(
                self.pending_teleports
                    .iter()
                    .filter(|p| p.0 == sector)
                    .map(|p| p.1),
            );
            self.pending_teleports.retain(|p| p.0 != sector);
            for &id in &pending {
                self.teleport(world, id, rng, site);
            }
        }
        pending.clear();
        self.drain_scratch.push(pending);
    }

    pub fn teleport(
        &mut self,
        world: &mut World,
        id: u64,
        rng: &mut impl super::Random,
        site: &mut impl Site,
    ) -> bool {
        let Some(a) = self.flight(id).and_then(|f| f.ripcord) else {
            self.clear_ripcord(world, id);
            return false;
        };
        if world.ship(id).is_none_or(|s| s.mission.is_none()) {
            self.clear_ripcord(world, id);
            return false;
        }
        let sector_exists = self.sectors.iter().any(|s| s.0 == a.sector);
        if !sector_exists {
            self.clear_ripcord(world, id);
            return false;
        }
        if a.kind == AnchorKind::Station {
            if !world
                .stations
                .iter()
                .any(|s| s.id == a.id && s.sector == a.sector)
            {
                self.clear_ripcord(world, id);
                return false;
            }
            site.launch(
                world,
                id,
                a.id,
                world.mission_time,
                self.exit_station_speed,
                rng,
            );
            self.move_to(world, id, a.sector, site);
            let now = world.mission_time;
            if let Some(s) = world.ship_mut(id) {
                s.last_launch = now;
            }
        } else {
            let target = match a.kind {
                AnchorKind::Ship => world
                    .ship(a.id)
                    .filter(|s| s.sector == Some(a.sector))
                    .map(|s| (s.position, s.radius())),
                AnchorKind::Probe => self
                    .probes
                    .iter()
                    .find(|p| p.id == a.id && p.sector == a.sector && p.live)
                    .map(|p| (p.position, p.radius)),
                _ => None,
            };
            let Some((position, radius)) = target else {
                self.clear_ripcord(world, id);
                return false;
            };
            if a.kind == AnchorKind::Ship {
                let cost = world.ship(id).unwrap().equipment.hull.ripcord_cost.value();
                let target = world.ship_mut(a.id).unwrap();
                let energy = target.equipment.energy - cost;
                if energy < 0.0 {
                    self.emit(
                        world,
                        site,
                        Event::Abort {
                            ship: id,
                            reason: Denial::Energy,
                        },
                    );
                    self.clear_ripcord(world, id);
                    return false;
                }
                target.equipment.energy = energy;
            }
            let r = radius + world.ship(id).unwrap().radius() + 25.0;
            let v = exit::direction(rng);
            let s = world.ship_mut(id).unwrap();
            s.position = position + v * r;
            s.equipment.kinematics.velocity = v * self.exit_station_speed;
            s.equipment.kinematics.orientation = dock::face_forward(v);
            s.equipment.kinematics.turn_rates = [0.0; 3];
            self.move_to(world, id, a.sector, site);
        }
        self.emit(
            world,
            site,
            Event::Teleport {
                ship: id,
                anchor: a,
            },
        );
        self.clear_ripcord(world, id);
        true
    }
}
