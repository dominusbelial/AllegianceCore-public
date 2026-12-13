//! RS-H69L: real H36 ticks, public synthetic assets, and production adapters.
//! Included inside the process module to keep fault injection test-only.
use super::*;
use crate::{
    server::matchplay::Game,
    sim::motion::{Controls, Vector},
    world::Stage,
};
use serde_json::{Value, json};
use std::{
    path::{Path, PathBuf},
    sync::atomic::{AtomicBool, AtomicU64, Ordering},
};

fn root() -> PathBuf {
    std::env::var_os("RS_H69L_ROOT")
        .map(PathBuf::from)
        .unwrap_or_else(|| Path::new(env!("CARGO_MANIFEST_DIR")).join("../.."))
}
fn fixtures() -> PathBuf {
    root().join("tests/Allegiance.Server.Rust.Tests/fixtures/process")
}
fn boot(name: &str) -> Bootstrap {
    Bootstrap::fixture(
        &fixtures().join(format!("finale-{name}.json")),
        &crate::config::Inputs {
            working_directory: fixtures(),
            args: Vec::new(),
            environment: Default::default(),
            cpus: 2,
        },
    )
    .unwrap()
}
struct NoSite;
impl crate::sim::dock::Site for NoSite {}

fn seat(process: &mut Process, peer: u32, side: i16) {
    process.connections.insert(
        peer,
        Connection {
            logical: peer,
            accepted: 0,
            authenticated: true,
        },
    );
    process.join.peer_joined(peer, 0);
    assert!(
        process
            .join
            .logon(
                0,
                &Request {
                    peer,
                    character_name: Some(format!("Finale {peer}")),
                    dw_cookie: u32::MAX,
                    fedsrv_ver: crate::session::logon::admission::MSG_VER,
                    crc_file_list: -1,
                    ..Default::default()
                }
            )
            .validated
    );
    process.join.position(peer, side);
    process.join.advance(0);
    let view = process.join.seat_view_mut(peer).unwrap().clone();
    process.resume.seat(
        resume::Seat {
            peer,
            ship: view.ship_id,
            name: view.name,
            side,
            sector: view.sector_id,
            station: Some(view.station_id),
            hull: view.hull_id,
            token: peer,
            ready: false,
            account: Some(resume::Account {
                account: format!("synthetic-account-{peer}"),
            }),
            wallet: 0,
            value: 0,
            controls_neutral: true,
        },
        0,
    );
}
fn setup(world: &mut super::super::world::RuntimeWorld, kind: &str, now: f64) {
    world.live.stages.stage = Stage::Started;
    world.live.state.ships.started = true;
    let actors = world
        .session
        .flight
        .actors
        .iter()
        .filter_map(|a| a.peer.map(|peer| (peer, a.ship, a.wire_id)))
        .collect::<Vec<_>>();
    for &(peer, id, _) in &actors {
        let sector = world.live.stages.sectors[0].id;
        let ship = world.live.state.ships.ship_mut(id).unwrap();
        ship.set_station(None, now);
        ship.position = Vector([0., 0., if peer == 41 { 0. } else { -65. }]);
        ship.equipment.kinematics.velocity = Vector::ZERO;
        ship.equipment.shield_fraction = 0.;
        world.live.state.ships.move_to(id, sector, &mut NoSite);
        // Authored re-placement has the same model timestamp as C#
        // Mission.PlaceShip (Mission.cs:774-779), including a later round.
        let handle = world
            .live
            .state
            .actors
            .iter()
            .find(|a| a.identity == id)
            .unwrap()
            .handle;
        world.live.stages.model_mut(handle).unwrap().last_update = now;
        world
            .live
            .state
            .ships
            .ship_mut(id)
            .unwrap()
            .equipment
            .last_update = now;
    }
    let (_, _, wire) = actors.iter().find(|a| a.0 == 41).copied().unwrap();
    if kind == "kills" {
        let victim = actors.iter().find(|a| a.0 == 42).unwrap().1;
        world.live.state.ships.ship_mut(victim).unwrap().fraction = 0.01;
        world
            .live
            .state
            .actors
            .iter_mut()
            .find(|a| a.identity == victim)
            .unwrap()
            .health
            .fraction = 0.01;
        assert!(world.live.controls(
            wire,
            Controls {
                axes: [0.; 3],
                throttle: -1.
            },
            32768
        ));
    } else {
        let selected = if kind.ends_with("-tie") {
            vec![42, 41]
        } else {
            vec![41]
        };
        let mut ids = Vec::new();
        for peer in selected {
            let (_, id, _) = actors.iter().find(|a| a.0 == peer).copied().unwrap();
            let side = world.live.state.ships.ship(id).unwrap().side.unwrap();
            let station = world
                .live
                .state
                .ships
                .stations
                .iter()
                .find(|s| s.side == side)
                .unwrap();
            let position = station.position;
            let sector = station.sector;
            world.live.state.ships.move_to(id, sector, &mut NoSite);
            let ship = world.live.state.ships.ship_mut(id).unwrap();
            ship.position = position + Vector([10., 0., 0.]);
            ship.equipment.kinematics.velocity = Vector([-10., 0., 0.]);
            world
                .live
                .state
                .actors
                .iter_mut()
                .find(|a| a.identity == id)
                .unwrap()
                .treasure
                .flag = Some(if kind.starts_with("flags") {
                1 - side
            } else {
                -2
            });
            ids.push((id, sector));
        }
        // Same authored placement order as Mission.PlaceShip in the C# arm:
        // side 1 docks first even though side 0 is first in side registration.
        for (sector, members) in &mut world.live.state.ships.sectors {
            members.retain(|id| !ids.iter().any(|(placed, _)| placed == id));
            members.extend(ids.iter().filter(|(_, s)| s == sector).map(|(id, _)| *id));
        }
    }
}

