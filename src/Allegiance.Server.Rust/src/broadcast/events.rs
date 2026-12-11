//! RS-H63 combat, status and periodic output. One simulation owner supplies
//! frozen inputs in registration order. All offers copy into H60 snapshots;
//! no live model or borrowed packet escapes a call.
//!
//! Native schedule: FedSrv/FedSrv.CPP:4237-4254; status batches:
//! FedSrv/fsship.cpp:817-915. Thin-client fire/feedback, P992/P993/P994,
//! P1094 collision rosters and HUD-17 pooling are C# port designs, not new
//! native rules. Full source/rule accounting: docs/parity/rs-h63-events.csv.

mod encode;
mod gunfire;
mod periodic;
pub use periodic::{asset_mask, warning};
mod schedule;
mod ships;
use crate::broadcast::{
    pose,
    publisher::{Builder, Category},
};
use crate::wire::extensions::{CollisionEvent, ExplosionEvent, ProjectileHullHit, VictimDamaged};
use crate::wire::frame;
pub use schedule::{Phase, Schedule, Step};
pub use ships::{PoseStage, ShipStates};

/// Immutable scalar ship view. H35–H58/H61/H62 own simulation and poses.
#[derive(Clone, Debug)]
pub struct Ship {
    pub view: pose::Ship,
    pub hull_id: i16,
    pub name: [u8; 25],
    pub parts: Vec<u8>,
    pub speed_limit: f32,
    pub cloaking: f32,
    pub mining: Option<(i16, i16)>,
    pub warning: u8,
    pub lock: Option<Lock>,
    pub detected: bool,
    pub detected_changed: bool,
    pub station_id: Option<i16>,
    pub loadout_version: i64,
    pub named: bool,
    pub pilot_type: i16,
    pub capabilities: i16,
}
impl Ship {
    pub fn new(id: i16, identity: u64) -> Self {
        let mut name = [0; 25];
        let s = format!("Ship {id}");
        name[..s.len().min(24)].copy_from_slice(&s.as_bytes()[..s.len().min(24)]);
        Self {
            view: pose::Ship::new(id, identity),
            hull_id: id,
            name,
            parts: Vec::new(),
            speed_limit: 1.,
            cloaking: 1.,
            mining: None,
            warning: 0,
            lock: None,
            detected: false,
            detected_changed: false,
            station_id: None,
            loadout_version: 0,
            named: true,
            pilot_type: 10,
            capabilities: 0,
        }
    }
    fn visible(&self, viewer: &Ship, admin: bool) -> bool {
        admin
            || self.view.side == viewer.view.side
            || !self.view.cloaked
            || viewer.view.side.is_none()
            || viewer
                .view
                .side
                .is_some_and(|s| seen(self.view.seen_sides, s))
    }
    fn active(&self) -> bool {
        self.view.pose.hull > 0. && !self.view.docked && self.view.parent.is_none()
    }
}
#[derive(Clone, Debug)]
pub struct Lock {
    pub target_id: i16,
    pub target_type: u8,
    pub target_position: [f32; 3],
    pub fraction: f32,
    pub name: [u8; 13],
    pub amount: i16,
    pub mounted: f32,
    pub loaded: f64,
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Peer {
    pub id: u32,
    pub ship: usize,
    pub sector: i16,
    /// Physical LiveShip.Sector, distinct from an admin viewed sector.
    pub roster_sector: i16,
    pub admin: bool,
}
#[derive(Clone, Copy, Debug)]
pub struct Station {
    pub id: i16,
    pub mission: u32,
    pub sector: i16,
    pub side: i16,
    pub seen: u64,
    pub hull: f32,
    pub shield: f32,
    pub dead: bool,
}
#[derive(Clone, Copy, Debug)]
pub struct Asteroid {
    pub id: i16,
    pub mission: u32,
    pub seen: u64,
    pub ore: f32,
    pub fraction: f32,
}
/// Probe identity bytes come from H61's export owner. Its generation identity
/// also prevents a recycled wire id inheriting old emission knowledge.
#[derive(Clone, Debug)]
pub struct Probe {
    pub identity: u64,
    pub id: i16,
    pub mission: u32,
    pub sector: i16,
    pub side: Option<i16>,
    pub launcher: Option<usize>,
    pub seen: u64,
    pub fraction: f32,
    pub export: Vec<u8>,
}
#[derive(Clone, Copy, Debug)]
pub struct Missile {
    pub identity: u64,
    pub id: i16,
    pub mission: u32,
    pub sector: i16,
    pub launcher: Option<usize>,
    pub target: Option<usize>,
    pub target_type: i32,
    pub target_id: i16,
    pub type_id: i16,
    pub lock: f32,
    pub dud: bool,
    pub position: [f32; 3],
    pub forward: [f32; 3],
    pub velocity: [f32; 3],
    pub explosion_scale: f32,
}
#[derive(Clone, Debug, Default)]
pub struct World {
    pub ships: Vec<Ship>,
    pub peers: Vec<Peer>,
    pub missions: Vec<u32>,
    pub sectors: Vec<(u32, i16)>,
    pub stations: Vec<Station>,
    pub asteroids: Vec<Asteroid>,
    pub probes: Vec<Probe>,
    pub missiles: Vec<Missile>,
}
#[derive(Clone, Copy, Debug)]
pub struct Shot {
    pub source: Source,
    /// Projectile owner, which can differ from its launcher's current world.
    pub mission: u32,
    pub sector: i16,
    pub type_id: i16,
    pub position: [f32; 3],
    pub forward: [f32; 3],
    pub velocity: [f32; 3],
    pub lifespan: f32,
    pub type_lifespan: f32,
}
#[derive(Clone, Copy, Debug)]
pub enum Source {
    Ship(usize),
    Probe(usize),
    Static { mission: u32, sector: i16 },
}
#[derive(Clone, Copy, Debug)]
pub struct Hit {
    pub source: Source,
    pub mission: u32,
    pub target: i16,
    pub sector: i16,
    pub source_id: i16,
    pub shield: bool,
    pub radius: f32,
    pub position: [f32; 3],
    pub normal: [f32; 3],
}
#[derive(Clone, Copy, Debug)]
pub struct Config {
    pub batch: bool,
    pub cull: bool,
}
impl Default for Config {
    fn default() -> Self {
        Self {
            batch: true,
            cull: false,
        }
    }
}

/// Caller-supplied sink is synchronous. H60's implementation detaches bytes.
pub trait Offers {
    fn offer(&mut self, peer: u32, bytes: &[u8], key: i32, guaranteed: bool);
}
impl Offers for Builder {
    fn offer(&mut self, peer: u32, bytes: &[u8], key: i32, guaranteed: bool) {
        // H62's combined heavy/light ranked frame keeps its publication
        // category when it passes through the detached staging sink (H66).
        let category = if key == pose::RANKED_KEY {
            Category::HeavyShipUpdates
        } else {
            Category::Other
        };
        self.queue_frozen(peer, bytes, key, guaranteed, category);
    }
}
#[derive(Default, Debug, Clone, Copy)]
pub struct Counters {
    pub sent: u64,
    pub hidden: u64,
    pub culled: u64,
    pub initial_poses: u64,
    pub refresh_poses: u64,
}
#[derive(Debug)]
struct PoseStamp {
    identity: u64,
    at: f64,
}
#[derive(Debug)]
struct PeerState {
    peer: Peer,
    viewer: u64,
    side: Option<i16>,
    mission: u32,
    poses: Vec<PoseStamp>,
    probes: Vec<u64>,
    missiles: Vec<u64>,
    batch: Vec<u8>,
    count: u16,
}
#[derive(Debug)]
struct Threat {
    mission: u32,
    side: i16,
    sector: i16,
    mask: i16,
}
/// Recycled scratch and histories grow at a new high water only. Admission,
/// removal and rotation are explicit invalidation boundaries, never slot ids.
#[derive(Debug)]
pub struct Events {
    pub config: Config,
    pub counters: Counters,
    states: Vec<PeerState>,
    scratch: Vec<u8>,
    message: Vec<u8>,
    effect: Vec<u8>,
    audience: Vec<u32>,
    dirty_sides: Vec<i16>,
    visible: Vec<usize>,
    threats: Vec<Threat>,
    tick: u32,
    open: bool,
}
impl Events {
    pub fn new(config: Config) -> Self {
        Self {
            config,
            counters: Counters::default(),
            states: Vec::new(),
            scratch: Vec::new(),
            message: Vec::new(),
            effect: Vec::new(),
            audience: Vec::new(),
            dirty_sides: Vec::new(),
            visible: Vec::new(),
            threats: Vec::new(),
            tick: 0,
            open: false,
        }
    }
    /// P994 BeginGunfireTick + P1094 seat invalidation. Revalidation of every
    /// connection/mission/side/sector also runs at each synchronous callback.
    pub fn begin(&mut self, world: &World, tick: u32) {
        self.tick = tick;
        self.open = true;
        self.states
            .retain(|s| world.peers.iter().any(|p| p.id == s.peer.id));
        self.sync(world);
    }
    /// C# increments TickIndex after combat and rules, before the output
    /// suffix (`Server.Broadcast.cs:259-261`). Keep the frozen batch's birth
    /// tick until it is sealed, then advance periodic/pose timestamps.
    pub fn set_tick(&mut self, tick: u32) {
        self.tick = tick;
    }
    pub fn dirty_side(&mut self, side: i16) {
        if !self.dirty_sides.contains(&side) {
            self.dirty_sides.push(side);
        }
    }
    fn sync(&mut self, world: &World) {
        for &peer in &world.peers {
            let ship = &world.ships[peer.ship];
            if let Some(s) = self.states.iter_mut().find(|s| s.peer.id == peer.id) {
                if s.viewer != ship.view.identity
                    || s.peer.sector != peer.sector
                    || s.side != ship.view.side
                    || s.mission != ship.view.mission
                {
                    s.poses.clear();
                    s.probes.clear();
                    s.missiles.clear();
                }
                s.peer = peer;
                s.viewer = ship.view.identity;
                s.side = ship.view.side;
                s.mission = ship.view.mission;
            } else {
                self.states.push(PeerState {
                    peer,
                    viewer: ship.view.identity,
                    side: ship.view.side,
                    mission: ship.view.mission,
                    poses: Vec::new(),
                    probes: Vec::new(),
                    missiles: Vec::new(),
                    batch: Vec::with_capacity(1024),
                    count: 0,
                });
            }
        }
    }
    /// P993 conservative draw reach. Keep f32 order identical to Vector3.
    pub fn draw_range_keeps(viewer: [f32; 3], limit: f32, shot: &Shot) -> bool {
        let speed = length_squared(shot.velocity).sqrt();
        let reach = 5900. + (speed + limit) * shot.type_lifespan;
        let delta = std::array::from_fn(|j| shot.position[j] - viewer[j]);
        length_squared(delta) <= reach * reach
    }
    fn source_visible(world: &World, peer: Peer, source: usize) -> bool {
        let source = &world.ships[source];
        let viewer = &world.ships[peer.ship];
        peer.sector == source.view.sector
            && viewer.view.mission == source.view.mission
            && source.visible(viewer, peer.admin)
    }
    fn ensure_pose(
        &mut self,
        world: &World,
        index: usize,
        source: usize,
        now: f64,
        out: &mut dyn Offers,
    ) -> bool {
        let ship = &world.ships[source];
        let identity = ship.view.identity;
        let peer = self.states[index].peer.id;
        // A sorted identity index makes this hot lookup logarithmic without
        // changing the externally observable source/recipient traversal order.
        let slot = self.states[index]
            .poses
            .binary_search_by_key(&identity, |p| p.identity);
        let stamp = slot.as_ref().ok().copied();
        if !ship.active() {
            return stamp.is_some();
        }
        if stamp.is_some_and(|s| now - self.states[index].poses[s].at < 0.5) {
            return true;
        }
        if stamp.is_none() {
            encode::identity(&mut self.message, ship, self.states[index].side);
            self.offer_message(peer, 0, out);
            encode::status(&mut self.message, ship);
            self.offer_message(peer, 0, out);
            self.counters.initial_poses += 1;
        } else {
            self.counters.refresh_poses += 1;
        }
        encode::single(&mut self.message, ship, self.tick);
        self.offer_message(peer, 0, out);
        if let Some(s) = stamp {
            self.states[index].poses[s].at = now;
        } else {
            self.states[index]
                .poses
                .insert(slot.unwrap_err(), PoseStamp { identity, at: now });
        }
        true
    }
    /// H69E's H61 mine-discovery adapter needs the same H63-owned source
    /// history as gunfire. C# SendCrossSideMineExport calls EnsureEmissionPose
    /// before the mine export (Server.Broadcast.cs:2144-2153).
    pub fn ensure_source_pose(
        &mut self,
        world: &World,
        peer: u32,
        source: usize,
        now: f64,
        out: &mut dyn Offers,
    ) {
        self.sync(world);
        if let Some(index) = self.states.iter().position(|s| s.peer.id == peer)
            && Self::source_visible(world, self.states[index].peer, source)
        {
            self.ensure_pose(world, index, source, now, out);
        }
    }
    fn offer_message(&mut self, peer: u32, key: i32, out: &mut dyn Offers) {
        self.scratch.resize(self.message.len() + 4, 0);
        let len =
            frame::pack_into(&[&self.message], &mut self.scratch).expect("valid event message");
        out.offer(peer, &self.scratch[..len], key, key == 0);
    }
    #[allow(clippy::too_many_arguments)]
    fn source_keeps(
        &mut self,
        world: &World,
        index: usize,
        source: Source,
        emission: (u32, i16),
        shot: Option<&Shot>,
        now: f64,
        out: &mut dyn Offers,
    ) -> bool {
        let peer = self.states[index].peer;
        if !world.peers.iter().any(|p| p.id == peer.id) {
            return false;
        }
        let viewer = &world.ships[peer.ship];
        match source {
            Source::Ship(source) => {
                if world.ships[source].view.mission != emission.0
                    || world.ships[source].view.sector != emission.1
                    || world.ships[source].view.side.is_none()
                    || !Self::source_visible(world, peer, source)
                {
                    self.counters.hidden += 1;
                    return false;
                }
                if self.config.cull
                    && shot.is_some_and(|shot| {
                        peer.ship != source
                            && !peer.admin
                            && !Self::draw_range_keeps(
                                viewer.view.pose.position,
                                viewer.speed_limit,
                                shot,
                            )
                    })
                {
                    self.counters.culled += 1;
                    return false;
                }
                self.ensure_pose(world, index, source, now, out)
            }
            Source::Probe(source) => {
                let probe = &world.probes[source];
                if probe.mission != emission.0
                    || probe.sector != emission.1
                    || peer.sector != probe.sector
                    || viewer.view.mission != probe.mission
                {
                    return false;
                }
                if self.config.cull
                    && shot.is_some_and(|shot| {
                        probe.launcher != Some(peer.ship)
                            && !peer.admin
                            && !Self::draw_range_keeps(
                                viewer.view.pose.position,
                                viewer.speed_limit,
                                shot,
                            )
                    })
                {
                    self.counters.culled += 1;
                    return false;
                }
                let known = self.states[index].probes.contains(&probe.identity);
                if !known
                    && !peer.admin
                    && viewer.view.side != probe.side
                    && !viewer.view.side.is_some_and(|s| seen(probe.seen, s))
                {
                    return false;
                }
                if !known {
                    let mut export = crate::wire::export::ProbeExport::decode(
                        &probe.export[..probe.export.len() - 4],
                    )
                    .expect("H61 probe template");
                    export.payload.time0 = self.tick;
                    self.message.resize(48, 0);
                    export.encode(&mut self.message).expect("probe identity");
                    self.offer_message(peer.id, 0, out);
                    self.states[index].probes.push(probe.identity);
                    self.counters.initial_poses += 1;
                }
                true
            }
            Source::Static { mission, sector } => {
                viewer.view.mission == mission && peer.roster_sector == sector
            }
        }
    }
    /// Synchronous sim callback: source dependencies precede the effect, with
    /// P993 selection BEFORE hydration. Igc/weaponIGC.cpp:142-348 is local in
    /// native; this relay and P994 compact records are C# policy.
    pub fn shot(&mut self, world: &World, shot: Shot, now: f64, out: &mut dyn Offers) {
        if matches!(shot.source, Source::Static { .. }) {
            return;
        }
        self.sync(world);
        if self.config.batch {
            gunfire::shot(&mut self.effect, world, &shot);
        } else {
            encode::shot(&mut self.effect, world, &shot, self.tick);
            let crc = frame::crc(&self.effect);
            self.effect.extend_from_slice(&crc.to_le_bytes());
        }
        for index in 0..self.states.len() {
            if !self.source_keeps(
                world,
                index,
                shot.source,
                (shot.mission, shot.sector),
                Some(&shot),
                now,
                out,
            ) {
                continue;
            }
            if self.config.batch {
                self.queue_record(index, out);
            } else {
                out.offer(self.states[index].peer.id, &self.effect, 0, true);
            }
            self.counters.sent += 1;
        }
    }
    pub fn hit(&mut self, world: &World, hit: Hit, now: f64, out: &mut dyn Offers) {
        self.sync(world);
        if self.config.batch {
            gunfire::hit(&mut self.effect, &hit);
        } else {
            self.effect.resize(44, 0);
            ProjectileHullHit {
                target_id: hit.target,
                cluster_id: hit.sector,
                absorbed_by_shield: hit.shield,
                radius: hit.radius,
                position: hit.position,
                normal: hit.normal,
                source_id: hit.source_id,
            }
            .encode(&mut self.effect)
            .expect("hit");
            let crc = frame::crc(&self.effect);
            self.effect.extend_from_slice(&crc.to_le_bytes());
        }
        for index in 0..self.states.len() {
            if !self.source_keeps(
                world,
                index,
                hit.source,
                (hit.mission, hit.sector),
                None,
                now,
                out,
            ) {
                continue;
            }
            if self.config.batch {
                self.queue_record(index, out);
            } else {
                out.offer(self.states[index].peer.id, &self.effect, 0, true);
            }
            self.counters.sent += 1;
        }
    }
    /// P1094 collision union: party owner, exported teammates, then cross-side
    /// groups in first-encounter order. Rebuild from current seats each callback
    /// (equivalent to CollisionRoster.Matches without retaining live references).
    pub fn collision(
        &mut self,
        world: &World,
        first: usize,
        second: Option<usize>,
        event: CollisionEvent,
        teammate_exported: impl Fn(u32, i16) -> bool,
        out: &mut dyn Offers,
    ) {
        self.audience.clear();
        for party in [Some(first), second].into_iter().flatten() {
            let ship = &world.ships[party];
            for p in &world.peers {
                let viewer = &world.ships[p.ship];
                if (p.ship == party
                    || ship.view.side.is_some_and(|side| {
                        viewer.view.side == Some(side) && teammate_exported(p.id, ship.view.pose.id)
                    }))
                    && !self.audience.contains(&p.id)
                {
                    self.audience.push(p.id);
                }
            }
            if let Some(side) = ship.view.side {
                // First seat of each (mission,side) defines group iteration.
                for (j, p) in world.peers.iter().enumerate() {
                    let viewer = &world.ships[p.ship];
                    let other = viewer.view.side;
                    if viewer.view.mission != ship.view.mission
                        || other.is_none()
                        || other == Some(side)
                        || world.peers[..j].iter().any(|q| {
                            world.ships[q.ship].view.mission == ship.view.mission
                                && world.ships[q.ship].view.side == other
                        })
                    {
                        continue;
                    }
                    if ship.view.cloaked && !seen(ship.view.seen_sides, other.unwrap()) {
                        continue;
                    }
                    if !world.peers.iter().any(|q| {
                        world.ships[q.ship].view.mission == ship.view.mission
                            && world.ships[q.ship].view.side == other
                            && q.roster_sector == ship.view.sector
                    }) {
                        continue;
                    }
                    for q in &world.peers {
                        if world.ships[q.ship].view.mission == ship.view.mission
                            && world.ships[q.ship].view.side == other
                            && !self.audience.contains(&q.id)
                        {
                            self.audience.push(q.id);
                        }
                    }
                }
            }
            if self.audience.len() == world.peers.len() {
                break;
            }
        }
        self.message.resize(32, 0);
        event.encode(&mut self.message).expect("collision");
        for j in 0..self.audience.len() {
            self.offer_message(self.audience[j], 0, out);
        }
    }
    pub fn victim_damage(
        &mut self,
        world: &World,
        victim: i16,
        attacker: i16,
        damage: f32,
        out: &mut dyn Offers,
    ) {
        if let Some(p) = world
            .peers
            .iter()
            .find(|p| world.ships[p.ship].view.pose.id == victim)
        {
            self.message.resize(12, 0);
            VictimDamaged {
                attacker_id: attacker,
                damage,
            }
            .encode(&mut self.message)
            .expect("damage");
            self.offer_message(p.id, 0, out);
        }
    }
    pub fn fire_missile(
        &mut self,
        world: &World,
        missile: &Missile,
        now: f64,
        out: &mut dyn Offers,
    ) {
        self.sync(world);
        let Some(source) = missile.launcher else {
            return;
        };
        for index in 0..self.states.len() {
            if self.source_keeps(
                world,
                index,
                Source::Ship(source),
                (missile.mission, missile.sector),
                None,
                now,
                out,
            ) {
                encode::missile_launch(&mut self.message, world, missile, self.tick);
                self.offer_message(self.states[index].peer.id, 0, out);
                if !self.states[index].missiles.contains(&missile.identity) {
                    self.states[index].missiles.push(missile.identity);
                }
            }
        }
    }
    /// P866: position clear to recorded viewers first, native destruction to
    /// mission real sides (FedSrv.CPP:12520-12521), then known-viewer explosion.
    pub fn destroy_missile(&mut self, world: &World, missile: &Missile, out: &mut dyn Offers) {
        if missile
            .launcher
            .is_none_or(|s| world.ships[s].view.side.is_none())
        {
            return;
        }
        self.audience.clear();
        for index in 0..self.states.len() {
            let state = &mut self.states[index];
            if let Some(j) = state.missiles.iter().position(|id| *id == missile.identity) {
                state.missiles.remove(j);
                if world
                    .peers
                    .iter()
                    .any(|p| p.id == state.peer.id && p.sector == missile.sector)
                {
                    self.audience.push(state.peer.id);
                }
            }
        }
        encode::array(&mut self.message, 205, 0, 32);
        for j in 0..self.audience.len() {
            self.offer_message(self.audience[j], 6, out);
        }
        encode::missile_destroyed(&mut self.message, missile);
        for p in &world.peers {
            let s = &world.ships[p.ship];
            if s.view.mission == missile.mission && s.view.side.is_some_and(|s| s != -2) {
                self.offer_message(p.id, 0, out);
            }
        }
        self.message.resize(40, 0);
        ExplosionEvent {
            blast_type: 2,
            cluster_id: missile.sector,
            scale: missile.explosion_scale,
            position: missile.position,
            velocity: missile.velocity,
        }
        .encode(&mut self.message)
        .expect("explosion");
        for j in 0..self.audience.len() {
            self.offer_message(self.audience[j], 0, out);
        }
    }
}
pub(super) fn seen(mask: u64, side: i16) -> bool {
    (0..64).contains(&side) && mask & (1u64 << side) != 0
}
pub(super) fn length_squared(v: [f32; 3]) -> f32 {
    v[0] * v[0] + v[1] * v[1] + v[2] * v[2]
}
