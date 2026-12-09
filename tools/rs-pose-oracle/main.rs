//! Synthetic pose tape replay through production H62 + H60.
use allegiance_server::broadcast::pose::*;
use allegiance_server::broadcast::publisher::{Offer, Options, Publisher, SendFailure};
use allegiance_server::session::flight::TurretRelay;
use allegiance_server::sim::motion::{Controls, Orientation};
use allegiance_server::wire::compact::ControlAxis;
use serde_json::Value;
use std::sync::{Arc, Mutex};
fn i(v: &Value, k: &str, d: i64) -> i64 {
    v[k].as_i64().unwrap_or(d)
}
fn f(v: &Value, k: &str, d: f64) -> f64 {
    v[k].as_f64().unwrap_or(d)
}
fn b(v: &Value, k: &str, d: bool) -> bool {
    v[k].as_bool().unwrap_or(d)
}
fn vector(v: &Value) -> [f32; 3] {
    std::array::from_fn(|j| v[j].as_f64().unwrap() as f32)
}
fn update(s: &mut Ship, v: &Value) {
    if !v["pos"].is_null() {
        s.pose.position = vector(&v["pos"]);
    }
    if !v["vel"].is_null() {
        s.pose.velocity = vector(&v["vel"]);
    }
    if !v["hull_frac"].is_null() {
        s.pose.hull = f(v, "hull_frac", 1.) as f32;
    }
    if !v["shield"].is_null() {
        s.pose.shield = f(v, "shield", 0.) as f32;
    }
    if !v["energy"].is_null() {
        s.pose.energy = f(v, "energy", 0.) as f32;
    }
    if !v["power"].is_null() {
        s.pose.power = f(v, "power", 0.) as f32;
    }
    if !v["mining"].is_null() {
        s.mining = b(v, "mining", false);
    }
    if !v["turn_rates"].is_null() {
        s.pose.turn_rates = vector(&v["turn_rates"]);
    }
    if !v["ore"].is_null() {
        s.pose.ore = f(v, "ore", 0.) as f32;
    }
    if !v["weapon_range"].is_null() {
        s.weapon_range = f(v, "weapon_range", 0.) as f32;
    }
    if !v["side"].is_null() {
        s.side = Some(i(v, "side", 0) as i16);
    }
    if !v["state"].is_null() {
        s.pose.state = i(v, "state", 0) as u16;
    }
    if !v["controls"].is_null() {
        s.pose.controls = std::array::from_fn(|j| v["controls"][j].as_f64().unwrap() as f32);
    }
    if !v["sector"].is_null() {
        s.sector = i(v, "sector", 0) as i16;
    }
    if !v["parent"].is_null() {
        s.parent = Some(i(v, "parent", 0) as usize);
        s.turret = true;
    }
    if !v["target"].is_null() {
        s.target = Some(i(v, "target", 0) as usize);
    }
    if !v["ammo"].is_null() {
        s.pose.ammo = f(v, "ammo", 0.) as f32;
    }
    if !v["ripcord"].is_null() {
        s.ripcord = b(v, "ripcord", false);
    }
    if !v["cloak"].is_null() {
        s.cloaked = f(v, "cloak", 0.) != 0.;
    }
    if !v["docked"].is_null() {
        s.docked = b(v, "docked", false);
    }
    if !v["orientation"].is_null() {
        s.pose.orientation = std::array::from_fn(|j| v["orientation"][j].as_f64().unwrap() as f32);
    }
}
fn main() {
    let args: Vec<String> = std::env::args().collect();
    let root: Value = serde_json::from_slice(&std::fs::read(&args[1]).unwrap()).unwrap();
    let config = Config {
        native: b(&root, "native", true),
        tiers: b(&root, "tiers", false),
        min_hz: f(&root, "min_hz", 2.),
        tier1_hz: f(&root, "tier1_hz", 5.),
        tier2_hz: f(&root, "tier2_hz", 2.),
        tick_hz: i(&root, "tick_hz", 20) as i32,
        sample_ages: b(&root, "sample", true),
        engagement: f(&root, "engagement", 1500.) as f32,
        mid_distance: f(&root, "mid_distance", 6000.) as f32,
        promotion_epsilon: f(&root, "promotion_epsilon", 200.) as f32,
        reuse_buffers: b(&root, "reuse", true),
    };
    let mut ships: Vec<Ship> = root["ships"]
        .as_array()
        .unwrap()
        .iter()
        .enumerate()
        .map(|(index, v)| {
            let mut s = Ship::new(i(v, "id", 0) as i16, index as u64 + 1);
            s.pose.ammo = 1.;
            update(&mut s, v);
            s
        })
        .collect();
    if let Some(alliances) = root["alliances"].as_array() {
        for ship in &mut ships {
            ship.alliance = ship
                .side
                .map(|side| alliances[side as usize].as_i64().unwrap() as i8);
        }
    }
    let mut peers: Vec<Peer> = root["peers"]
        .as_array()
        .unwrap()
        .iter()
        .map(|v| Peer {
            id: i(v, "id", 0) as u32,
            ship: i(v, "ship", 0) as usize,
            sector: i(v, "sector", ships[i(v, "ship", 0) as usize].sector as i64) as i16,
            admin: false,
        })
        .collect();
    let frames = Arc::new(Mutex::new(Vec::new()));
    let sink = Arc::clone(&frames);
    let bench = args.get(2).is_some_and(|s| s == "bench");
    let publisher = Publisher::new(
        Box::new(move |o: &Offer<'_>| -> Result<(), SendFailure> {
            if !bench {
                sink.lock().unwrap().push((
                    o.delivery.peer,
                    o.delivery.key,
                    o.delivery.guaranteed,
                    o.bytes.to_vec(),
                ));
            }
            Ok(())
        }),
        Options::default(),
    );
    let mut projector = PoseProjector::new(config, ships.len(), peers.len()).unwrap();
    projector.prepare(&ships, &peers).unwrap();
    for (j, v) in root["ships"].as_array().unwrap().iter().enumerate() {
        if !v["deviation"].is_null() {
            projector.set_deviation(j, f(v, "deviation", 0.) as f32);
        }
    }
    let mut step = |v: &Value, trace: bool, tick_override: Option<u32>| {
        if bench {
            for s in &mut ships {
                for (j, delta) in [1., 2., 3.].iter().enumerate() {
                    s.pose.position[j] += delta;
                }
            }
        }
        let tick = tick_override.unwrap_or(i(v, "tick", 0) as u32);
        let now = f(v, "now", tick as f64 / 20.);
        let mission_time = f(v, "mission_time", 1000. + now);
        if let Some(changes) = v["changes"].as_array() {
            for ch in changes {
                let index = i(ch, "ship", 0) as usize;
                update(&mut ships[index], ch);
                if !ch["deviation"].is_null() {
                    projector.set_deviation(index, f(ch, "deviation", 0.) as f32);
                }
                if !ch["sector"].is_null() {
                    ships[index].ordinal = 100000 + tick as u64;
                    for p in &mut peers {
                        if p.ship == index {
                            p.sector = ships[index].sector;
                        }
                    }
                }
            }
        }
        if !v["leave"].is_null() {
            let id = i(v, "leave", 0) as u32;
            projector.retire_peer(id);
            if let Some(peer) = peers.iter().find(|p| p.id == id) {
                ships[peer.ship].sector = -1;
            }
            peers.retain(|p| p.id != id);
        }
        if let Some(j) = v["join"].as_object() {
            let index = j["ship"].as_u64().unwrap() as usize;
            peers.push(Peer {
                id: j["id"].as_u64().unwrap() as u32,
                ship: index,
                sector: ships[index].sector,
                admin: false,
            });
        }
        if !v["relay"].is_null() {
            let r = &v["relay"];
            let index = i(r, "ship", 0) as usize;
            let c = [0.25, -0.5, 0.125, 0.75].map(|x| ControlAxis::from_axis(x).axis());
            ships[index].relay = Some(TurretRelay {
                time: i(r, "time_ms", 0) as u32,
                controls: Controls {
                    axes: [c[0], c[1], c[2]],
                    throttle: c[3],
                },
                orientation: Orientation([[1., 0., 0.], [0., 1., 0.], [0., 0., 1.]]),
            });
            ships[index].pending_relay = true;
        }
        frames.lock().unwrap().clear();
        if b(v, "fail", false) {
            let mut bad = peers.clone();
            bad[0].sector = -1;
            assert!(projector.prepare(&ships, &bad).is_err());
            if trace {
                println!("{tick}|failure|atomic");
            }
        }
        let mut builder = publisher.begin(tick as i64).unwrap();
        projector
            .project(&ships, &peers, tick, now, mission_time, &mut builder)
            .unwrap();
        builder.complete();
        publisher.flush();
        for s in &mut ships {
            s.pending_relay = false;
            s.relay = None;
        }
        if trace {
            for (peer, key, g, bytes) in frames.lock().unwrap().iter() {
                let hex: String = bytes.iter().map(|x| format!("{x:02x}")).collect();
                println!("{tick}|frame|{peer}|{key}|{}|{hex}", u8::from(*g));
            }
            for peer in &peers {
                println!(
                    "{tick}|own|{}|{}",
                    peer.id,
                    u8::from(projector.own_latch(peer.id))
                );
                for (j, ship) in ships.iter().enumerate() {
                    if projector.mate_latch(peer.id, j) {
                        println!("{tick}|mate|{}|{}|1", peer.id, ship.pose.id);
                    }
                }
                if let Some(stamps) = projector.stamps(peer.id) {
                    for s in stamps {
                        if s.visible {
                            println!(
                                "{tick}|stamp|{}|{}|{:016x}|{}|{}",
                                peer.id,
                                s.id,
                                s.last_pose.to_bits(),
                                u8::from(s.has_pose),
                                s.tier
                            );
                        }
                    }
                }
                if let Some(w) = projector.ages(peer.id) {
                    for band in 0..4 {
                        let a = w.band(band);
                        println!(
                            "{tick}|age|{}|{band}|{}|{:016x}|{:016x}|{:016x}",
                            peer.id,
                            a.count,
                            a.p50.to_bits(),
                            a.p95.to_bits(),
                            a.max.to_bits()
                        );
                    }
                }
                if let Some(w) = projector.tier_ages(peer.id) {
                    for band in 0..3 {
                        let a = w.band(band);
                        println!(
                            "{tick}|tier-age|{}|{band}|{}|{:016x}|{:016x}|{:016x}",
                            peer.id,
                            a.count,
                            a.p50.to_bits(),
                            a.p95.to_bits(),
                            a.max.to_bits()
                        );
                    }
                }
            }
            for (j, s) in ships.iter().enumerate() {
                println!(
                    "{tick}|deviation|{}|{:08x}",
                    s.pose.id,
                    projector.deviation(j).to_bits()
                );
            }
        }
    };
    if bench {
        use std::io::Write;
        let iterations = i(&root, "iterations", 1000);
        let frame = &root["steps"][0];
        for t in 0..1000 {
            step(frame, false, Some(t as u32));
        }
        let control = args.get(3).is_some_and(|s| s == "allocation-control");
        let mut marker = std::io::stderr().lock();
        marker.write_all(b"RS_H62_POSE_BEGIN\n").unwrap();
        let start = std::time::Instant::now();
        for t in 1000..1000 + iterations {
            step(frame, false, Some(t as u32));
        }
        if control {
            std::hint::black_box(vec![0u8; 4096]);
        }
        let elapsed = start.elapsed();
        marker.write_all(b"RS_H62_POSE_END\n").unwrap();
        println!(
            "ns_per_tick={:.2}",
            elapsed.as_nanos() as f64 / iterations as f64
        );
    } else {
        for v in root["steps"].as_array().unwrap() {
            step(v, true, None);
        }
    }
    publisher.shutdown();
}