fn run_case(kind: &str, fault: Option<&'static str>, send_failure: bool) -> Value {
    let boot = boot(kind);
    let mut owner = Owner::new(20);
    let mut worlds = super::super::world::boot(&mut owner, &boot.cold).unwrap();
    super::initialize_worlds(&mut owner, &boot, &mut worlds).unwrap();
    let mut game = Game::new(&boot, &worlds[0]).unwrap();
    let logging = Logging::start(false).unwrap();
    let updates = Updates::start(&boot.settings, logging.log.clone()).unwrap();
    let mut process = Process::new(
        &boot,
        Arc::new(Mutex::new(BTreeMap::new())),
        logging.log.clone(),
    )
    .unwrap();
    process.session_flight = true;
    process.social = None;
    process.match_fault = fault;
    *process.join.logon_session_mut().ship_allocation_mut().0 = owner.ship_ids.counter();
    seat(&mut process, 41, 0);
    seat(&mut process, 42, 1);
    seat(&mut process, 43, 0);
    let packets = Arc::new(Mutex::new(Vec::<(u32, Vec<u8>)>::new()));
    let captured = packets.clone();
    let fail = Arc::new(AtomicBool::new(send_failure));
    let fail_sink = fail.clone();
    let publisher = Publisher::new(
        Box::new(move |offer| {
            let fmid = frame::Frame::unpack(offer.bytes)
                .unwrap()
                .header(0)
                .unwrap()
                .fmid;
            if [62, 155, 37].contains(&fmid) {
                captured
                    .lock()
                    .unwrap()
                    .push((offer.delivery.peer, offer.bytes.to_vec()));
            }
            if fmid == 62 && fail_sink.load(Ordering::Acquire) {
                return Err(SendFailure("injected result send failure".into()));
            }
            Ok(())
        }),
        Options::default(),
    );
    let failures = Arc::new(AtomicU64::new(0));
    let observed = failures.clone();
    publisher.set_on_error(Box::new(move |_| {
        observed.fetch_add(1, Ordering::Release);
    }));
    let world = &mut worlds[0];
    world
        .session
        .synchronize(
            &mut world.live,
            process.join.config(),
            &process.join.snapshot(),
            |_| true,
        )
        .unwrap();
    owner
        .ship_ids
        .set_counter(*process.join.logon_session_mut().ship_allocation_mut().0);
    // A real parked ship must be dropped, not reincarnated, at match end.
    process.disconnected(43, false, 1);
    process.out.clear();
    let mut rows = Vec::new();
    for round in 0..2 {
        if game.failure.is_some() {
            break;
        }
        if round != 0 {
            game.matcher.stage = Stage::Started;
            game.matcher.countdown_start = owner.now;
            owner.world_mut(worlds[0].key).unwrap().stage = Stage::Started;
        }
        game.refresh(&worlds[0], &process.join, owner.now, |peer| {
            process.connections.contains_key(&peer)
        });
        setup(&mut worlds[0], kind, owner.now);
        for step in 0..40 {
            packets.lock().unwrap().clear();
            process.out.clear();
            let old_key = worlds[0].key;
            owner.step(&mut |owner, event| {
                if matches!(event, tick::Event::Mission(_)) {
                    worlds[0].live.update(owner.now).unwrap();
                    process.match_rules(
                        &boot,
                        owner,
                        &mut worlds,
                        &mut game,
                        false,
                        &publisher,
                        &updates,
                        &failures,
                        (owner.now * 1000.) as i64,
                    );
                }
                if let tick::Event::Step(
                    stage @ ("rescues" | "stationRescues" | "treasurePickups"),
                ) = event
                {
                    worlds[0].live.host_phase(stage, owner.now);
                    process.match_rules(
                        &boot,
                        owner,
                        &mut worlds,
                        &mut game,
                        false,
                        &publisher,
                        &updates,
                        &failures,
                        (owner.now * 1000.) as i64,
                    );
                }
                if event == tick::Event::Step("periodicRules") {
                    process.match_rules(
                        &boot,
                        owner,
                        &mut worlds,
                        &mut game,
                        true,
                        &publisher,
                        &updates,
                        &failures,
                        (owner.now * 1000.) as i64,
                    );
                }
                Ok(())
            });
            publisher.flush();
            let mut frames = packets.lock().unwrap().clone();
            if old_key != worlds[0].key {
                for p in &process.out {
                    let refs = p.messages.iter().map(Vec::as_slice).collect::<Vec<_>>();
                    let mut bytes = vec![0; frame::packed_len(&refs).unwrap()];
                    frame::pack_into(&refs, &mut bytes).unwrap();
                    frames.push((p.recipient, bytes));
                }
            }
            let roster = process.join.snapshot();
            let ships=roster.seats.iter().filter(|s|process.connections.contains_key(&s.peer)).map(|s| {
                let Some(live)=worlds[0].live.state.ship(s.ship_id) else {return json!({"peer":s.peer,"ship":s.ship_id,"missing":true});};
                json!({"peer":s.peer,"ship":s.ship_id,"side":live.side,"hull":live.equipment.hull.hull_id,"station":live.station.and_then(|id|worlds[0].live.state.static_views().find(|s|s.identity==id).map(|s|s.wire_id)),"fraction":live.fraction.to_bits(),"position":live.position.0.map(f32::to_bits)})
            }).collect::<Vec<_>>();
            rows.push(json!({"round":round,"step":step,"stage":worlds[0].live.stages.stage as i32,"rotations":game.rotations,"players":process.resume.peer_count(),"directoryPlayers":process.player_counts().0,"lives":worlds[0].live.state.host.as_ref().unwrap().lives,"accounts":process.resume.peers.iter().flatten().map(|p|json!({"peer":p.conn,"account":p.account.as_ref().map(|a|a.account.clone())})).collect::<Vec<_>>(),"ships":ships,"packets":frames.iter().map(|(p,b)|json!({"peer":p,"hex":crate::session::join::world::to_hex(b)})).collect::<Vec<_>>() }));
        }
        if fault.is_none() && !send_failure {
            assert_eq!(
                game.rotations,
                round + 1,
                "real simulation victory must fire once in this round"
            );
        }
    }
    let rotations = game.rotations;
    let result_frames = rows
        .iter()
        .flat_map(|row| row["packets"].as_array().unwrap())
        .filter(|p| {
            let bytes = crate::session::join::world::hex(&p["hex"]).unwrap();
            frame::Frame::unpack(&bytes)
                .unwrap()
                .header(0)
                .unwrap()
                .fmid
                == 62
        })
        .count();
    let expected_results = if fault == Some("prepare") || fault == Some("publish") {
        0
    } else if game.failure.is_some() {
        2
    } else {
        4
    };
    assert_eq!(
        result_frames, expected_results,
        "no results may repeat on later ticks"
    );
    process.disconnected(41, true, (owner.now * 1000.) as i64);
    process.disconnected(42, true, (owner.now * 1000.) as i64);
    assert_eq!(
        process.resume.peer_count(),
        0,
        "disconnect removes every migrated record"
    );
    if fault.is_none() && !send_failure {
        assert_eq!(rotations, 2, "real simulation must win twice");
    } else {
        assert_eq!(rotations, u32::from(fault == Some("update")));
        assert!(game.failure.is_some());
        assert_eq!(owner.missions().len(), 1);
        assert_eq!(owner.missions()[0].key, worlds[0].key);
        assert_eq!(
            worlds[0].key.incarnation,
            if fault == Some("update") { 2 } else { 1 }
        );
        assert_eq!(worlds[0].live.stages.stage, Stage::Over);
        assert_eq!(process.join.snapshot().stage, 3);
    }
    fail.store(false, Ordering::Release);
    publisher.shutdown();
    let checks = updates.finish_counted();
    assert_eq!(
        checks,
        if fault == Some("update") {
            0
        } else {
            u64::from(rotations)
        },
        "one real H67 check per successful transition"
    );
    logging.finish();
    json!(rows)
}

