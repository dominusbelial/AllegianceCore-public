//! Map / goal / civilization / home selection for the match after a game over.
//!
//! Every rule mirrors the C# server method named on it; the draws come from the
//! same seeded `.NET` streams (`data::net_random::NetRandom` = System.Random
//! CompatImpl), in the C# call order:
//!
//! 1. `NextCivSeed` (`Server.Lifecycle.cs:1427-1439`) — the configured
//!    `CivSeed` on the first assembly, then one `Next(Int32.MaxValue)` per
//!    assembly from the persistent civ-seed stream.
//! 2. goal rotation (`GoalRotationConfig.Select`, `Server.Lifecycle.cs:1507-1515`)
//!    — `cycle`: `match % entries`; `random`: a FRESH `Random(civSeed)` and one
//!    `Next(len - previous?)` draw, excluding the previous entry.
//! 3. civilization resolution (`MatchCivilizations.Resolve`) — a FRESH
//!    `Random(civSeed)`, swap-remove draw per random side, refill on exhaustion.
//! 4. civ rotation (`MatchCivilizations.Rotate`, P929) — a left shift of
//!    `(homeMatch - 1) % sides`.
//! 5. home swap (`HomeAssignments.Swapped`, P924) — `on` always, `alternate` on
//!    even matches.
//! 6. map rotation (`MapRotationConfig.Select` + `NextMap`,
//!    `MapRotationConfig.cs:48-126`) — the persistent rotation stream (seeded
//!    by `rotation.seed`); ONE seed draw on every match, file or pinned
//!    entries included, so layout RNG consumption can never perturb selection.
//!
//! The receipt strings are byte-identical to the C# ones (`[matchup]` receipt,
//! goal description, home description); the oracle compares them.

use crate::data::net_random::NetRandom;
use crate::data::topology::MapGenType;

/// `Enum.TryParse<MapGenType>(name, ignoreCase: true)` for the configured names
/// (`Server.Lifecycle.cs:1226-1240`), including the comma/numeric forms.
pub(crate) fn parse_map_type(name: &str) -> Option<MapGenType> {
    let trimmed = name.trim();
    if let Ok(value) = trimmed.parse::<i32>() {
        return Some(MapGenType(value));
    }
    let mut result = 0;
    for token in trimmed.split(',') {
        let kind = MapGenType::ALL
            .into_iter()
            .find(|t| t.name().eq_ignore_ascii_case(token.trim()))?;
        result |= kind.0;
    }
    Some(MapGenType(result))
}

use std::fmt::Write as _;

/// Mission goal fields — native `MissionParams` (`Igc/igc.h:1158-1179`).
/// Zero disables each goal except territory, whose disabled sentinel is 100.
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct Goals {
    pub conquest_percentage: i16,
    pub territory_percentage: i16,
    pub team_kills: i16,
    pub flags: i16,
    pub artifacts: i16,
    pub team_money: f32,
    pub game_length_seconds: f32,
}

impl Default for Goals {
    fn default() -> Self {
        Self {
            conquest_percentage: 0,
            territory_percentage: 100,
            team_kills: 0,
            flags: 0,
            artifacts: 0,
            team_money: 0.,
            game_length_seconds: 0.,
        }
    }
}

impl Goals {
    /// `MissionGoals.NativeDefaults` = `MissionParams::Reset` (`Igc/igc.h:1286-1311`).
    pub fn native_defaults() -> Self {
        Self {
            conquest_percentage: 100,
            ..Self::default()
        }
    }

    pub fn is_conquest(&self) -> bool {
        self.conquest_percentage != 0
    }
    pub fn is_territory(&self) -> bool {
        self.territory_percentage != 100
    }
    pub fn is_death_match(&self) -> bool {
        self.team_kills != 0
    }
    pub fn is_flags(&self) -> bool {
        self.flags != 0
    }
    pub fn is_artifacts(&self) -> bool {
        self.artifacts != 0
    }
    pub fn is_prosperity(&self) -> bool {
        self.team_money != 0.
    }
    pub fn is_countdown(&self) -> bool {
        self.game_length_seconds != 0.
    }
    pub fn is_no_winning_conditions(&self) -> bool {
        !(self.is_conquest()
            || self.is_territory()
            || self.is_death_match()
            || self.is_flags()
            || self.is_artifacts()
            || self.is_prosperity()
            || self.is_countdown())
    }

