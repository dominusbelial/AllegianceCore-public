//! Independent production-C# references for the live host purchase/reward path.
#[path = "../../tools/rs-process-oracle/live_world.rs"]
mod driver;
use std::path::Path;

#[test]
fn npc_auto_launch_and_docked_commands_share_the_real_transition() {
    for suffix in [
        "cooldown",
        "stay",
        "goto",
        "build",
        "mine",
        "order-stay",
        "order-launch",
        "order-enemy",
    ] {
        compare(&format!("live-auto-{suffix}"));
    }
}

#[test]
fn local_wingman_selection_aim_fire_and_retired_references_match_csharp() {
    for suffix in [
        "wingman",
        "wingman-name",
        "wingman-nearest",
        "wingman-retired",
    ] {
        compare(&format!("live-auto-{suffix}"));
    }
}

fn compare(case: &str) {
    let root = Path::new(env!("CARGO_MANIFEST_DIR")).join("../..");
    let actual = driver::trace(&root.join(format!(
        "tests/Allegiance.Server.Rust.Tests/fixtures/process/{case}.json"
    )));
    let output = std::process::Command::new("gzip")
        .arg("-dc")
        .arg(root.join(format!("tools/rs-process-oracle/goldens/{case}.json.gz")))
        .output()
        .unwrap();
    assert!(output.status.success(), "persistent reference {case}");
    let expected: serde_json::Value = serde_json::from_slice(&output.stdout).unwrap();
    assert_eq!(
        expected.as_array().unwrap().len(),
        actual.as_array().unwrap().len(),
        "{case} snapshot count"
    );
    for (tick, (expected, actual)) in expected
        .as_array()
        .unwrap()
        .iter()
        .zip(actual.as_array().unwrap())
        .enumerate()
    {
        for (field, value) in expected.as_object().unwrap() {
            assert_eq!(value, &actual[field], "{case}: tick={tick} field={field}");
        }
        assert_eq!(
            expected.as_object().unwrap().len(),
            actual.as_object().unwrap().len(),
            "{case}: tick={tick} field count"
        );
    }
}
#[test]
fn cash_rewards_follow_peer_wallets_donations_clamps_and_npc_payouts() {
    for case in [
        "live-peer-cash",
        "live-peer-cash-donate",
        "live-peer-cash-clamp",
        "live-peer-cash-npc",
        "live-peer-cash-retired-target",
        "live-peer-cash-parked",
    ] {
        compare(case);
    }
}
#[test]
fn treasure_offer_acknowledgements_accept_decline_and_consume_invalid_choices() {
    for case in [
        "live-peer-part-accept",
        "live-peer-part-decline",
        "live-peer-part-invalid",
        "live-peer-part-pending",
        "live-peer-part-parked-audience",
        "live-peer-powerup",
    ] {
        compare(case);
    }
}
#[test]
fn launcher_offers_use_the_real_h40_capacity_and_mount_deadline() {
    for case in [
        "live-peer-launcher-accept",
        "live-peer-launcher-merge",
        "live-peer-launcher-decline",
    ] {
        compare(case);
    }
}
#[test]
fn purchase_replaces_the_existing_hull_and_preserves_refusals_and_free_hardware() {
    for case in [
        "live-purchase-hull",
        "live-purchase-funds",
        "live-purchase-free-kit",
        "live-purchase-unknown",
        "live-purchase-flying",
        "live-purchase-negative",
    ] {
        compare(case);
    }
}
#[test]
fn successor_salvage_occupancy_and_eleven_equipped_parts_match_the_host() {
    for case in [
        "live-purchase-wide",
        "live-purchase-successor",
        "live-purchase-salvage",
        "live-purchase-occupied",
        "live-purchase-building-tech",
    ] {
        compare(case);
    }
}
#[test]
fn accepted_purchase_launch_rotates_the_cookie_and_publishes_set_cluster() {
    compare("live-purchase-launch");
    compare("live-purchase-mixed");
    compare("live-purchase-launch-repair");
}
#[test]
fn purchase_desired_loadouts_restock_through_the_actual_simulation_dock() {
    for case in [
        "live-purchase-desired-restock",
        "live-purchase-launcher-refill",
        "live-purchase-desired-funds",
        "live-purchase-desired-paid",
    ] {
        compare(case);
    }
}
#[test]
fn purchase_passengers_keep_valid_turrets_or_leave_through_h43() {
    for case in [
        "live-purchase-passenger-hull",
        "live-purchase-passenger-empty",
        "live-purchase-passenger-kept",
    ] {
        compare(case);
    }
}
#[test]
fn production_completions_create_real_npcs_and_preserve_global_allocation() {
    for case in [
        "live-production-wingman",
        "live-production-builder",
        "live-production-layer",
        "live-production-inactive",
        "live-production-wrap",
        "live-production-wave",
        "live-production-lost-home",
    ] {
        compare(case);
    }
}
#[test]
fn production_upgrades_all_stations_and_reconciles_effects_and_large_audiences() {
    for case in [
        "live-production-effects-loss",
        "live-production-audience",
        "live-production-stations",
    ] {
        compare(case);
    }
}
#[test]
fn npc_upgrades_share_h49_selectors_at_tech_change_docking_and_construction() {
    for case in [
        "live-production-npc-upgrade",
        "live-production-npc-parts",
        "live-production-npc-dock",
        "live-production-build-upgrade",
    ] {
        compare(case);
    }
}
#[test]
fn cold_initial_miners_have_real_preferred_parts_and_share_the_server_counter() {
    compare("live-production-boot");
}
#[test]
fn economy_census_exceeds_the_tape_bound_and_transitions_through_parked_peers() {
    for case in [
        "live-peer-wide",
        "live-peer-wide-donate",
        "live-peer-wide-retired",
        "live-peer-wide-transition",
    ] {
        compare(case);
    }
}
#[test]
fn peer_bucket_investment_drives_the_same_live_production_and_preserves_refusals() {
    for case in [
        "live-production-peer-donate",
        "live-production-peer-donate-refund",
        "live-production-peer-donate-funds",
        "live-production-peer-donate-negative",
        "live-production-peer-donate-unknown",
    ] {
        compare(case);
    }
}
