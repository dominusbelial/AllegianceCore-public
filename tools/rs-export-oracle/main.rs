//! RS-H61 export differential driver (Rust arm).
//!
//! Runs a scripted tape against `broadcast::export` and prints the canonical
//! per-recipient frame trace that `tools/rs-export-oracle/check.py` compares
//! against the C# arm's trace (`tools/rs-export-oracle/Program.cs`).
//!
//!      cargo run --locked --example export_oracle -- <tape.json>
//!
//! Each step opens ONE RS-H60 publisher snapshot, runs the export sweeps in the
//! C# per-tick order (ship identity, mines, discovery, ship status), completes
//! the snapshot and drains the publisher sink. The trace is the ordered list of
//! frames the sink received: `step= tick= peer= idx= fmid= hex=`.
//!
//! The tape's world is synthetic (no corpus, no private data), which is what the
//! C# arm builds too, so the two arms are byte-comparable.

use std::collections::HashMap;
use std::fs;
use std::sync::{Arc, Mutex};

use serde_json::Value;

use allegiance_server::broadcast::export::{
    Asteroid, BuildingEffectView, Config, ExportSweeper, Mine, MissionScore, ModelRef, Peer, Probe,
    Ship, Station, Treasure, Warp, World,
};
use allegiance_server::broadcast::publisher::{Offer, Options, Publisher, SendFailure};
use allegiance_server::visibility::state::SideVisibility;
use allegiance_server::wire::export::{AsteroidRecord, StationRecord, WarpRecord};

fn name13(text: &str) -> [u8; 13] {
    let mut out = [0u8; 13];
    let bytes = text.as_bytes();
    let n = bytes.len().min(12);
    out[..n].copy_from_slice(&bytes[..n]);
    out
}

fn name25(text: &str) -> [u8; 25] {
    let mut out = [0u8; 25];
    let bytes = text.as_bytes();
    let n = bytes.len().min(24);
    out[..n].copy_from_slice(&bytes[..n]);
    out
}

fn vec3(value: &Value) -> [f32; 3] {
    let array = value.as_array().expect("vec3");
    [
        array[0].as_f64().unwrap() as f32,
        array[1].as_f64().unwrap() as f32,
        array[2].as_f64().unwrap() as f32,
    ]
}

fn vec4(value: &Value) -> [f32; 4] {
    let array = value.as_array().expect("vec4");
    [
        array[0].as_f64().unwrap() as f32,
        array[1].as_f64().unwrap() as f32,
        array[2].as_f64().unwrap() as f32,
        array[3].as_f64().unwrap() as f32,
    ]
}

fn side_of(value: &Value) -> Option<i16> {
    value.as_i64().map(|v| v as i16)
}

