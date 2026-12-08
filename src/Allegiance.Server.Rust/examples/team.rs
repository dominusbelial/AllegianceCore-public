//! RS-H54 proof driver for `session::team`.
//!
//! `diff <script.json>` replays an authored action script through the Rust team
//! plane and prints the canonical per-recipient dump the independent C# oracle
//! produces from the unchanged server (the production datagram handler on a
//! booted mission, captured through the server's own `_testSendCapture` seam).
//!
//! `bench <script.json>` measures the mission-parameter and membership-event
//! cost with a counting global allocator (report only).
//!
//! ```sh
//! cargo run --locked --example team -- diff script.json
//! ```

use allegiance_server::service::identity::bind::{Config as BindConfig, IdentityConfig};
use allegiance_server::session::join::engine::{Config, JoinSession, Mission};
use allegiance_server::session::join::world::{self, World};
use allegiance_server::session::logon::admission::{self, MapRecord, Request};
use allegiance_server::session::logon::guard::Limits;
use allegiance_server::session::team::{ParamsChange, SquadClaim, TeamSession};
use serde_json::{Map, Value, json};
use std::alloc::{GlobalAlloc, Layout, System};
use std::sync::atomic::{AtomicUsize, Ordering};
use std::time::Instant;

struct Counting;

static ALLOCS: AtomicUsize = AtomicUsize::new(0);
static BYTES: AtomicUsize = AtomicUsize::new(0);

unsafe impl GlobalAlloc for Counting {
    unsafe fn alloc(&self, layout: Layout) -> *mut u8 {
        ALLOCS.fetch_add(1, Ordering::Relaxed);
        BYTES.fetch_add(layout.size(), Ordering::Relaxed);
        unsafe { System.alloc(layout) }
    }
    unsafe fn dealloc(&self, ptr: *mut u8, layout: Layout) {
        unsafe { System.dealloc(ptr, layout) }
    }
}

#[global_allocator]
static GLOBAL: Counting = Counting;

fn main() {
    let args: Vec<String> = std::env::args().skip(1).collect();
    let result = match args.first().map(String::as_str) {
        Some("diff") => diff(&args[1]),
        Some("bench") => bench(&args[1]),
        _ => {
            eprintln!("usage: diff <script> | bench <script>");
            std::process::exit(2);
        }
    };
    if let Err(error) = result {
        eprintln!("driver error: {error}");
        std::process::exit(1);
    }
}

fn text(node: &Value) -> Result<String, String> {
    node.as_str()
        .map(str::to_owned)
        .ok_or_else(|| format!("expected string, got {node}"))
}

fn optional_text(node: &Value) -> Result<Option<String>, String> {
    match node {
        Value::Null => Ok(None),
        Value::String(value) => Ok(Some(value.clone())),
        other => Err(format!("expected string or null, got {other}")),
    }
}

fn optional_hex(node: &Value) -> Result<Option<Vec<u8>>, String> {
    match optional_text(node)? {
        None => Ok(None),
        Some(value) => world::hex(&Value::String(value)).map(Some),
    }
}

