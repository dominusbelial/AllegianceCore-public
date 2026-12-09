//! Proof-only script/canonical IO for the RS-H52B restart/rotation oracle,
//! shared by the offline Rust driver. Mirrors `Diff.cs` field for field: the
//! same game-over steps through `rules::rotation`, the same canonical rows.
#![allow(dead_code)]
use allegiance_server::data::catalog::{MissionMap, StaticCore};
use allegiance_server::rules::rotation::migrate::{
    Migration, MigrationInput, PeerSeat, RotationPacket,
};
use allegiance_server::rules::rotation::restart::{AutoRestartConfig, RestartSchedule, SideReady};
use allegiance_server::rules::rotation::retire::{Latches, Retirement};
use allegiance_server::rules::rotation::select::{
    AutoNextMatch, CivRotation, GoalEntry, GoalRotation, Goals, HomeSwap, MapEntry, MapGenFact,
    MapMode, MapRotation, Rotation, RotationConfig, Selection,
};
use allegiance_server::rules::rotation::world::{
    SuccessorWorld, WorldBuilder, load_core, load_map,
};
use serde_json::{Map, Value, json};
use std::path::{Path, PathBuf};

type Result<T> = std::result::Result<T, String>;

fn integer(v: &Value, key: &str) -> Option<i64> {
    v.get(key).and_then(Value::as_i64)
}
fn flag(v: &Value, key: &str, default: bool) -> bool {
    v.get(key).and_then(Value::as_bool).unwrap_or(default)
}
fn text(v: &Value, key: &str) -> Option<String> {
    v.get(key).and_then(Value::as_str).map(str::to_owned)
}
fn f32_bits(value: f32) -> u32 {
    value.to_bits()
}
fn bits(value: f64) -> u32 {
    (value as f32).to_bits()
}

fn goals(v: &Value) -> Goals {
    let mut g = Goals::default();
    if let Some(x) = integer(v, "conquest") {
        g.conquest_percentage = x as i16;
    }
    if let Some(x) = integer(v, "territory") {
        g.territory_percentage = x as i16;
    }
    if let Some(x) = integer(v, "kills") {
        g.team_kills = x as i16;
    }
    if let Some(x) = integer(v, "flags") {
        g.flags = x as i16;
    }
    if let Some(x) = integer(v, "artifacts") {
        g.artifacts = x as i16;
    }
    if let Some(x) = v.get("teamMoney").and_then(Value::as_f64) {
        g.team_money = x as f32;
    }
    if let Some(x) = v.get("gameLengthSeconds").and_then(Value::as_f64) {
        g.game_length_seconds = x as f32;
    }
    g
}

fn map_gen(v: &Value) -> MapGenFact {
    MapGenFact {
        kind: text(v, "type").unwrap_or_default(),
        seed: integer(v, "seed").map(|x| x as i32),
        map_size: integer(v, "mapSize").map(|x| x as i32),
        player_sector_mineable_asteroids: integer(v, "playerSectorMineableAsteroids")
            .map(|x| x as i32),
        player_sector_special_asteroids: integer(v, "playerSectorSpecialAsteroids")
            .map(|x| x as i32),
        player_sector_asteroids: integer(v, "playerSectorAsteroids").map(|x| x as i32),
        player_sector_treasures: integer(v, "playerSectorTreasures").map(|x| x as i32),
        neutral_sector_mineable_asteroids: integer(v, "neutralSectorMineableAsteroids")
            .map(|x| x as i32),
        neutral_sector_special_asteroids: integer(v, "neutralSectorSpecialAsteroids")
            .map(|x| x as i32),
        neutral_sector_asteroids: integer(v, "neutralSectorAsteroids").map(|x| x as i32),
        neutral_sector_treasures: integer(v, "neutralSectorTreasures").map(|x| x as i32),
        he3_density: v.get("he3Density").and_then(Value::as_f64),
        artifacts_game: v.get("artifactsGame").and_then(Value::as_bool),
    }
}

