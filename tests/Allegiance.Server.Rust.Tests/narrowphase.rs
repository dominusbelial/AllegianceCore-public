#[allow(dead_code)]
#[path = "../../tools/rs-narrowphase-oracle/driver.rs"]
mod driver;
#[allow(dead_code)]
#[path = "../../tools/rs-narrowphase-oracle/live.rs"]
mod live;
use allegiance_server::{
    collision::{broadphase::*, narrowphase::*},
    sim::motion::Vector,
};

#[test]
fn csharp_goldens_match_all_candidate_results_witness_bits_and_ordered_cache_expansion() {
    let root = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../tests/Allegiance.Server.Rust.Tests/fixtures/narrowphase");
    for name in ["boundaries", "cache", "random", "live", "simplex"] {
        let unpack = |suffix: &str| {
            let output = std::process::Command::new("gzip")
                .arg("-dc")
                .arg(root.join(format!("{name}.{suffix}.gz")))
                .output()
                .unwrap();
            assert!(output.status.success());
            output.stdout
        };
        let input: serde_json::Value = serde_json::from_slice(&unpack("script.json")).unwrap();
        let actual = if name == "live" {
            live::trace(&input)
        } else {
            driver::trace(&input)
        };
        let expected = String::from_utf8(unpack("trace")).unwrap();
        assert_eq!(
            actual.lines().count(),
            expected.lines().count(),
            "C# row count: {name}"
        );
        for (row, (actual, expected)) in actual.lines().zip(expected.lines()).enumerate() {
            assert_eq!(actual, expected, "C# raw-bit golden {name} row {row}");
        }
    }
}
fn body(id: u64, p: [f32; 3], v: [f32; 3]) -> Collider<'static> {
    Collider::new(id, Kind::Ship, Vector(p), Vector(v), None, 1.0, false)
}
#[test]
fn positive_duration_contract_and_inclusive_boundary_are_distinct() {
    let a = body(1, [0.0; 3], [0.0; 3]);
    let b = body(2, [1.0, 0.0, 0.0], [0.0; 3]);
    for dt in [0.0, -0.0, -1.0, f32::NAN, f32::NEG_INFINITY] {
        assert_eq!(
            test_pair(&a, None, &b, None, dt),
            Err(TestError::InvalidDuration)
        );
    }
    assert!(test_boundary_pair(&a, None, &b, None).found);
    let tangent = body(2, [2.0, 0.0, 0.0], [0.0; 3]);
    assert!(!test_boundary_pair(&a, None, &tangent, None).found);
    let moving = body(1, [-3.0, 0.0, 0.0], [100.0, 0.0, 0.0]);
    assert!(test_pair(&moving, None, &a, None, 0.01).unwrap().found);
    assert!(!test_boundary_pair(&moving, None, &a, None).found);
}
#[test]
fn geometry_reuse_preserves_ordered_keys_bitwise_zero_and_original_identities() {
    let mut c = vec![
        body(7, [0.0; 3], [0.0; 3]),
        body(7, [1.0, 0.0, 0.0], [0.0; 3]),
        body(99, [0.0; 3], [0.0; 3]),
        body(20, [1.0, 0.0, 0.0], [0.0; 3]),
    ];
    let pairs = [(0, 1), (1, 2), (0, 3), (2, 3)];
    let mut np = Narrowphase::default();
    np.detect(&c, &pairs, &[], 0.05).unwrap();
    assert_eq!(np.geometric_pair_tests, 2);
    assert_eq!(np.cache_hits, 2);
    assert_eq!(
        np.results()
            .iter()
            .map(|r| (r.object_a, r.object_b))
            .collect::<Vec<_>>(),
        [(7, 7), (7, 99), (7, 20), (99, 20)]
    );
    c[2].velocity.0[0] = -0.0;
    np.detect(&c, &pairs, &[], 0.05).unwrap();
    assert_eq!(np.geometric_pair_tests, 3);
    c[2].velocity.0[0] = 0.0;
    c[0].position.0[0] = 100.0;
    np.detect(&c, &pairs, &[], 0.05).unwrap();
    assert!(!np.results()[0].test.found);
    assert!(np.results()[3].test.found);
}
#[test]
fn every_cached_hit_and_miss_matches_uncached_after_motion_and_population_changes() {
    let mut np = Narrowphase::new(320, 64000);
    let mut bp = Broadphase::default();
    for groups in [1, 2, 20, 301] {
        let mut c: Vec<_> = (0..groups + 1)
            .map(|i| body(i as u64, [(i % groups) as f32 / 8.0, 0.0, 0.0], [0.0; 3]))
            .collect();
        for step in 0..4 {
            for (i, c) in c.iter_mut().enumerate() {
                c.position.0[0] += i as f32 * step as f32 / 100.0;
                c.set_step(0.0, 0.05);
            }
            let pairs = bp.generate(&c, Filter::All);
            np.detect(&c, pairs, &[], 0.05).unwrap();
            for r in np.results() {
                let (i, j) = r.pair;
                let expected = test_pair(&c[i], None, &c[j], None, 0.05).unwrap();
                assert_eq!(r.test, expected);
            }
        }
    }
}

#[test]
fn exact_sphere_tangent_reaches_h37_and_has_double_root_at_one_second() {
    let mut a = body(1, [7.0, 1.0, 0.0], [-4.0, 3.0, 0.0]);
    let mut b = body(2, [0.0; 3], [0.0; 3]);
    a.effective_radius = 2.5;
    b.effective_radius = 2.5;
    a.set_step(0.0, 2.0);
    b.set_step(0.0, 2.0);
    let c = [a, b];
    let mut bp = Broadphase::default();
    assert_eq!(bp.generate(&c, Filter::All), [(0, 1)]);
    let hit = test_pair(&c[0], None, &c[1], None, 2.0).unwrap();
    assert!(hit.found);
    assert_eq!(hit.time.to_bits(), 1.0f32.to_bits());
}

#[test]
fn signaling_nan_simplex_arithmetic_is_quiet_but_vertex_copies_retain_bits() {
    let input = f32::from_bits(0x7fa1_2345);
    let points = [
        Vector([input, 0.0, -0.0]),
        Vector([0.0, 1.0, -0.0]),
        Vector::ZERO,
        Vector::ZERO,
    ];
    let (_, copied, _) = closest_simplex(1, &points);
    assert_eq!(copied.0[0].to_bits(), 0x7fa1_2345);
    let (count, computed, _) = closest_simplex(2, &points);
    assert_eq!(count, 2);
    assert_eq!(computed.0.map(f32::to_bits), [0x7fe1_2345; 3]);
}
