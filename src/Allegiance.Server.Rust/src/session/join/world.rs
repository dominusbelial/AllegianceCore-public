//! The join plane's world fixture: the mission's map data and catalogs, pinned
//! from the artwork corpus by the independent oracle's `probe` mode.
//!
//! Map objects (clusters, warps, asteroids, stations) carry their **payload
//! bytes** exactly as the shipped C# record encoders produce them
//! (`DataClusterIGC.Encode` …): those record codecs are RS-H14/H15/H23's wire
//! work with their own oracles, and the join plane owns only *which* records a
//! side sees, in what order, and the EXPORT envelope around them. The same
//! split applies to the RANK_INFO / TREASURE_SETS / CLUSTERINFO / GAME_STATE /
//! MISSION_BRIEFING_INFO catalogs and the mission params block: fixture bytes
//! whose contents are other sessions' domains, re-sent verbatim by this plane.
//!
//! Everything here is pure data: no sockets, no clocks, no allocation on the
//! per-tick path.

use serde_json::Value;

/// One hull of the static core the default spawner can pick.
#[derive(Clone, Debug, PartialEq)]
pub struct Hull {
    pub id: i16,
    pub name: String,
    /// The canonical 47-byte `ServerShipUpdate` body for a fresh (identity
    /// orientation, docked, full pools) ship of this hull, ship id and time
    /// zeroed. The join burst patches the id, position and clock into it.
    pub fresh_update: Vec<u8>,
}

/// One NPC ship the mission owns at boot (`GetShips()` entries with `IsNpc`).
#[derive(Clone, Debug, PartialEq)]
pub struct Npc {
    pub id: i16,
    pub hull_id: i16,
    pub side_id: i16,
    pub sector_id: i16,
    pub station_id: i16,
    /// The production `BuildPlayerInfo` bytes for this drone (name/drone type
    /// come from the core's drone-type table).
    pub player_info: Vec<u8>,
}

/// One station runtime record of a sector.
#[derive(Clone, Debug, PartialEq)]
pub struct Station {
    pub station_id: i16,
    pub type_id: i16,
    pub side_id: i16,
    pub cluster_id: i16,
    /// `SeenBySide` for side id 0..5 (`SeedStartingVisibility` state).
    pub seen: [bool; 6],
    /// The station type carries `c_sabmRestart` — native `GetBase`'s answer.
    pub restart: bool,
    /// The 88-byte `DataStationIGC` payload.
    pub payload: Vec<u8>,
}

/// One warp (aleph) of a sector.
#[derive(Clone, Debug, PartialEq)]
pub struct Warp {
    pub warp_id: i16,
    pub cluster_id: i16,
    pub destination_id: i16,
    pub seen: [bool; 6],
    /// The 108-byte `DataWarpIGC` payload.
    pub payload: Vec<u8>,
}

/// One mineable asteroid of a sector.
#[derive(Clone, Debug, PartialEq)]
pub struct Asteroid {
    pub asteroid_id: i16,
    pub cluster_id: i16,
    pub seen: [bool; 6],
    /// The 144-byte `DataAsteroidIGC` payload.
    pub payload: Vec<u8>,
    /// The construction envelope's EXPORT(26) message when one exists.
    pub building_effect: Option<Vec<u8>>,
}

/// One sector (cluster) of the mission map.
#[derive(Clone, Debug, PartialEq)]
pub struct Sector {
    pub id: i16,
    pub name: String,
    pub home_sector: bool,
    /// The 92-byte `DataClusterIGC` payload.
    pub payload: Vec<u8>,
    pub warps: Vec<Warp>,
    pub asteroids: Vec<Asteroid>,
    pub stations: Vec<Station>,
}

/// One `(side, home cluster name)` briefing projection (port-only P759
/// message; its Brotli-JSON payload is fixture data because the crate takes no
/// compression dependency).
#[derive(Clone, Debug, PartialEq)]
pub struct Briefing {
    pub side_id: i16,
    pub cluster: String,
    pub message: Vec<u8>,
}

/// The whole mission world the join plane replays.
#[derive(Clone, Debug, Default, PartialEq)]
pub struct World {
    pub seed: i64,
    pub static_core: String,
    pub core_version: i32,
    /// The 252-byte `MissionParams` block (params offsets 0..252).
    pub params: Vec<u8>,
    pub cluster_info: Vec<u8>,
    pub rank_info: Vec<u8>,
    pub treasure_sets: Option<Vec<u8>>,
    pub game_state: Vec<u8>,
    pub briefing: Vec<Briefing>,
    pub hulls: Vec<Hull>,
    pub npcs: Vec<Npc>,
    /// The `BUY_LOADOUT_ACK` bytes of the default spawned hull, with its hull
    /// id (`None` when the core offers no spawnable hull).
    pub fresh_loadout: Option<(i16, Vec<u8>)>,
    pub sectors: Vec<Sector>,
    pub sides: Vec<Side>,
    /// The default spawn hull's canonical fresh `ServerShipUpdate` body per
    /// side (`EffectiveMaxEnergy` reads the side's GA, so the energy fraction
    /// is side-specific).
    pub fresh_updates: Vec<(i16, Vec<u8>)>,
    pub spawn_hull_id: Option<i16>,
}