/// The script's join-plane configuration (same as the RS-H53 driver).
fn config_of(node: &Value, world: World) -> Result<Config, String> {
    let mut logon = admission::Config::default();
    if let Some(maps) = node.get("maps").and_then(Value::as_array) {
        for map in maps {
            logon.maps.push(MapRecord {
                file_name: text(&map["file"])?,
                friendly_name: text(&map["friendly"])?,
                teams: map["teams"].as_i64().unwrap_or(0) as i32,
            });
        }
    }
    let mut config = Config {
        world,
        missions: Vec::new(),
        maps: logon.maps.clone(),
        logon,
        side_select_auto_seat_seconds: node["sideSelectAutoSeatSeconds"].as_f64().unwrap_or(0.0),
        quick_play_balance: node["quickPlayBalance"].as_bool().unwrap_or(false),
    };
    if let Some(identity) = node.get("identity").filter(|value| !value.is_null()) {
        config.logon.identity = BindConfig {
            identity: Some(IdentityConfig {
                issuer: text(&identity["issuer"])?,
                public_key_file: text(&identity["publicKeyFile"])?,
                audience: text(&identity["audience"])?,
                allow_anonymous: identity["allowAnonymous"].as_bool().unwrap_or(true),
            }),
            enrollment_file: optional_text(&identity["enrollmentFile"])?.unwrap_or_default(),
        };
    }
    if let Some(limits) = node.get("limits") {
        config.logon.limits = Limits {
            enabled: limits["enabled"].as_bool().unwrap_or(true),
            max_failures_per_connection: limits["maxFailuresPerConnection"].as_u64().unwrap_or(3)
                as u32,
            failures_per_window: limits["failuresPerWindow"].as_u64().unwrap_or(5) as u32,
            window_seconds: limits["windowSeconds"].as_f64().unwrap_or(60.0),
            base_lockout_seconds: limits["baseLockoutSeconds"].as_f64().unwrap_or(15.0),
            max_lockout_seconds: limits["maxLockoutSeconds"].as_f64().unwrap_or(300.0),
            max_tracked_addresses: limits["maxTrackedAddresses"].as_u64().unwrap_or(4096) as usize,
        };
    }
    config.logon.require_file_list = node["requireFileList"].as_bool().unwrap_or(false);
    config.logon.expected_file_list_crc = node["expectedFileListCrc"]
        .as_i64()
        .map(|value| value as i32);
    config.logon.minimum_client_version = optional_text(&node["minimumClientVersion"])?;
    if let Some(ids) = node.get("reservedShipIds").and_then(Value::as_array) {
        for id in ids {
            config
                .logon
                .reserved_ship_ids
                .push(id.as_i64().unwrap_or(0) as i16);
        }
    }
    if let Some(mission) = node.get("mission").filter(|value| !value.is_null()) {
        config.missions.push(Mission {
            cookie: mission["cookie"].as_u64().unwrap_or(1) as u32,
            over: mission["over"].as_bool().unwrap_or(false),
            password: optional_text(&mission["password"])?.unwrap_or_default(),
            stage: mission["stage"].as_i64().unwrap_or(0) as i32,
            sides: config.world.sides.clone(),
            squad_game: mission["squadGame"].as_bool().unwrap_or(false),
            max_players_per_team: mission["maxPlayersPerTeam"].as_i64().unwrap_or(100) as i32,
            max_team_imbalance: mission["maxTeamImbalance"].as_i64().unwrap_or(0x7ffe) as i32,
            lock_sides: mission["lockSides"].as_bool().unwrap_or(false),
            require_invitation: mission["requireInvitation"].as_bool().unwrap_or(false),
            allow_defections: mission["allowDefections"].as_bool().unwrap_or(true),
            invited: Vec::new(),
        });
    }
    Ok(config)
}

fn request_of(node: &Value) -> Result<Request, String> {
    Ok(Request {
        peer: node["peer"].as_u64().unwrap_or(0) as u32,
        character_name: optional_text(&node["name"])?,
        zone_ticket: optional_hex(&node["ticket"])?,
        mission_password: optional_text(&node["password"])?,
        crc_file_list: node["crcFileList"].as_i64().unwrap_or(0) as i32,
        client_version: optional_text(&node["clientVersion"])?,
        time: node["time"].as_u64().unwrap_or(0) as u32,
        dw_cookie: node["cookie"].as_u64().unwrap_or(u32::MAX as u64) as u32,
        fedsrv_ver: node["version"]
            .as_u64()
            .unwrap_or(admission::MSG_VER as u64) as u16,
    })
}

fn canonical(value: &Value) -> Value {
    match value {
        Value::Object(map) => {
            let mut sorted = Map::new();
            for (key, item) in map {
                sorted.insert(key.clone(), canonical(item));
            }
            Value::Object(sorted)
        }
        Value::Array(items) => Value::Array(items.iter().map(canonical).collect()),
        other => other.clone(),
    }
}

fn packet_rows(packets: &[allegiance_server::session::join::Packet]) -> Vec<Value> {
    packets
        .iter()
        .map(|packet| {
            let messages: Vec<Value> = packet
                .messages
                .iter()
                .map(|message| {
                    let fmid = u16::from_le_bytes([message[2], message[3]]);
                    json!({"fmid": fmid, "hex": world::to_hex(message)})
                })
                .collect();
            json!({"messages": messages, "recipient": packet.recipient})
        })
        .collect()
}

