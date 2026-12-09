//! RS-H52A: serial match rules and frozen game-over publication.
//!
//! C# is the oracle: `Mission.Countdown.cs`, `Mission.cs:1438-1747`,
//! `Server.Lobby.cs:55-618,1341-1455,1611-1742,2110-2274`. Native rules and
//! deliberate C# policies are individually classified in
//! `docs/parity/rs-h52a-match.csv`. No random generator is called by this slice.
//! H51 supplies ordered station/side-out and score facts; H48/H49 supply the
//! team-money bucket state. H69 owns scheduling, H52B owns rotation, H64 owns
//! result submission. None shares a new type with the rotation lane.
//!
//! State is ordered, boot-sized storage. Predicates allocate nothing; reusable
//! buffers retain capacity across result publication. The sink must consume
//! borrowed bytes synchronously (or copy/lease them in its own publication
//! plane). Growth for a larger roster/reason is an explicit slow path; no
//! qualifying participant or output is truncated to meet a capacity target.

mod lifecycle;
pub use lifecycle::StationEvent;
mod packets;
mod score;
use crate::world::Stage;
pub use score::{Player, Score};

/// Native MissionParams switches (Igc/igc.h:1511-1556); C# MissionGoals.
#[derive(Clone, Copy, Debug)]
pub struct Goals {
    pub conquest: i16,
    pub territory: i16,
    pub kills: i16,
    pub flags: i16,
    pub artifacts: i16,
    pub money: f32,
    pub duration: f32,
}
impl Default for Goals {
    fn default() -> Self {
        Self {
            conquest: 0,
            territory: 100,
            kills: 0,
            flags: 0,
            artifacts: 0,
            money: 0.0,
            duration: 0.0,
        }
    }
}

/// Stable mission-side registration order, distinct from wire-id order.
#[derive(Clone, Debug)]
pub struct Side {
    pub id: i16,
    pub name: String,
    pub civ: i16,
    pub color: [f32; 4],
    pub active: bool,
    pub ally: Option<i16>,
    pub players: usize,
    pub conquest: u8,
    pub territory: u8,
    pub kills: i16,
    pub deaths: i16,
    pub ejections: i16,
    pub base_kills: i16,
    pub base_captures: i16,
    pub flags: i16,
    pub artifacts: i16,
    /// First BitDevelopment team-money bucket completion (H49).
    pub money_completed: bool,
    /// First development-id-1 bucket's invested milliseconds (H48/H49).
    pub money_milliseconds: i64,
    /// Showcase deadline extension; ordinary kills remain a separate counter.
    pub station_kills: i32,
}
impl Side {
    pub fn new(id: i16, name: impl Into<String>) -> Self {
        Self {
            id,
            name: name.into(),
            civ: -1,
            color: [0.5, 0.5, 0.5, 1.0],
            active: true,
            ally: None,
            players: 0,
            conquest: 0,
            territory: 0,
            kills: 0,
            deaths: 0,
            ejections: 0,
            base_kills: 0,
            base_captures: 0,
            flags: 0,
            artifacts: 0,
            money_completed: false,
            money_milliseconds: 0,
            station_kills: 0,
        }
    }
}

/// Post-mutation H51 station facts. A dead station still registered is counted
/// by the native conquest/restart walks; only LastRestartBases filters dead.
#[derive(Clone, Debug)]
pub struct Station {
    /// Stable instance identity (normally the owner's packed slot/generation),
    /// distinct from the recyclable wire id. C# excludes by ReferenceEquals.
    pub instance: u64,
    pub id: i16,
    pub side: i16,
    pub sector: usize,
    pub name: String,
    pub sector_name: String,
    pub flag: bool,
    pub restart: bool,
    pub dead: bool,
    pub registered: bool,
}

#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum Criterion {
    #[default]
    None,
    Conquest,
    Territory,
    Prosperity,
    Artifacts,
    Flags,
    StationKills,
    Kills,
    Inactive,
}
impl Criterion {
    pub fn name(self) -> &'static str {
        match self {
            Self::None => "",
            Self::Conquest => "conquest",
            Self::Territory => "territory",
            Self::Prosperity => "prosperity",
            Self::Artifacts => "artifacts",
            Self::Flags => "flags",
            Self::StationKills => "station-kills",
            Self::Kills => "kills",
            Self::Inactive => "inactive",
        }
    }
}
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct Decision {
    pub winner: Option<i16>,
    pub changed: bool,
    pub expired: bool,
    pub criterion: Criterion,
}

