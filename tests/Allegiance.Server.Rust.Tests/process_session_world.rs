//! H69F: real session ingress, wire-ID recycling and H24 compatibility handles.
#[path = "../../tools/rs-process-oracle/live_world.rs"]
mod driver;
use allegiance_server::{
    config::Inputs,
    server::{
        bootstrap::Bootstrap,
        live::{
            registry::{Key, ObjectKind, Projection},
            session::Session,
        },
    },
    session::{
        join::engine::JoinSession,
        logon::admission::{MSG_VER, Request},
    },
    sim::motion::Vector,
};
use std::path::{Path, PathBuf};
fn fixtures() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../tests/Allegiance.Server.Rust.Tests/fixtures/process")
}
fn compare(case: &str) {
    let actual = driver::trace(&fixtures().join(format!("{case}.json")));
    let output = std::process::Command::new("gzip")
        .args(["-dc"])
        .arg(Path::new(env!("CARGO_MANIFEST_DIR")).join(format!(
            "../../tools/rs-process-oracle/goldens/{case}.json.gz"
        )))
        .output()
        .unwrap();
    assert!(output.status.success());
    let expected: serde_json::Value = serde_json::from_slice(&output.stdout).unwrap();
    for (tick, (left, right)) in expected
        .as_array()
        .unwrap()
        .iter()
        .zip(actual.as_array().unwrap())
        .enumerate()
    {
        assert_eq!(
            left.as_object().unwrap().len(),
            right.as_object().unwrap().len(),
            "{case}: tick={tick} fields"
        );
        for (field, value) in left.as_object().unwrap() {
            assert_eq!(value, &right[field], "{case}: tick={tick} field={field}");
        }
    }
    assert_eq!(
        expected.as_array().unwrap().len(),
        actual.as_array().unwrap().len()
    );
}
#[test]
fn legacy_packets_drive_equipment_and_live_wire_poses() {
    compare("live-session-controls");
}
#[test]
fn native_cookie_replay_pose_and_correction_gates_match_csharp() {
    compare("live-session-native");
}
#[test]
fn attached_clients_survive_ship_round_treasure_mine_id_recycling() {
    compare("live-session-reuse");
}

#[test]
fn real_lethal_callback_ejects_scores_expires_and_respawns() {
    compare("live-session-eject");
}
#[test]
fn lethal_bounds_callback_publishes_the_same_tick_h43_eject_pose() {
    compare("live-session-bounds");
}
#[test]
fn finite_lives_side_out_retires_canonical_ships_and_emits_host_notices() {
    compare("live-session-sideout");
}
#[test]
fn artwork_muzzle_geometry_matches_independent_csharp() {
    compare("live-session-muzzle");
}
#[test]
fn current_target_projects_to_the_existing_h41_lifespan_owner() {
    compare("live-session-target");
}
#[test]
fn gunner_controls_and_orientation_drive_the_carrier_weapon() {
    compare("live-session-gunner");
}
#[test]
fn h54_preflight_membership_owner_and_late_seat_reach_the_live_graph() {
    compare("live-session-teams");
}

#[test]
fn real_projectile_blast_retains_its_killing_weapon_source() {
    compare("live-session-blast");
}
#[test]
fn crowding_lethal_callback_keeps_the_csharp_source_and_host_decision() {
    compare("live-session-crowding");
}

#[test]
fn actual_process_output_relays_hit_messages_to_csharp_recipients() {
    compare("live-session-relay");
}

#[test]
fn retired_projectile_launcher_keeps_credit_across_an_attached_wire_reuse() {
    compare("live-session-retired-credit");
}
#[test]
fn chained_blast_kills_keep_experience_and_full_scores() {
    compare("live-session-bonus");
}
#[test]
fn stale_teams_and_output_never_alias_a_recycled_wire() {
    compare("live-session-stale-team");
}

