//! RS-H32 — discovery responder, directory client and discovery latch.
//!
//! The scripted goldens under `fixtures/directory` are the C# oracle's own
//! bytes; these tests replay them through the Rust module without .NET so a
//! drift fails here as well as in `tools/rs-directory-oracle/check.py`.

use allegiance_server::service::directory::client::{
    Client, GameParams, MissionListing, Payload, Response, Settings, Transport, TransportError,
    write_register_body,
};
use allegiance_server::service::directory::discovery::{Engine, HostLink, Snapshot, parse_request};
use allegiance_server::service::directory::latch::Latch;
use std::collections::VecDeque;
use std::path::PathBuf;

fn fixture(name: &str) -> String {
    let path = PathBuf::from(env!("CARGO_MANIFEST_DIR"))
        .join("../../tests/Allegiance.Server.Rust.Tests/fixtures/directory")
        .join(name);
    std::fs::read_to_string(path).expect("fixture")
}

fn hex_decode(text: &str) -> Vec<u8> {
    let mut out = Vec::with_capacity(text.len() / 2);
    for pair in text.as_bytes().chunks(2) {
        let text = std::str::from_utf8(pair).expect("hex");
        out.push(u8::from_str_radix(text, 16).expect("hex"));
    }
    out
}

fn hex_encode(bytes: &[u8]) -> String {
    bytes.iter().map(|byte| format!("{byte:02x}")).collect()
}

const NAME: &str = "RS H32 Probe";
const MAP: &str = "PCore001.igc";
const VERSION: &str = "216";

fn snapshot() -> Snapshot<'static> {
    Snapshot {
        name: NAME,
        map: MAP,
        players: 3,
        max_players: 16,
        version: VERSION,
        game_port: 6073,
        udp_port: Some(6074),
        host_link: HostLink::Unknown,
    }
}

#[test]
fn discovery_replies_match_the_csharp_golden() {
    let script: serde_json::Value =
        serde_json::from_str(&fixture("discovery-echo.script.json")).unwrap();
    let golden: serde_json::Value =
        serde_json::from_str(&fixture("discovery-echo.golden.json")).unwrap();
    let settings = &script["settings"];
    let now_ms = 1_000_000i64;
    let mut engine = Engine::new(
        now_ms,
        settings["boundPort"].as_i64().unwrap() as i32,
        settings["rateLimitPerSecond"].as_u64().unwrap() as usize,
    );
    let mut out = Vec::with_capacity(512);
    let mut current = snapshot();
    for (index, action) in script["actions"].as_array().unwrap().iter().enumerate() {
        match action["op"].as_str().unwrap() {
            "send" => {
                let data = hex_decode(action["hex"].as_str().unwrap());
                let length = engine.handle(now_ms, &data, &mut out, &current, current.host_link);
                let row = &golden[index];
                assert_eq!(
                    row["answered"].as_u64().unwrap(),
                    engine.answered,
                    "row {index} answered"
                );
                assert_eq!(
                    row["dropped"].as_u64().unwrap(),
                    engine.dropped,
                    "row {index} dropped"
                );
                match length {
                    Some(length) => assert_eq!(
                        row["replyHex"].as_str().unwrap(),
                        hex_encode(&out[..length]),
                        "row {index} reply bytes"
                    ),
                    None => assert!(row["replyHex"].is_null(), "row {index} expected a drop"),
                }
            }
            "window" => engine.rate.force_window(
                now_ms,
                action["elapsedMs"].as_i64().unwrap(),
                action["count"].as_u64().unwrap() as usize,
            ),
            "snapshot" => {
                if let Some(value) = action["name"].as_str() {
                    current.name = Box::leak(value.to_owned().into_boxed_str());
                }
                if let Some(value) = action["map"].as_str() {
                    current.map = Box::leak(value.to_owned().into_boxed_str());
                }
                if let Some(value) = action["version"].as_str() {
                    current.version = Box::leak(value.to_owned().into_boxed_str());
                }
                if let Some(value) = action["players"].as_i64() {
                    current.players = value as i32;
                }
                if let Some(value) = action["maxPlayers"].as_i64() {
                    current.max_players = value as i32;
                }
                if let Some(value) = action["gamePort"].as_i64() {
                    current.game_port = value as i32;
                }
                if let Some(value) = action["udpPort"].as_i64() {
                    current.udp_port = Some(value as i32);
                }
                if let Some(value) = action["hostLink"].as_str() {
                    current.host_link = match value {
                        "wired" => HostLink::Wired,
                        "wireless" => HostLink::Wireless,
                        _ => HostLink::Unknown,
                    };
                }
            }
            other => panic!("unknown op {other}"),
        }
    }
}

