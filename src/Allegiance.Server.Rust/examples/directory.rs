//! RS-H32 proof driver for `service::directory`.
//!
//! `discovery|client|latch <script.json>` replay authored action scripts against
//! the Rust module and print the canonical observation dump the independent C#
//! oracle produces from the unchanged production components. `serve` hosts the
//! real UDP responder the unchanged C# client discovery code probes. `bench`
//! measures the reply cost. Test/IO proof only: no production backend.
//!
//! ```sh
//! cargo run --locked --example directory -- discovery script.json
//! cargo run --locked --example directory -- client script.json
//! cargo run --locked --example directory -- latch script.json
//! cargo run --locked --example directory -- serve 0 6073 5
//! cargo run --locked --example directory -- bench 200000
//! ```

use allegiance_server::service::directory::client::{
    Client, GameParams, HttpTransport, MissionListing, Payload, Response, Settings, Transport,
    TransportError, write_register_body,
};
use allegiance_server::service::directory::discovery::{Engine, HostLink, Server, Snapshot};
use allegiance_server::service::directory::latch::Latch;
use serde_json::{Map, Value, json};
use std::collections::VecDeque;
use std::io::{BufRead, Write};
use std::net::UdpSocket;
use std::time::{Duration, Instant};

fn main() {
    let args: Vec<String> = std::env::args().skip(1).collect();
    let result = match args.first().map(String::as_str) {
        Some("discovery") => discovery(&args[1]),
        Some("client") => client(&args[1]),
        Some("latch") => latch(&args[1]),
        Some("serve") => serve(&args),
        Some("live") => live(&args, false),
        Some("live-expiry") => live(&args, true),
        Some("bench") => bench(&args),
        Some("bench-body") => bench_body(&args),
        _ => {
            eprintln!(
                "usage: discovery|client|latch <script> | serve <port> <gamePort> <secs> | bench <n>"
            );
            std::process::exit(2);
        }
    };
    if let Err(error) = result {
        eprintln!("driver error: {error}");
        std::process::exit(1);
    }
}

fn read_script(path: &str) -> Result<Value, String> {
    let text = std::fs::read_to_string(path).map_err(|error| error.to_string())?;
    serde_json::from_str(&text).map_err(|error| error.to_string())
}

fn hex_encode(bytes: &[u8]) -> String {
    const HEX: &[u8; 16] = b"0123456789abcdef";
    let mut out = String::with_capacity(bytes.len() * 2);
    for &byte in bytes {
        out.push(HEX[(byte >> 4) as usize] as char);
        out.push(HEX[(byte & 0xF) as usize] as char);
    }
    out
}

fn hex_decode(text: &str) -> Result<Vec<u8>, String> {
    if !text.len().is_multiple_of(2) {
        return Err("odd hex length".into());
    }
    let mut out = Vec::with_capacity(text.len() / 2);
    let bytes = text.as_bytes();
    for pair in bytes.chunks(2) {
        let high = (pair[0] as char).to_digit(16).ok_or("bad hex")?;
        let low = (pair[1] as char).to_digit(16).ok_or("bad hex")?;
        out.push(((high << 4) | low) as u8);
    }
    Ok(out)
}

fn dump(value: &Value) -> String {
    serde_json::to_string_pretty(value).unwrap_or_default()
}

fn host_link(name: &str) -> HostLink {
    match name {
        "wired" => HostLink::Wired,
        "wireless" => HostLink::Wireless,
        _ => HostLink::Unknown,
    }
}

// ---------------------------------------------------------------------------
// discovery
// ---------------------------------------------------------------------------