/// The ordered public seam. Stage changes happen before outputs; game-over
/// publication is guaranteed, before rotation hand-off and the single update
/// check permission. No updater I/O takes place on the tick owner.
#[derive(Debug)]
pub enum Output<'a> {
    StageChanged(Stage),
    LobbyDirty,
    PlayMatchEnded(Option<i16>),
    ResultsReady,
    Publish { connection: u32, packet: &'a [u8] },
    RotationMayStart,
    UpdateCheckMayStart,
    ApplyStartingTech,
    SeedStartingVisibility,
    StartingMoneyAndPayday { now: f64 },
}
pub trait Sink {
    fn emit(&mut self, output: Output<'_>);
}
impl<F: for<'a> FnMut(Output<'a>)> Sink for F {
    fn emit(&mut self, output: Output<'_>) {
        self(output);
    }
}

/// Flags are explicit policy inputs, never inferred from the number of peers.
#[derive(Clone, Copy, Debug, Default)]
pub struct Policy {
    pub training: bool,
    pub debug: bool,
    /// Mutable Mission.AllowEmptyTeams (goals and inactive-side gates).
    pub allow_empty: bool,
    /// GameConfig.AllowEmptyTeams, independently read at countdown expiry.
    /// C# mission-param/SIDE_INACTIVE changes do not update that config field.
    pub start_allow_empty: bool,
    pub pending_rotation: bool,
    pub auto_restart_pending: bool,
    pub showcase: bool,
    pub station_kills_deadline: bool,
}