fn state_row(session: &mut TeamSession) -> Value {
    let snapshot = session.snapshot();
    let ships: Vec<Value> = snapshot
        .seats
        .iter()
        .map(|seat| {
            json!({
                "money": seat.money,
                "name": seat.name,
                "peer": seat.peer,
                "position": seat.position_bits,
                "score": {
                    "deaths": seat.score.deaths,
                    "ejections": seat.score.ejections,
                    "kills": seat.score.kills,
                    "rank": seat.score.rank,
                },
                "sectorId": seat.sector_id,
                "shipId": seat.ship_id,
                "sideId": seat.side_id,
                "stationId": seat.station_id,
                "hullId": seat.hull_id,
                "wingId": seat.wing_id,
            })
        })
        .collect();
    let sides: Vec<Value> = snapshot
        .sides
        .iter()
        .map(|side| {
            json!({
                "active": side.active,
                "forceReady": side.force_ready,
                "id": side.id,
                "leaderShipId": side.leader_ship_id,
                "ready": side.ready,
                "squadId": side.squad_id,
            })
        })
        .collect();
    let marks = session.lobby_marks();
    json!({
        "cookie": snapshot.cookie,
        "lobbyMarks": marks,
        "missionOwnerSideId": snapshot.mission_owner_side,
        "pending": [],
        "ships": ships,
        "sides": sides,
        "stage": snapshot.stage,
    })
}

/// Script bit names → `MissionParamsMsg` bit indices.
fn bit_index(name: &str) -> Option<u32> {
    Some(match name {
        "allowEmptyTeams" => 4,
        "allowDefections" => 13,
        "lockLobby" => 15,
        "lockSides" => 16,
        "lockTeamSettings" => 17,
        "lockGameOpen" => 18,
        "squadGame" => 21,
        "objectModelCreated" => 29,
        "clubGame" => 31,
        _ => return None,
    })
}

fn params_change(node: &Value) -> Result<ParamsChange, String> {
    let mut change = ParamsChange::default();
    let number = |key: &str| node.get(key).and_then(Value::as_i64);
    change.n_teams = number("nTeams").map(|v| v as i16);
    change.n_max_players_per_team = number("nMaxPlayersPerTeam").map(|v| v as u8);
    change.i_max_imbalance = number("iMaxImbalance").map(|v| v as i16);
    change.i_min_rank = number("iMinRank").map(|v| v as i16);
    change.i_max_rank = number("iMaxRank").map(|v| v as i16);
    change.i_lives = number("iLives").map(|v| v as i16);
    change.conquest = number("conquestPercentage").map(|v| v as i16);
    change.territory = number("territoryPercentage").map(|v| v as i16);
    change.flags = number("flagsCount").map(|v| v as i16);
    change.artifacts = number("artifactsCount").map(|v| v as i16);
    change.team_kills = number("teamKills").map(|v| v as i16);
    if let Some(values) = node.get("rgCivId").and_then(Value::as_array) {
        for (slot, value) in values.iter().enumerate() {
            change
                .rg_civ
                .push((slot, value.as_i64().unwrap_or(-1) as i16));
        }
    }
    if let Some(bits) = node.get("bits").and_then(Value::as_object) {
        for (name, value) in bits {
            let index = bit_index(name).ok_or_else(|| format!("unknown params bit {name}"))?;
            change.bits.push((index, value.as_bool().unwrap_or(false)));
        }
    }
    Ok(change)
}

fn squads_of(node: &Value) -> Vec<SquadClaim> {
    node.as_array()
        .into_iter()
        .flatten()
        .map(|claim| SquadClaim {
            id: text(&claim["id"]).unwrap_or_default(),
            name: text(&claim["name"]).unwrap_or_default(),
            can_lead: claim["canLead"].as_bool().unwrap_or(false),
        })
        .collect()
}