fn map_rotation(v: &Value) -> MapRotation {
    MapRotation {
        mode: match text(v, "mode").as_deref() {
            Some("random") => MapMode::Random,
            _ => MapMode::Cycle,
        },
        mode_text: text(v, "mode").unwrap_or_default(),
        seed: integer(v, "seed").map(|x| x as i32),
        entries: v["entries"]
            .as_array()
            .map(|a| {
                a.iter()
                    .map(|e| MapEntry {
                        map: text(e, "map"),
                        map_gen: e.get("mapGen").map(map_gen),
                    })
                    .collect()
            })
            .unwrap_or_default(),
    }
}

fn goal_rotation(v: &Value) -> GoalRotation {
    GoalRotation {
        mode: match text(v, "mode").as_deref() {
            Some("random") => MapMode::Random,
            _ => MapMode::Cycle,
        },
        mode_text: text(v, "mode").unwrap_or_default(),
        entries: v["entries"]
            .as_array()
            .map(|a| {
                a.iter()
                    .map(|e| GoalEntry {
                        name: text(e, "name").unwrap_or_default(),
                        goals: goals(&e["goals"]),
                    })
                    .collect()
            })
            .unwrap_or_default(),
    }
}

fn game_config(
    node: &Value,
    script: &Value,
    core: &StaticCore,
    auto_next: AutoNextMatch,
) -> RotationConfig {
    let mut legal = core
        .civilizations
        .rows()
        .iter()
        .map(|c| c.civilization_id)
        .filter(|id| *id >= 0 && *id < 300)
        .collect::<Vec<_>>();
    // `LegalLobbyCivs` orders by civilization id (`Server.TeamCiv.cs:58-62`).
    legal.sort_unstable();
    RotationConfig {
        name: text(node, "name").unwrap_or_default(),
        teams: integer(node, "teams").unwrap_or(2) as usize,
        side_names: node["sideNames"]
            .as_array()
            .map(|a| {
                a.iter()
                    .filter_map(|v| v.as_str().map(str::to_owned))
                    .collect()
            })
            .unwrap_or_default(),
        civ_ids: node["civIds"]
            .as_array()
            .map(|a| a.iter().map(|v| v.as_i64().unwrap_or(-1) as i16).collect())
            .unwrap_or_default(),
        legal_civs: legal,
        civ_seed: integer(node, "civSeed").map(|x| x as i32),
        civ_rotation: match text(node, "civRotation").as_deref() {
            Some("alternate") => CivRotation::Alternate,
            _ => CivRotation::Off,
        },
        civ_rotation_text: text(node, "civRotation").unwrap_or_else(|| "off".into()),
        home_swap: match text(node, "homeSwap").as_deref() {
            Some("on") => HomeSwap::On,
            Some("alternate") => HomeSwap::Alternate,
            _ => HomeSwap::Off,
        },
        home_swap_text: text(node, "homeSwap").unwrap_or_else(|| "off".into()),
        map: text(node, "map"),
        map_gen: node.get("mapGen").map(map_gen),
        map_rotation: script.get("mapRotation").map(map_rotation),
        goal_rotation: script.get("goalRotation").map(goal_rotation),
        goals: node.get("goals").map(goals).unwrap_or_default(),
        auto_restart: flag(node, "autoRestart", false),
        restart_countdown_seconds: node.get("restartCountdownSeconds").and_then(Value::as_f64),
        auto_next_match: auto_next,
        initial_miners_per_team: integer(node, "initialMinersPerTeam").unwrap_or(1).max(0) as usize,
        debug_mode: false,
        match_cap_seconds: Some(
            node.get("matchCapSeconds")
                .and_then(Value::as_f64)
                .or_else(|| script.get("matchCapSeconds").and_then(Value::as_f64))
                .unwrap_or(3600.),
        ),
        showcase_preset: script.get("goalRotation").is_some()
            || text(script, "techMode").as_deref() == Some("research")
            || flag(script, "skirmishPreset", false),
        allow_empty_teams: flag(node, "allowEmptyTeams", true),
    }
}

