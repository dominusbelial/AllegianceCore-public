//! RS-H55 real-TCP harness: the Rust social plane served over the RS-H25 TCP
//! reader and the RS-H27 output writer, so the UNCHANGED client
//! (`Allegiance.Core.Transport.TcpTransport` plus the shipped message codecs)
//! can log on, take a side, chat, start a ballot, vote and mark ready exactly
//! as it does against the C# server.
//!
//!     cargo run --locked --example social_serve -- <fixture.json>
//!
//! Prints one `port=N` line, then serves until 60 s of idleness.

use allegiance_server::net::writer::{FramePool, Settings as WriterSettings, TcpWriter, Writer};
use allegiance_server::session::join::engine::{Config, JoinSession, Mission};
use allegiance_server::session::join::world::World;
use allegiance_server::session::logon::admission::{self, MapRecord, Request};
use allegiance_server::session::social::{Chat, Config as SocialConfig, SocialSession};
use allegiance_server::session::team::TeamSession;
use allegiance_server::transport::tcp_read::{ReadOutcome, Reader, Settings as ReadSettings};
use serde_json::Value;
use std::io::Write as _;
use std::net::{TcpListener, TcpStream};
use std::time::{Duration, Instant};

fn now_ms(start: Instant) -> i64 {
    start.elapsed().as_millis() as i64
}

fn text(node: &Value) -> String {
    node.as_str().unwrap_or_default().to_owned()
}

fn latin1(bytes: &[u8]) -> String {
    bytes.iter().map(|byte| *byte as char).collect()
}