#[test]
fn stale_incarnation_and_recycled_wire_never_resolve_to_successor() {
    let (mut live, _) = driver::load(&fixtures().join("live-world.json"));
    let identity = live.state.actor(900).unwrap().identity;
    let old = Key {
        world: live.state.key,
        identity,
    };
    let mut sessions = Session::default();
    assert!(sessions.attach(&mut live, 41, 900, 1));
    assert!(live.retire_ship(900));
    live.insert_ship(900, 0, Some(1), 0, Vector::ZERO, 0., None)
        .unwrap();
    assert!(live.resolve_entity(old).is_none());
    assert_ne!(live.state.actor(900).unwrap().identity, identity);
    assert_eq!(sessions.binding(41), Some(old));
    let mut other = old;
    other.world.incarnation += 1;
    assert!(live.resolve_entity(other).is_none());
}
#[test]
fn h24_projects_canonical_handles_and_lends_one_object_allocator() {
    use allegiance_server::{
        data::{catalog::MissionMap, file_map::BootOptions, igc::File, population},
        tick::Owner,
        world::Kind,
    };
    let (mut live, _) = driver::load(&fixtures().join("live-world.json"));
    let core = live.state.core.clone();
    let raw = std::fs::read(fixtures().join("live/map.igc")).unwrap();
    let map = MissionMap::load(&File::parse(&raw, false).unwrap()).unwrap();
    let options = BootOptions {
        civ_ids: vec![0, 1],
        spawn_count: 0,
        initial_population: false,
        replace_stations: false,
        ..Default::default()
    };
    let boot = population::boot(&core, &map, &options).unwrap();
    let mut owner = Owner::new(20);
    let key = owner.bring_up(boot);
    let outer = owner.world_mut(key).unwrap();
    let mut projection = Projection::adopt(&mut live, outer);
    let old = live
        .entities()
        .find(|e| e.kind == ObjectKind::Ship && e.wire == 900)
        .unwrap()
        .key;
    let handle = projection.resolve(old).unwrap();
    assert_eq!(outer.find(Kind::Ship, 900), Some(handle));
    assert!(
        !outer.object_ids.is_live(900),
        "empty allocator placeholder"
    );
    assert!(live.retire_ship(900));
    live.insert_ship(900, 0, Some(1), 1, Vector::ZERO, 0., None)
        .unwrap();
    projection.refresh(&mut live, outer);
    assert!(outer.get(handle).is_none(), "old H24 generation retired");
    assert!(projection.resolve(old).is_none());
    let fresh = live
        .entities()
        .find(|e| e.kind == ObjectKind::Ship && e.wire == 900)
        .unwrap()
        .key;
    let fresh_handle = projection.resolve(fresh).unwrap();
    assert_ne!(fresh_handle, handle);
    live.state.ship_mut(900).unwrap().sector = Some(0);
    projection.refresh(&mut live, outer);
    assert_eq!(
        projection.resolve(fresh),
        Some(fresh_handle),
        "sector movement retains entity generation"
    );
    assert_eq!(outer.get(fresh_handle).unwrap().sector, Some(0));
    assert_eq!(
        outer.object_ids.counter(),
        0,
        "H24 projection never allocates objects"
    );
}
#[test]
fn admission_skips_live_npcs_and_pending_seats_before_attaching_once() {
    let inputs = Inputs {
        working_directory: fixtures(),
        args: vec![],
        environment: Default::default(),
        cpus: 2,
    };
    let boot = Bootstrap::fixture(&fixtures().join("session-process.json"), &inputs).unwrap();
    let mut join = JoinSession::new(boot.join);
    let (mut live, _) = driver::load(&fixtures().join("live-world.json"));
    let (next, reserved) = join.logon_session_mut().ship_allocation_mut();
    *next = 900;
    reserved.extend(
        live.entities()
            .filter(|e| e.kind == ObjectKind::Ship)
            .map(|e| e.wire),
    );
    for (peer, name) in [(41, "Flight Alpha"), (42, "Flight Beta")] {
        join.peer_joined(peer, 0);
        let req = Request {
            peer,
            character_name: Some(name.into()),
            dw_cookie: u32::MAX,
            fedsrv_ver: MSG_VER,
            crc_file_list: -1,
            ..Default::default()
        };
        assert!(join.logon(0, &req).validated);
        join.position(peer, if peer == 41 { 0 } else { 1 });
    }
    join.advance(1);
    join.seat_view_mut(41).unwrap().score = allegiance_server::session::join::engine::Score {
        kills: 7,
        deaths: 2,
        ejections: 1,
        rank: 0,
    };
    live.state.host = Some(allegiance_server::server::live::death::Host::new(
        123, 32767,
    ));
    let snapshot = join.snapshot();
    assert_eq!(snapshot.seats.len(), 2);
    assert_eq!(
        snapshot.seats.iter().map(|s| s.ship_id).collect::<Vec<_>>(),
        vec![903, 904]
    );
    let mut sessions = Session::default();
    sessions
        .synchronize(&mut live, join.config(), &snapshot, |_| true)
        .unwrap();
    let score = live.state.host.as_ref().unwrap().scores[&41];
    assert_eq!((score.kills, score.deaths, score.ejections), (7, 2, 1));
    let first = sessions.binding(41).unwrap();
    sessions
        .synchronize(&mut live, join.config(), &snapshot, |_| true)
        .unwrap();
    assert_eq!(sessions.binding(41), Some(first));
    assert_eq!(sessions.flight.actors.len(), 2);
    sessions
        .synchronize(&mut live, join.config(), &snapshot, |_| false)
        .unwrap();
    assert_eq!(
        live.state
            .ships
            .ship(first.identity)
            .unwrap()
            .equipment
            .state_m,
        0
    );
    assert_eq!(
        live.state
            .ships
            .ship(first.identity)
            .unwrap()
            .equipment
            .inputs
            .controls
            .throttle,
        -1.0
    );
}
