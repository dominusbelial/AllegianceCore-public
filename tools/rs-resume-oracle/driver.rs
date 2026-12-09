//! `diff` driver for the RS-H57 oracle: replays a scripted reconnect/departure
//! battery through `session::join` (seating and the fresh-logon fallback) and
//! `session::resume` (grace leases, rejoin, expiry, rotation drop, voluntary
//! side departure), and prints the canonical per-step dump the C# driver
//! (`tools/rs-resume-oracle/Diff.cs`) emits from the unchanged server. Same
//! rows, same order, no tolerance.
//!
//! The world fixture is the C# `probe` dump (committed `world.json`), so both
//! arms seat peers into the same artwork-derived world.

use allegiance_server::session::join::engine::{
    Config as JoinConfig, JoinSession, Mission as JoinMission,
};
use allegiance_server::session::join::world::World;
use allegiance_server::session::logon::admission::{self, MapRecord, Request};
use allegiance_server::session::resume::engine::{
    LINK_DEAD, Outcome, Receipt, Rejoin, ResumeSession, STAGE_OVER,
};
use allegiance_server::session::resume::model::{
    Account, Config, Lease, Mission, SIDE_TEAM_LOBBY, Seat, Side,
};
use serde_json::{Value, json};

pub fn run(root: &Value, script: &str) -> Result<String, String> {
    let base = std::path::Path::new(script)
        .parent()
        .unwrap_or_else(|| std::path::Path::new("."))
        .to_path_buf();
    let world_path = root
        .get("world")
        .and_then(Value::as_str)
        .ok_or("script has no world fixture")?;
    let world_file = {
        let path = std::path::Path::new(world_path);
        if path.is_absolute() {
            path.to_path_buf()
        } else {
            base.join(path)
        }
    };
    let world_raw = std::fs::read_to_string(&world_file).map_err(|error| error.to_string())?;
    let world_json: Value = serde_json::from_str(&world_raw).map_err(|error| error.to_string())?;
    let world = World::from_json(&world_json)?;

    let mission_node = root.get("mission").ok_or("script has no mission")?;
    let cookie = mission_node["cookie"].as_u64().unwrap_or(1) as u32;
    let stage = mission_node["stage"].as_i64().unwrap_or(0) as i32;
    let sides: Vec<Side> = world
        .sides
        .iter()
        .map(|side| Side {
            id: side.id,
            leader: None,
            auto_accept: true,
            active: true,
        })
        .collect();

    let mut join = JoinSession::new(join_config(root, &world, cookie, stage)?);
    let mut resume = ResumeSession::new(Config {
        grace_enabled: root["grace"]["enabled"].as_bool().unwrap_or(false),
        grace_seconds: root["grace"]["graceSeconds"].as_f64().unwrap_or(30.0),
        ..Config::default()
    });
    resume.add_mission(
        Mission {
            cookie,
            epoch: 0,
            stage,
            owner_side: None,
        },
        sides,
    );

    // Seat the script's peers exactly as the C# driver's logon/position path.
    let mut planted: Vec<(u32, i16)> = Vec::new();
    for node in root["peers"].as_array().ok_or("peers array")? {
        seat_peer(&mut join, &mut resume, node, &mut planted, 0)?;
    }

    let mut rows = Vec::new();
    for (step, action) in root["steps"]
        .as_array()
        .ok_or("steps array")?
        .iter()
        .enumerate()
    {
        let op = action["op"].as_str().ok_or("op string")?;
        let peer = action["peer"].as_u64().unwrap_or(0) as u32;
        let now_ms = action["nowMs"].as_i64().unwrap_or(0);
        let before: Vec<(u32, i16)> = resume
            .peers
            .iter()
            .flatten()
            .map(|p| (p.conn, p.ship))
            .collect();
        let mut packets: WirePackets = Vec::new();
        let receipt: Receipt = match op {
            "drop" => {
                let _ = join.leave(peer, false); // table hygiene only; the resume plane owns the wire
                let (out, receipt) = resume.disconnect(peer, false, LINK_DEAD, now_ms);
                packets = resume_packets(&out);
                receipt
            }
            "logoff" => {
                let _ = join.leave(peer, true);
                let (out, receipt) = resume.disconnect(
                    peer,
                    true,
                    allegiance_server::session::resume::wire::QSR_QUIT,
                    now_ms,
                );
                packets = resume_packets(&out);
                receipt
            }
            "rejoin" => {
                resume.accepted(peer, now_ms);
                let rejoin = Rejoin {
                    peer,
                    cookie: action["cookie"].as_u64().unwrap_or(cookie as u64) as u32,
                    name: text(&action["name"])?,
                    token: action["token"].as_u64().unwrap_or(0) as u32,
                    claimed_account: account_of(action),
                    time: action["time"].as_u64().unwrap_or(100) as u32,
                };
                let (out, receipt) = resume.rejoin(&rejoin, now_ms);
                packets = resume_packets(&out)
                    .into_iter()
                    .filter(|(_, messages)| {
                        messages
                            .iter()
                            .any(|m| u16::from_le_bytes([m[2], m[3]]) == 2)
                    })
                    .collect();
                if receipt.outcome != Outcome::Resumed {
                    // Fresh-logon fallback (the handler's next path).
                    let request = request_of(action, cookie)?;
                    let logon = join.logon(now_ms, &request);
                    packets.extend(filtered(&logon.packets, &[2]));
                    if logon.validated {
                        resume.logon_ok(peer);
                    }
                    if action["freshSeat"].as_bool() == Some(true) {
                        let side = action["side"].as_i64().unwrap_or(0) as i16;
                        join.position(peer, side);
                        let _ = join.advance(now_ms);
                        seat_from_join(&mut resume, &mut join, action, peer, &mut planted)?;
                    }
                }
                receipt
            }
            "advance" => {
                let (out, receipt) = resume.advance(now_ms);
                packets = resume_packets(&out);
                receipt
            }
            "rotate" => {
                if resume.peer_count() != 0 {
                    return Err("rotate needs every peer parked/departed".to_owned());
                }
                resume.rotate()
            }
            "seat" => seat_peer(&mut join, &mut resume, action, &mut planted, now_ms)?,
            "tryResume" => {
                let (out, receipt) = resume.rejoin(
                    &Rejoin {
                        peer,
                        cookie: action["cookie"].as_u64().unwrap_or(cookie as u64) as u32,
                        name: text(&action["name"])?,
                        token: action["token"].as_u64().unwrap_or(0) as u32,
                        claimed_account: account_of(action),
                        time: action["time"].as_u64().unwrap_or(100) as u32,
                    },
                    now_ms,
                );
                packets = resume_packets(&out)
                    .into_iter()
                    .filter(|(_, messages)| {
                        messages
                            .iter()
                            .any(|m| u16::from_le_bytes([m[2], m[3]]) == 2)
                    })
                    .collect();
                receipt
            }
            "plantStale" => resume.import_stale(),
            "depart" => {
                let (out, receipt) = resume.depart_side(peer);
                packets = resume_packets(&out);
                receipt
            }
            "snapshot" => Receipt {
                outcome: Outcome::Ignored,
                ship: None,
            },
            other => return Err(format!("unknown op {other}")),
        };
        let outcome = match op {
            "snapshot" => "snapshot",
            _ => receipt.outcome.as_str(),
        };
        let minted: Vec<Value> = resume
            .peers
            .iter()
            .flatten()
            .filter(|p| !before.iter().any(|(conn, _)| *conn == p.conn))
            .map(|p| json!({"peer": p.conn, "shipId": p.ship}))
            .collect();
        rows.push(json!({
            "op": op,
            "outcome": outcome,
            "packets": packet_rows(&packets),
            "state": state_row(&resume, &planted),
            "step": step,
            "minted": minted,
        }));
    }
    serde_json::to_string_pretty(&Value::Array(rows)).map_err(|e| e.to_string())
}