fn build_world(root: &Value) -> World {
    let mut world = World::default();
    let sides = root["sides"].as_u64().unwrap_or(2) as i16;
    for side in 0..sides {
        world.sides.push(side);
    }
    world.stage_started = root["stage"].as_str().unwrap_or("started") == "started";
    world.tick = root["tick"].as_i64().unwrap_or(0);

    for el in root["ships"].as_array().into_iter().flatten() {
        let mut ship = Ship::new(
            el["id"].as_i64().unwrap() as i16,
            side_of(&el["side"]),
            el["sector"].as_u64().unwrap_or(0) as usize,
            el["hull"].as_i64().unwrap_or(0) as i16,
        );
        ship.pilot_type = el["pilot"].as_u64().unwrap_or(10) as u8;
        ship.cloaked = el["cloak"].as_f64().unwrap_or(0.0) != 0.0;
        ship.station_id = el["station"].as_i64().map(|v| v as i16);
        ship.parent_id = el["parent"].as_i64().map(|v| v as i16);
        ship.npc = el["npc"].as_bool().unwrap_or(false);
        ship.turret = el["turret"].as_bool().unwrap_or(false);
        ship.drone_type_id = el["drone"].as_i64().map(|v| v as i16);
        ship.kill_bonus = el["exp"].as_f64().unwrap_or(0.0) as f32;
        ship.loadout_version = el["loadout"].as_i64().unwrap_or(0);
        ship.vis = SideVisibility::new(false);
        for part in el["parts"].as_array().into_iter().flatten() {
            ship.parts
                .push(allegiance_server::broadcast::export::encode::Part {
                    part_id: part["part"].as_i64().unwrap() as i16,
                    amount: part["amount"].as_i64().unwrap() as i16,
                    mount_id: part["mount"].as_u64().unwrap() as u8,
                });
        }
        world.ships.push(ship);
    }
    for el in root["peers"].as_array().into_iter().flatten() {
        world.peers.push(Peer {
            conn: el["conn"].as_u64().unwrap() as u32,
            ship: world
                .ships
                .iter()
                .position(|s| s.id == el["ship"].as_i64().unwrap() as i16)
                .expect("peer ship id"),
            sector: el["sector"].as_u64().unwrap_or(0) as usize,
            side: side_of(&el["side"]),
            name: name25(el["name"].as_str().unwrap_or("")),
        });
    }
    for el in root["stations"].as_array().into_iter().flatten() {
        let record = StationRecord {
            position: vec3(&el["position"]),
            up: vec3(&el["up"]),
            forward: vec3(&el["forward"]),
            rotation: vec4(&el["rotation"]),
            cluster_id: el["sector"].as_u64().unwrap_or(0) as i16,
            side_id: el["side"].as_i64().unwrap_or(-1) as i16,
            station_id: el["id"].as_i64().unwrap() as i16,
            station_type_id: el["type"].as_i64().unwrap_or(0) as i16,
            bp_hull: el["bp_hull"].as_u64().unwrap_or(0) as u8,
            bp_shield: el["bp_shield"].as_u64().unwrap_or(0) as u8,
            name: name25(el["name"].as_str().unwrap_or("")),
        };
        world.stations.push(Station {
            data: record,
            vis: SideVisibility::new(false),
            stale_rock_sides: el["stale"]
                .as_array()
                .into_iter()
                .flatten()
                .map(|v| v.as_i64().unwrap() as i16)
                .collect(),
            consumed_asteroid: el["consumed"].as_i64().map(|v| v as i16),
        });
    }
    for el in root["asteroids"].as_array().into_iter().flatten() {
        let record = AsteroidRecord {
            signature: el["signature"].as_f64().unwrap_or(0.0) as f32,
            position: vec3(&el["position"]),
            up: [0.0, 1.0, 0.0],
            forward: [1.0, 0.0, 0.0],
            rotation: [0.0, 0.0, 0.0, 1.0],
            ore: el["ore"].as_f64().unwrap_or(0.0) as f32,
            ore_max: el["ore_max"].as_f64().unwrap_or(0.0) as f32,
            aabm_capabilities: el["aabm"].as_i64().unwrap_or(0) as i16,
            asteroid_id: el["id"].as_i64().unwrap() as i16,
            hit_points: el["hp"].as_f64().unwrap_or(0.0) as f32,
            radius: el["radius"].as_i64().unwrap_or(0) as i16,
            model_name: name13(el["model"].as_str().unwrap_or("")),
            texture_name: name13(el["texture"].as_str().unwrap_or("")),
            icon_name: name13(el["icon"].as_str().unwrap_or("")),
            cluster_id: el["sector"].as_u64().unwrap_or(0) as i16,
            name: name25(el["name"].as_str().unwrap_or("")),
            fraction: el["fraction"].as_u64().unwrap_or(0) as u8,
        };
        let effect = el["effect"].as_object().map(|_| BuildingEffectView {
            time_start_ms: el["effect"]["time"].as_f64().unwrap_or(0.0) as u32,
            radius_asteroid: el["effect"]["radius_asteroid"].as_f64().unwrap_or(0.0) as f32,
            radius_station: el["effect"]["radius_station"].as_f64().unwrap_or(0.0) as f32,
            position_start: vec3(&el["effect"]["position_start"]),
            position_stop: vec3(&el["effect"]["position_stop"]),
            cluster_id: el["effect"]["cluster"].as_i64().unwrap_or(0) as i16,
            asteroid_id: el["effect"]["asteroid"].as_i64().unwrap_or(0) as i16,
            color: vec4(&el["effect"]["color"]),
        });
        world.asteroids.push(Asteroid {
            data: record,
            vis: SideVisibility::new(false),
            building_effect: effect,
        });
    }
    for el in root["warps"].as_array().into_iter().flatten() {
        let record = WarpRecord {
            warp_id: el["id"].as_i64().unwrap() as i16,
            destination_id: el["destination"].as_i64().unwrap_or(0) as i16,
            radius: el["radius"].as_i64().unwrap_or(0) as i16,
            texture_name: name13(el["texture"].as_str().unwrap_or("")),
            icon_name: name13(el["icon"].as_str().unwrap_or("")),
            name: name25(el["name"].as_str().unwrap_or("")),
            position: vec3(&el["position"]),
            forward: [1.0, 0.0, 0.0],
            rotation: [0.0, 0.0, 0.0, 1.0],
            signature: el["signature"].as_f64().unwrap_or(0.0) as f32,
            cluster_id: el["sector"].as_u64().unwrap_or(0) as i16,
        };
        world.warps.push(Warp {
            data: record,
            vis: SideVisibility::new(false),
        });
    }
    for el in root["probes"].as_array().into_iter().flatten() {
        let target = el["target"].as_array().map(|pair| {
            (
                pair[0].as_i64().unwrap() as i16,
                pair[1].as_i64().unwrap() as i16,
            )
        });
        world.probes.push(Probe {
            id: el["id"].as_i64().unwrap() as i16,
            side: side_of(&el["side"]),
            sector: el["sector"].as_u64().unwrap_or(0) as usize,
            position: vec3(&el["position"]),
            type_id: el["type"].as_i64().unwrap_or(0) as i16,
            launcher: el["launcher"].as_i64().map(|v| v as i16),
            target,
            vis: SideVisibility::new(false),
        });
    }
    for el in root["mines"].as_array().into_iter().flatten() {
        let launcher = el["launcher"].as_i64().map(|v| v as i16);
        // `Mine.SideId = (launcher as Ship)?.SideId` (`Mine.cs:106-109`).
        let side =
            launcher.and_then(|id| world.ships.iter().find(|s| s.id == id).and_then(|s| s.side));
        world.mines.push(Mine {
            id: el["id"].as_i64().unwrap() as i16,
            side,
            sector: el["sector"].as_u64().unwrap_or(0) as usize,
            position: vec3(&el["position"]),
            type_id: el["type"].as_i64().unwrap_or(0) as i16,
            fraction: el["fraction"].as_f64().unwrap_or(0.0) as f32,
            launcher,
            vis: SideVisibility::new(false),
        });
    }
    for el in root["treasures"].as_array().into_iter().flatten() {
        // `Treasure.ExportData` (`Treasure.cs:47-51`): `time0` is the creation
        // clock in milliseconds, `createNow=false`.
        let created = el["created"].as_f64().unwrap_or(0.0);
        world.treasures.push(Treasure {
            id: el["id"].as_i64().unwrap() as i16,
            sector: el["sector"].as_u64().unwrap_or(0) as usize,
            p0: vec3(&el["position"]),
            v0: vec3(&el["velocity"]),
            lifespan: el["lifespan"].as_f64().unwrap_or(0.0) as f32,
            time0: (created * 1000.0 + 0.5).floor() as u32,
            amount: el["amount"].as_i64().unwrap_or(0) as i16,
            treasure_code: el["code"].as_u64().unwrap_or(0) as u8,
            vis: SideVisibility::new(false),
        });
    }
    // Sector.Models order: the C# driver constructs ships, then stations (their
    // own list), asteroids (mineable list), warps (warp list), probes, mines and
    // treasures — so a sector's model list is [ships…, probes…, mines…,
    // treasures…] in tape order. Filtered sector-major, exactly the
    // `foreach sector in mission.Sectors, foreach model in sector.Models` walk.
    let sectors = root["sectors"].as_u64().unwrap_or(1) as usize;
    for sector in 0..sectors {
        for (index, ship) in world.ships.iter().enumerate() {
            if ship.sector == sector {
                world.models.push(ModelRef::Ship(index));
            }
        }
        for (index, probe) in world.probes.iter().enumerate() {
            if probe.sector == sector {
                world.models.push(ModelRef::Probe(index));
            }
        }
        for (index, mine) in world.mines.iter().enumerate() {
            if mine.sector == sector {
                world.models.push(ModelRef::Mine(index));
            }
        }
        for (index, treasure) in world.treasures.iter().enumerate() {
            if treasure.sector == sector {
                world.models.push(ModelRef::Treasure(index));
            }
        }
    }
    world
}

