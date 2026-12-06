//! Complete immutable static-core and ordered map catalogs (RS-H19).
//! C# StaticCore.Load / MissionMap.Load and CrossRefValidator are the oracle.
//! Native records: Igc/igc.h:1709-1751,1891-2118,2506-2529,2634-2708;
//! import dispatch: Igc/missionigc.cpp:3269-3374. No mission bootstrap or simulation use.
use super::{
    canonical::{self, Canonical},
    core_parts::{Constants, CoreParts, Hull, Launcher, Part, Table},
    igc::{Error, File, ObjectType, Wrapper},
    records::*,
};
use serde_json::Value;
use std::ops::Deref;

#[derive(Debug)]
pub struct StaticCore {
    pub base: CoreParts,
    pub projectiles: Table<Projectile>,
    pub missiles: Table<Missile>,
    pub mines: Table<Mine>,
    pub probes: Table<Probe>,
    pub chaff: Table<Chaff>,
    pub civilizations: Table<Civilization>,
    pub stations: Table<StationType>,
    pub developments: Table<Development>,
    pub drones: Table<Drone>,
    pub treasure_sets: Table<TreasureSet>,
}
impl Deref for StaticCore {
    type Target = CoreParts;
    fn deref(&self) -> &Self::Target {
        &self.base
    }
}
impl StaticCore {
    pub fn load(file: &File<'_>) -> Result<Self, Error> {
        if file.wrapper != Wrapper::VersionAndDataSize {
            return Err(Error::InvalidData(format!(
                "StaticCore.Load expects a VersionAndDataSize core, got {}",
                file.wrapper.name()
            )));
        }
        let version = file
            .version
            .ok_or_else(|| Error::InvalidData("StaticCore: core has no version word".into()))?;
        // One framing count pass sizes each slab/map. Decode exactly once, in
        // source order, so the first refusal also agrees with C#.
        let mut counts = [0usize; 35];
        let mut launcher_count = 0;
        for r in file.records() {
            if let Ok(index) = usize::try_from(r.kind.0)
                && index < counts.len()
            {
                counts[index] += 1;
            }
            if r.kind == ObjectType::PART_TYPE && r.payload.len() == 24 {
                launcher_count += 1;
            }
        }
        let mut constants = None;
        let mut hulls = Table::with_capacity(counts[29]);
        let mut parts = Table::with_capacity(counts[30] - launcher_count);
        let mut launchers = Table::with_capacity(launcher_count);
        let mut projectiles = Table::with_capacity(counts[ObjectType::PROJECTILE_TYPE.0 as usize]);
        let mut missiles = Table::with_capacity(counts[ObjectType::MISSILE_TYPE.0 as usize]);
        let mut mines = Table::with_capacity(counts[ObjectType::MINE_TYPE.0 as usize]);
        let mut probes = Table::with_capacity(counts[ObjectType::PROBE_TYPE.0 as usize]);
        let mut chaff = Table::with_capacity(counts[ObjectType::CHAFF_TYPE.0 as usize]);
        let mut civilizations = Table::with_capacity(counts[ObjectType::CIVILIZATION.0 as usize]);
        let mut stations = Table::with_capacity(counts[ObjectType::STATION_TYPE.0 as usize]);
        let mut developments = Table::with_capacity(counts[ObjectType::DEVELOPMENT.0 as usize]);
        let mut drones = Table::with_capacity(counts[ObjectType::DRONE_TYPE.0 as usize]);
        let mut treasure_sets = Table::with_capacity(counts[ObjectType::TREASURE_SET.0 as usize]);
        for r in file.records() {
            let b = r.payload;
            match r.kind {
                ObjectType::CONSTANTS => {
                    let c = Constants::decode(b)?;
                    if constants.replace(c).is_some() {
                        return Err(Error::InvalidData(format!(
                            "duplicate Constants record in core (version {version})"
                        )));
                    }
                }
                ObjectType::HULL_TYPE => {
                    let row = Hull::decode(b)?;
                    hulls.push(row.hull_id, row, "hull")?;
                }
                ObjectType::PART_TYPE if b.len() == 24 => {
                    let row = Launcher::decode(b)?;
                    launchers.push(row.part_id, row, "launcher")?;
                }
                ObjectType::PART_TYPE => {
                    let row = Part::decode(b)?;
                    parts.push(row.part_id, row, "part")?;
                }
                ObjectType::PROJECTILE_TYPE => {
                    let row = Projectile::decode(b)?;
                    projectiles.push(row.projectile_type_id, row, "projectile")?;
                }
                ObjectType::MISSILE_TYPE => {
                    let row = Missile::decode(b)?;
                    missiles.push(row.expendable_type_id, row, "missile")?;
                }
                ObjectType::MINE_TYPE => {
                    let row = Mine::decode(b)?;
                    mines.push(row.expendable_type_id, row, "mine")?;
                }
                ObjectType::PROBE_TYPE => {
                    let row = Probe::decode(b)?;
                    probes.push(row.expendable_type_id, row, "probe")?;
                }
                ObjectType::CHAFF_TYPE => {
                    let row = Chaff::decode(b)?;
                    chaff.push(row.expendable_type_id, row, "chaff")?;
                }
                ObjectType::CIVILIZATION => {
                    let row = Civilization::decode(b)?;
                    civilizations.push(row.civilization_id, row, "civilization")?;
                }
                ObjectType::STATION_TYPE => {
                    let row = StationType::decode(b)?;
                    stations.push(row.station_type_id, row, "station-type")?;
                }
                ObjectType::DEVELOPMENT => {
                    let row = Development::decode(b)?;
                    developments.push(row.development_id, row, "development")?;
                }
                ObjectType::DRONE_TYPE => {
                    let row = Drone::decode(b)?;
                    drones.push(row.drone_type_id, row, "drone")?;
                }
                ObjectType::TREASURE_SET => {
                    let row = TreasureSet::decode(b)?;
                    treasure_sets.push(row.treasure_set_id, row, "treasure-set")?;
                }
                kind => {
                    return Err(Error::InvalidData(format!(
                        "StaticCore: unexpected record type {} ({}) in a static core (version {version}); map/runtime objects do not belong here.",
                        kind.0,
                        object_name(kind)
                    )));
                }
            }
        }
        let constants = constants.ok_or_else(|| {
            Error::InvalidData(format!(
                "StaticCore: no Constants record in core (version {version})"
            ))
        })?;
        Ok(Self {
            base: CoreParts {
                version,
                constants,
                hulls,
                parts,
                launchers,
            },
            projectiles,
            missiles,
            mines,
            probes,
            chaff,
            civilizations,
            stations,
            developments,
            drones,
            treasure_sets,
        })
    }
    pub fn canonical_tables(&self) -> Value {
        let mut rows = self.base.canonical_tables();
        let object = rows.as_object_mut().expect("table object");
        object.insert(
            "ProjectileTypes".into(),
            self.projectiles.rows().canonical(),
        );
        object.insert("MissileTypes".into(), self.missiles.rows().canonical());
        object.insert("MineTypes".into(), self.mines.rows().canonical());
        object.insert("ProbeTypes".into(), self.probes.rows().canonical());
        object.insert("ChaffTypes".into(), self.chaff.rows().canonical());
        object.insert(
            "Civilizations".into(),
            self.civilizations.rows().canonical(),
        );
        object.insert("StationTypes".into(), self.stations.rows().canonical());
        object.insert("Developments".into(), self.developments.rows().canonical());
        object.insert("DroneTypes".into(), self.drones.rows().canonical());
        object.insert("TreasureSets".into(), self.treasure_sets.rows().canonical());
        rows
    }
    pub fn dump_input(&self, file: &File<'_>, raw: &[u8], locator: &str, encrypted: bool) -> Value {
        dump_input(self.canonical_tables(), file, raw, locator, encrypted)
    }
    /// C# TryBuildExpendableLauncher lookup priority. IDs may occur in multiple
    /// expendable tables; absent targets return None, never fabricate a part.
    pub fn expendable(&self, launcher_id: i16) -> Option<Expendable<'_>> {
        let id = self.launchers.get(launcher_id)?.expendabletype_id;
        if let Some(row) = self.missiles.get(id) {
            return Some(Expendable::Missile(row));
        }
        if let Some(row) = self.mines.get(id) {
            return Some(Expendable::Mine(row));
        }
        if let Some(row) = self.chaff.get(id) {
            return Some(Expendable::Chaff(row));
        }
        self.probes.get(id).map(Expendable::Probe)
    }
}
#[derive(Debug, Clone, Copy)]
pub enum Expendable<'a> {
    Missile(&'a Missile),
    Mine(&'a Mine),
    Chaff(&'a Chaff),
    Probe(&'a Probe),
}

/// Map lists deliberately permit duplicate IDs; cross-type import order is
/// retained for H21. Runtime treasure/buoy Decode APIs exist in records.rs,
/// but MissionMap.Load refuses them, exactly like the C# file loader.
#[derive(Debug, Default, Clone)]
pub struct MissionMap {
    pub clusters: Vec<Cluster>,
    pub warps: Vec<Warp>,
    pub stations: Vec<Station>,
    pub asteroids: Vec<Asteroid>,
    pub imported_model_order: Vec<(ObjectType, i16, i16)>,
}
impl MissionMap {
    pub fn load(file: &File<'_>) -> Result<Self, Error> {
        if file.wrapper != Wrapper::DataSize {
            return Err(Error::InvalidData(format!(
                "MissionMap.Load expects a DataSize map, got {}",
                file.wrapper.name()
            )));
        }
        let mut counts = [0usize; 4];
        for r in file.records() {
            match r.kind {
                ObjectType::CLUSTER => counts[0] += 1,
                ObjectType::WARP => counts[1] += 1,
                ObjectType::STATION => counts[2] += 1,
                ObjectType::ASTEROID => counts[3] += 1,
                _ => (),
            }
        }
        let mut map = Self {
            clusters: Vec::with_capacity(counts[0]),
            warps: Vec::with_capacity(counts[1]),
            stations: Vec::with_capacity(counts[2]),
            asteroids: Vec::with_capacity(counts[3]),
            imported_model_order: Vec::with_capacity(counts[1] + counts[2] + counts[3]),
        };
        for r in file.records() {
            match r.kind {
                ObjectType::CLUSTER => map.clusters.push(Cluster::decode(r.payload)?),
                ObjectType::WARP => {
                    let row = Warp::decode(r.payload)?;
                    map.imported_model_order
                        .push((r.kind, row.cluster_id, row.warp_id));
                    map.warps.push(row);
                }
                ObjectType::STATION => {
                    let row = Station::decode(r.payload)?;
                    map.imported_model_order
                        .push((r.kind, row.cluster_id, row.station_id));
                    map.stations.push(row);
                }
                ObjectType::ASTEROID => {
                    let row = Asteroid::decode(r.payload)?;
                    map.imported_model_order
                        .push((r.kind, row.cluster_id, row.asteroid_id));
                    map.asteroids.push(row);
                }
                kind => {
                    return Err(Error::InvalidData(format!(
                        "MissionMap: unexpected record type {} ({}) in a map; static-core and runtime objects do not belong here.",
                        kind.0,
                        object_name(kind)
                    )));
                }
            }
        }
        Ok(map)
    }
    pub fn canonical_tables(&self) -> Value {
        canonical::object([
            ("Clusters", self.clusters.canonical()),
            ("Warps", self.warps.canonical()),
            ("Stations", self.stations.canonical()),
            ("Asteroids", self.asteroids.canonical()),
        ])
    }
    pub fn dump_input(&self, file: &File<'_>, raw: &[u8], locator: &str, encrypted: bool) -> Value {
        dump_input(self.canonical_tables(), file, raw, locator, encrypted)
    }
}
fn object_name(kind: ObjectType) -> String {
    kind.name()
        .map_or_else(|| kind.0.to_string(), str::to_owned)
}
/// Shared H06 metadata and H18 canonical row writer; no second encoding format.
pub fn dump_input(
    rows: Value,
    file: &File<'_>,
    raw: &[u8],
    locator: &str,
    encrypted: bool,
) -> Value {
    let mut tables = Vec::new();
    for (name, canonical) in rows.as_object().expect("tables") {
        let id_field = match name.as_str() {
            "Constants" => "",
            "HullTypes" => "HullId",
            "Launchers" | "PartTypes" => "PartId",
            "ProjectileTypes" => "ProjectileTypeId",
            "MissileTypes" | "MineTypes" | "ProbeTypes" | "ChaffTypes" => "ExpendableTypeId",
            "Civilizations" => "CivilizationId",
            "StationTypes" => "StationTypeId",
            "Developments" => "DevelopmentId",
            "DroneTypes" => "DroneTypeId",
            "TreasureSets" => "TreasureSetId",
            "Clusters" => "ClusterId",
            "Warps" => "WarpId",
            "Stations" => "StationId",
            "Asteroids" => "AsteroidId",
            _ => unreachable!("known table"),
        };
        let ids: Vec<_> = canonical
            .as_array()
            .expect("rows")
            .iter()
            .map(|r| r[id_field].clone())
            .collect();
        tables.push(serde_json::json!({"name":name,"rowCount":ids.len(),"ids":ids,"sha256":canonical::sha256(&canonical::bytes(canonical)),"canonical":canonical}));
    }
    serde_json::json!({"locator":locator,"encrypted":encrypted,"inputSha256":canonical::sha256(raw),"wrapper":file.wrapper.name(),"version":file.version,"recordCount":file.records().count(),"tables":tables})
}

/// Findings are diagnostic only. Load never invokes this validator. Ordering,
/// sentinel handling and text match C# CrossRefValidator.Validate (port policy).
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct CrossRefIssue {
    pub kind: &'static str,
    pub detail: String,
}
impl Canonical for CrossRefIssue {
    fn canonical(&self) -> Value {
        canonical::object([
            ("Kind", self.kind.into()),
            ("Detail", self.detail.clone().into()),
        ])
    }
}
impl StaticCore {
    pub fn validate(&self, map: Option<&MissionMap>) -> Vec<CrossRefIssue> {
        let mut issues = Vec::new();
        let mut check = |dangling: bool, kind, detail| {
            if dangling {
                issues.push(CrossRefIssue { kind, detail });
            }
        };
        let version = self.version;
        let has_part = |id| self.parts.get(id).is_some() || self.launchers.get(id).is_some();
        let has_expendable = |id| {
            self.missiles.get(id).is_some()
                || self.mines.get(id).is_some()
                || self.probes.get(id).is_some()
                || self.chaff.get(id).is_some()
        };
        for h in self.hulls.rows() {
            check(
                h.successor_hull_id != -1 && self.hulls.get(h.successor_hull_id).is_none(),
                "hull-successor",
                format!(
                    "core {version}: hull {} ('{}') successor {} missing",
                    h.hull_id,
                    h.name.text(),
                    h.successor_hull_id
                ),
            );
        }
        for p in self.parts.rows() {
            check(
                p.successor_part_id != -1 && !has_part(p.successor_part_id),
                "part-successor",
                format!(
                    "core {version}: part {} ('{}') successor {} missing",
                    p.part_id,
                    p.name.text(),
                    p.successor_part_id
                ),
            );
        }
        for l in self.launchers.rows() {
            check(
                l.successor_part_id != -1 && !has_part(l.successor_part_id),
                "part-successor",
                format!(
                    "core {version}: launcher {} successor {} missing",
                    l.part_id, l.successor_part_id
                ),
            );
        }
        for c in self.civilizations.rows() {
            check(
                c.lifepod != -1 && self.hulls.get(c.lifepod).is_none(),
                "civilization-lifepod",
                format!(
                    "core {version}: civilization {} ('{}') lifepod hull {} missing",
                    c.civilization_id,
                    c.name.text(),
                    c.lifepod
                ),
            );
            check(
                c.initial_station_type_id != -1
                    && self.stations.get(c.initial_station_type_id).is_none(),
                "civilization-initial-station",
                format!(
                    "core {version}: civilization {} ('{}') initial station type {} missing",
                    c.civilization_id,
                    c.name.text(),
                    c.initial_station_type_id
                ),
            );
        }
        for p in self.parts.rows() {
            if let super::core_parts::PartTail::Weapon(w) = &p.type_ {
                check(
                    w.projectile_type_id != -1
                        && self.projectiles.get(w.projectile_type_id).is_none(),
                    "weapon-projectile",
                    format!(
                        "core {version}: part {} weapon projectile {} missing",
                        p.part_id, w.projectile_type_id
                    ),
                );
            }
        }
        for l in self.launchers.rows() {
            check(
                l.expendabletype_id != -1 && !has_expendable(l.expendabletype_id),
                "launcher-expendable",
                format!(
                    "core {version}: launcher {} expendable {} missing",
                    l.part_id, l.expendabletype_id
                ),
            );
        }
        for ts in self.treasure_sets.rows() {
            for (idx, e) in ts.entries.iter().enumerate() {
                let id = e.treasure_id;
                let place = format!(
                    "core {version}: treasure-set {} ('{}') entry #{idx}",
                    ts.treasure_set_id,
                    ts.name.text()
                );
                match e.code {
                    TreasureCode::PART => check(
                        !has_part(id as i16),
                        "treasure-part",
                        format!("{place} part id {id} missing"),
                    ),
                    TreasureCode::POWERUP => check(
                        id == 0 || id >= 256,
                        "treasure-powerup",
                        format!("{place} invalid powerup bitmap 0x{id:X}"),
                    ),
                    TreasureCode::CASH => {
                        check(id == 0, "treasure-cash", format!("{place} cash $0"))
                    }
                    TreasureCode::DEVELOPMENT => check(
                        self.developments.get(id as i16).is_none(),
                        "treasure-development",
                        format!("{place} development id {id} missing"),
                    ),
                    _ => (),
                }
            }
        }
        // Station successor/drone/probe links are intentionally NOT additional
        // validator findings: C# exposes raw IDs but does not validate them.
        if let Some(map) = map {
            let cluster_ids: std::collections::HashSet<_> =
                map.clusters.iter().map(|r| r.cluster_id).collect();
            let warp_ids: std::collections::HashSet<_> =
                map.warps.iter().map(|r| r.warp_id).collect();
            let label = map
                .clusters
                .first()
                .map_or_else(|| "(unnamed map)".into(), |r| r.name.text());
            for s in &map.stations {
                check(
                    self.stations.get(s.station_type_id).is_none(),
                    "station-type",
                    format!(
                        "map '{label}': station {} ('{}') in cluster {} has station type {} not in core {version}",
                        s.station_id,
                        s.name.text(),
                        s.cluster_id,
                        s.station_type_id
                    ),
                );
                check(
                    !cluster_ids.contains(&s.cluster_id),
                    "station-cluster",
                    format!(
                        "map '{label}': station {} ('{}') names missing cluster {}",
                        s.station_id,
                        s.name.text(),
                        s.cluster_id
                    ),
                );
            }
            for w in &map.warps {
                check(
                    !cluster_ids.contains(&w.cluster_id),
                    "warp-cluster",
                    format!(
                        "map '{label}': warp {} ('{}') names missing cluster {}",
                        w.warp_id,
                        w.name.text(),
                        w.cluster_id
                    ),
                );
                check(
                    !warp_ids.contains(&w.destination_id)
                        && !cluster_ids.contains(&w.destination_id),
                    "warp-destination",
                    format!(
                        "map '{label}': warp {} ('{}') destination {} is neither a warp nor a sector in this map",
                        w.warp_id,
                        w.name.text(),
                        w.destination_id
                    ),
                );
            }
            for a in &map.asteroids {
                check(
                    !cluster_ids.contains(&a.cluster_id),
                    "asteroid-cluster",
                    format!(
                        "map '{label}': asteroid {} ('{}') names missing cluster {}",
                        a.asteroid_id,
                        a.name.text(),
                        a.cluster_id
                    ),
                );
            }
        }
        issues
    }
}