    /// `GoalRotationConfig.Describe` (`GoalRotationConfig.cs:61-70`): the
    /// `conquest=..,flags=..` column set of the enabled goals, in that order.
    pub fn describe(&self) -> String {
        let mut out = String::new();
        let mut first = true;
        let mut push = |out: &mut String, text: String| {
            if !first {
                out.push(',');
            }
            first = false;
            out.push_str(&text);
        };
        if self.is_conquest() {
            push(&mut out, format!("conquest={}", self.conquest_percentage));
        }
        if self.is_territory() {
            push(&mut out, format!("territory={}", self.territory_percentage));
        }
        if self.is_death_match() {
            push(&mut out, format!("kills={}", self.team_kills));
        }
        if self.is_flags() {
            push(&mut out, format!("flags={}", self.flags));
        }
        if self.is_artifacts() {
            push(&mut out, format!("artifacts={}", self.artifacts));
        }
        if self.is_prosperity() {
            push(&mut out, format!("prosperity={}", self.team_money));
        }
        if self.is_countdown() {
            push(&mut out, format!("countdown={}", self.game_length_seconds));
        }
        out
    }
}

/// `showcase.mapRotation.mode` / `showcase.goalRotation.mode`.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum MapMode {
    Cycle,
    Random,
}

impl MapMode {
    fn name(self) -> &'static str {
        match self {
            Self::Cycle => "cycle",
            Self::Random => "random",
        }
    }
}

/// One fixed generated-map entry (`MapRotationEntry.MapGen`).
#[derive(Debug, Clone, PartialEq)]
pub struct MapGenFact {
    /// The configured topology name, matched as `Enum.TryParse<MapGenType>`.
    pub kind: String,
    /// The pinned RNG seed; when set the entry's map seed is this value.
    pub seed: Option<i32>,
    pub map_size: Option<i32>,
    pub player_sector_mineable_asteroids: Option<i32>,
    pub player_sector_special_asteroids: Option<i32>,
    pub player_sector_asteroids: Option<i32>,
    pub player_sector_treasures: Option<i32>,
    pub neutral_sector_mineable_asteroids: Option<i32>,
    pub neutral_sector_special_asteroids: Option<i32>,
    pub neutral_sector_asteroids: Option<i32>,
    pub neutral_sector_treasures: Option<i32>,
    pub he3_density: Option<f64>,
    pub artifacts_game: Option<bool>,
}

impl MapGenFact {
    /// The canonical `MapGenType` name (`Enum.Parse<MapGenType>(type, true).ToString()`),
    /// the text the map receipt carries for a generated entry.
    pub fn canonical_name(&self) -> Option<String> {
        parse_map_type(&self.kind).map(MapGenType::name)
    }
}

/// `MapRotationEntry`: exactly one of `map` (an authored file name) or `map_gen`.
#[derive(Debug, Clone, PartialEq)]
pub struct MapEntry {
    pub map: Option<String>,
    pub map_gen: Option<MapGenFact>,
}

impl MapEntry {
    /// The receipt's `map=` text (`MapRotationConfig.cs:124`, `:1599`).
    pub fn label(&self) -> String {
        match (&self.map, &self.map_gen) {
            (Some(map), _) => map.clone(),
            (None, Some(entry)) => format!(
                "gen:{}",
                entry.canonical_name().unwrap_or(entry.kind.clone())
            ),
            (None, None) => String::new(),
        }
    }
}

/// `showcase.mapRotation` (`MapRotationConfig`).
#[derive(Debug, Clone, PartialEq)]
pub struct MapRotation {
    pub mode: MapMode,
    /// The configured mode text (`cycle|random`), validated verbatim.
    pub mode_text: String,
    pub seed: Option<i32>,
    pub entries: Vec<MapEntry>,
}

/// A goal-rotation entry (`GoalRotationEntry`).
#[derive(Debug, Clone, PartialEq)]
pub struct GoalEntry {
    pub name: String,
    pub goals: Goals,
}

