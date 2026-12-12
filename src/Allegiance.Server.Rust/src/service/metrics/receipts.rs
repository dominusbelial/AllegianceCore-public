//! C# port receipts: SC1 `SkillTelemetry.cs:42-134`, P942
//! `Server.ResearchTelemetry.cs:11-39`, P699b/P699c `PodTripTelemetry.cs:12-141`.
//! Lifecycle facts/geometry come from the sim owners; receipts never issue orders.
use super::{json::Value as J, number as n, profiler::quantile};
/// P1071 monthly disk rotation is already owned by RS-H64; use that exact writer
/// (bounded queue, twelve-month prune, byte cap, failure/drop counters).
pub use crate::service::results::playlog;
use std::collections::BTreeMap;
use std::fmt::Write as _;

pub const CATALOGUE: [(&str, i64); 32] = [
    ("flight", 50),
    ("warp", 20),
    ("autopilot", 5),
    ("targeting", 50),
    ("guns", 1000),
    ("missiles", 100),
    ("chaff", 10),
    ("booster", 20),
    ("cloak", 5),
    ("probes", 10),
    ("scouting", 10),
    ("mines", 5),
    ("ship-damage", 100),
    ("station-damage", 20),
    ("station-kills", 1),
    ("nanite-ship", 10),
    ("nanite-station", 10),
    ("order-goto", 5),
    ("order-attack", 5),
    ("order-build", 2),
    ("order-repair", 2),
    ("drone-build", 2),
    ("drone-mine", 10),
    ("eject", 10),
    ("pod-rescue", 2),
    ("dock", 20),
    ("relaunch", 20),
    ("purchase", 20),
    ("research", 5),
    ("chat", 5),
    ("voice", 5),
    ("ship-kills", 20),
];
struct Side {
    counts: [i64; 32],
    damage: [[i64; 256]; 2],
}
impl Default for Side {
    fn default() -> Self {
        Self {
            counts: [0; 32],
            damage: [[0; 256]; 2],
        }
    }
}
pub struct Skills {
    pub match_id: i64,
    pub completed: bool,
    sides: BTreeMap<i16, Side>,
}
impl Skills {
    pub fn new(match_id: i64, sides: &[i16]) -> Self {
        Self {
            match_id,
            completed: false,
            sides: sides.iter().map(|s| (*s, Side::default())).collect(),
        }
    }
    pub fn record(&mut self, side: Option<i16>, skill: usize) {
        if !self.completed
            && let Some(c) = side.and_then(|s| self.sides.get_mut(&s))
        {
            c.counts[skill] += 1;
        }
    }
    pub fn damage(&mut self, side: Option<i16>, station: bool, kind: u8) {
        if !self.completed
            && let Some(c) = side.and_then(|s| self.sides.get_mut(&s))
        {
            c.damage[usize::from(station)][kind as usize] += 1;
        }
    }
    pub fn count(&self, side: i16, skill: usize) -> i64 {
        self.sides[&side].counts[skill]
    }
    /// Read-only facts for H65's existing requested-skills row writer. Queries
    /// neither finalize nor reset counters (SkillTelemetry.cs:98-116).
    pub fn snapshot(&self) -> crate::service::admin::skills::MissionSkills {
        use crate::service::admin::skills::{MissionSkills, SideSkills};
        MissionSkills {
            match_number: self.match_id,
            sides: self
                .sides
                .iter()
                .map(|(&side, c)| SideSkills {
                    side,
                    counts: c.counts,
                    damage: c
                        .damage
                        .iter()
                        .enumerate()
                        .flat_map(|(target, buckets)| {
                            buckets
                                .iter()
                                .enumerate()
                                .filter_map(move |(kind, &count)| {
                                    (count != 0).then_some((target as u8, kind as u8, count))
                                })
                        })
                        .collect(),
                })
                .collect(),
        }
    }
    pub fn write(&mut self, out: &mut String, final_report: bool) {
        if final_report && self.completed {
            return;
        }
        if final_report {
            self.completed = true;
        }
        for (side, c) in &self.sides {
            let prefix = format!("[skills] match {} side {side}", self.match_id);
            writeln!(
                out,
                "{prefix} {}",
                if final_report { "final" } else { "snapshot" }
            )
            .expect("string");
            let counts = CATALOGUE
                .iter()
                .zip(c.counts)
                .map(|((id, _), count)| format!("{id} {count}"))
                .collect::<Vec<_>>()
                .join(" ");
            writeln!(out, "{prefix}: {counts}").expect("string");
            let covered = CATALOGUE
                .iter()
                .zip(c.counts)
                .filter(|((_, min), count)| count >= min)
                .count();
            writeln!(out, "{prefix} coverage {covered}/32").expect("string");
            let mut damage = Vec::new();
            for target in 0..2 {
                for kind in 0..256 {
                    if c.damage[target][kind] != 0 {
                        damage.push(format!(
                            "{}-{kind} {}",
                            if target == 1 { "station" } else { "ship" },
                            c.damage[target][kind]
                        ));
                    }
                }
            }
            writeln!(out, "{prefix} damage-types: {}", damage.join(" ")).expect("string");
        }
    }
}
#[derive(Default)]
pub struct Research {
    tallies: BTreeMap<(u64, i16), (i64, f64, f64)>,
}
pub struct Development<'a> {
    pub side: i16,
    pub civ: i16,
    pub civ_name: &'a str,
    pub tech: i16,
    pub name: &'a str,
}
impl Research {
    pub fn record(&mut self, mission: u64, d: &Development<'_>, now: f64, out: &mut String) {
        let tally = self
            .tallies
            .entry((mission, d.side))
            .or_insert((0, now, now));
        tally.0 += 1;
        tally.2 = now;
        writeln!(
            out,
            "[research-done] side {} civ {} '{}' tech {} '{}' at sim-t {}",
            d.side,
            d.civ,
            d.civ_name,
            d.tech,
            d.name,
            n(now, 3, true)
        )
        .expect("string");
    }
    pub fn summary(&self, mission: u64, match_id: i64, sides: &[(i16, i16)], out: &mut String) {
        for (side, civ) in sides {
            let tally = self
                .tallies
                .get(&(mission, *side))
                .copied()
                .unwrap_or_default();
            let first = if tally.0 == 0 {
                "none".into()
            } else {
                n(tally.1, 3, true)
            };
            let last = if tally.0 == 0 {
                "none".into()
            } else {
                n(tally.2, 3, true)
            };
            writeln!(out, "[research] match {match_id} side {side} civ {civ}: {} developments, first at {first}, last at {last}", tally.0).expect("string");
        }
    }
    pub fn retire(&mut self, mission: u64) {
        self.tallies.retain(|(m, _), _| *m != mission);
    }
}
#[derive(Clone, Debug)]
pub struct Home {
    pub sector: i16,
    pub station: i16,
    pub station_type: i16,
    pub model: String,
    pub radius: f32,
    pub position: [f32; 3],
    pub forward: [f32; 3],
    pub up: [f32; 3],
}
#[derive(Clone, Debug, Default)]
pub struct Pod {
    /// Instance identity, separate from the recyclable wire ship id.
    pub instance: u64,
    pub ship: i16,
    pub side: Option<i16>,
    pub sector: Option<i16>,
    pub hull: i16,
    pub capabilities: i16,
    pub length: f32,
    pub oxygen_deadline: Option<f64>,
    pub position: [f32; 3],
    pub velocity: [f32; 3],
    pub forward: [f32; 3],
    pub up: [f32; 3],
    pub turns: [f32; 3],
    /// The H43 garage test at this sample, using the real landing-bay geometry.
    pub in_garage: bool,
}
#[derive(Clone)]
struct Trip {
    start: f64,
    hull: i16,
    capabilities: i16,
    allowance: f64,
    eject_sector: i16,
    home: Option<Home>,
    route: Vec<(i16, f64)>,
    home_at: Option<f64>,
    radius_at: Option<f64>,
    bay_at: Option<f64>,
    approach_at: Option<f64>,
    last_sample: f64,
    wait: f64,
    near_bay: bool,
}
impl Trip {
    fn observe(&mut self, p: &Pod, now: f64) {
        if let Some(sector) = p.sector
            && self.route.last().is_some_and(|v| v.0 != sector)
        {
            self.route.push((sector, now));
        }
        if self.near_bay {
            self.wait += (now - self.last_sample).max(0.);
        }
        self.last_sample = now;
        self.near_bay = false;
        let Some(home) = &self.home else {
            return;
        };
        if p.sector != Some(home.sector) {
            return;
        }
        self.home_at.get_or_insert(now);
        let radius = home.radius + p.length / 2.;
        let d = [
            p.position[0] - home.position[0],
            p.position[1] - home.position[1],
            p.position[2] - home.position[2],
        ];
        let dist = d[0] * d[0] + d[1] * d[1] + d[2] * d[2];
        self.near_bay = dist <= (radius + 50.) * (radius + 50.);
        if self.near_bay {
            self.approach_at.get_or_insert(now);
        }
        if dist > radius * radius {
            return;
        }
        self.radius_at.get_or_insert(now);
        if p.in_garage {
            self.bay_at.get_or_insert(now);
        }
    }
}
#[derive(Clone)]
pub struct PodResult {
    pub value: J,
    pub outcome: String,
    pub seconds: f64,
    pub allowance: f64,
    pub waited: f64,
    pub home_at: Option<f64>,
}
#[derive(Default)]
pub struct Pods {
    active: BTreeMap<u64, Trip>,
    window: Vec<PodResult>,
    next_window: f64,
}
impl Pods {
    pub fn active_count(&self) -> usize {
        self.active.len()
    }
    pub fn begin(&mut self, p: &Pod, now: f64, home: Option<Home>, out: &mut String) {
        let Some(sector) = p.sector else {
            return;
        };
        let allowance = p.oxygen_deadline.map_or(0., |deadline| deadline - now);
        writeln!(
            out,
            "[pod-trip] eject ship={} side={} sector={sector} at={} oxygen={} home={} station={}",
            p.ship,
            opt_int(p.side),
            n(now, 2, false),
            n(allowance, 2, false),
            opt_int(home.as_ref().map(|h| h.sector)),
            opt_int(home.as_ref().map(|h| h.station))
        )
        .expect("string");
        self.active.insert(
            p.instance,
            Trip {
                start: now,
                hull: p.hull,
                capabilities: p.capabilities,
                allowance,
                eject_sector: sector,
                home,
                route: vec![(sector, now)],
                home_at: None,
                radius_at: None,
                bay_at: None,
                approach_at: None,
                last_sample: now,
                wait: 0.,
                near_bay: false,
            },
        );
        if self.next_window == 0. {
            self.next_window = now + 60.;
        }
    }
    pub fn observe(&mut self, p: &Pod, now: f64) {
        if let Some(trip) = self.active.get_mut(&p.instance) {
            trip.observe(p, now);
        }
    }
    pub fn end(&mut self, p: &Pod, now: f64, outcome: &str, out: &mut String) -> Option<PodResult> {
        let mut t = self.active.remove(&p.instance)?;
        t.observe(p, now);
        let home = t.home.as_ref();
        let fields = vec![
            ("Ship", J::from(p.ship)),
            ("Side", option(p.side.map(J::from))),
            ("Outcome", J::from(outcome)),
            ("EjectSector", J::from(t.eject_sector)),
            ("EjectAt", J::Float(t.start)),
            ("HomeSector", option(home.map(|h| J::from(h.sector)))),
            ("Station", option(home.map(|h| J::from(h.station)))),
            (
                "Route",
                J::Array(
                    t.route
                        .iter()
                        .map(|(sector, at)| {
                            object(vec![("Sector", J::from(*sector)), ("At", J::Float(*at))])
                        })
                        .collect(),
                ),
            ),
            ("HomeAt", option(t.home_at.map(J::Float))),
            ("RadiusAt", option(t.radius_at.map(J::Float))),
            ("BayAt", option(t.bay_at.map(J::Float))),
            ("ApproachAt", option(t.approach_at.map(J::Float))),
            ("EndAt", J::Float(now)),
            ("EndSector", option(p.sector.map(J::from))),
            ("EndPosition", vec3(p.position)),
            ("Seconds", J::Float(now - t.start)),
            ("OxygenAllowance", J::Float(t.allowance)),
            ("WaitedAtBay", J::Float(t.wait)),
            ("PodHull", J::from(t.hull)),
            ("PodCapabilities", J::from(t.capabilities)),
            ("StationType", option(home.map(|h| J::from(h.station_type)))),
            (
                "StationModel",
                option(home.map(|h| J::from(h.model.as_str()))),
            ),
            ("StationRadius", option(home.map(|h| J::Single(h.radius)))),
            ("StationPosition", option(home.map(|h| vec3(h.position)))),
            ("StationForward", option(home.map(|h| vec3(h.forward)))),
            ("StationUp", option(home.map(|h| vec3(h.up)))),
            ("EndVelocity", vec3(p.velocity)),
            ("EndForward", vec3(p.forward)),
            ("EndUp", vec3(p.up)),
            ("EndTurnRates", vec3(p.turns)),
        ];
        let result = PodResult {
            value: object(fields),
            outcome: outcome.into(),
            seconds: now - t.start,
            allowance: t.allowance,
            waited: t.wait,
            home_at: t.home_at,
        };
        writeln!(out, "[pod-trip] {}", result.value.text()).expect("string");
        self.window.push(result.clone());
        Some(result)
    }
    pub fn sample_window(&mut self, now: f64, out: &mut String) {
        if self.next_window != 0. && now >= self.next_window {
            self.flush(now, out);
            self.next_window = now + 60.;
        }
    }
    pub fn flush(&mut self, now: f64, out: &mut String) {
        let count =
            |predicate: fn(&PodResult) -> bool| self.window.iter().filter(|r| predicate(r)).count();
        let times: Vec<_> = self.window.iter().map(|r| r.seconds).collect();
        let waits: Vec<_> = self.window.iter().map(|r| r.waited).collect();
        let allowances: Vec<_> = self
            .window
            .iter()
            .map(|r| r.allowance)
            .chain(self.active.values().map(|t| t.allowance))
            .collect();
        writeln!(out, "[pod-trip] window at={} docked={} rescued={} oxygen={} oxygen-home={} other={} active={} median-trip-s={} p95-trip-s={} oxygen-allowance-s={} waited-at-bay-s={}", n(now, 2, false), count(|r| r.outcome == "docked"), count(|r| matches!(r.outcome.as_str(), "rescued" | "station-rescued")), count(|r| r.outcome == "oxygen"), count(|r| r.outcome == "oxygen" && r.home_at.is_some()), count(|r| !matches!(r.outcome.as_str(), "oxygen" | "docked" | "rescued" | "station-rescued")), self.active.len(), n(quantile(&times, 0.5), 2, false), n(quantile(&times, 0.95), 2, false), n(quantile(&allowances, 0.5), 2, false), n(quantile(&waits, 0.95), 2, false)).expect("string");
        self.window.clear();
    }
}
fn opt_int(value: Option<i16>) -> String {
    value.map(|v| v.to_string()).unwrap_or_default()
}
fn option(value: Option<J>) -> J {
    value.unwrap_or(J::Null)
}
fn vec3(value: [f32; 3]) -> J {
    J::Array(value.into_iter().map(J::Single).collect())
}
fn object(fields: Vec<(&str, J)>) -> J {
    J::Object(fields.into_iter().map(|(k, v)| (k.into(), v)).collect())
}