fn join_config(root: &Value, world: &World, cookie: u32, stage: i32) -> Result<JoinConfig, String> {
    let mut logon = admission::Config::default();
    for map in root["maps"].as_array().into_iter().flatten() {
        logon.maps.push(MapRecord {
            file_name: text(&map["file"])?,
            friendly_name: text(&map["friendly"])?,
            teams: map["teams"].as_i64().unwrap_or(0) as i32,
        });
    }
    let mission = JoinMission {
        cookie,
        over: stage == STAGE_OVER,
        password: String::new(),
        stage,
        sides: world.sides.clone(),
        squad_game: false,
        max_players_per_team: root["maxPlayersPerTeam"].as_i64().unwrap_or(100) as i32,
        max_team_imbalance: root["maxTeamImbalance"].as_i64().unwrap_or(0x7ffe) as i32,
        lock_sides: false,
        require_invitation: false,
        allow_defections: false,
        invited: Vec::new(),
    };
    logon.reserved_ship_ids = world.npcs.iter().map(|npc| npc.id).collect();
    logon.always_refuse_duplicate_logons = false;
    Ok(JoinConfig {
        world: world.clone(),
        missions: vec![mission],
        maps: logon.maps.clone(),
        logon,
        side_select_auto_seat_seconds: 0.0,
        quick_play_balance: false,
    })
}