#[test]
fn finale_trace() {
    let kind = std::env::var("RS_H69L_CASE").unwrap_or_else(|_| "kills".into());
    let rows = run_case(&kind, None, false);
    if let Some(path) = std::env::var_os("RS_H69L_TRACE") {
        std::fs::write(path, serde_json::to_vec(&rows).unwrap()).unwrap();
    } else {
        assert!(fixtures().join(format!("finale-{kind}.json")).exists());
    }
    println!(
        "LIVE_FINALE_PASS kind={kind} snapshots={} rotations=2 updateChecks=2 disconnectPeers=0",
        rows.as_array().unwrap().len()
    );
}
#[test]
fn failed_end_never_repeats_results_or_installs_half_a_successor() {
    for fault in ["prepare", "publish", "install", "update"] {
        run_case("kills", Some(fault), false);
    }
    run_case("kills", None, true);
    println!(
        "MATCH_END_FAILURES_PASS prepare,publish,install,send,update; complete old/new world; no duplicate results/update"
    );
}

#[test]
fn successor_retains_configured_lives_and_the_seeded_server_stream() {
    let mut boot = boot("kills");
    boot.cold[0].options.population.mission_seed = 249;
    let mut owner = Owner::new(20);
    let mut worlds = super::super::world::boot(&mut owner, &boot.cold).unwrap();
    super::initialize_worlds(&mut owner, &boot, &mut worlds).unwrap();
    let mut expected = crate::data::net_random::NetRandom::new(249);
    assert_eq!(
        worlds[0]
            .live
            .state
            .host
            .as_mut()
            .unwrap()
            .server_draw_for_test(),
        expected.next_i32()
    );
    let mut game = Game::new(&boot, &worlds[0]).unwrap();
    for _ in 0..2 {
        let selection = game.rotation.advance_match().unwrap();
        let mut fresh =
            super::super::world::rotate(&mut owner, &worlds[0], &boot.cold[0], &selection).unwrap();
        let host = fresh.live.state.host.as_mut().unwrap();
        assert_eq!(host.lives, 2);
        assert_eq!(
            host.server_draw_for_test(),
            expected.next_i32(),
            "server stream continues, never reverts to the fixture seed"
        );
        worlds[0] = fresh;
    }
    println!(
        "SUCCESSOR_PARAMETERS_PASS seed=249 lives=2 two rotations; consecutive server draws exact"
    );
}