#[test]
fn discovery_silent_drops_and_accepted_defaults() {
    let reply = b"{\"magic\":\"allegiance-disc\",\"v\":1}";
    assert!(parse_request(&[]).is_none());
    assert!(parse_request(b"hello").is_none());
    assert!(parse_request(b"{\"magic\":\"allegiance-disc\",\"v\":1").is_none());
    assert!(parse_request(b"{\"magic\":\"allegiance-disc\",\"v\":2}").is_none());
    assert!(parse_request(b"{\"magic\":\"other\",\"v\":1}").is_none());
    assert!(parse_request(b"{\"magic\":5,\"v\":1}").is_none());
    assert!(parse_request(b"{\"magic\":\"allegiance-disc\",\"v\":\"1\"}").is_none());
    assert!(parse_request(b"{\"magic\":\"allegiance-disc\",\"v\":1} trailing").is_none());
    // Members carry defaults, member names bind case-insensitively and the last
    // duplicate wins, exactly like the source-generated C# contract.
    assert!(parse_request(b"{}").is_some());
    assert!(parse_request(reply).is_some());
    assert!(parse_request(b"{\"MAGIC\":\"allegiance-disc\",\"V\":1}").is_some());
    let duplicate = parse_request(b"{\"nonce\":\"first\",\"nonce\":\"last\"}").unwrap();
    assert_eq!(duplicate.nonce, b"last");
    let escaped = parse_request(b"{\"nonce\":\"a\\u0041b\"}").unwrap();
    assert_eq!(escaped.nonce, b"a\\u0041b");
}

#[test]
fn rate_limit_drops_beyond_the_budget_and_restarts_with_the_window() {
    let mut engine = Engine::new(0, 6074, 2);
    let mut out = Vec::new();
    let request = b"{\"magic\":\"allegiance-disc\",\"v\":1,\"nonce\":\"n\"}";
    assert!(
        engine
            .handle(0, request, &mut out, &snapshot(), HostLink::Unknown)
            .is_some()
    );
    assert!(
        engine
            .handle(0, request, &mut out, &snapshot(), HostLink::Unknown)
            .is_some()
    );
    assert!(
        engine
            .handle(0, request, &mut out, &snapshot(), HostLink::Unknown)
            .is_none()
    );
    assert_eq!(engine.dropped, 1);
    // A malformed datagram is refused before the budget is consulted.
    assert!(
        engine
            .handle(0, b"junk", &mut out, &snapshot(), HostLink::Unknown)
            .is_none()
    );
    assert_eq!(engine.dropped, 1);
    assert!(
        engine
            .handle(999, request, &mut out, &snapshot(), HostLink::Unknown)
            .is_none()
    );
    assert!(
        engine
            .handle(1000, request, &mut out, &snapshot(), HostLink::Unknown)
            .is_some()
    );
    assert_eq!(engine.answered, 3);
}

fn game() -> GameParams {
    GameParams {
        allow_developments: true,
        lives: 0,
        scores_count: true,
        object_model_created: true,
        in_progress: true,
        goal_conquest: true,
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
    }
}