fn config_of(node: &Value, world: World) -> Config {
    let mut logon = admission::Config::default();
    for map in node["maps"].as_array().into_iter().flatten() {
        logon.maps.push(MapRecord {
            file_name: text(&map["file"]),
            friendly_name: text(&map["friendly"]),
            teams: map["teams"].as_i64().unwrap_or(0) as i32,
        });
    }
    let mut config = Config {
        world,
        missions: Vec::new(),
        maps: logon.maps.clone(),
        logon,
        side_select_auto_seat_seconds: 0.0,
        quick_play_balance: false,
    };
    if let Some(mission) = node.get("mission").filter(|value| !value.is_null()) {
        config.missions.push(Mission {
            cookie: mission["cookie"].as_u64().unwrap_or(1) as u32,
            over: mission["over"].as_bool().unwrap_or(false),
            password: text(&mission["password"]),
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
    if let Some(ids) = node["reservedShipIds"].as_array() {
        for id in ids {
            config
                .logon
                .reserved_ship_ids
                .push(id.as_i64().unwrap_or(0) as i16);
        }
    }
    config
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

struct Peer {
    id: u32,
    reader: Reader,
    read_socket: TcpStream,
    writer: TcpWriter,
}

fn main() {
    let path = std::env::args().nth(1).unwrap_or_else(|| {
        eprintln!("usage: social_serve <fixture.json>");
        std::process::exit(2);
    });
    let raw = std::fs::read_to_string(&path).unwrap();
    let root: Value = serde_json::from_str(&raw).unwrap();
    let world_path = root["world"].as_str().unwrap_or_else(|| {
        eprintln!("fixture has no \"world\" path");
        std::process::exit(2);
    });
    let world_file = std::path::Path::new(&path)
        .parent()
        .unwrap_or_else(|| std::path::Path::new("."))
        .join(world_path);
    let world_raw = std::fs::read_to_string(&world_file).unwrap();
    let world_json: Value = serde_json::from_str(&world_raw).unwrap();
    let world = World::from_json(&world_json).unwrap();
    let civ_ids: Vec<i16> = world_json["civIds"]
        .as_array()
        .into_iter()
        .flatten()
        .filter_map(|value| value.as_i64().map(|id| id as i16))
        .collect();
    let config = config_of(&root["config"], world);
    let mission = config.missions.first().cloned();
    let seat_cap = mission
        .as_ref()
        .map(|mission| mission.max_players_per_team)
        .unwrap_or(100);
    let allow_defections = mission
        .as_ref()
        .map(|mission| mission.allow_defections)
        .unwrap_or(true);
    let lock_team_settings = root["config"]["lockTeamSettings"]
        .as_bool()
        .unwrap_or(false);
    let team = TeamSession::new(
        JoinSession::new(config),
        civ_ids,
        seat_cap,
        allow_defections,
        lock_team_settings,
    );
    let mut session = SocialSession::new(team, social_config(&root["config"], &world_json));

    let start = Instant::now();
    let listener = TcpListener::bind("127.0.0.1:0").unwrap();
    listener.set_nonblocking(true).unwrap();
    println!("port={}", listener.local_addr().unwrap().port());
    std::io::stdout().flush().unwrap();

    let mut peers: Vec<Peer> = Vec::new();
    let mut last_activity = Instant::now();
    let mut next_id = 0u32;
    let mut next_tick = Instant::now();

    loop {
        if last_activity.elapsed() > Duration::from_secs(60) {
            break;
        }
        while let Ok((stream, _)) = listener.accept() {
            stream.set_nonblocking(true).unwrap();
            stream.set_nodelay(true).unwrap();
            next_id = next_id.wrapping_add(1);
            let read_socket = stream.try_clone().unwrap();
            let writer = Writer::new(
                WriterSettings::default(),
                FramePool::default(),
                now_ms(start),
            )
            .into_tcp(stream)
            .unwrap();
            session
                .team_mut()
                .join_mut()
                .peer_joined(next_id, now_ms(start));
            if std::env::var("SOCIAL_SERVE_TRACE").is_ok() {
                eprintln!("[serve] accepted peer {}", next_id);
            }
            peers.push(Peer {
                id: next_id,
                reader: Reader::new(ReadSettings::default(), now_ms(start)),
                read_socket,
                writer,
            });
        }
        let mut index = 0;
        while index < peers.len() {
            let mut closed = false;
            loop {
                let outcome = {
                    let peer = &mut peers[index];
                    peer.reader.read(&mut peer.read_socket, || now_ms(start))
                };
                match outcome {
                    ReadOutcome::Pending => break,
                    ReadOutcome::Closed(_) => {
                        closed = true;
                        break;
                    }
                    ReadOutcome::Complete => {
                        let (body, greeting) = {
                            let peer = &mut peers[index];
                            let body = peer.reader.body().to_vec();
                            let greeting = peer.reader.is_greeting();
                            peer.reader.next_frame(now_ms(start));
                            (body, greeting)
                        };
                        last_activity = Instant::now();
                        if greeting {
                            continue;
                        }
                        let packets = handle(&mut session, peers[index].id, &body, now_ms(start));
                        deliver(&mut peers, &packets);
                    }
                }
            }
            if closed {
                if std::env::var("SOCIAL_SERVE_TRACE").is_ok() {
                    eprintln!("[serve] peer {} closed", peers[index].id);
                }
                let left = peers.remove(index);
                let packets = session.team_mut().disconnect(left.id);
                deliver(&mut peers, &packets);
                let _ = session.team_mut().join_mut().advance(now_ms(start));
            } else {
                let now = now_ms(start);
                let _ = peers[index].writer.write(now);
                index += 1;
            }
        }
        if next_tick.elapsed() >= Duration::from_millis(50) {
            next_tick = Instant::now();
            let now = now_ms(start);
            let mut packets = session.team_mut().join_mut().advance(now);
            packets.extend(session.tick(now as f64 / 1000.0));
            deliver(&mut peers, &packets);
        }
        std::thread::sleep(Duration::from_millis(1));
    }
}

fn deliver(peers: &mut [Peer], packets: &[allegiance_server::session::join::Packet]) {
    for packet in packets {
        if let Some(peer) = peers.iter_mut().find(|peer| peer.id == packet.recipient) {
            send_packets(peer, std::slice::from_ref(packet));
        }
    }
}

fn send_packets(peer: &mut Peer, packets: &[allegiance_server::session::join::Packet]) {
    let now = now_ms(Instant::now());
    for packet in packets {
        let mut frame = vec![0u8; packet.messages.iter().map(Vec::len).sum::<usize>() + 64];
        let refs: Vec<&[u8]> = packet.messages.iter().map(Vec::as_slice).collect();
        let Ok(used) = allegiance_server::wire::frame::pack_into(&refs, &mut frame) else {
            continue;
        };
        peer.writer
            .sender()
            .enqueue_data(&frame[..used], true, 0, now);
    }
    let _ = peer.writer.write(now);
}

/// Decode one client packet and run the matching action.
fn handle(
    session: &mut SocialSession,
    peer: u32,
    body: &[u8],
    now: i64,
) -> Vec<allegiance_server::session::join::Packet> {
    let Ok(packet) = allegiance_server::wire::frame::Frame::unpack(body) else {
        return Vec::new();
    };
    let mut out = Vec::new();
    for message in packet.messages() {
        if message.len() < 4 {
            continue;
        }
        let fmid = u16::from_le_bytes([message[2], message[3]]);
        if std::env::var("SOCIAL_SERVE_TRACE").is_ok() {
            eprintln!("[serve] peer {peer} inbound fmid {fmid}");
        }
        session.set_now(now as f64 / 1000.0);
        match fmid {
            admission::LOGONREQ_FMID => {
                let Ok(request) =
                    allegiance_server::wire::messages_001_035::LogonRequest::decode(message)
                else {
                    continue;
                };
                let name: Option<String> = request.body.character_name.as_deref().map(latin1);
                let cd_key = request.body.cd_key.as_deref().map(latin1);
                let request = Request {
                    peer,
                    character_name: name,
                    zone_ticket: request.body.zone_ticket.as_deref().map(<[u8]>::to_vec),
                    mission_password: request.body.mission_password.as_deref().map(latin1),
                    crc_file_list: request.body.crc_file_list,
                    client_version: request
                        .client_version
                        .as_deref()
                        .map(|bytes| String::from_utf8_lossy(bytes).into_owned()),
                    time: request.body.time,
                    dw_cookie: request.body.dw_cookie,
                    fedsrv_ver: request.body.fedsrv_ver,
                };
                if let Some(key) = cd_key {
                    session.set_credential(peer, &key);
                }
                out.extend(session.team_mut().join_mut().logon(now, &request).packets);
            }
            39 => {
                let Ok(position) =
                    allegiance_server::wire::messages_036_069::PositionReq::decode(message)
                else {
                    continue;
                };
                // A seated peer's POSITIONREQ is the side switch (the team
                // plane's path); a pre-seat peer is the join plane's pending
                // side-select request.
                let seated = session.state().seats.iter().any(|seat| seat.peer == peer);
                if seated {
                    out.extend(session.switch_side(peer, position.body.side_id));
                } else {
                    session
                        .team_mut()
                        .join_mut()
                        .position(peer, position.body.side_id);
                }
            }
            23 => {
                let Ok(chat) =
                    allegiance_server::wire::messages_001_035::ChatMessage::decode(message)
                else {
                    continue;
                };
                let chat = Chat {
                    target: chat.chat_target,
                    recipient: chat.oid_recipient,
                    message: chat.message.as_deref().map(latin1).unwrap_or_default(),
                    voice_over: chat.voice_over,
                    command_id: i16::from(chat.command_id),
                    object_model: chat.b_object_model,
                    oid_target: chat.oid_target,
                    ot_target: chat.ot_target,
                };
                out.extend(session.chat(peer, &chat));
            }
            19 => {
                let Ok(vote) = allegiance_server::wire::messages_001_035::Vote::decode(message)
                else {
                    continue;
                };
                out.extend(session.vote(peer, vote.ballot_id as u32, vote.agree));
            }
            45 => {
                let Ok(ready) =
                    allegiance_server::wire::messages_036_069::PlayerReady::decode(message)
                else {
                    continue;
                };
                out.extend(session.player_ready(peer, ready.f_ready));
            }
            47 => {
                let Ok(force) =
                    allegiance_server::wire::messages_036_069::ForceTeamReady::decode(message)
                else {
                    continue;
                };
                out.extend(session.force_team_ready(peer, force.side_id, force.f_force_ready));
            }
            35 => {
                // The client's keepalive echo (`Server.Dispatch.cs:68-95`): stamp
                // the server clock into timeServer and reply to the same peer.
                let Ok(ping) = allegiance_server::wire::messages::Ping::decode(message) else {
                    continue;
                };
                let mut echo = vec![0u8; allegiance_server::wire::messages::Ping::FIXED_SIZE];
                allegiance_server::wire::messages::Ping {
                    time_client: ping.time_client,
                    time_server: now as u32,
                    fmg: ping.fmg,
                }
                .encode(&mut echo)
                .unwrap();
                out.push(allegiance_server::session::join::Packet::single(peer, echo));
            }
            157 => out.extend(session.start_game(peer)),
            124 => {
                let Ok(quit) =
                    allegiance_server::wire::messages_113_166::QuitMission::decode(message)
                else {
                    continue;
                };
                let text = quit.message.as_deref().map(latin1).unwrap_or_default();
                out.extend(session.quit_mission(peer, quit.ship_id, quit.reason, &text));
            }
            126 => {
                if let Ok(quit) =
                    allegiance_server::wire::messages_113_166::QuitSide::decode(message)
                {
                    out.extend(session.quit_mission(peer, quit.ship_id, quit.reason, ""));
                }
            }
            admission::LOGOFF_FMID => out.extend(session.team_mut().leave(peer)),
            _ => {}
        }
    }
    out
}
