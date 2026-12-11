#[path = "../../tools/rs-process-oracle/live_world.rs"]
mod driver;
use std::path::Path;
fn reference(case: &str) {
    let root = Path::new(env!("CARGO_MANIFEST_DIR"));
    let path = root
        .join("../../tests/Allegiance.Server.Rust.Tests/fixtures/process")
        .join(format!("{case}.json"));
    let expected = root
        .join("../../tools/rs-process-oracle/goldens")
        .join(format!("{case}.json.gz"));
    let unpack = std::process::Command::new("gzip")
        .arg("-dc")
        .arg(expected)
        .output()
        .unwrap();
    assert!(unpack.status.success(), "public C# reference {case}");
    let expected: serde_json::Value = serde_json::from_slice(&unpack.stdout).unwrap();
    let actual = driver::trace(&path);
    let actual = actual.as_array().unwrap();
    let expected = expected.as_array().unwrap();
    assert_eq!(actual.len(), expected.len(), "{case} snapshot count");
    for (i, (a, e)) in actual.iter().zip(expected).enumerate() {
        for key in e.as_object().unwrap().keys() {
            assert!(a[key] == e[key], "{case} tick {i} field {key}");
        }
    }
}
macro_rules! differential {($($name:ident=>$case:literal),+$(,)?)=>{$(#[test] fn $name(){reference($case);})+};}
differential! {
    csharp_launcher_mount_and_reload=>"live-launcher-mount-reload",
    csharp_last_same_type_topup=>"live-launcher-auto-topup",
    csharp_same_type_before_alternative=>"live-launcher-auto-prefer",
    csharp_first_alternative_and_topup=>"live-launcher-auto-swap",
    csharp_depleted_launcher_removed=>"live-launcher-depleted",
    csharp_held_missile_lock_fire_impact=>"live-missile-held-impact",
    csharp_guidance_and_expiry=>"live-missile-guidance",
    csharp_friendly_lock_refusal=>"live-missile-lock-friendly",
    csharp_hidden_lock_refusal=>"live-missile-lock-hidden",
    csharp_early_request_dud=>"live-missile-client-dud",
    csharp_probe_deployment_and_sight=>"live-probe-held-sight",
    csharp_mine_launcher_deployment=>"live-mine-launcher",
    csharp_chaff_decoy_and_expiry=>"live-chaff-decoy",
    csharp_probe_armed => "live-probe-armed",
    csharp_missile_warp_bomb => "live-missile-warp-bomb",
    csharp_missile_warp_impact => "live-missile-warp-impact",
    csharp_launcher_load_boundary => "live-launcher-load-boundary",
    csharp_missile_request_lock_cap => "live-missile-request-lock-cap",
    csharp_dispenser_request_debounce => "live-dispenser-request-debounce",
    csharp_missile_native_phases => "live-missile-native-phases",
    csharp_missile_sideless_refused => "live-missile-sideless-refused",
    csharp_missile_station_capture => "live-missile-station-capture",
    csharp_chaff_emission => "live-chaff-emission",
    csharp_probe_emission => "live-probe-emission",
    csharp_missile_expiry_blast => "live-missile-expiry-blast",
    csharp_missile_chain_blast => "live-missile-chain-blast",
    csharp_chaff_wire_reuse => "live-chaff-wire-reuse",
    csharp_missile_carrier_velocity => "live-missile-carrier-velocity",
    csharp_probe_moving_drop => "live-probe-moving-drop",
    csharp_probe_station_displace => "live-probe-station-displace",
    csharp_probe_center_preserved => "live-probe-center-preserved",
    csharp_probe_warp_displace => "live-probe-warp-displace",
}

#[test]
fn generation_safe_registry_recycles_armament_without_rebinding_old_targets() {
    use allegiance_server::{
        data::core_parts::Equipment, server::live::registry::ObjectKind, sim::expendable::Body,
    };
    let fixture = Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../tests/Allegiance.Server.Rust.Tests/fixtures/process/live-chaff-decoy.json");
    let (mut world, _) = driver::load(&fixture);
    world.update(0.1).unwrap();
    assert!(world.fire_missile(900, 0.11, false, None));
    assert!(world.fire_dispenser(901, Equipment::ChaffLauncher, 0.11));
    let missile = world
        .entities()
        .find(|e| e.kind == ObjectKind::Missile)
        .unwrap()
        .key;
    let old = world
        .entities()
        .find(|e| e.kind == ObjectKind::Chaff)
        .unwrap();
    world.update(1.61).unwrap();
    assert!(world.resolve_entity(old.key).is_none());
    world.set_object_counter(i32::from(old.wire) - 1);
    assert!(world.mount(901, 293, 0, 1));
    assert!(world.fire_dispenser(901, Equipment::ChaffLauncher, 1.61001));
    let fresh = world
        .entities()
        .find(|e| e.kind == ObjectKind::Chaff)
        .unwrap();
    assert_eq!(fresh.wire, old.wire, "released wire is reusable");
    assert_ne!(fresh.key, old.key, "object identity never recycles");
    world.update(1.66).unwrap();
    let value = world
        .state
        .armament
        .iter()
        .find(|m| m.identity == missile.identity)
        .unwrap();
    let Body::Missile(value) = value.value else {
        panic!("canonical missile body")
    };
    assert_eq!(
        value.target, None,
        "expired decoy cannot rebind through its wire ID"
    );
    assert_eq!(world.state.armament.len(), 2, "expired body was compacted");
}
