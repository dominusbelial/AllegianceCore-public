//! RS-H59 — server-side civ strategy and telemetry. These are **C#-port
//! policies** (P942 research attribution, P999/P1000 profiles and portfolios,
//! P1001 execution plans): native has no server-side civ strategy — the native
//! AI is the `Wopr`/drone code and the human commander. The only native
//! parameters read are the decoded civ/tech fields (`Igc/igc.h:1709-2100`) via
//! the research graph. The external MCP commander stays in MCP; this module
//! ports only the server-side choices, inventory and attribution it consumes.
//!
//! The owner supplies the clock (`now`) and the immutable world facts; nothing
//! here sleeps, draws from a generator, opens a socket or enables `main`.
//! Selection draws are the two `u32` indices of the canonical portfolio input's
//! SHA-256 (see `portfolio::Draws`).
mod coverage;
mod execution;
mod identity;
mod json;
mod portfolio;
mod profile;
mod receipt;
mod telemetry;
mod tree;

pub use coverage::{CoverageCursor, SKILLS, SideCoverage};
pub use execution::{ExecutionPlan, PlanStep, build as build_plan, validate as validate_plan};
pub use identity::core_identity;
pub use portfolio::{
    Candidate, Choice, Draws, FittedPart, PortfolioSettings, Spike, choose, evaluate,
};
pub use profile::{Economy, Profile, ProfileSettings, Route, TechIdentity};
pub use receipt::{
    CoverageEventRow, CoverageFacts, DamageRow, GrantRow, ReachableRow, SideRow, WorldFacts,
};
pub use telemetry::ResearchReceipts;
pub use tree::{Kind, Tree};

use super::super::data::catalog::StaticCore;
use super::super::data::research::ResearchSettings;
use std::collections::{BTreeMap, HashMap};

/// C# `HitKind` (`Sim/HitSource.cs:6`); names are quoted by the coverage rows.
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord)]
pub enum HitKind {
    None,
    Gun,
    Missile,
    Mine,
    Blast,
    Collision,
    OutOfBounds,
    Oxygen,
    Crowding,
}
impl HitKind {
    pub fn from_byte(value: u8) -> Self {
        match value {
            1 => Self::Gun,
            2 => Self::Missile,
            3 => Self::Mine,
            4 => Self::Blast,
            5 => Self::Collision,
            6 => Self::OutOfBounds,
            7 => Self::Oxygen,
            8 => Self::Crowding,
            _ => Self::None,
        }
    }
    pub fn name(self) -> &'static str {
        match self {
            Self::None => "None",
            Self::Gun => "Gun",
            Self::Missile => "Missile",
            Self::Mine => "Mine",
            Self::Blast => "Blast",
            Self::Collision => "Collision",
            Self::OutOfBounds => "OutOfBounds",
            Self::Oxygen => "Oxygen",
            Self::Crowding => "Crowding",
        }
    }
}

/// One hit's attribution inputs (C# `HitSource` reduced to what the receipt
/// key/rows read).
#[derive(Debug, Clone, Copy)]
pub struct Hit {
    pub kind: HitKind,
    pub weapon_kind: HitKind,
    pub source_id: i16,
}

