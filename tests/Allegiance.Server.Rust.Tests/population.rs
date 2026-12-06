//! Independent production C# boot hashes, plus the live full-byte checker in
//! test_igc_oracle.py. No private records are retained in these fixtures.
use allegiance_server::data::{
    canonical::{self, Canonical, first_difference},
    catalog::{MissionMap, StaticCore},
    file_map::{self, BootOptions, BootOutcome, Pickable},
    igc::File,
    net_random::NetRandom,
    population,
    topology::{self, RecordingRandom},
};
use serde_json::{Value, json};
use std::{
    fs,
    path::{Path, PathBuf},
};
fn directory() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../tests/Allegiance.Server.Rust.Tests/fixtures/population")
}
fn cases() -> Vec<Value> {
    serde_json::from_slice::<Value>(&fs::read(directory().join("cases.json")).unwrap())
        .unwrap()
        .as_array()
        .unwrap()
        .clone()
}
fn inputs(case: &Value) -> (StaticCore, MissionMap, BootOptions) {
    let core = fs::read(directory().join(case["coreFile"].as_str().unwrap())).unwrap();
    let map = fs::read(directory().join(case["mapFile"].as_str().unwrap())).unwrap();
    (
        StaticCore::load(&File::parse(&core, false).unwrap()).unwrap(),
        MissionMap::load(&File::parse(&map, false).unwrap()).unwrap(),
        BootOptions::from_value(&case["options"]).unwrap(),
    )
}
fn case(name: &str) -> Value {
    cases().into_iter().find(|v| v["name"] == name).unwrap()
}
#[test]
fn every_independent_csharp_boot_and_stream_hash_matches() {
    let mut accepted = 0;
    let mut refused = 0;
    for case in cases() {
        let (core, map, options) = inputs(&case);
        let value = population::dump::outcome(&core, &map, &options, false);
        let digest = canonical::sha256(&canonical::bytes(&value));
        assert_eq!(
            digest, case["sha256"],
            "{}: complete boot/transcripts differ from independent C#",
            case["name"]
        );
        for (key, hash) in [
            ("Outcome", "worldSha256"),
            ("MapDraws", "mapDrawSha256"),
            ("MissionDraws", "missionDrawSha256"),
        ] {
            // Oracle encodes a refused world as the literal string "null" in
            // this component hash; full envelope above always hashes JSON null.
            let component = if value[key].is_null() {
                json!("null")
            } else {
                value[key].clone()
            };
            assert_eq!(
                canonical::sha256(&canonical::bytes(&component)),
                case[hash],
                "{}: {key}",
                case["name"]
            );
        }
        if value["Error"].is_null() {
            accepted += 1;
        } else {
            refused += 1;
        }
    }
    assert!(accepted >= 800);
    assert!(refused >= 290);
}
#[test]
fn flipped_ore_field_and_skipped_population_draw_are_named() {
    let (core, map, options) = inputs(&case("SingleRing-2-0-42-False"));
    let mut world = population::boot(&core, &map, &options).unwrap();
    let expected = population::dump::world(&world).unwrap();
    world.map.to_mut().asteroids[0].ore.0 ^= 1;
    let changed = population::dump::world(&world).unwrap();
    let diff = first_difference(&expected, &changed, "population").unwrap();
    assert!(diff.contains("population.Rocks[0].Data.Ore.f32"), "{diff}");
    let p = topology::Params {
        map_type: options.population.map_type,
        teams: options.teams,
        civ_ids: options.civ_ids.clone(),
        map_size: 0,
    };
    let mut rng = RecordingRandom::new(NetRandom::new(42));
    let graph = topology::generate(&p, 10000., &mut rng).unwrap();
    let boundary = rng.draws.len();
    let expected_map =
        population::populate_generated(&core, &p, &options.population, graph, &mut rng).unwrap();
    let mut actual = RecordingRandom::new(NetRandom::new(42));
    let graph = topology::generate(&p, 10000., &mut actual).unwrap();
    actual.inner.next_i32(); // Corrupt the retained RNG at the H22 boundary.
    let actual_map =
        population::populate_generated(&core, &p, &options.population, graph, &mut actual).unwrap();
    let first = topology::dump::first_draw_difference(&rng.draws, &actual.draws).unwrap();
    let ordinal = first
        .split('[')
        .nth(1)
        .unwrap()
        .split(']')
        .next()
        .unwrap()
        .parse::<usize>()
        .unwrap();
    assert!(ordinal >= boundary, "{first}");
    assert_ne!(
        expected_map.asteroids[0].canonical(),
        actual_map.asteroids[0].canonical()
    );
    let mut skipped = rng.draws.clone();
    skipped.remove(boundary);
    let missing = topology::dump::first_draw_difference(&rng.draws, &skipped).unwrap();
    assert!(
        missing.starts_with(&format!("Draws[{boundary}].")),
        "{missing}"
    );
    println!("negative controls: {diff}; source skip {first}; omitted draw {missing}");
}
#[test]
fn generated_boot_owns_its_graph_and_ignores_authored_map_bytes() {
    let entry = case("SingleRing-2-0-42-False");
    let (core, map, options) = inputs(&entry);
    let BootOutcome::Generated(world) = file_map::boot(&core, &map, &options).unwrap() else {
        panic!("generated boot required")
    };
    assert_eq!(world.sectors.len(), 4);
    assert!(world.population.is_some());
    assert_eq!(world.home_sector(0), Some(0));
    assert_eq!(world.home_sector(1), Some(2));
    assert_eq!(world.initial_spawns.len(), 2);
    assert_eq!(
        world
            .population
            .as_ref()
            .unwrap()
            .treasures
            .iter()
            .filter(|t| t.data.treasure_code.0 == 5)
            .count(),
        6
    );
    let raw = fs::read(directory().join("core.bin")).unwrap();
    let value = file_map::dump::from_bytes(&raw, &[255], &options);
    assert!(value["Error"].is_null());
    assert_eq!(value["Outcome"]["Kind"], "generated map");
}
#[test]
fn authored_fill_preserves_existing_rocks_and_appends_registry_after_imports() {
    let (core, map, options) = inputs(&case("authored-False-False"));
    let before = map.asteroids.canonical();
    let w = population::boot(&core, &map, &options).unwrap();
    assert_eq!(
        map.asteroids.canonical(),
        before,
        "cached map must remain immutable"
    );
    assert_eq!(w.map.asteroids[..map.asteroids.len()].canonical(), before);
    let registry = &w.population.as_ref().unwrap().rock_registry;
    let imported: Vec<_> = w
        .sectors
        .iter()
        .flat_map(|s| s.rocks.iter().copied())
        .filter(|&i| i < map.asteroids.len())
        .collect();
    assert_eq!(&registry[..imported.len()], imported);
    assert_eq!(w.map.asteroids.len(), map.asteroids.len() + 25);
    for sector in &w.sectors {
        let treasures: Vec<_> = sector
            .pickables
            .iter()
            .filter_map(|p| {
                if let Pickable::Treasure(i) = p {
                    Some(*i)
                } else {
                    None
                }
            })
            .collect();
        assert_eq!(
            treasures.len(),
            w.population.as_ref().unwrap().sector_treasures[w
                .sectors
                .iter()
                .position(|s| s.data.cluster_id == sector.data.cluster_id)
                .unwrap()]
            .len()
        );
    }
}
#[test]
fn wrapped_asteroid_ids_skip_reserved_values_without_changing_the_source_map() {
    let (core, map, options) = inputs(&case("authored-wrap-ids"));
    let world = population::boot(&core, &map, &options).unwrap();
    assert_eq!(map.asteroids[0].asteroid_id, i16::MAX);
    assert_eq!(map.asteroids[1].asteroid_id, i16::MIN);
    let ids: Vec<_> = world.map.asteroids.iter().map(|a| a.asteroid_id).collect();
    assert_eq!(ids[2], i16::MIN + 1);
    let mut sorted = ids.clone();
    sorted.sort_unstable();
    sorted.dedup();
    assert_eq!(ids.len(), sorted.len());
}
#[test]
fn full_boot_repeatedly_retains_side_order_home_swap_and_no_counter_leaks() {
    let (core, map, options) = inputs(&case("SingleRing-2-1-42-True"));
    let first = population::boot(&core, &map, &options).unwrap();
    let second = population::boot(&core, &map, &options).unwrap();
    assert_eq!(
        population::dump::world(&first).unwrap(),
        population::dump::world(&second).unwrap()
    );
    assert_eq!(first.sides.iter().map(|s| s.id).collect::<Vec<_>>(), [0, 1]);
    assert!(first.swapped);
    // Generated civs are reversed BEFORE stations are authored. Owners
    // 0 and 1 are then swapped by HomeAssignments.Apply.
    assert_eq!(
        first.sectors[first.home_sector(0).unwrap()].data.cluster_id,
        3
    );
    assert_eq!(
        first.sectors[first.home_sector(1).unwrap()].data.cluster_id,
        0
    );
}