fn discovery(path: &str) -> Result<(), String> {
    let root = read_script(path)?;
    let settings = &root["settings"];
    let per_second = settings["rateLimitPerSecond"].as_u64().unwrap_or(20) as usize;
    let bound_port = settings["boundPort"].as_i64().unwrap_or(6074) as i32;
    let now_ms = 1_000_000i64;
    let mut engine = Engine::new(now_ms, bound_port, per_second);

    let mut name = root["snapshot"]["name"].as_str().unwrap_or("").to_owned();
    let mut map = root["snapshot"]["map"].as_str().unwrap_or("").to_owned();
    let mut players = root["snapshot"]["players"].as_i64().unwrap_or(0) as i32;
    let mut max_players = root["snapshot"]["maxPlayers"].as_i64().unwrap_or(0) as i32;
    let mut version = root["snapshot"]["version"]
        .as_str()
        .unwrap_or("")
        .to_owned();
    let mut game_port = root["snapshot"]["gamePort"].as_i64().unwrap_or(0) as i32;
    let mut udp_port = root["snapshot"]["udpPort"].as_i64().map(|port| port as i32);
    let mut link = host_link(root["snapshot"]["hostLink"].as_str().unwrap_or("unknown"));

    let mut out = Vec::with_capacity(512);
    let mut rows = Vec::new();
    for (step, action) in root["actions"]
        .as_array()
        .ok_or("actions")?
        .iter()
        .enumerate()
    {
        let op = action["op"].as_str().unwrap_or("");
        let mut request_hex: Option<String> = None;
        let mut reply_hex: Option<String> = None;
        let mut reply_bytes = 0;
        match op {
            "send" => {
                let data = hex_decode(action["hex"].as_str().ok_or("hex")?)?;
                request_hex = Some(hex_encode(&data));
                out.clear();
                let snapshot = Snapshot {
                    name: &name,
                    map: &map,
                    players,
                    max_players,
                    version: &version,
                    game_port,
                    udp_port,
                    host_link: link,
                };
                // With no sender endpoint known the C# responder advertises the
                // snapshot's link; the script's `hostLink` is that value.
                if let Some(length) = engine.handle(now_ms, &data, &mut out, &snapshot, link) {
                    reply_bytes = length;
                    reply_hex = Some(hex_encode(&out[..length]));
                }
            }
            "window" => {
                let elapsed = action["elapsedMs"].as_i64().ok_or("elapsedMs")?;
                let count = action["count"].as_u64().ok_or("count")? as usize;
                engine.rate.force_window(now_ms, elapsed, count);
            }
            "snapshot" => {
                if let Some(value) = action["name"].as_str() {
                    name = value.to_owned();
                }
                if let Some(value) = action["map"].as_str() {
                    map = value.to_owned();
                }
                if let Some(value) = action["players"].as_i64() {
                    players = value as i32;
                }
                if let Some(value) = action["maxPlayers"].as_i64() {
                    max_players = value as i32;
                }
                if let Some(value) = action["version"].as_str() {
                    version = value.to_owned();
                }
                if let Some(value) = action["gamePort"].as_i64() {
                    game_port = value as i32;
                }
                if let Some(value) = action["udpPort"].as_i64() {
                    udp_port = Some(value as i32);
                }
                if let Some(value) = action["hostLink"].as_str() {
                    link = host_link(value);
                }
            }
            other => return Err(format!("unknown op {other}")),
        }
        rows.push(json!({
            "step": step,
            "op": op,
            "requestHex": request_hex,
            "replyHex": reply_hex,
            "replyBytes": reply_bytes,
            "answered": engine.answered,
            "dropped": engine.dropped,
            "windowCount": engine.rate.in_window(),
        }));
    }
    println!("{}", dump(&Value::Array(rows)));
    Ok(())
}

// ---------------------------------------------------------------------------
// client
// ---------------------------------------------------------------------------

struct Canned {
    status: Option<i32>,
    body: String,
    throw: Option<String>,
    detail: String,
}

#[derive(Default)]
struct ScriptedTransport {
    replies: VecDeque<Canned>,
    sent: Vec<(String, String, String, String)>,
    last_status: Option<i32>,
}

impl Transport for ScriptedTransport {
    fn post_json(&mut self, path: &str, body: &[u8]) -> Result<Response, TransportError> {
        self.sent.push((
            "POST".to_owned(),
            path.to_owned(),
            "application/json; charset=utf-8".to_owned(),
            hex_encode(body),
        ));
        self.next_reply()
    }

