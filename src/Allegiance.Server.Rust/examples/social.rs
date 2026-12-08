//! RS-H55 proof driver for `session::social`.
//!
//! `diff <script.json>` replays an authored lobby/social action script through
//! the Rust social plane and prints the canonical per-recipient dump the
//! independent C# oracle produces from the unchanged server (the production
//! datagram handler on a booted mission, captured through the server's own
//! `_testSendCapture` seam).
//!
//! `bench <script.json>` measures the chat fan-out and ballot cost with a
//! counting global allocator (report only).
//!
//! ```sh
//! cargo run --locked --example social -- diff script.json
//! ```

use allegiance_server::service::identity::bind::{Config as BindConfig, IdentityConfig};
use allegiance_server::session::join::engine::{Config, JoinSession, Mission};
use allegiance_server::session::join::world::{self, World};
use allegiance_server::session::logon::admission::{self, MapRecord, Request};
use allegiance_server::session::logon::guard::Limits;
use allegiance_server::session::social::{Chat, Config as SocialConfig, SocialSession};
use allegiance_server::session::team::TeamSession;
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

/// The script's join-plane configuration (same as the RS-H53/RS-H54 driver).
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

fn state_row(session: &SocialSession) -> Value {
    let state = session.state();
    json!({
        "stage": state.stage,
        "lobbyMarks": state.lobby_marks,
        "missionOwnerSideId": state.owner_side,
        "sides": state.sides.iter().map(|side| json!({
            "id": side.id,
            "active": side.active,
            "ready": side.ready,
            "forceReady": side.force_ready,
            "leaderShipId": side.leader_ship_id,
        })).collect::<Vec<_>>(),
        "seats": state.seats.iter().map(|seat| json!({
            "peer": seat.peer,
            "name": seat.name,
            "shipId": seat.ship_id,
            "sideId": seat.side_id,
            "sectorId": seat.sector_id,
            "stationId": seat.station_id,
            "wingId": seat.wing_id,
            "ready": seat.ready,
        })).collect::<Vec<_>>(),
        "budgets": state.budgets.iter().map(|(peer, budget)| json!({
            "peer": peer, "budget": budget,
        })).collect::<Vec<_>>(),
        "ballots": state.ballots.iter().map(|ballot| json!({
            "id": ballot.id,
            "type": ballot.kind,
            "initiatorShipId": ballot.initiator_ship_id,
            "votingSideId": ballot.voting_side_id,
            "excludedSideId": ballot.excluded_side_id,
            "canceled": ballot.canceled,
            "inFavor": ballot.in_favor,
            "opposed": ballot.opposed,
            "abstaining": ballot.abstaining,
            "eligible": ballot.eligible_ships,
            "expirationBits": ballot.expiration_bits,
            "proposal": ballot.proposal,
            "ballotText": ballot.ballot_text,
        })).collect::<Vec<_>>(),
    })
}

fn social_config(node: &Value, world: &Value) -> SocialConfig {
    let mut config = SocialConfig::default();
    let number = |key: &str| node.get(key).and_then(Value::as_i64);
    if let Some(value) = number("chatBudgetMax") {
        config.chat_budget_max = value as i32;
    }
    if let Some(value) = number("chatBudgetCost") {
        config.chat_budget_cost = value as i32;
    }
    if let Some(value) = number("chatBudgetRefillPerTick") {
        config.chat_budget_refill = value as i32;
    }
    if let Some(value) = node.get("autoStart").and_then(Value::as_bool) {
        config.auto_start = value;
    }
    if let Some(value) = number("minPlayersPerTeam") {
        config.min_players_per_team = value as i32;
    }
    if let Some(value) = number("maxPlayersPerTeam") {
        config.max_players_per_team = value as i32;
    }
    if let Some(value) = number("maxTeamImbalance") {
        config.max_team_imbalance = value as i32;
    }
    if let Some(value) = node.get("allowEmptyTeams").and_then(Value::as_bool) {
        config.allow_empty_teams = value;
    }
    if let Some(value) = number("minimumPlayersPerTeam") {
        config.minimum_players_per_team = value as i32;
    }
    if let Some(value) = node.get("startCountdownSeconds").and_then(Value::as_f64) {
        config.start_countdown_seconds = value;
    }
    config.lock_team_settings = node
        .get("lockTeamSettings")
        .and_then(Value::as_bool)
        .unwrap_or(false);
    config.npc_ships = world["npcs"].as_array().map(|npcs| npcs.len()).unwrap_or(0);
    if let Some(accounts) = node.get("moderatorAccounts").and_then(Value::as_array) {
        for account in accounts {
            if let Some(value) = account.as_str() {
                config.moderator_accounts.push(value.to_owned());
            }
        }
    }
    config
}

fn load(path: &str) -> Result<(Value, SocialSession), String> {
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
    let team = TeamSession::new(
        JoinSession::new(config),
        civ_ids,
        seat_cap,
        allow_defections,
        lock_team_settings,
    );
    let social = social_config(&config_node, &world_json);
    Ok((root, SocialSession::new(team, social)))
}