fn request_of(action: &Value, cookie: u32) -> Result<Request, String> {
    Ok(Request {
        peer: action["peer"].as_u64().unwrap_or(0) as u32,
        character_name: Some(text(&action["name"])?),
        dw_cookie: action["cookie"].as_u64().unwrap_or(cookie as u64) as u32,
        fedsrv_ver: admission::MSG_VER,
        crc_file_list: -1,
        time: action["time"].as_u64().unwrap_or(100) as u32,
        ..Request::default()
    })
}

fn seat_from_join(
    resume: &mut ResumeSession,
    join: &mut JoinSession,
    node: &Value,
    peer: u32,
    planted: &mut Vec<(u32, i16)>,
) -> Result<(), String> {
    let snapshot = join.snapshot();
    let seat = snapshot
        .seats
        .iter()
        .find(|seat| seat.peer == peer)
        .ok_or_else(|| format!("peer {peer} did not seat"))?
        .clone();
    resume.seat(
        Seat {
            peer,
            ship: seat.ship_id,
            name: seat.name.clone(),
            side: seat.side_id,
            sector: seat.sector_id,
            station: if seat.station_id < 0 {
                None
            } else {
                Some(seat.station_id)
            },
            hull: seat.hull_id,
            token: node["token"].as_u64().unwrap_or(0) as u32,
            ready: false,
            account: account_of(node),
            wallet: node["wallet"].as_i64().unwrap_or(0),
            value: 0,
            controls_neutral: true,
        },
        0,
    );
    resume.plant_cache(peer, seat.ship_id);
    planted.push((peer, seat.ship_id));
    Ok(())
}

fn seat_peer(
    join: &mut JoinSession,
    resume: &mut ResumeSession,
    node: &Value,
    planted: &mut Vec<(u32, i16)>,
    now_ms: i64,
) -> Result<Receipt, String> {
    let peer = node["peer"].as_u64().unwrap_or(0) as u32;
    let cookie = node["cookie"].as_u64().unwrap_or(1) as u32;
    // The real handler tries the parked seat BEFORE the fresh-logon machinery:
    // a new client that picks a parked name with the wrong token is a counted
    // refusal even though it then logs on normally.
    resume.accepted(peer, now_ms);
    let rejoin = Rejoin {
        peer,
        cookie,
        name: text(&node["name"])?,
        token: node["token"].as_u64().unwrap_or(0) as u32,
        claimed_account: account_of(node),
        time: node["time"].as_u64().unwrap_or(100) as u32,
    };
    let (_, receipt) = resume.rejoin(&rejoin, now_ms);
    if receipt.outcome == Outcome::Resumed {
        return Ok(receipt);
    }
    join.peer_joined(peer, now_ms);
    let request = request_of(node, cookie)?;
    let result = join.logon(now_ms, &request);
    if !result.validated {
        return Err(format!("peer {peer} logon refused: {:?}", result.refusal));
    }
    resume.logon_ok(peer);
    join.position(peer, node["side"].as_i64().unwrap_or(0) as i16);
    let _ = join.advance(now_ms);
    seat_from_join(resume, join, node, peer, planted)?;
    Ok(Receipt {
        outcome: Outcome::Seated,
        ship: None,
    })
}

fn account_of(node: &Value) -> Option<Account> {
    node.get("account")
        .and_then(Value::as_str)
        .filter(|account| !account.is_empty())
        .map(|account| Account {
            account: account.to_owned(),
        })
}

/// One outbound packet flattened to (recipient, message bytes), so the join
/// plane's and the resume plane's packets share one canonical row shape.
type WirePackets = Vec<(u32, Vec<Vec<u8>>)>;

fn resume_packets(packets: &[allegiance_server::session::resume::Packet]) -> WirePackets {
    packets
        .iter()
        .map(|packet| (packet.recipient, packet.messages.clone()))
        .collect()
}

fn filtered(packets: &[allegiance_server::session::join::Packet], ids: &[i64]) -> WirePackets {
    packets
        .iter()
        .filter(|packet| {
            packet.messages.iter().any(|message| {
                ids.iter()
                    .any(|id| *id as u16 == u16::from_le_bytes([message[2], message[3]]))
            })
        })
        .map(|packet| (packet.recipient, packet.messages.clone()))
        .collect()
}

