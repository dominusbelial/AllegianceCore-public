//! P983/P990: `BroadcastTelemetry.cs:275-700` and
//! `Server.BroadcastTelemetry.cs:79-667`. Five wall-second slots; simulation
//! milliseconds for ages. This observes offers and never changes publication.
use super::{Output, number as n};
use std::collections::BTreeMap;
use std::fmt::Write as _;
mod message_names;
mod registry;
pub use message_names::message_name;
const CATEGORIES: usize = 5;
const SLOTS: usize = 5;
const FMIDS: usize = 1024;
const KEYS: usize = 17;
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
#[repr(usize)]
pub enum Category {
    #[default]
    Other = 0,
    Heavy = 1,
    Light = 2,
    Keyed = 3,
    Chat = 4,
}
#[derive(Clone, Copy, Debug, Default)]
pub struct Stamp {
    pub ship: i16,
    pub sim_ms: f64,
    pub position: Option<[f32; 3]>,
}
#[derive(Clone, Debug, Default)]
pub struct Subject {
    pub ship: i16,
    pub docked: bool,
    pub dead: bool,
    pub lifepod: bool,
    pub parented: bool,
    pub sector: Option<i16>,
    pub position: [f32; 3],
    pub velocity: [f32; 3],
}
#[derive(Clone, Debug, Default)]
pub struct Viewer {
    pub ship: Option<i16>,
    pub side: Option<i16>,
    pub sector: Option<i16>,
    /// None means no cadence state, not an empty tracked set.
    pub tracked: Option<Vec<i16>>,
}
pub struct Peer {
    stamps: [i64; SLOTS],
    bytes: [[i64; CATEGORIES]; SLOTS],
    messages: [[i64; CATEGORIES]; SLOTS],
    poses: Vec<Stamp>,
    pose_index: Vec<(i16, usize)>,
    pub sweeps: i64,
    pub first_sweep_ms: f64,
    pub last_sweep_ms: f64,
    viewer: Viewer,
}
impl Default for Peer {
    fn default() -> Self {
        Self {
            stamps: [i64::MIN; SLOTS],
            bytes: [[0; CATEGORIES]; SLOTS],
            messages: [[0; CATEGORIES]; SLOTS],
            poses: Vec::new(),
            pose_index: Vec::new(),
            sweeps: 0,
            first_sweep_ms: 0.,
            last_sweep_ms: 0.,
            viewer: Viewer::default(),
        }
    }
}
impl Peer {
    fn rotate(&mut self, second: i64, slot: usize) {
        if self.stamps[slot] != second {
            self.stamps[slot] = second;
            self.bytes[slot].fill(0);
            self.messages[slot].fill(0);
        }
    }
    fn add(&mut self, slot: usize, category: Category, bytes: i64) {
        self.bytes[slot][category as usize] += bytes;
        self.messages[slot][category as usize] += 1;
    }
    fn window(&self, second: i64, category: usize, messages: bool) -> i64 {
        (0..SLOTS)
            .filter(|&i| self.stamps[i] >= second - 4 && self.stamps[i] <= second)
            .map(|i| {
                if messages {
                    self.messages[i][category]
                } else {
                    self.bytes[i][category]
                }
            })
            .sum()
    }
    fn total(&self, second: i64) -> i64 {
        (0..CATEGORIES).map(|c| self.window(second, c, false)).sum()
    }
    pub fn mark(&mut self, stamp: Stamp) {
        match self.pose_index.binary_search_by_key(&stamp.ship, |v| v.0) {
            Ok(index) => self.poses[self.pose_index[index].1] = stamp,
            Err(index) => {
                self.pose_index
                    .insert(index, (stamp.ship, self.poses.len()));
                self.poses.push(stamp);
            }
        }
    }
    pub fn stamps(&self) -> &[Stamp] {
        &self.poses
    }
    fn pose(&self, ship: i16) -> Option<&Stamp> {
        self.pose_index
            .binary_search_by_key(&ship, |v| v.0)
            .ok()
            .map(|i| &self.poses[self.pose_index[i].1])
    }
    fn retain_poses(&mut self, keep: &[i16]) {
        self.poses.retain(|s| keep.contains(&s.ship));
        self.pose_index.clear();
        self.pose_index
            .extend(self.poses.iter().enumerate().map(|(i, s)| (s.ship, i)));
        self.pose_index.sort_unstable_by_key(|v| v.0);
    }
    pub fn sweep(&mut self, sim_ms: f64) {
        if self.sweeps == 0 {
            self.first_sweep_ms = sim_ms;
        }
        self.sweeps += 1;
        self.last_sweep_ms = sim_ms;
    }
}
#[derive(Clone, Copy, Debug, Default)]
pub struct Queues {
    pub total_bytes: i64,
    pub max_bytes: i64,
    pub ordered: i64,
    pub stream: i64,
    pub oldest_guaranteed_ms: i64,
    pub coalesced: i64,
    pub dropped: i64,
}
/// Frozen report boundary. UTC, monotonic and simulation clocks stay distinct.
pub struct Report<'a> {
    pub now_seconds: f64,
    pub window_seconds: f64,
    pub unix: i64,
    pub subjects: &'a [Subject],
    pub queues: Queues,
    pub csv: bool,
}
/// Observation storage is constructed only when the feature is on.
pub struct Broadcast {
    peers: BTreeMap<u32, Peer>,
    registry: registry::Registry,
    viewers: BTreeMap<u32, Viewer>,
    pub sim_ms: f64,
    pub probes: u64,
    second: i64,
    slot: usize,
    lane_second: [i64; SLOTS],
    lane_bytes: Vec<i64>,
    lane_messages: Vec<i64>,
    key_bytes: [[i64; KEYS]; SLOTS],
    key_messages: [[i64; KEYS]; SLOTS],
    last_coalesced: i64,
    last_dropped: i64,
    /// C#'s CSV retains the snapshot enumeration order for equal byte totals.
    /// A host can provide that explicit order at a frozen diagnostic boundary.
    pub snapshot_order: Vec<u32>,
}
impl Default for Broadcast {
    fn default() -> Self {
        Self::new()
    }
}
impl Broadcast {
    pub fn new() -> Self {
        Self::with_concurrency(std::thread::available_parallelism().map_or(1, usize::from))
    }
    /// Supply the host's boot processor count for CLR diagnostic enumeration.
    /// This is a cold constructor, not a per-tick runtime sample.
    pub fn with_concurrency(concurrency: usize) -> Self {
        Self {
            registry: registry::Registry::new(concurrency),
            peers: BTreeMap::new(),
            viewers: BTreeMap::new(),
            sim_ms: 0.,
            probes: 0,
            second: 0,
            slot: 0,
            lane_second: [0; SLOTS],
            lane_bytes: vec![0; SLOTS * FMIDS],
            lane_messages: vec![0; SLOTS * FMIDS],
            key_bytes: [[0; KEYS]; SLOTS],
            key_messages: [[0; KEYS]; SLOTS],
            last_coalesced: 0,
            last_dropped: 0,
            snapshot_order: Vec::new(),
        }
    }
    pub fn advance(&mut self, second: i64) {
        assert!(second >= 0, "monotonic second");
        self.second = second;
        self.slot = second as usize % SLOTS;
        for p in self.peers.values_mut() {
            p.rotate(second, self.slot);
        }
        if self.lane_second[self.slot] != second {
            let row = self.slot * FMIDS;
            self.lane_bytes[row..row + FMIDS].fill(0);
            self.lane_messages[row..row + FMIDS].fill(0);
            self.key_bytes[self.slot].fill(0);
            self.key_messages[self.slot].fill(0);
            self.lane_second[self.slot] = second;
        }
    }
    pub fn peer(&mut self, id: u32) -> &mut Peer {
        self.peers.entry(id).or_insert_with(|| {
            self.registry.insert(id);
            let mut p = Peer::default();
            p.rotate(self.second, self.slot);
            p.viewer = self.viewers.get(&id).cloned().unwrap_or_default();
            p
        })
    }
    #[doc(hidden)]
    pub fn registry_trace(&self) -> String {
        let (buckets, locks, budget) = self.registry.shape();
        format!(
            "{buckets}|{locks}|{budget}|{}",
            self.registry
                .order()
                .iter()
                .map(u32::to_string)
                .collect::<Vec<_>>()
                .join(",")
        )
    }
    pub fn set_viewer(&mut self, id: u32, viewer: Viewer) {
        if let Some(p) = self.peers.get_mut(&id) {
            p.viewer = viewer.clone();
        }
        self.viewers.insert(id, viewer);
    }
    pub fn remove_viewer(&mut self, id: u32) {
        self.viewers.remove(&id);
        if let Some(p) = self.peers.get_mut(&id) {
            p.viewer = Viewer::default();
        }
    }
    pub fn retire_peer(&mut self, id: u32) {
        self.peers.remove(&id);
        self.registry.remove(id);
        self.snapshot_order.retain(|p| *p != id);
    }
    pub fn retire_ships(&mut self, keep: &[i16]) {
        for p in self.peers.values_mut() {
            p.retain_poses(keep);
        }
    }
    /// C# Reset leaves the cached stamp/slot, SimNowMs and Probes alone.
    pub fn reset(&mut self) {
        self.peers.clear();
        self.registry.clear();
        self.lane_bytes.fill(0);
        self.lane_messages.fill(0);
        self.key_bytes.fill([0; KEYS]);
        self.key_messages.fill([0; KEYS]);
        self.lane_second.fill(0);
        self.snapshot_order.clear();
    }
    pub fn record(
        &mut self,
        id: u32,
        key: i32,
        category: Category,
        bytes: i64,
        frame: &[u8],
        split: i64,
    ) {
        self.probes += 1;
        let slot = self.slot;
        let p = self.peer(id);
        if split > 0 {
            p.add(slot, Category::Heavy, (bytes - split).max(0));
            p.add(slot, Category::Light, split);
            return;
        }
        let category = if category == Category::Other && key != 0 {
            Category::Keyed
        } else {
            category
        };
        p.add(slot, category, bytes);
        if category == Category::Other && key == 0 {
            self.ordered(frame, bytes);
        } else if category == Category::Keyed {
            let family = if (0..16).contains(&key) {
                key as usize
            } else {
                16
            };
            self.key_bytes[slot][family] += bytes;
            self.key_messages[slot][family] += 1;
        }
    }
    fn ordered(&mut self, frame: &[u8], bytes: i64) {
        let base = self.slot * FMIDS;
        let mut consumed = 0;
        let mut first = None;
        if frame.len() >= 4 {
            let cb = u16::from_le_bytes([frame[0], frame[1]]) as usize;
            if cb >= 4 && Some(cb) == frame.len().checked_sub(4) {
                let id = (u16::from_le_bytes([frame[2], frame[3]]) as usize).min(FMIDS - 1);
                self.lane_bytes[base + id] += bytes;
                self.lane_messages[base + id] += 1;
                return;
            }
        }
        while frame.len() - consumed >= 4 {
            let cb = u16::from_le_bytes([frame[consumed], frame[consumed + 1]]) as usize;
            if cb < 4 || consumed + cb > frame.len() {
                break;
            }
            let id = (u16::from_le_bytes([frame[consumed + 2], frame[consumed + 3]]) as usize)
                .min(FMIDS - 1);
            self.lane_bytes[base + id] += cb as i64;
            self.lane_messages[base + id] += 1;
            first.get_or_insert(base + id);
            consumed += cb;
        }
        if let Some(first) = first {
            self.lane_bytes[first] += (bytes - consumed as i64).max(0);
        } else {
            self.lane_bytes[base] += bytes;
            self.lane_messages[base] += 1;
        }
    }
    pub fn window_bytes(&self, category: Category, second: i64) -> i64 {
        self.peers
            .values()
            .map(|p| p.window(second, category as usize, false))
            .sum()
    }
    fn total(&self, second: i64) -> i64 {
        self.peers.values().map(|p| p.total(second)).sum()
    }
    fn trend(&self, category: Category, second: i64) -> String {
        (second - 4..=second)
            .map(|s| {
                if s < 0 {
                    return "0".into();
                }
                let slot = s as usize % SLOTS;
                self.peers
                    .values()
                    .filter(|p| p.stamps[slot] == s)
                    .map(|p| p.bytes[slot][category as usize])
                    .sum::<i64>()
                    .to_string()
            })
            .collect::<Vec<_>>()
            .join(",")
    }
    fn lane(&self, index: usize, second: i64, keyed: bool, messages: bool) -> i64 {
        (0..SLOTS)
            .filter(|&s| self.lane_second[s] >= second - 4 && self.lane_second[s] <= second)
            .map(|s| match (keyed, messages) {
                (true, true) => self.key_messages[s][index],
                (true, false) => self.key_bytes[s][index],
                (false, true) => self.lane_messages[s * FMIDS + index],
                (false, false) => self.lane_bytes[s * FMIDS + index],
            })
            .sum()
    }
    pub fn report(&mut self, report: Report<'_>, out: &mut Output) {
        let Report {
            now_seconds,
            window_seconds,
            unix,
            subjects,
            queues,
            csv,
        } = report;
        let second = now_seconds as i64;
        let total = self.total(second);
        let bps = total as f64 / window_seconds;
        let cats = [
            Category::Heavy,
            Category::Light,
            Category::Keyed,
            Category::Chat,
            Category::Other,
        ];
        let bytes = cats.map(|c| self.window_bytes(c, second));
        let messages: i64 = self
            .peers
            .values()
            .map(|p| {
                (0..CATEGORIES)
                    .map(|c| p.window(second, c, true))
                    .sum::<i64>()
            })
            .sum();
        writeln!(out.stdout, "[broadcast-budget] windowSecs={} peers={} bytes={total} bps={} perPeerBps={} msgs={messages}", n(window_seconds, 3, false), self.peers.len(), n(bps, 0, false), n(if self.peers.is_empty() { 0. } else { bps / self.peers.len() as f64 }, 0, false)).expect("string");
        writeln!(
            out.stdout,
            "[bb-category] bytes={} pct={}/{}/{}/{}/{}",
            split(bytes),
            pct(bytes[0], total),
            pct(bytes[1], total),
            pct(bytes[2], total),
            pct(bytes[3], total),
            pct(bytes[4], total)
        )
        .expect("string");
        writeln!(out.stdout, "[bb-trend] seconds=[-4,-3,-2,-1,0] heavy=[{}] light=[{}] keyed=[{}] chat=[{}] other=[{}]", self.trend(cats[0], second), self.trend(cats[1], second), self.trend(cats[2], second), self.trend(cats[3], second), self.trend(cats[4], second)).expect("string");
        let lane: Vec<_> = (0..FMIDS)
            .filter_map(|id| {
                let b = self.lane(id, second, false, false);
                (b > 0).then_some((id, b, self.lane(id, second, false, true)))
            })
            .collect();
        let lane_total: i64 = lane.iter().map(|r| r.1).sum();
        let other_msgs: i64 = self
            .peers
            .values()
            .map(|p| p.window(second, Category::Other as usize, true))
            .sum();
        let key_msgs: i64 = self
            .peers
            .values()
            .map(|p| p.window(second, Category::Keyed as usize, true))
            .sum();
        writeln!(out.stdout, "[bb-lane] ordered=bytes={} msgs={other_msgs} ids={} attributedBytes={lane_total} pct={} keyed=bytes={} msgs={key_msgs} pct={}", bytes[4], lane.len(), pct(bytes[4], total), bytes[2], pct(bytes[2], total)).expect("string");
        let mut ranked = lane.clone();
        ranked.sort_by_key(|(id, b, _)| (std::cmp::Reverse(*b), *id));
        ranked.truncate(8);
        let mut parts: Vec<String> = ranked
            .iter()
            .map(|(id, b, m)| {
                format!(
                    "fmid={id}({}) bytes={b} msgs={m} pct={}",
                    message_name(*id),
                    pct(*b, bytes[4])
                )
            })
            .collect();
        let shown: i64 = ranked.iter().map(|r| r.1).sum();
        if lane_total - shown > 0 || lane.len() > ranked.len() {
            parts.push(format!(
                "rest=bytes={} ids={} msgs={}",
                lane_total - shown,
                lane.len() - ranked.len(),
                other_msgs - ranked.iter().map(|r| r.2).sum::<i64>()
            ));
        }
        writeln!(out.stdout, "[bb-other] {}", parts.join(" | ")).expect("string");
        let keys: Vec<_> = (0..KEYS)
            .filter_map(|k| {
                let b = self.lane(k, second, true, false);
                (b > 0).then_some((k, b, self.lane(k, second, true, true)))
            })
            .collect();
        let parts: Vec<_> = keys
            .iter()
            .map(|(k, b, m)| {
                format!(
                    "key={k}:{} bytes={b} msgs={m} pct={}",
                    key_name(*k),
                    pct(*b, bytes[2])
                )
            })
            .collect();
        writeln!(
            out.stdout,
            "[bb-keyed] {}",
            if parts.is_empty() {
                "bytes=0 msgs=0".into()
            } else {
                parts.join(" | ")
            }
        )
        .expect("string");
        let mut age = Age::default();
        let mut why = [0_i64; 11];
        let mut why_never = [0_i64; 11];
        let mut never = 0;
        let visible: usize = self
            .viewers
            .values()
            .filter_map(|v| v.tracked.as_ref())
            .map(Vec::len)
            .sum();
        for p in self.peers.values() {
            if let Some(tracked) = &p.viewer.tracked {
                for id in tracked {
                    if let Some(stamp) = p.pose(*id) {
                        self.tally(&mut age, &mut why, p, stamp, subjects);
                    } else {
                        never += 1;
                        why_never[classify(
                            subjects.iter().find(|s| s.ship == *id),
                            p,
                            None,
                            self.sim_ms,
                            true,
                        )] += 1;
                    }
                }
            } else {
                for stamp in &p.poses {
                    self.tally(&mut age, &mut why, p, stamp, subjects);
                }
            }
        }
        writeln!(out.stdout, "[bb-age] visiblePairs={visible} ships={} neverPosed={never} {} older1s={} older3s={} simMs={}", age.count, age.text(), age.older1, age.older3, n(self.sim_ms, 0, false)).expect("string");
        writeln!(
            out.stdout,
            "[bb-age-why] older3s={} {}",
            age.older3,
            why_text(why)
        )
        .expect("string");
        writeln!(
            out.stdout,
            "[bb-age-why] neverPosed={never} {}",
            why_text(why_never)
        )
        .expect("string");
        writeln!(out.stdout, "[bb-queue] queuedBytesTotal={} queuedBytesMax={} orderedPendingMax={} streamPendingMax={} oldestGuaranteedMs={} coalescedSnapshots={} droppedStreamFrames={}", queues.total_bytes, queues.max_bytes, queues.ordered, queues.stream, queues.oldest_guaranteed_ms, queues.coalesced - self.last_coalesced, queues.dropped - self.last_dropped).expect("string");
        self.last_coalesced = queues.coalesced;
        self.last_dropped = queues.dropped;
        let mut peers: Vec<_> = self
            .peers
            .iter()
            .filter(|(_, p)| p.total(second) > 0)
            .collect();
        peers.sort_by_key(|(id, p)| (std::cmp::Reverse(p.total(second)), **id));
        peers.truncate(10);
        for (&id, p) in peers {
            let b = p.total(second);
            let mut a = Age::default();
            for stamp in &p.poses {
                if p.viewer
                    .tracked
                    .as_ref()
                    .is_none_or(|t| t.contains(&stamp.ship))
                {
                    a.record((self.sim_ms - stamp.sim_ms).max(0.) / 1000.);
                }
            }
            let tracked = p.viewer.tracked.as_ref().map_or(0, Vec::len);
            let swept = if p.sweeps == 0 {
                -1
            } else {
                (self.sim_ms - p.last_sweep_ms).max(0.) as i64
            };
            let label = match p.viewer.ship {
                Some(ship) => format!(
                    "ship={ship} side={}",
                    p.viewer.side.map_or_else(|| "-".into(), |s| s.to_string())
                ),
                None => "ship=- side=-".into(),
            };
            let msgs: i64 = (0..CATEGORIES).map(|c| p.window(second, c, true)).sum();
            writeln!(out.stdout, "[bb-top] peer={id} {label} bytes={b} pct={} {} msgs={msgs} ageShips={} neverPosed={} sweptAgoMs={swept} {}", pct(b, total), split(cats.map(|c| p.window(second, c as usize, false))), a.count, (tracked as i64 - a.count).max(0), a.text()).expect("string");
        }
        if !csv {
            return;
        }
        let prefix = format!("{unix},{}", n(window_seconds, 3, true));
        writeln!(out.csv, "{prefix},bb-total,bytes={total},bps={},heavy={},light={},keyed={},chat={},other={},ships={},p50ms={},p95ms={},maxms={}", n(bps, 0, false), bytes[0], bytes[1], bytes[2], bytes[3], bytes[4], age.count, n(age.quantile(0.5) * 1000., 0, false), n(age.quantile(0.95) * 1000., 0, false), n(age.max * 1000., 0, false)).expect("string");
        let order = if self.snapshot_order.is_empty() {
            self.registry.order()
        } else {
            self.snapshot_order.clone()
        };
        let mut peers: Vec<_> = self.peers.iter().collect();
        peers.sort_by_key(|(id, p)| {
            (
                std::cmp::Reverse(p.total(second)),
                order.iter().position(|v| v == *id).unwrap_or(**id as usize),
            )
        });
        for (&id, p) in peers.into_iter().take(10) {
            let b = cats.map(|c| p.window(second, c as usize, false));
            writeln!(out.csv, "{prefix},bb-peer,peer={id},bytes={},heavy={},light={},keyed={},chat={},other={},ships={}", p.total(second), b[0], b[1], b[2], b[3], b[4], p.poses.len()).expect("string");
        }
        for (id, b, m) in lane {
            writeln!(
                out.csv,
                "{prefix},bb-other,fmid={id},name={},bytes={b},msgs={m}",
                message_name(id)
            )
            .expect("string");
        }
        for (key, b, m) in keys {
            writeln!(out.csv, "{prefix},bb-keyed,key={key},bytes={b},msgs={m}").expect("string");
        }
    }
    fn tally(
        &self,
        age: &mut Age,
        why: &mut [i64; 11],
        p: &Peer,
        stamp: &Stamp,
        subjects: &[Subject],
    ) {
        let seconds = (self.sim_ms - stamp.sim_ms).max(0.) / 1000.;
        age.record(seconds);
        if seconds > 3. {
            why[classify(
                subjects.iter().find(|s| s.ship == stamp.ship),
                p,
                Some(stamp),
                self.sim_ms,
                false,
            )] += 1;
        }
    }
}
fn split(b: [i64; 5]) -> String {
    format!(
        "heavy={} light={} keyed={} chat={} other={}",
        b[0], b[1], b[2], b[3], b[4]
    )
}
fn pct(v: i64, total: i64) -> String {
    n(
        if total > 0 {
            100. * v as f64 / total as f64
        } else {
            0.
        },
        1,
        false,
    )
}
fn key_name(key: usize) -> String {
    match key {
        1 => "shipStates(78 teammate posBatch)",
        2 => "shipsUpdate(175/176 HEAVY/LIGHT)",
        3 => "stations(57)",
        4 => "asteroids(179)",
        5 => "probes(92)",
        6 => "missiles(205)",
        7 => "missileLock(204)",
        8 => "missileTrack(208)",
        9 => "ownMining(206)",
        12 => "ownPose(78 own ship, guaranteed)",
        13 => "ownCloak(220)",
        16 => "other keys",
        _ => return format!("key={key}"),
    }
    .into()
}
const REASONS: [&str; 11] = [
    "docked",
    "dead",
    "lifepod",
    "parented",
    "otherSector",
    "viewerNotSwept",
    "stationary",
    "starved",
    "subjectUnknown",
    "newPair",
    "unserved",
];
fn why_text(counts: [i64; 11]) -> String {
    REASONS
        .iter()
        .zip(counts)
        .map(|(k, v)| format!("{k}={v}"))
        .collect::<Vec<_>>()
        .join(" ")
}
fn classify(
    subject: Option<&Subject>,
    p: &Peer,
    stamp: Option<&Stamp>,
    now: f64,
    never: bool,
) -> usize {
    let Some(s) = subject else {
        return 8;
    };
    if s.docked {
        return 0;
    }
    if s.dead {
        return 1;
    }
    if s.lifepod {
        return 2;
    }
    if s.parented {
        return 3;
    }
    if p.sweeps == 0 || now - p.last_sweep_ms > 3000. {
        return 5;
    }
    if p.viewer.ship.is_none() || p.viewer.sector != s.sector {
        return 4;
    }
    let stationary = stamp.and_then(|s| s.position).is_some_and(|pos| {
        let d = [
            s.position[0] - pos[0],
            s.position[1] - pos[1],
            s.position[2] - pos[2],
        ];
        let dist = d[0] * d[0] + d[1] * d[1] + d[2] * d[2];
        let v = s.velocity;
        dist <= 0.01 && v[0] * v[0] + v[1] * v[1] + v[2] * v[2] <= 1.
    });
    if never {
        if now - p.first_sweep_ms <= 3000. {
            9
        } else {
            10
        }
    } else if stationary {
        6
    } else {
        7
    }
}
struct Age {
    bins: [i64; 202],
    count: i64,
    max: f64,
    older1: i64,
    older3: i64,
}
impl Default for Age {
    fn default() -> Self {
        Self {
            bins: [0; 202],
            count: 0,
            max: 0.,
            older1: 0,
            older3: 0,
        }
    }
}
impl Age {
    fn record(&mut self, seconds: f64) {
        self.bins[(seconds * 20.).ceil().min(201.) as usize] += 1;
        self.count += 1;
        self.max = self.max.max(seconds);
        if seconds > 1. {
            self.older1 += 1;
        }
        if seconds > 3. {
            self.older3 += 1;
        }
    }
    fn quantile(&self, q: f64) -> f64 {
        let rank = (self.count as f64 * q).ceil() as i64;
        if rank == 0 {
            return 0.;
        }
        let mut count = 0;
        for (i, bin) in self.bins.iter().enumerate() {
            count += bin;
            if count >= rank {
                return if i == 201 {
                    self.max
                } else {
                    self.max.min(i as f64 / 20.)
                };
            }
        }
        self.max
    }
    fn text(&self) -> String {
        format!(
            "samples={} p50={}ms p95={}ms max={}ms",
            self.count,
            n(self.quantile(0.5) * 1000., 0, false),
            n(self.quantile(0.95) * 1000., 0, false),
            n(self.max * 1000., 0, false)
        )
    }
}

pub fn resolve_flag(configured: bool, environment: Option<&str>) -> Result<bool, &'static str> {
    match environment.map(|s| s.trim().to_lowercase()).as_deref() {
        None | Some("") => Ok(configured),
        Some("1" | "true") => Ok(true),
        Some("0" | "false") => Ok(false),
        _ => Err("ALLEGIANCE_BROADCAST_TELEMETRY must be 0/1 or false/true"),
    }
}

/// P983 `InitBroadcastTelemetry`: called only when the budget switch is on.
pub fn boot_banner(profiler_enabled: bool) -> String {
    let mut text="[boot] *** BROADCAST BUDGET TELEMETRY ACTIVE (profiler.broadcastBudget=true) — per-peer/per-category egress + update age; MEASUREMENT ONLY (nothing sent, ordered or rate-limited changes) ***".to_owned();
    if !profiler_enabled {
        text.push_str(" records only: profiler.enabled=false, so the periodic report does not run (it rides the P600 profiler window)");
    }
    text
}
