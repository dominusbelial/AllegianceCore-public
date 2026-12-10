//! H62/H63 output formatting. C# port policy P659/P813/P813a/P993,
//! `Server.UpdateCadence.cs:86-129`, `Server.InterestTiers.cs:285-308`,
//! `Server.FireAudience.cs:393-398`. Uses H62's public, unmodified age windows.
use super::number as n;
use crate::broadcast::pose::{AgeWindow, PoseProjector};
use std::{collections::BTreeMap, fmt::Write as _};
#[derive(Clone, Copy, Debug, Default)]
pub struct Counts {
    pub pairs: u64,
    pub older1: u64,
    pub older3: u64,
    pub packet_bytes: i64,
    pub extra_bytes: i64,
    pub promotions: i64,
    pub messages: [i64; 3],
}
#[derive(Default)]
struct Viewer {
    ages: AgeWindow,
    tiers: AgeWindow,
    counts: Counts,
}
pub struct Cadence {
    pub min_hz: f64,
    pub interest_tiers: bool,
    start: f64,
    viewers: BTreeMap<u32, Viewer>,
    retired: Viewer,
}
impl Cadence {
    pub fn new(now: f64, min_hz: f64, interest_tiers: bool) -> Self {
        Self {
            min_hz,
            interest_tiers,
            start: now,
            viewers: BTreeMap::new(),
            retired: Viewer::default(),
        }
    }
    /// Merge actual observations, never average already-computed percentiles.
    pub fn add(&mut self, peer: u32, ages: &AgeWindow, tiers: &AgeWindow, c: Counts) {
        let v = self.viewers.entry(peer).or_default();
        v.ages.merge(ages);
        v.tiers.merge(tiers);
        v.counts.pairs = c.pairs;
        v.counts.older1 = c.older1;
        v.counts.older3 = c.older3;
        v.counts.packet_bytes += c.packet_bytes;
        v.counts.extra_bytes += c.extra_bytes;
        v.counts.promotions += c.promotions;
        for i in 0..3 {
            v.counts.messages[i] += c.messages[i];
        }
    }
    /// Fixed H62 accessor: drain observation windows without changing pose stamps.
    pub fn collect(&mut self, projector: &mut PoseProjector, peer: u32, c: Counts) {
        if let Some((ages, tiers)) = projector.take_age_windows(peer) {
            self.add(peer, &ages, &tiers, c);
        }
    }
    pub fn retire(&mut self, peer: u32) {
        if let Some(v) = self.viewers.remove(&peer) {
            self.retired.ages.merge(&v.ages);
            self.retired.tiers.merge(&v.tiers);
            self.retired.counts.packet_bytes += v.counts.packet_bytes;
            self.retired.counts.extra_bytes += v.counts.extra_bytes;
            self.retired.counts.promotions += v.counts.promotions;
            for i in 0..3 {
                self.retired.counts.messages[i] += v.counts.messages[i];
            }
        }
    }
    pub fn report(&mut self, now: f64) -> String {
        let mut retired = std::mem::take(&mut self.retired);
        let mut total = std::mem::take(&mut retired.ages);
        let mut tiers = std::mem::take(&mut retired.tiers);
        let mut counts = retired.counts;
        counts.pairs = 0;
        counts.older1 = 0;
        counts.older3 = 0;
        // C# aliases _retiredMessages then Array.Clear before cloning it. Preserve
        // the resulting zero retired-message contribution; promotions do survive.
        counts.messages = [0; 3];
        for v in self.viewers.values_mut() {
            total.merge(&v.ages);
            tiers.merge(&v.tiers);
            v.ages.clear();
            v.tiers.clear();
            counts.pairs += v.counts.pairs;
            counts.older1 += v.counts.older1;
            counts.older3 += v.counts.older3;
            counts.packet_bytes += v.counts.packet_bytes;
            counts.extra_bytes += v.counts.extra_bytes;
            counts.promotions += v.counts.promotions;
            for i in 0..3 {
                counts.messages[i] += v.counts.messages[i];
            }
            v.counts.packet_bytes = 0;
            v.counts.extra_bytes = 0;
            v.counts.promotions = 0;
            v.counts.messages = [0; 3];
        }
        let seconds = (now - self.start).max(0.000001);
        self.start = now;
        let mut out = format!(
            "[update-age] window={}s viewers={} minHz={} {} visiblePairs={} older1s={} older3s={} older1sSamples={} older3sSamples={} neverPose={} shipsBytes={} shipsBps={} floorExtraBytes={} floorExtraBps={}",
            n(seconds, 3, true),
            self.viewers.len(),
            n(self.min_hz, 3, true),
            bands(&total),
            counts.pairs,
            counts.older1,
            counts.older3,
            total.older1,
            total.older3,
            total.never,
            counts.packet_bytes,
            n(counts.packet_bytes as f64 / seconds, 1, false),
            counts.extra_bytes,
            n(counts.extra_bytes as f64 / seconds, 1, false)
        );
        if self.interest_tiers {
            for i in 0..3 {
                let b = tiers.band(i);
                write!(
                    out,
                    " T{i}[n={},p50={},p95={},max={}s]",
                    b.count,
                    n(b.p50, 3, true),
                    n(b.p95, 3, true),
                    n(b.max, 3, true)
                )
                .expect("string");
            }
            write!(
                out,
                " proms=[n={},s={}] msgs/Bps ",
                counts.promotions,
                n(counts.promotions as f64 / seconds.max(1e-9), 3, true)
            )
            .expect("string");
            for i in 0..3 {
                write!(
                    out,
                    "T{i}[m={},b={}]",
                    counts.messages[i],
                    counts.messages[i] * 39
                )
                .expect("string");
            }
        }
        out
    }
}
pub fn bands(window: &AgeWindow) -> String {
    ["0-1", "1-3", "3-6", "6+"]
        .iter()
        .enumerate()
        .map(|(i, label)| {
            let b = window.band(i);
            format!(
                "{label}km[n={},p50={},p95={},max={}s]",
                b.count,
                n(b.p50, 3, true),
                n(b.p95, 3, true),
                n(b.max, 3, true)
            )
        })
        .collect::<Vec<_>>()
        .join(" ")
}
pub fn fire_line(c: crate::broadcast::events::Counters, never_posed: u64) -> String {
    format!(
        "[fire-audience] sent={} neverposed={never_posed} initialPoses={} refreshPoses={} hidden={} culled={}",
        c.sent, c.initial_poses, c.refresh_poses, c.hidden, c.culled
    )
}
