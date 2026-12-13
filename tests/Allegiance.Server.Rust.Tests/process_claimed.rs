//! H69K: real request inputs, ordinary activation and connection retention.
use allegiance_server::{
    config::{Inputs, resolve_text},
    server::{Bootstrap, claimed},
    service::{
        identity::crypto::base64_encode,
        results::{ClaimedGame, effects::read_games},
    },
    session::{
        join::engine::JoinSession,
        logon::admission::{MSG_VER, Request},
    },
    wire::messages_113_166::MissionParams,
};
use serde_json::{Value, json};
use std::{
    collections::BTreeMap,
    path::{Path, PathBuf},
};
fn root() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../..")
        .canonicalize()
        .unwrap()
}
fn request() -> ClaimedGame {
    read_games(
        format!(
            "[{}]",
            include_str!("fixtures/process/claimed-request.json")
        )
        .as_bytes(),
    )
    .unwrap()
    .remove(0)
}
fn config() -> Value {
    let mut v: Value =
        serde_json::from_str(include_str!("fixtures/process/claimed-server.json")).unwrap();
    v["artPath"] = json!(root().join(v["artPath"].as_str().unwrap()));
    v
}
fn boot(v: &Value) -> Bootstrap {
    Bootstrap::resolved(
        resolve_text(
            &Inputs {
                working_directory: root(),
                args: vec![],
                environment: BTreeMap::new(),
                cpus: 8,
            },
            &v.to_string(),
            &[],
        )
        .unwrap(),
    )
    .unwrap()
}
#[test]
fn valid_claim_builds_ordinary_world_password_and_countdown() {
    let empty = boot(&config());
    assert!(empty.cold.is_empty());
    let created = claimed::prepare(&empty.settings, &request()).unwrap();
    assert!(!created.settings.fixture);
    assert!(!created.session_flight);
    assert!(!created.normal_game);
    assert_eq!(created.cold.len(), 1);
    assert_eq!(created.join.missions[0].stage, 0);
    assert_eq!(created.join.missions[0].password, "h69k-public");
    let p = MissionParams::decode_params(&created.join.world.params).unwrap();
    assert_eq!(p.body.dt_game_length, 600.);
    assert_eq!(p.str_game_password(), b"h69k-public");
    assert_eq!(
        created
            .join
            .world
            .sides
            .iter()
            .map(|s| s.name.as_str())
            .collect::<Vec<_>>(),
        ["Team 1", "Team 2"]
    );
}
#[test]
fn malformed_and_non_catalog_claims_do_not_create_worlds() {
    let mut with_grace = boot(&config()).settings;
    with_grace.values["reconnect"] = json!({"enabled":true,"graceSeconds":30});
    assert!(
        claimed::prepare(&with_grace, &request())
            .err()
            .unwrap()
            .to_string()
            .contains("reconnect grace")
    );
    let empty = boot(&config());
    for (field, value) in [
        ("params", ""),
        ("params", "%%%"),
        ("core", "other.igc"),
        ("map", "../art/map.igc"),
        ("map", "/map.igc"),
        ("map", "unknown"),
    ] {
        let mut r = request();
        match field {
            "params" => r.params_wire = value.into(),
            "core" => r.core = value.into(),
            _ => r.map = value.into(),
        }
        assert!(
            claimed::prepare(&empty.settings, &r).is_err(),
            "{field}={value}"
        );
        assert!(empty.join.missions.is_empty());
        assert!(empty.cold.is_empty());
    }
}
#[test]
fn native_request_validation_rejects_nonfinite_goals_and_client_admin_flags() {
    use base64::Engine;
    let empty = boot(&config());
    let original = request();
    let raw = base64::engine::general_purpose::STANDARD
        .decode(&original.params_wire)
        .unwrap();
    let valid = MissionParams::decode(&raw).unwrap();
    for case in 0..6 {
        let mut p = valid;
        match case {
            0 => p.body.dt_game_length = f32::NAN,
            1 => p.body.n_teams = 1,
            2 => p.body.n_max_players_per_team = 101,
            3 => p.body.f_start_countdown = f32::INFINITY,
            4 => p.body.bool_bitfields[4] |= 2,
            5 => p.body.dt_game_length = 0.,
            _ => unreachable!(),
        }
        let mut encoded = vec![0; 256];
        p.encode(&mut encoded).unwrap();
        let mut r = original.clone();
        r.params_wire = base64_encode(&encoded);
        assert!(
            claimed::prepare(&empty.settings, &r).is_err(),
            "case={case}"
        );
    }
}
#[test]
fn ordinary_optional_goal_refusal_remains_and_claim_install_preserves_guard() {
    let empty = boot(&config());
    let created = claimed::prepare(&empty.settings, &request()).unwrap();
    let mut ordinary = config();
    ordinary["games"] = created.settings.values["games"].clone();
    let resolved = resolve_text(
        &Inputs {
            working_directory: root(),
            args: vec![],
            environment: BTreeMap::new(),
            cpus: 8,
        },
        &ordinary.to_string(),
        &[],
    )
    .unwrap();
    assert!(
        Bootstrap::resolved(resolved)
            .err()
            .unwrap()
            .to_string()
            .contains("GameLengthSeconds")
    );
    let mut join = JoinSession::new(created.join.clone());
    join.peer_joined(7, 0);
    let refused = join.logon(
        0,
        &Request {
            peer: 7,
            character_name: Some("Guard test".into()),
            mission_password: Some("wrong-public-password".into()),
            dw_cookie: 1,
            fedsrv_ver: MSG_VER,
            ..Default::default()
        },
    );
    assert!(refused.validated);
    let failures = join.logon_session().guard().connection_failures(7);
    assert!(failures > 0);
    let admission = JoinSession::new(created.join.clone());
    *join.claimed_config_mut() = created.join;
    *join.logon_session_mut().claimed_config_mut() = admission.logon_session().config().clone();
    assert_eq!(
        join.logon_session().guard().connection_failures(7),
        failures
    );
    // The new cookie is visible without re-accepting the physical connection.
    let joined = join.logon(
        1,
        &Request {
            peer: 7,
            character_name: Some("Guard test".into()),
            mission_password: Some("h69k-public".into()),
            dw_cookie: 1,
            fedsrv_ver: MSG_VER,
            ..Default::default()
        },
    );
    assert!(joined.validated);
}

#[test]
fn player_created_no_show_age_is_strict_and_pending_or_connected_players_hold_it() {
    assert!(!claimed::no_shows(4., 14., 0, 0));
    assert!(claimed::no_shows(4., 14.000_001, 0, 0));
    assert!(!claimed::no_shows(4., 15., 1, 0));
    assert!(!claimed::no_shows(4., 15., 0, 1));
    assert!(!claimed::no_shows(4., 3., 0, 0));
}