/// Interned grant kinds: the steady-state `StrategyEvent` path must not build a
/// `String` per tick (the set is the five C# call sites).
#[derive(Debug, Clone, PartialEq, Eq)]
enum KindTag {
    Known(&'static str),
    Other(String),
}
impl KindTag {
    fn as_str(&self) -> &str {
        match self {
            KindTag::Known(name) => name,
            KindTag::Other(name) => name,
        }
    }
    fn from(kind: &str) -> Self {
        match kind {
            "hull" => Self::Known("hull"),
            "part" => Self::Known("part"),
            "launched" => Self::Known("launched"),
            "completed:gunner" => Self::Known("completed:gunner"),
            "completed:construction" => Self::Known("completed:construction"),
            "completed:ripcord" => Self::Known("completed:ripcord"),
            other => Self::Other(other.to_string()),
        }
    }
}
impl PartialOrd for KindTag {
    fn partial_cmp(&self, other: &Self) -> Option<std::cmp::Ordering> {
        Some(self.cmp(other))
    }
}
impl Ord for KindTag {
    fn cmp(&self, other: &Self) -> std::cmp::Ordering {
        self.as_str().cmp(other.as_str())
    }
}
#[derive(Debug, Clone, PartialEq, Eq, PartialOrd, Ord)]
struct EventKey {
    side: i16,
    kind: KindTag,
    id: i16,
    hull: i16,
}
#[derive(Debug, Clone, PartialEq, Eq, PartialOrd, Ord)]
struct DamageKey {
    side: i16,
    victim_side: i16,
    hull: i16,
    kind: HitKind,
    source: i16,
    damage: u8,
}

#[derive(Debug, Default)]
struct Receipts {
    next_flush: f64,
    seed: i32,
    map: String,
    map_seed: Option<i32>,
    swapped: bool,
    choices_written: bool,
    sequence: i32,
    events: BTreeMap<EventKey, (i64, f64, f64, f64)>,
    damage: BTreeMap<DamageKey, (i64, f64, f64)>,
    stations: BTreeMap<i16, (i64, i64)>,
    economy: BTreeMap<i16, (i64, f64, f64, f64)>,
    overflow_events: i64,
    overflow_amount: f64,
}
impl Receipts {
    fn clear(&mut self) {
        self.events.clear();
        self.damage.clear();
        self.stations.clear();
        self.economy.clear();
        self.overflow_events = 0;
        self.overflow_amount = 0.0;
    }
}

#[derive(Debug, Default)]
struct Inventory {
    hull: i16,
    parts: HashMap<i16, i32>,
}

/// One side's runtime facts at a flush (`mission.Sides` + miners + skills).
#[derive(Debug, Clone, Copy, Default)]
pub struct SideRuntime {
    pub coverage: SideCoverage,
    pub miners: i32,
    pub ore_aboard: f32,
}

/// The strategy owner: one world's receipts, choices and plans. C# keeps the
/// same fields in `ConditionalWeakTable<Mission, ...>`; the caller reuses one
/// owner per mission so retired worlds retain nothing.
#[derive(Debug)]
pub struct Strategy {
    pub enabled: bool,
    pub core_name: String,
    pub coverage_share: f64,
    pub research_time_scale: f64,
    identity: String,
    receipts: Receipts,
    cursor: CoverageCursor,
    research: ResearchReceipts,
    inventories: HashMap<u32, Inventory>,
    choices: HashMap<i16, Choice>,
    plans: HashMap<i16, ExecutionPlan>,
    profiles: HashMap<i16, Profile>,
}
impl Strategy {
    pub fn new(
        enabled: bool,
        core_name: String,
        coverage_share: f64,
        research_time_scale: f64,
    ) -> Self {
        Self {
            enabled,
            core_name,
            coverage_share,
            research_time_scale,
            identity: String::new(),
            receipts: Receipts::default(),
            cursor: CoverageCursor::default(),
            research: ResearchReceipts::default(),
            inventories: HashMap::new(),
            choices: HashMap::new(),
            plans: HashMap::new(),
            profiles: HashMap::new(),
        }
    }
    /// C# `InitializeCivStrategy` + `InstallCivStrategyPlans`. `next_flush` is
    /// the mission's `LastUpdate + 60` at install (the owner supplies it).
    #[allow(clippy::too_many_arguments)]
    pub fn initialize(
        &mut self,
        core: &StaticCore,
        identity: &str,
        world: &WorldFacts,
        settings: &ResearchSettings,
        next_flush: f64,
        seed: i32,
        map: &str,
        map_seed: Option<i32>,
        swapped: bool,
        tech_research_time_scale: Option<f64>,
        goals: &str,
    ) -> Result<(), String> {
        self.identity = identity.to_string();
        if !self.enabled {
            return Ok(());
        }
        self.receipts.next_flush = next_flush;
        self.receipts.seed = seed;
        self.receipts.map = map.to_string();
        self.receipts.map_seed = map_seed;
        self.receipts.swapped = swapped;
        self.install(
            core,
            world,
            settings,
            seed,
            map_seed,
            tech_research_time_scale,
            goals,
        )
    }