fn chat_of(action: &Value) -> Chat {
    Chat {
        target: action["target"].as_i64().unwrap_or(0) as i32,
        recipient: action["recipient"].as_i64().unwrap_or(-1) as i16,
        message: action["message"].as_str().unwrap_or_default().to_owned(),
        voice_over: action["voiceOver"].as_i64().unwrap_or(-1) as i16,
        command_id: action["commandId"].as_i64().unwrap_or(-1) as i16,
        object_model: action["objectModel"].as_bool().unwrap_or(false),
        oid_target: action["oidTarget"].as_i64().unwrap_or(-1) as i16,
        ot_target: action["otTarget"].as_i64().unwrap_or(-1) as i16,
    }
}

fn diff(path: &str) -> Result<(), String> {
    let (root, mut session) = load(path)?;
    let mut rows = Vec::new();
    let steps = root["steps"].as_array().ok_or("steps array")?;
    for (step, action) in steps.iter().enumerate() {
        let op = text(&action["op"])?;
        let peer = action["peer"].as_u64().unwrap_or(0) as u32;
        let now_ms = action["nowMs"].as_i64().unwrap_or(0);
        session.set_now(now_ms as f64 / 1000.0);
        let mut packets: Vec<allegiance_server::session::join::Packet> = Vec::new();
        match op.as_str() {
            "join" => session.team_mut().join_mut().peer_joined(peer, now_ms),
            "logon" => {
                let request = request_of(action)?;
                packets = session
                    .team_mut()
                    .join_mut()
                    .logon(now_ms, &request)
                    .packets;
            }
            "position" => session
                .team_mut()
                .join_mut()
                .position(peer, action["sideId"].as_i64().unwrap_or(0) as i16),
            "advance" => packets = session.team_mut().join_mut().advance(now_ms),
            "snapshot" => {}
            "stage" => session.set_stage(action["stage"].as_i64().unwrap_or(0) as i32),
            "credential" => session.set_credential(peer, &text(&action["cdKey"])?),
            "autoaccept" => {
                packets = session.auto_accept(peer, action["accept"].as_bool().unwrap_or(true));
            }
            "switch" => {
                packets = session.switch_side(peer, action["sideId"].as_i64().unwrap_or(0) as i16);
            }
            "chat" => packets = session.chat(peer, &chat_of(action)),
            "vote" => {
                packets = session.vote(
                    peer,
                    action["ballotId"].as_u64().unwrap_or(0) as u32,
                    action["agree"].as_bool().unwrap_or(true),
                );
            }
            "ready" => {
                packets = session.player_ready(peer, action["ready"].as_bool().unwrap_or(true));
            }
            "forceready" => {
                packets = session.force_team_ready(
                    peer,
                    action["sideId"].as_i64().unwrap_or(0) as i16,
                    action["force"].as_bool().unwrap_or(true),
                );
            }
            "start" => packets = session.start_game(peer),
            "quit" => {
                let ship_id = match action.get("shipPeer").and_then(Value::as_u64) {
                    Some(ship_peer) => session
                        .state()
                        .seats
                        .iter()
                        .find(|seat| seat.peer == ship_peer as u32)
                        .map(|seat| seat.ship_id)
                        .unwrap_or(-1),
                    None => action["shipId"].as_i64().unwrap_or(0) as i16,
                };
                packets = session.quit_mission(
                    peer,
                    ship_id,
                    action["reason"].as_i64().unwrap_or(0) as i32,
                    action["message"].as_str().unwrap_or_default(),
                );
            }
            "command" => {
                let ship_id = session
                    .state()
                    .seats
                    .iter()
                    .find(|seat| seat.peer == action["shipPeer"].as_u64().unwrap_or(0) as u32)
                    .map(|seat| seat.ship_id)
                    .unwrap_or(-1);
                session.set_accepted_command(
                    ship_id,
                    action["cid"].as_i64().unwrap_or(-1) as i16,
                    action["objectType"].as_i64().unwrap_or(-1) as i16,
                    action["objectId"].as_i64().unwrap_or(-1) as i16,
                );
            }
            "sweep" => packets = session.relay_sweep(),
            "tick" => packets = session.tick(now_ms as f64 / 1000.0),
            other => return Err(format!("unknown op {other}")),
        }
        rows.push(json!({
            "op": op,
            "packets": packet_rows(&packets),
            "peer": peer,
            "state": state_row(&session),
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
    let (root, mut session) = load(path)?;
    let players = root["players"].as_u64().unwrap_or(1) as u32;
    for index in 0..players {
        let peer = 100 + index;
        session.team_mut().join_mut().peer_joined(peer, 0);
        let request = Request {
            peer,
            character_name: Some(format!("Pilot{peer}")),
            dw_cookie: u32::MAX,
            fedsrv_ver: admission::MSG_VER,
            crc_file_list: -1,
            time: 100,
            ..Request::default()
        };
        let _ = session.team_mut().join_mut().logon(0, &request);
        session
            .team_mut()
            .join_mut()
            .position(peer, (index % 2) as i16);
    }
    let _ = session.team_mut().join_mut().advance(0);
    session.set_now(0.0);
    let chat = Chat {
        target: 0,
        message: "hello team".to_owned(),
        ..Chat::default()
    };
    let self_ship = session
        .state()
        .seats
        .iter()
        .find(|seat| seat.peer == 100)
        .map(|seat| seat.ship_id)
        .unwrap_or(-1);
    let whisper = Chat {
        target: 6,
        recipient: self_ship,
        message: "psst".to_owned(),
        ..Chat::default()
    };
    let iterations = 2_000usize;
    let allocs = ALLOCS.load(Ordering::Relaxed);
    let bytes = BYTES.load(Ordering::Relaxed);
    let start = Instant::now();
    let mut sent = 0usize;
    for _ in 0..iterations {
        sent += session.chat(100, &chat).len();
    }
    let fan_out = start.elapsed().as_secs_f64();
    let fan_allocs = ALLOCS.load(Ordering::Relaxed) - allocs;
    let fan_bytes = BYTES.load(Ordering::Relaxed) - bytes;

    let allocs = ALLOCS.load(Ordering::Relaxed);
    let bytes = BYTES.load(Ordering::Relaxed);
    let start = Instant::now();
    let mut whispers = 0usize;
    for _ in 0..iterations {
        whispers += session.chat(100, &whisper).len();
    }
    let whisper_time = start.elapsed().as_secs_f64();
    let whisper_allocs = ALLOCS.load(Ordering::Relaxed) - allocs;
    let whisper_bytes = BYTES.load(Ordering::Relaxed) - bytes;

    // Ballot: create (#resign via the chat command), one opposing vote when a
    // second voter exists (a tie is defeated — no side effect), resolve on the
    // expiry tick.
    let proposal = "#resign";
    let ballot_chat = Chat {
        target: 5,
        message: proposal.to_owned(),
        ..Chat::default()
    };
    let allocs = ALLOCS.load(Ordering::Relaxed);
    let bytes = BYTES.load(Ordering::Relaxed);
    let start = Instant::now();
    let mut ballots = 0usize;
    for index in 0..iterations {
        session.set_now(0.0);
        ballots += session.chat(100, &ballot_chat).len();
        if players > 1 {
            ballots += session.vote(101, index as u32, false).len();
        }
        // Resolve on the expiry tick (> 30 s), so each iteration creates,
        // tallies and resolves one ballot.
        ballots += session.tick(35.0).len();
    }
    let ballot_time = start.elapsed().as_secs_f64();
    let ballot_allocs = ALLOCS.load(Ordering::Relaxed) - allocs;
    let ballot_bytes = BYTES.load(Ordering::Relaxed) - bytes;

    // The dropped-chat steady state: an exhausted budget allocates nothing.
    session.set_now(0.0);
    let max = root["config"]["chatBudgetMax"].as_i64().unwrap_or(1000);
    let cost = root["config"]["chatBudgetCost"]
        .as_i64()
        .unwrap_or(20)
        .max(1);
    let exhaust = (max / cost + 2) as usize;
    for _ in 0..exhaust {
        let _ = session.chat(100, &chat);
    }
    let allocs = ALLOCS.load(Ordering::Relaxed);
    let bytes = BYTES.load(Ordering::Relaxed);
    let start = Instant::now();
    let mut dropped = 0usize;
    for _ in 0..iterations {
        dropped += session.chat(100, &chat).len();
    }
    let dropped_time = start.elapsed().as_secs_f64();
    let dropped_allocs = ALLOCS.load(Ordering::Relaxed) - allocs;
    let dropped_bytes = BYTES.load(Ordering::Relaxed) - bytes;

    println!(
        "{}",
        serde_json::to_string_pretty(&json!({
            "players": players,
            "iterations": iterations,
            "fanOutPackets": sent,
            "fanOutMicroseconds": fan_out * 1e6 / iterations as f64,
            "fanOutAllocations": fan_allocs,
            "fanOutAllocatedBytes": fan_bytes,
            "whisperPackets": whispers,
            "whisperMicroseconds": whisper_time * 1e6 / iterations as f64,
            "whisperAllocations": whisper_allocs,
            "whisperAllocatedBytes": whisper_bytes,
            "ballotPackets": ballots,
            "ballotMicroseconds": ballot_time * 1e6 / iterations as f64,
            "ballotAllocations": ballot_allocs,
            "ballotAllocatedBytes": ballot_bytes,
            "droppedPackets": dropped,
            "droppedMicroseconds": dropped_time * 1e6 / iterations as f64,
            "droppedAllocations": dropped_allocs,
            "droppedAllocatedBytes": dropped_bytes,
        }))
        .unwrap()
    );
    Ok(())
}