/// Apply one visibility entry: `seen`/`unseen` plus the side's last spotter.
fn apply_visibility(world: &mut World, entry: &Value, visible: bool) {
    let kind = entry["kind"].as_str().unwrap();
    let id = entry["id"].as_i64().unwrap() as i16;
    let side = entry["side"].as_i64().unwrap() as i16;
    let spotter = entry["spotter"].as_array().map(|pair| {
        (
            pair[0].as_i64().unwrap() as i16,
            pair[1].as_i64().unwrap() as i16,
        )
    });
    macro_rules! apply {
        ($vis:expr) => {{
            $vis.set_side_visibility(side, visible);
            if let Some((ot, oid)) = spotter {
                $vis.set_last_spotter(side, ot, oid);
            }
        }};
    }
    match kind {
        "ship" => {
            for ship in &mut world.ships {
                if ship.id == id {
                    apply!(ship.vis);
                }
            }
        }
        "station" => {
            for station in &mut world.stations {
                if station.data.station_id == id {
                    apply!(station.vis);
                }
            }
        }
        "asteroid" => {
            for rock in &mut world.asteroids {
                if rock.data.asteroid_id == id {
                    apply!(rock.vis);
                }
            }
        }
        "warp" => {
            for warp in &mut world.warps {
                if warp.data.warp_id == id {
                    apply!(warp.vis);
                }
            }
        }
        "probe" => {
            for probe in &mut world.probes {
                if probe.id == id {
                    apply!(probe.vis);
                }
            }
        }
        "mine" => {
            for mine in &mut world.mines {
                if mine.id == id {
                    apply!(mine.vis);
                }
            }
        }
        "treasure" => {
            for treasure in &mut world.treasures {
                if treasure.id == id {
                    apply!(treasure.vis);
                }
            }
        }
        other => panic!("unknown kind {other}"),
    }
}