    #[allow(clippy::too_many_arguments)]
    fn install(
        &mut self,
        core: &StaticCore,
        world: &WorldFacts,
        settings: &ResearchSettings,
        seed: i32,
        map_seed: Option<i32>,
        tech_research_time_scale: Option<f64>,
        goals: &str,
    ) -> Result<(), String> {
        self.choices.clear();
        let profile_settings = ProfileSettings::from_research(settings);
        let mut profiles: HashMap<i16, Profile> = HashMap::new();
        for (side, civ, _) in &world.sides {
            let profile = Profile::get(core, &self.identity, *civ, profile_settings)?;
            profiles.insert(*side, profile);
        }
        self.profiles = profiles;
        let options = PortfolioSettings {
            research_time_scale: tech_research_time_scale.unwrap_or(1.0),
            goals: goals.to_string(),
            map: self.receipts.map.clone(),
            map_seed,
            ..PortfolioSettings::default()
        };
        let sides = world.sides.clone();
        for (side, _, _) in &sides {
            let profile = self.profiles.get(side).expect("installed profile");
            let opponents: Vec<Profile> = sides
                .iter()
                .filter(|(s, _, _)| s != side)
                .map(|(s, _, _)| self.profiles.get(s).expect("installed opponent").clone())
                .collect();
            let choice = portfolio::choose(
                core,
                profile,
                &opponents,
                i64::from(seed),
                &options,
                &self.identity,
            )?;
            let tree = Tree::new(core, profile.civ, profile.settings.research())
                .ok_or_else(|| format!("civilization {} absent from core", profile.civ))?;
            let plan = execution::build(&tree, &choice, &self.core_name, self.coverage_share)?;
            self.choices.insert(*side, choice);
            self.plans.insert(*side, plan);
        }
        Ok(())
    }

    /// C# `WriteCivStrategyChoices` — once per world, at `Started`/final flush.
    pub fn choice_lines(&mut self, world: &WorldFacts) -> Vec<String> {
        if !self.enabled || self.receipts.choices_written {
            return Vec::new();
        }
        self.receipts.choices_written = true;
        let mut out = Vec::new();
        for (index, (side, _, _)) in world.sides.iter().enumerate() {
            let Some(profile) = self.profiles.get(side) else {
                continue;
            };
            let Some(choice) = self.choices.get(side) else {
                continue;
            };
            out.push(format!(
                "[civ-strategy] {}",
                receipt::choice_receipt(
                    world,
                    self.receipts.seed,
                    &self.receipts.map,
                    self.receipts.swapped,
                    index,
                    profile,
                    choice,
                )
            ));
        }
        out
    }

    /// C# `RecordStrategyInventory`: hull first, then each positive part delta.
    /// `parts` are the ship's grouped counts (`ship.Parts` + cargo, with
    /// Magazine/Dispenser/ChaffLauncher/Pack keeping their positive amount).
    pub fn record_inventory(
        &mut self,
        ship_id: u32,
        side: i16,
        hull: i16,
        parts: &[(i16, i32)],
        now: f64,
    ) {
        if !self.enabled {
            return;
        }
        let hull_changed = {
            let entry = self.inventories.entry(ship_id).or_default();
            if entry.hull != hull {
                entry.hull = hull;
                true
            } else {
                false
            }
        };
        if hull_changed {
            self.event(side, "hull", hull, hull, 1.0, now);
        }
        let mut deltas: Vec<(i16, i32)> = Vec::new();
        {
            let entry = self.inventories.entry(ship_id).or_default();
            for (id, count) in parts {
                let prior = entry.parts.get(id).copied().unwrap_or(0);
                if *count > prior {
                    deltas.push((*id, *count - prior));
                }
                entry.parts.insert(*id, *count);
            }
        }
        for (id, amount) in deltas {
            self.event(side, "part", id, hull, f64::from(amount), now);
        }
    }

    /// C# `StrategyEvent` — bounded to 256 keys; overflow stays explicit.
    pub fn event(&mut self, side: i16, kind: &str, id: i16, hull: i16, amount: f64, now: f64) {
        if !self.enabled {
            return;
        }
        let key = EventKey {
            side,
            kind: KindTag::from(kind),
            id,
            hull,
        };
        if let Some(value) = self.receipts.events.get_mut(&key) {
            value.0 += 1;
            value.1 += amount;
            value.3 = now;
            return;
        }
        if self.receipts.events.len() >= 256 {
            self.receipts.overflow_events += 1;
            self.receipts.overflow_amount += amount;
            return;
        }
        self.receipts.events.insert(key, (1, amount, now, now));
    }

