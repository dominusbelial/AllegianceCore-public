//! RS-H69E: complete per-recipient periodic packets from the live world.
#[path = "../../tools/rs-process-oracle/live_world.rs"]
mod driver;
use allegiance_server::{config::Inputs, server::Bootstrap};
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
    assert_eq!(
        expected, actual,
        "{case}: live state and every periodic packet"
    );
}
#[test]
fn live_idle_cadence_discovery_and_refresh_match_production_csharp() {
    compare("live-periodic");
}
#[test]
fn live_motion_and_both_recipients_match_production_csharp() {
    compare("live-periodic-motion");
}
#[test]
fn live_damage_detection_and_ejection_match_production_csharp() {
    compare("live-periodic-damage");
}
#[test]
fn live_targets_drive_ranked_slots_and_target_fractions() {
    compare("live-periodic-targets");
}
#[test]
fn probes_drive_discovery_health_and_visibility() {
    compare("live-periodic-probes");
}
#[test]
fn missiles_drive_lock_position_and_tracking_feedback() {
    compare("live-periodic-missiles");
}
#[test]
fn mine_discovery_orders_the_real_launcher_pose_first() {
    compare("live-periodic-mines");
}
#[test]
fn mining_updates_ore_and_owner_target() {
    compare("live-periodic-mining");
}
#[test]
fn treasure_discovery_reads_live_pickups() {
    compare("live-periodic-treasures");
}
#[test]
fn periodic_output_is_enabled_without_a_fixture_override() {
    let root = fixtures();
    let boot = Bootstrap::fixture(
        &root.join("process.json"),
        &Inputs {
            working_directory: root,
            args: vec![],
            environment: Default::default(),
            cpus: 2,
        },
    )
    .unwrap();
    assert!(boot.periodic_output);
    assert!(!boot.session_flight);
}

#[test]
fn real_countdown_rotates_once_and_drains_the_game_over_worker() {
    use std::{
        process::{Command, Stdio},
        thread,
        time::{Duration, Instant},
    };
    let root = fixtures();
    let mut value: serde_json::Value =
        serde_json::from_slice(&std::fs::read(root.join("normal-game.json")).unwrap()).unwrap();
    value["world"] = root.join("normal-world.json").to_str().unwrap().into();
    value["server"]["artPath"] = root.join("live").to_str().unwrap().into();
    value["server"]["games"][0]["gameLengthSeconds"] = 0.25.into();
    let fixture =
        std::env::temp_dir().join(format!("rs-h69e-countdown-{}.json", std::process::id()));
    std::fs::write(&fixture, serde_json::to_vec(&value).unwrap()).unwrap();
    let mut child = Command::new(env!("CARGO_BIN_EXE_allegiance-server"))
        .arg("--process-fixture")
        .arg(&fixture)
        .stdin(Stdio::null())
        .stdout(Stdio::piped())
        .stderr(Stdio::piped())
        .spawn()
        .unwrap();
    // Real scheduler time, with no peer, manual matcher call or injected end.
    thread::sleep(Duration::from_millis(1500));
    assert!(
        Command::new("kill")
            .args(["-TERM", &child.id().to_string()])
            .status()
            .unwrap()
            .success()
    );
    let start = Instant::now();
    while child.try_wait().unwrap().is_none() {
        if start.elapsed() > Duration::from_secs(8) {
            child.kill().unwrap();
            panic!("countdown process failed to drain");
        }
        thread::sleep(Duration::from_millis(5));
    }
    let output = child.wait_with_output().unwrap();
    std::fs::remove_file(fixture).unwrap();
    assert!(
        output.status.success(),
        "{}",
        String::from_utf8_lossy(&output.stderr)
    );
    let receipt = String::from_utf8(output.stdout).unwrap();
    assert!(
        receipt.contains("[normal-fixture] rotations=1 updateChecks=1 stage=NotStarted"),
        "{receipt}"
    );
    assert!(receipt.contains("[shutdown] clean:"), "{receipt}");
}

#[test]
fn rotation_retains_the_connection_cookie_while_socket_resume_restarts_it() {
    use allegiance_server::session::{
        flight::PoseReceipt,
        join::engine::JoinSession,
        logon::admission::{MSG_VER, Request},
    };
    use allegiance_server::wire::messages_001_035::SetCluster;
    let root = fixtures();
    let boot = Bootstrap::fixture(
        &root.join("process.json"),
        &Inputs {
            working_directory: root,
            args: vec![],
            environment: Default::default(),
            cpus: 2,
        },
    )
    .unwrap();
    let mut join = JoinSession::new(boot.join);
    join.peer_joined(41, 0);
    assert!(
        join.logon(
            0,
            &Request {
                peer: 41,
                character_name: Some("Retained Pilot".into()),
                dw_cookie: u32::MAX,
                fedsrv_ver: MSG_VER,
                crc_file_list: -1,
                ..Default::default()
            }
        )
        .validated
    );
    join.position(41, 0);
    join.advance(1);
    let mut pose = PoseReceipt::default();
    pose.next_cookie(true); // Initial join.
    pose.next_cookie(true); // Undock.
    let retained = join.replay_retained_connection(41, 2, pose.cookie);
    let cookies = |packets: Vec<allegiance_server::session::join::Packet>| {
        packets
            .into_iter()
            .flat_map(|p| p.messages)
            .filter_map(|m| SetCluster::decode(&m).ok().map(|m| m.cookie))
            .collect::<Vec<_>>()
    };
    // Independent native/C# witness: fsship.h:313-321;
    // Server.Lobby.cs:5633-5640, versus ReconnectGrace.cs:340-350.
    assert_eq!(cookies(retained), [3]);
    assert_eq!(cookies(join.replay_join(41, 3)), [1]);
}
