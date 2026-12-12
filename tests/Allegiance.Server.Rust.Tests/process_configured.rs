//! Ordinary boot uses decoded assets and the actual resolved-config entry.
use allegiance_server::{
    config::{Inputs, resolve_text},
    server::{
        Bootstrap,
        configured::{dilation::Dilation, social::Social},
    },
    session::{
        join::engine::JoinSession,
        logon::admission::{MSG_VER, Request},
        social::Chat,
    },
    wire::{export::StationRecord, messages_113_166::MissionParams},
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
fn operator() -> Value {
    let mut v: Value = serde_json::from_slice(
        &std::fs::read(
            root().join("tests/Allegiance.Server.Rust.Tests/fixtures/process/configured-game.json"),
        )
        .unwrap(),
    )
    .unwrap();
    v["artPath"] = json!(
        root()
            .join(v["artPath"].as_str().unwrap())
            .to_string_lossy()
    );
    v
}
fn input() -> Inputs {
    Inputs {
        working_directory: root(),
        args: Vec::new(),
        environment: BTreeMap::new(),
        cpus: 8,
    }
}
fn boot(v: &Value) -> Bootstrap {
    Bootstrap::resolved(resolve_text(&input(), &v.to_string(), &[]).unwrap()).unwrap()
}
#[test]
fn ordinary_boot_projects_real_core_and_not_started_admission() {
    let boot = boot(&operator());
    assert!(!boot.settings.fixture);
    assert_eq!(boot.join.missions.len(), 1);
    assert_eq!(boot.join.missions[0].stage, 0);
    assert_eq!(boot.cold.len(), 1);
    let core = boot.core.as_ref().unwrap();
    assert_eq!(boot.join.world.core_version, core.version);
    assert_eq!(boot.join.world.hulls.len(), core.hulls.rows().len());
    let p = MissionParams::decode_params(&boot.join.world.params).unwrap();
    assert_eq!(p.body.n_teams, 2);
    assert_eq!(p.body.n_max_players_per_team, 2);
    assert!(p.bit(MissionParams::BIT_ALLOW_JOINERS));
    assert!(p.bit(MissionParams::BIT_ALLOW_DEVELOPMENTS));
    assert!(!boot.join.world.sectors.is_empty());
    // The public map has degenerate station axes. C#'s client-safe export
    // must be produced from the decoded map, rather than replayed from JSON.
    let station = StationRecord::decode(&boot.join.world.sectors[0].stations[0].payload).unwrap();
    assert_eq!(station.up, [0., 1., 0.]);
    assert_eq!(station.forward, [0., 0., -1.]);
}
#[test]
fn unsupported_active_modes_still_name_config_before_asset_loading() {
    for (section, path) in [
        (json!({"journal":{"enabled":true}}), "ServerConfig.Journal"),
        (
            json!({"profiler":{"enabled":true}}),
            "ProfilerConfig.Enabled",
        ),
        (
            json!({"bots":{"civStrategy":true}}),
            "BotsConfig.CivStrategy",
        ),
        (
            json!({"broadcast":{"immutableSnapshot":false}}),
            "ServerConfig.Broadcast.ImmutableSnapshot",
        ),
        (
            json!({"showcase":{"incomeMultiplier":2}}),
            "ServerConfig.showcase.incomeMultiplier",
        ),
    ] {
        let mut v = operator();
        v["artPath"] = json!("missing-configured-assets");
        for (key, value) in section.as_object().unwrap() {
            v[key] = value.clone();
        }
        let config = resolve_text(&input(), &v.to_string(), &[]).unwrap();
        let error = Bootstrap::resolved(config)
            .err()
            .expect("unsupported active consumer")
            .to_string();
        assert!(error.contains(path), "{path}: {error}");
    }
    for (setting, path) in [
        ("homeSwap", "ServerConfig.Games.HomeSwap"),
        ("civRotation", "ServerConfig.Games.CivRotation"),
    ] {
        let mut v = operator();
        v["artPath"] = json!("missing-configured-assets");
        v["games"][0][setting] = json!("on");
        let config = resolve_text(&input(), &v.to_string(), &[]).unwrap();
        let error = Bootstrap::resolved(config)
            .err()
            .expect("unsupported rotation policy")
            .to_string();
        assert!(error.contains(path), "{path}: {error}");
    }
}
fn admit(join: &mut JoinSession, peer: u32, side: i16) {
    join.peer_joined(peer, 0);
    assert!(
        join.logon(
            0,
            &Request {
                peer,
                character_name: Some(format!("Pilot{peer}")),
                crc_file_list: -1,
                dw_cookie: u32::MAX,
                fedsrv_ver: MSG_VER,
                ..Default::default()
            }
        )
        .validated
    );
    join.position(peer, side);
    join.advance(0);
}
#[test]
fn late_admission_keeps_configured_chat_debt_and_owner() {
    let mut v = operator();
    v["transport"] = json!({"chatBudgetMax":40,"chatBudgetCost":20,"chatBudgetRefillPerTick":5});
    let boot = boot(&v);
    let mut join = JoinSession::new(boot.join);
    let mut social = Social::new(&boot.settings, &join);
    admit(&mut join, 1, 0);
    social.synchronize(&join, |_| true);
    assert_eq!(
        social
            .owner
            .chat(
                1,
                &Chat {
                    message: "paid".into(),
                    ..Default::default()
                }
            )
            .len(),
        1
    );
    admit(&mut join, 2, 1);
    social.synchronize(&join, |_| true);
    assert_eq!(social.owner.state().budgets, vec![(1, 20)]);
    assert_eq!(social.owner.state().owner_side, Some(0));
    social.advance(0.05);
    assert_eq!(social.owner.state().budgets, vec![(1, 25)]);
}
#[test]
fn fixed_timescale_disables_auto_and_manual_override_survives_observation() {
    let mut v = operator();
    v["liveSettings"] = json!({"timeScale":0.5});
    let config = resolve_text(&input(), &v.to_string(), &[]).unwrap();
    let mut d = Dilation::new(&config, 0.05);
    assert!(d.controller.is_none());
    assert_eq!(d.scale, 0.5);
    assert!(!d.observe(1., 10., false));
    assert_eq!(d.scale, 0.5);
    v["liveSettings"] = json!({});
    let config = resolve_text(&input(), &v.to_string(), &[]).unwrap();
    let mut d = Dilation::new(&config, 0.05);
    assert!(d.observe(0.2, 0.5, false));
    assert!(d.scale < 1.);
    d.manual(0.4);
    assert!(!d.observe(0.001, 10., false));
    assert_eq!(d.scale, 0.4);
}
