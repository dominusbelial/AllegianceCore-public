//! RS-H53 real-TCP harness: the Rust join plane (`session::join`) served over
//! the RS-H25 TCP reader and the RS-H27 output writer, so the UNCHANGED client
//! (`Allegiance.Core.Transport.TcpTransport`, `LogonRequest`/`PositionReq`/
//! `Logoff`) can log on **and join a mission** — choose a side, receive the
//! whole join/launch burst, then log off — exactly as it does against the C#
//! server.
//!
//!      cargo run --locked --example join_serve -- <fixture.json>
//!
//! Prints one `port=N` line, then serves until 60 s of idleness. The fixture is
//! the script's config block plus a `"world"` path (the C# probe's world dump);
//! `tools/rs-join-oracle/live.py` builds both runs from the same files.
//!
//! Test/IO proof only: no production backend.

use allegiance_server::net::writer::{FramePool, Settings as WriterSettings, TcpWriter, Writer};
use allegiance_server::session::join::engine::{Config, JoinSession, Mission};
use allegiance_server::session::join::world::World;
use allegiance_server::session::logon::admission::{self, MapRecord, Request};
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
        side_select_auto_seat_seconds: node["sideSelectAutoSeatSeconds"].as_f64().unwrap_or(0.0),
        quick_play_balance: node["quickPlayBalance"].as_bool().unwrap_or(false),
    };
    if let Some(mission) = node.get("mission").filter(|value| !value.is_null()) {
        config.missions.push(Mission {
            cookie: mission["cookie"].as_u64().unwrap_or(1) as u32,
            over: mission["over"].as_bool().unwrap_or(false),
            password: text(&mission["password"]),
            stage: mission["stage"].as_i64().unwrap_or(1) as i32,
            sides: config.world.sides.clone(),
            squad_game: mission["squadGame"].as_bool().unwrap_or(false),
            max_players_per_team: mission["maxPlayersPerTeam"].as_i64().unwrap_or(100) as i32,
            max_team_imbalance: mission["maxTeamImbalance"].as_i64().unwrap_or(0x7ffe) as i32,
            lock_sides: mission["lockSides"].as_bool().unwrap_or(false),
            require_invitation: mission["requireInvitation"].as_bool().unwrap_or(false),
            allow_defections: mission["allowDefections"].as_bool().unwrap_or(false),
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

struct Peer {
    id: u32,
    reader: Reader,
    read_socket: TcpStream,
    writer: TcpWriter,
}

fn main() {
    let path = std::env::args().nth(1).unwrap_or_else(|| {
        eprintln!("usage: join_serve <fixture.json>");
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
    let mut session = JoinSession::new(config_of(&root["config"], world));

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
            session.peer_joined(next_id, now_ms(start));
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
                let peer = &mut peers[index];
                let outcome = peer.reader.read(&mut peer.read_socket, || now_ms(start));
                match outcome {
                    ReadOutcome::Pending => break,
                    ReadOutcome::Closed(_) => {
                        closed = true;
                        break;
                    }
                    ReadOutcome::Complete => {
                        let peer = &mut peers[index];
                        let body = peer.reader.body().to_vec();
                        let greeting = peer.reader.is_greeting();
                        peer.reader.next_frame(now_ms(start));
                        last_activity = Instant::now();
                        if greeting {
                            continue;
                        }
                        let packets = handle(&mut session, peer.id, &body, now_ms(start));
                        send_packets(peer, &packets);
                    }
                }
            }
            if closed {
                let left = peers.remove(index);
                session.leave(left.id, false);
            } else {
                let now = now_ms(start);
                let _ = peers[index].writer.write(now);
                index += 1;
            }
        }
        // The production server's tick: the side-select drain runs on the sim
        // thread every period (20 upd/s).
        if next_tick.elapsed() >= Duration::from_millis(50) {
            next_tick = Instant::now();
            let packets = session.advance(now_ms(start));
            for packet in packets {
                if let Some(peer) = peers.iter_mut().find(|peer| peer.id == packet.recipient) {
                    send_packets(peer, std::slice::from_ref(&packet));
                }
            }
        }
        std::thread::sleep(Duration::from_millis(1));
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

/// Decode one client packet (RS-H25 hands over the framed body) and run the
/// matching join action, returning the packets to send in order.
fn handle(
    session: &mut JoinSession,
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
        match fmid {
            admission::LOGONREQ_FMID => {
                let Ok(request) =
                    allegiance_server::wire::messages_001_035::LogonRequest::decode(message)
                else {
                    continue;
                };
                let name: Option<String> = request
                    .body
                    .character_name
                    .as_deref()
                    .map(|bytes| bytes.iter().map(|byte| *byte as char).collect());
                let request = Request {
                    peer,
                    character_name: name,
                    zone_ticket: request.body.zone_ticket.as_deref().map(<[u8]>::to_vec),
                    mission_password: request
                        .body
                        .mission_password
                        .as_deref()
                        .map(|bytes| bytes.iter().map(|byte| *byte as char).collect()),
                    crc_file_list: request.body.crc_file_list,
                    client_version: request
                        .client_version
                        .as_deref()
                        .map(|bytes| String::from_utf8_lossy(bytes).into_owned()),
                    time: request.body.time,
                    dw_cookie: request.body.dw_cookie,
                    fedsrv_ver: request.body.fedsrv_ver,
                };
                out.extend(session.logon(now, &request).packets);
            }
            39 => {
                // FM_C_POSITIONREQ (39)
                let Ok(position) =
                    allegiance_server::wire::messages_036_069::PositionReq::decode(message)
                else {
                    continue;
                };
                session.position(peer, position.body.side_id);
            }
            admission::LOGOFF_FMID => out.extend(session.leave(peer, true)),
            _ => {}
        }
    }
    out
}