/// One game's live mission state.
struct Game {
    cfg: RotationConfig,
    rotation: Rotation,
    world: SuccessorWorld,
    selection: Selection,
    matchup: Value,
    stage: i32,
    owner: Option<i16>,
    sides: Vec<SideState>,
    schedule: RestartSchedule,
}

#[derive(Clone)]
struct SideState {
    civ: i16,
    id: i16,
    leader: Option<i16>,
    name: String,
    ready: bool,
}

#[derive(Clone)]
struct ShipFact {
    peer: u32,
    ship_id: i16,
    side: Option<i16>,
    station: Option<i16>,
    /// The mission's slot; `-1` while the old world object is retired.
    mission: i32,
    ready: Option<bool>,
}

fn art_root() -> Result<PathBuf> {
    std::env::var("ALLEGIANCE_ARTWORK_PATH")
        .map(PathBuf::from)
        .map_err(|_| "ALLEGIANCE_ARTWORK_PATH is not set".to_string())
        .and_then(|p| {
            if p.is_dir() {
                Ok(p)
            } else {
                Err(format!("{} is not a directory", p.display()))
            }
        })
}

fn load_map_for(art: &Path, label: &str) -> Result<MissionMap> {
    let map = load_map(&art.join(label)).map_err(|e| e.message)?;
    if std::env::var("RS_ROTATION_TRACE").as_deref() == Ok("1") {
        eprintln!(
            "map {} clusters={} warps={} stations={} asteroids={}",
            label,
            map.clusters.len(),
            map.warps.len(),
            map.stations.len(),
            map.asteroids.len()
        );
    }
    Ok(map)
}

fn build_world(
    builder: &mut WorldBuilder,
    core: &StaticCore,
    art: &Path,
    selection: &Selection,
    cfg: &RotationConfig,
) -> Result<SuccessorWorld> {
    let generated = match selection.map_entry {
        Some(index) => cfg
            .map_rotation
            .as_ref()
            .and_then(|r| r.entries.get(index))
            .is_some_and(|e| e.map_gen.is_some()),
        None => cfg.map_gen.is_some(),
    };
    let map = if generated {
        None
    } else {
        Some(load_map_for(art, &selection.map_label)?)
    };
    builder
        .build(core, map.as_ref(), selection, cfg)
        .map_err(|e| e.message)
}

fn matchup_value(selection: &Selection, world: &SuccessorWorld, match_number: i64) -> Value {
    json!({
        "civSeed": selection.civ_seed,
        "goals": selection.goal_description,
        "homes": home_description(selection, world),
        "map": selection.receipt,
        "mapName": selection.map_label,
        "match": match_number,
    })
}

/// `HomeAssignments.Describe` + `MatchCivilizations.Describe` (`home0=` etc.):
/// the selection's configured description plus the successor world's per-side
/// home cluster lists.
fn home_description(selection: &Selection, world: &SuccessorWorld) -> String {
    let mut text = selection.home_description.clone();
    for side in &world.sides {
        let mut clusters: Vec<i16> = Vec::new();
        for sector in &world.digest.sectors {
            for (_, station_side, _) in &sector.stations {
                if *station_side == side.id && !clusters.contains(&sector.cluster) {
                    clusters.push(sector.cluster);
                }
            }
        }
        clusters.sort_unstable();
        let list = clusters
            .iter()
            .map(i16::to_string)
            .collect::<Vec<_>>()
            .join(",");
        text.push_str(&format!(" home{}={}", side.id, list));
    }
    text.push_str(&selection.civ_description);
    text
}

/// Re-derive the side/home state from a successor world.
fn sides_of(world: &SuccessorWorld, selection: &Selection, cfg: &RotationConfig) -> Vec<SideState> {
    world
        .sides
        .iter()
        .map(|side| SideState {
            civ: selection
                .civ_ids
                .get(side.id as usize)
                .copied()
                .unwrap_or(-1),
            id: side.id,
            leader: None,
            name: cfg
                .side_names
                .get(side.id as usize)
                .cloned()
                .unwrap_or_default(),
            ready: false,
        })
        .collect()
}

