use allegiance_server::sim::{
    expendable::*,
    fire::{DamageResult, Hit, Shot},
    motion::{Orientation, Vector},
};
#[derive(Default)]
struct Host {
    draws: usize,
    events: Vec<Event>,
    target: Option<Target>,
    shots: Vec<Shot>,
}
impl Site for Host {
    fn random(&mut self) -> f64 {
        self.draws += 1;
        0.25
    }
    fn target(&self, id: u64) -> Option<Target> {
        self.target.filter(|t| t.id == id)
    }
    fn target_at(&self, index: usize) -> Option<Target> {
        if index == 0 { self.target } else { None }
    }
    fn event(&mut self, e: Event) {
        self.events.push(e);
    }
    fn shot(&mut self, _: u64, _: Option<u64>, s: Shot) {
        self.shots.push(s);
    }
}
fn missile(host: &Host) -> Missile {
    Missile::new(
        MissileType {
            base: BaseType {
                lifespan: 1.0,
                hit_points: 10.0,
                ..BaseType::default()
            },
            acceleration: 10.0,
            ready_time: 0.25,
            chaff_resistance: 1.0,
            ..MissileType::default()
        },
        Launch {
            id: 1,
            sector: 0,
            launcher: None,
            target: Some(2),
            position: Vector::ZERO,
            velocity: Vector::ZERO,
            forward: Vector([0.0, 0.0, -1.0]),
            now: 10.0,
            lock_fraction: 1.0,
            dud: false,
        },
        host,
    )
}
#[test]
fn activation_thrust_without_target_and_following_tick_expiry() {
    let mut h = Host::default();
    let mut m = missile(&h);
    m.update(10.25, false, &mut h);
    assert_eq!(m.velocity, Vector::ZERO);
    m.update(10.5, false, &mut h);
    assert_eq!(m.velocity, Vector([0.0, 0.0, -2.5]));
    assert_eq!(m.position, Vector([0.0, 0.0, -0.625]));
    assert_eq!(h.draws, 0);
    m.update(11.0, false, &mut h);
    assert!(m.live);
    m.update(11.01, false, &mut h);
    assert!(!m.live);
    assert!(matches!(
        h.events.as_slice(),
        [
            Event::Terminate(1),
            Event::MissileDestroyed {
                reason: EndReason::Expired,
                ..
            }
        ]
    ));
}
#[test]
fn spoof_draws_only_for_current_target_including_zero_product() {
    let mut h = Host::default();
    let mut m = missile(&h);
    let ch = Chaff::new(
        3,
        ChaffType {
            base: BaseType {
                lifespan: 1.0,
                ..BaseType::default()
            },
            strength: 0.0,
        },
        Vector::ZERO,
        Vector::ZERO,
        10.0,
    );
    assert!(!spoof(&mut m, 4, ch, &mut h));
    assert_eq!(h.draws, 0);
    assert!(spoof(&mut m, 2, ch, &mut h));
    assert_eq!(h.draws, 1);
    assert_eq!(m.target, Some(3));
    assert!(!spoof(&mut m, 2, ch, &mut h));
    assert_eq!(h.draws, 1);
}
#[test]
fn mine_blast_and_attrition_thresholds_are_distinct() {
    let mut h = Host::default();
    let kind = MineType {
        base: BaseType {
            lifespan: 1.0,
            ..BaseType::default()
        },
        endurance: 1000.0,
        ..MineType::default()
    };
    let mut m = Mine::new(1, kind, Vector::ZERO, Some(9), Some(0), 0, 10.0);
    m.fraction = 0.25;
    m.reduce_strength(0.0, &mut h);
    assert!(m.live);
    m.reduce_strength(0.1, &mut h);
    assert!(!m.live);
    let mut m = Mine::new(2, kind, Vector::ZERO, Some(9), Some(0), 0, 10.0);
    m.fraction = 0.01;
    m.attrition(0.0, &mut h);
    assert!(m.live);
    m.attrition(10000.0, &mut h);
    assert!(!m.live);
}
#[test]
fn probe_draws_delay_burst_exhaustion_and_teleport_order() {
    let mut h = Host {
        target: Some(Target::ship(
            2,
            Some(1),
            0,
            Vector([0.0, 0.0, -20.0]),
            Vector::ZERO,
            1.0,
        )),
        ..Host::default()
    };
    let kind = ProbeType {
        base: BaseType {
            lifespan: 50.0,
            abilities: 0x48,
            ..BaseType::default()
        },
        scanner: 100.0,
        burst: 0.125,
        accuracy: 1.0,
        ammo: 1,
        ripcord: 0.0,
        projectile: Some(allegiance_server::sim::fire::ProjectileType {
            speed: 100.0,
            lifespan: 1.0,
            ..Default::default()
        }),
        ..Default::default()
    };
    let mut p = Probe::new(1, kind, Vector::ZERO, None, Some(0), 0, 10.0, 10.0, &mut h);
    assert_eq!(h.draws, 2);
    assert!(matches!(h.events[0], Event::Teleport { active: true, .. }));
    p.update(15.0, &mut h);
    assert!(h.shots.is_empty());
    p.update(15.3, &mut h);
    assert_eq!(h.shots.len(), 3);
    assert_eq!(h.shots[0].born, 15.0);
    assert_eq!(p.ammo, 0);
    assert!(!p.live);
    assert!(matches!(
        &h.events[1..],
        [
            Event::Terminate(1),
            Event::Teleport { active: false, .. },
            Event::ProbeDestroyed(1)
        ]
    ));
}
#[test]
fn lock_strict_range_and_client_dud_readiness() {
    let h = Host::default();
    let ship = Target::ship(1, Some(0), 0, Vector::ZERO, Vector::ZERO, 1.0);
    let mut target = Target::ship(2, Some(1), 0, Vector([0.0, 0.0, -10.0]), Vector::ZERO, 1.0);
    let kind = MissileType {
        base: BaseType {
            lifespan: 1.0,
            load_time: 2.0,
            ..Default::default()
        },
        initial_speed: 10.0,
        max_lock: 1.0,
        lock_time: 2.0,
        lock_angle: 1.0,
        ..Default::default()
    };
    let mut lock = 0.5;
    update_lock(
        &mut lock,
        kind,
        ship,
        Orientation::default(),
        Some(target),
        false,
        1.0,
        &h,
    );
    assert_eq!(lock, 0.0);
    target.position = Vector([0.0, 0.0, -9.0]);
    update_lock(
        &mut lock,
        kind,
        ship,
        Orientation::default(),
        Some(target),
        false,
        1.0,
        &h,
    );
    assert_eq!(lock, 0.5);
    let mut loaded = 11.0;
    assert!(prepare_launch(kind, 1, 1.0, &mut loaded, &mut lock, 10.0, false, None).is_none());
    let (quality, dud) =
        prepare_launch(kind, 1, 1.0, &mut loaded, &mut lock, 10.0, true, Some(1.0)).unwrap();
    assert!(dud);
    assert_eq!(quality, 0.5);
    assert_eq!(lock, 0.0);
    assert_eq!(loaded, 13.0);
}
#[test]
fn probe_damage_friendly_policy_and_first_death() {
    let mut h = Host::default();
    let mut p = Probe::new(
        1,
        ProbeType {
            base: BaseType {
                hit_points: 10.0,
                lifespan: 10.0,
                ..Default::default()
            },
            ripcord: -1.0,
            ..Default::default()
        },
        Vector::ZERO,
        None,
        Some(0),
        0,
        0.0,
        0.0,
        &mut h,
    );
    let hit = Hit {
        damage_type: 1,
        amount: 10.0,
        time: 1.0,
        position1: Vector::ZERO,
        position2: Vector::ZERO,
        launcher: None,
    };
    assert_eq!(p.receive(hit, &mut h), DamageResult::Killed);
    assert_eq!(p.receive(hit, &mut h), DamageResult::Hull);
    assert_eq!(h.events.len(), 2);
}
#[test]
fn synchronous_retirement_skips_the_next_snapshot_member_and_reuses_slots() {
    struct Owner {
        removed: bool,
        events: Vec<u64>,
    }
    impl Site for Owner {
        fn random(&mut self) -> f64 {
            0.0
        }
        fn target(&self, _: u64) -> Option<Target> {
            None
        }
        fn target_at(&self, _: usize) -> Option<Target> {
            None
        }
        fn present(&self, id: u64) -> bool {
            !(self.removed && id == 2)
        }
        fn event(&mut self, e: Event) {
            if let Event::Terminate(id) = e {
                self.events.push(id);
                if id == 1 {
                    self.removed = true;
                }
            }
        }
    }
    let mut owner = Owner {
        removed: false,
        events: Vec::new(),
    };
    let mut system = Expendables::new(3);
    let kind = ChaffType {
        base: BaseType {
            lifespan: 1.0,
            ..Default::default()
        },
        strength: 1.0,
    };
    for id in 1..=3 {
        system.insert(Body::Chaff(Chaff::new(
            id,
            kind,
            Vector::ZERO,
            Vector::ZERO,
            0.0,
        )));
    }
    system.update(1.0, false, &mut owner);
    assert_eq!(owner.events, [1, 3]);
    assert_eq!(system.iter().count(), 0);
    system.insert(Body::Chaff(Chaff::new(
        4,
        kind,
        Vector::ZERO,
        Vector::ZERO,
        1.0,
    )));
    assert!(system.get(1).is_none());
    assert_eq!(system.iter().next().unwrap().id(), 4);
}
#[test]
fn firing_reveal_retries_until_every_side_has_a_scanner() {
    let mut sides = [
        ProbeVision {
            side: 0,
            known: true,
            scanner: false,
            friendly: true,
            retained: false,
        },
        ProbeVision {
            side: 1,
            known: false,
            scanner: false,
            friendly: true,
            retained: false,
        },
        ProbeVision {
            side: 2,
            known: false,
            scanner: false,
            friendly: false,
            retained: false,
        },
    ];
    assert!(!reveal_on_firing(&mut sides, true));
    assert!(sides[0].retained && sides[1].known);
    assert!(!sides[2].known);
    sides[2].scanner = true;
    assert!(reveal_on_firing(&mut sides, false));
    assert!(sides[2].retained);
}
#[test]
fn notice_filters_and_small_buffer_refusal_are_explicit() {
    let notice = Notice {
        side: Some(0),
        owner_name: "Amber",
        name: "Teleprobe",
        sector_name: "Synthetic",
        active: false,
    };
    let peer = NoticePeer {
        ship: 900,
        same_mission: true,
        side: Some(1),
        seen: false,
        friendly: false,
    };
    let mut text = Vec::new();
    let mut packet = [0u8; 256];
    assert_eq!(
        probe_notice(notice, peer, &mut text, &mut packet).unwrap(),
        None
    );
    let peer = NoticePeer { seen: true, ..peer };
    let n = probe_notice(notice, peer, &mut text, &mut packet)
        .unwrap()
        .unwrap();
    assert_eq!(
        allegiance_server::wire::frame::crc(&packet[..n - 4]),
        u32::from_le_bytes(packet[n - 4..n].try_into().unwrap())
    );
    assert!(probe_notice(notice, peer, &mut text, &mut [0u8; 4]).is_err());
    assert_eq!(
        probe_notice(
            notice,
            NoticePeer {
                same_mission: false,
                ..peer
            },
            &mut text,
            &mut packet
        )
        .unwrap(),
        None
    );
}
#[test]
fn warp_bomb_preparation_precedes_termination_and_preserves_position() {
    struct Transit {
        order: Vec<&'static str>,
    }
    impl Site for Transit {
        fn random(&mut self) -> f64 {
            0.0
        }
        fn target(&self, _: u64) -> Option<Target> {
            None
        }
        fn target_at(&self, _: usize) -> Option<Target> {
            None
        }
        fn prepare_warp_bomb(&mut self, _: u64, _: u64, _: f64) {
            self.order.push("prepare");
        }
        fn event(&mut self, e: Event) {
            if matches!(e, Event::Terminate(_)) {
                self.order.push("terminate");
            }
        }
        fn warp_bomb(&mut self, _: u64, _: u64, _: f64) {
            self.order.push("notify");
        }
    }
    let mut host = Transit { order: Vec::new() };
    let mut m = missile(&Host::default());
    m.kind.base.abilities = 2;
    let mut warp = Target::ship(700, None, 0, Vector::ZERO, Vector::ZERO, 10.0);
    warp.kind = TargetKind::Warp;
    let contact = Vector([10.0, 0.0, 0.0]);
    m.impact(warp, 10.5, 0.1, contact, Vector::ZERO, &mut host);
    assert_eq!(host.order, ["prepare", "terminate", "notify"]);
    assert_eq!(m.position, Vector::ZERO);
    let mut ordinary = missile(&Host::default());
    ordinary.impact(warp, 10.5, 0.1, contact, Vector::ZERO, &mut host);
    assert_eq!(ordinary.position, contact);
}