    fn delete(&mut self, path: &str) -> Result<Response, TransportError> {
        self.sent.push((
            "DELETE".to_owned(),
            path.to_owned(),
            String::new(),
            String::new(),
        ));
        self.next_reply()
    }
}

impl ScriptedTransport {
    fn next_reply(&mut self) -> Result<Response, TransportError> {
        let canned = self
            .replies
            .pop_front()
            .ok_or_else(|| TransportError::Network("no scripted reply".to_owned()))?;
        self.last_status = canned.status;
        match canned.throw.as_deref() {
            Some("network") => Err(TransportError::Network(canned.detail)),
            Some("timeout") => Err(TransportError::Timeout(canned.detail)),
            _ => Ok(Response {
                status: canned.status.unwrap_or(0),
                body: canned.body.into_bytes(),
            }),
        }
    }
}

fn game_from(value: &Value) -> GameParams {
    let mut game = GameParams::default();
    let get_bool = |key: &str, fallback: bool| value[key].as_bool().unwrap_or(fallback);
    let get_i64 = |key: &str, fallback: i64| value[key].as_i64().unwrap_or(fallback);
    game.allow_developments = get_bool("allowDevelopments", game.allow_developments);
    game.lives = get_i64("lives", game.lives as i64) as i32;
    game.scores_count = get_bool("scoresCount", game.scores_count);
    game.object_model_created = get_bool("objectModelCreated", game.object_model_created);
    game.in_progress = get_bool("inProgress", game.in_progress);
    game.goal_conquest = get_bool("goalConquest", game.goal_conquest);
    game.goal_deathmatch = get_bool("goalDeathmatch", game.goal_deathmatch);
    game.goal_prosperity = get_bool("goalProsperity", game.goal_prosperity);
    game.goal_countdown = get_bool("goalCountdown", game.goal_countdown);
    game.goal_artifacts = get_bool("goalArtifacts", game.goal_artifacts);
    game.goal_flags = get_bool("goalFlags", game.goal_flags);
    game.goal_territory = get_bool("goalTerritory", game.goal_territory);
    game.min_rank = get_i64("minRank", game.min_rank as i64) as i16;
    game.max_rank = get_i64("maxRank", game.max_rank as i64) as i16;
    game.allow_friendly_fire = get_bool("allowFriendlyFire", game.allow_friendly_fire);
    game.allow_allied_viz = get_bool("allowAlliedViz", game.allow_allied_viz);
    game.num_players = get_i64("numPlayers", game.num_players as i64) as i32;
    game.num_noat_players = get_i64("numNoatPlayers", game.num_noat_players as i64) as i32;
    game.teams = get_i64("teams", game.teams as i64) as i16;
    game.max_players_per_game =
        get_i64("maxPlayersPerGame", game.max_players_per_game as i64) as i32;
    game.min_players_per_team =
        get_i64("minPlayersPerTeam", game.min_players_per_team as i64) as i16;
    game.max_players_per_team =
        get_i64("maxPlayersPerTeam", game.max_players_per_team as i64) as i16;
    game.start_time_offset_ms =
        get_i64("startTimeOffsetMs", game.start_time_offset_ms as i64) as u32;
    game.countdown_started = get_bool("countdownStarted", game.countdown_started);
    game.squad_game = get_bool("squadGame", game.squad_game);
    game.eject_pods = get_bool("ejectPods", game.eject_pods);
    game.invulnerable_stations = get_bool("invulnerableStations", game.invulnerable_stations);
    game.any_slots_available = get_bool("anySlotsAvailable", game.any_slots_available);
    game.guaranteed_slots_available =
        get_bool("guaranteedSlotsAvailable", game.guaranteed_slots_available);
    game.squad_ids = value["squadIds"].as_array().map(|ids| {
        ids.iter()
            .filter_map(|id| id.as_str().map(str::to_owned))
            .collect()
    });
    game
}