fn sorted(node: &Value) -> Value {
    match node {
        Value::Object(map) => {
            let mut keys: Vec<&String> = map.keys().collect();
            keys.sort();
            let mut out = Map::new();
            for key in keys {
                out.insert(key.clone(), sorted(&map[key]));
            }
            Value::Object(out)
        }
        Value::Array(items) => Value::Array(items.iter().map(sorted).collect()),
        other => other.clone(),
    }
}

fn json_text(value: &Value) -> String {
    serde_json::to_string_pretty(&sorted(value)).expect("JSON serializes") + "\n"
}

fn hex(bytes: &[u8]) -> String {
    let mut out = String::with_capacity(bytes.len() * 2);
    for byte in bytes {
        use std::fmt::Write as _;
        let _ = write!(out, "{byte:02x}");
    }
    out
}

fn fmid(message: &[u8]) -> u16 {
    u16::from_le_bytes([message[2], message[3]])
}

fn packet_rows(packets: &[RotationPacket], filter: Option<&Vec<i64>>) -> Vec<Value> {
    let mut rows = Vec::new();
    for packet in packets {
        let mut messages = Vec::new();
        for message in &packet.messages {
            let id = i64::from(fmid(message));
            if filter.is_some_and(|f| !f.contains(&id)) {
                continue;
            }
            messages.push(json!({"fmid": id, "hex": hex(message)}));
        }
        if messages.is_empty() {
            continue;
        }
        rows.push(json!({"messages": messages, "recipient": packet.recipient}));
    }
    rows
}

