//! Scripted public world → H63/H61/H58 → H60. Independent of C# encoding.
mod pipeline;
use allegiance_server::broadcast::{
    events::*,
    export as exports,
    publisher::{Offer, Options, Publisher, SendFailure},
};
use allegiance_server::rules::{
    matchplay,
    showcase::{Geometry, Objectives, Peer as ObjectivePeer},
};
use allegiance_server::visibility::state::SideVisibility;
use allegiance_server::wire::{
    export::{ProbeExport, ProbeRecord, StationRecord},
    extensions::CollisionEvent,
    frame,
};
use allegiance_server::world::Stage;
use serde_json::Value;
use std::sync::{Arc, Mutex};
fn i(v: &Value, k: &str, d: i64) -> i64 {
    v[k].as_i64().unwrap_or(d)
}
fn f(v: &Value, k: &str, d: f32) -> f32 {
    v[k].as_f64().map_or(d, |x| x as f32)
}
fn b(v: &Value, k: &str, d: bool) -> bool {
    v[k].as_bool().unwrap_or(d)
}
fn vec(v: &Value) -> [f32; 3] {
    std::array::from_fn(|j| v[j].as_f64().unwrap_or(0.) as f32)
}
fn array<'a>(v: &'a Value, k: &str) -> &'a [Value] {
    v[k].as_array().map_or(&[], |a| a.as_slice())
}
fn mask(v: &Value) -> u64 {
    v.as_array().map_or(0, |a| {
        a.iter().fold(0, |m, s| m | (1 << s.as_u64().unwrap()))
    })
}
fn update(s: &mut Ship, v: &Value, rocks: &[Asteroid], ships: &[Ship]) {
    if !v["pos"].is_null() {
        s.view.pose.position = vec(&v["pos"]);
    }
    if !v["vel"].is_null() {
        s.view.pose.velocity = vec(&v["vel"]);
    }
    if !v["side"].is_null() {
        s.view.side = if i(v, "side", 0) == -99 {
            None
        } else {
            Some(i(v, "side", 0) as i16)
        };
    }
    if !v["cloak"].is_null() {
        s.cloaking = f(v, "cloak", 1.);
        s.view.cloaked = s.cloaking < 1.;
    }
    if !v["seen"].is_null() {
        s.view.seen_sides = mask(&v["seen"]);
    }
    if !v["hull_frac"].is_null() {
        s.view.pose.hull = f(v, "hull_frac", 1.);
        s.view.dead = s.view.pose.hull <= 0.;
    }
    if !v["state"].is_null() {
        s.view.pose.state = i(v, "state", 0) as u16;
    }
    if !v["npc"].is_null() {
        s.view.npc = b(v, "npc", false);
    }
    if !v["version"].is_null() {
        s.loadout_version = i(v, "version", 0);
    }
    if !v["ore"].is_null() {
        s.view.pose.ore = f(v, "ore", 0.) / 100.;
    }
    if !v["warning"].is_null() {
        s.warning = i(v, "warning", 0) as u8;
    }
    if !v["mining"].is_null() {
        let k = i(v, "mining", -1);
        s.mining = if k < 0 {
            None
        } else {
            Some((0, rocks[k as usize].id))
        };
    }
    if !v["parent"].is_null() {
        s.view.turret = i(v, "parent", -1) >= 0;
        s.view.parent = if i(v, "parent", -1) < 0 {
            None
        } else {
            Some(i(v, "parent", 0) as usize)
        };
    }
    if !v["docked"].is_null() {
        s.view.docked = b(v, "docked", false);
    }
    if !v["lock"].is_null() {
        let l = &v["lock"];
        let target = i(l, "target", 1) as usize;
        let mut name = [0; 13];
        name[..7].copy_from_slice(b"missile");
        let amount = i(l, "amount", 3) as i16;
        s.lock = Some(Lock {
            target_id: ships[target].view.pose.id,
            target_type: 0,
            target_position: ships[target].view.pose.position,
            fraction: f(l, "fraction", 0.),
            name,
            amount,
            mounted: f(l, "mounted", 1.),
            loaded: f(l, "loaded", 999.) as f64,
        });
        s.parts.clear();
        s.parts.extend_from_slice(&50i16.to_le_bytes());
        s.parts.extend_from_slice(&amount.to_le_bytes());
        s.parts.push(0);
    }
}
struct Run {
    world: World,
    events: Events,
    export_world: exports::World,
    sweeper: exports::ExportSweeper,
    objectives: Objectives,
    game: matchplay::Match,
    full: bool,
    schedule: Schedule,
    state: ShipStates,
    poses: PoseStage,
    stage: i64,
    sides: i64,
    cluster: Vec<u8>,
    rounds: Vec<Shot>,
    objective_requested: bool,
}
impl Run {
    fn new(root: &Value) -> Self {
        let mut world = World {
            missions: vec![0],
            sectors: (0..i(root, "sectors", 2)).map(|s| (0, s as i16)).collect(),
            ..World::default()
        };
        world.ships = array(root, "ships")
            .iter()
            .enumerate()
            .map(|(j, v)| {
                let mut s = Ship::new(i(v, "id", 1) as i16, j as u64 + 1);
                s.view.side = Some(i(v, "side", 0) as i16);
                s.view.sector = i(v, "sector", 0) as i16;
                s.view.pose.position = vec(&v["pos"]);
                s.view.pose.velocity = vec(&v["vel"]);
                s.view.pose.ammo = 1.;
                s.view.pose.energy = 1.;
                s.speed_limit = f(v, "max_speed", 0.) * 1.1 + 1.;
                s.pilot_type = i(v, "pilot", 10) as i16;
                s.capabilities = i(v, "caps", 0) as i16;
                s
            })
            .collect();
        world.peers = array(root, "peers")
            .iter()
            .map(|v| Peer {
                id: i(v, "id", 1) as u32,
                ship: i(v, "ship", 0) as usize,
                sector: i(
                    v,
                    "sector",
                    world.ships[i(v, "ship", 0) as usize].view.sector as i64,
                ) as i16,
                roster_sector: i(
                    v,
                    "sector",
                    world.ships[i(v, "ship", 0) as usize].view.sector as i64,
                ) as i16,
                admin: false,
            })
            .collect();
        for peer in &world.peers {
            let s = &mut world.ships[peer.ship];
            s.name = [0; 25];
            let n = format!("seed-{}", peer.id);
            s.name[..n.len()].copy_from_slice(n.as_bytes());
        }
        world.stations = array(root, "stations")
            .iter()
            .map(|v| Station {
                id: i(v, "id", 30) as i16,
                mission: 0,
                sector: i(v, "sector", 0) as i16,
                side: i(v, "side", 0) as i16,
                seen: mask(&v["seen"]),
                hull: f(v, "hull", 1.),
                shield: f(v, "shield", 1.),
                dead: false,
            })
            .collect();
        world.asteroids = array(root, "rocks")
            .iter()
            .map(|v| Asteroid {
                id: i(v, "id", 50) as i16,
                mission: 0,
                seen: mask(&v["seen"]),
                ore: f(v, "ore", 100.),
                fraction: f(v, "fraction", 1.),
            })
            .collect();
        world.probes = array(root, "probes")
            .iter()
            .enumerate()
            .map(|(j, v)| {
                let launcher = i(v, "launcher", 0) as usize;
                let mut message = [0; 48];
                ProbeExport {
                    payload: ProbeRecord {
                        p0: vec(&v["pos"]),
                        time0: 0,
                        probe_id: i(v, "id", 60) as i16,
                        export_f: true,
                        probe_type_id: 4,
                        side_id: i(v, "side", 0) as i16,
                        cluster_id: i(v, "sector", 0) as i16,
                        ship_id: world.ships[launcher].view.pose.id,
                        ot_target: -1,
                        oid_target: -1,
                        create_now: true,
                    },
                }
                .encode(&mut message)
                .unwrap();
                let mut packet = vec![0; 52];
                frame::pack_into(&[&message], &mut packet).unwrap();
                Probe {
                    identity: j as u64 + 1000,
                    id: i(v, "id", 60) as i16,
                    mission: 0,
                    sector: i(v, "sector", 0) as i16,
                    side: Some(i(v, "side", 0) as i16),
                    launcher: Some(launcher),
                    seen: mask(&v["seen"]),
                    fraction: f(v, "fraction", 1.),
                    export: packet,
                }
            })
            .collect();
        for (j, v) in array(root, "ships").iter().enumerate() {
            let mut s = world.ships[j].clone();
            update(&mut s, v, &world.asteroids, &world.ships);
            world.ships[j] = s;
        }
        world.asteroids.retain(|a| {
            !array(root, "rocks")
                .iter()
                .any(|v| i(v, "id", 50) as i16 == a.id && b(v, "removed", false))
        });
        let mut ew = exports::World {
            stage_started: true,
            ..exports::World::default()
        };
        ew.stations = world
            .stations
            .iter()
            .enumerate()
            .map(|(index, s)| {
                let mut name = [0; 25];
                name[..4].copy_from_slice(b"Base");
                let mut vis = SideVisibility::new(true);
                for side in 0..i(root, "sides", 2) as i16 {
                    vis.set_side_visibility(side, s.seen & (1 << side) != 0);
                }
                exports::Station {
                    data: StationRecord {
                        position: [0.; 3],
                        up: [0., 1., 0.],
                        forward: [0., 0., 1.],
                        rotation: [0., 0., 0., 1.],
                        cluster_id: s.sector,
                        side_id: s.side,
                        station_id: s.id,
                        station_type_id: 1,
                        bp_hull: 0,
                        bp_shield: 0,
                        name,
                    },
                    vis,
                    stale_rock_sides: array(&root["stations"][index], "stale")
                        .iter()
                        .map(|v| v.as_i64().unwrap() as i16)
                        .collect(),
                    consumed_asteroid: root["stations"][index]["consumed"]
                        .as_u64()
                        .map(|j| i(&root["rocks"][j as usize], "id", 50) as i16),
                }
            })
            .collect();
        let stations = world
            .stations
            .iter()
            .enumerate()
            .map(|(j, s)| matchplay::Station {
                instance: j as u64 + 1,
                id: s.id,
                side: s.side,
                sector: s.sector as usize,
                name: "Base".into(),
                sector_name: "".into(),
                flag: false,
                restart: true,
                dead: false,
                registered: true,
            })
            .collect();
        let mut game = matchplay::Match::new(
            (0..i(root, "sides", 2))
                .map(|s| matchplay::Side::new(s as i16, format!("Team{s}")))
                .collect(),
            stations,
            2,
            vec![],
            vec![0.; 64],
        );
        game.stage = Stage::Started;
        let mut objectives = Objectives::default();
        objectives.peers = world
            .peers
            .iter()
            .map(|p| ObjectivePeer::new(p.id))
            .collect();
        objectives.geometry = world
            .stations
            .iter()
            .enumerate()
            .map(|(j, s)| Geometry {
                instance: j as u64 + 1,
                cluster: s.sector,
                position: [0.; 3],
            })
            .collect();
        let poses = PoseStage::new(
            allegiance_server::broadcast::pose::Config {
                native: b(root, "native_pose", true),
                min_hz: 0.,
                sample_ages: false,
                ..Default::default()
            },
            world.ships.len(),
            world.peers.len(),
        )
        .unwrap();
        Self {
            world,
            events: Events::new(Config {
                batch: b(root, "batch", true),
                cull: b(root, "cull", false),
            }),
            export_world: ew,
            sweeper: exports::ExportSweeper::new(exports::Config {
                status_change_gate: b(root, "gate", true),
                ..Default::default()
            }),
            objectives,
            game,
            rounds: Vec::new(),
            objective_requested: false,
            full: b(root, "full", false),
            schedule: {
                let mut s = Schedule::default();
                s.native = b(root, "native_order", false);
                s
            },
            state: ShipStates::new(b(root, "gate", true)),
            poses,
            stage: i(root, "stage", 2),
            sides: i(root, "sides", 2),
            cluster: if b(root, "cluster_info", false) {
                let entries: Vec<_> = (0..i(root, "sectors", 2))
                    .map(
                        |id| allegiance_server::wire::messages_167_200::ClusterEntry {
                            id: id as i16,
                            home_sector: false,
                        },
                    )
                    .collect();
                let mut bytes = vec![0; 4204];
                allegiance_server::wire::messages_167_200::ClusterInfo::from_lists(&entries, &[])
                    .unwrap()
                    .encode(&mut bytes)
                    .unwrap();
                bytes
            } else {
                Vec::new()
            },
        }
    }
    fn shot(&self, n: &Value) -> Shot {
        Shot {
            mission: 0,
            sector: i(n, "sector", 0) as i16,
            source: if b(n, "probe", false) {
                Source::Probe(i(n, "source", 0) as usize)
            } else {
                Source::Ship(i(n, "source", 0) as usize)
            },
            type_id: i(n, "type", 2) as i16,
            position: vec(&n["pos"]),
            forward: if n["forward"].is_null() {
                [0., 0., 1.]
            } else {
                let v = vec(&n["forward"]);
                let len = (v[0] * v[0] + v[1] * v[1] + v[2] * v[2]).sqrt();
                v.map(|x| x / len)
            },
            velocity: if n["vel"].is_null() {
                [0., 0., 100.]
            } else {
                vec(&n["vel"])
            },
            lifespan: f(n, "life", 2.),
            type_lifespan: f(n, "type_life", 2.),
        }
    }
    fn action(&mut self, n: &Value, now: f64, out: &mut dyn Offers) {
        match n["op"].as_str().unwrap() {
            "prepare_round" => {
                self.rounds.push(self.shot(n));
            }
            "emit_round" => {
                self.events.shot(
                    &self.world,
                    self.rounds[i(n, "round", 0) as usize],
                    now,
                    out,
                );
            }
            "impact_round" => {
                let shot = self.rounds[i(n, "round", 0) as usize];
                let source_id = match shot.source {
                    Source::Ship(j) => self.world.ships[j].view.pose.id,
                    _ => -1,
                };
                self.events.hit(
                    &self.world,
                    Hit {
                        source: shot.source,
                        mission: shot.mission,
                        sector: shot.sector,
                        source_id,
                        target: 2,
                        shield: false,
                        radius: 10.,
                        position: vec(&n["pos"]),
                        normal: [0., 0., 1.],
                    },
                    now,
                    out,
                );
            }
            "warp_ship" => {
                let j = i(n, "ship", 0) as usize;
                let sector = i(n, "sector", 1) as i16;
                self.world.ships[j].view.sector = sector;
                for p in &mut self.world.peers {
                    if p.ship == j {
                        p.sector = sector;
                        p.roster_sector = sector;
                    }
                }
            }
            "shot" => {
                let s = self.shot(n);
                self.events.shot(&self.world, s, now, out);
            }
            "hit" | "static_hit" => {
                let static_hit = n["op"] == "static_hit";
                let s = self.shot(n);
                let source_id = match s.source {
                    Source::Ship(j) => self.world.ships[j].view.pose.id,
                    _ => -1,
                };
                let h = Hit {
                    mission: 0,
                    source: if static_hit {
                        Source::Static {
                            mission: 0,
                            sector: i(n, "sector", 0) as i16,
                        }
                    } else {
                        s.source
                    },
                    target: if static_hit {
                        self.world.asteroids[i(n, "rock", 0) as usize].id
                    } else {
                        i(n, "target", 2) as i16
                    },
                    sector: i(n, "sector", 0) as i16,
                    source_id: if static_hit { -1 } else { source_id },
                    shield: b(n, "shield", false),
                    radius: if static_hit { 0. } else { f(n, "radius", 10.) },
                    position: vec(&n["pos"]),
                    normal: if n["normal"].is_null() {
                        [0., 0., 1.]
                    } else {
                        vec(&n["normal"])
                    },
                };
                self.events.hit(&self.world, h, now, out);
            }
            "collision" => {
                let first = i(n, "first", 0) as usize;
                let second = n["second"].as_u64().map(|x| x as usize);
                let event = CollisionEvent {
                    party1_id: self.world.ships[first].view.pose.id,
                    party2_id: second.map_or(-1, |j| self.world.ships[j].view.pose.id),
                    cluster_id: i(n, "sector", 0) as i16,
                    jiggle1: f(n, "jiggle1", 0.2),
                    jiggle2: f(n, "jiggle2", 0.4),
                    position: vec(&n["pos"]),
                };
                self.events
                    .collision(&self.world, first, second, event, |_, _| false, out);
            }
            "damage" => self.events.victim_damage(
                &self.world,
                i(n, "victim", 2) as i16,
                i(n, "attacker", 1) as i16,
                f(n, "amount", 3.),
                out,
            ),
            "boundary" => {
                let message = [12, 0, 20, 0, 1, 0, 0, 0, 0, 0, 0, 0];
                let packet = {
                    let mut p = vec![0; 16];
                    frame::pack_into(&[&message], &mut p).unwrap();
                    p
                };
                self.events
                    .send(i(n, "peer", 1) as u32, &packet, 0, true, out);
            }
            "change" => {
                let j = i(n, "ship", 0) as usize;
                let mut s = self.world.ships[j].clone();
                update(&mut s, n, &self.world.asteroids, &self.world.ships);
                self.world.ships[j] = s;
            }
            "prune" => self.events.prune(&self.world),
            "leave" => {
                let id = i(n, "peer", 1) as u32;
                self.world.peers.retain(|p| p.id != id);
                self.objectives.release(id);
                self.sweeper.on_peer_removed(id);
            }
            "missile" => {
                let source = i(n, "source", 0) as usize;
                let target = i(n, "target", 1) as usize;
                let m = Missile {
                    identity: 2000 + self.world.missiles.len() as u64,
                    id: i(n, "id", 40) as i16,
                    mission: 0,
                    sector: self.world.ships[source].view.sector,
                    launcher: Some(source),
                    target: Some(target),
                    target_type: 0,
                    target_id: self.world.ships[target].view.pose.id,
                    type_id: 3,
                    lock: f(n, "lock", 0.75),
                    dud: false,
                    position: vec(&n["pos"]),
                    forward: [0., 0., 1.],
                    velocity: [0., 0., 100.],
                    explosion_scale: 2.,
                };
                self.world.missiles.push(m);
                self.events.fire_missile(&self.world, &m, now, out);
            }
            "destroy" => {
                let j = i(n, "missile", 0) as usize;
                let m = self.world.missiles[j];
                self.events.destroy_missile(&self.world, &m, out);
                self.world.missiles.remove(j);
            }
            "stage" => {
                self.stage = i(n, "stage", 2);
            }
            "dirty" => self.events.dirty_side(i(n, "side", 0) as i16),
            "station" => {
                let s = &mut self.world.stations[i(n, "station", 0) as usize];
                if !n["hull"].is_null() {
                    s.hull = f(n, "hull", 1.);
                    s.dead = s.hull <= 0.;
                }
                if !n["shield"].is_null() {
                    s.shield = f(n, "shield", 1.);
                }
                if !n["seen"].is_null() {
                    s.seen = mask(&n["seen"]);
                }
            }
            "rock" => {
                let a = &mut self.world.asteroids[i(n, "rock", 0) as usize];
                if !n["ore"].is_null() {
                    a.ore = f(n, "ore", 100.);
                }
                if !n["fraction"].is_null() {
                    a.fraction = f(n, "fraction", 1.);
                }
                if !n["seen"].is_null() {
                    a.seen = mask(&n["seen"]);
                }
            }
            "probe" => {
                let p = &mut self.world.probes[i(n, "probe", 0) as usize];
                if !n["fraction"].is_null() {
                    p.fraction = f(n, "fraction", 1.);
                }
                if !n["seen"].is_null() {
                    p.seen = mask(&n["seen"]);
                }
            }
            "objective" => {
                self.objective_requested = true;
            }
            "station_remove" => {
                let j = i(n, "station", 0) as usize;
                let s = self.world.stations.remove(j);
                self.game
                    .stations
                    .iter_mut()
                    .find(|t| t.id == s.id)
                    .unwrap()
                    .registered = false;
                self.export_world.stations.remove(j);
            }
            op => panic!("unknown {op}"),
        }
    }
    fn step(&mut self, step: &Value, out: &mut dyn Offers) {
        self.objective_requested = false;
        let tick = i(step, "tick", 0) as u32;
        let now = f(step, "now", tick as f32 / 20.) as f64;
        self.events.begin(
            &self.world,
            if self.full {
                tick.wrapping_sub(1)
            } else {
                tick
            },
        );
        for a in array(step, "actions") {
            self.action(a, now, out);
        }
        let mut stages = [Step::SealSnapshot; 24];
        let mut length = 0;
        self.schedule.after(|stage, _, _| {
            stages[length] = stage;
            length += 1;
        });
        for stage in &stages[..length] {
            self.after_step(*stage, step, tick, now, out);
        }
    }
}
fn tick(run: &mut Run, publisher: &Publisher, step: &Value) {
    let t = i(step, "tick", 0) as u32;
    let birth = if run.full { t.wrapping_sub(1) } else { t };
    if run.full {
        if run.schedule.native && run.stage == 2 {
            let mut before = publisher.begin(birth as i64).unwrap();
            run.before(t, f(step, "now", t as f32 / 20.) as f64, &mut before);
            before.complete();
            publisher.flush();
        } else {
            struct Quiet;
            impl Offers for Quiet {
                fn offer(&mut self, _: u32, _: &[u8], _: i32, _: bool) {
                    panic!("unexpected pre-update offer");
                }
            }
            run.before(t, f(step, "now", t as f32 / 20.) as f64, &mut Quiet);
        }
    }
    let mut builder = publisher.begin(birth as i64).unwrap();
    run.step(step, &mut builder);
    builder.complete();
    publisher.flush();
}

