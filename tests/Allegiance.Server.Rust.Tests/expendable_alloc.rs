//! Allocator forwarding exists only in this isolated test binary.
use allegiance_server::{
    data::net_random::NetRandom,
    sim::{
        expendable::*,
        fire::{ProjectileType, Shot},
        motion::Vector,
    },
};
use std::{
    alloc::{GlobalAlloc, Layout, System},
    sync::atomic::{AtomicUsize, Ordering},
};
struct Meter;
static CALLS: AtomicUsize = AtomicUsize::new(0);
static FREES: AtomicUsize = AtomicUsize::new(0);
// SAFETY: unmodified pointers/layouts forward to the system allocator.
unsafe impl GlobalAlloc for Meter {
    unsafe fn alloc(&self, l: Layout) -> *mut u8 {
        CALLS.fetch_add(1, Ordering::Relaxed);
        unsafe { System.alloc(l) }
    }
    unsafe fn alloc_zeroed(&self, l: Layout) -> *mut u8 {
        CALLS.fetch_add(1, Ordering::Relaxed);
        unsafe { System.alloc_zeroed(l) }
    }
    unsafe fn realloc(&self, p: *mut u8, l: Layout, n: usize) -> *mut u8 {
        CALLS.fetch_add(1, Ordering::Relaxed);
        unsafe { System.realloc(p, l, n) }
    }
    unsafe fn dealloc(&self, p: *mut u8, l: Layout) {
        FREES.fetch_add(1, Ordering::Relaxed);
        unsafe { System.dealloc(p, l) }
    }
}
#[global_allocator]
static ALLOCATOR: Meter = Meter;

struct Host {
    rng: NetRandom,
    shots: usize,
}
impl Site for Host {
    fn random(&mut self) -> f64 {
        self.rng.next_double()
    }
    fn target(&self, id: u64) -> Option<Target> {
        Some(Target::ship(
            id,
            Some(1),
            0,
            Vector([0.0, 0.0, -20.0]),
            Vector([10.0, 0.0, 0.0]),
            5.0,
        ))
    }
    fn target_at(&self, index: usize) -> Option<Target> {
        if index == 0 { self.target(9999) } else { None }
    }
    fn shot(&mut self, _: u64, _: Option<u64>, _: Shot) {
        self.shots += 1;
    }
}
#[test]
fn heavy_warmed_guidance_wear_bursts_notifications_and_reuse_allocate_nothing() {
    let before = CALLS.load(Ordering::Relaxed);
    std::hint::black_box(vec![1u8; 4096]);
    assert!(CALLS.load(Ordering::Relaxed) > before);
    let mut host = Host {
        rng: NetRandom::new(42),
        shots: 0,
    };
    let mut system = Expendables::new(1200);
    let mut mines = Vec::with_capacity(400);
    let mut probes = Vec::with_capacity(400);
    for i in 0..400 {
        let launch = Launch {
            id: i,
            sector: 0,
            launcher: None,
            target: Some(9999),
            position: Vector::ZERO,
            velocity: Vector::ZERO,
            forward: Vector([0.0, 0.0, -1.0]),
            now: 0.0,
            lock_fraction: 1.0,
            dud: false,
        };
        system.insert(Body::Missile(Missile::new(
            MissileType {
                base: BaseType {
                    lifespan: 10000.0,
                    ..Default::default()
                },
                acceleration: 2.0,
                turn_rate: 1.0,
                ..Default::default()
            },
            launch,
            &host,
        )));
        mines.push(Mine::new(
            400 + i,
            MineType {
                base: BaseType {
                    lifespan: 10000.0,
                    ..Default::default()
                },
                mine_radius: 100.0,
                power: 1.0,
                endurance: 2000.0,
                damage_type: 1,
            },
            Vector::ZERO,
            None,
            Some(0),
            0,
            0.0,
        ));
        probes.push(Probe::new(
            800 + i,
            ProbeType {
                base: BaseType {
                    lifespan: 10000.0,
                    abilities: 0x48,
                    ..Default::default()
                },
                scanner: 1000.0,
                burst: 0.05,
                dispersion: 0.03,
                accuracy: 1.0,
                ammo: 0,
                ripcord: -1.0,
                projectile: Some(ProjectileType {
                    speed: 100.0,
                    lifespan: 1.0,
                    ..Default::default()
                }),
                ..Default::default()
            },
            Vector::ZERO,
            None,
            Some(0),
            0,
            0.0,
            0.0,
            &mut host,
        ));
    }
    use allegiance_server::collision::broadphase::{Collider, Kind};
    let mut colliders = Vec::with_capacity(400);
    for i in 0..200 {
        let x = i as f32 * 100.0;
        colliders.push(Collider::new(
            i * 2,
            Kind::Missile,
            Vector([x, 0.0, 0.0]),
            Vector([0.0, 0.0, -100.0]),
            None,
            1.0,
            false,
        ));
        colliders.push(Collider::new(
            i * 2 + 1,
            Kind::Ship,
            Vector([x, 0.0, -20.0]),
            Vector::ZERO,
            None,
            1.0,
            false,
        ));
    }
    for (i, c) in colliders.iter_mut().enumerate() {
        c.ordinal = i;
        c.set_step(0.0, 0.25);
    }
    let mut combat = CombatPass::new(400, 400);
    let mut text = Vec::with_capacity(256);
    let mut packet = [0u8; 512];
    let mut pass = MinePass::new(1);
    for tick in 0..120 {
        let now = 6.0 + tick as f64 * 0.05;
        let calls = CALLS.load(Ordering::Relaxed);
        let frees = FREES.load(Ordering::Relaxed);
        system.update(now, false, &mut host);
        assert_eq!(combat.detect(&colliders, &[], 0.25).unwrap().len(), 200);
        pass.clear();
        for mine in &mut mines {
            if let Some(hit) = mine.contact(host.target(9999).unwrap(), now, 0.05, &mut host) {
                pass.record(hit);
            }
        }
        for probe in &mut probes {
            probe.update(now, &mut host);
        }
        let first_chaff = 1200 + tick as u64 * 400;
        for id in first_chaff..first_chaff + 400 {
            let ch = Chaff::new(
                id,
                ChaffType {
                    base: BaseType {
                        lifespan: 0.01,
                        radius: 20.0,
                        ..Default::default()
                    },
                    strength: 1.0,
                },
                Vector::ZERO,
                Vector::ZERO,
                now - 0.1,
            );
            system.insert(Body::Chaff(ch));
        }
        system.update(now + 0.001, false, &mut host);
        let n = probe_notice(
            Notice {
                side: Some(0),
                owner_name: "Amber",
                name: "Teleprobe",
                sector_name: "Synthetic sector",
                active: tick % 2 == 0,
            },
            NoticePeer {
                ship: 900,
                same_mission: true,
                side: Some(1),
                seen: true,
                friendly: false,
            },
            &mut text,
            &mut packet,
        )
        .unwrap()
        .unwrap();
        std::hint::black_box(&packet[..n]);
        if tick >= 20 {
            assert_eq!(
                CALLS.load(Ordering::Relaxed),
                calls,
                "tick {tick} allocated"
            );
            assert_eq!(FREES.load(Ordering::Relaxed), frees, "tick {tick} freed");
        }
    }
    assert!(host.shots > 1000);
    assert_eq!(system.iter().count(), 400);
}
