//! The non-pose half of BroadcastShipStates (P58/P62/P366/P991/HUD-17).
//! Native own/cross-side status: FedSrv/fsship.cpp:237-334;
//! mission dump: FedSrv/fsmission.cpp:4303-4323. Refreshes (40/100/200),
//! explicit EXPORT/loadout replay and pooled encoding are C# port policies.
use super::{Offers, Ship, World, encode};
use crate::broadcast::{
    pose,
    publisher::{Offer, Options, Publisher, SendFailure},
};
use crate::wire::{frame, messages_070_112::ShipStatus};
use std::sync::{Arc, Mutex};

#[derive(Default)]
struct PoseFrame {
    peer: u32,
    key: i32,
    guaranteed: bool,
    bytes: Vec<u8>,
}
#[derive(Default)]
struct FrozenPoses {
    slots: Vec<PoseFrame>,
    len: usize,
}
/// H62's fixed API emits own/mate/ranked poses together. Stage its detached
/// H60 offers once, then interleave H63 status/export effects in C# order and
/// publish ranked poses after statics. This avoids editing either fixed owner.
/// The staging sink has no transport; one owner waits at its completion barrier.
/// Slots/slabs retain their high water, including on the staging publisher.
pub struct PoseStage {
    projector: pose::PoseProjector,
    publisher: Arc<Publisher>,
    frames: Arc<Mutex<FrozenPoses>>,
    ships: Vec<pose::Ship>,
    peers: Vec<pose::Peer>,
}
impl PoseStage {
    pub fn new(config: pose::Config, ships: usize, peers: usize) -> Result<Self, &'static str> {
        let projector = pose::PoseProjector::new(config, ships, peers)?;
        let frames = Arc::new(Mutex::new(FrozenPoses::default()));
        let sink = Arc::clone(&frames);
        let publisher = Publisher::new(
            Box::new(move |offer: &Offer<'_>| -> Result<(), SendFailure> {
                let mut frames = sink.lock().unwrap();
                let index = frames.len;
                if index == frames.slots.len() {
                    frames.slots.push(PoseFrame::default());
                }
                let slot = &mut frames.slots[index];
                slot.peer = offer.delivery.peer;
                slot.key = offer.delivery.key;
                slot.guaranteed = offer.delivery.guaranteed;
                slot.bytes.clear();
                slot.bytes.extend_from_slice(offer.bytes);
                frames.len += 1;
                Ok(())
            }),
            Options::default(),
        );
        Ok(Self {
            projector,
            publisher,
            frames,
            ships: Vec::with_capacity(ships),
            peers: Vec::with_capacity(peers),
        })
    }
    pub fn projector(&self) -> &pose::PoseProjector {
        &self.projector
    }
    pub fn projector_mut(&mut self) -> &mut pose::PoseProjector {
        &mut self.projector
    }
    pub fn capture(
        &mut self,
        world: &World,
        tick: u32,
        now: f64,
        mission_time: f64,
        include: impl Fn(u32) -> bool,
    ) -> Result<(), &'static str> {
        self.ships.clear();
        self.ships.extend(world.ships.iter().map(|s| {
            let mut v = s.view.clone();
            v.mining = s.mining.is_some();
            v
        }));
        self.peers.clear();
        self.peers.extend(
            world
                .peers
                .iter()
                .filter(|p| include(world.ships[p.ship].view.mission))
                .map(|p| pose::Peer {
                    id: p.id,
                    ship: p.ship,
                    sector: p.sector,
                    admin: p.admin,
                }),
        );
        self.frames.lock().unwrap().len = 0;
        let mut builder = self
            .publisher
            .begin(tick as i64)
            .expect("completed pose staging");
        let result = self.projector.project_phase(
            &self.ships,
            &self.peers,
            tick,
            now,
            mission_time,
            &mut builder,
        );
        // Complete even a rejected (empty) build so H60's abort rule does not
        // strand a staging container. H62 validates before changing latches.
        builder.complete();
        self.publisher.flush();
        result
    }
    fn send(&self, peer: u32, key: i32, out: &mut dyn Offers) {
        let frames = self.frames.lock().unwrap();
        for f in &frames.slots[..frames.len] {
            if f.peer == peer && f.key == key {
                out.offer(peer, &f.bytes, key, f.guaranteed);
            }
        }
    }
    pub fn ranked(&self, out: &mut dyn Offers) {
        let frames = self.frames.lock().unwrap();
        for f in &frames.slots[..frames.len] {
            if f.key == pose::RANKED_KEY {
                out.offer(f.peer, &f.bytes, f.key, f.guaranteed);
            }
        }
    }
}
impl Drop for PoseStage {
    fn drop(&mut self) {
        self.publisher.shutdown();
    }
}
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
struct Content {
    hull: i16,
    sector: i16,
    station: i16,
    parent: i16,
    flags: u8,
}
fn content(world: &World, index: usize, sector: i16, npc: bool) -> Content {
    let s = &world.ships[index];
    let station = s
        .station_id
        .or(if s.view.docked { Some(1) } else { None })
        .unwrap_or(-1);
    let (hull, parent, state) = if !npc && let Some(p) = s.view.parent {
        (
            -1,
            world.ships[p].view.pose.id,
            if s.view.turret { 5 } else { 4 },
        )
    } else {
        (s.hull_id, -1, if s.view.docked { 2 } else { 3 })
    };
    Content {
        hull,
        sector,
        station,
        parent,
        flags: state | if s.detected { 128 } else { 0 },
    }
}
#[derive(Debug)]
struct SharedStatus {
    identity: u64,
    side: Option<i16>,
    content: Content,
}
#[derive(Debug)]
struct Pair {
    identity: u64,
    side: Option<i16>,
    version: i64,
    last: i64,
}
#[derive(Debug)]
struct Viewer {
    peer: u32,
    identity: u64,
    side: Option<i16>,
    sector: i16,
    last: i64,
    cluster: i64,
    next: i64,
    mates: Vec<Pair>,
    npcs: Vec<Pair>,
}
/// Input detected bits come from H50's committed scan. This owner compares
/// packed content once per subject, and keeps independent recipient latches.
#[derive(Debug)]
pub struct ShipStates {
    pub gate: bool,
    shared: Vec<SharedStatus>,
    changed: Vec<u64>,
    viewers: Vec<Viewer>,
    message: Vec<u8>,
    packet: Vec<u8>,
    legacy_audience: crate::broadcast::export::AudienceCache,
    legacy_seen: Vec<(u32, i16, u64, bool)>,
    legacy_ticks: Vec<(u32, u64, i64)>,
    legacy_sides: Vec<i16>,
    connections: Vec<u32>,
    recipients: Vec<u32>,
    removal_version: u64,
}
impl ShipStates {
    pub fn new(gate: bool) -> Self {
        Self {
            gate,
            shared: Vec::new(),
            changed: Vec::new(),
            viewers: Vec::new(),
            message: Vec::new(),
            packet: Vec::new(),
            legacy_audience: crate::broadcast::export::AudienceCache::new(),
            legacy_seen: Vec::new(),
            legacy_ticks: Vec::new(),
            legacy_sides: Vec::new(),
            connections: Vec::new(),
            recipients: Vec::new(),
            removal_version: 0,
        }
    }
    /// Matches SweepShipDetection's one-per-subject content commit; call for
    /// the selected phase before `project`, after H50 has updated Detected.
    pub fn scan(&mut self, world: &World, include: impl Fn(u32) -> bool) {
        self.changed.clear();
        self.shared
            .retain(|c| world.ships.iter().any(|s| s.view.identity == c.identity));
        for (j, s) in world.ships.iter().enumerate() {
            if !include(s.view.mission) {
                continue;
            }
            let c = content(world, j, s.view.sector, s.view.npc);
            if let Some(old) = self
                .shared
                .iter_mut()
                .find(|c| c.identity == s.view.identity)
            {
                if old.side != s.view.side || old.content != c {
                    self.changed.push(s.view.identity);
                    old.side = s.view.side;
                    old.content = c;
                }
            } else {
                self.shared.push(SharedStatus {
                    identity: s.view.identity,
                    side: s.view.side,
                    content: c,
                });
                self.changed.push(s.view.identity);
            }
        }
    }
    pub fn retire_peer(&mut self, peer: u32) {
        self.viewers.retain(|v| v.peer != peer);
        self.legacy_ticks.retain(|p| p.0 != peer);
        self.removal_version = self.removal_version.wrapping_add(1);
    }
    pub fn retire_ship(&mut self, identity: u64) {
        self.shared.retain(|s| s.identity != identity);
        self.legacy_seen.retain(|p| p.2 != identity);
        self.legacy_ticks.retain(|p| p.1 != identity);
        self.removal_version = self.removal_version.wrapping_add(1);
        for v in &mut self.viewers {
            v.mates.retain(|p| p.identity != identity);
            v.npcs.retain(|p| p.identity != identity);
        }
    }
    pub fn teammate_exported(&self, peer: u32, identity: u64) -> bool {
        self.viewers
            .iter()
            .find(|v| v.peer == peer)
            .is_some_and(|v| v.mates.iter().any(|m| m.identity == identity))
    }
    fn offer(&mut self, peer: u32, out: &mut dyn Offers) {
        self.packet.resize(self.message.len() + 4, 0);
        let len = frame::pack_into(&[&self.message], &mut self.packet).expect("ship state");
        out.offer(peer, &self.packet[..len], 0, true);
    }
    fn status(
        &mut self,
        world: &World,
        index: usize,
        sector: i16,
        npc: bool,
        peer: u32,
        out: &mut dyn Offers,
    ) {
        let c = content(world, index, sector, npc);
        self.message.resize(24, 0);
        ShipStatus {
            ship_id: world.ships[index].view.pose.id,
            hull_id: c.hull,
            sector_id: c.sector,
            station_id: c.station,
            parent_id: c.parent,
            bitfield: c.flags,
            state_time: 0,
        }
        .encode(&mut self.message)
        .expect("own-side status");
        self.offer(peer, out);
    }
    fn identity(&mut self, peer: u32, ship: &Ship, out: &mut dyn Offers) {
        encode::identity(&mut self.message, ship, ship.view.side);
        self.offer(peer, out);
    }
    /// PoseStage supplies H62 own/mate bytes; this owner interleaves all other
    /// BroadcastShipStates effects without changing either owner's decisions.
    #[allow(clippy::too_many_arguments)]
    pub fn project<'a>(
        &mut self,
        world: &World,
        poses: &PoseStage,
        tick: u32,
        include: impl Fn(u32) -> bool,
        in_flight: impl Fn(u32) -> bool,
        cluster_info: impl Fn(u32) -> Option<&'a [u8]>,
        out: &mut dyn Offers,
    ) {
        self.viewers.retain(|v| {
            world
                .peers
                .iter()
                .any(|p| p.id == v.peer && world.ships[p.ship].view.identity == v.identity)
        });
        for &p in &world.peers {
            let ship = &world.ships[p.ship];
            if !include(ship.view.mission) {
                continue;
            }
            let index = if let Some(i) = self.viewers.iter().position(|v| v.peer == p.id) {
                i
            } else {
                self.viewers.push(Viewer {
                    peer: p.id,
                    identity: ship.view.identity,
                    side: ship.view.side,
                    sector: -2,
                    last: -1,
                    cluster: -1,
                    next: -1,
                    mates: Vec::new(),
                    npcs: Vec::new(),
                });
                self.viewers.len() - 1
            };
            let v = &mut self.viewers[index];
            if v.side != ship.view.side {
                v.mates.clear();
                v.npcs.clear();
                v.side = ship.view.side;
            }
            let due = if self.gate {
                self.changed.contains(&ship.view.identity)
            } else {
                v.sector != p.roster_sector
                    || v.last < 0
                    || tick as i64 - v.last >= 40
                    || ship.detected_changed
            };
            poses.send(p.id, pose::OWN_KEY, out);
            if due {
                self.status(world, p.ship, p.roster_sector, false, p.id, out);
                self.viewers[index].sector = p.roster_sector;
                self.viewers[index].last = tick as i64;
            }
            let last = self.viewers[index].cluster;
            if (last < 0 || tick as i64 - last >= 200)
                && let Some(bytes) = cluster_info(ship.view.mission)
            {
                self.message.clear();
                self.message.extend_from_slice(bytes);
                self.offer(p.id, out);
                self.viewers[index].cluster = tick as i64;
            }
            if ship.view.side.is_none() {
                continue;
            }
            let refresh = if self.gate {
                false
            } else {
                let v = &mut self.viewers[index];
                if v.next < 0 {
                    v.next = tick as i64 + (p.id % 100) as i64;
                }
                let due = tick as i64 >= v.next;
                if due {
                    v.next = tick as i64 + 100;
                }
                due
            };
            for mate in &world.peers {
                let subject = &world.ships[mate.ship];
                if mate.ship == p.ship
                    || subject.view.mission != ship.view.mission
                    || subject.view.side != ship.view.side
                {
                    continue;
                }
                let prior = self.viewers[index].mates.iter().position(|m| {
                    m.identity == subject.view.identity && m.side == subject.view.side
                });
                if prior.is_none() && !subject.named {
                    continue;
                }
                let first = prior.is_none();
                let pair = if let Some(j) = prior {
                    j
                } else {
                    self.identity(p.id, subject, out);
                    self.viewers[index].mates.push(Pair {
                        identity: subject.view.identity,
                        side: subject.view.side,
                        version: subject.loadout_version,
                        last: -1,
                    });
                    self.viewers[index].mates.len() - 1
                };
                if first
                    || if self.gate {
                        self.changed.contains(&subject.view.identity)
                    } else {
                        refresh || subject.detected_changed
                    }
                {
                    self.status(world, mate.ship, mate.roster_sector, false, p.id, out);
                    self.viewers[index].mates[pair].last = tick as i64;
                }
                if subject.named
                    && self.viewers[index].mates[pair].version != subject.loadout_version
                {
                    self.identity(p.id, subject, out);
                    self.viewers[index].mates[pair].version = subject.loadout_version;
                }
            }
            poses.send(p.id, pose::MATES_KEY, out);
            if !in_flight(ship.view.mission) {
                continue;
            }
            for (j, subject) in world.ships.iter().enumerate() {
                if !subject.view.npc
                    || subject.view.mission != ship.view.mission
                    || subject.view.side != ship.view.side
                {
                    continue;
                }
                let prior = self.viewers[index].npcs.iter().position(|m| {
                    m.identity == subject.view.identity && m.side == subject.view.side
                });
                let first = prior.is_none();
                let pair = if let Some(k) = prior {
                    k
                } else {
                    self.identity(p.id, subject, out);
                    self.viewers[index].npcs.push(Pair {
                        identity: subject.view.identity,
                        side: subject.view.side,
                        version: subject.loadout_version,
                        last: -1,
                    });
                    self.viewers[index].npcs.len() - 1
                };
                if first
                    || if self.gate {
                        self.changed.contains(&subject.view.identity)
                    } else {
                        refresh || subject.detected_changed
                    }
                {
                    self.status(world, j, subject.view.sector, true, p.id, out);
                    self.viewers[index].npcs[pair].last = tick as i64;
                }
            }
        }
    }
}

