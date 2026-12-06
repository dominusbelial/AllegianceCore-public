//! Independent real C# boot outcomes and actual canonical UTF-8 bytes.
use allegiance_server::{
    config,
    data::{
        canonical::{self, first_difference},
        catalog::{MissionMap, StaticCore},
        file_map::{self, BootOptions, BootOutcome, Pickable},
        igc::File,
    },
};
use serde_json::{Value, json};
use std::{
    collections::BTreeMap,
    fs,
    path::{Path, PathBuf},
};
fn root() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR")).join("../..")
}
fn fixtures() -> PathBuf {
    root().join("tests/Allegiance.Server.Rust.Tests/fixtures/file_map")
}
fn fixture(name: &str) -> (Vec<u8>, Vec<u8>, BootOptions) {
    let dir = fixtures();
    let cases: Value = serde_json::from_slice(&fs::read(dir.join("cases.json")).unwrap()).unwrap();
    let case = cases
        .as_array()
        .unwrap()
        .iter()
        .find(|c| c["name"] == name)
        .unwrap();
    let options = BootOptions::from_value(
        &serde_json::from_slice(
            &fs::read(dir.join(case["optionsFile"].as_str().unwrap())).unwrap(),
        )
        .unwrap(),
    )
    .unwrap();
    (
        fs::read(dir.join(case["coreFile"].as_str().unwrap())).unwrap(),
        fs::read(dir.join(case["mapFile"].as_str().unwrap())).unwrap(),
        options,
    )
}
#[test]
fn every_csharp_boot_matches_exact_bytes() {
    let dir = fixtures();
    let cases: Value = serde_json::from_slice(&fs::read(dir.join("cases.json")).unwrap()).unwrap();
    for case in cases.as_array().unwrap() {
        let name = case["name"].as_str().unwrap();
        let (core, map, options) = fixture(name);
        let actual = file_map::dump::bytes(&core, &map, &options);
        let expected = fs::read(dir.join(case["expectedFile"].as_str().unwrap())).unwrap();
        if actual != expected {
            let a: Value = serde_json::from_slice(&actual).unwrap();
            let e: Value = serde_json::from_slice(&expected).unwrap();
            panic!(
                "{name}: {}",
                first_difference(&e, &a, "boot")
                    .unwrap_or("canonical byte/escaping difference".into())
            );
        }
    }
}
#[test]
fn negative_control_names_changed_boot_field() {
    let (c, mut m, o) = fixture("arena-2-False");
    let expected = file_map::dump::from_bytes(&c, &m, &o);
    let offset = File::parse(&m, false)
        .unwrap()
        .records()
        .find(|r| r.kind == allegiance_server::data::igc::ObjectType::WARP)
        .unwrap()
        .payload_offset;
    // DataSize wrapper (4), first warp payload, Position.X (60): change the
    // actual input's least significant float bit, then decode and boot again.
    m[4 + offset + 60] ^= 1;
    let actual = file_map::dump::from_bytes(&c, &m, &o);
    let diff = first_difference(&expected, &actual, "boot").unwrap();
    assert!(
        diff.contains("boot.Outcome.Warps[0].Data.Position[0].f32"),
        "{diff}"
    );
    assert_ne!(
        canonical::sha256(&canonical::bytes(&expected)),
        canonical::sha256(&canonical::bytes(&actual))
    );
}
#[test]
fn duplicate_warp_uses_last_owner_and_partner_precedes_direct_sector() {
    for name in ["duplicate-warp", "direct-sector-vs-partner"] {
        let (c, m, o) = fixture(name);
        let core = StaticCore::load(&File::parse(&c, false).unwrap()).unwrap();
        let map = MissionMap::load(&File::parse(&m, false).unwrap()).unwrap();
        let BootOutcome::File(w) = file_map::assemble_bootstrap(&core, &map, &o).unwrap() else {
            panic!("file")
        };
        let expected = if name == "duplicate-warp" { 1060 } else { 1053 };
        let warp = w
            .warps
            .iter()
            .find(|w| w.data.warp_id == if name == "duplicate-warp" { 2152 } else { 2154 })
            .unwrap();
        assert_eq!(
            w.sectors[warp.destination.unwrap()].data.cluster_id,
            expected
        );
    }
}
#[test]
fn debug_removes_only_outbound_warps_and_keeps_dangling_snapshot() {
    let (c, m, o) = fixture("arena-3-True");
    let core = StaticCore::load(&File::parse(&c, false).unwrap()).unwrap();
    let map = MissionMap::load(&File::parse(&m, false).unwrap()).unwrap();
    let BootOutcome::File(w) = file_map::assemble_bootstrap(&core, &map, &o).unwrap() else {
        panic!("file")
    };
    assert_eq!(
        w.warps
            .iter()
            .filter(|w| w.active)
            .map(|w| w.data.warp_id)
            .collect::<Vec<_>>(),
        [2152, 2153, 2184, 2185]
    );
    assert_eq!(
        w.warps
            .iter()
            .filter(|w| w.destination.is_none())
            .map(|w| w.data.warp_id)
            .collect::<Vec<_>>(),
        [2156, 2179]
    );
    assert_eq!(w.initial_spawns[2].station_id, Some(24466));
    assert_eq!(
        map.stations.len(),
        3,
        "debug injection must not mutate cached map"
    );
    assert_eq!(map.warps.len(), 12);
    let again = file_map::assemble_bootstrap(&core, &map, &o)
        .unwrap()
        .canonical()
        .unwrap();
    assert_eq!(
        w.canonical().unwrap(),
        again,
        "reboot has no counter or topology leakage"
    );
}
#[test]
fn home_swap_drops_cross_type_import_order_and_keeps_geometry() {
    let (c, m, o) = fixture("homes-on-1");
    let core = StaticCore::load(&File::parse(&c, false).unwrap()).unwrap();
    let map = MissionMap::load(&File::parse(&m, false).unwrap()).unwrap();
    let BootOutcome::File(swapped) = file_map::assemble_bootstrap(&core, &map, &o).unwrap() else {
        panic!("file")
    };
    assert_eq!(swapped.sectors[1].pickables[0], Pickable::Rock(0));
    assert_eq!(swapped.stations[0].data.position, map.stations[0].position);
    let mut ordinary_options = o.clone();
    ordinary_options.home_swap = "off".into();
    let BootOutcome::File(ordinary) =
        file_map::assemble_bootstrap(&core, &map, &ordinary_options).unwrap()
    else {
        panic!("file")
    };
    assert_ne!(ordinary.sectors[0].pickables, swapped.sectors[0].pickables);
    assert_ne!(
        ordinary.stations[0].data.side_id,
        swapped.stations[0].data.side_id
    );
}
#[test]
fn generated_selection_is_typed_and_never_parses_map() {
    let (c, _, o) = fixture("generated-invalid-map");
    let core = StaticCore::load(&File::parse(&c, false).unwrap()).unwrap();
    // H21's synthetic core has a zero universe radius; H23 now reaches the
    // genuine population refusal instead of returning a deferred descriptor.
    let error = file_map::boot(&core, &MissionMap::default(), &o).unwrap_err();
    assert_eq!(
        error.message,
        "asteroid placement requires a finite positive universe radius and finite lens"
    );
    assert_eq!(
        file_map::dump::from_bytes(&c, &[255], &o)["Error"]["Message"],
        error.message
    );
}
#[test]
fn h17_resolved_config_feeds_file_and_selected_rotation_boot() {
    let inputs = config::Inputs {
        working_directory: std::env::temp_dir(),
        args: Vec::new(),
        environment: BTreeMap::new(),
        cpus: 8,
    };
    let mut config=config::resolve_text(&inputs,r#"{"artPath":"art","games":[{"name":"configured","map":"file.igc","teams":2,"civIds":[0,0],"sideNames":["G","B"],"allowDevelopments":false,"initialMinersPerTeam":3}],"liveSettings":{"debugMode":true,"testUnlock":{"enabled":true,"allTech":false}}}"#,&[]).unwrap();
    let o = BootOptions::from_resolved(&config, 0, 1, 42, None).unwrap();
    assert!(!o.generated);
    assert!(o.debug_mode);
    assert!(!o.research.allow_developments);
    assert_eq!(o.research.initial_miners_per_team, 3);
    assert_eq!(o.civ_seed, 42);
    assert!(o.test_unlock);
    assert!(!o.test_unlock_all_tech);
    config.values["games"][0]["mapGen"] = json!({"type":"Brawl"});
    assert!(
        BootOptions::from_resolved(&config, 0, 1, 42, None)
            .unwrap()
            .generated
    );
    assert!(
        BootOptions::from_resolved(&config, 0, 1, 42, Some(&json!({"mapGen":{"type":"Brawl"}})))
            .unwrap()
            .generated
    );
    assert!(
        !BootOptions::from_resolved(&config, 0, 1, 42, Some(&json!({"map":"rotation.igc"})))
            .unwrap()
            .generated
    );
    assert!(BootOptions::from_resolved(&config, 1, 1, 42, None).is_err());
}