/// `showcase.goalRotation` (`GoalRotationConfig`).
#[derive(Debug, Clone, PartialEq)]
pub struct GoalRotation {
    pub mode: MapMode,
    /// The configured mode text (`cycle|random`), validated verbatim.
    pub mode_text: String,
    pub entries: Vec<GoalEntry>,
}

/// `games[].civRotation` (P929).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum CivRotation {
    Off,
    Alternate,
}

impl CivRotation {
    fn name(self) -> &'static str {
        match self {
            Self::Off => "off",
            Self::Alternate => "alternate",
        }
    }
}

/// `games[].homeSwap` (P924).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum HomeSwap {
    Off,
    On,
    Alternate,
}

impl HomeSwap {
    fn name(self) -> &'static str {
        match self {
            Self::Off => "off",
            Self::On => "on",
            Self::Alternate => "alternate",
        }
    }
}

/// `liveSettings.autoNextMatch` (P660), the intermission policy.
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct AutoNextMatch {
    pub enabled: bool,
    pub intermission_seconds: f64,
}

/// The per-game configuration the rotation reads (`GameConfig` slice + showcase
/// rotation sections). Plain fields only — no C# or other lane's Rust type.
#[derive(Debug, Clone, PartialEq)]
pub struct RotationConfig {
    pub name: String,
    pub teams: usize,
    pub side_names: Vec<String>,
    /// `rgCivID[]`; `-1` = random at each assembly.
    pub civ_ids: Vec<i16>,
    /// The core's legal lobby civilizations, ascending (`LegalLobbyCivs`).
    pub legal_civs: Vec<i16>,
    /// `CivSeed`; the first match's seed (later matches draw their own).
    pub civ_seed: Option<i32>,
    pub civ_rotation: CivRotation,
    /// The configured `civRotation` text, validated verbatim.
    pub civ_rotation_text: String,
    pub home_swap: HomeSwap,
    /// The configured `homeSwap` text, validated verbatim.
    pub home_swap_text: String,
    /// The fixed map file name / generated map of an ordinary game.
    pub map: Option<String>,
    pub map_gen: Option<MapGenFact>,
    pub map_rotation: Option<MapRotation>,
    pub goal_rotation: Option<GoalRotation>,
    /// The fixed goals when no goal rotation runs.
    pub goals: Goals,
    pub auto_restart: bool,
    pub restart_countdown_seconds: Option<f64>,
    pub auto_next_match: AutoNextMatch,
    pub initial_miners_per_team: usize,
    pub debug_mode: bool,
    /// P930 — the showcase/skirmish preset match cap (`showcase.matchCapSeconds`,
    /// default 3600). Applied to the selected goals only when the game is a
    /// showcase preset (`GoalRotation`/research/skirmish), exactly as
    /// `Server.Lifecycle.cs:1516-1523`.
    pub match_cap_seconds: Option<f64>,
    /// `isShowcasePreset` (`SkirmishPreset || TechMode == "research" ||
    /// GoalRotation != null`).
    pub showcase_preset: bool,
    /// `games[].allowEmptyTeams` (`ServerConfig.cs:342`, default true).
    pub allow_empty_teams: bool,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub enum SelectionError {
    MissingRotationSeed,
    MissingCivSeed,
    GoalRotationEntries,
    MapRotationEntries,
    BadHomeSwap,
    /// A C# config validation message, verbatim.
    Invalid(String),
}

impl SelectionError {
    pub fn message(&self) -> String {
        match self {
            Self::MissingRotationSeed => {
                "showcase.mapRotation.seed must be set for a deterministic rotation".into()
            }
            Self::MissingCivSeed => "game.civSeed must be set for a deterministic rotation".into(),
            Self::GoalRotationEntries => {
                "showcase.goalRotation.entries requires at least two entries".into()
            }
            Self::MapRotationEntries => {
                "showcase.mapRotation.entries requires at least two entries".into()
            }
            Self::BadHomeSwap => {
                "homeSwap must be off, on or alternate (on/alternate need two teams and debugMode=false)"
                    .into()
            }
            Self::Invalid(message) => message.clone(),
        }
    }
}

/// Everything the rotation chose for the successor mission.
#[derive(Debug, Clone, PartialEq)]
pub struct Selection {
    /// `_homeMatches` value for this assembly (the home/civ match number).
    pub home_match: i32,
    pub civ_seed: i32,
    /// Resolved (and civ-rotated) civilization per side.
    pub civ_ids: Vec<i16>,
    /// `(homeMatch - 1) % sides` — the P929 shift actually applied.
    pub civ_shift: i16,
    pub swapped: bool,
    pub goals: Goals,
    /// `-1` when no goal rotation runs.
    pub goal_index: i32,
    /// `None` when the game has no map rotation (its fixed map is reused).
    pub map_entry: Option<usize>,
    /// The map file name or `gen:<Type>` label.
    pub map_label: String,
    /// The successor world's map seed: `Some` when a rotation entry or a
    /// configured `mapGen.seed` pins it, `None` when the fixed-map path must
    /// draw it from the mission stream (`Server.Lifecycle.cs:1659-1662`).
    pub map_seed: Option<i32>,
    /// The rotation's `[matchup]` map receipt text.
    pub receipt: String,
    /// The goal description text (` goals=.. goalIndex=.. goalMatch=..`).
    pub goal_description: String,
    /// The home description text (` homeSwap=.. homeMatch=.. homes=..`).
    pub home_description: String,
    /// The civ description text (` civRotation=.. civShift=..`, empty when off).
    pub civ_description: String,
    /// `_mapRotations[g].Match` after the selection (the next rotation match).
    pub rotation_match: i64,
    /// `_mapRotations[g].Index` after the selection.
    pub rotation_index: i32,
    /// The rotation stream's configured seed (the receipt's `rotationSeed=`).
    pub rotation_seed: i32,
}

/// The rotation state for one game (`_mapRotations`, `_goalRotations`,
/// `_homeMatches`, `_civSeedStreams` of the C# server).
#[derive(Debug, Clone)]
pub struct Rotation {
    cfg: RotationConfig,
    /// `_mapRotations[g].Stream` — persistent, seeded by `rotation.seed`.
    map_stream: Option<NetRandom>,
    map_match: i64,
    map_index: i32,
    goal_match: i64,
    goal_index: i32,
    /// `_goalRotations[g].Index` before the current assembly (the description's
    /// `previousGoalIndex=`).
    previous_goal_index: i32,
    /// `_civSeedStreams[g]` — persistent; the first call returns `CivSeed`.
    civ_seed_stream: Option<NetRandom>,
    home_match: i32,
}

impl RotationConfig {
    /// The C# config validation (`MapRotationConfig.Validate`,
    /// `GoalRotationConfig.Validate`, `HomeAssignments.Swapped`,
    /// `MatchCivilizations.Rotate`), with the same first-failing message.
    pub fn validate(&self) -> Result<(), SelectionError> {
        if !matches!(self.civ_rotation_text.as_str(), "off" | "alternate") {
            return Err(SelectionError::Invalid(format!(
                "game '{}': civRotation must be off or alternate",
                self.name
            )));
        }
        if !matches!(self.home_swap_text.as_str(), "off" | "on" | "alternate") {
            return Err(SelectionError::Invalid(
                "homeSwap must be off, on or alternate".into(),
            ));
        }
        if self.home_swap_text != "off" && self.teams != 2 {
            return Err(SelectionError::Invalid(
                "homeSwap requires exactly two teams".into(),
            ));
        }
        if self.home_swap_text != "off" && self.debug_mode {
            return Err(SelectionError::Invalid(
                "homeSwap requires liveSettings.debugMode=false; synthetic debug homes override authored homes"
                    .into(),
            ));
        }
        if let Some(rotation) = &self.map_rotation {
            if !matches!(rotation.mode_text.as_str(), "cycle" | "random") {
                return Err(SelectionError::Invalid(
                    "showcase.mapRotation.mode must be cycle|random".into(),
                ));
            }
            if rotation.entries.len() < 2 {
                return Err(SelectionError::Invalid(
                    "showcase.mapRotation.entries requires at least two entries".into(),
                ));
            }
            for entry in &rotation.entries {
                if entry.map.is_some() == entry.map_gen.is_some() {
                    return Err(SelectionError::Invalid(
                        "showcase.mapRotation entry requires exactly one of map or mapGen".into(),
                    ));
                }
                if let Some(name) = &entry.map {
                    let bad = name.trim().is_empty()
                        || name.chars().any(char::is_whitespace)
                        || name.contains('\\')
                        || std::path::Path::new(name)
                            .file_name()
                            .is_none_or(|f| f != std::ffi::OsStr::new(name.as_str()));
                    if bad {
                        return Err(SelectionError::Invalid(
                            "showcase.mapRotation.map must be a file name without whitespace or directories"
                                .into(),
                        ));
                    }
                }
                if let Some(mg) = &entry.map_gen {
                    if mg.canonical_name().is_none() {
                        return Err(SelectionError::Invalid(format!(
                            "showcase.mapRotation: unsupported mapGen.type '{}'",
                            mg.kind
                        )));
                    }
                    // The generated-entry homeSwap gate follows the type check
                    // (`MapRotationConfig.cs:33-37`).
                    if !matches!(self.home_swap_text.as_str(), "off") {
                        return Err(SelectionError::Invalid(
                            "showcase.mapRotation generated entries require games[].homeSwap=off; generated homes follow their civilization's own rules"
                                .into(),
                        ));
                    }
                    if mg.map_size.is_some_and(|v| !(0..=1).contains(&v)) {
                        return Err(SelectionError::Invalid(
                            "showcase.mapRotation mapGen: mapSize must be 0|1".into(),
                        ));
                    }
                    let counts = [
                        mg.player_sector_mineable_asteroids,
                        mg.player_sector_special_asteroids,
                        mg.player_sector_asteroids,
                        mg.player_sector_treasures,
                        mg.neutral_sector_mineable_asteroids,
                        mg.neutral_sector_special_asteroids,
                        mg.neutral_sector_asteroids,
                        mg.neutral_sector_treasures,
                    ];
                    if counts.iter().flatten().any(|c| !(0..=1000).contains(c)) {
                        return Err(SelectionError::Invalid(
                            "showcase.mapRotation mapGen resource counts must be in [0,1000]"
                                .into(),
                        ));
                    }
                }
            }
        }
        if let Some(rotation) = &self.goal_rotation {
            if !matches!(rotation.mode_text.as_str(), "cycle" | "random") {
                return Err(SelectionError::Invalid(
                    "showcase.goalRotation.mode must be cycle|random".into(),
                ));
            }
            if rotation.entries.len() < 2 {
                return Err(SelectionError::Invalid(
                    "showcase.goalRotation.entries requires at least two entries".into(),
                ));
            }
            let mut names = Vec::new();
            for entry in &rotation.entries {
                if entry.name.is_empty()
                    || entry.name.len() > 64
                    || !entry
                        .name
                        .chars()
                        .all(|c| c.is_ascii_alphanumeric() || c == '-')
                    || names.contains(&entry.name)
                {
                    return Err(SelectionError::Invalid(
                        "showcase.goalRotation entry names must be unique ASCII letters/digits/hyphens (1..64)"
                            .into(),
                    ));
                }
                names.push(entry.name.clone());
                if entry.goals.is_no_winning_conditions() {
                    return Err(SelectionError::Invalid(
                        "showcase.goalRotation entries require distinct, enabled goals".into(),
                    ));
                }
            }
        }
        Ok(())
    }
}

impl Rotation {
    pub fn new(cfg: RotationConfig) -> Self {
        Self {
            cfg,
            map_stream: None,
            map_match: 0,
            map_index: -1,
            goal_match: 0,
            goal_index: -1,
            previous_goal_index: -1,
            civ_seed_stream: None,
            home_match: 0,
        }
    }