/// Receipt formatting for typed facts supplied by strategy/showcase owners.
/// The caller supplies property order matching its frozen record schema.
pub fn json_line(tag: &str, value: &J) -> String {
    format!("[{tag}] {}\n", value.text())
}

/// P825/P929/P930/P953 assembly/rotation record. Owners supply resolved civ,
/// goal and placement facts; formatting never selects a winner or a map.
pub struct Matchup {
    pub number: i64,
    pub seed: i32,
    pub goals: String,
    pub sides: Vec<(i16, i16, String, Option<String>)>,
    pub homes: String,
    pub map: String,
    pub cap: f64,
}
impl Matchup {
    pub fn details(&self) -> String {
        format!(
            "match={} seed={}{} {}{}{} cap={}",
            self.number,
            self.seed,
            self.goals,
            self.sides
                .iter()
                .map(|(s, c, name, plan)| format!(
                    "side{s}={c}:{name}({})",
                    plan.as_deref().unwrap_or("none")
                ))
                .collect::<Vec<_>>()
                .join(" "),
            self.homes,
            self.map,
            n(self.cap, 3, true)
        )
    }
    pub fn assembled(&self, mission: i32) -> String {
        format!("[matchup] mission #{mission} {}", self.details())
    }
    pub fn game_over(
        &self,
        mission: i32,
        winner: Option<i16>,
        peers: usize,
        packet_bytes: usize,
    ) -> String {
        format!(
            "[gameover] mission #{mission} -> Stage Over, iSideWinner={}, {peers} peer(s), result packet {packet_bytes} bytes; {}",
            winner.map_or_else(|| "NA(draw)".into(), |s| s.to_string()),
            self.details()
        )
    }
}
/// P745/P745B: receipts for the already-resolved H58/H52 facts.
pub fn finale_armed(epoch: &str, armed_by: i16, deadline: f64, timeout: i32) -> String {
    format!(
        "[finale] research showcase epoch={epoch} armedBy={armed_by}: bounded finale armed; deadline={}; timeout={timeout}s; legal loadouts only, native station damage may be unavailable",
        n(deadline, 3, true)
    )
}
pub fn finale_deadline(
    winner: i16,
    criterion: &str,
    values: &str,
    epoch: &str,
    armed_by: Option<i16>,
) -> String {
    let mut line = format!(
        "[finale] deadline winner side={winner} by={criterion} values={values} epoch={epoch}"
    );
    if let Some(side) = armed_by {
        write!(line, " armedBy={side}").expect("string");
    }
    line
}
pub fn finale_cap(winner: i16, criterion: &str, values: &str, elapsed: f64) -> String {
    format!(
        "[finale] cap winner side={winner} by={criterion} values={values} elapsed={}",
        n(elapsed, 3, true)
    )
}

