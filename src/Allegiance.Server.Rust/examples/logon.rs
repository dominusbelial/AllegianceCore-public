//! RS-H34 proof driver for `session::logon`.
//!
//! `diff <script.json>` replays an authored action script through the Rust
//! admission engine and prints the canonical observation dump the independent
//! C# oracle produces from the unchanged server (`Server.Dispatch.cs` LOGONREQ /
//! PING / LOGOFF on a booted instance).
//!
//! `bench <n>` measures logon and ping cost/allocations with a counting global
//! allocator (report only, item 5).
//!
//! ```sh
//! cargo run --locked --example logon -- diff script.json
//! cargo run --locked --example logon -- bench 2000
//! ```

use allegiance_server::service::identity::bind::{Config as BindConfig, IdentityConfig};
use allegiance_server::session::logon::admission::{
    self, Config, MapRecord, Mission, OBSERVED_FRAME_IDS, Request, Session, Side,
};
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
        Some("bench") => bench(args.get(1).and_then(|v| v.parse().ok()).unwrap_or(2000)),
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
        Some(value) => decode_hex(&value).map(Some),
    }
}

fn decode_hex(value: &str) -> Result<Vec<u8>, String> {
    if !value.len().is_multiple_of(2) {
        return Err("odd hex length".into());
    }
    let mut out = Vec::with_capacity(value.len() / 2);
    let bytes = value.as_bytes();
    let mut index = 0;
    while index < bytes.len() {
        let high = (bytes[index] as char).to_digit(16).ok_or("bad hex")?;
        let low = (bytes[index + 1] as char).to_digit(16).ok_or("bad hex")?;
        out.push((high * 16 + low) as u8);
        index += 2;
    }
    Ok(out)
}

fn to_hex(bytes: &[u8]) -> String {
    bytes.iter().map(|byte| format!("{byte:02x}")).collect()
}