    pub fn config(&self) -> &RotationConfig {
        &self.cfg
    }

    /// `NextCivSeed` (`Server.Lifecycle.cs:1427-1439`): the stream draw is
    /// `Rng.Next(stream, TapeSites.CivSeedDraw)` — `Random.Next()`, one raw
    /// subtractive sample (RS-F06), not `Next(Int32.MaxValue)`.
    fn next_civ_seed(&mut self) -> Result<i32, SelectionError> {
        if let Some(stream) = &mut self.civ_seed_stream {
            return Ok(stream.next_i32());
        }
        let seed = self.cfg.civ_seed.ok_or(SelectionError::MissingCivSeed)?;
        self.civ_seed_stream = Some(NetRandom::new(seed));
        Ok(seed)
    }

    /// `GoalRotationConfig.Select`.
    fn select_goal(&mut self, civ_seed: i32) -> Result<(usize, Goals), SelectionError> {
        let rotation = self.cfg.goal_rotation.as_ref();
        let Some(rotation) = rotation else {
            return Ok((0, self.cfg.goals));
        };
        if rotation.entries.len() < 2 {
            return Err(SelectionError::GoalRotationEntries);
        }
        let len = rotation.entries.len() as i32;
        let index = match rotation.mode {
            MapMode::Cycle => (self.goal_match % i64::from(len)) as i32,
            MapMode::Random => {
                let previous = self.goal_index;
                let mut random = NetRandom::new(civ_seed);
                let max = len - i32::from(previous >= 0);
                let drawn = random.next_max(max).expect("nonnegative entry count");
                if previous >= 0 && drawn >= previous {
                    drawn + 1
                } else {
                    drawn
                }
            }
        };
        self.previous_goal_index = self.goal_index;
        self.goal_match += 1;
        self.goal_index = index;
        Ok((index as usize, rotation.entries[index as usize].goals))
    }