pub fn run(script: &Value) -> Result<String> {
    let art = art_root()?;
    let core = load_core(&art.join("PCore001.igc")).map_err(|e| e.message)?;
    let auto_next = AutoNextMatch {
        enabled: script["autoNextMatch"]["enabled"].as_bool().unwrap_or(true),
        intermission_seconds: script["autoNextMatch"]["intermissionSeconds"]
            .as_f64()
            .unwrap_or(30.),
    };
    let games_json = script["games"].as_array().ok_or("games must be an array")?;
    let configs: Vec<RotationConfig> = games_json
        .iter()
        .map(|node| game_config(node, script, &core, auto_next))
        .collect();
    // Validation runs before any world build, exactly as the C# config check.
    for cfg in &configs {
        if let Err(e) = cfg.validate() {
            if script.get("expectError").and_then(Value::as_bool) == Some(true) {
                return Ok(json_text(&json!({"error": e.message()})));
            }
            return Err(e.message());
        }
    }
    let mut games: Vec<Game> = Vec::new();
    let mut builder = WorldBuilder::new(script["serverSeed"].as_i64().unwrap_or(0) as i32);
    let mut skill_match = 0i64;
    for cfg in configs {
        let mut rotation = Rotation::new(cfg.clone());
        let selection = rotation.advance_match().map_err(|e| e.message())?;
        skill_match += 1;
        let world = build_world(&mut builder, &core, &art, &selection, &cfg)?;
        let matchup = matchup_value(&selection, &world, skill_match);
        let sides = sides_of(&world, &selection, &cfg);
        games.push(Game {
            cfg,
            rotation,
            world,
            selection,
            matchup,
            stage: 0,
            owner: None,
            sides,
            schedule: RestartSchedule::new(),
        });
    }
    // The booted missions' owner side is the first side that got a player; the
    // C# boot leaves owner NA until the first join, so start from the initial.
    let initial = &script["initial"];
    games[0].owner = initial["owner"].as_i64().map(|x| x as i16);
    if let Some(sides) = initial["sides"].as_array() {
        for (k, side) in sides.iter().enumerate() {
            games[0].sides[k].leader = side["leaderShipId"].as_i64().map(|x| x as i16);
        }
    }
    // Ship facts frozen from the C#-measured initial state.
    let mut ships: Vec<ShipFact> = initial["ships"]
        .as_array()
        .ok_or("initial.ships must be an array")?
        .iter()
        .map(|s| ShipFact {
            peer: s["peer"].as_u64().unwrap_or(0) as u32,
            ship_id: s["shipId"].as_i64().unwrap_or(0) as i16,
            side: s["sideId"].as_i64().map(|x| x as i16),
            station: s["stationId"].as_i64().map(|x| x as i16),
            mission: s["mission"].as_i64().unwrap_or(0) as i32,
            ready: s["ready"].as_bool(),
        })
        .collect();
    let mut alloc = initial["alloc"].as_i64().unwrap_or(8096) as i32;
    let mut retired = initial["retired"].as_i64().unwrap_or(0) as u32;
    let mut pending = 0usize;
    let mut sim_now = 0.0f64;
    let mut latches_planted = Latches::default();
    for entry in script["latches"].as_array().into_iter().flatten() {
        let recipient = entry["recipient"].as_u64().unwrap_or(0) as u32;
        let ship = entry["ship"].as_i64().unwrap_or(0) as i16;
        latches_planted.teammate_export.push((recipient, ship));
        latches_planted.player_info.push((recipient, ship));
        latches_planted.detected.push(ship);
        latches_planted.cross_status.push((0, ship));
        latches_planted.loadout.push(ship);
    }
    let mut latches = latches_planted.clone();
    let mut migration: Option<Migration> = None;
    let mut pending_sweep: Option<Retirement> = None;
    let mut pending_retire = 0u32;
    let filter = script["packetIds"]
        .as_array()
        .map(|a| a.iter().filter_map(Value::as_i64).collect::<Vec<_>>());

    let mut rows = Vec::new();
    let mut packets: Vec<RotationPacket> = Vec::new();
    for (step, action) in script["steps"]
        .as_array()
        .ok_or("steps must be an array")?
        .iter()
        .enumerate()
    {
        packets.clear();
        let op = action["op"].as_str().ok_or("step op")?;
        if let Some(now_ms) = action["nowMs"].as_i64() {
            sim_now = now_ms as f64 / 1000.0;
        }
        match op {
            "gameover" => {
                let game = action["game"].as_i64().unwrap_or(0) as usize;
                if game != 0 {
                    return Err("the oracle rotates game 0 only".into());
                }
                // The GAME_OVER stage broadcast (`RotateMissionAfterGameOver`'s
                // first act, `Server.Lobby.cs:694`) reaches the old peers.
                let audience: Vec<u32> = ships
                    .iter()
                    .filter(|s| s.mission == 0)
                    .map(|s| s.peer)
                    .collect();
                for peer in &audience {
                    packets.push(RotationPacket::single(
                        *peer,
                        allegiance_server::rules::rotation::migrate::mission_stage(3),
                    ));
                }
                let previous_sides = games[0].sides.clone();
                let previous_owner = games[0].owner;
                let previous_ships: Vec<ShipFact> =
                    ships.iter().filter(|s| s.mission == 0).cloned().collect();
                skill_match += 1;
                let selection = games[0].rotation.advance_match().map_err(|e| e.message())?;
                let world = build_world(&mut builder, &core, &art, &selection, &games[0].cfg)?;
                games[0].matchup = matchup_value(&selection, &world, skill_match);
                games[0].stage = 0;
                games[0].sides = sides_of(&world, &selection, &games[0].cfg);
                // A fresh mission has no owner until the first re-seat, and the
                // old world object is retired (ships not yet migrated belong to
                // it, so their mission index is -1).
                games[0].owner = None;
                for ship in ships.iter_mut().filter(|s| s.mission == 0) {
                    ship.mission = -1;
                }
                games[0].world = world.clone();
                games[0].selection = selection.clone();
                // Arm BEFORE migrating (`Server.Lobby.cs:778-795`).
                let restart_cfg = AutoRestartConfig {
                    auto_restart: games[0].cfg.auto_restart,
                    restart_countdown_seconds: games[0].cfg.restart_countdown_seconds,
                    auto_next_match: games[0].cfg.auto_next_match,
                    allow_empty_teams: games[0].cfg.allow_empty_teams,
                };
                games[0].schedule = RestartSchedule::new();
                games[0].schedule.arm(&restart_cfg, sim_now);
                let countdown = games[0].schedule.countdown_target(&restart_cfg);
                let seats: Vec<PeerSeat> = previous_ships
                    .iter()
                    .map(|s| PeerSeat {
                        conn: s.peer,
                        ship_id: s.ship_id,
                        side_id: s.side.filter(|id| *id >= 0),
                        ready: s.ready,
                        request_name: None,
                        name: String::new(),
                        mission: 0,
                    })
                    .collect();
                let keep: Vec<i16> = ships
                    .iter()
                    .filter(|s| s.mission > 0)
                    .map(|s| s.ship_id)
                    .collect();
                let retired_ids: Vec<i16> = previous_ships.iter().map(|s| s.ship_id).collect();
                migration = Some(Migration::new(MigrationInput {
                    seats,
                    old_mission: 0,
                    old_sides: previous_sides.iter().map(|s| (s.id, s.leader)).collect(),
                    old_owner_side: previous_owner,
                    fresh_sides: world
                        .sides
                        .iter()
                        .map(|s| allegiance_server::rules::rotation::migrate::FreshSide {
                            id: s.id,
                            home_station: s.home_station,
                        })
                        .collect(),
                    next_ship_id: alloc,
                    live_ids: keep.clone(),
                    initial_miners: games[0].cfg.initial_miners_per_team * games[0].cfg.teams,
                    auto_next_match: games[0].cfg.auto_next_match.enabled,
                    timed_auto_seat: false,
                    batch: 8,
                    countdown_target: countdown,
                    now: sim_now,
                }));
                let mut m = migration.take().expect("migration");
                // A large migration's first batch belongs to the NEXT tick; a
                // small one completes inside the rotation call (`:910-947`).
                let outcome = if m.completes_synchronously() {
                    let outcome = m.drain_to_completion(1024);
                    apply_migration(&mut games[0], &mut ships, &mut alloc, &outcome);
                    outcome
                } else {
                    // Only the initial-miner ids are consumed this tick.
                    alloc = m.next_ship_id();
                    Default::default()
                };
                pending = usize::from(!m.finished());
                if m.finished() {
                    // `FinishPendingRotation` retires the old mission.
                    retired += 1;
                    migration = None;
                } else {
                    pending_retire = 1;
                    migration = Some(m);
                }
                packets.extend(outcome.packets.iter().cloned());
                // World retirement: the P884b ship caches run in the rotation
                // call, the P807 recipient sweep in the first migration batch.
                let retirement = Retirement {
                    keep,
                    retired: retired_ids,
                    migrant_conns: audience,
                    latches: latches.clone(),
                };
                latches = retirement.apply_ship_caches();
                if migration.is_none() {
                    latches = Retirement {
                        latches: latches.clone(),
                        ..retirement
                    }
                    .apply_migration_sweep();
                } else {
                    pending_sweep = Some(Retirement {
                        latches: latches.clone(),
                        ..retirement
                    });
                }
            }
            "drain" => {
                // The C# driver calls `DrainPendingRotation` in a bounded loop
                // until the queue is empty, so one step can finish every phase.
                let limit = action["batches"].as_i64().unwrap_or(64).max(0) as usize;
                if let Some(m) = &mut migration {
                    for _ in 0..limit {
                        if m.finished() {
                            break;
                        }
                        let outcome = m.drain();
                        apply_migration(&mut games[0], &mut ships, &mut alloc, &outcome);
                        packets.extend(outcome.packets.iter().cloned());
                    }
                    if m.finished() {
                        migration = None;
                        if pending_retire == 1 {
                            retired += 1;
                            pending_retire = 0;
                        }
                    }
                    pending = usize::from(migration.is_some());
                }
                if migration.is_none()
                    && let Some(sweep) = pending_sweep.take()
                {
                    latches = sweep.apply_migration_sweep();
                }
            }
            "advance" => {
                let restart_cfg = AutoRestartConfig {
                    auto_restart: games[0].cfg.auto_restart,
                    restart_countdown_seconds: games[0].cfg.restart_countdown_seconds,
                    auto_next_match: games[0].cfg.auto_next_match,
                    allow_empty_teams: games[0].cfg.allow_empty_teams,
                };
                let mut sides: Vec<SideReady> = games[0]
                    .sides
                    .iter()
                    .map(|s| SideReady {
                        id: s.id,
                        ready: s.ready,
                    })
                    .collect();
                let peers: Vec<u32> = ships
                    .iter()
                    .filter(|s| s.mission == 0)
                    .map(|s| s.peer)
                    .collect();
                let stage_not_started = games[0].stage == 0;
                let (event, emitted) = games[0].schedule.advance(
                    &restart_cfg,
                    sim_now,
                    stage_not_started,
                    &mut sides,
                    &peers,
                );
                for side in &sides {
                    if let Some(state) = games[0].sides.iter_mut().find(|s| s.id == side.id) {
                        state.ready = side.ready;
                    }
                }
                // `AdvanceAutoRestarts` marks every connected peer ready
                // (`Server.Lobby.cs:2223-2224`), entry or not.
                for ship in ships.iter_mut().filter(|s| s.mission == 0) {
                    ship.ready = Some(true);
                }
                packets.extend(emitted);
                if let allegiance_server::rules::rotation::restart::AutoRestartEvent::Start {
                    target_seconds,
                } = event
                {
                    games[0].stage = 1;
                    games[0].sides = games[0].sides.clone();
                    let target = target_seconds as f64;
                    games[0].schedule = RestartSchedule::new();
                    // `StartCountdownAt` stores the target; the schedule's
                    // deadline field is reused as the start-countdown slot by
                    // the state row (`startCountdown`).
                    games[0].schedule.arm_start_countdown(target);
                }
            }
            "snapshot" => {}
            other => return Err(format!("unknown op {other}")),
        }
        pending = if migration.is_some() {
            pending.max(1)
        } else {
            0
        };
        rows.push(json!({
            "op": op,
            "packets": packet_rows(&packets, filter.as_ref()),
            "state": state_value(
                &games[0], &ships, alloc, retired, pending, sim_now, &latches, &latches_planted
            ),
            "step": step,
        }));
    }
    Ok(json_text(&Value::Array(rows)))
}

