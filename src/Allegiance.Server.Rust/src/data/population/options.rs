//! Projection of resolved MapGenConfig, MissionGoals and TreasureParameters.
//! Lifecycle.cs:1208-1262,1514-1519,1641-1655; defaults Igc/igc.h:1284-1328.
use super::{BootError, MapGenType, Result};
use serde_json::Value;
#[derive(Debug, Clone)]
pub struct Params {
    pub map_type: MapGenType,
    type_error: Option<String>,
    pub map_size: i32,
    pub seed: Option<i32>,
    pub rotation_seed: Option<i32>,
    pub mission_seed: i32,
    pub home_rocks: [i16; 3],
    pub neutral_rocks: [i16; 3],
    pub home_treasures: i16,
    pub neutral_treasures: i16,
    pub he3_density: f32,
    pub paths: [bool; 3],
    pub flags: bool,
    pub artifacts: bool,
    pub map_artifacts: bool,
    pub conquest: bool,
    pub territory: bool,
    pub home_set: i16,
    pub neutral_set: i16,
    pub allow_developments: bool,
    pub treasure_developments: bool,
    pub home_rate: f32,
    pub neutral_rate: f32,
}
impl Default for Params {
    fn default() -> Self {
        Self {
            map_type: MapGenType::SINGLE_RING,
            type_error: None,
            map_size: 0,
            seed: None,
            rotation_seed: None,
            mission_seed: 123,
            home_rocks: [10, 2, 10],
            neutral_rocks: [8, 2, 8],
            home_treasures: 0,
            neutral_treasures: 0,
            he3_density: 1.,
            paths: [true; 3],
            flags: false,
            artifacts: false,
            map_artifacts: false,
            conquest: false,
            territory: false,
            home_set: 1,
            neutral_set: 1,
            allow_developments: true,
            treasure_developments: true,
            home_rate: 0.2 / 60.,
            neutral_rate: 0.5 / 60.,
        }
    }
}
impl Params {
    pub fn from_value(v: &Value, generated: bool) -> Result<Self> {
        let mut p = Self::default();
        let game = &v["game"];
        let mg = &game["mapGen"];
        let goals = &game["goals"];
        let treasure = &game["treasure"];
        p.mission_seed = integer(v, "missionSeed", integer(v, "civSeed", 123)?)?;
        p.rotation_seed = v["rotationSeed"].as_i64().map(|v| v as i32);
        if generated {
            // ToCoreParams uses Enum.TryParse, including whitespace, numeric
            // values and comma-separated names even without [Flags]. Defer
            // its refusal until boot, after home/civilization resolution.
            let name = if mg.is_null() {
                "SingleRing"
            } else {
                mg["type"].as_str().unwrap_or("")
            };
            if let Some(kind) = map_type(name) {
                p.map_type = kind;
            } else {
                p.type_error = Some(name.into());
            }
            p.map_size = integer(mg, "mapSize", 0)?;
            p.seed = mg["seed"].as_i64().map(|v| v as i32);
            p.home_rocks = [
                integer(mg, "playerSectorMineableAsteroids", 10)? as i16,
                integer(mg, "playerSectorSpecialAsteroids", 2)? as i16,
                integer(mg, "playerSectorAsteroids", 10)? as i16,
            ];
            p.neutral_rocks = [
                integer(mg, "neutralSectorMineableAsteroids", 8)? as i16,
                integer(mg, "neutralSectorSpecialAsteroids", 2)? as i16,
                integer(mg, "neutralSectorAsteroids", 8)? as i16,
            ];
            p.home_treasures = integer(mg, "playerSectorTreasures", 0)? as i16;
            p.neutral_treasures = integer(mg, "neutralSectorTreasures", 0)? as i16;
            p.he3_density = mg["he3Density"].as_f64().unwrap_or(1.) as f32;
            p.map_artifacts = mg["artifactsGame"].as_bool().unwrap_or(false);
        } else {
            p.home_rocks = [2, 1, 20];
            p.neutral_rocks = [4, 1, 20];
            p.home_treasures = 0;
            p.neutral_treasures = 5;
            // File maps have no configured map-gen seed; the host supplies the
            // selected rotation seed or draws one mission Next().
        }
        p.paths = [
            boolean(game, "allowExpansionPath", true),
            boolean(game, "allowTacticalPath", true),
            boolean(game, "allowSupremacyPath", true),
        ];
        p.flags = integer(goals, "flags", 0)? != 0;
        p.artifacts = integer(goals, "artifacts", 0)? != 0;
        p.conquest = integer(goals, "conquestPercentage", 0)? != 0;
        p.territory = integer(goals, "territoryPercentage", 100)? != 100;
        p.home_set = integer(treasure, "playerStartSet", 1)? as i16;
        p.neutral_set = integer(treasure, "neutralStartSet", 1)? as i16;
        p.allow_developments = boolean(game, "allowDevelopments", true);
        p.treasure_developments = boolean(treasure, "allowDevelopments", true);
        p.home_rate = treasure["playerSectorTreasureRate"]
            .as_f64()
            .map_or(0.2f32 / 60., |v| v as f32);
        p.neutral_rate = treasure["neutralSectorTreasureRate"]
            .as_f64()
            .map_or(0.5f32 / 60., |v| v as f32);
        Ok(p)
    }
    pub(super) fn validate_type(&self) -> Result<()> {
        if let Some(name) = &self.type_error {
            return Err(BootError::invalid(format!(
                "map generation type '{name}' is not supported (expected one of: SingleRing, DoubleRing, BigRing, HiLo, HiHigher, InsideOut, LargeSplit, Star, PinWheel, DiamondRing, SnowFlake, Grid, EastWest, SplitBase, Brawl)"
            )));
        }
        Ok(())
    }
    pub fn validate_treasures(&self) -> Result<()> {
        if [self.home_rate, self.neutral_rate]
            .iter()
            .any(|&v| !v.is_finite() || !(0. ..=1. / 60.).contains(&v))
        {
            return Err(BootError::invalid(
                "Treasure rates must be finite and between 0 and 1/60 per second.",
            ));
        }
        Ok(())
    }
}
fn boolean(v: &Value, key: &str, default: bool) -> bool {
    v[key].as_bool().unwrap_or(default)
}
fn integer(v: &Value, key: &str, default: i32) -> Result<i32> {
    if v[key].is_null() {
        Ok(default)
    } else {
        v[key]
            .as_i64()
            .and_then(|v| i32::try_from(v).ok())
            .ok_or_else(|| BootError::invalid("population input requires a resolved Int32"))
    }
}

fn map_type(name: &str) -> Option<MapGenType> {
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