    /// `MatchCivilizations.Resolve` + `Rotate` (`MatchCivilizations.cs:52-44`).
    fn select_civs(
        &self,
        civ_seed: i32,
        home_match: i32,
    ) -> Result<(Vec<i16>, i16), SelectionError> {
        let n = self.cfg.teams;
        let mut result: Vec<i16> = self.cfg.civ_ids.iter().copied().take(n).collect();
        result.resize(n, -1);
        let pool: Vec<i16> = self
            .cfg
            .legal_civs
            .iter()
            .copied()
            .filter(|id| !result.contains(id))
            .collect();
        let mut remaining = pool.clone();
        let mut count = remaining.len();
        let mut random = NetRandom::new(civ_seed);
        for id in &mut result {
            if *id != -1 {
                continue;
            }
            let index = if count == 1 {
                0
            } else {
                random.next_max(count as i32).expect("legal civ pool") as usize
            };
            *id = remaining[index];
            count -= 1;
            remaining[index] = remaining[count];
            if count == 0 {
                remaining.clone_from(&pool);
                count = pool.len();
            }
        }
        let shift = if self.cfg.civ_rotation == CivRotation::Off || n < 2 {
            0
        } else {
            (home_match as i64 - 1).rem_euclid(n as i64) as usize
        };
        if shift != 0 {
            result.rotate_left(shift);
        }
        Ok((result, shift as i16))
    }