/// Apply a migration walk to the live roster: the migrants' fresh ships, the
/// owner and the allocator.
fn apply_migration(
    game: &mut Game,
    ships: &mut [ShipFact],
    alloc: &mut i32,
    outcome: &allegiance_server::rules::rotation::migrate::MigrationOutcome,
) {
    for peer in &outcome.prepared {
        if let Some(ship) = ships
            .iter_mut()
            .find(|s| s.peer == peer.conn && s.mission <= 0)
        {
            ship.mission = 0;
            ship.ship_id = peer.new_ship_id;
            ship.side = Some(peer.side_id);
            ship.station = game
                .world
                .sides
                .iter()
                .find(|s| s.id == peer.side_id)
                .and_then(|s| s.home_station)
                .or(ship.station);
            ship.ready = peer.ready;
        }
    }
    for conn in &outcome.reseated {
        if let Some(peer) = outcome.prepared.iter().find(|p| p.conn == *conn)
            && let Some(side) = game.sides.iter_mut().find(|s| s.id == peer.side_id)
            && side.leader.is_none()
        {
            side.leader = Some(peer.new_ship_id);
        }
    }
    for (k, ready) in outcome.side_ready.iter().enumerate() {
        if let Some(side) = game.sides.get_mut(k) {
            side.ready = *ready;
        }
    }
    game.owner = outcome.owner_side;
    *alloc = outcome.next_ship_id;
}