fn fmids_list(bytes: &[u8]) -> Vec<u16> {
    let mut out = Vec::new();
    let mut pos = 0usize;
    while pos + 4 <= bytes.len() {
        let cb = u16::from_le_bytes([bytes[pos], bytes[pos + 1]]) as usize;
        if cb < 4 || pos + cb > bytes.len() {
            break;
        }
        out.push(u16::from_le_bytes([bytes[pos + 2], bytes[pos + 3]]));
        pos += cb;
    }
    out
}

fn fmids(bytes: &[u8]) -> String {
    let mut out = Vec::new();
    let mut pos = 0usize;
    while pos + 4 <= bytes.len() {
        let cb = u16::from_le_bytes([bytes[pos], bytes[pos + 1]]) as usize;
        if cb < 4 || pos + cb > bytes.len() {
            break;
        }
        let fmid = u16::from_le_bytes([bytes[pos + 2], bytes[pos + 3]]);
        out.push(fmid.to_string());
        pos += cb;
    }
    out.join(",")
}

fn hex(bytes: &[u8]) -> String {
    bytes.iter().map(|b| format!("{b:02x}")).collect()
}

/// Item 5 — the sweep-cost bench: `bench <sides> <ships> <ticks>` builds a
/// synthetic world (every ship seen by every other side, one peer per side) and
/// times whole begin/sweep/complete/flush ticks against the RS-H60 publisher.
fn bench(sides: usize, ships: usize, ticks: usize) {
    let mut world = World {
        sides: (0..sides as i16).collect(),
        stage_started: true,
        ..World::default()
    };
    for index in 0..ships {
        let side = (index % sides) as i16;
        let mut ship = Ship::new(index as i16 + 1, Some(side), 0, 4000 + index as i16);
        for other in 0..sides as i16 {
            if other != side {
                ship.vis.set_side_visibility(other, true);
                ship.vis.set_last_spotter(other, 0, index as i16 + 1);
            }
        }
        world.ships.push(ship);
        world.models.push(ModelRef::Ship(world.models.len()));
    }
    for side in 0..sides {
        let ship_index = world
            .ships
            .iter()
            .position(|s| s.side == Some(side as i16))
            .unwrap();
        world.peers.push(Peer {
            conn: side as u32 + 1,
            ship: ship_index,
            sector: 0,
            side: Some(side as i16),
            name: name25("bench"),
        });
    }
    let frames = Arc::new(Mutex::new(0u64));
    let counter = Arc::clone(&frames);
    let publisher = Publisher::new(
        Box::new(move |_offer: &Offer<'_>| -> Result<(), SendFailure> {
            *counter.lock().unwrap() += 1;
            Ok(())
        }),
        Options::default(),
    );
    let mut sweeper = ExportSweeper::new(Config::default());
    let run = |sweeper: &mut ExportSweeper, world: &mut World, tick: i64, publisher: &Publisher| {
        world.tick = tick;
        let mut builder = publisher.begin(tick).expect("begin");
        sweeper.sweep_ship_exports(world, &mut builder).unwrap();
        sweeper.sweep_mine_exports(world, &mut builder).unwrap();
        sweeper
            .sweep_discovery_exports(world, &mut builder)
            .unwrap();
        sweeper.sweep_ship_statuses(world, &mut builder).unwrap();
        builder.complete();
        publisher.flush();
    };
    for tick in 0..100 {
        run(&mut sweeper, &mut world, tick, &publisher);
    }
    let start = std::time::Instant::now();
    for tick in 100..(100 + ticks as i64) {
        run(&mut sweeper, &mut world, tick, &publisher);
    }
    let elapsed = start.elapsed().as_nanos() as f64 / ticks as f64;
    publisher.shutdown();
    println!(
        "bench sides={sides} ships={ships} ticks={ticks} ns_per_tick={elapsed:.0} frames={}",
        *frames.lock().unwrap()
    );
}

