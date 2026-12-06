//! The compact matrix contains independent C# canonical-byte hashes for every
//! seed/family/side/size combination; check.py also compares all live raw bytes.
use allegiance_server::data::{
    canonical::{self, first_difference},
    net_random::NetRandom,
    topology::{self, MapGenType, MapRandom, Params, RecordingRandom, dump},
};
use serde_json::Value;
fn cases() -> Value {
    serde_json::from_str(include_str!("fixtures/topology/cases.json")).unwrap()
}
fn options(v: &Value) -> (Params, i32, f32) {
    (
        Params {
            map_type: MapGenType(v["Type"].as_i64().unwrap() as i32),
            teams: v["Teams"].as_i64().unwrap() as i32,
            map_size: v["MapSize"].as_i64().unwrap() as i32,
            civ_ids: vec![0; v["CivCount"].as_u64().unwrap() as usize],
        },
        v["Seed"].as_i64().unwrap() as i32,
        f32::from_bits(v["RadiusBits"].as_u64().unwrap() as u32),
    )
}
#[test]
fn all_seeded_topologies_and_ordered_refusals_match_csharp() {
    let cases = cases();
    assert_eq!(cases.as_array().unwrap().len(), 794);
    for case in cases.as_array().unwrap() {
        let (p, seed, radius) = options(&case["options"]);
        let mut rng = RecordingRandom::new(NetRandom::new(seed));
        let result = topology::generate(&p, radius, &mut rng);
        let value = dump::outcome(&result, &rng.draws);
        let bytes = canonical::bytes(&value);
        assert_eq!(
            canonical::sha256(&bytes),
            case["sha256"].as_str().unwrap(),
            "{}",
            case["name"]
        );
        assert_eq!(
            canonical::sha256(&canonical::bytes(&value["Outcome"])),
            case["graphSha256"].as_str().unwrap(),
            "{} graph",
            case["name"]
        );
        assert_eq!(
            canonical::sha256(&canonical::bytes(&value["Draws"])),
            case["drawSha256"].as_str().unwrap(),
            "{} draws",
            case["name"]
        );
        if let Ok(g) = result {
            assert_eq!(g.cluster_sides.len(), g.clusters.len());
            for (i, w) in g.warps.iter().enumerate() {
                assert_eq!(w.warp_id as usize, i);
                assert_eq!(g.warps[w.destination_id as usize].destination_id, w.warp_id);
                assert_eq!(g.clusters[g.destination_sector(i) as usize].name, w.name);
            }
        } else {
            assert!(rng.draws.is_empty(), "validation must precede entropy");
        }
    }
}
#[test]
fn canonical_raw_bytes_match_full_csharp_example() {
    let p = Params {
        teams: 2,
        civ_ids: vec![0; 2],
        ..Params::default()
    };
    let mut rng = RecordingRandom::new(NetRandom::new(42));
    let result = topology::generate(&p, 3000.0, &mut rng);
    assert_eq!(
        canonical::bytes(&dump::outcome(&result, &rng.draws)),
        include_bytes!("fixtures/topology/single-ring.json")
    );
}
#[test]
fn negative_controls_name_changed_field_and_skipped_draw() {
    let p = Params {
        teams: 2,
        civ_ids: vec![0; 2],
        ..Params::default()
    };
    let mut rng = RecordingRandom::new(NetRandom::new(42));
    let mut result = topology::generate(&p, 3000.0, &mut rng);
    let before = dump::outcome(&result, &rng.draws);
    result.as_mut().unwrap().clusters[0].screen_x.0 ^= 1;
    let after = dump::outcome(&result, &rng.draws);
    let field = first_difference(&before, &after, "topology").unwrap();
    assert!(
        field.starts_with("topology.Outcome.Clusters[0].Data.ScreenX.f32:"),
        "{field}"
    );
    assert_ne!(
        canonical::sha256(&canonical::bytes(&before)),
        canonical::sha256(&canonical::bytes(&after))
    );
    let mut skipped = rng.draws.clone();
    skipped.remove(1);
    let draw = dump::first_draw_difference(&rng.draws, &skipped).unwrap();
    assert!(draw.starts_with("Draws[1].Value:"), "{draw}");
    // Also skip a source draw, then run the real generator: the first shifted
    // draw and its affected StarSeed are both localized, not tolerated.
    let mut shifted = RecordingRandom::new(NetRandom::new(42));
    shifted.inner.next_i32();
    let shifted_result = topology::generate(&p, 3000.0, &mut shifted);
    assert!(
        dump::first_draw_difference(&rng.draws, &shifted.draws)
            .unwrap()
            .starts_with("Draws[0].Value:")
    );
    let shifted = dump::outcome(&shifted_result, &shifted.draws);
    let star_seed = first_difference(
        &before["Outcome"]["Clusters"][0]["Data"]["StarSeed"],
        &shifted["Outcome"]["Clusters"][0]["Data"]["StarSeed"],
        "graph.Clusters[0].Data.StarSeed",
    )
    .unwrap();
    assert!(star_seed.starts_with("graph.Clusters[0].Data.StarSeed:"));
}
#[test]
fn seed_precedence_is_lazy_and_population_continues_same_stream() {
    let mut mission = RecordingRandom::new(NetRandom::new(7));
    assert_eq!(
        topology::select_seed(Some(-1), Some(2), Some(&mut mission), || panic!(
            "ambient draw"
        )),
        -1
    );
    assert_eq!(
        topology::select_seed(None, Some(i32::MIN), Some(&mut mission), || panic!(
            "ambient draw"
        )),
        i32::MIN
    );
    assert!(mission.draws.is_empty());
    assert_eq!(
        topology::select_seed(None, None, Some(&mut mission), || panic!("ambient draw")),
        NetRandom::new(7).next_i32()
    );
    assert_eq!(mission.draws.len(), 1);
    assert_eq!(topology::select_seed(None, None, None, || 12345), 12345);
    let p = Params {
        map_type: MapGenType::BRAWL,
        teams: 4,
        civ_ids: vec![99; 4],
        ..Params::default()
    };
    let mut rng = RecordingRandom::new(NetRandom::new(-42));
    let g = topology::generate(&p, 3000.0, &mut rng).unwrap();
    assert_eq!(g.clusters.len(), 1);
    assert!(g.warps.is_empty());
    assert_eq!(g.cluster_sides, [-1]);
    let mut expected = NetRandom::new(-42);
    expected.next_i32();
    expected.next_double();
    expected.next_double();
    for (a, b) in [(250, 751), (250, 751), (0, 72), (1, 9), (50, 101)] {
        expected.next_range(a, b).unwrap();
    }
    assert_eq!(rng.next(), expected.next_i32());
    let map = g.into_map();
    assert!(map.stations.is_empty());
    assert!(map.asteroids.is_empty());
    assert!(map.imported_model_order.is_empty());
}
