//! RS-H24 serial fixed-time owner. Native FedSrv/FedSrv.CPP:4237-4254,
//! 8245-8278; Igc/missionigc.cpp:3127-3185. Host stage order is the C#
//! Server.Broadcast.SimPass, not the numeric order of hash stage identifiers.
//! No networking, journal, movement, collisions or economy is implemented.
use crate::{
    data::file_map::BootWorld,
    world::{Entity, Kind, Stage, World, WorldHandle, WorldKey, ids::WireIds},
};
use std::{
    collections::VecDeque,
    panic::{AssertUnwindSafe, catch_unwind},
};

#[derive(Clone, Copy, Debug, PartialEq)]
pub enum Event {
    Step(&'static str),
    Callback(u32),
    CallbackFailed(u32),
    Advanced,
    Mission(WorldKey),
    Side(WorldKey, i16),
    Rules(WorldKey),
    Model(WorldKey, i16),
    Resolution(WorldKey, i16),
    Cluster(WorldKey, i16),
    Visibility,
    Encode,
    Terminating(WorldKey),
    Disposed(WorldKey),
    WorkComplete,
    Cadence,
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct CallbackError;
pub type Hook<'h, 'a> = dyn FnMut(&mut Owner<'a>, Event) -> Result<(), CallbackError> + 'h;

/// These control callbacks occupy one FIFO lane. The future ingress scheduler
/// (H26) owns peer fairness, byte charges and predecode; none are invented here.
/// A drain freezes its batch before calling handlers. Reentrant drains get
/// independent storage, matching ServerHost.cs:2559-2578.
#[derive(Debug)]
pub struct Callbacks {
    pending: VecDeque<u32>,
    spare: Vec<Vec<u32>>,
}
impl Default for Callbacks {
    fn default() -> Self {
        Self {
            pending: VecDeque::with_capacity(256),
            spare: vec![Vec::with_capacity(256)],
        }
    }
}
impl Callbacks {
    pub fn enqueue(&mut self, token: u32) {
        self.pending.push_back(token);
    }
    pub fn pending(&self) -> usize {
        self.pending.len()
    }
    fn select(&mut self) -> Vec<u32> {
        let mut batch = self.spare.pop().unwrap_or_default();
        // C# default single-lane fair share; H26 replaces selection for peers.
        let count = self.pending.len().min(256);
        batch.extend(self.pending.drain(..count));
        batch
    }
    fn recycle(&mut self, mut batch: Vec<u32>) {
        batch.clear();
        self.spare.push(batch);
    }
}

/// A detached publication epoch delays slot and retired-world reuse. It contains
/// no pointer/reference into a world; only the owner can release it.
#[derive(Debug)]
pub struct Publication {
    epoch: u64,
}
#[derive(Debug)]
pub struct Owner<'a> {
    missions: Vec<World<'a>>,
    retired: Vec<World<'a>>,
    snapshots: Vec<Vec<WorldKey>>,
    next_cookie: u32,
    next_incarnation: u64,
    pub ship_ids: WireIds,
    pub callbacks: Callbacks,
    pub period: f64,
    pub time_scale: f64,
    pub now: f64,
    pub ticks: i64,
    pub overruns: i64,
    pub paused: bool,
    pub shutdown: bool,
    epoch: u64,
    readers: Vec<u64>,
    depth: usize,
}
impl<'a> Owner<'a> {
    pub fn new(updates_per_second: u32) -> Self {
        assert!(updates_per_second > 0);
        Self {
            missions: Vec::with_capacity(16),
            retired: Vec::with_capacity(16),
            snapshots: vec![Vec::with_capacity(16)],
            next_cookie: 0,
            next_incarnation: 0,
            ship_ids: WireIds::new(8096),
            callbacks: Callbacks::default(),
            period: 1. / f64::from(updates_per_second),
            time_scale: 1.,
            now: 0.,
            ticks: 0,
            overruns: 0,
            paused: false,
            shutdown: false,
            epoch: 0,
            readers: Vec::with_capacity(16),
            depth: 0,
        }
    }
    pub fn missions(&self) -> &[World<'a>] {
        &self.missions
    }
    pub fn next_cookie(&self) -> u32 {
        self.next_cookie
    }
    /// Boot/config boundary, useful for replaying raw counters including wrap.
    pub fn set_cookie_counter(&mut self, value: u32) {
        self.next_cookie = value;
    }
    fn key(&mut self, cookie: u32) -> WorldKey {
        self.next_incarnation = self
            .next_incarnation
            .checked_add(1)
            .expect("world incarnation exhausted");
        WorldKey {
            cookie,
            incarnation: self.next_incarnation,
        }
    }
    pub fn bring_up(&mut self, mut boot: BootWorld<'a>) -> WorldKey {
        assert!(!self.shutdown);
        // C# unchecked uint pre-increment. Zero is not specially skipped at wrap.
        self.next_cookie = self.next_cookie.wrapping_add(1);
        let key = self.key(self.next_cookie);
        self.assign_initial_ids(&mut boot);
        let w = World::from_boot(boot, key, self.now);
        self.missions.push(w);
        key
    }
    fn assign_initial_ids(&mut self, boot: &mut BootWorld<'a>) {
        for spawn in &mut boot.initial_spawns {
            spawn.id = self.ship_ids.allocate();
            // C# ignores docked NPCs in IsShipIdLive; preserve that quirk.
            if spawn.station_id.is_none() {
                self.ship_ids.retain(spawn.id);
            }
        }
    }
    pub fn world(&self, key: WorldKey) -> Option<&World<'a>> {
        self.missions.iter().find(|w| w.key == key && !w.disposed)
    }
    pub fn world_mut(&mut self, key: WorldKey) -> Option<&mut World<'a>> {
        self.missions
            .iter_mut()
            .find(|w| w.key == key && !w.disposed)
    }
    fn retained_mut(&mut self, key: WorldKey) -> Option<&mut World<'a>> {
        self.missions
            .iter_mut()
            .chain(self.retired.iter_mut())
            .find(|w| w.key == key)
    }
    pub fn resolve(&self, h: WorldHandle) -> Option<&Entity> {
        self.world(h.world)?.get(h)
    }
    pub fn join(
        &mut self,
        world: WorldKey,
        peer: u32,
        sector: Option<usize>,
    ) -> Option<WorldHandle> {
        self.world(world)?;
        let id = self.ship_ids.allocate();
        self.insert_entity(
            world,
            Kind::Ship,
            Entity {
                id,
                sector,
                peer: Some(peer),
            },
        )
    }
    /// Authoritative insertion keeps server-wide ship liveness and mission-
    /// local object liveness synchronized, including unowned in-sector NPCs.
    pub fn insert_entity(
        &mut self,
        world: WorldKey,
        kind: Kind,
        entity: Entity,
    ) -> Option<WorldHandle> {
        self.world(world)?;
        if kind == Kind::Ship && (entity.sector.is_some() || entity.peer.is_some()) {
            self.ship_ids.retain(entity.id);
        }
        Some(self.world_mut(world)?.insert(kind, entity))
    }
    pub fn leave(&mut self, h: WorldHandle) -> bool {
        let Some(w) = self.world_mut(h.world) else {
            return false;
        };
        let Some(e) = w.destroy(h) else {
            return false;
        };
        if h.kind == Kind::Ship && (e.peer.is_some() || e.sector.is_some()) {
            self.ship_ids.release(e.id);
        }
        true
    }
    /// Empty-world rotation. The wire identity and list position survive; the
    /// incarnation and handles do not. Connected-peer migration is H26+.
    /// Server.Lobby.cs:762-770,873-888; native fsmission.cpp:3490-3527.
    pub fn rotate(&mut self, old: WorldKey, boot: BootWorld<'a>) -> Option<WorldKey> {
        self.rotate_with_hook(old, boot, &mut |_, _| Ok(()))
    }
    /// Native TerminateMissionEvent is synchronous while the old world and
    /// its membership are intact (missionigc.cpp:3082; Server.Lobby.cs:688-690).
    pub fn rotate_with_hook(
        &mut self,
        old: WorldKey,
        mut boot: BootWorld<'a>,
        hook: &mut Hook<'_, 'a>,
    ) -> Option<WorldKey> {
        if self.shutdown {
            return None;
        }
        let index = self.missions.iter().position(|w| w.key == old)?;
        if self.missions[index]
            .members(Kind::Ship)
            .any(|(_, e, _)| e.peer.is_some())
        {
            // H24 is empty-world rotation. Refuse connected migration until
            // H26+ owns its reseat/wire phases; never silently drop peers.
            return None;
        }
        hook(self, Event::Terminating(old)).ok()?;
        // A termination observer may shut down or replace this incarnation.
        if self.shutdown || self.missions.get(index).is_none_or(|w| w.key != old) {
            return None;
        }
        for (_, e, _) in self.missions[index].members(Kind::Ship) {
            if e.sector.is_some() {
                self.ship_ids.release(e.id);
            }
        }
        // Production AssembleMission consumes a cookie before the rotation
        // overwrites it with the existing game's cookie.
        self.next_cookie = self.next_cookie.wrapping_add(1);
        let key = self.key(old.cookie);
        self.assign_initial_ids(&mut boot);
        let fresh = World::from_boot(boot, key, self.now);
        let retired = std::mem::replace(&mut self.missions[index], fresh);
        self.retired.push(retired);
        Some(key)
    }
    pub fn begin_publication(&mut self) -> Publication {
        self.epoch = self
            .epoch
            .checked_add(1)
            .expect("publication epoch exhausted");
        self.readers.push(self.epoch);
        Publication { epoch: self.epoch }
    }
    pub fn release_publication(&mut self, publication: Publication) {
        let i = self
            .readers
            .iter()
            .position(|&e| e == publication.epoch)
            .expect("foreign publication");
        self.readers.swap_remove(i);
        if self.shutdown && self.depth == 0 && self.readers.is_empty() {
            self.retired.clear();
        }
    }
    pub fn drain_callbacks(&mut self, hook: &mut Hook<'_, 'a>) {
        let batch = self.callbacks.select();
        for &token in &batch {
            let result = catch_unwind(AssertUnwindSafe(|| hook(self, Event::Callback(token))));
            if !matches!(result, Ok(Ok(()))) {
                let _ = catch_unwind(AssertUnwindSafe(|| {
                    hook(self, Event::CallbackFailed(token))
                }));
            }
        }
        self.callbacks.recycle(batch);
    }
    fn emit(&mut self, event: Event, hook: &mut Hook<'_, 'a>) {
        let _ = hook(self, event);
    }
    pub fn shutdown(&mut self, hook: &mut Hook<'_, 'a>) {
        if self.shutdown {
            return;
        }
        self.shutdown = true;
        // C# Shutdown disposes live worlds first, then the retired FIFO.
        for i in 0..self.missions.len() {
            let key = self.missions[i].key;
            self.missions[i].dispose();
            self.emit(Event::Disposed(key), hook);
        }
        for i in 0..self.retired.len() {
            if !self.retired[i].disposed {
                let key = self.retired[i].key;
                self.retired[i].dispose();
                self.emit(Event::Disposed(key), hook);
            }
        }
        self.retired.append(&mut self.missions);
        if self.depth == 0 && self.readers.is_empty() {
            self.retired.clear();
        }
    }
    pub fn barrier(&mut self, hook: &mut Hook<'_, 'a>) {
        // A callback is still using its snapshot. It cannot force a quiescent
        // point in the middle of an update or a nested tick.
        if self.depth == 0 {
            self.depth += 1;
            self.retire_at_encode(hook);
            self.finish_frame();
        }
    }
    fn finish_frame(&mut self) {
        self.depth -= 1;
        // WorkComplete (the TickMeasured point) can itself shut down. No
        // borrowed mission sweep remains after that callback returns.
        if self.shutdown && self.depth == 0 && self.readers.is_empty() {
            self.retired.clear();
        }
    }
    fn retire_at_encode(&mut self, hook: &mut Hook<'_, 'a>) {
        // Native dynamic termination is separate from final core release.
        for i in 0..self.retired.len() {
            if !self.retired[i].disposed {
                let key = self.retired[i].key;
                self.retired[i].dispose();
                self.emit(Event::Disposed(key), hook);
            }
        }
        if self.readers.is_empty() && self.depth <= 1 {
            self.retired.clear();
            for w in &mut self.missions {
                w.release_quiescent();
            }
        }
    }
    /// Deterministic work half. Wall-cost measurement/cadence is the caller's
    /// concern; an overrun never skips or accumulates simulation steps.
    pub fn step(&mut self, hook: &mut Hook<'_, 'a>) {
        if self.shutdown {
            return;
        }
        self.depth += 1;
        if self.paused {
            self.emit(Event::Step("pausedDrain"), hook);
            self.drain_callbacks(hook);
            self.emit(Event::WorkComplete, hook);
            self.finish_frame();
            return;
        }
        self.emit(Event::Step("drain"), hook);
        self.drain_callbacks(hook);
        self.emit(Event::Step("preLogonTimeouts"), hook);
        self.now += self.period * self.time_scale;
        self.emit(Event::Advanced, hook);
        self.emit(Event::Step("update"), hook);
        let mut snapshot = self.snapshots.pop().unwrap_or_default();
        snapshot.extend(self.missions.iter().map(|w| w.key));
        for &key in &snapshot {
            let result = catch_unwind(AssertUnwindSafe(|| self.update_empty(key, hook)));
            if !matches!(result, Ok(Ok(()))) {
                break;
            }
        }
        snapshot.clear();
        self.snapshots.push(snapshot);
        for name in PRE_RULES {
            self.emit(Event::Step(name), hook);
        }
        if self.ticks % (1. / self.period).round().max(1.) as i64 == 0 {
            self.emit(Event::Step("countdownClock"), hook);
        }
        for name in RULES {
            self.emit(Event::Step(name), hook);
        }
        self.ticks = self.ticks.wrapping_add(1);
        for name in SUFFIX {
            self.emit(Event::Step(name), hook);
        }
        self.emit(Event::Visibility, hook);
        for name in ENCODE {
            self.emit(Event::Step(name), hook);
        }
        self.emit(Event::Encode, hook);
        self.retire_at_encode(hook);
        self.emit(Event::Step("disconnectSummary"), hook);
        self.emit(Event::Step("shipUpdateSummaries"), hook);
        self.emit(Event::WorkComplete, hook);
        self.finish_frame();
    }
    fn update_empty(
        &mut self,
        key: WorldKey,
        hook: &mut Hook<'_, 'a>,
    ) -> Result<(), CallbackError> {
        hook(self, Event::Mission(key))?;
        let now = self.now;
        let Some(w) = self.retained_mut(key) else {
            return Ok(());
        };
        if w.disposed || now == w.last_update {
            return Ok(());
        }
        if now < w.last_update {
            return Err(CallbackError);
        }
        if !matches!(w.stage, Stage::Starting | Stage::Started) {
            w.last_update = now;
            return Ok(());
        }
        let delta = now - w.last_update;
        let start = w.last_update;
        let sides = w.boot.sides.len();
        for i in 0..sides {
            let id = self.retained_mut(key).expect("snapshot world").boot.sides[i].id;
            hook(self, Event::Side(key, id))?;
        }
        hook(self, Event::Rules(key))?;
        // C# checks this guard after side callbacks, not before them.
        if delta >= 600. {
            return Err(CallbackError);
        }
        let chunks = 1 + (delta / 0.25) as i32;
        for i in 1..=chunks {
            let time = start + delta * (f64::from(i) / f64::from(chunks));
            let count = self
                .retained_mut(key)
                .map_or(0, |w| if w.disposed { 0 } else { w.sectors.len() });
            for si in 0..count {
                let w = self.retained_mut(key).expect("snapshot world");
                let s = &mut w.sectors[si];
                if time <= s.last_update {
                    continue;
                }
                s.last_update = time;
                s.updates = s.updates.wrapping_add(1);
                let id = s.id;
                if self.retained_mut(key).is_some_and(|w| !w.disposed) {
                    hook(self, Event::Model(key, id))?;
                }
                let w = self.retained_mut(key).expect("snapshot world");
                let due = if w.sectors[si].active && w.stage == Stage::Started {
                    let s = &mut w.sectors[si];
                    let due = s.visibility_pass % 10 == 0;
                    s.visibility_pass = s.visibility_pass.wrapping_add(1);
                    due
                } else {
                    false
                };
                if self.retained_mut(key).is_some_and(|w| !w.disposed) {
                    hook(self, Event::Resolution(key, id))?;
                }
                if due {
                    hook(self, Event::Cluster(key, id))?;
                }
            }
            self.retained_mut(key).expect("snapshot world").last_update = time;
        }
        Ok(())
    }
    /// Return a requested sleep (seconds). Actual sleeping belongs outside the
    /// owner's simulation lock. Equality is an overrun, just like SyncCadence.
    pub fn cadence(&mut self, cost: f64, hook: &mut Hook<'_, 'a>) -> f64 {
        if self.shutdown {
            return 0.;
        }
        self.emit(Event::Cadence, hook);
        let remaining = self.period - cost;
        if remaining > 0. {
            remaining
        } else {
            self.overruns = self.overruns.wrapping_add(1);
            0.
        }
    }
}
const PRE_RULES: &[&str] = &[
    "podPickupAssign",
    "queuedCommandAutoReject",
    "npcAutoLaunch",
    "startCountdowns",
    "researchFinales",
    "lastBaseObjectives",
    "autoRestarts",
    "gameOverMigration",
];
const RULES: &[&str] = &[
    "sideSelection",
    "reconnectGrace",
    "claimedGames",
    "periodicRules",
    "ballots",
    "missionParamsPrune",
];
const SUFFIX: &[&str] = &[
    "ripcordAborts",
    "ripcordTeleports",
    "rescues",
    "stationRescues",
    "podTrips",
    "treasurePickups",
    "buildingEffectInterruptions",
    "buildingEffectCreations",
    "crossSideExportSweep",
    "crossSideMineExportSweep",
    "crossSideDiscoverySweep",
    "crossSideShipStatusSweep",
    "acceptedCommandSweep",
    "shipDetection",
];
const ENCODE: &[&str] = &[
    "broadcastShipStates",
    "broadcastStations",
    "broadcastAsteroids",
    "broadcastProbes",
    "broadcastShipsUpdate",
    "clusterWarnings",
    "shipWarnings",
    "broadcastMissileLock",
    "broadcastMissiles",
    "broadcastOwnShipMining",
    "broadcastOwnShipCloak",
    "broadcastMissileTrackWarning",
];