/// The publisher sink shared with the trace drain.
type FrameSink = Arc<Mutex<Vec<(u32, Vec<u8>)>>>;

fn main() {
    if std::env::args().nth(1).as_deref() == Some("bench") {
        let sides = std::env::args().nth(2).unwrap().parse().unwrap();
        let ships = std::env::args().nth(3).unwrap().parse().unwrap();
        let ticks = std::env::args().nth(4).unwrap().parse().unwrap();
        bench(sides, ships, ticks);
        return;
    }
    let path = std::env::args()
        .nth(1)
        .expect("usage: export_oracle <tape.json>");
    let text = fs::read_to_string(&path).expect("tape");
    let root: Value = serde_json::from_str(&text).expect("tape json");
    let gate = root["gate"].as_bool().unwrap_or(true);
    let mut world = build_world(&root);
    let mut sweeper = ExportSweeper::new(Config {
        status_change_gate: gate,
        ..Config::default()
    });

    let frames: FrameSink = Arc::new(Mutex::new(Vec::new()));
    let sink_frames = Arc::clone(&frames);
    let publisher = Publisher::new(
        Box::new(move |offer: &Offer<'_>| -> Result<(), SendFailure> {
            sink_frames
                .lock()
                .expect("frames")
                .push((offer.delivery.peer, offer.bytes.to_vec()));
            Ok(())
        }),
        Options::default(),
    );

    let mut fmid_counts: HashMap<u16, u64> = HashMap::new();
    let steps = root["steps"].as_array().expect("steps").clone();
    for (step, entry) in steps.iter().enumerate() {
        let op = entry["op"].as_str().unwrap();
        let tick = entry["tick"].as_i64().unwrap_or(world.tick);
        world.tick = tick;
        match op {
            "tick" => {
                let mut builder = publisher.begin(tick).expect("begin");
                // C#'s per-tick order (`Server.Broadcast.cs:405-437`).
                sweeper
                    .sweep_ship_exports(&world, &mut builder)
                    .expect("ship exports");
                sweeper
                    .sweep_mine_exports(&world, &mut builder)
                    .expect("mine exports");
                sweeper
                    .sweep_discovery_exports(&world, &mut builder)
                    .expect("discovery exports");
                sweeper
                    .sweep_ship_statuses(&world, &mut builder)
                    .expect("ship statuses");
                builder.complete();
                publisher.flush();
            }
            "join" => {
                let ship_id = entry["ship_index"].as_i64().unwrap() as i16;
                let ship_index = world
                    .ships
                    .iter()
                    .position(|s| s.id == ship_id)
                    .expect("join ship id");
                let conn = entry["conn"].as_u64().unwrap() as u32;
                let is_side = entry["side"].as_i64().unwrap() as i16;
                let mut builder = publisher.begin(tick).expect("begin");
                sweeper
                    .announce_player_to_mission(
                        &world,
                        ship_index,
                        is_side,
                        MissionScore::default(),
                        &mut builder,
                    )
                    .expect("announce");
                sweeper
                    .send_status_dump_to_joiner(&world, conn, ship_index, &mut builder)
                    .expect("status dump");
                builder.complete();
                publisher.flush();
            }
            "stations" => {
                let side = entry["side"].as_i64().unwrap() as i16;
                let visible: Vec<usize> = entry["visible"]
                    .as_array()
                    .into_iter()
                    .flatten()
                    .map(|v| {
                        let id = v.as_i64().unwrap() as i16;
                        world
                            .stations
                            .iter()
                            .position(|s| s.data.station_id == id)
                            .expect("station id")
                    })
                    .collect();
                let conns: Vec<u32> = world
                    .peers
                    .iter()
                    .filter(|p| p.side == Some(side))
                    .map(|p| p.conn)
                    .collect();
                let mut builder = publisher.begin(tick).expect("begin");
                sweeper
                    .sweep_station_identities(&mut world, side, &conns, &visible, &mut builder)
                    .expect("stations");
                builder.complete();
                publisher.flush();
            }
            "destroy" => {
                let kind = entry["kind"].as_str().unwrap();
                let id = entry["id"].as_i64().unwrap() as i16;
                match kind {
                    "ship" => {
                        for ship in &mut world.ships {
                            if ship.id == id {
                                ship.alive = false;
                            }
                        }
                        if let Some(index) = world.models.iter().position(
                            |m| matches!(m, ModelRef::Ship(i) if world.ships[*i].id == id),
                        ) {
                            world.models[index] = ModelRef::Dead;
                        }
                        sweeper.on_ship_removed(id);
                    }
                    _ => panic!("destroy kind {kind}"),
                }
            }
            "spawn" => {
                let kind = entry["kind"].as_str().unwrap();
                let id = entry["id"].as_i64().unwrap() as i16;
                match kind {
                    "ship" => {
                        let mut ship = Ship::new(
                            id,
                            side_of(&entry["side"]),
                            entry["sector"].as_u64().unwrap_or(0) as usize,
                            entry["hull"].as_i64().unwrap_or(0) as i16,
                        );
                        ship.vis = SideVisibility::new(false);
                        let index = world.ships.len();
                        world.ships.push(ship);
                        // Append to the sector's model block (sector.Add order).
                        let sector = world.ships[index].sector;
                        let at = world
                            .models
                            .iter()
                            .rposition(|m| {
                                let s = match *m {
                                    ModelRef::Ship(i) => world.ships[i].sector,
                                    ModelRef::Mine(i) => world.mines[i].sector,
                                    ModelRef::Probe(i) => world.probes[i].sector,
                                    ModelRef::Treasure(i) => world.treasures[i].sector,
                                    ModelRef::Dead => return false,
                                };
                                s == sector
                            })
                            .map(|i| i + 1)
                            .unwrap_or(world.models.len());
                        world.models.insert(at, ModelRef::Ship(index));
                        sweeper.on_fresh_ship(id);
                    }
                    _ => panic!("spawn kind {kind}"),
                }
            }
            "peer" => {
                // Add (join) or remove a seated peer.
                let conn = entry["conn"].as_u64().unwrap() as u32;
                if entry["present"].as_bool().unwrap_or(true) {
                    let ship_id = entry["ship"].as_i64().unwrap() as i16;
                    world.peers.push(Peer {
                        conn,
                        ship: world
                            .ships
                            .iter()
                            .position(|s| s.id == ship_id)
                            .expect("peer ship id"),
                        sector: entry["sector"].as_u64().unwrap_or(0) as usize,
                        side: side_of(&entry["side"]),
                        name: name25(entry["name"].as_str().unwrap_or("")),
                    });
                } else {
                    world.peers.retain(|p| p.conn != conn);
                    sweeper.on_peer_removed(conn);
                }
            }
            "seen" | "unseen" => {
                for vis_entry in entry["entries"].as_array().into_iter().flatten() {
                    apply_visibility(&mut world, vis_entry, op == "seen");
                }
            }
            other => panic!("unknown op {other}"),
        }
        if op != "seen" && op != "unseen" && op != "destroy" && op != "spawn" && op != "peer" {
            let mut per_peer: HashMap<u32, usize> = HashMap::new();
            let drained: Vec<(u32, Vec<u8>)> = {
                let mut frames = frames.lock().expect("frames");
                frames.drain(..).collect()
            };
            for (peer, bytes) in drained {
                for fmid in fmids_list(&bytes) {
                    *fmid_counts.entry(fmid).or_insert(0) += 1;
                }
                let index = per_peer.entry(peer).or_insert(0);
                println!(
                    "step={step} tick={tick} peer={peer} idx={index} fmid={} hex={}",
                    fmids(&bytes),
                    hex(&bytes)
                );
                *index += 1;
            }
        }
    }
    publisher.shutdown();
    let counters = sweeper.counters();
    eprintln!(
        "counters ships={} mines={} discovery={} status={} playerinfo={} stations={} pruned={}",
        counters.ship_exports,
        counters.mine_exports,
        counters.discovery_packets,
        counters.status_packets,
        counters.player_infos,
        counters.station_identities,
        counters.stale_exports_pruned
    );
    println!(
        "stats fmid26={} fmid6={} fmid90={} fmid28={} fmid10={} cache={}",
        fmid_counts.get(&26).copied().unwrap_or(0),
        fmid_counts.get(&6).copied().unwrap_or(0),
        fmid_counts.get(&90).copied().unwrap_or(0),
        fmid_counts.get(&28).copied().unwrap_or(0),
        fmid_counts.get(&10).copied().unwrap_or(0),
        sweeper.export_cache_len()
    );
}