#[test]
fn countdown_projection_keeps_the_absolute_unquantized_start_target() {
    use crate::{config::resolve_text, server::configured::social::Social};
    let mut value: Value =
        serde_json::from_slice(&std::fs::read(fixtures().join("configured-game.json")).unwrap())
            .unwrap();
    value["artPath"] = json!(root().join(value["artPath"].as_str().unwrap()));
    value["games"][0]["startCountdownSeconds"] = json!(0.500125);
    let input = crate::config::Inputs {
        working_directory: root(),
        args: Vec::new(),
        environment: Default::default(),
        cpus: 2,
    };
    let boot = Bootstrap::resolved(resolve_text(&input, &value.to_string(), &[]).unwrap()).unwrap();
    let logging = Logging::start(false).unwrap();
    let mut process = Process::new(
        &boot,
        Arc::new(Mutex::new(BTreeMap::new())),
        logging.log.clone(),
    )
    .unwrap();
    seat(&mut process, 41, 0);
    seat(&mut process, 42, 1);
    let mut social = Social::new(&boot.settings, &process.join);
    social.synchronize(&process.join, |_| true);
    for peer in [41, 42] {
        let mut bytes = [0; 8];
        messages_036_069::PlayerReady {
            f_ready: true,
            ship_id: -1,
        }
        .encode(&mut bytes)
        .unwrap();
        social.message(peer, &bytes, 10.25);
    }
    let target = 10.25 + f64::from(0.500125f32);
    social.advance(target);
    assert_eq!(social.owner.stage(), 1, "strict expiry");
    social.advance(11.);
    assert_eq!(social.owner.stage(), 2);
    assert_eq!(social.countdown_start.to_bits(), target.to_bits());
    social.reset_match();
    for ready in [false, true] {
        let mut bytes = [0; 8];
        messages_036_069::PlayerReady {
            f_ready: ready,
            ship_id: -1,
        }
        .encode(&mut bytes)
        .unwrap();
        social.message(41, &bytes, 20.25);
    }
    let next_target = 20.25 + f64::from(0.500125f32);
    social.advance(next_target);
    assert_eq!(social.owner.stage(), 1);
    social.advance(21.);
    assert_eq!(social.owner.stage(), 2);
    assert_eq!(
        social.countdown_start.to_bits(),
        next_target.to_bits(),
        "successor has a fresh anchor"
    );
    logging.finish();
    println!(
        "COUNTDOWN_PROJECTION_PASS strict equality; late tick=11 start=10.25+f64(0.500125f32) (unquantized target)"
    );
}