fn config_of(node: &Value) -> Result<Config, String> {
    let mut config = Config::default();
    if let Some(maps) = node.get("maps").and_then(Value::as_array) {
        for map in maps {
            config.maps.push(MapRecord {
                file_name: text(&map["file"])?,
                friendly_name: text(&map["friendly"])?,
                teams: map["teams"].as_i64().unwrap_or(0) as i32,
            });
        }
    }
    if let Some(missions) = node.get("missions").and_then(Value::as_array) {
        for mission in missions {
            let mut sides = Vec::new();
            for side in mission
                .get("sides")
                .and_then(Value::as_array)
                .into_iter()
                .flatten()
            {
                let bits: Vec<u32> = side["rgba"]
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
                sides.push(Side {
                    id: side["id"].as_i64().unwrap_or(0) as i16,
                    civ_id: side["civId"].as_i64().unwrap_or(0) as i16,
                    name: text(&side["name"])?,
                    color_bits: rgba,
                });
            }
            config.missions.push(Mission {
                cookie: mission["cookie"].as_u64().unwrap_or(0) as u32,
                over: mission["over"].as_bool().unwrap_or(false),
                password: optional_text(&mission["password"])?.unwrap_or_default(),
                sides,
                squad_game: mission["squadGame"].as_bool().unwrap_or(false),
            });
        }
    }
    if let Some(identity) = node.get("identity").filter(|value| !value.is_null()) {
        config.identity = BindConfig {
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
        config.limits = Limits {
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
        config.ping_interval_ms = value;
    }
    config.require_file_list = node["requireFileList"].as_bool().unwrap_or(false);
    config.expected_file_list_crc = node["expectedFileListCrc"]
        .as_i64()
        .map(|value| value as i32);
    config.minimum_client_version = optional_text(&node["minimumClientVersion"])?;
    config.always_refuse_duplicate_logons = node["alwaysRefuseDuplicateLogons"]
        .as_bool()
        .unwrap_or(false);
    if let Some(reserved) = node.get("reservedCallsigns").and_then(Value::as_array) {
        for name in reserved {
            config.reserved_callsigns.push(text(name)?);
        }
    }
    if let Some(value) = node.get("reackRetryMs").and_then(Value::as_u64) {
        config.reack_retry_seconds = value as f64 / 1000.0;
    }
    if let Some(ids) = node.get("reservedShipIds").and_then(Value::as_array) {
        for id in ids {
            config
                .reserved_ship_ids
                .push(id.as_i64().unwrap_or(0) as i16);
        }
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

fn frame_rows(frames: &[Vec<u8>]) -> Vec<Value> {
    let mut rows = Vec::new();
    for packet in frames {
        let Ok(unpacked) = allegiance_server::wire::frame::Frame::unpack(packet) else {
            continue;
        };
        let Some(header) = unpacked.header(0) else {
            continue;
        };
        let fmid = header.fmid;
        if !OBSERVED_FRAME_IDS.contains(&fmid) {
            continue;
        }
        rows.push(json!({"fmid": fmid, "hex": to_hex(packet)}));
    }
    rows
}

/// The ACK row is decoded from the emitted packet, exactly as the C# oracle
/// decodes its captured frame: the Latin-1 wire text (not the engine's internal
/// string) is what the client sees.
fn ack_row_from_frames(frames: &[Vec<u8>]) -> Option<Value> {
    use allegiance_server::wire::messages_001_035::LogonAck;
    for packet in frames {
        let Ok(frame) = allegiance_server::wire::frame::Frame::unpack(packet) else {
            continue;
        };
        if frame.header(0).map(|header| header.fmid) != Some(LogonAck::FMID) {
            continue;
        }
        let ack = LogonAck::decode(frame.messages().next()?).ok()?;
        let reason: String = ack
            .char_name_or_failure_reason
            .as_deref()
            .unwrap_or_default()
            .iter()
            .map(|byte| *byte as char)
            .collect();
        return Some(json!({
            "cookie": ack.cookie,
            "fRetry": ack.f_retry,
            "reason": reason,
            "shipId": ack.ship_id,
            "timeServer": ack.time_server,
            "validated": ack.f_validated,
        }));
    }
    None
}

fn state_row(session: &Session, peer: u32, now_ms: i64) -> Value {
    let snapshot = session.snapshot(peer, now_ms);
    let pending = match snapshot.pending {
        Some(pending) => json!({
            "connectMs": pending.connect_ms,
            "joinSeq": pending.join_seq,
            "lastReackMs": pending.last_reack_ms,
            "missionCookie": pending.mission_cookie,
            "reackDeadlineMs": pending.reack_deadline_ms,
            "shipId": pending.ship_id,
        }),
        None => Value::Null,
    };
    let seated = match snapshot.seated {
        Some(seat) => json!({
            "account": seat.account,
            "missionCookie": seat.mission_cookie,
            "name": seat.name,
            "shipId": seat.ship_id,
            "sideId": seat.side_id,
        }),
        None => Value::Null,
    };
    json!({
        "guard": {
            "addressFailures": snapshot.guard_address_failures,
            "connectionFailures": snapshot.guard_connection_failures,
            "lockedUntilMs": (snapshot.guard_locked_until * 1000.0).round() as i64,
            "lockouts": snapshot.guard_lockouts,
        },
        "identityAccount": snapshot.identity_account,
        "pending": pending,
        "seated": seated,
        "standaloneId": snapshot.standalone_id,
    })
}

fn diff(path: &str) -> Result<(), String> {
    let raw = std::fs::read_to_string(path).map_err(|error| error.to_string())?;
    let root: Value = serde_json::from_str(&raw).map_err(|error| error.to_string())?;
    let config = config_of(&root["config"])?;
    let mut session = Session::new(config);
    let mut rows = Vec::new();
    let steps = root["steps"].as_array().ok_or("steps array")?;
    for (step, action) in steps.iter().enumerate() {
        let op = text(&action["op"])?;
        let peer = action["peer"].as_u64().unwrap_or(0) as u32;
        let now_ms = action["nowMs"].as_i64().unwrap_or(0);
        let mut frames: Vec<Vec<u8>> = Vec::new();
        let mut ping = Value::Null;
        match op.as_str() {
            "join" => session.peer_joined(peer, now_ms),
            "logon" => {
                let request = request_of(action)?;
                let outcome = session.logon(now_ms, &request);
                frames = outcome.frames;
            }
            "ping" => {
                if let Some(sleep) = action["sleepMs"].as_u64().filter(|ms| *ms > 0) {
                    std::thread::sleep(std::time::Duration::from_millis(sleep));
                }
                let outcome = session.ping(
                    now_ms,
                    peer,
                    action["timeClient"].as_u64().unwrap_or(0) as u32,
                    action["fmg"].as_i64().unwrap_or(0) as i32,
                );
                frames = outcome.frames;
                ping = json!({
                    "answered": outcome.answered,
                    "answeredCount": session.ping_throttle().answered(),
                    "throttledCount": session.ping_throttle().throttled(),
                });
            }
            "seat" => {
                session.seat(
                    peer,
                    action["cookie"].as_u64().unwrap_or(0) as u32,
                    action["sideId"].as_i64().unwrap_or(0) as i16,
                );
            }
            "leave" => {
                frames = session.leave(peer, true);
            }
            "disconnect" => {
                frames = session.leave(peer, false);
            }
            "snapshot" => {}
            other => return Err(format!("unknown op {other}")),
        }
        rows.push(json!({
            "ack": ack_row_from_frames(&frames),
            "frames": frame_rows(&frames),
            "op": op,
            "ping": ping,
            "state": state_row(&session, peer, now_ms),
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
    let config = Config {
        missions: vec![Mission {
            cookie: 7,
            over: false,
            password: String::new(),
            sides: vec![
                Side {
                    id: 0,
                    civ_id: 1,
                    name: "Alpha".into(),
                    color_bits: [0x3f000000, 0x3f000000, 0x3f000000, 0x3f800000],
                },
                Side {
                    id: 1,
                    civ_id: 3,
                    name: "Bravo".into(),
                    color_bits: [0x3f000000, 0x3f000000, 0x3f000000, 0x3f800000],
                },
            ],
            squad_game: false,
        }],
        maps: vec![MapRecord {
            file_name: "XXV_simple.igc".into(),
            friendly_name: "Simple".into(),
            teams: 2,
        }],
        ..Config::default()
    };
    let mut session = Session::new(config);
    let request = Request {
        peer: 1,
        character_name: Some("BenchPilot".into()),
        dw_cookie: u32::MAX,
        fedsrv_ver: admission::MSG_VER,
        crc_file_list: -1,
        time: 100,
        ..Request::default()
    };
    // Warm up.
    let mut logon_time = 0.0;
    let mut logon_allocs = 0usize;
    let mut logon_bytes = 0usize;
    let mut ping_time = 0.0;
    let mut ping_allocs = 0usize;
    let mut ping_bytes = 0usize;
    let mut frames = 0usize;
    for _ in 0..iterations {
        let mut fresh = Session::new(session.config().clone());
        let allocs = ALLOCS.load(Ordering::Relaxed);
        let bytes = BYTES.load(Ordering::Relaxed);
        let start = Instant::now();
        let outcome = fresh.logon(0, &request);
        logon_time += start.elapsed().as_secs_f64();
        logon_allocs += ALLOCS.load(Ordering::Relaxed) - allocs;
        logon_bytes += BYTES.load(Ordering::Relaxed) - bytes;
        frames += outcome.frames.len();
    }
    // The steady-state ping path on a warm session (alternating answer/drop).
    let mut now = 0i64;
    for index in 0..iterations {
        now = if index % 2 == 0 { now + 1000 } else { now };
        let allocs = ALLOCS.load(Ordering::Relaxed);
        let bytes = BYTES.load(Ordering::Relaxed);
        let start = Instant::now();
        let _ = session.ping(now, 1, index as u32, 0);
        ping_time += start.elapsed().as_secs_f64();
        ping_allocs += ALLOCS.load(Ordering::Relaxed) - allocs;
        ping_bytes += BYTES.load(Ordering::Relaxed) - bytes;
    }
    println!(
        "{}",
        serde_json::to_string_pretty(&json!({
            "iterations": iterations,
            "logon": {
                "allocationsPerCall": logon_allocs as f64 / iterations as f64,
                "bytesPerCall": logon_bytes as f64 / iterations as f64,
                "framesPerCall": frames as f64 / iterations as f64,
                "microsecondsPerCall": logon_time * 1e6 / iterations as f64,
            },
            "ping": {
                "allocationsPerCall": ping_allocs as f64 / iterations as f64,
                "bytesPerCall": ping_bytes as f64 / iterations as f64,
                "microsecondsPerCall": ping_time * 1e6 / iterations as f64,
            },
        }))
        .unwrap()
    );
    Ok(())
}