fn normalize_log(line: &str) -> String {
    for prefix in [
        "[lobby] heartbeat failed: ",
        "[lobby] heartbeat: bad register response: ",
        "[lobby] deregister failed: ",
    ] {
        if line.starts_with(prefix) {
            return format!("{prefix}$detail");
        }
    }
    line.to_owned()
}

fn client(path: &str) -> Result<(), String> {
    let root = read_script(path)?;
    let config = &root["config"];
    let payload = &root["payload"];

    let settings = Settings {
        url: config["url"].as_str().unwrap_or("").to_owned(),
        display_name: config["displayName"].as_str().unwrap_or("").to_owned(),
        public_address: config["publicAddress"].as_str().unwrap_or("").to_owned(),
        heartbeat_interval_seconds: config["heartbeatIntervalSeconds"].as_i64().unwrap_or(25)
            as i32,
        publish_player_names: config["publishPlayerNames"].as_bool().unwrap_or(false),
        minimum_client_version: config["minimumClientVersion"].as_str().map(str::to_owned),
        location: config["location"].as_str().unwrap_or("").to_owned(),
    };
    let payload = Payload {
        mission_name: payload["missionName"].as_str().unwrap_or("").to_owned(),
        core_file: payload["coreFile"].as_str().unwrap_or("").to_owned(),
        version: payload["version"].as_str().unwrap_or("").to_owned(),
        port: payload["port"].as_i64().unwrap_or(0) as i32,
        players: payload["players"].as_array().map(|names| {
            names
                .iter()
                .filter_map(|name| name.as_str().map(str::to_owned))
                .collect()
        }),
        game: (!payload["game"].is_null()).then(|| game_from(&payload["game"])),
        missions: payload["missions"].as_array().map(|missions| {
            missions
                .iter()
                .map(|mission| MissionListing {
                    cookie: mission["cookie"].as_u64().unwrap_or(0) as u32,
                    name: mission["name"].as_str().unwrap_or("").to_owned(),
                    player_count: mission["playerCount"].as_i64().unwrap_or(0) as i32,
                    game: game_from(&mission["game"]),
                    password_required: mission["passwordRequired"].as_bool().unwrap_or(false),
                })
                .collect()
        }),
        udp_port: payload["udpPort"].as_i64().map(|port| port as i32),
        web_socket_url: payload["webSocketUrl"].as_str().map(str::to_owned),
        accepts_guests: payload["acceptsGuests"].as_bool().unwrap_or(false),
        max_games: payload["maxGames"].as_i64().unwrap_or(99) as i32,
        identity_server_id: payload["identityServerId"].as_str().map(str::to_owned),
        identity_server_secret: payload["identityServerSecret"].as_str().map(str::to_owned),
    };
    let mut client = Client::new(settings, payload, ScriptedTransport::default());
    client.set_players(root["startPlayers"].as_i64().unwrap_or(0) as i32);
    client.set_dirty(root["startDirty"].as_i64());
    let mut now_ms = root["startMs"].as_i64().unwrap_or(0);

    let mut rows = Vec::new();
    for (step, action) in root["actions"]
        .as_array()
        .ok_or("actions")?
        .iter()
        .enumerate()
    {
        let op = action["op"].as_str().unwrap_or("");
        client.log.clear();
        client.transport_mut().sent.clear();
        client.transport_mut().last_status = None;
        let outcome = match op {
            "respond" => {
                client.transport_mut().replies.push_back(Canned {
                    status: action["status"].as_i64().map(|status| status as i32),
                    body: action["body"].as_str().unwrap_or("").to_owned(),
                    throw: action["throw"].as_str().map(str::to_owned),
                    detail: action["detail"].as_str().unwrap_or("").to_owned(),
                });
                None
            }
            "tick" => {
                now_ms += action["advanceMs"].as_i64().unwrap_or(0);
                Some(client.tick(now_ms, action["periodic"].as_bool().unwrap_or(false)))
            }
            "setPlayers" => {
                client.set_players(action["value"].as_i64().unwrap_or(0) as i32);
                None
            }
            "setDirty" => {
                client.set_dirty(action["value"].as_i64());
                None
            }
            "shutdown" => Some(client.shutdown()),
            other => return Err(format!("unknown op {other}")),
        };
        let outcome = match outcome {
            Some(outcome) => outcome.as_str().to_owned(),
            None => {
                if op == "shutdown" {
                    "delete-none".to_owned()
                } else {
                    "skipped".to_owned()
                }
            }
        };
        let requests: Vec<Value> = client
            .transport()
            .sent
            .iter()
            .map(|(method, path, content_type, body)| {
                json!({
                    "method": method,
                    "path": path,
                    "contentType": content_type,
                    "bodyHex": body,
                })
            })
            .collect();
        let log: Vec<Value> = client
            .log
            .iter()
            .map(|line| Value::String(normalize_log(line)))
            .collect();
        let state = client.state();
        let mut state_json = Map::new();
        state_json.insert(
            "id".to_owned(),
            Value::String(state.id.clone().unwrap_or_default()),
        );
        state_json.insert(
            "token".to_owned(),
            Value::String(state.token.clone().unwrap_or_default()),
        );
        state_json.insert(
            "publishedPlayers".to_owned(),
            opt_i64(state.published_players.map(i64::from)),
        );
        state_json.insert("lastAttemptMs".to_owned(), opt_i64(state.last_attempt_ms));
        state_json.insert(
            "publishedDirtyVersion".to_owned(),
            opt_i64(state.published_dirty_version),
        );
        state_json.insert("nextDeadlineMs".to_owned(), opt_i64(state.next_deadline_ms));
        rows.push(json!({
            "step": step,
            "op": op,
            "requests": requests,
            "outcome": outcome,
            "status": client.transport().last_status,
            "log": log,
            "state": Value::Object(state_json),
        }));
    }
    println!("{}", dump(&Value::Array(rows)));
    Ok(())
}