impl World {
    /// `SpawnDefaultShip`'s hull pick (`Server.cs:1239-1245`): the lowest
    /// `HullId` whose name contains "Scout" (ordinal-ignore-case), else the
    /// lowest id in the core.
    pub fn spawn_hull(&self) -> Option<&Hull> {
        self.hulls
            .iter()
            .filter(|hull| hull.name.to_lowercase().contains("scout"))
            .min_by_key(|hull| hull.id)
            .or_else(|| self.hulls.iter().min_by_key(|hull| hull.id))
    }

    pub fn hull(&self, id: i16) -> Option<&Hull> {
        self.hulls.iter().find(|hull| hull.id == id)
    }

    /// The fresh `ServerShipUpdate` body for a spawn on `side_id`: the side's
    /// GA-scaled template, else the hull's own base template.
    pub fn fresh_update(&self, side_id: i16, hull_id: i16) -> Option<Vec<u8>> {
        self.fresh_updates
            .iter()
            .find(|(side, _)| *side == side_id)
            .map(|(_, body)| body.clone())
            .or_else(|| self.hull(hull_id).map(|hull| hull.fresh_update.clone()))
    }

    /// `HomeSectorForSide` (`Server.cs:1208-1233`): the sector holding the
    /// side's first restart-capable owned station, then any owned station.
    pub fn home_sector(&self, side_id: i16) -> Option<&Sector> {
        for sector in &self.sectors {
            if sector
                .stations
                .iter()
                .any(|st| st.side_id == side_id && st.restart)
            {
                return Some(sector);
            }
        }
        self.sectors
            .iter()
            .find(|sector| sector.stations.iter().any(|st| st.side_id == side_id))
    }

    /// The station `DockInitialLoadout` docks a fresh ship at: the first
    /// restart-capable station of the sector that the side owns.
    pub fn dock_station<'a>(&self, sector: &'a Sector, side_id: i16) -> Option<&'a Station> {
        sector
            .stations
            .iter()
            .find(|st| st.side_id == side_id && st.restart)
    }

    pub fn briefing(&self, side_id: i16, cluster: &str) -> Option<&Briefing> {
        self.briefing
            .iter()
            .find(|b| b.side_id == side_id && b.cluster == cluster)
    }

    /// Parse the oracle's `probe` world fixture.
    pub fn from_json(root: &Value) -> Result<World, String> {
        let mut world = World {
            seed: root.get("seed").and_then(Value::as_i64).unwrap_or(0),
            static_core: text(&root["staticCore"])?,
            core_version: root["coreVersion"].as_i64().unwrap_or(0) as i32,
            params: hex(&root["params"])?,
            cluster_info: hex(&root["clusterInfo"])?,
            rank_info: hex(&root["rankInfo"])?,
            treasure_sets: match &root["treasureSets"] {
                Value::Null => None,
                value => Some(hex(value)?),
            },
            game_state: hex(&root["gameState"])?,
            ..World::default()
        };
        world.spawn_hull_id = root["spawnHullId"].as_i64().map(|id| id as i16);
        for update in root["freshUpdateBySide"].as_array().into_iter().flatten() {
            world.fresh_updates.push((
                update["sideId"].as_i64().unwrap_or(0) as i16,
                hex(&update["hex"])?,
            ));
        }
        for side in root["sides"].as_array().into_iter().flatten() {
            world.sides.push(side_from_json(side)?);
        }
        for briefing in root["briefing"].as_array().into_iter().flatten() {
            world.briefing.push(Briefing {
                side_id: briefing["sideId"].as_i64().unwrap_or(0) as i16,
                cluster: text(&briefing["cluster"])?,
                message: hex(&briefing["hex"])?,
            });
        }
        for hull in root["hulls"].as_array().into_iter().flatten() {
            world.hulls.push(Hull {
                id: hull["id"].as_i64().unwrap_or(0) as i16,
                name: text(&hull["name"])?,
                fresh_update: hex(&hull["freshUpdate"])?,
            });
        }
        for npc in root["npcs"].as_array().into_iter().flatten() {
            world.npcs.push(Npc {
                id: npc["id"].as_i64().unwrap_or(0) as i16,
                hull_id: npc["hullId"].as_i64().unwrap_or(0) as i16,
                side_id: npc["sideId"].as_i64().unwrap_or(0) as i16,
                sector_id: npc["sectorId"].as_i64().unwrap_or(0) as i16,
                station_id: npc["stationId"].as_i64().unwrap_or(-1) as i16,
                player_info: hex(&npc["playerInfo"])?,
            });
        }
        if let Some(loadout) = root.get("freshLoadout").filter(|v| !v.is_null()) {
            world.fresh_loadout = Some((
                loadout["hullId"].as_i64().unwrap_or(0) as i16,
                hex(&loadout["hex"])?,
            ));
        }
        for sector in root["sectors"].as_array().into_iter().flatten() {
            let mut out = Sector {
                id: sector["id"].as_i64().unwrap_or(0) as i16,
                name: text(&sector["name"])?,
                home_sector: sector["homeSector"].as_bool().unwrap_or(false),
                payload: hex(&sector["cluster"])?,
                warps: Vec::new(),
                asteroids: Vec::new(),
                stations: Vec::new(),
            };
            for warp in sector["warps"].as_array().into_iter().flatten() {
                out.warps.push(Warp {
                    warp_id: warp["warpId"].as_i64().unwrap_or(0) as i16,
                    cluster_id: warp["clusterId"].as_i64().unwrap_or(0) as i16,
                    destination_id: warp["destinationId"].as_i64().unwrap_or(0) as i16,
                    seen: seen(&warp["seen"]),
                    payload: hex(&warp["hex"])?,
                });
            }
            for asteroid in sector["asteroids"].as_array().into_iter().flatten() {
                out.asteroids.push(Asteroid {
                    asteroid_id: asteroid["asteroidId"].as_i64().unwrap_or(0) as i16,
                    cluster_id: asteroid["clusterId"].as_i64().unwrap_or(0) as i16,
                    seen: seen(&asteroid["seen"]),
                    payload: hex(&asteroid["hex"])?,
                    building_effect: match &asteroid["buildingEffect"] {
                        Value::Null => None,
                        value => Some(hex(value)?),
                    },
                });
            }
            for station in sector["stations"].as_array().into_iter().flatten() {
                out.stations.push(Station {
                    station_id: station["stationId"].as_i64().unwrap_or(0) as i16,
                    type_id: station["typeId"].as_i64().unwrap_or(0) as i16,
                    side_id: station["sideId"].as_i64().unwrap_or(0) as i16,
                    cluster_id: station["clusterId"].as_i64().unwrap_or(0) as i16,
                    seen: seen(&station["seen"]),
                    restart: station["restart"].as_bool().unwrap_or(false),
                    payload: hex(&station["hex"])?,
                });
            }
            world.sectors.push(out);
        }
        Ok(world)
    }
}

