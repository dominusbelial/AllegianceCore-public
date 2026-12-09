//! P659/P813/P813a cadence and age bands, C# Server.UpdateCadence.cs:141-480.
use super::{Config, Peer, Ship, distance_sq};
#[derive(Clone, Copy, Debug, Default, PartialEq)]
pub struct AgeBand {
    pub count: u64,
    pub p50: f64,
    pub p95: f64,
    pub max: f64,
}
#[derive(Clone, Debug)]
pub struct AgeWindow {
    hist: [u64; 808],
    counts: [u64; 4],
    max: [f64; 4],
    pub older1: u64,
    pub older3: u64,
    pub never: u64,
}
impl Default for AgeWindow {
    fn default() -> Self {
        Self {
            hist: [0; 808],
            counts: [0; 4],
            max: [0.; 4],
            older1: 0,
            older3: 0,
            never: 0,
        }
    }
}
impl AgeWindow {
    pub fn record(&mut self, distance: f32, age: f64, never: bool) {
        let b = if distance < 1_000_000. {
            0
        } else if distance < 9_000_000. {
            1
        } else if distance < 36_000_000. {
            2
        } else {
            3
        };
        self.record_band(b, age, never);
    }
    pub fn record_band(&mut self, b: usize, age: f64, never: bool) {
        let bin = (age * 20.).ceil().min(201.) as usize;
        self.hist[b * 202 + bin] += 1;
        self.counts[b] += 1;
        self.max[b] = self.max[b].max(age);
        self.older1 += u64::from(age > 1.);
        self.older3 += u64::from(age > 3.);
        self.never += u64::from(never);
    }
    pub fn band(&self, b: usize) -> AgeBand {
        AgeBand {
            count: self.counts[b],
            p50: self.percentile(b, 0.5),
            p95: self.percentile(b, 0.95),
            max: self.max[b],
        }
    }
    fn percentile(&self, b: usize, f: f64) -> f64 {
        let rank = (self.counts[b] as f64 * f).ceil() as u64;
        if rank == 0 {
            return 0.;
        }
        let mut n = 0;
        for bin in 0..202 {
            n += self.hist[b * 202 + bin];
            if n >= rank {
                return if bin == 201 {
                    self.max[b]
                } else {
                    self.max[b].min(bin as f64 / 20.)
                };
            }
        }
        self.max[b]
    }
    /// C# PoseAgeWindow.Merge: retain histogram bins so cross-peer/retired
    /// percentiles are calculated from observations, never from percentiles.
    pub fn merge(&mut self, other: &Self) {
        for (a, b) in self.hist.iter_mut().zip(other.hist) {
            *a += b;
        }
        for band in 0..4 {
            self.counts[band] += other.counts[band];
            self.max[band] = self.max[band].max(other.max[band]);
        }
        self.older1 += other.older1;
        self.older3 += other.older3;
        self.never += other.never;
    }
    pub fn clear(&mut self) {
        *self = Self::default();
    }
}
#[derive(Clone, Copy, Debug, Default)]
pub struct Stamp {
    pub identity: u64,
    initialized: bool,
    pub id: i16,
    pub last_pose: f64,
    pub has_pose: bool,
    pub visible: bool,
    pub tier: u8,
    last_pos: [f32; 3],
    last_vel: [f32; 3],
    last_pos_time: f64,
    has_position: bool,
}
#[derive(Debug)]
pub(super) struct Cadence {
    pub stamps: Vec<Stamp>,
    visible: Vec<usize>,
    viewer: u64,
    sector: i16,
    side: Option<i16>,
    cursor: usize,
    pub window: AgeWindow,
    pub tier_window: AgeWindow,
}
impl Cadence {
    pub fn new(n: usize) -> Self {
        Self {
            stamps: vec![Stamp::default(); n],
            visible: Vec::with_capacity(n),
            viewer: 0,
            sector: -1,
            side: None,
            cursor: 0,
            window: AgeWindow::default(),
            tier_window: AgeWindow::default(),
        }
    }
    pub fn resize(&mut self, n: usize) {
        self.stamps.resize(n, Stamp::default());
    }
    pub fn begin(
        &mut self,
        ships: &[Ship],
        candidates: &[usize],
        peer: Peer,
        config: &Config,
        now: f64,
    ) {
        let viewer = &ships[peer.ship];
        if self.viewer != viewer.identity || self.sector != peer.sector || self.side != viewer.side
        {
            self.stamps.fill(Stamp::default());
            self.cursor = 0;
            self.viewer = viewer.identity;
            self.sector = peer.sector;
            self.side = viewer.side;
        }
        self.visible.clear();
        for s in &mut self.stamps {
            s.visible = false;
        }
        for &i in candidates {
            let subject = &ships[i];
            if i == peer.ship || !subject.visible(viewer, peer.admin) {
                continue;
            }
            self.visible.push(i);
            let s = &mut self.stamps[i];
            if !s.initialized || s.identity != subject.identity {
                *s = Stamp {
                    identity: subject.identity,
                    initialized: true,
                    id: subject.pose.id,
                    last_pose: now,
                    ..Stamp::default()
                };
            }
            s.visible = true;
            if config.tiers {
                s.tier = if viewer.target == Some(i) {
                    0
                } else {
                    classify(viewer, subject, config)
                };
            }
            let age = (now - s.last_pose).max(0.);
            if config.tiers {
                self.tier_window
                    .record_band(s.tier as usize, age, !s.has_pose);
            }
            if config.sample_ages {
                self.window.record(
                    distance_sq(subject.pose.position, viewer.pose.position),
                    age,
                    !s.has_pose,
                );
            }
        }
        for s in &mut self.stamps {
            if !s.visible {
                *s = Stamp::default();
            }
        }
    }
    pub fn mark(&mut self, i: usize, now: f64) {
        let s = &mut self.stamps[i];
        if s.visible {
            s.has_pose = true;
            s.last_pose = now;
        }
    }
    pub fn mark_position(&mut self, i: usize, ship: &Ship, now: f64) {
        let s = &mut self.stamps[i];
        if s.visible {
            s.has_position = true;
            s.last_pos = ship.pose.position;
            s.last_vel = ship.pose.velocity;
            s.last_pos_time = now;
        }
    }
    pub fn promotable(&self, ship: &Ship, i: usize, now: f64, epsilon: f32) -> bool {
        let s = &self.stamps[i];
        if epsilon <= 0. || !s.has_position {
            return false;
        }
        let dt = (now - s.last_pos_time).max(0.) as f32;
        let predicted = std::array::from_fn(|a| s.last_pos[a] + s.last_vel[a] * dt);
        distance_sq(ship.pose.position, predicted) >= epsilon
    }
    pub fn tier_due(
        &self,
        i: usize,
        now: f64,
        hz: f64,
        tick_hz: i32,
        tick: u32,
        viewer_id: i16,
    ) -> bool {
        let s = &self.stamps[i];
        if !s.has_pose {
            return true;
        }
        let tick_hz = tick_hz.max(1);
        let period = (tick_hz as f64 / hz).floor().min(i32::MAX as f64).max(1.) as u32;
        let phase = ((s.id as i32).wrapping_mul(397) ^ viewer_id as i32) as u32;
        tick % period == phase % period
            || now - s.last_pose + 1e-9 >= period as f64 / tick_hz as f64
    }
    pub fn floor(&mut self, selected: &mut Vec<usize>, now: f64, hz: f64, tick_hz: i32) {
        if hz <= 0. || self.visible.is_empty() {
            return;
        }
        let period = (tick_hz.max(1) as f64 / hz)
            .floor()
            .min(i32::MAX as f64)
            .max(1.) as usize;
        let quota = (self.visible.len() as f64 / period as f64).ceil() as usize;
        self.cursor %= self.visible.len();
        for n in 0..self.visible.len() {
            let i = self.visible[(self.cursor + n) % self.visible.len()];
            let s = &mut self.stamps[i];
            let due = now - s.last_pose >= 1. / hz;
            if (n < quota || due) && (!s.has_pose || s.last_pose != now) {
                selected.push(i);
                s.last_pose = now;
                s.has_pose = true;
            }
        }
        self.cursor = (self.cursor + quota) % self.visible.len();
    }
}
/// P813 interest policy. The exact scalar classifier is equivalent to P1088's
/// conservative cell certificate and avoids retaining a second identity cache.
pub fn classify(viewer: &Ship, subject: &Ship, c: &Config) -> u8 {
    if viewer.identity == subject.identity {
        return 0;
    }
    let ally = viewer.side.is_some()
        && subject.side.is_some()
        && (viewer.side == subject.side
            || (viewer.alliance.is_some() && viewer.alliance == subject.alliance));
    let d = distance_sq(viewer.pose.position, subject.pose.position);
    let engagement = cs_max(
        c.engagement,
        cs_max(viewer.weapon_range, subject.weapon_range),
    );
    if !ally && d <= engagement * engagement {
        0
    } else if ally || d <= c.mid_distance * c.mid_distance {
        1
    } else {
        2
    }
}

fn cs_max(a: f32, b: f32) -> f32 {
    if a.is_nan() {
        a
    } else if b.is_nan() {
        b
    } else {
        a.max(b)
    }
}