#[allow(clippy::too_many_arguments)] // one proof-only row builder
fn state_value(
    game: &Game,
    ships: &[ShipFact],
    alloc: i32,
    retired: u32,
    pending: usize,
    sim_now: f64,
    latches: &Latches,
    planted: &Latches,
) -> Value {
    let homes: Vec<Vec<i16>> = game
        .world
        .sides
        .iter()
        .map(|side| {
            let mut clusters: Vec<i16> = Vec::new();
            for sector in &game.world.digest.sectors {
                for (_, station_side, _) in &sector.stations {
                    if *station_side == side.id && !clusters.contains(&sector.cluster) {
                        clusters.push(sector.cluster);
                    }
                }
            }
            clusters.sort_unstable();
            clusters
        })
        .collect();
    let goals = &game.selection.goals;
    let ship_rows: Vec<Value> = ships
        .iter()
        .map(|s| {
            json!({
                "mission": s.mission,
                "peer": s.peer,
                "ready": s.ready,
                "shipId": s.ship_id,
                "sideId": s.side.unwrap_or(-2),
                "stationId": s.station.unwrap_or(-1),
            })
        })
        .collect();
    let sides: Vec<Value> = game
        .sides
        .iter()
        .map(|s| {
            json!({
                "civId": s.civ,
                "id": s.id,
                "leaderShipId": s.leader,
                "name": s.name,
                "ready": s.ready,
            })
        })
        .collect();
    // The C# driver walks the PLANTED keys in their script order and names each
    // surviving collection, so the rows follow that order.
    let mut latch_rows = Vec::new();
    for &(recipient, ship) in &planted.teammate_export {
        if latches.teammate_export.contains(&(recipient, ship)) {
            latch_rows.push(format!("teammateExport:{recipient}:{ship}"));
        }
        if latches.player_info.contains(&(recipient, ship)) {
            latch_rows.push(format!("playerInfo:{recipient}:{ship}"));
        }
        if latches.detected.contains(&ship) {
            latch_rows.push(format!("detected:{ship}"));
        }
        if latches.cross_status.iter().any(|(_, s)| *s == ship) {
            latch_rows.push(format!("crossStatus:{ship}"));
        }
        if latches.loadout.contains(&ship) {
            latch_rows.push(format!("loadout:{ship}"));
        }
    }
    let auto_restart: Vec<Value> = game
        .schedule
        .deadline()
        .into_iter()
        .map(|deadline| json!({"deadline": bits(deadline), "mission": 0}))
        .collect();
    let start_countdown: Vec<Value> = game
        .schedule
        .start_countdown_target()
        .into_iter()
        .map(|target| json!({"deadline": bits(target), "mission": 0}))
        .collect();
    json!({
        "alloc": alloc,
        "autoRestart": auto_restart,
        "goals": {
            "artifacts": goals.artifacts,
            "conquest": goals.conquest_percentage,
            "flags": goals.flags,
            "gameLengthSeconds": f32_bits(goals.game_length_seconds),
            "kills": goals.team_kills,
            "territory": goals.territory_percentage,
            "teamMoney": f32_bits(goals.team_money),
        },
        "homes": homes,
        "latches": latch_rows,
        "matchup": game.matchup,
        "owner": game.owner,
        "pending": pending,
        "retired": retired,
        "ships": ship_rows,
        "sideReady": game.sides.iter().map(|s| s.ready).collect::<Vec<bool>>(),
        "sides": sides,
        "simNow": bits(sim_now),
        "stage": game.stage,
        "startCountdown": start_countdown,
        "worldLines": game.world.digest.sectors.iter().map(|s| s.line()).collect::<Vec<String>>(),
        "worldSha": game.world.digest.sha256,
    })
}