fn opt_i64(value: Option<i64>) -> Value {
    match value {
        Some(value) => json!(value),
        None => Value::Null,
    }
}

// ---------------------------------------------------------------------------
// latch
// ---------------------------------------------------------------------------

fn latch(path: &str) -> Result<(), String> {
    let root = read_script(path)?;
    let mut latch = Latch::new();
    let mut rows = Vec::new();
    for (step, action) in root["actions"]
        .as_array()
        .ok_or("actions")?
        .iter()
        .enumerate()
    {
        let op = action["op"].as_str().unwrap_or("");
        let mut added = None;
        match op {
            "add" => {
                added = Some(latch.add(
                    action["recipient"].as_u64().ok_or("recipient")? as u32,
                    action["kind"].as_u64().ok_or("kind")? as u8,
                    action["id"].as_i64().ok_or("id")? as i16,
                ));
            }
            "removePeer" => {
                latch.remove_peer(action["recipient"].as_u64().ok_or("recipient")? as u32)
            }
            "removePeers" => {
                let recipients: Vec<u32> = action["recipients"]
                    .as_array()
                    .ok_or("recipients")?
                    .iter()
                    .filter_map(|value| value.as_u64().map(|r| r as u32))
                    .collect();
                latch.remove_peers(&recipients);
            }
            "clear" => latch.clear(),
            "trim" => latch.trim_excess_if_worthwhile(),
            other => return Err(format!("unknown op {other}")),
        }
        let objects: Vec<Value> = latch
            .rows()
            .into_iter()
            .map(|((kind, id), words)| {
                json!({
                    "kind": kind,
                    "id": id,
                    "words": words.iter().map(|word| format!("{word:016x}")).collect::<Vec<_>>(),
                })
            })
            .collect();
        let slots: Vec<Value> = latch
            .slot_rows()
            .into_iter()
            .map(|(recipient, slot)| json!({ "recipient": recipient, "slot": slot }))
            .collect();
        rows.push(json!({
            "step": step,
            "op": op,
            "added": added,
            "state": {
                "count": latch.count(),
                "removalVersion": latch.removal_version(),
                "objectCount": latch.object_count(),
                "objects": objects,
                "slots": slots,
            },
        }));
    }
    println!("{}", dump(&Value::Array(rows)));
    Ok(())
}

