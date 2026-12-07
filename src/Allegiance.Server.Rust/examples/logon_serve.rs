//! RS-H34 real-TCP harness: the Rust admission engine served over the
//! RS-H25 TCP reader (`transport::tcp_read::Reader`) and the RS-H27 output
//! writer (`net::writer::Writer`), so the UNCHANGED client
//! (`Allegiance.Core.Transport.TcpTransport` + `LogonRequest.Encode`) can
//! complete logon + welcome, ping and log off against it, exactly as it does
//! against the C# server.
//!
//!      cargo run --locked --example logon_serve -- <fixture.json>
//!
//! Prints one `port=N` line on stdout, then serves until 60 s of idleness. The
//! fixture is the scripted differential's config block (catalog, mission sides,
//! reserved ship ids); `tools/rs-logon-oracle/live.py` builds it from the C#
//! probe so both runs see the same fixture.
//!
//! Test/IO proof only: no production backend.

use allegiance_server::net::writer::{FramePool, Settings as WriterSettings, TcpWriter, Writer};
use allegiance_server::session::logon::admission::{
    self, Config, MapRecord, Mission, Request, Session, Side,
};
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

fn config_of(node: &Value) -> Config {
    let mut config = Config::default();
    for map in node["maps"].as_array().into_iter().flatten() {
        config.maps.push(MapRecord {
            file_name: text(&map["file"]),
            friendly_name: text(&map["friendly"]),
            teams: map["teams"].as_i64().unwrap_or(0) as i32,
        });
    }
    for mission in node["missions"].as_array().into_iter().flatten() {
        let mut sides = Vec::new();
        for side in mission["sides"].as_array().into_iter().flatten() {
            let mut rgba = [0u32; 4];
            for (slot, value) in rgba
                .iter_mut()
                .zip(side["rgba"].as_array().into_iter().flatten())
            {
                *slot = value.as_u64().unwrap_or(0) as u32;
            }
            sides.push(Side {
                id: side["id"].as_i64().unwrap_or(0) as i16,
                civ_id: side["civId"].as_i64().unwrap_or(0) as i16,
                name: text(&side["name"]),
                color_bits: rgba,
            });
        }
        config.missions.push(Mission {
            cookie: mission["cookie"].as_u64().unwrap_or(0) as u32,
            over: mission["over"].as_bool().unwrap_or(false),
            password: mission["password"].as_str().unwrap_or("").to_owned(),
            sides,
            squad_game: false,
        });
    }
    if let Some(ids) = node["reservedShipIds"].as_array() {
        for id in ids {
            config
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
        eprintln!("usage: logon_serve <fixture.json>");
        std::process::exit(2);
    });
    let raw = std::fs::read_to_string(&path).unwrap();
    let root: Value = serde_json::from_str(&raw).unwrap();
    let mut session = Session::new(config_of(&root));

    let start = Instant::now();
    let listener = TcpListener::bind("127.0.0.1:0").unwrap();
    listener.set_nonblocking(true).unwrap();
    println!("port={}", listener.local_addr().unwrap().port());
    std::io::stdout().flush().unwrap();

    let mut peers: Vec<Peer> = Vec::new();
    let mut last_activity = Instant::now();
    let mut next_id = 0u32;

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
                        let frames = handle(&mut session, peer.id, &body, now_ms(start));
                        let now = now_ms(start);
                        for frame in frames {
                            peer.writer.sender().enqueue_data(&frame, true, 0, now);
                        }
                        let _ = peer.writer.write(now);
                    }
                }
            }
            if closed {
                let left = peers.remove(index);
                session.leave(left.id, false);
            } else {
                // Service pending output every turn: a pool-mode writer can hold
                // a frame when the socket was not ready, and no new inbound frame
                // may arrive to trigger another write.
                let now = now_ms(start);
                let _ = peers[index].writer.write(now);
                index += 1;
            }
        }
        std::thread::sleep(Duration::from_millis(1));
    }
}

/// Decode one client packet (RS-H25 hands over the framed body: messages then
/// the trailing CRC), run the matching admission action, and return the packets
/// to send in order (one packet per message, exactly like C#).
fn handle(session: &mut Session, peer: u32, body: &[u8], now: i64) -> Vec<Vec<u8>> {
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
                out.extend(session.logon(now, &request).frames);
            }
            admission::PING_FMID => {
                let Ok(ping) = allegiance_server::wire::messages::Ping::decode(message) else {
                    continue;
                };
                out.extend(session.ping(now, peer, ping.time_client, ping.fmg).frames);
            }
            admission::LOGOFF_FMID => out.extend(session.leave(peer, true)),
            _ => {}
        }
    }
    out
}
