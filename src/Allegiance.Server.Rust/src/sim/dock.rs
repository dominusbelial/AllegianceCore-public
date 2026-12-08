//! RS-H43 dock/board/rescue. Serial C# observable order, raw scalar math and
//! synchronous owner callbacks. Native anchors are itemized in
//! docs/parity/rs-h43-dock.csv. No wire dispatch, scoring, AI or transit owner.
//!
//! Opaque identities include mission/generation. `ships` is high-water storage;
//! sector registries alone define traversal order, including after retirement.
//! Storage grows at a new population/loadout peak, never truncates participants.
//! A separate Scratch belongs to each nested sector invocation. H36 owns phases;
//! H39 calls contact_rescue; H40 owns equipment; H41 calls eject after death loot.
pub mod approach;
pub mod geometry;
mod hull;
use crate::{
    data::{core_parts::Hull, cvh::Bay},
    sim::{
        equipment,
        fire::SpreadRandom,
        motion::{Orientation, Vector},
    },
};

pub const LIFE_POD: i16 = 4;
pub const RESCUE: i16 = 2;
pub const FIGHTER: i16 = 0x80;
pub const BOARD: i16 = 1;
pub const CARRIER: i16 = 0x400;
pub const LAND_ON_CARRIER: i16 = 0x10;
pub const LAND: i16 = 0x20;
pub const CAPITAL_LAND: i16 = 0x1000;
pub const STATION_RESCUE: i16 = 0x2000;
pub const RESTART: i16 = 4;