#[derive(Clone, Debug)]
pub struct Match {
    pub stage: Stage,
    pub goals: Goals,
    pub policy: Policy,
    pub sides: Vec<Side>,
    pub stations: Vec<Station>,
    pub sector_count: usize,
    /// Connected peers in registration order, followed by departed scores.
    /// Out-of-scope peers may be retained; neither audience nor score sees them.
    pub players: Vec<Player>,
    pub countdown_start: f64,
    pub start_deadline: Option<f64>,
    pub winner: Option<i16>,
    pub reason: String,
    pub scores_finalized: bool,
    pub uncredited_station_kills: i32,
    pub float_constants: Vec<f32>,
    packet: Vec<u8>,
    reason_bytes: Vec<u8>,
    roster: Vec<usize>,
    territory_owner: Vec<Option<i16>>,
    territory_mixed: Vec<bool>,
}
impl Match {
    /// Boot/roster admission is a slow path; IDs must be the six wire slots.
    pub fn new(
        sides: Vec<Side>,
        stations: Vec<Station>,
        sector_count: usize,
        players: Vec<Player>,
        float_constants: Vec<f32>,
    ) -> Self {
        assert!(sides.len() <= 6 && sides.iter().all(|s| (0..6).contains(&s.id)));
        assert!(
            sides
                .iter()
                .enumerate()
                .all(|(i, s)| sides[..i].iter().all(|p| p.id != s.id))
        );
        let count = players.len();
        let text_capacity = 4 * sides.iter().map(|s| s.name.len() + 3).sum::<usize>()
            + stations
                .iter()
                .map(|s| s.name.len() + s.sector_name.len())
                .max()
                .unwrap_or(0)
            + 256;
        Self {
            stage: Stage::NotStarted,
            goals: Goals::default(),
            policy: Policy::default(),
            sides,
            stations,
            sector_count,
            players,
            float_constants,
            countdown_start: 0.0,
            start_deadline: None,
            winner: None,
            reason: String::with_capacity(text_capacity),
            scores_finalized: false,
            uncredited_station_kills: 0,
            packet: vec![0; 512 + text_capacity + count * 68],
            reason_bytes: Vec::with_capacity(text_capacity),
            roster: Vec::with_capacity(count),
            territory_owner: vec![None; sector_count],
            territory_mixed: vec![false; sector_count],
        }
    }
    pub fn side(&self, id: i16) -> Option<&Side> {
        self.sides.iter().find(|s| s.id == id)
    }
    fn allied(&self, a: i16, b: i16) -> bool {
        a == b
            || self
                .side(a)
                .zip(self.side(b))
                .is_some_and(|(a, b)| a.ally.is_some() && a.ally == b.ally)
    }
    /// Native fsmission.cpp:3719-3743,3833-3855; last active ally wins.
    pub fn alliance_winner(&self) -> Option<i16> {
        let mut selected = None;
        for a in self.sides.iter().filter(|s| s.active) {
            for b in self.sides.iter().filter(|s| s.active) {
                if !self.allied(a.id, b.id) {
                    return None;
                }
                selected = Some(b.id);
            }
        }
        selected
    }
    /// Ranking seed after H47 populates goal objects. Never declares a
    /// winner: native Igc/missionigc.cpp:3859-3896,4074-4101;
    /// C# Mission.GoalObjects.cs:60-66. Disabled goals retain prior values.
    pub fn initialize_goal_rankings(&mut self) {
        if self.goals.conquest != 0 && !self.sides.is_empty() {
            let percent = (100 / self.sides.len()) as u8;
            for side in &mut self.sides {
                side.conquest = percent;
            }
        }
        if self.goals.territory != 100 {
            for side in &mut self.sides {
                side.territory = (0..self.sector_count)
                    .filter(|&sector| {
                        let mut stations = self
                            .stations
                            .iter()
                            .filter(|s| s.registered && s.sector == sector);
                        stations.next().is_some_and(|s| s.side == side.id)
                            && stations.all(|s| s.side == side.id)
                    })
                    .count() as u8;
            }
        }
    }
    /// Native fsmission.cpp:3575-3743; C# mutation/changed-only winner gates.
    /// `excluded_instance` is the stable object key, never its wire station id.
    pub fn stations_decision(&mut self, excluded_instance: Option<u64>) -> Decision {
        if self.policy.training
            || !(self.stage == Stage::Started
                || self.stage == Stage::Starting && self.policy.allow_empty)
        {
            return Decision::default();
        }
        let mut d = Decision::default();
        if self.goals.conquest != 0 {
            let mut counts = [0i32; 6];
            let mut total = 0;
            for st in self
                .stations
                .iter()
                .filter(|s| s.registered && Some(s.instance) != excluded_instance && s.flag)
            {
                total += 1;
                if let Some(n) = counts.get_mut(st.side as usize) {
                    *n += 1;
                }
            }
            if total != 0 {
                for side in &mut self.sides {
                    let percent = (100 * counts[side.id as usize] / total) as u8;
                    if percent != side.conquest {
                        side.conquest = percent;
                        d.changed = true;
                        if i16::from(percent) >= self.goals.conquest {
                            d.winner = Some(side.id);
                            d.criterion = Criterion::Conquest;
                        }
                    }
                }
            }
            if self.policy.allow_empty && self.sides.iter().filter(|s| s.active).count() == 1 {
                d.winner = None;
            }
        }
        if self.goals.territory != 100 && d.winner.is_none() {
            let mut counts = [0usize; 6];
            // One station pass and one compact sector pass, preserving the
            // within-sector registration order. Storage is prepared at boot.
            self.territory_owner.resize(self.sector_count, None);
            self.territory_mixed.resize(self.sector_count, false);
            self.territory_owner.fill(None);
            self.territory_mixed.fill(false);
            for st in self
                .stations
                .iter()
                .filter(|s| s.registered && Some(s.instance) != excluded_instance)
            {
                if st.sector >= self.sector_count || self.territory_mixed[st.sector] {
                    continue;
                }
                if let Some(owner) = self.territory_owner[st.sector] {
                    if owner != st.side {
                        self.territory_mixed[st.sector] = true;
                    }
                } else {
                    self.territory_owner[st.sector] =
                        self.sides.iter().find(|s| s.id == st.side).map(|s| s.id);
                }
            }
            for (owner, &mixed) in self.territory_owner.iter().zip(&self.territory_mixed) {
                if !mixed && let Some(id) = owner {
                    counts[*id as usize] += 1;
                }
            }
            let threshold =
                ((50 + self.sector_count as i32 * i32::from(self.goals.territory)) / 100) as u8;
            for side in &mut self.sides {
                let count = counts[side.id as usize] as u8;
                if count != side.territory {
                    d.changed = true;
                    side.territory = count;
                    if count >= threshold {
                        d.winner = Some(side.id);
                        d.criterion = Criterion::Territory;
                    }
                }
            }
        }
        if self.goals.conquest != 0
            && self.sides.iter().any(|s| s.ally.is_some())
            && let Some(ally) = self.alliance_winner()
        {
            d.winner = Some(ally);
            d.criterion = Criterion::Conquest;
        }
        if d.winner.is_none() {
            d.criterion = Criterion::None;
        }
        d
    }
    /// Native prosperity completion FedSrv.CPP:11274-11279; artifacts
    /// fsmission.cpp:3888-3894. C# scans all sides, first qualifying wins.
    pub fn prosperity_artifacts(&self) -> Decision {
        if !matches!(self.stage, Stage::Starting | Stage::Started) {
            return Decision::default();
        }
        if self.goals.money != 0.0
            && let Some(s) = self.sides.iter().find(|s| s.money_completed)
        {
            return Decision {
                winner: Some(s.id),
                changed: true,
                criterion: Criterion::Prosperity,
                ..Decision::default()
            };
        }
        if self.stage == Stage::Started
            && self.goals.artifacts != 0
            && let Some(s) = self
                .sides
                .iter()
                .find(|s| s.artifacts >= self.goals.artifacts)
        {
            return Decision {
                winner: Some(s.id),
                changed: true,
                criterion: Criterion::Artifacts,
                ..Decision::default()
            };
        }
        Decision::default()
    }
    /// Native fsmission.cpp:3751-3760,3864-3894; C# flags precede kills.
    pub fn flags_kills(&self) -> Decision {
        if self.stage != Stage::Started {
            return Decision::default();
        }
        for (enabled, criterion) in [
            (self.goals.flags != 0, Criterion::Flags),
            (self.goals.kills != 0, Criterion::Kills),
        ] {
            if enabled
                && let Some(s) = self.sides.iter().find(|s| match criterion {
                    Criterion::Flags => s.flags >= self.goals.flags,
                    _ => s.kills >= self.goals.kills,
                })
            {
                return Decision {
                    winner: Some(s.id),
                    changed: true,
                    criterion,
                    ..Decision::default()
                };
            }
        }
        Decision::default()
    }
    /// Strict f64 elapsed vs f32 goal promoted to double; before payday.
    /// Native fsmission.cpp:2339-2342,2508-2516; Mission.Countdown.cs:17-20.
    pub fn countdown_expired(&self, now: f64) -> bool {
        self.stage == Stage::Started
            && self.goals.duration.is_finite()
            && self.goals.duration > 0.0
            && now - self.countdown_start > f64::from(self.goals.duration)
    }
    fn maximum(&self, mut value: impl FnMut(&Side) -> i64) -> Option<i16> {
        let mut max = 0;
        let mut winner = None;
        for side in &self.sides {
            let n = value(side);
            if n > max {
                max = n;
                winner = Some(side.id);
            } else if n == max {
                winner = None;
            }
        }
        winner
    }
    /// Native fsmission.cpp:2348-2504. Each criterion considers ALL sides
    /// again; a tie never narrows the next criterion's candidate set.
    pub fn countdown(&self, now: f64, deadline_reached: bool) -> Decision {
        if self.stage != Stage::Started || !deadline_reached && !self.countdown_expired(now) {
            return Decision::default();
        }
        let mut flag_counts = [0i64; 6];
        if self.goals.conquest != 0 {
            for st in self.stations.iter().filter(|s| s.registered && s.flag) {
                if let Some(count) = flag_counts.get_mut(st.side as usize) {
                    *count += 1;
                }
            }
        }
        let criteria = [
            (self.goals.conquest != 0, Criterion::Conquest),
            (self.goals.territory != 100, Criterion::Territory),
            (self.goals.money != 0.0, Criterion::Prosperity),
            (self.goals.artifacts != 0, Criterion::Artifacts),
            (self.goals.flags != 0, Criterion::Flags),
            (
                self.policy.showcase && !self.policy.training && self.policy.station_kills_deadline,
                Criterion::StationKills,
            ),
        ];
        for (enabled, criterion) in criteria {
            if !enabled {
                continue;
            }
            let winner = self.maximum(|s| match criterion {
                Criterion::Conquest => flag_counts[s.id as usize],
                Criterion::Territory => i64::from(s.territory),
                Criterion::Prosperity => s.money_milliseconds,
                Criterion::Artifacts => i64::from(s.artifacts),
                Criterion::Flags => i64::from(s.flags),
                _ => i64::from(s.station_kills),
            });
            if winner.is_some() {
                return Decision {
                    winner,
                    expired: true,
                    criterion,
                    ..Decision::default()
                };
            }
        }
        let mut kills = -1;
        let mut deaths = i32::MAX;
        let mut selected = None;
        for side in &self.sides {
            let (k, d) = (i32::from(side.kills), i32::from(side.deaths));
            if k > kills || k == kills && d < deaths {
                kills = k;
                deaths = d;
                selected = Some(side.id);
            } else if k == kills && d == deaths {
                selected = None;
            }
        }
        Decision {
            winner: selected,
            expired: true,
            criterion: Criterion::Kills,
            ..Decision::default()
        }
    }
    /// Native inactive tally and alliance override; debug/NotStarted gates are
    /// C# policies (`Server.Lobby.cs:55-162,426-494`). H51 already deactivates.
    pub fn inactive(&self, after_deactivation: bool) -> Decision {
        if self.stage == Stage::Over
            || self.stage == Stage::Starting && self.policy.allow_empty
            || !after_deactivation && (self.stage == Stage::NotStarted || self.policy.debug)
        {
            return Decision::default();
        }
        let mut count = 0;
        let mut winner = None;
        for s in self
            .sides
            .iter()
            .filter(|s| s.active && (after_deactivation && self.policy.debug || s.players > 0))
        {
            count += 1;
            winner = Some(s.id);
        }
        if count != 1 {
            winner = self.alliance_winner();
            if count > 1 && winner.is_none() {
                return Decision::default();
            }
        }
        Decision {
            winner,
            changed: true,
            criterion: Criterion::Inactive,
            ..Decision::default()
        }
    }
    /// Native fsmission.cpp:3698-3714; no Dead filter in the ownership walk.
    pub fn should_deactivate(&self, side: i16) -> bool {
        !self.policy.training
            && self.side(side).is_some_and(|s| s.active)
            && !self
                .stations
                .iter()
                .any(|s| s.registered && s.side == side && s.restart)
    }
    /// H51's compact post-mutation fact supports the same decision when the
    /// owner already walked its station registry (fsmission.cpp:3698-3714).
    pub fn should_deactivate_from_fact(&self, side: i16, fact: super::loss::SideOutFact) -> bool {
        !self.policy.training && self.side(side).is_some() && fact.active && !fact.has_restart_base
    }
    /// Consume H51's active bit without replaying its elimination side effects.
    pub fn apply_side_out(&mut self, side: i16, fact: super::loss::SideOutFact) {
        if let Some(s) = self.sides.iter_mut().find(|s| s.id == side) {
            s.active = fact.active;
        }
    }
    /// C# last-base objective presentation; native loss rule at
    /// fsmission.cpp:3698-3713,5318-5378. Sorted by side id, not registry order.
    pub fn last_restart_bases(&self) -> impl Iterator<Item = i16> + '_ {
        (0..6).filter_map(|id| {
            if self.stage != Stage::Started || !self.side(id).is_some_and(|s| s.active) {
                return None;
            }
            let mut bases = self
                .stations
                .iter()
                .filter(|s| s.registered && !s.dead && s.restart && s.side == id);
            let first = bases.next()?;
            bases.next().is_none().then_some(first.id)
        })
    }
    /// Host gates corresponding to Mission.Update and countdown-before-payday.
    pub fn sim_runs(&self) -> bool {
        matches!(self.stage, Stage::Starting | Stage::Started)
    }
    pub fn gameplay_commands_run(&self) -> bool {
        self.stage == Stage::Started
    }
    pub fn payday_runs(&self, now: f64) -> bool {
        self.stage == Stage::Started && !self.countdown_expired(now)
    }
}