impl ShipStates {
    /// H61 owns the production change-gated cross-side path. Its fixed API
    /// intentionally leaves the flag-off path here: exact P493/P604b refresh
    /// with H61's P863 audience index, preserving every hidden/spotted edge.
    /// Native FedSrv/fsship.cpp:237-291; C# Server.Broadcast.cs:2506-2568.
    pub fn cross_side_legacy(
        &mut self,
        world: &World,
        tick: u32,
        include: impl Fn(u32) -> bool,
        in_flight: impl Fn(u32) -> bool,
        out: &mut dyn Offers,
    ) {
        if self.gate {
            return;
        }
        self.legacy_audience.begin(self.removal_version);
        for &mission in &world.missions {
            self.legacy_sides.clear();
            for peer in &world.peers {
                let s = &world.ships[peer.ship];
                if s.view.mission == mission
                    && let Some(side) = s.view.side
                    && !self.legacy_sides.contains(&side)
                {
                    self.legacy_sides.push(side);
                }
            }
            for j in 0..self.legacy_sides.len() {
                let side = self.legacy_sides[j];
                self.connections.clear();
                self.connections.extend(
                    world
                        .peers
                        .iter()
                        .filter(|p| {
                            let s = &world.ships[p.ship];
                            s.view.mission == mission && s.view.side == Some(side)
                        })
                        .map(|p| p.id),
                );
                self.legacy_audience
                    .set_audience(side, &self.connections, 100, mission);
            }
            if !include(mission) || !in_flight(mission) {
                continue;
            }
            for &(m, sector) in &world.sectors {
                if m != mission {
                    continue;
                }
                for ship in &world.ships {
                    if ship.view.mission != mission
                        || ship.view.sector != sector
                        || ship.view.side.is_none()
                    {
                        continue;
                    }
                    for j in 0..self.legacy_sides.len() {
                        let side = self.legacy_sides[j];
                        if ship.view.side == Some(side) {
                            continue;
                        }
                        let now = super::seen(ship.view.seen_sides, side);
                        let entry = self.legacy_seen.iter().position(|s| {
                            s.0 == mission && s.1 == side && s.2 == ship.view.identity
                        });
                        let old = entry.is_some_and(|k| self.legacy_seen[k].3);
                        let edge = now != old;
                        self.recipients.clear();
                        self.recipients
                            .extend_from_slice(self.legacy_audience.recipients(
                                ship.view.identity as i64,
                                side,
                                ship.view.pose.id,
                                tick as i64,
                                edge,
                                mission,
                            ));
                        if edge {
                            if let Some(k) = entry {
                                self.legacy_seen[k].3 = now;
                            } else {
                                self.legacy_seen
                                    .push((mission, side, ship.view.identity, now));
                            }
                        }
                        if !edge && !now {
                            continue;
                        }
                        for k in 0..self.recipients.len() {
                            let peer = self.recipients[k];
                            let prior = self
                                .legacy_ticks
                                .iter()
                                .position(|p| p.0 == peer && p.1 == ship.view.identity);
                            let last = prior.map_or(-1, |k| self.legacy_ticks[k].2);
                            let phase = peer.wrapping_add(ship.view.pose.id as u32) % 100;
                            if !edge
                                && last >= 0
                                && !(u64::from(tick) + u64::from(phase)).is_multiple_of(100)
                            {
                                continue;
                            }
                            self.message.resize(24, 0);
                            ShipStatus {
                                ship_id: ship.view.pose.id,
                                hull_id: ship.hull_id,
                                sector_id: ship.view.sector,
                                station_id: ship
                                    .station_id
                                    .or(if ship.view.docked { Some(1) } else { None })
                                    .unwrap_or(-1),
                                parent_id: -1,
                                bitfield: if ship.view.docked { 2 } else { 3 }
                                    | if now { 0 } else { 64 },
                                state_time: 0,
                            }
                            .encode(&mut self.message)
                            .expect("legacy cross-side status");
                            self.offer(peer, out);
                            if let Some(k) = prior {
                                self.legacy_ticks[k].2 = tick as i64;
                            } else {
                                self.legacy_ticks
                                    .push((peer, ship.view.identity, tick as i64));
                            }
                        }
                    }
                }
            }
        }
        self.legacy_audience.end();
    }
}
