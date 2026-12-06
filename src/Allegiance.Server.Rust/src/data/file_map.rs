//! Authored boot graph, not a simulation. C# Mission.Assemble:888-1040,
//! Mission.FileMap.cs:12-31; Server.Lifecycle.cs:451-813,1507-1663.
//! Native import: Igc/missionigc.cpp:3269-3294; initial techs:3869-3898;
//! station compatibility:4011-4049; home/miners: FedSrv/fsmission.cpp:1433-1447,
//! 2196-2217. Debug topology and home/civ rotation are explicit port policy.
//!
//! Borrow immutable decoded geometry/core. Cold boot lists use dense indices,
//! sized vectors and one sector index; no Rc/object boxes, sim or global state.
use super::{
    catalog::{Expendable, MissionMap, StaticCore},
    core_parts::{Ascii, F32, TechMask},
    igc::ObjectType,
    records::{Civilization, Cluster, Station, StationCapabilities, Warp},
};
use std::{
    collections::{HashMap, VecDeque},
    fmt,
};
pub mod dump;
mod options;
pub use options::{BootOptions, TechOverride};

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct BootError {
    pub class: &'static str,
    pub message: String,
}
impl BootError {
    fn invalid(message: impl Into<String>) -> Self {
        Self {
            class: "System.IO.InvalidDataException",
            message: message.into(),
        }
    }
    fn operation(message: impl Into<String>) -> Self {
        Self {
            class: "System.InvalidOperationException",
            message: message.into(),
        }
    }
    fn missing(id: i16) -> Self {
        Self {
            class: "System.Collections.Generic.KeyNotFoundException",
            message: format!("The given key '{id}' was not present in the dictionary."),
        }
    }
}
impl fmt::Display for BootError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.write_str(&self.message)
    }
}
impl std::error::Error for BootError {}
impl From<super::igc::Error> for BootError {
    fn from(e: super::igc::Error) -> Self {
        Self {
            class: e.class(),
            message: e.to_string(),
        }
    }
}
pub type Result<T> = std::result::Result<T, BootError>;
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Pickable {
    Station(usize),
    Rock(usize),
    Warp(usize),
}
#[derive(Debug)]
pub struct Sector<'a> {
    pub data: &'a Cluster,
    pub warps: Vec<usize>,
    pub rocks: Vec<usize>,
    pub stations: Vec<usize>,
    pub runtime_stations: Vec<usize>,
    pub pickables: Vec<Pickable>,
}
#[derive(Debug)]
pub struct ResolvedWarp<'a> {
    pub data: &'a Warp,
    pub destination: Option<usize>,
    pub active: bool,
}
#[derive(Debug)]
pub struct BootStation {
    pub data: Station,
    pub runtime: bool,
}
#[derive(Debug)]
pub struct BootSide<'a> {
    pub id: i16,
    pub name: Option<&'a str>,
    pub civilization: &'a Civilization,
    pub development_techs: TechMask,
    pub initial_techs: TechMask,
}
#[derive(Debug)]
pub struct Spawn {
    pub id: i16,
    pub side_id: i16,
    pub hull_id: i16,
    pub drone_type_id: i16,
    pub pilot_type: u8,
    pub position: [F32; 3],
    pub sector: usize,
    pub station_id: Option<i16>,
    pub autopilot: bool,
    pub name: String,
}
// This returned stack value is consumed immediately. Boxing adds an
// allocation to every ordinary boot solely to shrink the deferred variant.
#[allow(clippy::large_enum_variant)]
#[derive(Debug)]
pub enum BootOutcome<'a> {
    File(BootWorld<'a>),
    GeneratedDeferred { swapped: bool },
}
#[derive(Debug)]
pub struct BootWorld<'a> {
    pub core: &'a StaticCore,
    pub map: &'a MissionMap,
    pub sectors: Vec<Sector<'a>>,
    pub warps: Vec<ResolvedWarp<'a>>,
    pub stations: Vec<BootStation>,
    pub sides: Vec<BootSide<'a>>,
    pub initial_spawns: Vec<Spawn>,
    pub decisions: Vec<String>,
    pub swapped: bool,
    pub debug_arena: bool,
    pub options: &'a BootOptions,
}
fn union(a: &TechMask, b: &TechMask) -> TechMask {
    TechMask(std::array::from_fn(|i| a.0[i] | b.0[i]))
}
fn ascii<const N: usize>(s: &str) -> Ascii<N> {
    let mut bytes = [0; N];
    for (to, from) in bytes.iter_mut().zip(s.bytes()) {
        *to = from;
    }
    Ascii(bytes)
}
fn name_eq<const N: usize>(field: &Ascii<N>, expected: &str) -> bool {
    let end = field.0.iter().position(|&b| b == 0).unwrap_or(N);
    &field.0[..end] == expected.as_bytes()
}
fn float(x: f32) -> F32 {
    F32(x.to_bits())
}