fn main() {
    let args: Vec<_> = std::env::args().collect();
    let root: Value = serde_json::from_slice(&std::fs::read(&args[1]).unwrap()).unwrap();
    let mut run = Run::new(&root);
    let frames = Arc::new(Mutex::new(Vec::new()));
    let capture = Arc::clone(&frames);
    let bench = args.get(2).is_some_and(|s| s == "bench");
    let publisher = Publisher::new(
        Box::new(move |o: &Offer<'_>| -> Result<(), SendFailure> {
            if !bench {
                capture.lock().unwrap().push((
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
    if bench {
        let count = i(&root, "iterations", 1000);
        let shots: Vec<_> = array(&root["steps"][0], "actions")
            .iter()
            .map(|n| run.shot(n))
            .collect();
        let t = i(&root["steps"][0], "tick", 10) as u32;
        let now = t as f64 / 20.;
        let mut fire = || {
            let mut out = publisher.begin(t as i64).unwrap();
            run.events.begin(&run.world, t);
            for &shot in &shots {
                run.events.shot(&run.world, shot, now, &mut out);
            }
            run.events.complete_gunfire(&mut out);
            out.complete();
            publisher.flush();
        };
        for _ in 0..100 {
            fire();
        }
        let watch = std::time::Instant::now();
        for _ in 0..count {
            fire();
        }
        println!(
            "ns_per_tick={:.2}",
            watch.elapsed().as_nanos() as f64 / count as f64
        );
    } else {
        for step in array(&root, "steps") {
            frames.lock().unwrap().clear();
            tick(&mut run, &publisher, step);
            let mut frames = frames.lock().unwrap();
            frames.sort_by_key(|r| r.0);
            for (p, k, g, bytes) in frames.iter() {
                let hex: String = bytes.iter().map(|b| format!("{b:02x}")).collect();
                println!(
                    "{}|frame|{p}|{k}|{}|{hex}",
                    i(step, "tick", 0),
                    u8::from(*g)
                );
            }
        }
    }
    publisher.shutdown();
}