/// One construction bucket of a side, in the join-sync order `SendSideTechToPeer`
/// walks (`bucket.StatusTime`/`Money`/`Id` are the only fields on the wire).
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct Bucket {
    pub id: i16,
    pub time_ms: u32,
    pub money: i32,
}

/// One civilization/side's join-plane data.
#[derive(Clone, Debug, PartialEq)]
pub struct Side {
    pub id: i16,
    pub civ_id: i16,
    pub name: String,
    pub color_bits: [u32; 4],
    pub buckets: Vec<Bucket>,
    pub development_techs: Vec<u8>,
    pub initial_techs: Vec<u8>,
}

/// Read one side from a script/fixture node.
pub fn side_from_json(node: &Value) -> Result<Side, String> {
    let bits: Vec<u32> = node["rgba"]
        .as_array()
        .map(|values| {
            values
                .iter()
                .map(|value| value.as_u64().unwrap_or(0) as u32)
                .collect()
        })
        .unwrap_or_default();
    let mut rgba = [0u32; 4];
    for (slot, value) in rgba.iter_mut().zip(bits) {
        *slot = value;
    }
    let mut buckets = Vec::new();
    for bucket in node["buckets"].as_array().into_iter().flatten() {
        buckets.push(Bucket {
            id: bucket["id"].as_i64().unwrap_or(0) as i16,
            time_ms: bucket["timeMs"].as_u64().unwrap_or(0) as u32,
            money: bucket["money"].as_i64().unwrap_or(0) as i32,
        });
    }
    Ok(Side {
        id: node["id"].as_i64().unwrap_or(0) as i16,
        civ_id: node["civId"].as_i64().unwrap_or(0) as i16,
        name: text(&node["name"])?,
        color_bits: rgba,
        buckets,
        development_techs: hex(&node["developmentTechs"])?,
        initial_techs: hex(&node["initialTechs"])?,
    })
}

fn text(node: &Value) -> Result<String, String> {
    node.as_str()
        .map(str::to_owned)
        .ok_or_else(|| format!("expected string, got {node}"))
}

fn seen(node: &Value) -> [bool; 6] {
    let mut out = [false; 6];
    for (slot, value) in out.iter_mut().zip(node.as_array().into_iter().flatten()) {
        *slot = value.as_bool().unwrap_or(false);
    }
    out
}

/// Lower-case hex decode (the oracle's canonical dump form).
pub fn hex(node: &Value) -> Result<Vec<u8>, String> {
    let value = text(node)?;
    if !value.len().is_multiple_of(2) {
        return Err("odd hex length".into());
    }
    let bytes = value.as_bytes();
    let mut out = Vec::with_capacity(bytes.len() / 2);
    let mut index = 0;
    while index < bytes.len() {
        let high = (bytes[index] as char).to_digit(16).ok_or("bad hex")?;
        let low = (bytes[index + 1] as char).to_digit(16).ok_or("bad hex")?;
        out.push((high * 16 + low) as u8);
        index += 2;
    }
    Ok(out)
}

/// Upper-case-free hex for the canonical dump.
pub fn to_hex(bytes: &[u8]) -> String {
    bytes.iter().map(|byte| format!("{byte:02x}")).collect()
}
