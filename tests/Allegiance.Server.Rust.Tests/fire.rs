//! Independent C# goldens plus callback/ownership boundary regressions.
#[path = "../../tools/rs-fire-oracle/driver.rs"]
mod driver;
use allegiance_server::sim::{fire::*, motion::Vector};

#[test]
fn csharp_fights_match_every_event_draw_and_state_bit() {
    let root = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../tests/Allegiance.Server.Rust.Tests/fixtures/fire");
    for name in [
        "smoke",
        "damage",
        "boundaries",
        "moving",
        "blast",
        "simultaneous",
        "repair",
        "decay",
        "revive",
        "environment",
        "static_targets",
        "modifiers",
        "turret",
        "point_blank",
        "max_range",
        "burnout",
        "lifepod_credit",
        "credit_edges",
        "crowding",
        "reload_cycle",
        "simultaneous_credit",
        "live",
    ] {
        let read = |kind: &str| {
            let o = std::process::Command::new("gzip")
                .arg("-dc")
                .arg(root.join(format!("{name}.{kind}.gz")))
                .output()
                .unwrap();
            assert!(o.status.success());
            o.stdout
        };
        let script = serde_json::from_slice(&read("script.json")).unwrap();
        let expected = String::from_utf8(read("trace")).unwrap();
        let actual = driver::trace(&script);
        assert!(
            actual == expected,
            "C# golden {name}: first mismatch at byte {:?}",
            actual
                .bytes()
                .zip(expected.bytes())
                .position(|(a, b)| a != b)
        );
    }
}

struct Site {
    dealers: Vec<Dealer>,
    killed: usize,
    damaged: usize,
    repair: f32,
    revive: bool,
}
impl DamageSite for Site {
    fn dealer(&self, id: u64) -> Option<Dealer> {
        self.dealers.iter().copied().find(|d| d.id == id)
    }
    fn damaged(&mut self, _: DamageEvent, _: &mut Health, _: &mut f32) {
        self.damaged += 1;
    }
    fn killed(&mut self, _: DamageEvent, _: Option<Dealer>, h: &mut Health, _: &mut f32) {
        self.killed += 1;
        if self.revive {
            h.fraction = 1.0;
        }
    }
    fn repaired(&mut self, _: Dealer, f: f32) {
        self.repair += f;
    }
}
fn health() -> Health {
    Health {
        fraction: 1.0,
        max_hp: 100.0,
        defense: 0,
        shield: Some(Shield {
            max_strength: 100.0,
            defense: 1,
        }),
        threat_to_station: false,
        track: DamageTrack::new(0.0, 32),
    }
}
fn hit(amount: f32) -> Hit {
    Hit {
        damage_type: 1,
        amount,
        time: 0.0,
        position1: Vector::ZERO,
        position2: Vector::ZERO,
        launcher: None,
    }
}
fn victim() -> Victim {
    Victim {
        id: 1,
        side: Some(0),
        mission: 1,
    }
}
fn rules() -> DamageRules<'static> {
    DamageRules {
        matrix: None,
        shield_down: 0.1,
        friendly_fire: false,
        clock: None,
    }
}
fn site() -> Site {
    Site {
        dealers: vec![],
        killed: 0,
        damaged: 0,
        repair: 0.0,
        revive: false,
    }
}

