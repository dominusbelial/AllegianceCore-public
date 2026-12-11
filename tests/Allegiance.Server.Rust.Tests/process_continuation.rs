//! Independent production-C# state and wire references for RS-H69I.
#[path = "../../tools/rs-process-oracle/live_world.rs"]
mod driver;
use std::path::Path;

#[test]
fn automatic_carrier_bays_and_synchronous_relaunch_match_csharp() {
    for case in [
        "inside",
        "outside",
        "enemy",
        "missing",
        "reverse",
        "far",
        "launch",
        "twocarriers",
    ] {
        compare(&format!("live-carrier-bay-{case}"));
    }
}

#[test]
fn travel_beyond_the_former_compact_orientation_boundary_matches_csharp() {
    compare("live-auto-long-travel");
}

#[test]
fn docked_view_targets_and_flying_gate_match_csharp() {
    for case in [
        "ship",
        "enemy-seen",
        "enemy-hidden",
        "station",
        "station-hidden",
        "rock",
        "warp",
        "treasure",
        "unknown",
        "wrong-cluster",
        "no-cluster",
        "missing-cluster",
        "flying",
        "missile",
        "mine",
        "probe",
        "chaff",
    ] {
        compare(&format!("live-command-view-{case}"));
    }
}

#[test]
fn wingman_cluster_chase_and_priority_match_csharp() {
    for case in ["chase", "far", "priority-accept", "priority-interrupt"] {
        compare(&format!("live-travel-{case}"));
    }
}

#[test]
fn started_side_reset_refund_and_dock_snapshots_match_csharp() {
    for case in [
        "live-side-started",
        "live-side-started-prices",
        "live-side-started-status",
        "live-side-started-return",
        "live-side-started-nonleader",
        "live-side-started-decline",
        "live-side-started-flag",
        "live-side-started-donors",
        "live-side-started-pending",
        "live-side-started-pending-decline",
        "live-side-started-crew",
        "live-side-started-starting",
        "live-side-started-outside-flag",
        "live-side-started-outside-artifact",
    ] {
        compare(case);
    }
}

#[test]
fn pickup_intercept_refusals_rescue_and_player_queue_match_csharp() {
    for case in [
        "basic",
        "moving",
        "remote",
        "enemy",
        "notpod",
        "player",
        "native",
        "repeat",
        "docked",
        "norescue",
        "priority",
        "peer",
        "native-remote",
    ] {
        compare(&format!("live-pickup-{case}"));
    }
}

fn compare(case: &str) {
    let root = Path::new(env!("CARGO_MANIFEST_DIR")).join("../..");
    let actual = driver::trace(&root.join(format!(
        "tests/Allegiance.Server.Rust.Tests/fixtures/process/{case}.json"
    )));
    let reference = std::process::Command::new("gzip")
        .arg("-dc")
        .arg(root.join(format!("tools/rs-process-oracle/goldens/{case}.json.gz")))
        .output()
        .unwrap();
    assert!(reference.status.success(), "persistent C# reference {case}");
    let expected: serde_json::Value = serde_json::from_slice(&reference.stdout).unwrap();
    for (tick, (expected, actual)) in expected
        .as_array()
        .unwrap()
        .iter()
        .zip(actual.as_array().unwrap())
        .enumerate()
    {
        for (field, value) in expected.as_object().unwrap() {
            assert_eq!(value, &actual[field], "{case} tick={tick} field={field}");
        }
        assert_eq!(
            expected.as_object().unwrap().len(),
            actual.as_object().unwrap().len()
        );
    }
    assert_eq!(
        expected.as_array().unwrap().len(),
        actual.as_array().unwrap().len()
    );
}
