//! The successor world, built through the existing RS-H23 population path
//! (`data::population::boot_with`) with the rotation's own seeds.
//!
//! The C# rebuild is `AssembleGameMissionWithOverrides`
//! (`Server.Lifecycle.cs:1486-1663`): the configured/file or generated map,
//! `PopulateFileMap`/`populate` for asteroids, treasures and goal objects, and
//! the mission RNG being the server's persistent `SimulationRandom` stream —
//! so each match's world continues that stream instead of restarting it. The
//! map RNG is a fresh stream at the match's map seed (`NextMap`'s seed, or the
//! entry's pinned seed).
//!
//! The digest is the oracle's canonical world summary: per sector, the cluster
//! id, the warp count, the runtime station records `(id, side, type)` and the
//! asteroid records `(id, ore bits, capability bits)`; SHA-256 over that text.

use crate::data::catalog::{MissionMap, StaticCore};
use crate::data::file_map::{BootError, BootOptions, BootWorld};
use crate::data::net_random::NetRandom;
use crate::data::population::{self, Params};
use crate::data::records::StationCapabilities;
use crate::data::research::ResearchSettings;
use crate::rules::rotation::select::{MapGenFact, RotationConfig, Selection};

/// One sector's structural records.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct SectorDigest {
    pub cluster: i16,
    pub warps: usize,
    /// `(station id, side, type)` sorted by id.
    pub stations: Vec<(i16, i16, i16)>,
    /// `(asteroid id, ore bits, capability bits)` sorted by id.
    pub asteroids: Vec<(i16, u32, i16)>,
}

impl SectorDigest {
    pub fn line(&self) -> String {
        let stations = self
            .stations
            .iter()
            .map(|(id, side, kind)| format!("{id},{side},{kind}"))
            .collect::<Vec<_>>()
            .join(";");
        let asteroids = self
            .asteroids
            .iter()
            .map(|(id, ore, aabm)| format!("{id},{ore:08x},{aabm}"))
            .collect::<Vec<_>>()
            .join(";");
        format!(
            "sector:{}|warps:{}|stations:{}|asteroids:{}",
            self.cluster, self.warps, stations, asteroids
        )
    }
}

/// The canonical successor-world digest and the facts the migration reads.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct WorldDigest {
    pub sectors: Vec<SectorDigest>,
    pub sha256: String,
}

/// One fresh side's placement facts (`GetBase`, `fsmission.cpp:1433-1447`).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct SideHome {
    pub id: i16,
    pub home_station: Option<i16>,
}

/// A built successor world: its digest and the per-side homes.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct SuccessorWorld {
    pub digest: WorldDigest,
    pub sides: Vec<SideHome>,
    pub map_label: String,
    pub map_seed: i32,
}

/// The persistent mission RNG plus the population path. `mission_seed` is the
/// server's own seed (`Server.SimulationRandom`); the stream is carried across
/// matches exactly as the C# server carries its `Random`.
#[derive(Debug, Clone)]
pub struct WorldBuilder {
    mission_rng: NetRandom,
}

impl WorldBuilder {
    pub fn new(server_seed: i32) -> Self {
        Self {
            mission_rng: NetRandom::new(server_seed),
        }
    }