#[test]
fn synchronous_revival_still_returns_killed_and_uses_new_fraction_next_hit() {
    let mut h = health();
    let mut s = site();
    s.revive = true;
    let mut shield = 0.0;
    assert_eq!(
        h.receive(&mut shield, victim(), hit(200.0), rules(), &mut s),
        DamageResult::Killed
    );
    assert_eq!(h.fraction, 1.0);
    assert_eq!(s.killed, 1);
    assert_eq!(
        h.receive(&mut shield, victim(), hit(5.0), rules(), &mut s),
        DamageResult::Hull
    );
    assert_eq!(s.damaged, 1);
}
#[test]
fn zero_matrix_shield_does_not_leak_and_down_shield_still_drains() {
    let mut fraction = 0.8;
    assert_eq!(apply_shield(&mut fraction, 500.0, 100.0, 0.0, 0.1), 0.0);
    assert_eq!(fraction, 0.8);
    fraction = 0.1;
    assert_eq!(apply_shield(&mut fraction, 10.0, 100.0, 2.0, 0.1), 10.0);
    assert_eq!(fraction, 0.0);
}
#[test]
fn damage_clock_retires_one_boundary_per_update_and_generation_wrap_clears() {
    let mut clock = DamageClock::new(0.0);
    clock.update(100.0);
    assert_eq!(clock.generation, 1);
    assert_eq!(clock.next, 10.0);
    let mut t = DamageTrack::new(0.0, 4);
    t.apply(1, 10.0);
    t.synchronize(clock);
    assert_eq!(t.buckets()[0].total, 10.0);
    for _ in 0..7 {
        clock.update(100.0);
    }
    t.synchronize(clock);
    assert!(t.buckets().is_empty());
    assert_eq!(t.slot, 0);
}
#[test]
fn out_of_bounds_bypasses_shield_track_and_hull_damage_matrix() {
    let mut h = health();
    let mut shield = 0.9;
    let mut s = site();
    assert!(out_of_bounds(
        &mut h,
        &mut shield,
        victim(),
        Vector([20.0, 0.0, 0.0]),
        1.0,
        1.0,
        1.0,
        10.0,
        1.0,
        &mut s
    ));
    assert_eq!(h.fraction, (1.0f32 - 3.0 / 50.0));
    assert_eq!(shield, 0.9);
    assert!(h.track.buckets().is_empty());
    assert_eq!(s.damaged, 1);
}
#[test]
fn explosion_surface_boundary_is_strict_and_falloff_uses_surface() {
    let e = Explosion {
        damage_type: 1,
        amount: 100.0,
        radius: 10.0,
        time: 0.0,
        position: Vector::ZERO,
        launcher: None,
        source_part: -1,
    };
    assert_eq!(explosion_amount(e, Vector([15.0, 0.0, 0.0]), 5.0), None);
    assert_eq!(
        explosion_amount(e, Vector([10.0, 0.0, 0.0]), 5.0),
        Some(25.0)
    );
    assert_eq!(
        explosion_amount(e, Vector([3.0, 0.0, 0.0]), 5.0),
        Some(100.0)
    );
}

#[test]
fn chained_blasts_keep_one_snapshot_and_recheck_live_recipients() {
    use std::collections::VecDeque;
    struct Site {
        snapshots: usize,
        hits: Vec<u64>,
        removed: bool,
    }
    impl ExplosionSite for Site {
        fn snapshot(&mut self, t: &mut Vec<ExplosionTarget>, m: &mut Vec<ExplosionTarget>) {
            self.snapshots += 1;
            for i in 0..501 {
                t.push(ExplosionTarget {
                    id: i,
                    position: Vector::ZERO,
                    velocity: Vector::ZERO,
                    state_time: 0.0,
                    radius: 1.0,
                });
            }
            m.push(ExplosionTarget {
                id: 1000,
                position: Vector::ZERO,
                velocity: Vector::ZERO,
                state_time: 0.0,
                radius: 1.0,
            });
        }
        fn live(&self, id: u64) -> bool {
            !(self.removed && id == 1)
        }
        fn current(&self, mut target: ExplosionTarget) -> ExplosionTarget {
            if self.removed && target.id == 1000 {
                target.position = Vector([100.0, 0.0, 0.0]);
            }
            target
        }
        fn damage(&mut self, id: u64, hit: Hit, secondary: &mut VecDeque<Explosion>) {
            self.hits.push(id);
            assert_eq!(hit.damage_type, 1 | NO_WARN | NO_DEBRIS);
            if self.hits.len() == 1 {
                self.removed = true;
                secondary.push_back(Explosion {
                    damage_type: 1,
                    amount: 1.0,
                    radius: 10.0,
                    time: 0.0,
                    position: Vector::ZERO,
                    launcher: None,
                    source_part: -1,
                });
            }
        }
        fn reduce_mine(&mut self, id: u64, _: f32) {
            self.hits.push(id);
        }
    }
    let mut site = Site {
        snapshots: 0,
        hits: Vec::new(),
        removed: false,
    };
    BlastQueue::default().resolve(
        Explosion {
            damage_type: 1,
            amount: 1.0,
            radius: 10.0,
            time: 0.0,
            position: Vector::ZERO,
            launcher: None,
            source_part: -1,
        },
        &mut site,
    );
    assert_eq!(site.snapshots, 1);
    assert_eq!(site.hits.len(), 998);
    assert!(!site.hits.contains(&1));
    assert!(!site.hits.contains(&500));
    assert_eq!(site.hits.iter().filter(|&&id| id == 1000).count(), 0);
}