// ---------------------------------------------------------------------------
// serve / bench
// ---------------------------------------------------------------------------

fn serve(args: &[String]) -> Result<(), String> {
    let port: u16 = args.get(1).and_then(|p| p.parse().ok()).unwrap_or(0);
    let game_port: i32 = args.get(2).and_then(|p| p.parse().ok()).unwrap_or(6073);
    let seconds: f64 = args.get(3).and_then(|p| p.parse().ok()).unwrap_or(5.0);
    let now_ms = 0;
    let mut server = Server::bind(port, 20, now_ms).map_err(|error| error.to_string())?;
    let _ = server.join_multicast("239.255.7.31");
    println!("{}", server.bound_port());
    std::io::stdout().flush().ok();
    server
        .socket()
        .set_read_timeout(Some(Duration::from_millis(200)))
        .ok();
    let snapshot = Snapshot {
        name: "RS-H32 Rust Discovery",
        map: "PCore001.igc",
        players: 3,
        max_players: 16,
        version: "216",
        game_port,
        udp_port: Some(game_port + 1),
        host_link: HostLink::Unknown,
    };
    let deadline = Instant::now() + Duration::from_secs_f64(seconds);
    let mut answered = 0u64;
    while Instant::now() < deadline {
        match server.serve_once(now_ms, &snapshot) {
            Ok(_) => answered += 1,
            Err(error)
                if matches!(
                    error.kind(),
                    std::io::ErrorKind::WouldBlock | std::io::ErrorKind::TimedOut
                ) => {}
            Err(error) => return Err(error.to_string()),
        }
    }
    // A stdin reader keeps the process alive for interactive proofs.
    let _ = std::io::stdin().lock().lines().next();
    eprintln!("served {answered} datagram(s)");
    Ok(())
}

/// Register against a running lobby over real HTTP (the genuine-lobby proof).
/// `live <url> <name> <port> <holdMs>` registers, holds the listing and then
/// deregisters; `live-expiry` re-pumps non-periodic ticks past the lobby's
/// expiry window so the refresh is refused and a fresh registration follows.
fn live(args: &[String], expiry: bool) -> Result<(), String> {
    let url = args.get(1).ok_or("url")?.clone();
    let name = args.get(2).ok_or("name")?.clone();
    let port: i32 = args.get(3).and_then(|p| p.parse().ok()).ok_or("port")?;
    let hold_ms: i64 = args.get(4).and_then(|p| p.parse().ok()).unwrap_or(2_000);
    let transport =
        HttpTransport::new(&url, Duration::from_secs(5)).map_err(|error| format!("{error:?}"))?;
    let settings = Settings {
        url: url.clone(),
        display_name: name,
        public_address: "127.0.0.1".to_owned(),
        heartbeat_interval_seconds: 25,
        publish_player_names: false,
        minimum_client_version: None,
        location: String::new(),
    };
    let payload = Payload {
        mission_name: "RS-H32 Probe".to_owned(),
        core_file: "PCore001.igc".to_owned(),
        version: "216".to_owned(),
        port,
        players: None,
        game: None,
        missions: None,
        udp_port: None,
        web_socket_url: None,
        accepts_guests: false,
        max_games: 99,
        identity_server_id: None,
        identity_server_secret: None,
    };
    let mut client = Client::new(settings, payload, transport);
    let phase = |name: &str, outcome: &str, client: &Client<HttpTransport>| {
        let state = client.state();
        println!(
            "{{\"phase\":\"{name}\",\"outcome\":\"{outcome}\",\"id\":\"{}\",\"token\":\"{}\",\"publishedPlayers\":{}}}",
            state.id.clone().unwrap_or_default(),
            state.token.clone().unwrap_or_default(),
            state
                .published_players
                .map_or("null".to_owned(), |p| p.to_string())
        );
    };
    let outcome = client.tick(0, false);
    phase("register", outcome.as_str(), &client);
    std::thread::sleep(Duration::from_millis(hold_ms.max(0) as u64));
    if expiry {
        let outcome = client.tick(hold_ms + 1_000, false);
        phase("refresh", outcome.as_str(), &client);
        let outcome = client.tick(hold_ms + 2_000, false);
        phase("reregister", outcome.as_str(), &client);
    }
    let outcome = client.shutdown();
    phase("delete", outcome.as_str(), &client);
    Ok(())
}