fn payload() -> Payload {
    Payload {
        mission_name: "Mission One".to_owned(),
        core_file: "PCore001.igc".to_owned(),
        version: "216".to_owned(),
        port: 6073,
        players: Some(vec!["Alice".to_owned(), "Bob".to_owned()]),
        game: Some(game()),
        missions: Some(vec![
            MissionListing {
                cookie: 1,
                name: "Mission One".to_owned(),
                player_count: 3,
                game: GameParams {
                    teams: 2,
                    max_players_per_game: 8,
                    in_progress: true,
                    ..GameParams::default()
                },
                password_required: false,
            },
            MissionListing {
                cookie: 2,
                name: "Second \"game\" & <one>".to_owned(),
                player_count: 0,
                game: GameParams {
                    teams: 4,
                    max_players_per_game: 12,
                    ..GameParams::default()
                },
                password_required: true,
            },
        ]),
        udp_port: Some(6074),
        web_socket_url: Some("wss://example.invalid/game".to_owned()),
        accepts_guests: true,
        max_games: 99,
        identity_server_id: None,
        identity_server_secret: None,
    }
}

fn settings() -> Settings {
    Settings {
        url: "http://lobby.invalid/".to_owned(),
        display_name: "RS H32 Probe".to_owned(),
        public_address: "10.1.2.3".to_owned(),
        heartbeat_interval_seconds: 25,
        publish_player_names: true,
        minimum_client_version: Some("216".to_owned()),
        location: "Somewhere".to_owned(),
    }
}

#[test]
fn register_body_matches_the_csharp_golden() {
    let golden: serde_json::Value =
        serde_json::from_str(&fixture("client-publish.golden.json")).unwrap();
    let expected = hex_decode(golden[1]["requests"][0]["bodyHex"].as_str().unwrap());
    let mut body = Vec::new();
    write_register_body(&mut body, &settings(), &payload(), None, 3);
    assert_eq!(
        String::from_utf8(body).unwrap(),
        String::from_utf8(expected).unwrap()
    );
}

struct MockTransport {
    replies: VecDeque<Result<Response, TransportError>>,
    sent: Vec<(String, String)>,
}

impl Transport for MockTransport {
    fn post_json(&mut self, path: &str, _body: &[u8]) -> Result<Response, TransportError> {
        self.sent.push(("POST".to_owned(), path.to_owned()));
        self.replies
            .pop_front()
            .unwrap_or_else(|| Err(TransportError::Network("no scripted reply".to_owned())))
    }

    fn delete(&mut self, path: &str) -> Result<Response, TransportError> {
        self.sent.push(("DELETE".to_owned(), path.to_owned()));
        self.replies
            .pop_front()
            .unwrap_or_else(|| Err(TransportError::Network("no scripted reply".to_owned())))
    }
}

fn ok(body: &str) -> Result<Response, TransportError> {
    Ok(Response {
        status: 200,
        body: body.as_bytes().to_vec(),
    })
}

#[test]
fn publish_coalesce_window_lease_refresh_and_dirty_publish() {
    let transport = MockTransport {
        replies: VecDeque::from([
            ok("{\"id\":\"srv-a\",\"token\":\"tok-a\"}"),
            ok("{\"id\":\"srv-a\",\"token\":\"tok-a\"}"),
            ok("{\"id\":\"srv-a\",\"token\":\"tok-a\"}"),
        ]),
        sent: Vec::new(),
    };
    let mut client = Client::new(settings(), payload(), transport);
    client.set_players(3);
    client.set_dirty(Some(1));
    assert_eq!(client.tick(1_000, true).as_str(), "published");
    assert_eq!(client.tick(2_000, true).as_str(), "skipped");
    assert_eq!(client.tick(10_000, true).as_str(), "skipped");
    // 25 s after the publish the unchanged lease is refreshed.
    assert_eq!(client.tick(26_000, true).as_str(), "published");
    client.set_dirty(Some(2));
    assert_eq!(client.tick(36_000, true).as_str(), "published");
    assert_eq!(client.transport().sent.len(), 3);
    assert_eq!(client.state().published_dirty_version, Some(2));
    // A non-periodic pump ignores the window.
    assert_eq!(client.tick(36_001, false).as_str(), "network-error");
}