    /// `HomeAssignments.Swapped`.
    fn home_swapped(&self, home_match: i32) -> Result<bool, SelectionError> {
        match self.cfg.home_swap {
            HomeSwap::Off => Ok(false),
            HomeSwap::On => Ok(true),
            HomeSwap::Alternate => {
                if self.cfg.teams != 2 || self.cfg.debug_mode {
                    return Err(SelectionError::BadHomeSwap);
                }
                Ok(home_match % 2 == 0)
            }
        }
    }

    /// `NextMap` (`MapRotationConfig.cs:104-126`).
    fn next_map(&mut self) -> Result<(Option<usize>, String, Option<i32>, String), SelectionError> {
        let Some(rotation) = self.cfg.map_rotation.as_ref() else {
            let seed = self.cfg.map_gen.as_ref().and_then(|g| g.seed);
            return Ok((
                None,
                self.cfg.map.clone().unwrap_or_default(),
                seed,
                String::new(),
            ));
        };
        if rotation.entries.len() < 2 {
            return Err(SelectionError::MapRotationEntries);
        }
        let seed = rotation.seed.ok_or(SelectionError::MissingRotationSeed)?;
        if self.map_stream.is_none() {
            self.map_stream = Some(NetRandom::new(seed));
        }
        let stream = self.map_stream.as_mut().expect("rotation stream");
        let len = rotation.entries.len() as i32;
        let previous = self.map_index;
        let index = match rotation.mode {
            MapMode::Cycle => (self.map_match % i64::from(len)) as i32,
            MapMode::Random => {
                let max = len - i32::from(previous >= 0);
                let drawn = stream.next_max(max).expect("nonnegative entry count");
                if previous >= 0 && drawn >= previous {
                    drawn + 1
                } else {
                    drawn
                }
            }
        };
        // Consume one seed on every match, including file and pinned entries.
        // RS-F06: `MapRotationConfig.cs:120` draws with `Rng.Next(state.Stream,
        // TapeSites.RotationSeedDraw)` — `Random.Next()`, one raw subtractive
        // sample, not `Next(Int32.MaxValue)` through a double.
        let drawn_seed = stream.next_i32();
        let entry = &rotation.entries[index as usize];
        let map_seed = entry
            .map_gen
            .as_ref()
            .and_then(|g| g.seed)
            .unwrap_or(drawn_seed);
        self.map_match += 1;
        self.map_index = index;
        let receipt = format!(
            " map={} mapSeed={} rotation={}#{} rotationMatch={} rotationSeed={}",
            entry.label(),
            map_seed,
            rotation.mode.name(),
            index,
            self.map_match,
            seed
        );
        Ok((Some(index as usize), entry.label(), Some(map_seed), receipt))
    }