fn load(path: &str) -> Result<(Value, TeamSession), String> {
    let raw = std::fs::read_to_string(path).map_err(|error| error.to_string())?;
    let root: Value = serde_json::from_str(&raw).map_err(|error| error.to_string())?;
    let base = std::path::Path::new(path)
        .parent()
        .unwrap_or_else(|| std::path::Path::new("."));
    let world_path = root
        .get("world")
        .and_then(Value::as_str)
        .ok_or("script has no world fixture")?;
    let world_file = if std::path::Path::new(world_path).is_absolute() {
        std::path::PathBuf::from(world_path)
    } else {
        base.join(world_path)
    };
    let world_raw = std::fs::read_to_string(&world_file).map_err(|error| error.to_string())?;
    let world_json: Value = serde_json::from_str(&world_raw).map_err(|error| error.to_string())?;
    let world = World::from_json(&world_json)?;
    let civ_ids: Vec<i16> = world_json["civIds"]
        .as_array()
        .into_iter()
        .flatten()
        .filter_map(|value| value.as_i64().map(|id| id as i16))
        .collect();
    let config_node = root.get("config").cloned().unwrap_or(Value::Null);
    let config = config_of(&config_node, world)?;
    let mission = config.missions.first().cloned();
    let seat_cap = mission
        .as_ref()
        .map(|mission| mission.max_players_per_team)
        .unwrap_or(100);
    let allow_defections = mission
        .as_ref()
        .map(|mission| mission.allow_defections)
        .unwrap_or(true);
    let lock_team_settings = config_node["lockTeamSettings"].as_bool().unwrap_or(false);
    let join = JoinSession::new(config);
    Ok((
        root,
        TeamSession::new(
            join,
            civ_ids,
            seat_cap,
            allow_defections,
            lock_team_settings,
        ),
    ))
}

fn diff(path: &str) -> Result<(), String> {
    let (root, mut session) = load(path)?;
    let mut rows = Vec::new();
    let steps = root["steps"].as_array().ok_or("steps array")?;
    for (step, action) in steps.iter().enumerate() {
        let op = text(&action["op"])?;
        let peer = action["peer"].as_u64().unwrap_or(0) as u32;
        let now_ms = action["nowMs"].as_i64().unwrap_or(0);
        let mut packets: Vec<allegiance_server::session::join::Packet> = Vec::new();
        match op.as_str() {
            "join" => session.join_mut().peer_joined(peer, now_ms),
            "logon" => {
                let request = request_of(action)?;
                packets = session.join_mut().logon(now_ms, &request).packets;
            }
            "position" => session
                .join_mut()
                .position(peer, action["sideId"].as_i64().unwrap_or(0) as i16),
            "advance" => packets = session.join_mut().advance(now_ms),
            "snapshot" => {}
            "missionparams" => {
                packets = session.mission_params(peer, &params_change(action)?);
            }
            "teaminfo" => {
                packets = session.team_info(
                    peer,
                    action["squadId"].as_i64().unwrap_or(-1) as i32,
                    action["sideId"].as_i64().unwrap_or(0) as i16,
                    &text(&action["name"]).unwrap_or_default(),
                );
            }
            "owner" => {
                if action["bot"].as_bool().unwrap_or(false) {
                    session.authorize_bot(peer);
                    packets = session
                        .set_mission_owner(peer, action["sideId"].as_i64().unwrap_or(0) as i16);
                }
            }
            "autoaccept" => {
                packets = session.auto_accept(peer, action["accept"].as_bool().unwrap_or(true));
            }
            "locksides" => {
                packets = session.lock_sides(peer, action["lock"].as_bool().unwrap_or(true));
            }
            "locklobby" => {
                packets = session.lock_lobby(peer, action["lock"].as_bool().unwrap_or(true));
            }
            "alliance" => {
                packets = session.change_alliance(
                    peer,
                    action["sideId"].as_i64().unwrap_or(-1) as i16,
                    action["sideAlly"].as_i64().unwrap_or(-1) as i16,
                );
            }
            "switch" => {
                packets = session.position(peer, action["sideId"].as_i64().unwrap_or(0) as i16);
            }
            "posack" => {
                let ship_id = match action.get("shipPeer").and_then(Value::as_u64) {
                    Some(ship_peer) => session.ship_id_of(ship_peer as u32).unwrap_or(-1),
                    None => action["shipId"].as_i64().unwrap_or(0) as i16,
                };
                packets = session.position_ack(
                    peer,
                    ship_id,
                    action["sideId"].as_i64().unwrap_or(0) as i16,
                    action["accepted"].as_bool().unwrap_or(true),
                );
            }
            "leave" => {
                session.ensure_adopted();
                packets = session.leave(peer);
            }
            "rank" => session.set_rank(peer, action["rank"].as_i64().unwrap_or(0) as i16),
            "squads" => session.set_identity(peer, squads_of(&action["squads"])),
            other => return Err(format!("unknown op {other}")),
        }
        rows.push(json!({
            "op": op,
            "packets": packet_rows(&packets),
            "peer": peer,
            "state": state_row(&mut session),
            "step": step,
        }));
    }
    println!(
        "{}",
        serde_json::to_string_pretty(&canonical(&Value::Array(rows))).unwrap()
    );
    Ok(())
}