/// Frozen mission graph/station observations for P699's diagnostic destination.
/// Selection never grants a dock or issues an order (`PodTripTelemetry.cs:56-68`).
pub struct PodSector {
    pub id: i16,
    pub destinations: Vec<i16>,
}
pub struct HomeCandidate {
    pub home: Home,
    pub side: i16,
    pub dead: bool,
    pub restart: bool,
}
pub fn choose_pod_home(
    pod: &Pod,
    sectors: &[PodSector],
    stations: &[HomeCandidate],
) -> Option<Home> {
    let start = pod.sector?;
    let side = pod.side?;
    let mut distances = std::collections::BTreeMap::from([(start, 0_usize)]);
    let mut queue = std::collections::VecDeque::from([start]);
    while let Some(id) = queue.pop_front() {
        let next_distance = distances[&id] + 1;
        if let Some(sector) = sectors.iter().find(|s| s.id == id) {
            for &next in &sector.destinations {
                if let std::collections::btree_map::Entry::Vacant(e) = distances.entry(next) {
                    e.insert(next_distance);
                    queue.push_back(next);
                }
            }
        }
    }
    let mut best: Option<(&Home, usize, f32)> = None;
    // Stable tie order is Mission.Sectors then each sector's station registry,
    // independent of the BFS/dictionary traversal order.
    for sector in sectors {
        let Some(&hops) = distances.get(&sector.id) else {
            continue;
        };
        for candidate in stations
            .iter()
            .filter(|s| s.home.sector == sector.id && !s.dead && s.restart && s.side == side)
        {
            let home = &candidate.home;
            let d = [
                home.position[0] - pod.position[0],
                home.position[1] - pod.position[1],
                home.position[2] - pod.position[2],
            ];
            let distance = d[0] * d[0] + d[1] * d[1] + d[2] * d[2];
            if best.is_none_or(|(_, old_hops, old_distance)| {
                hops < old_hops || (hops == old_hops && distance < old_distance)
            }) {
                best = Some((home, hops, distance));
            }
        }
    }
    best.map(|(home, _, _)| home.clone())
}
impl Pods {
    pub fn begin_from_world(
        &mut self,
        pod: &Pod,
        now: f64,
        sectors: &[PodSector],
        stations: &[HomeCandidate],
        out: &mut String,
    ) {
        self.begin(pod, now, choose_pod_home(pod, sectors, stations), out);
    }
}

/// P942/strategy-owner research observation. The host applies the existing
/// Bots.CivStrategy gate before this prefix, then records the P942 tally/line.
pub fn strategy_research(match_id: i64, cookie: u32, d: &Development<'_>, now: f64) -> String {
    json_line(
        "civ-strategy",
        &object(vec![
            ("kind", J::from("research")),
            ("match", J::Int(match_id)),
            ("cookie", J::UInt(cookie as u64)),
            ("side", J::from(d.side)),
            ("civ", J::from(d.civ)),
            ("tech", J::from(d.tech)),
            ("sim", J::Float(now)),
        ]),
    )
}