    /// The next mission's whole selection, in the C# assembly order.
    pub fn advance_match(&mut self) -> Result<Selection, SelectionError> {
        self.home_match += 1;
        let home_match = self.home_match;
        let civ_seed = self.next_civ_seed()?;
        let (goal_index, mut goals) = self.select_goal(civ_seed)?;
        // The description is built BEFORE the P930 match cap (`Server.Lifecycle.cs:1512-1523`).
        let described_goals = goals;
        if self.cfg.showcase_preset
            && let Some(cap) = self.cfg.match_cap_seconds.filter(|c| *c > 0.)
        {
            goals.game_length_seconds = if goals.is_countdown() {
                goals.game_length_seconds.min(cap as f32)
            } else {
                cap as f32
            };
        }
        let (civ_ids, civ_shift) = self.select_civs(civ_seed, home_match)?;
        let swapped = self.home_swapped(home_match)?;
        let (map_entry, map_label, map_seed, receipt) = self.next_map()?;
        let goal_rotation = self.cfg.goal_rotation.as_ref();
        let goal_description = match goal_rotation {
            Some(rotation) => format!(
                " goals={}({}) goalIndex={} goalMatch={} previousGoalIndex={}",
                rotation.entries[goal_index].name,
                described_goals.describe(),
                goal_index,
                self.goal_match,
                self.previous_goal_index
            ),
            None => String::new(),
        };
        let mut home_description = String::new();
        let _ = write!(
            home_description,
            " homeSwap={} homeMatch={} homes={}",
            self.cfg.home_swap.name(),
            home_match,
            (0..self.cfg.teams)
                .map(|s| if swapped { 1 - s } else { s }.to_string())
                .collect::<Vec<_>>()
                .join(",")
        );
        let civ_description = if self.cfg.civ_rotation != CivRotation::Off {
            let sides = self.cfg.teams.max(1);
            format!(
                " civRotation={} civShift={}",
                self.cfg.civ_rotation.name(),
                (home_match - 1).rem_euclid(sides as i32)
            )
        } else {
            String::new()
        };
        Ok(Selection {
            home_match,
            civ_seed,
            civ_ids,
            civ_shift,
            swapped,
            goals,
            goal_index: if goal_rotation.is_some() {
                goal_index as i32
            } else {
                -1
            },
            map_entry,
            map_label,
            map_seed,
            receipt,
            goal_description,
            home_description,
            civ_description,
            rotation_match: self.map_match,
            rotation_index: self.map_index,
            rotation_seed: self
                .cfg
                .map_rotation
                .as_ref()
                .and_then(|r| r.seed)
                .unwrap_or(0),
        })
    }
}
