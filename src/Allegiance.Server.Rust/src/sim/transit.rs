//! RS-H44 warp and ripcord. Native citations and explicit C# policies are in
//! docs/parity/rs-h44-transit.csv. H43 owns ships, equipment and ordered sector
//! registries; this module owns only transit metadata. H36/H39 call the pass or
//! contact entrypoints at their existing boundaries. No backend is enabled.
//! Identities are generation-qualified opaque host handles, not wire IDs.
//! Reusable scratch belongs to each (possibly nested) invocation; growth at a
//! new high water mark never truncates ships, routes, anchors or notifications.
pub mod cone;
pub mod exit;
mod ripcord;
use crate::sim::{
    dock::{self, World},
    fire::SpreadRandom,
    motion::Vector,
};
pub use ripcord::{Anchor, AnchorKind, Probe};
/// The float/double operation is part of the observable RNG contract.
pub trait Random: SpreadRandom {
    fn next_single(&mut self) -> f32;
}
impl Random for crate::data::net_random::NetRandom {
    fn next_single(&mut self) -> f32 {
        loop {
            let x = self.next_double() as f32;
            if x < 1.0 {
                return x;
            }
        }
    }
}
pub const DRONE_RIP: i32 = 0x1000;
pub const WEAPONS: i32 = 0xc000;
pub(crate) fn dot(a: Vector, b: Vector) -> f32 {
    a.0[0] * b.0[0] + a.0[1] * b.0[1] + a.0[2] * b.0[2]
}
#[derive(Clone, Copy, Debug)]
pub struct Warp {
    pub id: i16,
    pub sector: i16,
    pub destination: Option<i16>,
    pub partner: i16,
    pub position: Option<Vector>,
    pub forward: Vector,
    pub radius: f32,
    pub mass_limit: f32,
}
#[derive(Clone, Copy, Debug, PartialEq, Eq, Default)]
pub enum WarpState {
    NoUpdate = 0,
    Waiting = 1,
    #[default]
    Ready = 2,
}
#[derive(Clone, Copy, Debug)]
pub struct Flight {
    pub id: u64,
    pub npc: bool,
    pub warp_state: WarpState,
    pub next_warp: f64,
    pub arrival: i16,
    pub intended: i16,
    pub guard_blocks: u32,
    pub ripcord: Option<Anchor>,
    pub time_left: f32,
    pub ripcord_factor: f32,
    pub flag: bool,
    pub command_probe: Option<u64>,
    /// Already resolved through the current IIgcSite.GetCluster visibility seam.
    pub goal: Option<(i16, Vector)>,
    pub layer_sector: Option<i16>,
    cached: bool,
    nav_key: Option<(i16, i16, u64)>,
    nav_warp: Option<i16>,
    nav_goal: Option<Vector>,
}
impl Flight {
    pub fn new(id: u64) -> Self {
        Self {
            id,
            npc: false,
            warp_state: WarpState::Ready,
            next_warp: f64::NEG_INFINITY,
            arrival: -1,
            intended: -1,
            guard_blocks: 0,
            ripcord: None,
            time_left: 0.0,
            ripcord_factor: 1.0,
            flag: false,
            command_probe: None,
            goal: None,
            layer_sector: None,
            cached: false,
            nav_key: None,
            nav_warp: None,
            nav_goal: None,
        }
    }
    /// Native fsship.cpp:1185-1191; C# uses one mission clock for both arms.
    pub fn accepted_update(&mut self, now: f64) {
        if self.npc {
            return;
        }
        match self.warp_state {
            WarpState::NoUpdate => {
                self.warp_state = WarpState::Waiting;
                self.next_warp = now + 2.0;
            }
            WarpState::Waiting if now >= self.next_warp => self.warp_state = WarpState::Ready,
            _ => {}
        }
    }
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Denial {
    Missing,
    Dead,
    NoMission,
    NoSector,
    NotReady,
    Cooldown,
    Mass,
    Guard,
    Layer,
    NotStarted,
    NoSide,
    Boarded,
    Docked,
    Flag,
    NoRipcord,
    NoAnchor,
    IllegalAnchor,
    Energy,
}
#[derive(Clone, Copy, Debug)]
pub enum Event {
    Approach {
        ship: u64,
        warp: Option<i16>,
        goal: Option<Vector>,
    },
    EnterAleph {
        ship: u64,
        warp: i16,
    },
    ExitPlacement {
        ship: u64,
        warp: i16,
        error: f32,
        roll: f32,
    },
    Leave {
        ship: u64,
        sector: i16,
    },
    Enter {
        ship: u64,
        sector: i16,
    },
    Warped {
        ship: u64,
        from: i16,
        to: i16,
    },
    ChangeCluster {
        ship: u64,
        from: Option<i16>,
        to: i16,
    },
    Start {
        ship: u64,
        anchor: Anchor,
        requested: i16,
        first: bool,
    },
    Cancel {
        ship: u64,
    },
    Teleport {
        ship: u64,
        anchor: Anchor,
    },
    Abort {
        ship: u64,
        reason: Denial,
    },
    Denied {
        ship: u64,
        reason: Denial,
    },
}
/// Ordered synchronous site observations. A host can mutate both owners here;
/// subsequent participants and anchor resolution read the resulting live state.
pub trait Site {
    fn event(&mut self, _transit: &mut Transit, _world: &mut World, _event: Event) {}
    fn friendly(&self, a: i16, b: i16) -> bool {
        a == b
    }
    /// Server.FindRipcordModel consults actual Side.AllyGroup only, whereas
    /// ContinueRipcord also admits the Mission.AlliedSidePairs override.
    fn allied(&self, a: i16, b: i16) -> bool {
        a == b
    }
    /// Native scan/discovery eligibility is supplied by H50/visibility owner.
    fn can_see_warp(&self, _world: &World, _ship: u64, _warp: Warp) -> bool {
        true
    }
    /// RepositionForLaunch, already owned by H43, including bay geometry/RNG.
    fn launch(
        &mut self,
        world: &mut World,
        ship: u64,
        station: u64,
        now: f64,
        speed: f32,
        rng: &mut impl Random,
    ) {
        world.launch_pose(ship, station, None, now, speed, rng);
    }
    /// C# site may return false and queue host use, or keep zero for retry.
    fn use_ripcord(
        &mut self,
        _transit: &mut Transit,
        _world: &mut World,
        _ship: u64,
        _anchor: Anchor,
    ) -> Use {
        Use::Immediate
    }
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Use {
    Immediate,
    Consumed,
    Retry,
    Queue,
}
#[derive(Default, Debug)]
pub struct Scratch {
    ships: Vec<u64>,
    frontier: Vec<(i16, i16)>,
    visited: Vec<i16>,
}
#[derive(Debug)]
pub struct Transit {
    pub warps: Vec<Warp>,
    /// Mission sector order and each destination's model clock.
    pub sectors: Vec<(i16, f64)>,
    flights: Vec<Flight>,
    identities: Vec<(AnchorKind, u64, i16)>,
    pub probes: Vec<Probe>,
    /// Peer registration order is separate from physical slot order (tier 4).
    pub peers: Vec<u64>,
    pub reentry_guard: bool,
    pub seen_routing: bool,
    pub allow_allied: bool,
    pub started: bool,
    pub exit_warp_speed: f32,
    pub exit_station_speed: f32,
    pub pending_teleports: Vec<(i16, u64)>,
    drain_scratch: Vec<Vec<u64>>,
    pub pending_aborts: Vec<u64>,
}
impl Default for Transit {
    fn default() -> Self {
        Self {
            warps: Vec::new(),
            sectors: Vec::new(),
            flights: Vec::new(),
            identities: Vec::new(),
            probes: Vec::new(),
            peers: Vec::new(),
            reentry_guard: false,
            seen_routing: false,
            allow_allied: false,
            started: true,
            exit_warp_speed: 15.0,
            exit_station_speed: 50.0,
            pending_teleports: Vec::new(),
            drain_scratch: Vec::new(),
            pending_aborts: Vec::new(),
        }
    }
}
impl Transit {
    /// Bind a generation-qualified owner handle to its protocol object ID at
    /// registration. Default fixtures use a handle whose low short is that ID.
    pub fn bind_identity(&mut self, kind: AnchorKind, handle: u64, wire_id: i16) {
        if let Some(x) = self
            .identities
            .iter_mut()
            .find(|x| x.0 == kind && x.1 == handle)
        {
            x.2 = wire_id;
        } else {
            self.identities.push((kind, handle, wire_id));
        }
    }
    pub fn unbind_identity(&mut self, kind: AnchorKind, handle: u64) {
        self.identities.retain(|x| x.0 != kind || x.1 != handle);
    }
    pub fn object_id(&self, kind: AnchorKind, handle: u64) -> i16 {
        self.identities
            .iter()
            .find(|x| x.0 == kind && x.1 == handle)
            .map_or(handle as i16, |x| x.2)
    }
    pub fn register(&mut self, flight: Flight) {
        match self.flights.binary_search_by_key(&flight.id, |s| s.id) {
            Ok(i) => self.flights[i] = flight,
            Err(i) => self.flights.insert(i, flight),
        }
    }
    pub fn retire(&mut self, id: u64) {
        self.unbind_identity(AnchorKind::Ship, id);
        if let Ok(i) = self.flights.binary_search_by_key(&id, |s| s.id) {
            self.flights.remove(i);
        }
        self.peers.retain(|&s| s != id);
    }
    pub fn flight(&self, id: u64) -> Option<&Flight> {
        self.flights
            .binary_search_by_key(&id, |s| s.id)
            .ok()
            .map(|i| &self.flights[i])
    }
    pub fn flight_mut(&mut self, id: u64) -> Option<&mut Flight> {
        self.flights
            .binary_search_by_key(&id, |s| s.id)
            .ok()
            .map(|i| &mut self.flights[i])
    }
    pub fn warp(&self, id: i16) -> Option<Warp> {
        self.warps.iter().find(|w| w.id == id).copied()
    }
    fn emit(&mut self, world: &mut World, site: &mut impl Site, event: Event) {
        site.event(self, world, event);
    }
    fn deny(&mut self, world: &mut World, site: &mut impl Site, ship: u64, reason: Denial) -> bool {
        self.emit(world, site, Event::Denied { ship, reason });
        false
    }
    /// C# Sector.FindPathToward BFS, native common.cpp:904-1002. Registration
    /// ties, start-sector exclusion, dangling edges and seen filters are exact.
    pub fn route(
        &self,
        world: &World,
        ship: u64,
        from: i16,
        to: i16,
        scratch: &mut Scratch,
        site: &impl Site,
    ) -> Option<i16> {
        if from == to {
            return None;
        }
        scratch.frontier.clear();
        scratch.visited.clear();
        scratch.visited.push(from);
        self.expand(world, ship, from, None, scratch, site);
        let mut i = 0;
        while i < scratch.frontier.len() {
            let (sector, first) = scratch.frontier[i];
            i += 1;
            if sector == to {
                return Some(first);
            }
            self.expand(world, ship, sector, Some(first), scratch, site);
        }
        None
    }
    fn expand(
        &self,
        world: &World,
        ship: u64,
        sector: i16,
        first: Option<i16>,
        s: &mut Scratch,
        site: &impl Site,
    ) {
        for &w in &self.warps {
            if w.sector != sector {
                continue;
            }
            if let Some(dest) = w.destination
                && (!self.seen_routing || site.can_see_warp(world, ship, w))
                && !s.visited.contains(&dest)
            {
                s.visited.push(dest);
                s.frontier.push((dest, first.unwrap_or(w.id)));
            }
        }
    }
    /// CrossClusterWarpGoal retains hits AND misses until source/target/view
    /// changes (P324/P923 C# policy). Caller supplies H50's exact view revision.
    pub fn approach(
        &mut self,
        world: &mut World,
        id: u64,
        target: i16,
        view: u64,
        scratch: &mut Scratch,
        site: &mut impl Site,
    ) -> Option<Vector> {
        let source = world.ship(id).and_then(|s| s.mission.and(s.sector));
        if !self.sectors.iter().any(|s| s.0 == target) || source.is_none() {
            self.emit(
                world,
                site,
                Event::Approach {
                    ship: id,
                    warp: None,
                    goal: None,
                },
            );
            return None;
        }
        let key = (
            source.unwrap(),
            target,
            if self.seen_routing { view } else { 0 },
        );
        let f = *self.flight(id)?;
        let (warp, goal) = if f.cached && f.nav_key == Some(key) {
            (f.nav_warp, f.nav_goal)
        } else {
            let w = self
                .route(world, id, key.0, target, scratch, site)
                .and_then(|w| self.warp(w));
            if w.is_some_and(|w| w.position.is_none()) {
                return None;
            }
            let w_id = w.map(|w| w.id);
            let goal = w.and_then(|w| w.position);
            let f = self.flight_mut(id).unwrap();
            f.cached = true;
            f.nav_key = Some(key);
            f.nav_warp = w_id;
            f.nav_goal = goal;
            (w_id, goal)
        };
        if let Some(w) = warp {
            self.flight_mut(id).unwrap().intended = w;
        }
        self.emit(
            world,
            site,
            Event::Approach {
                ship: id,
                warp,
                goal,
            },
        );
        goal
    }
    /// Native callback entry. H39's queue contact deliberately bypasses the
    /// legacy pass's cooldown/latch/layer/cone gates, just like Sector.TickOrder.
    pub fn hit_warp(
        &mut self,
        world: &mut World,
        id: u64,
        warp: i16,
        rng: &mut impl Random,
        site: &mut impl Site,
    ) -> bool {
        let Some(w) = self.warp(warp) else {
            return self.deny(world, site, id, Denial::Missing);
        };
        let Some(dest) = w.destination else {
            return self.deny(world, site, id, Denial::Missing);
        };
        let Some(partner) = self
            .warps
            .iter()
            .find(|p| p.sector == dest && p.id == w.partner)
            .copied()
        else {
            return self.deny(world, site, id, Denial::Missing);
        };
        let Some(s) = world.ship(id) else {
            return false;
        };
        if s.dead() {
            return self.deny(world, site, id, Denial::Dead);
        }
        let Some(from) = s.sector else {
            return self.deny(world, site, id, Denial::NoSector);
        };
        let Some(f) = self.flight(id).copied() else {
            return false;
        };
        if !f.npc && f.warp_state != WarpState::Ready {
            return self.deny(world, site, id, Denial::NotReady);
        }
        let mass = s.equipment.hull.mass.value();
        if !(mass <= w.mass_limit || w.mass_limit < 0.0 || (f.npc && w.mass_limit > 0.0)) {
            return self.deny(world, site, id, Denial::Mass);
        }
        let p = exit::aleph(
            w,
            partner,
            s.position,
            s.equipment.kinematics.velocity,
            mass,
            s.radius(),
            self.exit_warp_speed,
            rng,
        );
        let now = world.mission_time;
        let clock = self
            .sectors
            .iter()
            .find(|s| s.0 == dest)
            .map_or(0.0, |s| s.1);
        let s = world.ship_mut(id).unwrap();
        s.position = p.position;
        s.equipment.kinematics.velocity = p.velocity;
        s.equipment.kinematics.orientation = p.orientation;
        s.equipment.kinematics.turn_rates[2] += p.roll_delta;
        self.flight_mut(id).unwrap().arrival = partner.id;
        // ServerHost applies pose BEFORE removing/adding. Sector callbacks see
        // the original back-reference until reassignment, just as C# does.
        self.emit(
            world,
            site,
            Event::ExitPlacement {
                ship: id,
                warp,
                error: p.error,
                roll: p.roll_delta,
            },
        );
        if let Some((_, members)) = world.sectors.iter_mut().find(|s| s.0 == from) {
            members.retain(|&x| x != id);
        }
        self.emit(
            world,
            site,
            Event::Leave {
                ship: id,
                sector: from,
            },
        );
        if let Some((_, members)) = world.sectors.iter_mut().find(|s| s.0 == dest)
            && !members.contains(&id)
        {
            members.push(id);
        }
        self.emit(
            world,
            site,
            Event::Enter {
                ship: id,
                sector: dest,
            },
        );
        if let Some(s) = world.ship_mut(id) {
            s.sector = Some(dest);
            s.equipment.last_update = clock;
            s.equipment.state_m &= !WEAPONS;
            s.last_warp = now;
        }
        if let Some(f) = self.flight_mut(id)
            && !f.npc
        {
            f.warp_state = WarpState::NoUpdate;
        }
        self.emit(
            world,
            site,
            Event::Warped {
                ship: id,
                from,
                to: dest,
            },
        );
        if from != dest {
            self.emit(
                world,
                site,
                Event::ChangeCluster {
                    ship: id,
                    from: Some(from),
                    to: dest,
                },
            );
        }
        true
    }
    /// Original Sector.ResolveAlephShip entry; snapshot taken by aleph_pass.
    #[allow(clippy::too_many_arguments)]
    pub fn aleph_ship(
        &mut self,
        world: &mut World,
        id: u64,
        sector: i16,
        now: f64,
        dt: f32,
        rng: &mut impl Random,
        site: &mut impl Site,
    ) {
        let Some(s) = world.ship(id) else {
            return;
        };
        if s.dead() || s.mission.is_none() {
            return;
        }
        let Some(f) = self.flight(id).copied() else {
            return;
        };
        if !f.npc && f.warp_state != WarpState::Ready {
            return;
        }
        if !f.npc && now - s.last_warp < 2.0 {
            return;
        }
        let radius = s.radius();
        let position = s.position;
        if self.reentry_guard && !f.npc && f.arrival >= 0 {
            let arrival = self
                .warps
                .iter()
                .find(|w| w.sector == sector && w.id == f.arrival);
            let cleared = arrival
                .and_then(|w| w.position.map(|p| (p, w.radius)))
                .is_none_or(|(p, r)| {
                    let d = position - p;
                    let distance = 2.0 * (r + radius);
                    d.length_squared() > distance * distance
                });
            if cleared {
                self.flight_mut(id).unwrap().arrival = -1;
            }
        }
        if f.layer_sector == s.sector {
            return;
        }
        let end = position;
        let start = end - s.equipment.kinematics.velocity * dt;
        for i in 0..self.warps.len() {
            let w = self.warps[i];
            if w.sector != sector || w.position.is_none() || w.destination.is_none() {
                continue;
            }
            let f = *self.flight(id).unwrap();
            if self.reentry_guard && !f.npc && f.arrival == w.id && f.intended != w.id {
                self.flight_mut(id).unwrap().guard_blocks += 1;
                self.deny(world, site, id, Denial::Guard);
                continue;
            }
            if cone::Cone::new(w).sweep(start, end, radius).is_some() {
                self.emit(
                    world,
                    site,
                    Event::EnterAleph {
                        ship: id,
                        warp: w.id,
                    },
                );
                self.hit_warp(world, id, w.id, rng, site);
                break;
            }
        }
    }
    #[allow(clippy::too_many_arguments)]
    pub fn aleph_pass(
        &mut self,
        world: &mut World,
        sector: i16,
        now: f64,
        dt: f32,
        scratch: &mut Scratch,
        rng: &mut impl Random,
        site: &mut impl Site,
    ) {
        if !self
            .warps
            .iter()
            .any(|w| w.sector == sector && w.position.is_some())
        {
            return;
        }
        scratch.ships.clear();
        if let Some((_, members)) = world.sectors.iter().find(|s| s.0 == sector) {
            scratch.ships.extend_from_slice(members);
        }
        world.with_snapshot(|world| {
            for &id in &scratch.ships {
                self.aleph_ship(world, id, sector, now, dt, rng, site);
            }
        });
    }
    /// Server.MoveShipToSector idempotent relocation, recursive child order;
    /// clocks/weapons are intentionally unchanged on this C# ripcord path.
    pub fn move_to(&mut self, world: &mut World, id: u64, to: i16, site: &mut impl Site) {
        let Some(s) = world.ship(id) else {
            return;
        };
        let from = s.sector;
        let n = s.children.len();
        if from != Some(to)
            && let Some((_, list)) = world.sectors.iter_mut().find(|s| Some(s.0) == from)
        {
            let removed = list.contains(&id);
            list.retain(|&x| x != id);
            if removed {
                self.emit(
                    world,
                    site,
                    Event::Leave {
                        ship: id,
                        sector: from.unwrap(),
                    },
                );
            }
        }
        if let Some((_, list)) = world.sectors.iter_mut().find(|s| s.0 == to)
            && !list.contains(&id)
        {
            list.push(id);
            self.emit(
                world,
                site,
                Event::Enter {
                    ship: id,
                    sector: to,
                },
            );
        }
        world.ship_mut(id).unwrap().sector = Some(to);
        for k in 0..n {
            if let Some(child) = world.ship(id).and_then(|s| s.children.get(k)).copied() {
                self.move_to(world, child, to, site);
            }
        }
        if from != Some(to) {
            self.emit(world, site, Event::ChangeCluster { ship: id, from, to });
        }
    }
}
