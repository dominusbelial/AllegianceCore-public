//! RS-H36 serial sector call graph. One owner supplies authoritative sim time
//! (e.g. tick::Owner.now); no worker, clock read, collision, damage or AI body.
//!
//! Native Igc/missionigc.cpp:3127-3185 and clusterIGC.cpp:97-357 establish
//! side/chunk/sector, preplot/plot/execute/model/contact/mine/move/visibility order.
//! C# Sector.cs:1027-1282 supplies the legacy switches and resolver placement;
//! Ship.cs:9628-9802 supplies legacy per-ship order. Snapshot semantics and f64
//! chunk math are C# port policies, explicitly recorded in the parity sheet.
//! Hooks run synchronously at the named stage, with full mutation access.
//! Later sessions implement their bodies here; stage events are not deferred.

pub mod tidi;
use super::motion::{self, Afterburner, Inputs, Kinematics, Vector};
use crate::world::{
    Stage,
    arena::{Arena, Handle},
};
use std::{
    collections::{HashMap, HashSet},
    panic::{AssertUnwindSafe, catch_unwind, resume_unwind},
};

#[derive(Clone, Copy, Debug)]
pub struct ShipMotion {
    pub inputs: Inputs,
    pub kinematics: Kinematics,
    pub afterburner: Option<Afterburner>,
    pub fuel: f32,
}
#[derive(Clone, Debug)]
pub struct Model {
    pub id: i16,
    pub last_update: f64,
    pub position: Vector,
    /// Live Ship.Sector back-reference; a transfer is visible inside this Update.
    pub sector: Option<usize>,
    pub ship: Option<ShipMotion>,
    pub dead: bool,
    pub docked: bool,
    pub parent: bool,
    pub parent_docked: bool,
    /// Callback-produced PlotMove result; each sector latches it separately.
    pub plot_stopped: bool,
    /// Lifepod timer; the owner arms/clears on hull and dock transitions.
    pub oxygen_deadline: Option<f64>,
}
impl Model {
    pub fn new(id: i16, time: f64) -> Self {
        Self {
            id,
            last_update: time,
            position: Vector::ZERO,
            sector: None,
            ship: None,
            dead: false,
            docked: false,
            parent: false,
            parent_docked: false,
            plot_stopped: false,
            oxygen_deadline: None,
        }
    }
    fn can_plot(&self, now: f64) -> bool {
        now > self.last_update && !self.dead && !self.docked && !self.parent_docked && !self.parent
    }
}
#[derive(Clone, Copy, Debug)]
pub struct Timer {
    pub deadline: f64,
    pub token: i16,
}
#[derive(Debug)]
pub struct Sector {
    pub id: i16,
    pub active: bool,
    pub last_update: f64,
    pub updates: i64,
    pub visibility_pass: i32,
    pub cluster_update_due: bool,
    members: Vec<Handle>,
    membership: HashMap<Handle, usize>,
    timers: Vec<Timer>,
    motion_time: f64,
    movement_starts: HashMap<Handle, f64>,
    stopped_plots: HashSet<Handle>,
}
impl Sector {
    pub fn new(id: i16, time: f64, capacity: usize) -> Self {
        Self {
            id,
            active: true,
            last_update: time,
            updates: 0,
            visibility_pass: 0,
            cluster_update_due: false,
            members: Vec::with_capacity(capacity),
            membership: HashMap::with_capacity(capacity),
            timers: Vec::with_capacity(16),
            motion_time: time,
            movement_starts: HashMap::with_capacity(capacity),
            stopped_plots: HashSet::with_capacity(capacity),
        }
    }
    pub fn members(&self) -> &[Handle] {
        &self.members
    }
    pub fn contains(&self, h: Handle) -> bool {
        self.membership.contains_key(&h)
    }
    /// Stable equal-deadline insertion; remove-before-callback draining.
    /// C# Sector.cs:4660-4691; native Igc/warpIGC.h:58-89.
    pub fn schedule(&mut self, timer: Timer) {
        let i = self
            .timers
            .iter()
            .position(|t| t.deadline > timer.deadline)
            .unwrap_or(self.timers.len());
        self.timers.insert(i, timer);
    }
    pub fn pending_timers(&self) -> &[Timer] {
        &self.timers
    }
}
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct Event {
    pub stage: &'static str,
    pub sector: i16,
    pub object: i16,
    pub time: f64,
    pub delta: f64,
}
/// The hook owns later-session stage bodies and may add/remove/transfer models,
/// change mission flags, schedule timers, or nest an update. No borrow crosses it.
pub trait Hook {
    fn call(&mut self, mission: &mut Mission, event: Event);
}
impl<F: FnMut(&mut Mission, Event)> Hook for F {
    fn call(&mut self, mission: &mut Mission, event: Event) {
        self(mission, event);
    }
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum ClockError {
    Backwards,
    TenMinutes,
}
#[derive(Debug)]
pub struct Mission {
    pub stage: Stage,
    pub disposed: bool,
    pub last_update: f64,
    pub native_ship_phases: bool,
    pub native_collision_queue: bool,
    pub sides: Vec<i16>,
    pub sectors: Vec<Sector>,
    pub next_payday: f64,
    pub payday_interval: f64,
    pub countdown_duration: f32,
    pub countdown_start: f64,
    models: Arena<Model>,
    scratch: Vec<Vec<Handle>>,
    visibility_refresh: i32,
    active_snapshots: usize,
}
impl Mission {
    pub fn new(time: f64, capacity: usize) -> Self {
        Self {
            stage: Stage::Started,
            disposed: false,
            last_update: time,
            native_ship_phases: false,
            native_collision_queue: false,
            sides: Vec::with_capacity(6),
            sectors: Vec::new(),
            next_payday: 0.0,
            payday_interval: 60.0,
            countdown_duration: 0.0,
            countdown_start: 0.0,
            models: Arena::with_capacity(capacity),
            scratch: vec![Vec::with_capacity(capacity)],
            visibility_refresh: 0,
            active_snapshots: 0,
        }
    }
    pub fn insert(&mut self, mut model: Model, sector: usize) -> Handle {
        model.sector = Some(sector);
        let h = self.models.insert(model);
        self.add(sector, h);
        h
    }
    pub fn model(&self, h: Handle) -> Option<&Model> {
        self.models.get(h)
    }
    pub fn model_mut(&mut self, h: Handle) -> Option<&mut Model> {
        self.models.get_mut(h)
    }
    /// Add/Remove retain C# duplicate-membership counts (Sector.cs:548-585).
    pub fn add(&mut self, sector: usize, h: Handle) {
        assert!(self.models.get(h).is_some(), "stale stage handle");
        let s = &mut self.sectors[sector];
        s.members.push(h);
        *s.membership.entry(h).or_default() += 1;
    }
    pub fn remove(&mut self, sector: usize, h: Handle) -> bool {
        let s = &mut self.sectors[sector];
        if let Some(i) = s.members.iter().position(|&m| m == h) {
            s.members.remove(i);
            let count = s.membership.get_mut(&h).expect("membership count");
            *count -= 1;
            if *count == 0 {
                s.membership.remove(&h);
            }
            true
        } else {
            false
        }
    }
    pub fn transfer(&mut self, from: usize, to: usize, h: Handle) -> bool {
        if !self.remove(from, h) {
            return false;
        }
        self.models.get_mut(h).expect("live transfer").sector = Some(to);
        self.add(to, h);
        true
    }
    pub fn destroy(&mut self, h: Handle) -> bool {
        for i in 0..self.sectors.len() {
            while self.remove(i, h) {}
        }
        self.models.remove(h).is_some()
    }
    /// The outer tick/publication owner calls this only after its readers have
    /// released their epochs. Never recycle slots while a callback walk is live.
    pub fn release_quiescent(&mut self) {
        assert_eq!(self.active_snapshots, 0, "stage snapshot still live");
        self.models.release_quiescent();
    }
    fn emit(
        &mut self,
        hook: &mut impl Hook,
        stage: &'static str,
        sector: i16,
        object: i16,
        time: f64,
        delta: f64,
    ) {
        hook.call(
            self,
            Event {
                stage,
                sector,
                object,
                time,
                delta,
            },
        );
    }
    fn pass(&mut self, hook: &mut impl Hook, si: usize, stage: &'static str, now: f64, dt: f64) {
        self.emit(hook, stage, self.sectors[si].id, -1, now, dt);
    }
    /// Fresh detached snapshot for EVERY pass. Nested callbacks acquire another
    /// retained buffer, matching Sector.Scratch.cs:13-46. Recheck live membership
    /// immediately before each callback, not only once when capturing the list.
    fn snapshot(&mut self, si: usize, ships: bool) -> Vec<Handle> {
        self.active_snapshots += 1;
        let mut snapshot = self.scratch.pop().unwrap_or_default();
        snapshot.extend(
            self.sectors[si]
                .members
                .iter()
                .copied()
                .filter(|&h| !ships || self.models.get(h).is_some_and(|m| m.ship.is_some())),
        );
        snapshot
    }
    fn recycle(&mut self, mut snapshot: Vec<Handle>) {
        self.active_snapshots -= 1;
        snapshot.clear();
        self.scratch.push(snapshot);
    }
    fn ship_phase(&mut self, hook: &mut impl Hook, si: usize, stage: &'static str, now: f64) {
        let snapshot = self.snapshot(si, true);
        let result = catch_unwind(AssertUnwindSafe(|| {
            for &h in &snapshot {
                if !self.sectors[si].contains(h) {
                    continue;
                }
                let Some(m) = self.models.get(h) else {
                    continue;
                };
                if stage == "execute" && self.sectors[si].stopped_plots.contains(&h) {
                    continue;
                }
                let (id, dt) = (m.id, now - m.last_update);
                // The call is observed even if Ship.CanPlotMove rejects the body.
                self.emit(hook, stage, self.sectors[si].id, id, now, dt);
                if stage == "plot" && self.models.get(h).is_some_and(|m| m.plot_stopped) {
                    self.sectors[si].stopped_plots.insert(h);
                }
                if stage == "execute"
                    && let Some(m) = self.models.get_mut(h).filter(|m| m.can_plot(now))
                {
                    Self::execute(m, m.last_update, now);
                }
            }
        }));
        self.recycle(snapshot);
        if let Err(payload) = result {
            resume_unwind(payload);
        }
    }
    fn execute(m: &mut Model, start: f64, now: f64) {
        if let Some(s) = &mut m.ship {
            // H35's fixed interface; no duplicate motion arithmetic here.
            motion::execute_move(
                &s.inputs,
                &mut s.kinematics,
                s.afterburner.as_mut(),
                s.fuel,
                start,
                now,
            )
            .expect("increasing model time");
        }
    }
    fn ship_event(
        &mut self,
        hook: &mut impl Hook,
        stage: &'static str,
        h: Handle,
        now: f64,
        dt: f64,
    ) {
        if let Some(m) = self.models.get(h) {
            let sector = m.sector.map_or(-1, |si| self.sectors[si].id);
            self.emit(hook, stage, sector, m.id, now, dt);
        }
    }
    fn ship_body(&mut self, hook: &mut impl Hook, h: Handle, now: f64, dt: f64) {
        let m = self.models.get(h).expect("live model");
        if m.docked || m.parent_docked {
            let m = self.models.get_mut(h).unwrap();
            let s = m.ship.as_mut().unwrap();
            s.inputs.controls = motion::Controls {
                throttle: -1.0,
                ..motion::Controls::default()
            };
            s.inputs.state_m = 0;
            s.kinematics.velocity = Vector::ZERO;
            return;
        }
        let stopped = m
            .sector
            .is_some_and(|si| self.sectors[si].stopped_plots.contains(&h));
        if self.native_ship_phases && (m.parent || stopped) {
            return;
        }
        // Bodies for oxygen/damage/AI/equipment are later sessions. Their exact
        // call points are synchronous hooks, not invented gameplay.
        self.ship_event(hook, "ship.timers", h, now, dt);
        // Native shipIGC.cpp:361-363; C# Ship.cs:9669-9685 places the
        // timer BEFORE legacy motion and consumes it even if the site leaves
        // the ship in space. Equality does not expire oxygen.
        if self
            .models
            .get(h)
            .is_some_and(|m| m.oxygen_deadline.is_some_and(|d| now > d))
        {
            self.ship_event(hook, "oxygen", h, now, 0.0);
            if let Some(m) = self.models.get_mut(h) {
                m.oxygen_deadline = if m.docked { None } else { Some(f64::INFINITY) };
            }
            return;
        }
        if !self.native_ship_phases {
            for stage in ["preplot", "plot", "execute"] {
                self.ship_event(hook, stage, h, now, dt);
                if self.models.get(h).is_none() {
                    return;
                }
                if stage == "plot" && self.models.get(h).unwrap().plot_stopped {
                    return;
                }
                if stage == "execute" {
                    Self::execute(self.models.get_mut(h).unwrap(), now - dt, now);
                }
            }
        }
        if let Some(m) = self.models.get_mut(h)
            && (!self.native_collision_queue || m.sector.is_none())
        {
            m.position = m.position + m.ship.as_ref().unwrap().kinematics.velocity * dt as f32;
        }
        for stage in SHIP_PARTS {
            self.ship_event(hook, stage, h, now, dt);
        }
        if !self.native_ship_phases {
            self.ship_event(hook, "validatePlan", h, now, dt);
        }
    }
    pub fn update_sector(&mut self, si: usize, now: f64, hook: &mut impl Hook) {
        let s = &mut self.sectors[si];
        if now <= s.last_update {
            return;
        }
        let dt = now - s.last_update;
        let started = self.stage == Stage::Started; // capture BEFORE any callback
        s.motion_time = s.last_update;
        if self.native_collision_queue {
            s.movement_starts.clear();
        }
        s.last_update = now;
        s.updates = s.updates.wrapping_add(1);
        self.pass(hook, si, "prepare", now, dt);
        if self.stage == Stage::Started {
            self.pass(hook, si, "consumedRockVisibility", now, dt);
        }
        if started && self.native_ship_phases {
            self.sectors[si].stopped_plots.clear();
            self.ship_phase(hook, si, "preplot", now);
            self.ship_phase(hook, si, "plot", now);
            self.ship_phase(hook, si, "execute", now);
        }
        let snapshot = self.snapshot(si, false);
        let result = catch_unwind(AssertUnwindSafe(|| {
            for &h in &snapshot {
                if !self.sectors[si].contains(h) {
                    continue;
                }
                let Some(m) = self.models.get_mut(h) else {
                    continue;
                };
                if self.native_collision_queue {
                    self.sectors[si].movement_starts.insert(h, m.last_update);
                }
                let (id, delta) = (m.id, now - m.last_update);
                self.emit(hook, "model", self.sectors[si].id, id, now, delta);
                if let Some(m) = self.models.get(h)
                    && !matches!(
                        now.partial_cmp(&m.last_update),
                        Some(std::cmp::Ordering::Less | std::cmp::Ordering::Equal)
                    )
                {
                    // Model.Update reads its clock after the stage callback.
                    // A nested callback may have changed it since observation.
                    let delta = now - m.last_update;
                    if m.ship.is_some() {
                        self.ship_body(hook, h, now, delta);
                    }
                    if let Some(m) = self.models.get_mut(h) {
                        m.last_update = now;
                    }
                }
            }
        }));
        self.recycle(snapshot);
        if let Err(payload) = result {
            resume_unwind(payload);
        }
        self.pass(hook, si, "modelBoundary", now, dt);
        if self.native_collision_queue {
            self.pass(hook, si, "stationRegen", now, dt);
        }
        if self.native_collision_queue {
            if self.sectors[si].active && started {
                self.pass(hook, si, "collisionQueue", now, dt);
            }
        } else {
            for stage in [
                "combat",
                "asteroidCollisions",
                "shipCollisions",
                "stationCollisions",
            ] {
                self.pass(hook, si, stage, now, dt);
            }
        }
        if self.stage == Stage::Started && !self.native_collision_queue {
            self.pass(hook, si, "mines", now, dt);
        }
        if self.native_collision_queue && self.sectors[si].active && started {
            self.pass(hook, si, "completeMovement", now, dt);
            let motion_time = self.sectors[si].motion_time;
            for &h in &self.sectors[si].members {
                if let Some(m) = self.models.get_mut(h) {
                    if m.dead || m.docked || m.parent {
                        continue;
                    }
                    if let Some(ship) = &m.ship {
                        let start = self.sectors[si]
                            .movement_starts
                            .get(&h)
                            .copied()
                            .unwrap_or(m.last_update);
                        let elapsed = max_time(0.0, now - max_time(motion_time, start)) as f32;
                        m.position = m.position + ship.kinematics.velocity * elapsed;
                    }
                }
            }
            self.sectors[si].motion_time = now;
        }
        if !self.native_collision_queue {
            self.pass(hook, si, "stationRegen", now, dt);
            self.pass(hook, si, "aleph", now, dt);
        }
        self.pass(hook, si, "warpBombs", now, dt);
        while self.sectors[si]
            .timers
            .first()
            .is_some_and(|t| t.deadline <= now)
        {
            let timer = self.sectors[si].timers.remove(0);
            self.emit(
                hook,
                "timer",
                self.sectors[si].id,
                timer.token,
                timer.deadline,
                0.0,
            );
        }
        if !self.native_collision_queue {
            self.pass(hook, si, "dock", now, dt);
        }
        for stage in ["mining", "building", "ripcord"] {
            self.pass(hook, si, stage, now, dt);
        }
        if !self.native_collision_queue {
            for stage in [
                "rescue",
                "stationRescue",
                "probeRescue",
                "carrierLanding",
                "treasure",
            ] {
                self.pass(hook, si, stage, now, dt);
            }
        }
        self.sectors[si].cluster_update_due = false;
        if self.sectors[si].active && self.stage == Stage::Started {
            let s = &mut self.sectors[si];
            let due = s.visibility_pass % 10 == 0;
            s.visibility_pass = s.visibility_pass.wrapping_add(1);
            if due {
                s.cluster_update_due = true;
                self.pass(hook, si, "visibility", now, dt);
            }
        }
        self.pass(hook, si, "resolutionBoundary", now, dt);
    }
    /// Mission.Update: sides once, damage clock, visibility refresh, evenly
    /// divided <=250ms chunks, sectors in registration order, then payday.
    /// Side callbacks occur even on the >=600s refusal (C# port policy).
    pub fn update(&mut self, now: f64, hook: &mut impl Hook) -> Result<(), ClockError> {
        if self.disposed {
            return Ok(());
        }
        if now < self.last_update {
            return Err(ClockError::Backwards);
        }
        if now == self.last_update {
            return Ok(());
        }
        if !matches!(self.stage, Stage::Started | Stage::Starting) {
            self.last_update = now;
            return Ok(());
        }
        for i in 0..self.sides.len() {
            self.emit(hook, "side", -1, self.sides[i], now, 0.0);
        }
        self.emit(hook, "rulesBoundary", -1, -1, now, 0.0);
        self.emit(hook, "damageClock", -1, -1, now, 0.0);
        self.visibility_refresh += 1;
        if self.visibility_refresh >= 200 {
            self.visibility_refresh = 0;
            self.emit(hook, "sideVisibility", -1, -1, now, 0.0);
        }
        let delta = now - self.last_update;
        if delta >= 600.0 {
            return Err(ClockError::TenMinutes);
        }
        let n = 1 + (delta / 0.25) as i32;
        let start = self.last_update;
        for i in 1..=n {
            let time = start + delta * (f64::from(i) / f64::from(n));
            for si in 0..self.sectors.len() {
                self.update_sector(si, time, hook);
                if self.sectors[si].cluster_update_due {
                    self.pass(hook, si, "clusterCallback", time, 0.0);
                }
            }
            self.last_update = time;
        }
        // Native FedSrv/fsmission.cpp:2339-2342,2508-2516; the C# goals
        // store duration as f32 and suppress payday only strictly AFTER expiry.
        let countdown_expired = self.stage == Stage::Started
            && self.countdown_duration.is_finite()
            && self.countdown_duration > 0.0
            && now - self.countdown_start > f64::from(self.countdown_duration);
        if self.stage == Stage::Started && !countdown_expired && self.next_payday == 0.0 {
            self.next_payday = now + self.payday_interval;
        }
        if self.stage == Stage::Started && !countdown_expired && now >= self.next_payday {
            // Economy bodies are supplied by the hook. Preserve the single
            // increment per Update (no catch-up while loop), fsmission.cpp:2519.
            self.emit(hook, "payday", -1, -1, now, 0.0);
            self.next_payday += self.payday_interval;
        }
        Ok(())
    }
}
const SHIP_PARTS: &[&str] = &[
    "layerArrival",
    "energy",
    "mounts",
    "cloak",
    "weapons",
    "shield",
    "dispensers",
    "missileLock",
    "missileFire",
    "afterburner",
    "bounds",
    "crowding",
];

// Math.Max propagates the first NaN and chooses positive zero at a zero tie.
// Rust f64::max instead ignores a NaN operand, so it is not interchangeable.
fn max_time(a: f64, b: f64) -> f64 {
    if a.is_nan() {
        a
    } else if b.is_nan() {
        b
    } else if a == 0.0 && b == 0.0 {
        if a.is_sign_negative() && b.is_sign_negative() {
            -0.0
        } else {
            0.0
        }
    } else {
        a.max(b)
    }
}
