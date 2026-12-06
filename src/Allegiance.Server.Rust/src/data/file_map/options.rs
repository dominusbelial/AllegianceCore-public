//! Boot inputs taken from H17's resolved configuration. Runtime startup remains
//! refused by H17 until all backend consumers exist. No second config parser.
use super::{BootError, Result};
use crate::{config::ResolvedConfig, data::research::ResearchSettings};
use serde_json::{Value, json};

#[derive(Debug, Clone)]
pub struct TechOverride {
    pub side: i32,
    pub bit: i32,
    pub setting: bool,
}
#[derive(Debug, Clone)]
pub struct BootOptions {
    pub population: crate::data::population::Params,
    pub name: String,
    pub teams: i32,
    pub civ_ids: Vec<i32>,
    pub side_names: Vec<Option<String>>,
    pub research: ResearchSettings,
    pub tech_overrides: Vec<TechOverride>,
    pub home_swap: String,
    pub civ_rotation: String,
    pub debug_mode: bool,
    pub test_unlock: bool,
    pub test_unlock_all_tech: bool,
    pub generated: bool,
    /// A supplied generated graph can exercise topology policy independently;
    /// full generated selection uses the shared H23 population boot.
    pub from_map_gen: bool,
    pub match_number: i32,
    pub civ_seed: i32,
    pub spawn_count: usize,
    pub initial_population: bool,
    pub replace_stations: bool,
}
impl Default for BootOptions {
    fn default() -> Self {
        Self {
            population: crate::data::population::Params::default(),
            name: "fixture".into(),
            teams: 2,
            civ_ids: vec![0, 0],
            side_names: vec![Some("Gold".into()), Some("Blue".into())],
            research: ResearchSettings::default(),
            tech_overrides: Vec::new(),
            home_swap: "off".into(),
            civ_rotation: "off".into(),
            debug_mode: false,
            test_unlock: false,
            test_unlock_all_tech: true,
            generated: false,
            from_map_gen: false,
            match_number: 1,
            civ_seed: 123,
            spawn_count: 6,
            initial_population: true,
            replace_stations: true,
        }
    }
}
impl BootOptions {
    /// The offline options envelope uses the actual GameConfig camelCase DTO.
    /// Callers with JSON config must resolve it through H17 first.
    pub fn from_value(v: &Value) -> Result<Self> {
        let mut o = Self::default();
        if let Some(g) = v.get("game") {
            o.name = g["name"].as_str().unwrap_or("").into();
            o.teams = number(g, "teams", 0)?;
            o.civ_ids = g["civIds"]
                .as_array()
                .map(|a| {
                    a.iter()
                        .map(|v| if v.is_null() { Ok(-1) } else { integer(v) })
                        .collect()
                })
                .transpose()?
                .unwrap_or_default();
            o.side_names = g["sideNames"]
                .as_array()
                .map(|a| a.iter().map(|v| v.as_str().map(str::to_owned)).collect())
                .unwrap_or_default();
            o.home_swap = g["homeSwap"].as_str().unwrap_or("off").into();
            o.civ_rotation = g["civRotation"].as_str().unwrap_or("off").into();
            o.research = ResearchSettings {
                allow_developments: flag(g, "allowDevelopments", true),
                allow_shipyard_path: flag(g, "allowShipyardPath", true),
                allow_expansion_path: flag(g, "allowExpansionPath", true),
                allow_tactical_path: flag(g, "allowTacticalPath", true),
                allow_supremacy_path: flag(g, "allowSupremacyPath", true),
                initial_miners_per_team: number(g, "initialMinersPerTeam", 1)?,
            };
            if let Some(a) = g["techBitOverrides"].as_array() {
                o.tech_overrides = a
                    .iter()
                    .map(|e| {
                        Ok(TechOverride {
                            side: number(e, "side", 0)?,
                            bit: number(e, "bit", 0)?,
                            setting: flag(e, "setting", false),
                        })
                    })
                    .collect::<Result<_>>()?;
            }
        }
        o.debug_mode = flag(v, "debugMode", false);
        o.test_unlock = flag(&v["testUnlock"], "enabled", false);
        o.test_unlock_all_tech = flag(&v["testUnlock"], "allTech", true);
        o.generated = flag(v, "generated", false);
        o.from_map_gen = flag(v, "fromMapGen", false);
        o.match_number = number(v, "matchNumber", 1)?;
        o.civ_seed = number(v, "civSeed", 123)?;
        o.spawn_count = usize::try_from(number(v, "spawnCount", 6)?)
            .map_err(|_| BootError::invalid("spawnCount must be nonnegative"))?;
        o.initial_population = flag(v, "initialPopulation", true);
        o.replace_stations = flag(v, "replaceStations", true);
        o.population =
            crate::data::population::Params::from_value(v, o.generated || o.from_map_gen)?;
        if o.match_number < 1 {
            return Err(BootError::invalid("matchNumber must be positive"));
        }
        Ok(o)
    }
    /// A rotation's already-selected file/generated entry takes precedence over
    /// game.mapGen, just as Server.Lifecycle.cs:1507-1529. Selection scheduling
    /// belongs to the host, not this cold-data bootstrap.
    pub fn from_resolved(
        config: &ResolvedConfig,
        game_index: usize,
        match_number: i32,
        civ_seed: i32,
        selected_map: Option<&Value>,
    ) -> Result<Self> {
        let mut game = config.values["games"]
            .get(game_index)
            .ok_or_else(|| BootError::invalid("game index is outside resolved config"))?
            .clone();
        if let Some(entry) = selected_map {
            game["mapGen"] = entry["mapGen"].clone();
        }
        let generated = selected_map.map_or(!game["mapGen"].is_null(), |entry| {
            !entry["mapGen"].is_null()
        });
        Self::from_value(
            &json!({"game":game,"debugMode":config.values["liveSettings"]["debugMode"].as_bool().unwrap_or(false),
            "rotationSeed":selected_map.and_then(|v|v.get("seed")),"generated":generated,"matchNumber":match_number,"civSeed":civ_seed,"testUnlock":config.values["liveSettings"]["testUnlock"]}),
        )
    }
}
fn flag(v: &Value, key: &str, default: bool) -> bool {
    v[key].as_bool().unwrap_or(default)
}
fn integer(v: &Value) -> Result<i32> {
    v.as_i64()
        .and_then(|n| i32::try_from(n).ok())
        .ok_or_else(|| BootError::invalid("boot input requires a resolved Int32"))
}
fn number(v: &Value, key: &str, default: i32) -> Result<i32> {
    v.get(key).map_or(Ok(default), integer)
}