fn bench(path: &str) -> Result<(), String> {
    let (_root, mut session) = load(path)?;
    // Seat four peers through the join plane.
    for peer in 11..15u32 {
        session.join_mut().peer_joined(peer, 0);
        let request = Request {
            peer,
            character_name: Some(format!("Pilot{peer}")),
            dw_cookie: u32::MAX,
            fedsrv_ver: admission::MSG_VER,
            crc_file_list: -1,
            time: 100,
            ..Request::default()
        };
        let _ = session.join_mut().logon(0, &request);
        session
            .join_mut()
            .position(peer, if peer % 2 == 0 { 0 } else { 1 });
    }
    let _ = session.join_mut().advance(0);
    session.ensure_adopted();
    let change = ParamsChange {
        n_max_players_per_team: Some(2),
        i_max_imbalance: Some(1),
        conquest: Some(100),
        ..ParamsChange::default()
    };
    let iterations = 2_000usize;
    let allocs = ALLOCS.load(Ordering::Relaxed);
    let bytes = BYTES.load(Ordering::Relaxed);
    let start = Instant::now();
    let mut emitted = 0usize;
    for _ in 0..iterations {
        emitted += session.mission_params(11, &change).len();
    }
    let elapsed = start.elapsed().as_secs_f64();
    let param_allocs = ALLOCS.load(Ordering::Relaxed) - allocs;
    let param_bytes = BYTES.load(Ordering::Relaxed) - bytes;
    let allocs = ALLOCS.load(Ordering::Relaxed);
    let bytes = BYTES.load(Ordering::Relaxed);
    let start = Instant::now();
    let mut events = 0usize;
    for index in 0..iterations {
        let side = (index % 2) as i16;
        events += session.team_info(11, -1, side, "Renamed").len();
    }
    let elapsed_events = start.elapsed().as_secs_f64();
    let event_allocs = ALLOCS.load(Ordering::Relaxed) - allocs;
    let event_bytes = BYTES.load(Ordering::Relaxed) - bytes;
    // A refused edit (non-owner) is the steady-state hot path: no relay, no
    // allocation.
    let allocs = ALLOCS.load(Ordering::Relaxed);
    let bytes = BYTES.load(Ordering::Relaxed);
    let mut refused = 0usize;
    for _ in 0..iterations {
        refused += session.mission_params(14, &change).len();
    }
    let refusal_allocs = ALLOCS.load(Ordering::Relaxed) - allocs;
    let refusal_bytes = BYTES.load(Ordering::Relaxed) - bytes;
    println!(
        "{}",
        serde_json::to_string_pretty(&json!({
            "iterations": iterations,
            "paramsMicroseconds": elapsed * 1e6 / iterations as f64,
            "paramsPackets": emitted,
            "paramsAllocations": param_allocs,
            "paramsAllocatedBytes": param_bytes,
            "membershipMicroseconds": elapsed_events * 1e6 / iterations as f64,
            "membershipPackets": events,
            "membershipAllocations": event_allocs,
            "membershipAllocatedBytes": event_bytes,
            "refusalPackets": refused,
            "refusalAllocations": refusal_allocs,
            "refusalAllocatedBytes": refusal_bytes,
        }))
        .unwrap()
    );
    Ok(())
}