    /// C# `RecordStrategyDamage`.
    #[allow(clippy::too_many_arguments)]
    pub fn record_damage(
        &mut self,
        victim_side: i16,
        victim_hull: i16,
        attacker_side: Option<i16>,
        hit: Hit,
        damage_type: u8,
        raw: f32,
        removed: f64,
    ) {
        if !self.enabled {
            return;
        }
        let side = attacker_side.unwrap_or(-1);
        let source = if hit.kind == HitKind::None
            || (hit.kind == HitKind::Blast && hit.weapon_kind == HitKind::None)
        {
            -1
        } else {
            hit.source_id
        };
        let key = DamageKey {
            side,
            victim_side,
            hull: victim_hull,
            kind: if hit.weapon_kind == HitKind::None {
                hit.kind
            } else {
                hit.weapon_kind
            },
            source,
            damage: damage_type,
        };
        if let Some(value) = self.receipts.damage.get_mut(&key) {
            value.0 += 1;
            value.1 += f64::from(raw);
            value.2 += removed;
            return;
        }
        if self.receipts.damage.len() >= 256 {
            self.receipts.overflow_events += 1;
            self.receipts.overflow_amount += removed;
            return;
        }
        self.receipts
            .damage
            .insert(key, (1, f64::from(raw), removed));
    }

    /// C# `RecordStrategyOre`.
    pub fn record_ore(&mut self, side: i16, ore: f64, proceeds: f64) {
        if !self.enabled {
            return;
        }
        let value = self
            .receipts
            .economy
            .entry(side)
            .or_insert((0, 0.0, 0.0, 0.0));
        value.2 += ore;
        value.3 += proceeds;
    }
    /// C# `RecordStrategyPayday`.
    pub fn record_payday(&mut self, side: i16, income: f64) {
        if !self.enabled {
            return;
        }
        let value = self
            .receipts
            .economy
            .entry(side)
            .or_insert((0, 0.0, 0.0, 0.0));
        value.0 += 1;
        value.1 += income;
    }
    /// C# `RecordStrategyStation`.
    pub fn record_station(&mut self, victim_side: i16, launcher_side: Option<i16>) {
        if !self.enabled {
            return;
        }
        let value = self.receipts.stations.entry(victim_side).or_insert((0, 0));
        value.1 += 1;
        if let Some(killer) = launcher_side {
            let value = self.receipts.stations.entry(killer).or_insert((0, 0));
            value.0 += 1;
        }
    }

    /// C# `FlushCivStrategy` — at most one bounded JSON window per simulation
    /// minute and one final flush, then the coverage rows and a reset.
    pub fn flush(
        &mut self,
        core: &StaticCore,
        world: &WorldFacts,
        now: f64,
        final_: bool,
        stage_started: bool,
        sides: &[SideRuntime],
    ) -> Vec<String> {
        if !self.enabled {
            return Vec::new();
        }
        let mut out = Vec::new();
        if stage_started || final_ {
            out.extend(self.choice_lines(world));
        }
        if !final_ && now < self.receipts.next_flush {
            return out;
        }
        self.receipts.next_flush = now + 60.0;
        self.receipts.sequence += 1;
        let grants: Vec<GrantRow> = self
            .receipts
            .events
            .iter()
            .filter(|(key, _)| key.kind.as_str() == "hull" || key.kind.as_str() == "part")
            .map(|(key, value)| GrantRow {
                side: key.side,
                kind: key.kind.as_str().to_string(),
                id: key.id,
                hull: key.hull,
                count: value.0,
                amount: value.1,
                first: value.2,
                last: value.3,
            })
            .collect();
        let damage: Vec<DamageRow> = self
            .receipts
            .damage
            .iter()
            .map(|(key, value)| DamageRow {
                side: key.side,
                victim_side: key.victim_side,
                victim_hull: key.hull,
                source_kind: key.kind.name().to_string(),
                source: key.source,
                damage_type: key.damage,
                hits: value.0,
                raw: value.1,
                removed: value.2,
            })
            .collect();
        let side_rows: Vec<SideRow> = sides
            .iter()
            .map(|runtime| {
                let e = self
                    .receipts
                    .economy
                    .get(&runtime.coverage.side)
                    .copied()
                    .unwrap_or((0, 0.0, 0.0, 0.0));
                let s = self
                    .receipts
                    .stations
                    .get(&runtime.coverage.side)
                    .copied()
                    .unwrap_or((0, 0));
                SideRow {
                    side: runtime.coverage.side,
                    civ: runtime.coverage.civ,
                    miners: runtime.miners,
                    ore_aboard: runtime.ore_aboard,
                    paydays: e.0,
                    income: e.1,
                    ore: e.2,
                    ore_credits: e.3,
                    station_kills: s.0,
                    station_losses: s.1,
                }
            })
            .collect();
        let window = receipt::WindowFacts {
            world: world.clone(),
            sim: now,
            sequence: self.receipts.sequence,
            final_,
            grants,
            damage,
            sides: side_rows,
            overflow_events: self.receipts.overflow_events,
            overflow_amount: self.receipts.overflow_amount,
        };
        out.push(format!(
            "[civ-strategy] {}",
            receipt::window_receipt(&window)
        ));
        out.extend(self.coverage_lines(core, world, now, final_, sides));
        self.receipts.clear();
        out
    }

