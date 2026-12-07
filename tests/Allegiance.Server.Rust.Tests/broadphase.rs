#[path = "../../tools/rs-broadphase-oracle/driver.rs"]
mod driver;
#[path = "../../tools/rs-broadphase-oracle/live.rs"]
mod live;
use allegiance_server::{collision::broadphase::*, data::canonical::sha256, sim::motion::Vector};

#[test]
fn original_csharp_goldens_cover_every_pair_count_ordinal_and_bound_bit() {
    let root = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../tests/Allegiance.Server.Rust.Tests/fixtures/broadphase");
    let digests: serde_json::Value =
        serde_json::from_slice(&std::fs::read(root.join("digests.json")).unwrap()).unwrap();
    assert!(digests.as_object().unwrap().len() >= 8);
    for (name, expected) in digests.as_object().unwrap() {
        let input = std::process::Command::new("gzip")
            .arg("-dc")
            .arg(root.join(format!("{name}.script.json.gz")))
            .output()
            .expect("gzip required for public compressed fixtures");
        assert!(input.status.success(), "invalid compressed script {name}");
        let s = serde_json::from_slice(&input.stdout).unwrap();
        let actual = if name == "live" {
            live::trace(&s)
        } else {
            driver::trace(&s, false)
        };
        assert_eq!(sha256(actual.as_bytes()), expected["sha256"], "{name}");
        assert_eq!(actual.lines().count() as u64, expected["rows"], "{name}");
    }
}
#[test]
fn sparse_sweep_matches_independent_quadratic_bounds_reference_and_asymmetric_predicate() {
    let mut state = 370_037_u32;
    let mut draw = || {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        state
    };
    let mut bp = Broadphase::new(128, 8192);
    for step in 0..512 {
        let mut c: Vec<_> = (0..draw() % 128)
            .map(|i| {
                let p = Vector(std::array::from_fn(|_| (draw() % 20000) as f32 / 17.0));
                let v = Vector(std::array::from_fn(|_| (draw() % 4000) as f32 - 2000.0));
                let mut c = Collider::new(
                    (i % 7) as u64,
                    Kind::Ship,
                    p,
                    v,
                    None,
                    (draw() % 200) as f32 / 10.0,
                    false,
                );
                c.ordinal = i as usize;
                c.set_step(0.0, [0.0, 0.05, 0.5, -0.1][step % 4]);
                c
            })
            .collect();
        if step % 5 == 0 {
            for c in &mut c {
                c.position = Vector::ZERO;
                c.set_step(0.0, 0.0);
            }
        }
        let predicate = |a: &Collider<'_>, b: &Collider<'_>| a.object <= b.object;
        let mut expected = Vec::new();
        for i in 0..c.len() {
            for j in i + 1..c.len() {
                if predicate(&c[i], &c[j])
                    && (0..3).all(|k| {
                        c[i].bounds_min[k] < c[j].bounds_max[k]
                            && c[i].bounds_max[k] > c[j].bounds_min[k]
                    })
                {
                    expected.push((i, j));
                }
            }
        }
        assert_eq!(
            bp.generate_with(&c, predicate),
            expected,
            "seed=370037 step={step}"
        );
    }
}
#[test]
fn duplicate_identity_does_not_replace_registration_ordinal_and_rebuild_resets_it() {
    let mut bodies = vec![
        Body::new(7, Kind::Ship, Vector::ZERO, Vector::ZERO, 2.0),
        Body::new(7, Kind::Projectile, Vector::ZERO, Vector::ZERO, 1.0),
        Body::new(7, Kind::Ship, Vector::ZERO, Vector::ZERO, 2.0),
    ];
    let mut f = Formation::new(3);
    let mut bp = Broadphase::default();
    f.build(Pass::Combat, &bodies, &[], &[], 0.0);
    f.set_step(Pass::Combat, 0.05);
    assert_eq!(bp.generate(&f.colliders, Filter::Combat), [(0, 1), (1, 2)]);
    let removed = bodies.remove(0);
    bodies.push(removed);
    f.build(Pass::Combat, &bodies, &[], &[], 0.0);
    f.set_step(Pass::Combat, 0.05);
    assert_eq!(
        f.colliders.iter().map(|c| c.ordinal).collect::<Vec<_>>(),
        [0, 1, 2]
    );
    assert_eq!(bp.generate(&f.colliders, Filter::Combat), [(0, 1), (0, 2)]);
}
#[test]
fn shared_h20_hull_stays_borrowed_and_bounds_do_not_expand_to_support_vertices() {
    let text = "2 3 4 5 1.25\n1\n1 1 0 0 0\n1000 0 0 1\n0\n";
    let hull = allegiance_server::data::cvh::File::parse(text).unwrap();
    let mut c = Collider::new(
        1,
        Kind::Ship,
        Vector::ZERO,
        Vector::ZERO,
        Some(&hull),
        3.0,
        false,
    );
    assert!(std::ptr::eq(c.hull.unwrap(), &hull));
    assert_eq!(c.scale, 1.5);
    c.set_step(0.0, 0.05);
    assert_eq!(c.bounds_max, [3.0; 3]);
    c.set_shape(SHAPE_ELLIPSE);
    c.set_step(0.0, 0.05);
    assert_eq!(c.bounds_max, [3.75; 3]);
    c.set_shape(127);
    assert_eq!(c.shape, 1);
    assert_eq!(c.effective_radius, 3.0);
}

#[test]
fn signaling_nan_state_copies_and_arithmetic_match_original_core_regression() {
    // Original Core nonfinite-policy step 25: copied position/start 7f812345,
    // computed endpoint/bounds 7fc12345 (see the public regression receipt).
    let mut c = Collider::new(
        1,
        Kind::Ship,
        Vector([f32::from_bits(0x7f81_2345), 0.0, 0.0]),
        Vector::ZERO,
        None,
        1.0,
        false,
    );
    c.set_step(0.0, 0.05);
    assert_eq!(c.position.0[0].to_bits(), 0x7f81_2345);
    assert_eq!(c.step_start[0].to_bits(), 0x7f81_2345);
    assert_eq!(c.step_stop[0].to_bits(), 0x7fc1_2345);
    assert_eq!(c.bounds_min[0].to_bits(), 0x7fc1_2345);
    assert_eq!(c.bounds_max[0].to_bits(), 0x7fc1_2345);
}
