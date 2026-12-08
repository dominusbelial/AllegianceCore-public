#[allow(dead_code)]
#[path = "../../tools/rs-contacts-oracle/driver.rs"]
mod driver;
#[allow(dead_code)]
#[path = "../../tools/rs-contacts-oracle/live.rs"]
mod live;
use allegiance_server::{
    collision::{
        broadphase::{Collider, Kind},
        contacts::*,
    },
    sim::motion::Vector,
};
fn body(id: u64, x: f32, v: f32, kind: Kind) -> Body<'static> {
    Body::new(Collider::new(
        id,
        kind,
        Vector([x, 0., 0.]),
        Vector([v, 0., 0.]),
        None,
        1.,
        kind != Kind::Ship,
    ))
}
#[test]
fn independent_csharp_raw_bit_transcripts_and_live_chain() {
    let root = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../tests/Allegiance.Server.Rust.Tests/fixtures/contacts");
    for name in [
        "separation",
        "boundaries",
        "random",
        "live",
        "live-radius32",
        "live-contacts",
    ] {
        let unpack = |suffix: &str| {
            let out = std::process::Command::new("gzip")
                .arg("-dc")
                .arg(root.join(format!("{name}.{suffix}.gz")))
                .output()
                .unwrap();
            assert!(out.status.success(), "missing C# fixture {name}");
            out.stdout
        };
        let input: serde_json::Value = serde_json::from_slice(&unpack("script.json")).unwrap();
        let actual = if input["mode"] == "live" {
            live::trace(&input)
        } else if input["mode"] == "separate" {
            driver::direct(&input)
        } else {
            driver::trace(&input)
        };
        let expected = String::from_utf8(unpack("trace")).unwrap();
        assert_eq!(
            actual.lines().count(),
            expected.lines().count(),
            "{name} row count"
        );
        for (row, (a, b)) in actual.lines().zip(expected.lines()).enumerate() {
            assert_eq!(a, b, "{name} raw-bit row {row}");
        }
    }
}
#[derive(Default)]
struct Events {
    resolved: Vec<(u64, u64)>,
    damage: Vec<(u64, u64)>,
    kill: bool,
}
impl Sink for Events {
    fn event(&mut self, e: Event) {
        if e.kind == KindOfEvent::Resolved {
            self.resolved.push((e.a, e.b));
        }
    }
    fn damage(&mut self, e: Event, _bodies: &mut [Body<'_>]) -> bool {
        self.damage.push((e.a, e.b));
        self.kill
    }
}
#[test]
fn wall_bounce_redetects_third_body_in_same_tick() {
    let mut b = [
        body(90, -4., 8., Kind::Ship),
        body(2, -6., 0., Kind::Ship),
        body(1, 0., 0., Kind::Asteroid),
    ];
    let mut sink = Events::default();
    Contacts::default().resolve(
        &mut b,
        &[],
        0.,
        1.,
        Mode::Native,
        &mut || panic!("not coincident"),
        &mut sink,
    );
    assert!(sink.resolved.len() >= 2);
    assert_eq!(sink.resolved[0], (90, 1));
    assert_eq!(sink.resolved[1], (90, 2));
}
#[test]
fn damage_callbacks_are_ordered_and_killed_hit_suppresses_motion_correction() {
    let mut b = [body(1, -3., 4., Kind::Ship), body(2, 0., 0., Kind::Ship)];
    b[0].hp = 100.;
    b[1].hp = 100.;
    let mut sink = Events {
        kill: true,
        ..Events::default()
    };
    Contacts::default().resolve(
        &mut b,
        &[],
        0.,
        0.5,
        Mode::Legacy,
        &mut || panic!("not coincident"),
        &mut sink,
    );
    assert_eq!(sink.damage, [(1, 2), (1, 2)]);
    assert!(sink.resolved.is_empty());
    assert_eq!(b[0].collider.position.0[0], -3.);
    assert_eq!(b[0].collider.velocity.0[0], 4.);
}
#[test]
fn newborn_never_collides_before_creation_and_boundary_is_inclusive() {
    let mut b = [
        body(1, -1., 4., Kind::Ship),
        body(2, 0., 0., Kind::Asteroid),
    ];
    b[0].movement_start = 0.5;
    struct Times(Vec<f64>);
    impl Sink for Times {
        fn event(&mut self, e: Event) {
            if e.kind == KindOfEvent::Contact {
                self.0.push(e.time);
            }
        }
    }
    let mut times = Times(Vec::new());
    Contacts::default().resolve(&mut b, &[], 0., 0.5, Mode::Native, &mut || 0.25, &mut times);
    assert_eq!(times.0, [0.5]);
    assert!(b[0].collider.velocity.0[0] < 0.);
}
#[test]
fn queue_uses_single_compareto_ordinals_then_shapes_instead_of_ids() {
    let mut c = [
        body(999, 0., 0., Kind::Ship).collider,
        body(1, 0., 0., Kind::Ship).collider,
        body(2, 0., 0., Kind::Ship).collider,
    ];
    for (i, c) in c.iter_mut().enumerate() {
        c.ordinal = i;
    }
    let mut q = Queue::default();
    for (a, b, time, shape_a) in [
        (1, 2, 0., 0),
        (0, 2, -0., 1),
        (0, 1, 0., 1),
        (0, 1, 0., 0),
        (1, 2, f32::NAN, 0),
    ] {
        q.add(Entry {
            a,
            b,
            time,
            shape_a,
            shape_b: 0,
        });
    }
    q.sort(&c);
    assert!(q.entries()[0].time.is_nan());
    assert_eq!(
        q.entries()[1..]
            .iter()
            .map(|e| (e.a, e.b, e.shape_a))
            .collect::<Vec<_>>(),
        [(0, 1, 0), (0, 1, 1), (0, 2, 1), (1, 2, 0)]
    );
}
#[test]
fn uniform_velocities_skip_separation_rng_and_lifepods_exempt_damage() {
    let mut b = [body(1, 0., 1., Kind::Ship), body(2, 0., 1., Kind::Ship)];
    let mut sink = Events::default();
    Contacts::default().resolve(
        &mut b,
        &[],
        0.,
        0.1,
        Mode::Legacy,
        &mut || panic!("equal velocities must not draw"),
        &mut sink,
    );
    assert!(sink.resolved.is_empty());
    b[0].collider.position.0[0] = -3.;
    b[0].collider.velocity.0[0] = 4.;
    b[1].collider.velocity = Vector::ZERO;
    b[0].lifepod = true;
    b[0].hp = 100.;
    b[1].hp = 100.;
    Contacts::default().resolve(
        &mut b,
        &[],
        0.,
        0.5,
        Mode::Legacy,
        &mut || panic!("not coincident"),
        &mut sink,
    );
    assert_eq!(sink.resolved, [(1, 2)]);
    assert!(sink.damage.is_empty());
}

#[test]
fn killed_callback_can_remove_body_without_skipping_second_captured_hp_request() {
    struct Killing {
        calls: usize,
        resolved: bool,
    }
    impl Sink for Killing {
        fn damage(&mut self, e: Event, b: &mut [Body<'_>]) -> bool {
            self.calls += 1;
            if self.calls == 1 {
                assert!(e.amount_a > 0.);
                b[0].hp = 0.;
                b[0].live = false;
                true
            } else {
                assert_eq!(self.calls, 2);
                assert!(
                    e.amount_b > 0.,
                    "second request uses HP captured before first callback"
                );
                false
            }
        }
        fn event(&mut self, e: Event) {
            self.resolved |= e.kind == KindOfEvent::Resolved;
        }
    }
    let mut b = [body(1, -3., 4., Kind::Ship), body(2, 0., 0., Kind::Ship)];
    b[0].hp = 100.;
    b[1].hp = 100.;
    let mut sink = Killing {
        calls: 0,
        resolved: false,
    };
    Contacts::default().resolve(
        &mut b,
        &[],
        0.,
        0.5,
        Mode::Native,
        &mut || panic!("not coincident"),
        &mut sink,
    );
    assert_eq!(sink.calls, 2);
    assert!(!sink.resolved);
    assert_eq!(b[0].collider.position.0[0], -3.);
    assert_eq!(b[1].collider.velocity, Vector::ZERO);
}
#[test]
fn asteroid_exclusion_follows_separation_rng_but_station_preemption_precedes_it() {
    for kind in [Kind::Asteroid, Kind::Station] {
        let mut b = [body(1, 0., 1., Kind::Ship), body(2, 0., 0., kind)];
        b[0].excluded = true;
        let mut draws = 0;
        let mut sink = Events::default();
        Contacts::default().resolve(
            &mut b,
            &[],
            0.,
            0.1,
            Mode::Legacy,
            &mut || {
                draws += 1;
                0.25
            },
            &mut sink,
        );
        assert_eq!(draws, if kind == Kind::Asteroid { 2 } else { 0 });
        assert!(sink.resolved.is_empty());
        assert_eq!(b[0].collider.position, Vector::ZERO);
    }
}

#[test]
fn csharp_separation_preserves_distinct_nan_payloads_in_final_normal() {
    let words = [0x7fa1_2345, 0xffa2_3456, 0x7fc3_4567];
    let mut a = body(1, 0., 0., Kind::Ship).collider;
    a.position = Vector(words.map(f32::from_bits));
    a.velocity = Vector([0.5, 0.6, 0.7]);
    let mut b = body(2, 0., 0., Kind::Ship).collider;
    b.velocity = Vector(words.map(f32::from_bits));
    let result = separate(&a, None, &b, None, 0.1, true, -3, -3, &mut || {
        panic!("NaNs are not coincident centers")
    });
    // Original and pristine Core direct step 106; no tolerance/canonicalization.
    assert_eq!(
        result.normal.0.map(f32::to_bits),
        [0x7fe1_2345, 0x7fe1_2345, 0x7fc3_4567]
    );
}