    /// Build the successor world for `selection` and digest it.
    #[allow(clippy::field_reassign_with_default)] // config-shaped literal
    pub fn build(
        &mut self,
        core: &StaticCore,
        map: Option<&MissionMap>,
        selection: &Selection,
        cfg: &RotationConfig,
    ) -> Result<SuccessorWorld, BootError> {
        let map_gen = match selection.map_entry {
            Some(index) => cfg
                .map_rotation
                .as_ref()
                .and_then(|r| r.entries.get(index))
                .and_then(|e| e.map_gen.as_ref()),
            None => cfg.map_gen.as_ref(),
        };
        let generated = map_gen.is_some();
        let mut params = Params::default();
        // The map stream starts at the selected seed; the mission stream is the
        // server's persistent one (C# `SimulationRandom`).
        // The fixed-map path draws its seed from the mission stream, exactly as
        // `PopulateFileMap(MapGenParams.FileMapDefaults(teams, SimulationRandom
        // .Next(...)))` does (`Server.Lifecycle.cs:1659-1662`).
        let seed = match selection.map_seed {
            Some(seed) => seed,
            None => self
                .mission_rng
                .next_max(i32::MAX)
                .map_err(|_| BootError::invalid("map seed draw"))?,
        };
        params.seed = Some(seed);
        params.mission_seed = 0;
        if let Some(entry) = map_gen {
            params.map_type = crate::rules::rotation::select::parse_map_type(
                entry
                    .canonical_name()
                    .as_deref()
                    .unwrap_or(entry.kind.as_str()),
            )
            .unwrap_or(crate::data::topology::MapGenType::SINGLE_RING);
            params.map_size = entry.map_size.unwrap_or(0);
        }
        // File maps use the C# `MapGenParams.FileMapDefaults` counts; generated
        // entries use the configured counts with the C# defaults.
        if generated {
            if let Some(entry) = map_gen {
                fill_generated(&mut params, entry);
            }
        } else {
            params.home_rocks = [2, 1, 20];
            params.neutral_rocks = [4, 1, 20];
            params.home_treasures = 0;
            params.neutral_treasures = 5;
        }
        params.flags = selection.goals.is_flags();
        params.artifacts = selection.goals.is_artifacts();
        params.map_artifacts = map_gen.and_then(|g| g.artifacts_game).unwrap_or(false);
        params.conquest = selection.goals.is_conquest();
        params.territory = selection.goals.is_territory();

        let mut options = BootOptions::default();
        options.population = params;
        options.name = cfg.name.clone();
        options.teams = cfg.teams as i32;
        options.civ_ids = selection.civ_ids.iter().map(|&c| i32::from(c)).collect();
        options.side_names = cfg
            .side_names
            .iter()
            .take(cfg.teams)
            .map(|n| Some(n.clone()))
            .collect();
        options.research = ResearchSettings {
            allow_developments: true,
            allow_shipyard_path: true,
            allow_expansion_path: true,
            allow_tactical_path: true,
            allow_supremacy_path: true,
            initial_miners_per_team: cfg.initial_miners_per_team as i32,
        };
        // The civ ids are already resolved and civ-rotated; only the home swap
        // is applied here (the port's `HomeAssignments.Apply`).
        options.civ_rotation = "off".into();
        options.home_swap = if selection.swapped { "on" } else { "off" }.into();
        options.debug_mode = cfg.debug_mode;
        options.test_unlock = false;
        options.test_unlock_all_tech = false;
        options.generated = generated;
        options.from_map_gen = false;
        options.match_number = selection.home_match;
        options.civ_seed = selection.civ_seed;
        options.spawn_count = 0;
        options.initial_population = true;
        options.replace_stations = true;

        let default_map = MissionMap::default();
        let static_map = map.unwrap_or(&default_map);
        let mut map_rng = NetRandom::new(seed);
        let world = population::boot_with(
            core,
            static_map,
            &options,
            &mut map_rng,
            &mut self.mission_rng,
        )?;
        Ok(self.summarize(&world, selection, seed))
    }