pub fn boot<'a>(
    core: &'a StaticCore,
    map: &'a MissionMap,
    options: &'a BootOptions,
) -> Result<BootOutcome<'a>> {
    let swapped = home_swap(options)?;
    let civs = civilizations(core, options)?;
    if options.generated {
        return Ok(BootOutcome::GeneratedDeferred { swapped });
    }
    if options.side_names.len() < options.teams as usize {
        return Err(BootError::invalid(format!(
            "game '{}': {} teams but {} side names",
            options.name,
            options.teams,
            options.side_names.len()
        )));
    }
    options.research.validate().map_err(|e| BootError {
        class: e.class,
        message: e.message,
    })?;
    let mut side_list = Vec::with_capacity(civs.len());
    for (i, id) in civs.into_iter().enumerate() {
        let civ = core.civilizations.get(id).expect("validated civ");
        let mut techs = options.research.starting_techs(civ);
        for e in &options.tech_overrides {
            if !(0..6).contains(&e.side) {
                return Err(BootError::invalid(format!(
                    "game '{}': techBitOverrides side {} must be 0..5",
                    options.name, e.side
                )));
            }
            if !(0..400).contains(&e.bit) {
                return Err(BootError::invalid(format!(
                    "game '{}': techBitOverrides bit {} must be 0..399",
                    options.name, e.bit
                )));
            }
            if e.side == i as i32 {
                let byte = e.bit as usize / 8;
                let bit = 0x80 >> (e.bit % 8);
                if e.setting {
                    techs.0[byte] |= bit;
                } else {
                    techs.0[byte] &= !bit;
                }
            }
        }
        side_list.push(BootSide {
            id: i as i16,
            name: options.side_names[i].as_deref(),
            civilization: civ,
            development_techs: techs,
            initial_techs: techs,
        });
    }
    let mut sector_index = HashMap::with_capacity(map.clusters.len());
    let mut sectors = Vec::with_capacity(map.clusters.len());
    for (i, c) in map.clusters.iter().enumerate() {
        if sector_index.insert(c.cluster_id, i).is_some() {
            return Err(BootError {
                class: "System.ArgumentException",
                message: format!(
                    "An item with the same key has already been added. Key: {}",
                    c.cluster_id
                ),
            });
        }
    }
    // Count only records that actually exist; malformed IDs still fail below
    // in C#'s station -> asteroid -> warp validation order. Reserve each cold
    // list once, including debug station slots, instead of growing per object.
    let mut counts = vec![[0usize; 4]; map.clusters.len()];
    for w in &map.warps {
        if let Some(&i) = sector_index.get(&w.cluster_id) {
            counts[i][0] += 1;
        }
    }
    for r in &map.asteroids {
        if let Some(&i) = sector_index.get(&r.cluster_id) {
            counts[i][1] += 1;
        }
    }
    for st in &map.stations {
        if let Some(&i) = sector_index.get(&st.cluster_id) {
            counts[i][2] += 1;
            counts[i][3] += usize::from(core.stations.get(st.station_type_id).is_some());
        }
    }
    for (c, [warps, rocks, stations, runtime]) in map.clusters.iter().zip(counts) {
        let debug_extra = usize::from(options.debug_mode && matches!(c.cluster_id, 1053 | 1060));
        sectors.push(Sector {
            data: c,
            warps: Vec::with_capacity(warps),
            rocks: Vec::with_capacity(rocks),
            stations: Vec::with_capacity(stations + debug_extra),
            runtime_stations: Vec::with_capacity(runtime + debug_extra),
            pickables: Vec::with_capacity(warps + rocks + runtime + debug_extra),
        });
    }
    let require = |id: i16, kind: &str, name: &Ascii<25>| {
        sector_index.get(&id).copied().ok_or_else(|| BootError::operation(format!("{kind} '{}' names cluster {id} which has no OT_cluster record in this map; a member must belong to a real sector",name.text())))
    };
    for station in &map.stations {
        require(station.cluster_id, "station", &station.name)?;
    }
    for (i, rock) in map.asteroids.iter().enumerate() {
        let sector = &mut sectors[require(rock.cluster_id, "asteroid", &rock.name)?];
        sector.rocks.push(i);
        sector.pickables.push(Pickable::Rock(i));
    }
    let mut owners = HashMap::with_capacity(map.warps.len());
    for warp in &map.warps {
        owners.insert(warp.warp_id, require(warp.cluster_id, "warp", &warp.name)?);
    }
    let mut warps = Vec::with_capacity(map.warps.len());
    for (i, w) in map.warps.iter().enumerate() {
        let destination = owners
            .get(&w.destination_id)
            .or_else(|| sector_index.get(&w.destination_id))
            .copied();
        warps.push(ResolvedWarp {
            data: w,
            destination,
            active: true,
        });
        let sector = &mut sectors[sector_index[&w.cluster_id]];
        sector.warps.push(i);
        sector.pickables.push(Pickable::Warp(i));
    }
    let mut stations =
        Vec::with_capacity(map.stations.len() + if options.debug_mode { 2 } else { 0 });
    for (i, record) in map.stations.iter().enumerate() {
        let mut data = record.clone();
        if swapped && matches!(data.side_id, 0 | 1) {
            data.side_id = 1 - data.side_id;
        }
        let runtime = core.stations.get(data.station_type_id).is_some();
        let sector = &mut sectors[sector_index[&data.cluster_id]];
        sector.stations.push(i);
        if runtime {
            sector.runtime_stations.push(i);
            sector.pickables.push(Pickable::Station(i));
        }
        stations.push(BootStation { data, runtime });
    }
    // HomeAssignments.Apply reconstructs FromLists when swapped, losing import
    // order even though it preserves the typed lists. Reproduce that quirk.
    if !swapped && !map.imported_model_order.is_empty() {
        // Most keys occur once. Keep their first ordinal inline; allocate a
        // queue only for an actual duplicate key, preserving FIFO semantics.
        let mut order: HashMap<(i16, i16, i16), (usize, VecDeque<usize>)> =
            HashMap::with_capacity(map.imported_model_order.len());
        for (i, key) in map.imported_model_order.iter().enumerate() {
            match order.entry((key.0.0, key.1, key.2)) {
                std::collections::hash_map::Entry::Vacant(entry) => {
                    entry.insert((i, VecDeque::new()));
                }
                std::collections::hash_map::Entry::Occupied(mut entry) => {
                    entry.get_mut().1.push_back(i)
                }
            }
        }
        for sector in &mut sectors {
            sector.pickables.sort_by_cached_key(|p| {
                let (kind, id) = match p {
                    Pickable::Station(i) => (ObjectType::STATION, stations[*i].data.station_id),
                    Pickable::Rock(i) => (ObjectType::ASTEROID, map.asteroids[*i].asteroid_id),
                    Pickable::Warp(i) => (ObjectType::WARP, warps[*i].data.warp_id),
                };
                order
                    .get_mut(&(kind.0, sector.data.cluster_id, id))
                    .map(|(first, rest)| {
                        let result = *first;
                        *first = rest.pop_front().unwrap_or(usize::MAX);
                        result
                    })
                    .unwrap_or(usize::MAX)
            });
        }
    }
    let mut world = BootWorld {
        core,
        map,
        sectors,
        warps,
        stations,
        sides: side_list,
        initial_spawns: Vec::new(),
        decisions: Vec::new(),
        swapped,
        debug_arena: false,
        options,
    };
    if options.replace_stations {
        world.replace_unavailable_stations();
    }
    if options.debug_mode {
        world.apply_debug_topology()?;
    }
    world.apply_test_unlock();
    if options.initial_population {
        world.spawn_initial_miners()?;
    }
    Ok(BootOutcome::File(world))
}
impl BootWorld<'_> {
    pub fn building_techs(&self, side: i16) -> TechMask {
        let mut t = TechMask([0; 50]);
        for sector in &self.sectors {
            for &i in &sector.runtime_stations {
                let st = &self.stations[i].data;
                if st.side_id == side {
                    t = union(
                        &t,
                        &self
                            .core
                            .stations
                            .get(st.station_type_id)
                            .expect("runtime type")
                            .ttbm_effects,
                    );
                }
            }
        }
        t
    }
    pub fn techs(&self, side: &BootSide<'_>) -> TechMask {
        union(&side.development_techs, &self.building_techs(side.id))
    }
    /// Native fsmission.cpp:1433-1447 GetBase, then C# fallback order.
    pub fn home_sector(&self, side: i16) -> Option<usize> {
        for restart in [true, false] {
            for (si, sector) in self.sectors.iter().enumerate() {
                for &i in &sector.runtime_stations {
                    let st = &self.stations[i].data;
                    if st.side_id == side
                        && (!restart
                            || self
                                .core
                                .stations
                                .get(st.station_type_id)
                                .expect("runtime type")
                                .sabm_capabilities
                                .contains(StationCapabilities::RESTART))
                    {
                        return Some(si);
                    }
                }
            }
        }
        self.sectors.iter().position(|s| {
            s.stations
                .iter()
                .any(|&i| self.stations[i].data.side_id == side)
        })
    }
    pub fn home_station(&self, side: i16) -> Option<usize> {
        // Deliberately tests synthetic ID, not SideId. For a third side C#
        // ResolveSideHomeStation selects Plato too (unlike the join helper).
        if self.options.debug_mode && !self.options.from_map_gen {
            let id = if side == 0 { 24465 } else { 24466 };
            if let Some(i) = self
                .sectors
                .iter()
                .flat_map(|s| &s.stations)
                .copied()
                .find(|&i| self.stations[i].data.station_id == id)
            {
                return Some(i);
            }
        }
        self.home_sector(side).and_then(|si| {
            self.sectors[si]
                .stations
                .iter()
                .copied()
                .find(|&i| self.stations[i].data.side_id == side)
        })
    }
    pub fn join_sector(&self, side: i16) -> Option<usize> {
        if !self.options.from_map_gen
            && let Some(si) = self.sectors.iter().position(|s| {
                s.stations.iter().any(|&i| {
                    let st = &self.stations[i].data;
                    st.side_id == side && matches!(st.station_id, 24465 | 24466)
                })
            })
        {
            return Some(si);
        }
        self.home_sector(side)
            .or_else(|| (!self.sectors.is_empty()).then_some(0))
    }
    fn replace_unavailable_stations(&mut self) {
        for si in 0..self.sectors.len() {
            let old = self.sectors[si].runtime_stations.clone();
            for &i in old.iter().rev() {
                let st = &self.stations[i].data;
                let Some(side) = self.sides.iter().find(|s| s.id == st.side_id) else {
                    continue;
                };
                let original = self
                    .core
                    .stations
                    .get(st.station_type_id)
                    .expect("runtime type");
                let available = union(
                    &side.development_techs,
                    &union(&original.ttbm_local, &original.ttbm_effects),
                );
                if available.contains_all(&original.ttbm_required) {
                    continue;
                }
                if let Some(candidate) = self.core.stations.rows().iter().find(|c| {
                    c.class_id == original.class_id && available.contains_all(&c.ttbm_required)
                }) {
                    self.stations[i].data.station_type_id = candidate.station_type_id;
                    let id = self.stations[i].data.station_id;
                    let sector = &mut self.sectors[si];
                    sector
                        .stations
                        .retain(|&j| self.stations[j].data.station_id != id);
                    sector.stations.push(i);
                    sector.runtime_stations.retain(|&j| j != i);
                    sector.runtime_stations.push(i);
                    sector.pickables.retain(|p| *p != Pickable::Station(i));
                    sector.pickables.push(Pickable::Station(i));
                }
            }
        }
    }
    pub fn apply_debug_topology(&mut self) -> Result<()> {
        if self.options.from_map_gen {
            self.decisions.push(GENERATED_DEBUG.into());
            self.debug_arena = true;
            return Ok(());
        }
        let find = |id, name| {
            self.sectors
                .iter()
                .position(|s| s.data.cluster_id == id && name_eq(&s.data.name, name))
        };
        let (Some(omega), Some(plato), Some(alderan)) = (
            find(1053, "Omega"),
            find(1060, "Plato"),
            find(1052, "Alderan"),
        ) else {
            self.decisions.push(SKIPPED_DEBUG.into());
            return Ok(());
        };
        if self.core.stations.get(15).is_none() {
            return Err(BootError::operation(
                "P379 debug topology: core has no station type 15 (garrison)",
            ));
        }
        for (si, side, id, pos, name) in [
            (omega, 0, 24465, [800., 990., 0.], "Omega Debug Garrison"),
            (plato, 1, 24466, [-1060., -612., 0.], "Plato Debug Garrison"),
        ] {
            let data = Station {
                position: pos.map(float),
                up: [0., 1., 0.].map(float),
                forward: [1., 0., 0.].map(float),
                rotation: [0., 0., 0., 1.].map(float),
                cluster_id: self.sectors[si].data.cluster_id,
                side_id: side,
                station_id: id,
                station_type_id: 15,
                bp_hull: 240,
                bp_shield: 240,
                name: ascii(name),
            };
            let i = self.stations.len();
            self.stations.push(BootStation {
                data,
                runtime: true,
            });
            let s = &mut self.sectors[si];
            s.stations.push(i);
            s.runtime_stations.push(i);
            s.pickables.push(Pickable::Station(i));
        }
        for (si, ids) in [
            (omega, &[2154, 2156][..]),
            (plato, &[2179, 2190][..]),
            (alderan, &[2150, 2183, 2187, 2189][..]),
        ] {
            for &id in ids {
                let s = &mut self.sectors[si];
                let Some(position) = s
                    .warps
                    .iter()
                    .position(|&i| self.warps[i].data.warp_id == id)
                else {
                    return Err(BootError::operation(format!(
                        "P379 debug topology: sector '{}' has no warp id {id} to remove",
                        s.data.name.text()
                    )));
                };
                let i = s.warps.remove(position);
                self.warps[i].active = false;
                s.pickables.retain(|p| *p != Pickable::Warp(i));
            }
        }
        self.debug_arena = true;
        self.decisions.push(AUTHORED_DEBUG.into());
        Ok(())
    }
    /// C# debug grant policy (Server.Lifecycle:1738-1762), using the
    /// unchanged required-tech union and native OR operation (sideigc.h:194-210).
    /// InitialTechs remains the original generation mask; no GA/development
    /// completion is simulated. Preserve C#'s message even when allTech=false.
    fn apply_test_unlock(&mut self) {
        if !self.options.test_unlock {
            return;
        }
        let mut required = TechMask([0; 50]);
        for h in self.core.hulls.rows() {
            required = union(&required, &h.ttbm_required);
        }
        for p in self.core.parts.rows() {
            required = union(&required, &p.ttbm_required);
        }
        for l in self.core.launchers.rows() {
            if let Some(e) = self.core.expendable(l.part_id) {
                let mask = match e {
                    Expendable::Missile(v) => &v.launcher_ttbm_required,
                    Expendable::Mine(v) => &v.launcher_ttbm_required,
                    Expendable::Chaff(v) => &v.launcher_ttbm_required,
                    Expendable::Probe(v) => &v.launcher_ttbm_required,
                };
                required = union(&required, mask);
            }
        }
        for st in self.core.stations.rows() {
            required = union(&required, &st.ttbm_required);
        }
        for d in self.core.drones.rows() {
            required = union(&required, &d.ttbm_required);
        }
        for d in self.core.developments.rows() {
            required = union(&required, &d.ttbm_required);
        }
        let pop = |m: &TechMask| m.0.iter().map(|b| b.count_ones()).sum::<u32>();
        for side in &mut self.sides {
            let before = side.development_techs;
            if self.options.test_unlock_all_tech {
                side.development_techs = union(&before, &required);
            }
            if !before.contains_all(&required) {
                self.decisions.push(format!("[testunlock] side {} '{}': GRANTED all {} required-tech bits (dev mask {} -> {})",side.id,side.name.unwrap_or(""),pop(&required),pop(&before),pop(&side.development_techs)));
            }
        }
    }
    fn spawn_initial_miners(&mut self) -> Result<()> {
        if !self.options.research.allow_developments {
            return Ok(());
        }
        for side in &self.sides {
            if self.options.debug_mode && !self.options.from_map_gen {
                let id = if side.id == 0 { 24465 } else { 24466 };
                if !self
                    .sectors
                    .iter()
                    .flat_map(|s| &s.stations)
                    .any(|&i| self.stations[i].data.station_id == id)
                {
                    self.decisions.push(format!("[initial-miner] DEBUG MODE: side {} synthetic home station {id} not found (debug topology missing?) — falling back to real resolution",side.id));
                }
            }
            let Some(i) = self.home_station(side.id) else {
                self.decisions.push(format!(
                    "[initial-miner] side {} has no home station — spawning no initial miners",
                    side.id
                ));
                continue;
            };
            let station = &self.stations[i].data;
            let home_type = self
                .core
                .stations
                .get(station.station_type_id)
                .ok_or_else(|| BootError::missing(station.station_type_id))?;
            let techs = union(&home_type.ttbm_local, &self.techs(side));
            let miner = self
                .core
                .drones
                .rows()
                .iter()
                .filter(|d| d.pilot_type == 0 && techs.contains_all(&d.ttbm_required))
                .min_by_key(|d| d.drone_type_id);
            let Some(miner) = miner else {
                self.decisions.push(format!(
                    "[initial-miner] side {} has no buyable miner type — spawning none",
                    side.id
                ));
                continue;
            };
            for n in 0..self.options.research.initial_miners_per_team {
                let lowest = self
                    .core
                    .hulls
                    .rows()
                    .iter()
                    .min_by_key(|h| h.hull_id)
                    .ok_or_else(|| {
                        BootError::operation("core has no hull types to assign an NPC ship")
                    })?;
                let hull = self.core.hulls.get(miner.hull_type_id).unwrap_or(lowest);
                let id = (8096usize + self.initial_spawns.len()) as i16;
                let sector = self
                    .sectors
                    .iter()
                    .position(|s| s.data.cluster_id == station.cluster_id)
                    .expect("station owner");
                self.initial_spawns.push(Spawn {
                    id,
                    side_id: side.id,
                    hull_id: hull.hull_id,
                    drone_type_id: miner.drone_type_id,
                    pilot_type: miner.pilot_type,
                    position: station.position,
                    sector,
                    station_id: Some(station.station_id),
                    autopilot: true,
                    name: format!("{}{id}", miner.name.text()),
                });
                self.decisions.push(format!("[initial-miner] side {} spawned initial miner #{}/{count} ship {id} (hull '{}', droneType {}) docked at station {} '{}' in '{}'",side.id,n+1,hull.name.text(),miner.drone_type_id,station.station_id,station.name.text(),self.sectors[sector].data.name.text(),count=self.options.research.initial_miners_per_team));
            }
        }
        Ok(())
    }
    /// Resolve join-time positions without inserting or simulating ships.
    /// Default probes hold connected-peer count at zero; debug uses its actual
    /// monotonic closure ordinal, independent of peers (Server.Lifecycle:566).
    pub fn spawn_points(&self, count: usize) -> Result<Vec<Spawn>> {
        let mut result = Vec::with_capacity(count);
        for n in 0..count {
            let side_id = if self.debug_arena {
                (n % 2) as i16
            } else {
                (n % self.sides.len()) as i16
            };
            let (hull, sector, position) = if self.debug_arena {
                let sector = if self.options.from_map_gen {
                    self.home_sector(side_id).ok_or_else(|| {
                        BootError::operation(format!(
                            "P402 generated arena: no home sector for side {side_id}"
                        ))
                    })?
                } else {
                    self.sectors
                        .iter()
                        .position(|s| s.data.cluster_id == if side_id == 0 { 1053 } else { 1060 })
                        .expect("debug sector")
                };
                let needle = if (n / 2) % 2 == 1 { "Fighter" } else { "Scout" };
                let hull = self
                    .core
                    .hulls
                    .rows()
                    .iter()
                    .find(|h| {
                        h.name
                            .text()
                            .to_ascii_lowercase()
                            .contains(&needle.to_ascii_lowercase())
                    })
                    .ok_or_else(|| {
                        BootError::operation(format!(
                            "P379 debug topology: core has no hull whose name contains '{needle}'"
                        ))
                    })?;
                let station = self.sectors[sector]
                    .stations
                    .iter()
                    .map(|&i| &self.stations[i].data)
                    .find(|st| st.side_id == side_id)
                    .ok_or_else(|| BootError::operation("Sequence contains no matching element"))?;
                let within = n / 2;
                let p = station.position;
                let position = [
                    float(((p[0].value() + 420.) + ((within % 2) * 45) as f32) - 22.5),
                    p[1],
                    float(p[2].value() + ((within / 2) * 45) as f32),
                ];
                (hull, sector, position)
            } else {
                let lowest = self
                    .core
                    .hulls
                    .rows()
                    .iter()
                    .min_by_key(|h| h.hull_id)
                    .ok_or_else(|| {
                        BootError::operation("core has no hull types to assign a ship")
                    })?;
                let hull = self
                    .core
                    .hulls
                    .rows()
                    .iter()
                    .filter(|h| h.name.text().to_ascii_lowercase().contains("scout"))
                    .min_by_key(|h| h.hull_id)
                    .unwrap_or(lowest);
                let sector = self
                    .home_sector(side_id)
                    .or_else(|| (!self.sectors.is_empty()).then_some(0))
                    .ok_or_else(|| BootError::operation("mission has no sectors for a spawn"))?;
                (hull, sector, [720., 730., 920.].map(float))
            };
            result.push(Spawn {
                id: (100 + n) as i16,
                side_id,
                hull_id: hull.hull_id,
                drone_type_id: -1,
                pilot_type: 10,
                position,
                sector,
                station_id: None,
                autopilot: false,
                name: String::new(),
            });
        }
        Ok(result)
    }
}
pub const GENERATED_DEBUG: &str = "[boot] DEBUG MODE ACTIVE — generated (MapGen) arena: no synthetic stations, no warp removal; hull-mix ShipSpawner wired via generic HomeSectorForSide resolution";
pub const SKIPPED_DEBUG: &str = "[boot] DEBUG MODE ACTIVE but this map is neither m2xspiderw (Omega/Plato/Alderan) nor a generated (MapGen) map — skipping the P379 debug test topology; debug tunables (e.g. lifepod endurance) still apply";
pub const AUTHORED_DEBUG: &str = "[boot] DEBUG MODE ACTIVE — side 0 home Omega(1053)/side 1 home Plato(1060), single warp each to Alderan(1052), Alderan sealed to just those 2 warps, Scout+Fighter mix";
fn home_swap(o: &BootOptions) -> Result<bool> {
    if !matches!(o.home_swap.as_str(), "off" | "on" | "alternate") {
        return Err(BootError::invalid("homeSwap must be off, on or alternate"));
    }
    if o.home_swap != "off" && o.teams != 2 {
        return Err(BootError::invalid("homeSwap requires exactly two teams"));
    }
    if o.home_swap != "off" && o.debug_mode {
        return Err(BootError::invalid(
            "homeSwap requires liveSettings.debugMode=false; synthetic debug homes override authored homes",
        ));
    }
    Ok(o.home_swap == "on" || (o.home_swap == "alternate" && o.match_number % 2 == 0))
}
fn civilizations(core: &StaticCore, o: &BootOptions) -> Result<Vec<i16>> {
    if o.teams < 1 || o.teams > i16::MAX as i32 {
        return Err(BootError::invalid(format!(
            "game '{}': teams must be between 1 and 32767",
            o.name
        )));
    }
    let n = o.teams as usize;
    if o.civ_ids.len() < n {
        return Err(BootError::invalid(format!(
            "game '{}': civIds requires at least one entry per team (null or -1 = random)",
            o.name
        )));
    }
    let mut result = o.civ_ids[..n].to_vec();
    for (side, &id) in result.iter().enumerate() {
        if id == -1 {
            continue;
        }
        if !(0..=i16::MAX as i32).contains(&id) {
            return Err(BootError::invalid(format!(
                "game '{}' side {side}: civilization ID {id} is out of range; use null or -1 for random",
                o.name
            )));
        }
        if core.civilizations.get(id as i16).is_none() {
            return Err(BootError::operation(format!(
                "game '{}' side {side} civ {id}: unknown civilization ID {id}; use null or -1 for random",
                o.name
            )));
        }
    }
    let mut pool: Vec<_> = core
        .civilizations
        .rows()
        .iter()
        .map(|c| i32::from(c.civilization_id))
        .filter(|id| *id >= 0 && *id < 300 && !result.contains(id))
        .collect();
    pool.sort_unstable();
    if result.contains(&-1) && pool.is_empty() {
        return Err(BootError::invalid(format!(
            "game '{}': no legal random civilizations remain after excluding fixed sides",
            o.name
        )));
    }
    let mut remaining = pool.clone();
    let mut count = remaining.len();
    let mut random = SeededRandom::new(o.civ_seed);
    for id in &mut result {
        if *id == -1 {
            let index = if count == 1 { 0 } else { random.next(count) };
            *id = remaining[index];
            count -= 1;
            remaining[index] = remaining[count];
            if count == 0 {
                remaining.clone_from(&pool);
                count = pool.len();
            }
        }
    }
    if !matches!(o.civ_rotation.as_str(), "off" | "alternate") {
        return Err(BootError::invalid(format!(
            "game '{}': civRotation must be off or alternate",
            o.name
        )));
    }
    if o.civ_rotation == "alternate" && n > 1 {
        result.rotate_left(((o.match_number - 1) as usize) % n);
    }
    Ok(result.into_iter().map(|id| id as i16).collect())
}
// .NET seeded Random compatibility used only by C# MatchCivilizations.Resolve.
// Boot takes an explicit civ seed; time/RNG tape integration belongs to RS-H08+.
struct SeededRandom {
    seed: [i32; 56],
    next: usize,
    nextp: usize,
}
impl SeededRandom {
    fn new(seed: i32) -> Self {
        let mut s = [0; 56];
        let subtraction = if seed == i32::MIN {
            i32::MAX
        } else {
            seed.abs()
        };
        let mut mj = 161803398 - subtraction;
        s[55] = mj;
        let mut mk = 1;
        let mut ii = 0;
        for _ in 1..55 {
            ii += 21;
            if ii >= 55 {
                ii -= 55;
            }
            s[ii] = mk;
            mk = mj - mk;
            if mk < 0 {
                mk += i32::MAX;
            }
            mj = s[ii];
        }
        for _ in 0..4 {
            for i in 1..56 {
                s[i] = s[i].wrapping_sub(s[1 + (i + 30) % 55]);
                if s[i] < 0 {
                    s[i] = s[i].wrapping_add(i32::MAX);
                }
            }
        }
        Self {
            seed: s,
            next: 0,
            nextp: 21,
        }
    }
    fn next(&mut self, max: usize) -> usize {
        self.next += 1;
        if self.next >= 56 {
            self.next = 1;
        }
        self.nextp += 1;
        if self.nextp >= 56 {
            self.nextp = 1;
        }
        let mut ret = self.seed[self.next].wrapping_sub(self.seed[self.nextp]);
        if ret == i32::MAX {
            ret -= 1;
        }
        if ret < 0 {
            ret = ret.wrapping_add(i32::MAX);
        }
        self.seed[self.next] = ret;
        ((f64::from(ret) * (1.0 / f64::from(i32::MAX))) * max as f64) as usize
    }
}
