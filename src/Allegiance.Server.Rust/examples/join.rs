//! RS-H53 proof driver for `session::join`.
//!
//! `diff <script.json>` replays an authored action script through the Rust
//! join plane and prints the canonical per-recipient dump the independent C#
//! oracle produces from the unchanged server (`Server.TestProcessDatagram` +
//! `AdvanceSideSelection` on a booted mission, captured through the server's
//! own `_testSendCapture` seam).
//!
//! `bench <n>` measures seat + launch-burst cost and allocations with a
//! counting global allocator (report only).
//!
//! ```sh
//! cargo run --locked --example join -- diff script.json
//! cargo run --locked --example join -- bench 200
//! ```

use allegiance_server::service::identity::bind::{Config as BindConfig, IdentityConfig};
use allegiance_server::session::join::engine::{Config, JoinSession, Mission};
use allegiance_server::session::join::world::{self, World};
use allegiance_server::session::logon::admission::{self, MapRecord, Request};
use allegiance_server::session::logon::guard::Limits;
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
        Some("bench") => bench(args.get(1).and_then(|v| v.parse().ok()).unwrap_or(200)),
        _ => {
            eprintln!("usage: diff <script> | bench <n>");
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
    if let Some(value) = node.get("pingIntervalMs").and_then(Value::as_i64) {
        config.logon.ping_interval_ms = value;
    }
    config.logon.require_file_list = node["requireFileList"].as_bool().unwrap_or(false);
    config.logon.expected_file_list_crc = node["expectedFileListCrc"]
        .as_i64()
        .map(|value| value as i32);
    config.logon.minimum_client_version = optional_text(&node["minimumClientVersion"])?;
    config.logon.always_refuse_duplicate_logons = node["alwaysRefuseDuplicateLogons"]
        .as_bool()
        .unwrap_or(false);
    if let Some(reserved) = node.get("reservedCallsigns").and_then(Value::as_array) {
        for name in reserved {
            config.logon.reserved_callsigns.push(text(name)?);
        }
    }
    if let Some(value) = node.get("reackRetryMs").and_then(Value::as_u64) {
        config.logon.reack_retry_seconds = value as f64 / 1000.0;
    }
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
            allow_defections: mission["allowDefections"].as_bool().unwrap_or(false),
            invited: mission["invited"]
                .as_array()
                .map(|names| {
                    names
                        .iter()
                        .filter_map(|name| name.as_str().map(str::to_owned))
                        .collect()
                })
                .unwrap_or_default(),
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

fn state_row(session: &JoinSession) -> Value {
    let snapshot = session.snapshot();
    let pending: Vec<Value> = snapshot
        .pending
        .iter()
        .map(|pending| {
            json!({
                "connectMs": pending.connect_ms,
                "joinSeq": pending.join_seq,
                "peer": pending.peer,
                "requestedSide": pending.requested_side,
                "shipId": pending.ship_id,
            })
        })
        .collect();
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
    json!({
        "cookie": snapshot.cookie,
        "missionOwnerSideId": snapshot.mission_owner_side,
        "pending": pending,
        "ships": ships,
        "sides": sides,
        "stage": snapshot.stage,
    })
}

fn diff(path: &str) -> Result<(), String> {
    let raw = std::fs::read_to_string(path).map_err(|error| error.to_string())?;
    let root: Value = serde_json::from_str(&raw).map_err(|error| error.to_string())?;
    let base = std::path::Path::new(path)
        .parent()
        .unwrap_or_else(|| std::path::Path::new("."));
    let world_path = root
        .get("world")
        .and_then(Value::as_str)
        .map(str::to_owned)
        .or_else(|| std::env::var("RS_JOIN_WORLD").ok())
        .ok_or("script has no world fixture (set \"world\" or RS_JOIN_WORLD)")?;
    let world_file = if std::path::Path::new(&world_path).is_absolute() {
        std::path::PathBuf::from(&world_path)
    } else {
        base.join(&world_path)
    };
    let world_raw = std::fs::read_to_string(&world_file).map_err(|error| error.to_string())?;
    let world_json: Value = serde_json::from_str(&world_raw).map_err(|error| error.to_string())?;
    let world = World::from_json(&world_json)?;
    // The sides' bucket/tech data rides the world fixture; the script's mission
    // view reuses it.
    let config_node = root.get("config").cloned().unwrap_or(Value::Null);
    let config = config_of(&config_node, world)?;
    let mut session = JoinSession::new(config);
    let mut rows = Vec::new();
    let steps = root["steps"].as_array().ok_or("steps array")?;
    for (step, action) in steps.iter().enumerate() {
        let op = text(&action["op"])?;
        let peer = action["peer"].as_u64().unwrap_or(0) as u32;
        let now_ms = action["nowMs"].as_i64().unwrap_or(0);
        let mut packets: Vec<allegiance_server::session::join::Packet> = Vec::new();
        match op.as_str() {
            "join" => session.peer_joined(peer, now_ms),
            "logon" => {
                let request = request_of(action)?;
                packets = session.logon(now_ms, &request).packets;
            }
            "position" => session.position(peer, action["sideId"].as_i64().unwrap_or(0) as i16),
            "advance" => packets = session.advance(now_ms),
            "leave" => packets = session.leave(peer, true),
            "disconnect" => packets = session.leave(peer, false),
            "snapshot" => {}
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

fn bench(iterations: usize) -> Result<(), String> {
    let world_path = std::env::var("RS_JOIN_WORLD")
        .map_err(|_| "bench needs RS_JOIN_WORLD=<world.json>".to_string())?;
    let world_raw = std::fs::read_to_string(&world_path).map_err(|error| error.to_string())?;
    let world_json: Value = serde_json::from_str(&world_raw).map_err(|error| error.to_string())?;
    let world = World::from_json(&world_json)?;
    let mission = Mission {
        cookie: 1,
        over: false,
        password: String::new(),
        stage: 2,
        sides: world.sides.clone(),
        squad_game: false,
        max_players_per_team: 200,
        max_team_imbalance: 0x7ffe,
        lock_sides: false,
        require_invitation: false,
        allow_defections: false,
        invited: Vec::new(),
    };
    let mut config = Config {
        world: world.clone(),
        missions: vec![mission],
        maps: Vec::new(),
        logon: admission::Config::default(),
        side_select_auto_seat_seconds: 0.0,
        quick_play_balance: false,
    };
    config.logon.reserved_ship_ids = world.npcs.iter().map(|npc| npc.id).collect();
    let session = JoinSession::new(config);
    let mut seat = |session: &mut JoinSession, peer: u32| {
        session.peer_joined(peer, 0);
        let request = Request {
            peer,
            character_name: Some(format!("Pilot{peer}")),
            dw_cookie: u32::MAX,
            fedsrv_ver: admission::MSG_VER,
            crc_file_list: -1,
            time: 100,
            ..Request::default()
        };
        let _ = session.logon(0, &request);
        // Alternate sides explicitly to avoid same-side money-sync traffic.
        session.position(peer, (peer as i16) % 2);
        let start = Instant::now();
        let packets = session.advance(0);
        (start.elapsed().as_secs_f64(), packets.len())
    };
    for seated in [1usize, 100] {
        let mut fresh = JoinSession::new(session.config().clone());
        for peer in 1..=seated as u32 {
            seat(&mut fresh, peer);
        }
        let peer = seated as u32 + 1;
        fresh.peer_joined(peer, 0);
        let request = Request {
            peer,
            character_name: Some(format!("Pilot{peer}")),
            dw_cookie: u32::MAX,
            fedsrv_ver: admission::MSG_VER,
            crc_file_list: -1,
            time: 100,
            ..Request::default()
        };
        let _ = fresh.logon(0, &request);
        fresh.position(peer, (peer as i16) % 2);
        let allocs = ALLOCS.load(Ordering::Relaxed);
        let bytes = BYTES.load(Ordering::Relaxed);
        let start = Instant::now();
        let packets = fresh.advance(0);
        let elapsed = start.elapsed().as_secs_f64();
        let allocs = ALLOCS.load(Ordering::Relaxed) - allocs;
        let bytes = BYTES.load(Ordering::Relaxed) - bytes;
        println!(
            "{}",
            serde_json::to_string_pretty(&json!({
                "seatedBefore": seated,
                "burstMicroseconds": elapsed * 1e6,
                "packets": packets.len(),
                "allocations": allocs,
                "allocatedBytes": bytes,
                "iterations": iterations,
            }))
            .unwrap()
        );
    }
    // Steady state: with the drain queue empty, a tick must allocate nothing.
    // `Vec::new()` is the whole result, so the counting allocator sees no
    // allocation and the launch burst path stays out of the per-tick budget.
    let mut steady = JoinSession::new(session.config().clone());
    for peer in 1..=100u32 {
        seat(&mut steady, peer);
    }
    let _ = steady.advance(0);
    let allocs = ALLOCS.load(Ordering::Relaxed);
    let bytes = BYTES.load(Ordering::Relaxed);
    let steady_ticks = 1_000usize;
    let mut steady_packets = 0usize;
    for _ in 0..steady_ticks {
        steady_packets += steady.advance(0).len();
    }
    let steady_allocs = ALLOCS.load(Ordering::Relaxed) - allocs;
    let steady_bytes = BYTES.load(Ordering::Relaxed) - bytes;
    println!(
        "{}",
        serde_json::to_string_pretty(&json!({
            "steadyTicks": steady_ticks,
            "steadyPackets": steady_packets,
            "steadyAllocations": steady_allocs,
            "steadyAllocatedBytes": steady_bytes,
        }))
        .unwrap()
    );
    let _ = &mut seat;
    Ok(())
}