/// Listing build cost: the register body into a reused buffer (zero allocation
/// once warmed).
fn bench_body(args: &[String]) -> Result<(), String> {
    let iterations: usize = args.get(1).and_then(|n| n.parse().ok()).unwrap_or(100_000);
    let settings = Settings {
        url: "http://lobby.invalid/".to_owned(),
        display_name: "RS H32 Probe".to_owned(),
        public_address: "10.1.2.3".to_owned(),
        heartbeat_interval_seconds: 25,
        publish_player_names: true,
        minimum_client_version: Some("216".to_owned()),
        location: "Somewhere".to_owned(),
    };
    let payload = Payload {
        mission_name: "Mission One".to_owned(),
        core_file: "PCore001.igc".to_owned(),
        version: "216".to_owned(),
        port: 6073,
        players: Some(vec!["Alice".to_owned(), "Bob".to_owned()]),
        game: Some(GameParams {
            lives: 0,
            in_progress: true,
            goal_prosperity: true,
            teams: 2,
            max_players_per_game: 8,
            min_players_per_team: 1,
            max_players_per_team: 4,
            num_players: 3,
            num_noat_players: 1,
            start_time_offset_ms: 15_000,
            any_slots_available: true,
            ..GameParams::default()
        }),
        missions: None,
        udp_port: Some(6074),
        web_socket_url: Some("wss://example.invalid/game".to_owned()),
        accepts_guests: true,
        max_games: 99,
        identity_server_id: None,
        identity_server_secret: None,
    };
    let mut body = Vec::with_capacity(2048);
    for _ in 0..1_000 {
        write_register_body(&mut body, &settings, &payload, None, 3);
    }
    let capacity = body.capacity();
    let start = Instant::now();
    for _ in 0..iterations {
        write_register_body(&mut body, &settings, &payload, None, 3);
    }
    let elapsed = start.elapsed();
    println!(
        "{{\"mode\":\"body\",\"iterations\":{iterations},\"bodyBytes\":{},\"nsPerBody\":{:.1},\"capacityStable\":{}}}",
        body.len(),
        elapsed.as_nanos() as f64 / iterations as f64,
        body.capacity() == capacity
    );
    Ok(())
}

fn bench(args: &[String]) -> Result<(), String> {
    let iterations: usize = args.get(1).and_then(|n| n.parse().ok()).unwrap_or(100_000);
    let mut engine = Engine::new(0, 6074, usize::MAX);
    let mut out = Vec::with_capacity(512);
    let snapshot = Snapshot {
        name: "RS H32 Probe",
        map: "PCore001.igc",
        players: 12,
        max_players: 32,
        version: "216",
        game_port: 6073,
        udp_port: Some(6074),
        host_link: HostLink::Unknown,
    };
    let request = b"{\"magic\":\"allegiance-disc\",\"v\":1,\"nonce\":\"0123456789ABCDEF\"}";
    let mut length = 0;
    for _ in 0..1_000 {
        length = engine
            .handle(0, request, &mut out, &snapshot, HostLink::Unknown)
            .unwrap_or(0);
    }
    let start = Instant::now();
    for _ in 0..iterations {
        length = engine
            .handle(0, request, &mut out, &snapshot, HostLink::Unknown)
            .unwrap_or(0);
    }
    let elapsed = start.elapsed();
    println!(
        "{{\"iterations\":{iterations},\"replyBytes\":{length},\"totalMs\":{:.3},\"nsPerReply\":{:.1}}}",
        elapsed.as_secs_f64() * 1000.0,
        elapsed.as_nanos() as f64 / iterations as f64
    );
    let _ = UdpSocket::bind("127.0.0.1:0");
    Ok(())
}
