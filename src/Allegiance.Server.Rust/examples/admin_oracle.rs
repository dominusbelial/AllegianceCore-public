//! RS-H65 proof driver — the Rust arm of the admin/process differential.
//!
//! Replays one scripted admin action script through the `service::admin`
//! plane over the same world facts the C# arm's production server holds
//! (the scenario's `world` block — verified by the console-text comparison
//! itself), against the same fake lobby (`tools/rs-admin-oracle/fake_lobby.py`),
//! and writes the observable outcomes (`<out>/driver.json`: per step the
//! console lines, the ordered outbound packets as raw hex per message and the
//! plane state). The C# arm (`tools/rs-admin-oracle/Program.cs`, reflection
//! over the unchanged production server) runs the same script; `check.py`
//! compares them.
//!
//! ```sh
//! cargo run --locked --example admin_oracle -- \
//!     --scenario .scratch/rs-h65/console.json --lobby http://127.0.0.1:PORT/ \
//!     --out .scratch/rs-h65/rust
//! ```
//!
//! Negative controls (item 4): `--mutant apply-unauthorized` applies a
//! relocate a non-privileged sender issued (the gate refused it);
//! `--mutant skip-delete` drops the directory client before the drain, so
//! the SIGTERM skips the deregistration DELETE. Production code never sets
//! either.

use allegiance_server::service::admin::console;
use allegiance_server::service::admin::drain::Trigger;
use allegiance_server::service::admin::{
    Admin, AdminCheatsConfig, Effects, Mission, Peer, SecretSources, Sector, Side, World,
};
use allegiance_server::service::directory::client::{Client, HttpTransport, Payload, Settings};
use serde_json::{Value, json};
use std::path::Path;