pub(crate) fn dot(a: Vector, b: Vector) -> f32 {
    a.0[0] * b.0[0] + a.0[1] * b.0[1] + a.0[2] * b.0[2]
}
/// One-argument Orientation.Set (zlib/orientation.cpp:314-356).
pub fn face_forward(f: Vector) -> Orientation {
    let mut o = Orientation::default();
    let l = f.length_squared();
    if l != 0.0 {
        let mut up = Vector([-1.0, 0.0, 0.0]).cross(f);
        if up.length_squared() < l * 0.01 {
            up = Vector([0.0, -1.0, 0.0]).cross(f);
        }
        o.set(f, up);
    }
    o
}
#[derive(Debug)]
pub struct Ship {
    pub id: u64,
    pub mission: Option<u64>,
    pub sector: Option<i16>,
    pub side: Option<i16>,
    pub live: bool,
    pub peer: bool,
    pub admin: bool,
    pub pilot_type: u8,
    pub equipment: equipment::Ship,
    pub position: Vector,
    pub fraction: f32,
    pub station: Option<u64>,
    pub parent: Option<u64>,
    pub turret: Option<i16>,
    pub children: Vec<u64>,
    /// (mount,gunner) for realized weapons, separate from occupancy of inert parts.
    pub gunners: Vec<(u8, u64)>,
    pub last_dock: f64,
    pub last_launch: f64,
    pub last_warp: f64,
    pub deadline: Option<f64>,
    pub endurance: f64,
    pub next_launch_slot: usize,
    pub refundable_hull: i32,
}
impl Ship {
    pub fn new(id: u64, equipment: equipment::Ship) -> Self {
        Self {
            id,
            mission: None,
            sector: None,
            side: None,
            live: true,
            peer: false,
            admin: false,
            pilot_type: 10,
            equipment,
            position: Vector::ZERO,
            fraction: 1.0,
            station: None,
            parent: None,
            turret: None,
            children: Vec::new(),
            gunners: Vec::new(),
            last_dock: f64::NEG_INFINITY,
            last_launch: f64::NEG_INFINITY,
            last_warp: f64::NEG_INFINITY,
            deadline: None,
            endurance: 300.0,
            next_launch_slot: 0,
            refundable_hull: 0,
        }
    }
    pub fn has(&self, cap: i16) -> bool {
        self.equipment.hull.habm_capabilities.0 & cap != 0
    }
    pub fn radius(&self) -> f32 {
        0.5 * self.equipment.hull.length.value()
    }
    pub fn dead(&self) -> bool {
        self.fraction <= 0.0
    }
    pub fn flying(&self) -> bool {
        self.live && !self.dead() && self.station.is_none() && self.sector.is_some()
    }
    /// C# StationId setter (P996): redundant null never re-arms oxygen.
    /// Native Igc/shipIGC.h:423-459, shipIGC.cpp:1408.
    pub fn set_station(&mut self, value: Option<u64>, mission_time: f64) {
        let changed = self.station != value;
        self.station = value;
        if changed {
            if value.is_some() {
                self.deadline = None;
            } else if self.has(LIFE_POD) {
                self.deadline = Some(mission_time + self.endurance);
            }
        }
    }
    pub fn change_hull(&mut self, h: &Hull, mission_time: f64) {
        hull::copy(&mut self.equipment.hull, h);
        self.refundable_hull = 0;
        self.equipment.state_m = 0;
        self.deadline = if self.has(LIFE_POD) && self.station.is_none() {
            Some(mission_time + self.endurance)
        } else {
            None
        };
    }
    /// Ship.ClearLoadout, not TerminatePartsOnDeath: pools survive boarding.
    pub fn clear_loadout(&mut self) {
        self.equipment.parts.clear();
        self.equipment.cargo.fill(None);
        self.equipment.shield_fraction = 0.0;
        self.gunners.clear();
    }
}
#[derive(Clone, Copy, Debug)]
pub struct Station {
    pub id: u64,
    pub mission: u64,
    pub sector: i16,
    pub side: i16,
    pub position: Vector,
    pub orientation: Orientation,
    pub radius: f32,
    pub capabilities: i16,
    pub shield: f32,
    pub dead: bool,
    pub resolved: bool,
    pub launch_position: usize,
    pub last_launch: f64,
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Denial {
    Missing,
    Dead,
    Boarded,
    NoMission,
    NoSide,
    Docked,
    WarpDebounce,
    LaunchDebounce,
    NoType,
    Capability,
    Outside,
    WrongSide,
    ShieldsUp,
    NotAllowed,
    SelfBoard,
    NotPlayer,
    NotDocked,
    Full,
    NotChild,
    Observer,
}
#[derive(Clone, Copy, Debug, PartialEq)]
pub enum Event {
    Allied {
        ship: u64,
        station: u64,
        pod: bool,
    },
    Denied {
        ship: u64,
        target: u64,
        reason: Denial,
    },
    Hull {
        ship: u64,
    },
    RemovedParts {
        ship: u64,
    },
    ResetWarp {
        ship: u64,
    },
    Launch {
        ship: u64,
        station: u64,
        slot: i32,
    },
    Mounted {
        ship: u64,
        part: i16,
        mount: u8,
    },
    Passenger {
        parent: u64,
        child: u64,
        added: bool,
    },
    Gunner {
        parent: u64,
        child: Option<u64>,
        mount: u8,
    },
    Board {
        ship: u64,
        parent: u64,
        turret: Option<i16>,
    },
    Leave {
        ship: u64,
        parent: u64,
    },
    Promote {
        ship: u64,
        parent: u64,
    },
    Capture {
        ship: u64,
        station: u64,
        old_side: i16,
    },
    Dock {
        ship: u64,
        station: u64,
    },
    Membership {
        ship: u64,
        station: Option<u64>,
    },
    Move {
        ship: u64,
        from: Option<i16>,
        to: i16,
    },
    Eject {
        ship: u64,
        position: Vector,
        velocity: Vector,
        forward: Vector,
    },
    PodExpire {
        ship: u64,
        now: f64,
    },
    RescueAttempt {
        pod: u64,
        rescuer: Option<u64>,
    },
    Rescue {
        pod: u64,
        rescuer: Option<u64>,
    },
    Landing {
        lander: u64,
        carrier: u64,
    },
    Relaunch {
        lander: u64,
        carrier: u64,
        slot: i32,
    },
}
/// Callbacks happen at the original observation points and may mutate World.
/// Asset resolution is cold. Side effects owned by H46/H47/H48/H51 stay with
/// their host; a callback is never deferred past another participant's read.
pub trait Site {
    fn event(&mut self, _world: &mut World, _event: Event) {}
    fn lifepod(&self, _side: Option<i16>) -> Option<&Hull> {
        None
    }
    fn friendly(&self, a: i16, b: i16) -> bool {
        a == b
    }
    /// Sector.IsAlliedSide reads real Side.AllyGroup only; unlike docking it
    /// does not consult Mission.AlliedSidePairs (C# Sector.cs:980-998).
    fn probe_allied(&self, a: i16, b: i16) -> bool {
        a == b
    }
    fn friendly_fire(&self) -> bool {
        false
    }
    fn allowed_dock(&mut self, _world: &mut World, _ship: u64, _station: u64) -> bool {
        true
    }
    /// Original RefundHardware's money owner. Kernel clears the hardware only
    /// for a peer, before outward notification; host computes credit beforehand.
    fn refund(&mut self, _world: &mut World, _ship: u64) {}
    fn restock(&mut self, _world: &mut World, _ship: u64) {}
    fn launch_repair(&mut self, _world: &mut World, _ship: u64, _station: u64) {}
    fn allied_request(&mut self, _world: &mut World, _ship: u64, _station: u64, _pod: bool) {}
    fn dock_complete(
        &mut self,
        _world: &mut World,
        _ship: u64,
        _station: u64,
        _allied: Option<bool>,
    ) {
    }
    fn redirect_hull(&self, _world: &World, _ship: u64, _station: u64) -> Option<&Hull> {
        None
    }
    fn capture(&mut self, _world: &mut World, _ship: u64, _station: u64) {}
    fn expire(&mut self, _world: &mut World, _ship: u64, _now: f64) {}
    fn rescue_allowed(&mut self, world: &mut World, pod: u64, _rescuer: Option<u64>) -> bool {
        world.home(pod).is_some()
    }
    fn rescued(&mut self, _world: &mut World, _pod: u64, _rescuer: Option<u64>) {}
    /// station `None` means no model/bay data and enables C#'s 200-unit fallback.
    fn station_inside(&self, _world: &World, _ship: u64, _station: u64) -> Option<bool> {
        None
    }
    fn carrier_inside(&self, _world: &World, _lander: u64, _carrier: u64) -> bool {
        false
    }
}
#[derive(Debug)]
pub struct World {
    pub ships: Vec<Ship>,
    pub stations: Vec<Station>,
    pub sectors: Vec<(i16, Vec<u64>)>,
    pub mission_time: f64,
    pub downed_shield: f32,
    /// Mission.Stage == Started, supplied by the H36 owner.
    pub started: bool,
    snapshots: Vec<Vec<u64>>,
    part_snapshots: Vec<Vec<equipment::PartState>>,
    lookup: Vec<(u64, usize)>,
    free_slots: Vec<usize>,
    pending_slots: Vec<usize>,
    snapshot_depth: usize,
}
impl Default for World {
    fn default() -> Self {
        Self {
            ships: Vec::new(),
            stations: Vec::new(),
            sectors: Vec::new(),
            mission_time: 0.0,
            downed_shield: 0.1,
            started: true,
            snapshots: Vec::new(),
            part_snapshots: Vec::new(),
            lookup: Vec::new(),
            free_slots: Vec::new(),
            pending_slots: Vec::new(),
            snapshot_depth: 0,
        }
    }
}
impl World {
    /// Keep retired records alive until all nested callback snapshots finish.
    /// Callers may also bracket a larger H36 phase with this boundary.
    pub fn with_snapshot<T>(&mut self, f: impl FnOnce(&mut Self) -> T) -> T {
        self.snapshot_depth += 1;
        let result = f(self);
        self.snapshot_depth -= 1;
        if self.snapshot_depth == 0 {
            self.free_slots.append(&mut self.pending_slots);
        }
        result
    }
    pub fn register(&mut self, ship: Ship) {
        assert!(
            self.index(ship.id).is_none(),
            "live identity must be unique"
        );
        if let Some(sector) = ship.sector {
            if let Some((_, members)) = self.sectors.iter_mut().find(|s| s.0 == sector) {
                members.push(ship.id);
            } else {
                self.sectors.push((sector, vec![ship.id]));
            }
        }
        let id = ship.id;
        let slot = if let Some(slot) = self.free_slots.pop() {
            self.ships[slot] = ship;
            slot
        } else {
            let slot = self.ships.len();
            self.ships.push(ship);
            self.free_slots.reserve(self.ships.len());
            self.pending_slots.reserve(self.ships.len());
            slot
        };
        let at = self.lookup.binary_search_by_key(&id, |p| p.0).unwrap_err();
        self.lookup.insert(at, (id, slot));
    }
    /// Cold lifecycle handoff after the caller has handled child succession.
    /// Slot reuse never changes sector registration order or old identities.
    pub fn retire(&mut self, id: u64) -> bool {
        let Ok(at) = self.lookup.binary_search_by_key(&id, |p| p.0) else {
            return false;
        };
        let slot = self.lookup.remove(at).1;
        self.ships[slot].live = false;
        for (_, members) in &mut self.sectors {
            members.retain(|&s| s != id);
        }
        if self.snapshot_depth == 0 {
            self.free_slots.push(slot);
        } else {
            self.pending_slots.push(slot);
        }
        true
    }
    pub fn members(&self, sector: i16) -> &[u64] {
        self.sectors
            .iter()
            .find(|s| s.0 == sector)
            .map_or(&[], |s| s.1.as_slice())
    }
    pub fn index(&self, id: u64) -> Option<usize> {
        let at = self.lookup.binary_search_by_key(&id, |p| p.0).ok()?;
        let slot = self.lookup[at].1;
        self.ships[slot].live.then_some(slot)
    }
    pub fn ship(&self, id: u64) -> Option<&Ship> {
        self.index(id).map(|i| &self.ships[i])
    }
    pub fn ship_mut(&mut self, id: u64) -> Option<&mut Ship> {
        self.index(id).map(|i| &mut self.ships[i])
    }
    pub fn station(&self, id: u64) -> Option<&Station> {
        self.stations.iter().find(|s| s.id == id)
    }
    fn deny(&mut self, site: &mut impl Site, ship: u64, target: u64, reason: Denial) -> bool {
        site.event(
            self,
            Event::Denied {
                ship,
                target,
                reason,
            },
        );
        false
    }
    fn emit(&mut self, site: &mut impl Site, event: Event) {
        site.event(self, event);
    }
    fn set_station(&mut self, id: u64, station: Option<u64>, site: &mut impl Site) {
        let now = self.mission_time;
        if let Some(s) = self.ship_mut(id) {
            s.set_station(station, now);
            self.emit(site, Event::Membership { ship: id, station });
        }
    }
    fn hull(&mut self, id: u64, site: &mut impl Site) {
        let now = self.mission_time;
        if let Some(i) = self.index(id)
            && let Some(h) = site.lifepod(self.ships[i].side)
        {
            self.ships[i].change_hull(h, now);
            self.emit(site, Event::Hull { ship: id });
        }
    }
    fn add_child(&mut self, parent: u64, child: u64, site: &mut impl Site) {
        if let Some(p) = self.ship_mut(parent)
            && !p.children.contains(&child)
        {
            p.children.push(child);
            self.emit(
                site,
                Event::Passenger {
                    parent,
                    child,
                    added: true,
                },
            );
        }
    }
    fn remove_child(&mut self, parent: u64, child: u64, site: &mut impl Site) {
        if let Some(p) = self.ship_mut(parent)
            && let Some(k) = p.children.iter().position(|&x| x == child)
        {
            p.children.remove(k);
            self.emit(
                site,
                Event::Passenger {
                    parent,
                    child,
                    added: false,
                },
            );
        }
    }
    fn bind(&mut self, parent: u64, mount: u8, child: Option<u64>, site: &mut impl Site) {
        let Some(p) = self.ship_mut(parent) else {
            return;
        };
        if !p
            .equipment
            .parts
            .iter()
            .any(|p| p.mount_id == mount && p.weapon.is_some())
        {
            return;
        }
        if let Some(i) = p.gunners.iter().position(|p| p.0 == mount) {
            if let Some(child) = child {
                p.gunners[i].1 = child;
            } else {
                p.gunners.remove(i);
            }
        } else if let Some(child) = child {
            p.gunners.push((mount, child));
        }
        self.emit(
            site,
            Event::Gunner {
                parent,
                child,
                mount,
            },
        );
    }
    /// FedSrv.CPP:2347-2402; stale previous mount clamp is C# P313 policy.
    pub fn turret_slot(&self, boarder: u64, carrier: u64) -> Option<i16> {
        let b = self.ship(boarder)?;
        let c = self.ship(carrier)?;
        let min = c.equipment.hull.max_fixed_weapons as i16;
        let max = c.equipment.hull.max_weapons as i16;
        if min >= max {
            return None;
        }
        let start = b.turret.unwrap_or(max - 1).clamp(min, max - 1);
        let mut turret = start;
        loop {
            turret += 1;
            if turret >= max {
                turret = min;
            }
            let occupied = c
                .children
                .iter()
                .any(|&id| self.ship(id).is_some_and(|s| s.turret == Some(turret)));
            if !occupied
                && c.equipment
                    .parts
                    .iter()
                    .any(|p| p.mount_id as i16 == turret)
            {
                return Some(turret);
            }
            if turret == start {
                return None;
            }
        }
    }
    /// Server.PerformBoard, including cross-station docked boarding (no same-base gate).
    /// Native FedSrv/FedSrv.CPP:2332-2457; Igc/shipIGC.cpp:3619-3689.
    pub fn board(&mut self, boarder: u64, carrier: u64, now: f64, site: &mut impl Site) -> bool {
        self.with_snapshot(|w| w.board_inner(boarder, carrier, now, site))
    }
    fn board_inner(&mut self, boarder: u64, carrier: u64, now: f64, site: &mut impl Site) -> bool {
        if boarder == carrier {
            return self.deny(site, boarder, carrier, Denial::SelfBoard);
        }
        let (Some(b), Some(c)) = (self.ship(boarder), self.ship(carrier)) else {
            return self.deny(site, boarder, carrier, Denial::Missing);
        };
        let reason = if b.dead() || c.dead() {
            Some(Denial::Dead)
        } else if c.parent.is_some() {
            Some(Denial::Boarded)
        } else if b.mission != c.mission {
            Some(Denial::NoMission)
        } else if b.side != c.side {
            Some(Denial::WrongSide)
        } else if !c.peer {
            Some(Denial::NotPlayer)
        } else if b.parent != Some(carrier) && (b.station.is_none() || c.station.is_none()) {
            Some(Denial::NotDocked)
        } else {
            None
        };
        if let Some(r) = reason {
            return self.deny(site, boarder, carrier, r);
        }
        let turret = self.turret_slot(boarder, carrier);
        if turret.is_none() && !self.ship(boarder).is_some_and(|s| s.admin) {
            return self.deny(site, boarder, carrier, Denial::Full);
        }
        // Snapshot cardinality/order without allocating or borrowing across callbacks.
        // No nested boarding is admissible, but defensive existing children leave.
        let mut kids = self.snapshots.pop().unwrap_or_default();
        if let Some(s) = self.ship(boarder) {
            kids.extend_from_slice(&s.children);
        }
        for &id in &kids {
            self.leave(id, boarder, site);
        }
        kids.clear();
        self.snapshots.push(kids);
        let Some(b) = self.ship(boarder) else {
            return false;
        };
        let old = b.parent;
        let previous = b.turret;
        let peer = b.peer;
        if old.is_none() {
            site.refund(self, boarder);
            if peer {
                if let Some(b) = self.ship_mut(boarder) {
                    b.refundable_hull = 0;
                    b.clear_loadout();
                }
                self.emit(site, Event::RemovedParts { ship: boarder });
            }
        }
        if let (Some(p), Some(t)) = (old, previous) {
            self.bind(p, t as u8, None, site);
        }
        if let Some(p) = old.filter(|&p| p != carrier) {
            self.remove_child(p, boarder, site);
        }
        let Some(b) = self.ship_mut(boarder) else {
            return false;
        };
        b.parent = Some(carrier);
        b.turret = turret;
        self.add_child(carrier, boarder, site);
        if let Some(t) = turret {
            self.bind(carrier, t as u8, Some(boarder), site);
        }
        if let Some(st) = self.ship(carrier).and_then(|s| s.station) {
            self.set_station(boarder, Some(st), site);
            if let Some(b) = self.ship_mut(boarder) {
                b.last_dock = now;
            }
        }
        if let Some(sector) = self.ship(carrier).and_then(|s| s.sector) {
            self.move_to(boarder, sector, site);
        }
        self.emit(
            site,
            Event::Board {
                ship: boarder,
                parent: carrier,
                turret,
            },
        );
        true
    }
    /// FedSrv/FedSrv.CPP:2285-2316. Carrier station is required even in flight.
    pub fn leave(&mut self, boarder: u64, carrier: u64, site: &mut impl Site) -> bool {
        if self.ship(carrier).is_none_or(|s| s.station.is_none()) {
            return self.deny(site, boarder, carrier, Denial::NotDocked);
        }
        if self.ship(boarder).is_none_or(|s| s.parent != Some(carrier)) {
            return self.deny(site, boarder, carrier, Denial::NotChild);
        }
        self.remove_child(carrier, boarder, site);
        let Some(b) = self.ship_mut(boarder) else {
            return false;
        };
        b.parent = None;
        let turret = b.turret;
        if let Some(t) = turret {
            self.bind(carrier, t as u8, None, site);
        }
        if let Some(b) = self.ship_mut(boarder) {
            b.turret = None;
        }
        self.hull(boarder, site);
        self.emit(
            site,
            Event::Leave {
                ship: boarder,
                parent: carrier,
            },
        );
        true
    }
    /// Ship.Promote, native Igc/shipIGC.cpp:3509-3591. Sector slots do not swap
    /// in C#. Fresh weapon runtime starts at promoted ship's clock; cargo copied.
    pub fn promote(&mut self, id: u64, allow_observer: bool, site: &mut impl Site) -> bool {
        self.with_snapshot(|w| w.promote_inner(id, allow_observer, site))
    }
    fn promote_inner(&mut self, id: u64, allow_observer: bool, site: &mut impl Site) -> bool {
        let Some(s) = self.ship(id) else {
            return self.deny(site, id, id, Denial::Missing);
        };
        if !allow_observer && s.turret.is_none() {
            return self.deny(site, id, id, Denial::Observer);
        }
        let Some(parent) = s.parent else {
            return self.deny(site, id, id, Denial::NotChild);
        };
        let mount = s.turret;
        self.remove_child(parent, id, site);
        if let Some(s) = self.ship_mut(id) {
            s.parent = None;
            s.turret = None;
        }
        if let Some(t) = mount {
            self.bind(parent, t as u8, None, site);
        }
        let (Some(i), Some(p)) = (self.index(id), self.index(parent)) else {
            return false;
        };
        let now = self.mission_time;
        {
            let (s, par) = two_mut(&mut self.ships, i, p);
            s.change_hull(&par.equipment.hull, now);
        }
        self.emit(site, Event::Hull { ship: id });
        let (s, par) = two_mut(&mut self.ships, i, p);
        s.refundable_hull = par.refundable_hull;
        par.refundable_hull = 0;
        let mut parts = self.part_snapshots.pop().unwrap_or_default();
        parts.extend_from_slice(&par.equipment.parts);
        for part in &parts {
            let Some(s) = self.ship_mut(id) else {
                break;
            };
            if part.amount < 0
                || s.equipment.parts.len()
                    + s.equipment.cargo.iter().filter(|p| p.is_some()).count()
                    >= 255
            {
                continue;
            }
            let mut copy = part.clone();
            // MountPart publishes its byte-rounded fraction/default deadline;
            // Promote restores the original accumulators AFTER that callback.
            copy.mounted_fraction = equipment::Ship::fraction_from_byte(
                equipment::Ship::fraction_byte(copy.mounted_fraction),
            );
            copy.time_loaded = 0.0;
            if let Some(w) = &mut copy.weapon {
                *w = equipment::WeaponState {
                    next_fire: s.equipment.last_update,
                    ..Default::default()
                };
            }
            // Promotion realizes parts on the new pilot, not just inventory
            // metadata (Ship.MountPart; native shipIGC.cpp:3519-3527).
            if copy.mount_id == 0
                && let Some(a) = copy.afterburner_type
            {
                let old = s.equipment.afterburner.unwrap_or_default();
                s.equipment.afterburner = Some(crate::sim::motion::Afterburner {
                    mounted_fraction: copy.mounted_fraction,
                    max_thrust: a.max_thrust * s.equipment.env.ga[0],
                    on_rate: a.on_rate,
                    off_rate: a.off_rate,
                    power: old.power,
                    active: old.active,
                });
            }
            if copy.shield_type.is_some() {
                s.equipment.shield_fraction = if copy.mounted_fraction >= 1.0 {
                    1.0
                } else {
                    0.0
                };
            }
            let index = s.equipment.parts.len();
            s.equipment.parts.push(copy);
            self.emit(
                site,
                Event::Mounted {
                    ship: id,
                    part: part.part_id,
                    mount: part.mount_id,
                },
            );
            if let Some(s) = self.ship_mut(id)
                && let Some(copy) = s.equipment.parts.get_mut(index)
                && copy.part_id == part.part_id
            {
                copy.mounted_fraction = part.mounted_fraction;
                copy.time_loaded = part.time_loaded;
                if copy.mount_id == 0
                    && copy.afterburner_type.is_some()
                    && let Some(a) = s.equipment.afterburner.as_mut()
                {
                    a.mounted_fraction = part.mounted_fraction;
                }
            }
        }
        parts.clear();
        self.part_snapshots.push(parts);
        for slot in 0..self.ships[p].equipment.cargo.len() {
            let cargo = self.ships[p].equipment.cargo[slot].clone();
            if let Some(cargo) = cargo
                && cargo.amount >= 0
                && self.ships[i].equipment.cargo[slot].is_none()
            {
                let part = cargo.part_id;
                let mut copy = cargo.clone();
                copy.mounted_fraction = equipment::Ship::fraction_from_byte(
                    equipment::Ship::fraction_byte(copy.mounted_fraction),
                );
                copy.time_loaded = 0.0;
                self.ships[i].equipment.cargo[slot] = Some(copy);
                self.emit(
                    site,
                    Event::Mounted {
                        ship: id,
                        part,
                        mount: (-(slot as i32) - 1) as u8,
                    },
                );
                if let Some(copy) = self.ships[i].equipment.cargo[slot].as_mut()
                    && copy.part_id == part
                {
                    copy.mounted_fraction = cargo.mounted_fraction;
                    copy.time_loaded = cargo.time_loaded;
                }
            }
        }
        let (s, par) = two_mut(&mut self.ships, i, p);
        s.equipment.ammo = par.equipment.ammo;
        s.equipment.set_fuel(par.equipment.fuel);
        s.equipment.energy = par.equipment.energy;
        while let Some(c) = self.ship(parent).and_then(|s| s.children.first()).copied() {
            let turret = self.ship(c).and_then(|s| s.turret);
            self.remove_child(parent, c, site);
            if let Some(s) = self.ship_mut(c) {
                s.parent = Some(id);
            }
            self.add_child(id, c, site);
            if let Some(t) = turret {
                self.bind(id, t as u8, Some(c), site);
            }
        }
        let (Some(i), Some(p)) = (self.index(id), self.index(parent)) else {
            return false;
        };
        let (s, par) = two_mut(&mut self.ships, i, p);
        s.position = par.position;
        s.equipment.kinematics.velocity = par.equipment.kinematics.velocity;
        s.equipment.kinematics.orientation = par.equipment.kinematics.orientation;
        s.fraction = par.fraction;
        s.equipment.shield_fraction = par.equipment.shield_fraction;
        par.parent = Some(id);
        self.add_child(id, parent, site);
        if let Some(par) = self.ship_mut(parent) {
            par.turret = mount;
            par.clear_loadout();
        }
        self.emit(site, Event::RemovedParts { ship: parent });
        if let Some(t) = mount {
            self.bind(id, t as u8, Some(parent), site);
        }
        self.emit(site, Event::Promote { ship: id, parent });
        true
    }
    /// Exact-once list relocation. Native shipIGC.h:245-254; C# retains sector
    /// for docked ships, and recursively moves children before announcing parent.
    pub fn move_to(&mut self, id: u64, sector: i16, site: &mut impl Site) {
        let Some(s) = self.ship_mut(id) else {
            return;
        };
        let from = s.sector;
        s.sector = Some(sector);
        let n = s.children.len();
        if from != Some(sector)
            && let Some((_, members)) = self.sectors.iter_mut().find(|s| Some(s.0) == from)
        {
            members.retain(|&s| s != id);
        }
        if let Some((_, members)) = self.sectors.iter_mut().find(|s| s.0 == sector) {
            if !members.contains(&id) {
                members.push(id);
            }
        } else {
            self.sectors.push((sector, vec![id]));
        }
        for k in 0..n {
            if let Some(c) = self.ship(id).and_then(|s| s.children.get(k)).copied() {
                self.move_to(c, sector, site);
            }
        }
        self.emit(
            site,
            Event::Move {
                ship: id,
                from,
                to: sector,
            },
        );
    }
    /// Server.FindNearestRestartStation: nearest own-sector then first own-side
    /// restart in mission sector order. Static C# records still count after a
    /// runtime death; retirement is the owning host's responsibility.
    pub fn home(&self, id: u64) -> Option<u64> {
        let s = self.ship(id)?;
        let side = s.side?;
        let mission = s.mission?;
        let mut best = f32::MAX;
        let mut nearest = None;
        for station in &self.stations {
            if station.mission != mission
                || station.side != side
                || !station.resolved
                || station.capabilities & RESTART == 0
            {
                continue;
            }
            if Some(station.sector) == s.sector {
                let d = (s.position - station.position).length_squared();
                if d < best {
                    best = d;
                    nearest = Some(station.id);
                }
            }
        }
        nearest.or_else(|| {
            self.sectors.iter().find_map(|(sector, _)| {
                self.stations
                    .iter()
                    .find(|st| {
                        st.sector == *sector
                            && st.mission == mission
                            && st.side == side
                            && st.resolved
                            && st.capabilities & RESTART != 0
                    })
                    .map(|st| st.id)
            })
        })
    }
    /// Oxygen uses now > deadline, fire-once infinity if the synchronous kill
    /// callback leaves the pod flying. Igc/shipIGC.cpp:361-363,1408; C# P996.
    pub fn oxygen(&mut self, id: u64, now: f64, site: &mut impl Site) -> bool {
        let expires = self.ship(id).is_some_and(|s| {
            s.has(LIFE_POD) && s.station.is_none() && s.deadline.is_some_and(|d| now > d)
        });
        if !expires {
            return false;
        }
        self.emit(site, Event::PodExpire { ship: id, now });
        site.expire(self, id, now);
        if let Some(s) = self.ship_mut(id) {
            s.deadline = if s.station.is_none() {
                Some(f64::INFINITY)
            } else {
                None
            };
        }
        true
    }
    /// EjectSurvivor, FedSrv/FedSrv.CPP:11935-12008. Caller invokes after H41/H47
    /// death loot/parts termination. C# preserves existing children/backpointers
    /// here (its native parent ejection branch is not implemented).
    pub fn eject(
        &mut self,
        id: u64,
        p1: Vector,
        look: Option<Vector>,
        rng: &mut impl SpreadRandom,
        site: &mut impl Site,
    ) -> bool {
        let Some(s) = self.ship(id) else {
            return false;
        };
        if s.sector.is_none()
            || s.mission.is_none()
            || s.side.is_none()
            || site.lifepod(s.side).is_none()
        {
            return false;
        }
        let velocity = s.equipment.kinematics.velocity;
        self.hull(id, site);
        if let Some(s) = self.ship_mut(id) {
            s.fraction = 1.0;
        }
        let pitch = (rng.next_double() * 2.0 - 1.0) as f32;
        let cp = (1.0 - pitch * pitch).sqrt();
        let yaw = (rng.next_double() * 2.0 * std::f64::consts::PI) as f32;
        let mut f = Vector([yaw.cos() * cp, yaw.sin() * cp, pitch]);
        let mut forward = f;
        if let Some(look) = look {
            let dp = look - p1;
            let length2 = dp.length_squared();
            if length2 >= 1.0 {
                forward = dp;
                let new = f + dp * (8.0 / length2.sqrt());
                let l2 = new.length_squared();
                if l2 > 0.01 {
                    f = new / l2.sqrt();
                }
            }
        }
        let v = velocity - f * 100.0;
        if let Some(s) = self.ship_mut(id) {
            s.position = p1;
            s.equipment.kinematics.velocity = v;
            s.equipment.kinematics.orientation = face_forward(forward);
            s.equipment.kinematics.turn_rates[2] = 2.0 * std::f32::consts::PI;
        }
        self.emit(
            site,
            Event::Eject {
                ship: id,
                position: p1,
                velocity: v,
                forward: f,
            },
        );
        true
    }
}
fn two_mut<T>(s: &mut [T], a: usize, b: usize) -> (&mut T, &mut T) {
    assert_ne!(a, b);
    if a < b {
        let (x, y) = s.split_at_mut(b);
        (&mut x[a], &mut y[0])
    } else {
        let (x, y) = s.split_at_mut(a);
        (&mut y[0], &mut x[b])
    }
}

/// Reusable ordered rescue latches/pending drains. `begin_tick` is once per
/// forward Sector.Update, immediately before ship contacts (Sector.cs:1134).
/// This reset repeats for each H36 sector chunk; pending drains are retained.
#[derive(Debug, Default)]
pub struct Scratch {
    candidates: Vec<u64>,
    candidate_slots: Vec<usize>,
    done_slots: Vec<bool>,
    done: Vec<u64>,
    station_done: Vec<u64>,
    pub rescues: Vec<(u64, u64)>,
    pub station_rescues: Vec<(u64, Option<u64>)>,
}
impl Scratch {
    pub fn with_capacity(n: usize) -> Self {
        Self {
            candidates: Vec::with_capacity(n),
            candidate_slots: Vec::with_capacity(n),
            done_slots: Vec::with_capacity(n),
            done: Vec::with_capacity(n),
            station_done: Vec::with_capacity(n),
            rescues: Vec::with_capacity(n),
            station_rescues: Vec::with_capacity(n),
        }
    }
    pub fn begin_tick(&mut self) {
        self.done.clear();
    }
    fn queue(&mut self, pod: u64, rescuer: u64) {
        if !self.done.contains(&pod) {
            self.done.push(pod);
        }
        if !self.done.contains(&rescuer) {
            self.done.push(rescuer);
        }
        if !self.rescues.contains(&(pod, rescuer)) {
            self.rescues.push((pod, rescuer));
        }
    }
    /// H39's collision trigger has no center-distance gate and checks only the
    /// POD's done bit (C# TryRescueOnContact), not the rescuer's bit.
    pub fn contact_rescue(&mut self, w: &mut World, a: u64, b: u64, site: &mut impl Site) -> bool {
        let Some((pod, rescuer)) = rescue_pair(w, a, b) else {
            return false;
        };
        if self.done.contains(&pod) {
            return true;
        }
        w.emit(
            site,
            Event::RescueAttempt {
                pod,
                rescuer: Some(rescuer),
            },
        );
        if !site.rescue_allowed(w, pod, Some(rescuer)) {
            return false;
        }
        self.queue(pod, rescuer);
        true
    }
    pub fn rescue_pairs(&mut self, w: &mut World, sector: i16, site: &mut impl Site) -> bool {
        w.with_snapshot(|w| self.rescue_pairs_inner(w, sector, site))
    }
    fn rescue_pairs_inner(&mut self, w: &mut World, sector: i16, site: &mut impl Site) -> bool {
        self.candidates.clear();
        self.candidate_slots.clear();
        self.done_slots.resize(w.ships.len(), false);
        self.done_slots.fill(false);
        for &id in &self.done {
            if let Some(i) = w.index(id) {
                self.done_slots[i] = true;
            }
        }
        let mut pod = false;
        let mut rescuer = false;
        for &id in w.members(sector) {
            if let Some(s) = w.ship(id)
                && s.flying()
                && s.mission.is_some()
                && s.side.is_some()
            {
                self.candidates.push(s.id);
                self.candidate_slots
                    .push(w.index(s.id).expect("registered"));
                if s.has(LIFE_POD) {
                    pod = true;
                } else if s.has(RESCUE) {
                    rescuer = true;
                }
            }
        }
        if !pod || !rescuer {
            return false;
        }
        for i in 0..self.candidates.len() {
            let ai = self.candidate_slots[i];
            if self.done_slots[ai] {
                continue;
            }
            for j in i + 1..self.candidates.len() {
                let bi = self.candidate_slots[j];
                if self.done_slots[ai] {
                    break;
                }
                if self.done_slots[bi] {
                    continue;
                }
                let a = &w.ships[ai];
                let b = &w.ships[bi];
                let Some((pod, rescuer)) = rescue_pair_ships(a, b) else {
                    continue;
                };
                let radius = a.radius() + b.radius();
                if (a.position - b.position).length_squared() > radius * radius {
                    continue;
                }
                w.emit(
                    site,
                    Event::RescueAttempt {
                        pod,
                        rescuer: Some(rescuer),
                    },
                );
                if site.rescue_allowed(w, pod, Some(rescuer)) {
                    self.queue(pod, rescuer);
                    self.done_slots[ai] = true;
                    self.done_slots[bi] = true;
                }
            }
        }
        true
    }
    pub fn drain(&mut self, w: &mut World, now: f64, site: &mut impl Site) {
        for k in 0..self.rescues.len() {
            let (pod, rescuer) = self.rescues[k];
            w.rescue(pod, Some(rescuer), None, now, site);
        }
        self.rescues.clear();
        for k in 0..self.station_rescues.len() {
            let (pod, station) = self.station_rescues[k];
            w.rescue(pod, None, station, now, site);
        }
        self.station_rescues.clear();
    }
}
fn rescue_pair(w: &World, a: u64, b: u64) -> Option<(u64, u64)> {
    let a = w.ship(a)?;
    let b = w.ship(b)?;
    rescue_pair_ships(a, b)
}
fn rescue_pair_ships(a: &Ship, b: &Ship) -> Option<(u64, u64)> {
    if a.side != b.side {
        return None;
    }
    let ap = a.has(LIFE_POD);
    let bp = b.has(LIFE_POD);
    if ap == bp {
        return None;
    }
    if ap && b.has(RESCUE) {
        Some((a.id, b.id))
    } else if bp && a.has(RESCUE) {
        Some((b.id, a.id))
    } else {
        None
    }
}

impl World {
    /// Ordered station candidates with P75 launch and native warpReady debounce.
    /// No station berth-count limit exists in C#: full is a turret-seat refusal.
    fn dock_arrival(&mut self, id: u64, station: u64, now: f64, site: &mut impl Site) -> bool {
        let Some(s) = self.ship(id) else {
            return self.deny(site, id, station, Denial::Missing);
        };
        let reason = if s.dead() {
            Some(Denial::Dead)
        } else if s.parent.is_some() {
            Some(Denial::Boarded)
        } else if s.mission.is_none() {
            Some(Denial::NoMission)
        } else if s.station.is_some() {
            Some(Denial::Docked)
        } else if s.side.is_none() {
            Some(Denial::NoSide)
        } else if now - s.last_warp < 2.0 {
            Some(Denial::WarpDebounce)
        } else if now - s.last_launch < 8.0 {
            Some(Denial::LaunchDebounce)
        } else {
            None
        };
        if let Some(r) = reason {
            return self.deny(site, id, station, r);
        }
        let Some(st) = self.station(station).copied() else {
            return self.deny(site, id, station, Denial::Missing);
        };
        if !st.resolved {
            return self.deny(site, id, station, Denial::NoType);
        }
        let s = self.ship(id).expect("live ship");
        if s.mission != Some(st.mission) || s.sector != Some(st.sector) {
            return self.deny(site, id, station, Denial::Outside);
        }
        let need = if s.has(FIGHTER) { LAND } else { CAPITAL_LAND };
        if st.capabilities & need == 0 {
            return self.deny(site, id, station, Denial::Capability);
        }
        let d = (s.position - st.position).length_squared();
        match site.station_inside(self, id, station) {
            Some(inside) => {
                let radius = st.radius + s.radius();
                if d > radius * radius || !inside {
                    return self.deny(site, id, station, Denial::Outside);
                }
            }
            None => {
                if d > 200.0 * 200.0 {
                    return self.deny(site, id, station, Denial::Outside);
                }
            }
        }
        let s = self.ship(id).expect("live ship");
        let side = s.side.expect("sided");
        let board = s.has(BOARD);
        let allied = st.side != side && site.friendly(side, st.side);
        if st.side != side && !allied {
            if !board {
                return self.deny(site, id, station, Denial::WrongSide);
            }
            if st.shield >= self.downed_shield {
                return self.deny(site, id, station, Denial::ShieldsUp);
            }
        }
        if st.side != side && board && (!allied || site.friendly_fire()) {
            self.emit(
                site,
                Event::Capture {
                    ship: id,
                    station,
                    old_side: st.side,
                },
            );
            site.capture(self, id, station);
            if let Some(st) = self.stations.iter_mut().find(|s| s.id == station) {
                st.side = side;
            }
        }
        true
    }
    pub fn dock_at(&mut self, id: u64, station: u64, now: f64, site: &mut impl Site) -> bool {
        let side = self.ship(id).and_then(|s| s.side);
        if !self.dock_arrival(id, station, now, site) {
            return false;
        }
        self.dock_commit(id, station, side.expect("arrival is sided"), now, site)
    }
    fn dock_commit(
        &mut self,
        id: u64,
        station: u64,
        side: i16,
        now: f64,
        site: &mut impl Site,
    ) -> bool {
        // LastDockTime stamps even a site refusal (Sector.cs:4941).
        if let Some(s) = self.ship_mut(id) {
            s.last_dock = now;
        }
        let Some(st) = self.station(station).copied() else {
            return false;
        };
        let Some(s) = self.ship(id) else {
            return false;
        };
        let allied = st.side != side && site.friendly(side, st.side);
        let allowed = !((s.has(LIFE_POD) && st.side != side && !allied)
            || (!s.has(LIFE_POD)
                && st.side != side
                && (!s.children.is_empty() || s.parent.is_some())));
        let action = if allied && s.pilot_type >= 10 && s.parent.is_none() {
            Some(s.has(LIFE_POD))
        } else {
            None
        };
        if let Some(pod) = action {
            self.emit(
                site,
                Event::Allied {
                    ship: id,
                    station,
                    pod,
                },
            );
            site.allied_request(self, id, station, pod);
        }
        if !allowed {
            return self.deny(site, id, station, Denial::NotAllowed);
        }
        if !site.allowed_dock(self, id, station) {
            return self.deny(site, id, station, Denial::NotAllowed);
        }
        self.set_station(id, Some(station), site);
        let n = self.ship(id).map_or(0, |s| s.children.len());
        for k in 0..n {
            if let Some(child) = self.ship(id).and_then(|s| s.children.get(k)).copied() {
                self.set_station(child, Some(station), site);
            }
        }
        self.emit(site, Event::Dock { ship: id, station });
        if action != Some(true) {
            site.restock(self, id);
        }
        site.dock_complete(self, id, station, action);
        true
    }
    /// Sector snapshots ships, then tests stations in registration order. A site
    /// refusal consumes that candidate pass in C#; no second station is tried.
    pub fn docks(&mut self, sector: i16, now: f64, scratch: &mut Scratch, site: &mut impl Site) {
        self.with_snapshot(|w| w.docks_inner(sector, now, scratch, site));
    }
    fn docks_inner(&mut self, sector: i16, now: f64, scratch: &mut Scratch, site: &mut impl Site) {
        scratch.candidates.clear();
        scratch.candidates.extend_from_slice(self.members(sector));
        for k in 0..scratch.candidates.len() {
            let id = scratch.candidates[k];
            let Some(s) = self.ship(id) else {
                continue;
            };
            if s.dead()
                || s.parent.is_some()
                || s.mission.is_none()
                || s.station.is_some()
                || s.side.is_none()
                || now - s.last_warp < 2.0
                || now - s.last_launch < 8.0
            {
                continue;
            }
            for si in 0..self.stations.len() {
                let st = self.stations[si];
                if st.sector != sector {
                    continue;
                }
                // Only an actual arrival reaches the site. Diagnostics for
                // refused geometric/type/side candidates are emitted by dock_at.
                let side = self.ship(id).and_then(|s| s.side);
                if self.dock_arrival(id, st.id, now, site) {
                    self.dock_commit(id, st.id, side.expect("sided arrival"), now, site);
                    break;
                }
            }
        }
    }
    /// Host drain: ship rescue credits/notices precede destination lookup;
    /// station rescue uses the touched station, probe rescue uses home lookup.
    /// FedSrv.CPP:13033-13076; Server.Docking.cs:781-1020.
    pub fn rescue(
        &mut self,
        pod: u64,
        rescuer: Option<u64>,
        station: Option<u64>,
        now: f64,
        site: &mut impl Site,
    ) -> bool {
        if self.ship(pod).is_none_or(|s| s.mission.is_none()) {
            return false;
        }
        self.emit(site, Event::Rescue { pod, rescuer });
        site.rescued(self, pod, rescuer);
        if rescuer.is_none() && station.is_none() {
            self.emit(site, Event::ResetWarp { ship: pod });
        }
        let Some(dest) = station.or_else(|| self.home(pod)) else {
            return false;
        };
        self.place_at_station(pod, dest, now, site)
    }
    pub fn place_at_station(
        &mut self,
        pod: u64,
        dest: u64,
        now: f64,
        site: &mut impl Site,
    ) -> bool {
        let Some(st) = self.station(dest).copied() else {
            return false;
        };
        self.move_to(pod, st.sector, site);
        let n = self.ship(pod).map_or(0, |s| s.children.len());
        for k in 0..n {
            if let Some(c) = self.ship(pod).and_then(|s| s.children.get(k)).copied() {
                self.set_station(c, Some(dest), site);
            }
        }
        self.set_station(pod, Some(dest), site);
        for k in 0..n {
            if let Some(c) = self.ship(pod).and_then(|s| s.children.get(k)).copied()
                && let Some(s) = self.ship_mut(c)
            {
                s.last_dock = now;
            }
        }
        if let Some(s) = self.ship_mut(pod) {
            s.last_dock = now;
        }
        true
    }
    /// LandOnCarrierEvent: host restock first, three jitter draws, preincrement
    /// round-robin slot then pose and relaunch callback. No docking membership.
    pub fn relaunch(
        &mut self,
        lander: u64,
        carrier: u64,
        bay: Option<&Bay>,
        speed: f32,
        rng: &mut impl SpreadRandom,
        site: &mut impl Site,
    ) -> bool {
        if self.ship(lander).is_none_or(|s| s.mission.is_none()) || self.ship(carrier).is_none() {
            return false;
        }
        self.emit(site, Event::Landing { lander, carrier });
        site.restock(self, lander);
        let Some(c) = self.ship(carrier) else {
            return false;
        };
        let o = c.equipment.kinematics.orientation;
        let mut p = c.position;
        let jitter = Vector(std::array::from_fn(|_| {
            (rng.next_double() * 2.0 - 1.0) as f32 * 0.5
        }));
        p = p + jitter;
        let mut v = c.equipment.kinematics.velocity;
        let cr = c.radius();
        let lr = self.ship(lander).expect("lander").radius();
        let slots = bay.map_or(0, |b| b.launches.len());
        let slot;
        let new_o = if slots == 0 {
            slot = -1;
            let back = o.backward();
            p = p - back * (cr + lr + speed * 0.5);
            v = v - back * speed;
            o
        } else {
            let c = self.ship_mut(carrier).expect("carrier");
            c.next_launch_slot = (c.next_launch_slot + 1) % slots;
            slot = c.next_launch_slot as i32;
            let launch = bay.expect("launch bay").launches[slot as usize];
            p = p + o.times(Vector(launch.position));
            let forward = o.times(Vector(launch.direction));
            p = p + forward * (lr + speed * 0.5);
            v = v + forward * speed;
            face_forward(forward)
        };
        if let Some(l) = self.ship_mut(lander) {
            l.position = p;
            l.equipment.kinematics.velocity = v;
            l.equipment.kinematics.orientation = new_o;
        }
        self.emit(
            site,
            Event::Relaunch {
                lander,
                carrier,
                slot,
            },
        );
        true
    }
}
impl Scratch {
    /// Station rescue is the ELSE of class landing capability, station-major
    /// order. Its done set is fresh per invocation and independent of ship done.
    pub fn station_rescue_pairs(&mut self, w: &mut World, sector: i16, site: &mut impl Site) {
        self.station_done.clear();
        for si in 0..w.stations.len() {
            let st = w.stations[si];
            if st.sector != sector || st.dead || st.capabilities & STATION_RESCUE == 0 {
                continue;
            }
            for i in 0..w.members(sector).len() {
                let Some(s) = w.members(sector).get(i).and_then(|&id| w.ship(id)) else {
                    continue;
                };
                if !s.flying()
                    || s.sector != Some(sector)
                    || s.mission.is_none()
                    || s.side.is_none()
                    || self.station_done.contains(&s.id)
                    || !s.has(LIFE_POD)
                {
                    continue;
                }
                let need = if s.has(FIGHTER) { LAND } else { CAPITAL_LAND };
                if st.capabilities & need != 0 || s.side != Some(st.side) {
                    continue;
                }
                let radius = s.radius() + st.radius;
                if (s.position - st.position).length_squared() > radius * radius {
                    continue;
                }
                let pod = s.id;
                w.emit(site, Event::RescueAttempt { pod, rescuer: None });
                if site.rescue_allowed(w, pod, None) {
                    self.station_rescues.push((pod, Some(st.id)));
                    self.station_done.push(pod);
                }
            }
        }
    }
    /// Probe order/eligibility from Sector.ProbeRescuePass (Igc/shipIGC.cpp:899-907).
    /// H42 supplies current live static probe records; activation time is ignored.
    pub fn probe_rescue_pairs(
        &mut self,
        w: &mut World,
        sector: i16,
        dt: f32,
        probes: &[RescueProbe],
        site: &mut impl Site,
    ) {
        for i in 0..w.members(sector).len() {
            let Some(s) = w.members(sector).get(i).and_then(|&id| w.ship(id)) else {
                continue;
            };
            if !s.flying()
                || s.sector != Some(sector)
                || s.mission.is_none()
                || s.side.is_none()
                || !s.has(LIFE_POD)
            {
                continue;
            }
            let pod = s.id;
            if self.rescues.iter().any(|p| p.0 == pod)
                || self.station_rescues.iter().any(|p| p.0 == pod)
            {
                continue;
            }
            for p in probes {
                let Some(s) = w.ship(pod) else {
                    break;
                };
                if !p.live || p.sector != sector || p.capabilities & 0x6000 == 0 {
                    continue;
                }
                if p.capabilities & 0x4000 == 0
                    && !(p.capabilities & 0x2000 != 0
                        && p.side
                            .is_some_and(|side| site.probe_allied(side, s.side.expect("sided"))))
                {
                    continue;
                }
                let rel = s.position - p.position;
                let start = rel - s.equipment.kinematics.velocity * dt;
                let travel = s.equipment.kinematics.velocity * dt;
                let l = travel.length_squared();
                let t = if l == 0.0 {
                    0.0
                } else {
                    (-dot(start, travel) / l).clamp(0.0, 1.0)
                };
                let radius = s.radius() + p.radius;
                if (start + travel * t).length_squared() > radius * radius {
                    continue;
                }
                w.emit(site, Event::RescueAttempt { pod, rescuer: None });
                if site.rescue_allowed(w, pod, None) {
                    self.station_rescues.push((pod, None));
                    break;
                }
            }
        }
    }
    pub fn carrier_landings(&mut self, w: &mut World, sector: i16, site: &mut impl Site) {
        self.candidates.clear();
        self.candidates.extend(
            w.members(sector)
                .iter()
                .copied()
                .filter(|&id| w.ship(id).is_some_and(|s| s.flying() && s.side.is_some())),
        );
        for i in 0..self.candidates.len() {
            for j in i + 1..self.candidates.len() {
                let (a, b) = (self.candidates[i], self.candidates[j]);
                let (Some(sa), Some(sb)) = (w.ship(a), w.ship(b)) else {
                    continue;
                };
                if sa.side != sb.side {
                    continue;
                }
                let (carrier, lander) = if sa.has(CARRIER) && sb.has(LAND_ON_CARRIER) {
                    (a, b)
                } else if sb.has(CARRIER) && sa.has(LAND_ON_CARRIER) {
                    (b, a)
                } else {
                    continue;
                };
                let r = (sa.equipment.hull.length.value() + sb.equipment.hull.length.value()) * 0.5;
                if (sa.position - sb.position).length_squared() > r * r {
                    continue;
                }
                if !site.carrier_inside(w, lander, carrier) {
                    continue;
                }
                // Host resolves the actual launch geometry and calls relaunch here.
                w.emit(site, Event::Landing { lander, carrier });
            }
        }
    }
}
#[derive(Clone, Copy, Debug)]
pub struct RescueProbe {
    pub position: Vector,
    pub radius: f32,
    pub side: Option<i16>,
    pub capabilities: i16,
    pub sector: i16,
    pub live: bool,
}

impl World {
    /// Original Station.Launch pose. Native Igc/stationIGC.cpp:277-379.
    /// Three jitter draws always; NPC no-slot ripcord base uses two extra f64
    /// spherical draws. Slot repeat <=0.1 s uses .85 exit clearance.
    pub fn launch_pose(
        &mut self,
        id: u64,
        station: u64,
        bay: Option<&Bay>,
        now: f64,
        speed: f32,
        rng: &mut impl SpreadRandom,
    ) -> bool {
        let (Some(i), Some(si)) = (
            self.index(id),
            self.stations.iter().position(|s| s.id == station),
        ) else {
            return false;
        };
        let s = &self.ships[i];
        let st = &mut self.stations[si];
        let mut position = Vector(std::array::from_fn(|_| {
            (rng.next_double() * 10.0 - 5.0) as f32
        }));
        let orientation = st.orientation;
        let radius = s.radius();
        let count = bay.map_or(0, |b| b.launches.len());
        let forward = if count == 0 {
            let forward = if s.pilot_type < 10 && st.capabilities & 8 != 0 {
                let z = rng.next_double() * 2.0 - 1.0;
                let angle = rng.next_double() * 2.0 * std::f64::consts::PI;
                let r = (1.0 - z * z).sqrt();
                Vector([(r * angle.cos()) as f32, (r * angle.sin()) as f32, z as f32])
            } else {
                let mut direction = st.launch_position;
                st.launch_position += 1;
                if direction == 4 {
                    st.launch_position = 0;
                    direction = 0;
                }
                match direction {
                    1 => Vector(orientation.0[1]),
                    2 => -Vector(orientation.0[0]),
                    3 => -Vector(orientation.0[1]),
                    _ => Vector(orientation.0[0]),
                }
            };
            position = position + forward * (st.radius + radius + speed * 0.5 + 5.0);
            forward
        } else {
            let slot = bay.expect("launch geometry").launches[st.launch_position % count];
            position = position + orientation.times(Vector(slot.position));
            let forward = orientation.times(Vector(slot.direction));
            position = position
                + forward
                    * (radius
                        + speed
                            * if now - st.last_launch <= 0.1 {
                                0.85
                            } else {
                                0.5
                            }
                        + 5.0);
            st.launch_position = (st.launch_position + 1) % count;
            forward
        };
        let s = &mut self.ships[i];
        s.equipment
            .kinematics
            .orientation
            .set(forward, orientation.forward());
        s.position = position + st.position;
        s.equipment.kinematics.velocity = forward * speed;
        s.equipment.kinematics.turn_rates = [0.0; 3];
        s.last_launch = now;
        st.last_launch = now;
        true
    }
    /// Original Ship.RepairAndRefuel, native Igc/stationIGC.cpp:449-489.
    /// The host calls this only for a started mission and an independent pilot.
    pub fn repair_for_launch(&mut self, id: u64, capabilities: i16) {
        let Some(s) = self.ship_mut(id) else {
            return;
        };
        for p in &mut s.equipment.parts {
            if p.mounted_fraction < 1.0 {
                p.mounted_fraction = 1.0;
            }
        }
        if capabilities & 0x40 != 0 {
            s.fraction = 1.0;
        }
        if s.equipment
            .parts
            .iter()
            .any(|p| p.equipment == crate::data::core_parts::Equipment::Shield)
        {
            s.equipment.shield_fraction = 1.0;
        }
        if let Some(a) = s.equipment.afterburner.as_mut() {
            a.mounted_fraction = 1.0;
            if a.active {
                a.active = false;
                a.power = 0.0;
            }
        }
        if capabilities & 0x100 != 0 {
            let ammo = s.equipment.hull.max_ammo;
            // C# unchecked float-to-short conversion truncates through Int32.
            let fuel = s.equipment.hull.max_fuel.value() as i32 as i16;
            s.equipment.set_ammo(ammo as i32);
            s.equipment.set_fuel(fuel as f32);
            for p in &mut s.equipment.parts {
                if let Some(kind) = p.pack_type {
                    p.amount = if kind == 0 { ammo } else { fuel };
                }
            }
        }
        s.equipment.energy = s.equipment.effective_max_energy();
    }
    /// UndockShipState intentionally ignores ChangeStation's bool in C#.
    /// The host's command dispatcher owns the launch permission gate (H56).
    pub fn undock(
        &mut self,
        id: u64,
        bay: Option<&Bay>,
        now: f64,
        speed: f32,
        rng: &mut impl SpreadRandom,
        site: &mut impl Site,
    ) -> bool {
        let Some(station) = self.ship(id).and_then(|s| s.station) else {
            return false;
        };
        let Some(st) = self.station(station).copied() else {
            return false;
        };
        self.move_to(id, st.sector, site);
        if self.started
            && self
                .ship(id)
                .is_some_and(|s| s.mission.is_some() && s.parent.is_none())
        {
            self.repair_for_launch(id, st.capabilities);
            site.launch_repair(self, id, station);
        }
        self.set_station(id, None, site);
        let n = self.ship(id).map_or(0, |s| s.children.len());
        for k in 0..n {
            if let Some(child) = self.ship(id).and_then(|s| s.children.get(k)).copied() {
                self.set_station(child, None, site);
            }
        }
        let ok = self.launch_pose(id, station, bay, now, speed, rng);
        if let Some(s) = self.ship_mut(id) {
            s.last_launch = now;
        }
        self.emit(
            site,
            Event::Launch {
                ship: id,
                station,
                slot: self
                    .station(station)
                    .map_or(-1, |s| s.launch_position as i32),
            },
        );
        ok
    }
}

/// C# allied-pod fallback: highest-id free visible buyable hull, then the
/// commerce owner's successor. Native FedSrv.CPP:13273-13285. Eligibility and
/// successor resolution use the caller's current station/side tech tables.
pub fn free_home_hull(hulls: &[Hull], can_buy: impl Fn(&Hull) -> bool) -> Option<&Hull> {
    hulls
        .iter()
        .filter(|h| h.group_id >= 0 && h.price <= 0 && can_buy(h))
        .max_by_key(|h| h.hull_id)
}
impl World {
    /// Server.PerformAlliedLifepodRedirect: first LIVING own restart in mission
    /// order, selected free successor hull, parent then children station latch.
    /// C# intentionally retains its current sector and existing dock clocks.
    pub fn rehome_allied_pod(&mut self, id: u64, site: &mut impl Site) -> bool {
        let Some(s) = self.ship(id) else {
            return false;
        };
        let (Some(mission), Some(side)) = (s.mission, s.side) else {
            return false;
        };
        let home = self.sectors.iter().find_map(|(sector, _)| {
            self.stations
                .iter()
                .find(|st| {
                    st.sector == *sector
                        && st.mission == mission
                        && st.side == side
                        && !st.dead
                        && st.capabilities & RESTART != 0
                })
                .map(|s| s.id)
        });
        let Some(home) = home else {
            return false;
        };
        let now = self.mission_time;
        if let Some(i) = self.index(id)
            && let Some(h) = site.redirect_hull(self, id, home)
            && h.hull_id != self.ships[i].equipment.hull.hull_id
        {
            self.ships[i].change_hull(h, now);
            self.emit(site, Event::Hull { ship: id });
        }
        self.set_station(id, Some(home), site);
        let n = self.ship(id).map_or(0, |s| s.children.len());
        for k in 0..n {
            if let Some(c) = self.ship(id).and_then(|s| s.children.get(k)).copied() {
                self.set_station(c, Some(home), site);
            }
        }
        true
    }
}