    fn coverage_lines(
        &mut self,
        core: &StaticCore,
        world: &WorldFacts,
        now: f64,
        final_: bool,
        sides: &[SideRuntime],
    ) -> Vec<String> {
        let grants: Vec<GrantRow> = self
            .receipts
            .events
            .iter()
            .map(|(key, value)| GrantRow {
                side: key.side,
                kind: key.kind.as_str().to_string(),
                id: key.id,
                hull: key.hull,
                count: value.0,
                amount: value.1,
                first: value.2,
                last: value.3,
            })
            .collect();
        let damage: Vec<DamageRow> = self
            .receipts
            .damage
            .iter()
            .map(|(key, value)| DamageRow {
                side: key.side,
                victim_side: key.victim_side,
                victim_hull: key.hull,
                source_kind: key.kind.name().to_string(),
                source: key.source,
                damage_type: key.damage,
                hits: value.0,
                raw: value.1,
                removed: value.2,
            })
            .collect();
        let coverage_sides: Vec<SideCoverage> = sides.iter().map(|r| r.coverage).collect();
        let mut trees: Vec<Tree<'_>> = Vec::new();
        for runtime in sides {
            if let Some(profile) = self.profiles.get(&runtime.coverage.side)
                && let Some(tree) = Tree::new(core, profile.civ, profile.settings.research())
            {
                trees.push(tree);
            }
        }
        let profiles = &self.profiles;
        let (rows, reachable, _) = coverage::rows(
            &mut self.cursor,
            &grants,
            &damage,
            &coverage_sides,
            |side| profiles.get(&side).cloned(),
            &trees,
        );
        let reachable = if self.receipts.sequence == 1 {
            reachable
        } else {
            Vec::new()
        };
        let facts = CoverageFacts {
            world: world.clone(),
            sim: now,
            sequence: self.receipts.sequence,
            final_,
            share: self.coverage_share,
            events: rows,
            reachable,
            overflow_events: self.receipts.overflow_events,
            overflow_amount: self.receipts.overflow_amount,
        };
        vec![format!(
            "[civ-coverage] {}",
            receipt::coverage_receipt(&facts)
        )]
    }

    /// C# `RecordResearchCompletion`.
    #[allow(clippy::too_many_arguments)]
    pub fn research_done(
        &mut self,
        world: &WorldFacts,
        side: i16,
        civ: i16,
        civ_name: &str,
        tech: i16,
        tech_name: &str,
        now: f64,
    ) -> Vec<String> {
        telemetry::record(
            &mut self.research,
            world,
            self.enabled,
            side,
            civ,
            civ_name,
            tech,
            tech_name,
            now,
        )
    }
    /// C# `WriteResearchSummary`.
    pub fn research_summary(&self, sides: &[(i16, i16)], match_no: i64) -> Vec<String> {
        telemetry::summary(&self.research, sides, match_no)
    }
    pub fn plan(&self, side: i16) -> Option<&ExecutionPlan> {
        self.plans.get(&side)
    }
    pub fn choice(&self, side: i16) -> Option<&Choice> {
        self.choices.get(&side)
    }
    pub fn profile(&self, side: i16) -> Option<&Profile> {
        self.profiles.get(&side)
    }
    pub fn sequence(&self) -> i32 {
        self.receipts.sequence
    }
}

pub use execution::{
    DEFAULT_COVERAGE_SHARE, MAXIMUM_COVERAGE_SHARE, try_read, validate_coverage_share,
};