fn main() {
    let mut scenario = String::new();
    let mut lobby = String::new();
    let mut out = String::new();
    let mut mutant: Option<String> = None;
    let args: Vec<String> = std::env::args().skip(1).collect();
    let mut index = 0;
    while index < args.len() {
        let value = args
            .get(index + 1)
            .unwrap_or_else(|| panic!("{} needs a value", args[index]));
        match args[index].as_str() {
            "--scenario" => scenario = value.clone(),
            "--lobby" => lobby = value.clone(),
            "--out" => out = value.clone(),
            "--mutant" => mutant = Some(value.clone()),
            other => panic!("unknown argument {other}"),
        }
        index += 2;
    }
    let script: Value =
        serde_json::from_str(&std::fs::read_to_string(&scenario).expect("scenario reads"))
            .expect("scenario is JSON");
    let steps = script["steps"].as_array().expect("steps").clone();
    let want_lobby = script["lobby"].as_bool().unwrap_or(false);
    let mutant = mutant.unwrap_or_default();

    // The world facts (mirrored by the C# arm's booted server; the console
    // text comparison is the verification).
    let missions: Vec<Mission> = script["world"]["missions"]
        .as_array()
        .map(|list| {
            list.iter()
                .map(|m| Mission {
                    name: m["name"].as_str().unwrap().to_owned(),
                    stage: m["stage"].as_str().unwrap().to_owned(),
                    not_started: m["notStarted"].as_bool().unwrap_or(false),
                    sides: m["sides"]
                        .as_array()
                        .map(|sides| {
                            sides
                                .iter()
                                .map(|s| Side {
                                    id: s["id"].as_i64().unwrap() as i16,
                                    name: s["name"].as_str().unwrap().to_owned(),
                                })
                                .collect()
                        })
                        .unwrap_or_default(),
                    sectors: m["sectors"]
                        .as_array()
                        .map(|sectors| {
                            sectors
                                .iter()
                                .map(|s| Sector {
                                    id: s["id"].as_i64().unwrap() as i16,
                                    name: s["name"].as_str().unwrap().to_owned(),
                                })
                                .collect()
                        })
                        .unwrap_or_default(),
                })
                .collect()
        })
        .unwrap_or_default();
    let mut peers: Vec<Peer> = script["world"]["peers"]
        .as_array()
        .map(|list| {
            list.iter()
                .map(|p| Peer {
                    id: p["id"].as_u64().unwrap() as u32,
                    name: p["name"].as_str().unwrap().to_owned(),
                    ship_id: p["shipId"].as_i64().unwrap() as i16,
                    side_id: p["sideId"].as_i64().unwrap() as i16,
                    side_name: p["sideName"].as_str().unwrap_or_default().to_owned(),
                    station_id: p["stationId"].as_i64().map(|v| v as i16),
                    aboard: p["aboard"].as_bool().unwrap_or(false),
                    dead: p["dead"].as_bool().unwrap_or(false),
                    mission: p["mission"].as_u64().map(|v| v as usize),
                    sector_id: p["sectorId"].as_i64().map(|v| v as i16),
                    sector_name: p["sectorName"].as_str().unwrap_or_default().to_owned(),
                    pending: p["pending"].as_bool().unwrap_or(false),
                    loopback: p["loopback"].as_bool().unwrap_or(false),
                    harness: p["harness"].as_bool().unwrap_or(false),
                })
                .collect()
        })
        .unwrap_or_default();
    // The per-side home facts the map's spawn gives a seated ship
    // (sector + station), keyed by side id.
    let homes: std::collections::BTreeMap<i64, (i16, String, i16)> = script["world"]["homes"]
        .as_object()
        .map(|map| {
            map.iter()
                .map(|(key, home)| {
                    (
                        key.parse().expect("side key"),
                        (
                            home["sectorId"].as_i64().unwrap() as i16,
                            home["sectorName"].as_str().unwrap().to_owned(),
                            home["stationId"].as_i64().unwrap() as i16,
                        ),
                    )
                })
                .collect()
        })
        .unwrap_or_default();

    let admin_cfg = AdminCheatsConfig {
        enabled: script["config"]["adminCheats"]["enabled"]
            .as_bool()
            .unwrap_or(false),
        allow_names: script["config"]["adminCheats"]["allowNames"]
            .as_array()
            .map(|names| {
                names
                    .iter()
                    .map(|n| n.as_str().unwrap().to_owned())
                    .collect()
            })
            .unwrap_or_default(),
        secret: script["config"]["adminCheats"]["secret"]
            .as_str()
            .map(|s| s.to_owned()),
    };
    let t0 = script["world"]["t0Ms"].as_i64().unwrap_or(0);
    let mut admin: Admin<HttpTransport> =
        Admin::new(t0, SecretSources::default(), admin_cfg, Default::default());
    // The mission skill rows `PrintRequestedSkills` writes (the oracle
    // scenarios record no skills: every counter is zero).
    let skill_match = script["world"]["skillMatch"].as_i64().unwrap_or(1);
    admin.set_skill_rows(
        missions
            .iter()
            .map(
                |m| allegiance_server::service::admin::skills::MissionSkills {
                    match_number: skill_match,
                    sides: m
                        .sides
                        .iter()
                        .map(|s| allegiance_server::service::admin::skills::SideSkills {
                            side: s.id,
                            ..Default::default()
                        })
                        .collect(),
                },
            )
            .collect(),
    );
    if want_lobby {
        let transport =
            HttpTransport::new(&lobby, std::time::Duration::from_secs(5)).expect("lobby url");
        let client = Client::new(
            Settings {
                url: lobby.clone(),
                display_name: "RS-H65 Test Server".to_owned(),
                public_address: "server.invalid".to_owned(),
                heartbeat_interval_seconds: 25,
                publish_player_names: false,
                minimum_client_version: None,
                location: "Test lattice".to_owned(),
            },
            Payload::default(),
            transport,
        );
        admin.set_directory(client);
    }
    let status = console::Status::default();

    let mut rows: Vec<Value> = Vec::new();
    let mut timescale = 1.0f64;
    for (step, action) in steps.iter().enumerate() {
        let op = action["op"].as_str().expect("step op");
        // The plane clock is absolute; the scenario's nowMs is relative to t0.
        let now_ms = t0 + action["nowMs"].as_i64().unwrap_or(0);
        let mut effects = Effects::default();
        let mut note = serde_json::Map::new();
        let world = World {
            peers: &peers,
            missions: &missions,
            local_training: false,
        };
        match op {
            "join" => {}
            "logon" => {
                if let Some(name) = action["name"].as_str() {
                    for peer in peers.iter_mut() {
                        if peer.id == action["peer"].as_u64().unwrap() as u32 {
                            peer.pending = true;
                            peer.name = name.to_owned();
                        }
                    }
                }
            }
            "position" => {
                if let Some(side) = action["sideId"].as_i64() {
                    for peer in peers.iter_mut() {
                        if peer.id == action["peer"].as_u64().unwrap() as u32 {
                            peer.side_id = side as i16;
                        }
                    }
                }
            }
            "advance" => {
                // AdvanceSideSelection seats the pending peers on their side's
                // home (the map spawns them docked at the home station).
                for peer in peers.iter_mut() {
                    if peer.pending {
                        peer.pending = false;
                        peer.side_name = missions
                            .get(peer.mission.unwrap_or(0))
                            .and_then(|m| m.sides.iter().find(|s| s.id == peer.side_id))
                            .map(|s| s.name.clone())
                            .unwrap_or_else(|| "lobby".to_owned());
                        if let Some((sector_id, sector_name, station)) =
                            homes.get(&i64::from(peer.side_id))
                        {
                            peer.sector_id = Some(*sector_id);
                            peer.sector_name = sector_name.clone();
                            peer.station_id = Some(*station);
                        }
                    }
                }
            }
            "console" => {
                let line = subst(&peers, action["line"].as_str().expect("console line"));
                admin.console.request(&line);
                effects = admin.process(&world, &status, now_ms);
            }
            "chat" => {
                let peer_id = action["peer"].as_u64().unwrap() as u32;
                let message = subst(&peers, action["message"].as_str().expect("chat message"));
                let fact = peers
                    .iter()
                    .find(|p| p.id == peer_id)
                    .cloned()
                    .expect("peer");
                let (outcome, chat_effects) = admin.chat(&fact, &world, &message);
                // Item-4 mutant: apply a relocate the gate REFUSED (an
                // unauthorized cheat that takes effect).
                if mutant == "apply-unauthorized" && !outcome.consumed {
                    apply_mutant_relocate(
                        &mut effects,
                        &mut peers,
                        &missions,
                        peer_id,
                        fact.ship_id,
                        &message,
                    );
                }
                effects = merge(effects, chat_effects);
                // The cheat-gate outcome (the C# arm records the same shape):
                // the ordinary relay itself belongs to the RS-H55 plane and is
                // excluded from the packet comparison; the admin replies' raw
                // bytes are compared.
                let reply_hex: Vec<String> = effects
                    .frames
                    .iter()
                    .map(|frame| {
                        frame.bytes[..frame.bytes.len() - 4]
                            .iter()
                            .map(|b| format!("{b:02x}"))
                            .collect::<String>()
                    })
                    .collect();
                note.insert(
                    "chatOutcome".into(),
                    json!({ "relayed": !outcome.consumed, "replyHex": reply_hex }),
                );
            }
            "view" => {
                let peer_id = action["peer"].as_u64().unwrap() as u32;
                let outcome =
                    admin.view_cluster(peer_id, action["sector"].as_i64().unwrap() as i16, &world);
                note.insert("viewOutcome".into(), json!(format!("{outcome:?}")));
            }
            "skills" => {
                // `PrintRequestedSkills` on the next simulation pass: the
                // latched request emits the mission skill rows now.
                effects.console = admin.skills_print();
                note.insert("skillsEmitted".into(), json!(!effects.console.is_empty()));
            }
            "shutdown" => {
                if want_lobby {
                    // One register cycle so the drain's DELETE has an id/token
                    // path (the fake lobby answers the pair).
                    if let Some(client) = admin.drain.client.as_mut() {
                        client.tick(now_ms, false);
                    }
                }
                admin.drain.request(Trigger::Sigterm, now_ms);
                if mutant == "skip-delete" {
                    // Item-4 mutant: the SIGTERM drain skips the directory
                    // DELETE (the client is dropped before the drain runs).
                    admin.drain.client = None;
                }
                admin.drain.run(
                    &peers.iter().map(|p| p.id).collect::<Vec<u32>>(),
                    0,
                    0,
                    &mut effects,
                );
                note.insert(
                    "drainSteps".into(),
                    json!(
                        admin
                            .drain
                            .steps
                            .iter()
                            .map(|s| format!("{s:?}"))
                            .collect::<Vec<_>>()
                    ),
                );
                if let Some(outcome) = admin.drain.deregister {
                    note.insert("deregister".into(), json!(outcome.as_str()));
                }
            }
            other => panic!("unknown op {other}"),
        }
        if let Some(scale) = effects.timescale {
            timescale = scale as f64;
        }
        // Apply the effects to the mirrored facts, exactly where the C#
        // server applies them to the world.
        if !effects.booted.is_empty() {
            // BootAdminPlayer releases the peer: it leaves the roster.
            peers.retain(|p| !effects.booted.contains(&p.id));
        }
        for ship in effects.dock_cleared.iter() {
            if let Some(peer) = peers.iter_mut().find(|p| p.ship_id == *ship) {
                peer.station_id = None;
            }
        }
        for relocation in effects.relocations.iter() {
            if let Some(peer) = peers.iter_mut().find(|p| p.ship_id == relocation.ship_id) {
                peer.station_id = None;
                peer.sector_id = Some(relocation.sector_id);
                peer.sector_name = missions
                    .get(relocation.mission)
                    .and_then(|m| m.sectors.iter().find(|s| s.id == relocation.sector_id))
                    .map(|s| s.name.clone())
                    .unwrap_or_default();
            }
        }
        let mut state = serde_json::Map::new();
        state.insert(
            "seats".into(),
            json!(
                peers
                    .iter()
                    .filter(|p| !p.pending)
                    .map(|p| json!({
                        "peer": p.id,
                        "shipId": p.ship_id,
                        "sideId": p.side_id,
                        "sectorId": p.sector_id.unwrap_or(-1),
                        "stationId": p.station_id,
                        "dead": p.dead,
                        "aboard": p.aboard,
                    }))
                    .collect::<Vec<_>>()
            ),
        );
        state.insert(
            "spectate".into(),
            json!(
                admin
                    .spectate
                    .sectors()
                    .iter()
                    .map(|(k, v)| (k.to_string(), *v))
                    .collect::<std::collections::BTreeMap<_, _>>()
            ),
        );
        state.insert("authenticated".into(), json!(admin.cheats.authenticated()));
        state.insert("timescale".into(), json!(timescale));
        state.insert(
            "techOverrides".into(),
            json!(
                admin
                    .console
                    .tech_overrides()
                    .iter()
                    .flat_map(|(game, bits)| {
                        bits.iter()
                            .map(move |((side, bit), on)| (format!("{game}:{side}:{bit}"), *on))
                    })
                    .collect::<std::collections::BTreeMap<_, _>>()
            ),
        );
        for (key, value) in note {
            state.insert(key, value);
        }
        rows.push(json!({
            "op": op,
            "step": step,
            "console": effects.console,
            "packets": effects.frames.iter().map(|frame| json!({
                "recipient": frame.peer,
                "messages": unpack(frame.bytes.as_slice()),
            })).collect::<Vec<_>>(),
            "state": Value::Object(state),
        }));
    }
    let out_dir = Path::new(&out);
    std::fs::create_dir_all(out_dir).unwrap();
    std::fs::write(
        out_dir.join("driver.json"),
        serde_json::to_string_pretty(&rows).unwrap(),
    )
    .unwrap();
}