    fn summarize(&self, world: &BootWorld<'_>, selection: &Selection, seed: i32) -> SuccessorWorld {
        let mut sectors = Vec::with_capacity(world.sectors.len());
        for sector in &world.sectors {
            let mut stations: Vec<(i16, i16, i16)> = sector
                .runtime_stations
                .iter()
                .map(|&i| {
                    let station = &world.stations[i].data;
                    (station.station_id, station.side_id, station.station_type_id)
                })
                .collect();
            stations.sort_unstable();
            let mut asteroids: Vec<(i16, u32, i16)> = sector
                .rocks
                .iter()
                .map(|&i| {
                    let rock = &world.map.asteroids[i];
                    (rock.asteroid_id, rock.ore.0, rock.aabm_capabilities.0)
                })
                .collect();
            asteroids.sort_unstable();
            sectors.push(SectorDigest {
                cluster: sector.data.cluster_id,
                warps: sector.warps.len(),
                stations,
                asteroids,
            });
        }
        let text = sectors
            .iter()
            .map(SectorDigest::line)
            .collect::<Vec<_>>()
            .join("\n");
        let sha256 = sha256_hex(&text);
        let mut sides = Vec::with_capacity(world.sides.len());
        for side in &world.sides {
            sides.push(SideHome {
                id: side.id,
                home_station: home_station(world, side.id),
            });
        }
        SuccessorWorld {
            digest: WorldDigest { sectors, sha256 },
            sides,
            map_label: selection.map_label.clone(),
            map_seed: seed,
        }
    }
}

/// `GetBase(side)` (`fsmission.cpp:1433-1447`): the side's first station with
/// the restart capability, else its first station.
fn home_station(world: &BootWorld<'_>, side: i16) -> Option<i16> {
    let mut fallback = None;
    for sector in &world.sectors {
        for &i in &sector.runtime_stations {
            let station = &world.stations[i].data;
            if station.side_id != side {
                continue;
            }
            if fallback.is_none() {
                fallback = Some(station.station_id);
            }
            let restart = world
                .core
                .stations
                .get(station.station_type_id)
                .map(|kind| kind.sabm_capabilities.0 & StationCapabilities::RESTART.0 != 0)
                .unwrap_or(false);
            if restart {
                return Some(station.station_id);
            }
        }
    }
    fallback
}

fn fill_generated(params: &mut Params, entry: &MapGenFact) {
    params.home_rocks = [
        entry.player_sector_mineable_asteroids.unwrap_or(10) as i16,
        entry.player_sector_special_asteroids.unwrap_or(2) as i16,
        entry.player_sector_asteroids.unwrap_or(10) as i16,
    ];
    params.neutral_rocks = [
        entry.neutral_sector_mineable_asteroids.unwrap_or(8) as i16,
        entry.neutral_sector_special_asteroids.unwrap_or(2) as i16,
        entry.neutral_sector_asteroids.unwrap_or(8) as i16,
    ];
    params.home_treasures = entry.player_sector_treasures.unwrap_or(0) as i16;
    params.neutral_treasures = entry.neutral_sector_treasures.unwrap_or(0) as i16;
    params.he3_density = entry.he3_density.unwrap_or(1.) as f32;
}

/// SHA-256 of the canonical text, lowercase hex (the oracle's digest).
pub fn sha256_hex(text: &str) -> String {
    use sha2::{Digest, Sha256};
    let mut hasher = Sha256::new();
    hasher.update(text.as_bytes());
    let digest = hasher.finalize();
    let mut out = String::with_capacity(64);
    for byte in digest {
        use std::fmt::Write as _;
        let _ = write!(out, "{byte:02x}");
    }
    out
}

/// Load an authored map from the artwork corpus (`IgcReader.ParseFile` +
/// `MissionMap.Load`). The oracle resolves the path from
/// `ALLEGIANCE_ARTWORK_PATH`, exactly as the C# driver does.
pub fn load_map(path: &std::path::Path) -> Result<MissionMap, BootError> {
    let bytes = std::fs::read(path).map_err(|e| BootError {
        class: "System.IO.IOException",
        message: e.to_string(),
    })?;
    let file = crate::data::igc::File::parse(&bytes, false)?;
    MissionMap::load(&file).map_err(BootError::from)
}

/// The core loader for the oracle (`PCore001.igc`), named so the module keeps
/// the corpus path resolution in one place.
pub fn load_core(path: &std::path::Path) -> Result<StaticCore, BootError> {
    let bytes = std::fs::read(path).map_err(|e| BootError {
        class: "System.IO.IOException",
        message: e.to_string(),
    })?;
    StaticCore::load(&crate::data::igc::File::parse(&bytes, false)?).map_err(BootError::from)
}