fn packet_rows(packets: &WirePackets) -> Vec<Value> {
    packets
        .iter()
        .map(|(recipient, messages)| {
            let rows: Vec<Value> = messages
                .iter()
                .map(|message| {
                    let fmid = u16::from_le_bytes([message[2], message[3]]);
                    json!({"fmid": fmid, "hex": hex(message)})
                })
                .collect();
            json!({"messages": rows, "recipient": recipient})
        })
        .collect()
}

fn state_row(resume: &ResumeSession, planted: &[(u32, i16)]) -> Value {
    let mission = resume.mission();
    let seats: Vec<Value> = resume
        .peers
        .iter()
        .flatten()
        .filter_map(|peer| {
            let ship = resume.ships.get(&peer.ship)?;
            Some(json!({
                "peer": peer.conn,
                "shipId": ship.id,
                "name": peer.name,
                "sideId": ship.side.unwrap_or(SIDE_TEAM_LOBBY),
                "stationId": ship.station.unwrap_or(-1),
                "mission": ship.cookie,
                "ready": peer.ready,
                "controlsNeutral": ship.controls_neutral,
                "account": peer.account.as_ref().map(|a| a.account.clone()),
                "preLogon": false,
            }))
        })
        .collect();
    let sides: Vec<Value> = resume
        .sides
        .values()
        .map(|side| {
            json!({
                "id": side.id,
                "leader": side.leader,
                "autoAccept": side.auto_accept,
                "active": side.active,
                "ready": false,
            })
        })
        .collect();
    let leases: Vec<Value> = resume
        .leases
        .iter()
        .map(|lease: &Lease| {
            json!({
                "cookie": lease.cookie,
                "name": lease.name,
                "shipId": lease.ship,
                "token": lease.token,
                "expiresMs": lease.expires_ms,
                "reason": lease.reason,
                "ready": lease.ready,
                "account": lease.account.as_ref().map(|a| a.account.clone()),
            })
        })
        .collect();
    let mut latches = Vec::new();
    for (recipient, ship) in planted {
        let contains = |set: &[(u32, i16)]| set.iter().any(|(r, s)| r == recipient && s == ship);
        if contains(&resume.caches.teammate_export) {
            latches.push(format!("teammateExport:{recipient}:{ship}"));
        }
        if contains(&resume.caches.player_info) {
            latches.push(format!("playerInfo:{recipient}:{ship}"));
        }
        if resume.caches.detected.contains(ship) {
            latches.push(format!("detected:{ship}"));
        }
        if resume.caches.cross_status.iter().any(|(_, s)| s == ship) {
            latches.push(format!("crossStatus:{ship}"));
        }
        if resume.caches.loadout.contains(ship) {
            latches.push(format!("loadout:{ship}"));
        }
    }
    let seated: Vec<u32> = resume
        .peers
        .iter()
        .flatten()
        .map(|peer| peer.conn)
        .collect();
    let pending: Vec<Value> = resume
        .pending
        .iter()
        .filter(|(peer, _)| !seated.contains(peer))
        .map(|(peer, _)| json!({"peer": peer}))
        .collect();
    let mut ship_ids: Vec<i16> = resume
        .ships
        .values()
        .filter(|ship| ship.alive)
        .map(|ship| ship.id)
        .collect();
    ship_ids.extend(resume.leases.iter().map(|lease| lease.ship));
    ship_ids.sort_unstable();
    ship_ids.dedup();
    json!({
        "owner": mission.and_then(|m| m.owner_side),
        "stage": mission.map(|m| m.stage).unwrap_or(-1),
        "sides": sides,
        "seats": seats,
        "leases": leases,
        "latches": latches,
        "counters": {
            "parked": resume.counters.parked,
            "resumed": resume.counters.resumed,
            "expired": resume.counters.expired,
            "refused": resume.counters.refused,
        },
        "pending": pending,
        "shipIds": ship_ids,
    })
}

fn text(node: &Value) -> Result<String, String> {
    node.as_str()
        .map(str::to_owned)
        .ok_or_else(|| format!("expected string, got {node}"))
}

fn hex(bytes: &[u8]) -> String {
    let mut out = String::with_capacity(bytes.len() * 2);
    for byte in bytes {
        out.push_str(&format!("{byte:02x}"));
    }
    out
}