/// The <c>$ship:&lt;peer&gt;</c> placeholder substitution (the seated ship id
/// the mirrored fact holds; the C# arm reads the live value).
fn subst(peers: &[Peer], text: &str) -> String {
    let mut result = text.to_owned();
    let mut index = 0;
    while let Some(found) = result[index..].find('$') {
        let start = index + found;
        if !result[start..].starts_with("$ship:") {
            index = start + 1;
            continue;
        }
        let digits_at = start + "$ship:".len();
        let mut end = digits_at;
        while result[end..].starts_with(|c: char| c.is_ascii_digit()) {
            end += 1;
        }
        let peer: u32 = result[digits_at..end].parse().expect("$ship:<peer>");
        let ship = peers
            .iter()
            .find(|p| p.id == peer)
            .map(|p| p.ship_id.to_string())
            .unwrap_or_else(|| "-1".to_owned());
        result.replace_range(start..end, &ship);
        index = start + ship.len();
    }
    result
}

/// The item-4 mutant: a relocate the cheat gate refused is applied anyway.
fn apply_mutant_relocate(
    effects: &mut Effects,
    peers: &mut [Peer],
    missions: &[Mission],
    peer_id: u32,
    sender_ship: i16,
    message: &str,
) {
    let Some(rest) = message
        .trim()
        .strip_prefix("relocate")
        .or_else(|| message.trim().strip_prefix("Relocate"))
    else {
        return;
    };
    let parts: Vec<&str> = rest.split_whitespace().collect();
    if parts.len() < 5 {
        return;
    }
    let (Ok(ship), Ok(sector), Ok(x), Ok(y), Ok(z)) = (
        parts[0].parse::<i16>(),
        parts[1].parse::<i16>(),
        parts[2].parse::<f32>(),
        parts[3].parse::<f32>(),
        parts[4].parse::<f32>(),
    ) else {
        return;
    };
    if let Some(target) = peers.iter_mut().find(|p| p.ship_id == ship) {
        target.sector_id = Some(sector);
        target.sector_name = missions
            .get(target.mission.unwrap_or(0))
            .and_then(|m| m.sectors.iter().find(|s| s.id == sector))
            .map(|s| s.name.clone())
            .unwrap_or_default();
    }
    effects
        .relocations
        .push(allegiance_server::service::admin::Relocation {
            ship_id: ship,
            mission: 0,
            sector_id: sector,
            x,
            y,
            z,
            facing: None,
        });
    effects.frames.push(
        allegiance_server::service::admin::cheats::admin_reply_frame(
            peer_id,
            sender_ship,
            &format!("relocate: ship {ship} -> sector {sector} (MUTANT applied)"),
        ),
    );
}

fn merge(mut a: Effects, b: Effects) -> Effects {
    a.console.extend(b.console);
    a.frames.extend(b.frames);
    a.booted.extend(b.booted);
    a.relocations.extend(b.relocations);
    a.dock_cleared.extend(b.dock_cleared);
    if b.timescale.is_some() {
        a.timescale = b.timescale;
    }
    a.guess_failures.extend(b.guess_failures);
    a.guess_successes.extend(b.guess_successes);
    a.closes.extend(b.closes);
    a.skills_requested |= b.skills_requested;
    a
}

/// The frame's messages (header + payload each), the C# capture's shape.
fn unpack(bytes: &[u8]) -> Vec<Value> {
    let Ok(frame) = allegiance_server::wire::frame::Frame::unpack(bytes) else {
        return Vec::new();
    };
    frame
        .messages()
        .map(|message| {
            let header =
                allegiance_server::wire::frame::Header::read(message).expect("message header");
            json!({
                "fmid": header.fmid,
                "hex": message.iter().map(|b| format!("{b:02x}")).collect::<String>(),
            })
        })
        .collect()
}