#[test]
fn refusal_409_drops_the_token_and_the_next_tick_registers_fresh() {
    let transport = MockTransport {
        replies: VecDeque::from([
            ok("{\"id\":\"srv-d\",\"token\":\"tok-d\"}"),
            Ok(Response {
                status: 409,
                body: Vec::new(),
            }),
            ok("{\"id\":\"srv-e\",\"token\":\"tok-e\"}"),
        ]),
        sent: Vec::new(),
    };
    let mut client = Client::new(settings(), payload(), transport);
    client.set_players(2);
    client.set_dirty(Some(2));
    assert_eq!(client.tick(1_000, true).as_str(), "published");
    assert_eq!(client.tick(26_000, true).as_str(), "rejected-409");
    assert_eq!(client.state().id, None);
    assert_eq!(client.state().token, None);
    assert_eq!(client.tick(36_000, true).as_str(), "published");
    assert_eq!(client.state().token.as_deref(), Some("tok-e"));
}

#[test]
fn failure_classes_are_named() {
    for (reply, expected) in [
        (
            Ok(Response {
                status: 500,
                body: Vec::new(),
            }),
            "unexpected-status",
        ),
        (ok("null"), "empty-response"),
        (ok("not json"), "bad-response"),
        (
            Err(TransportError::Network("connection refused".to_owned())),
            "network-error",
        ),
        (
            Err(TransportError::Timeout("The request timed out".to_owned())),
            "timeout-error",
        ),
    ] {
        let mut client = Client::new(
            settings(),
            payload(),
            MockTransport {
                replies: VecDeque::from([reply]),
                sent: Vec::new(),
            },
        );
        assert_eq!(client.tick(1_000, true).as_str(), expected);
        assert_eq!(client.log.len(), 1, "one named reason for {expected}");
    }
}

#[test]
fn deregistration_escapes_the_ownership_token_and_is_final() {
    let transport = MockTransport {
        replies: VecDeque::from([
            ok("{\"id\":\"srv/one\",\"token\":\"tok en+2\"}"),
            Ok(Response {
                status: 204,
                body: Vec::new(),
            }),
        ]),
        sent: Vec::new(),
    };
    let mut client = Client::new(settings(), payload(), transport);
    client.set_players(1);
    client.set_dirty(Some(1));
    assert_eq!(client.tick(1_000, true).as_str(), "published");
    assert_eq!(client.shutdown().as_str(), "deleted");
    assert_eq!(
        client.transport().sent[1].1,
        "/api/servers/srv%2Fone?token=tok%20en%2B2"
    );
    // C# Dispose is idempotent: the second call makes no request.
    assert_eq!(client.shutdown().as_str(), "delete-none");
    assert_eq!(client.transport().sent.len(), 2);
    // A disposed client pumps nothing.
    assert_eq!(client.tick(2_000, true).as_str(), "skipped");
}

#[test]
fn latch_membership_semantics() {
    let mut latch = Latch::new();
    assert!(latch.add(0, 1, 7));
    assert!(!latch.add(0, 1, 7));
    assert!(latch.add(0, 2, 9));
    assert_eq!(latch.count(), 2);
    assert_eq!(latch.object_count(), 2);
    assert_eq!(latch.removal_version(), 0);
    latch.remove_peer(0);
    assert_eq!(latch.count(), 0);
    assert_eq!(latch.removal_version(), 1);
    // The slot is reused from the free stack, so the next recipient gets slot 0.
    assert!(latch.add(5, 1, 7));
    assert_eq!(latch.slot_rows(), vec![(5, 0)]);
    latch.remove_peers(&[5, 99]);
    assert_eq!(latch.count(), 0);
    assert_eq!(latch.removal_version(), 2);
    latch.clear();
    assert_eq!(latch.removal_version(), 3);
    assert_eq!(latch.object_count(), 0);
}
