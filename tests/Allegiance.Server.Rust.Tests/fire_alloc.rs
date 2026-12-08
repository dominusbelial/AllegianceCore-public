//! External allocator forwarding is isolated here; production forbids unsafe.
use allegiance_server::{
    collision::broadphase::{Collider, Kind},
    sim::{fire::*, motion::Vector},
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
struct Site {
    hits: usize,
    health: Health,
    shield: f32,
}
impl DamageSite for Site {
    fn dealer(&self, _: u64) -> Option<Dealer> {
        None
    }
}
impl CombatSite for Site {
    fn dealer(&self, _: u64) -> Option<Dealer> {
        None
    }
    fn live(&self, _: u64) -> bool {
        true
    }
    fn receive(&mut self, id: u64, hit: Hit) -> DamageResult {
        self.hits += 1;
        let mut sink = Noop;
        self.health.fraction = 1.0;
        self.health.receive(
            &mut self.shield,
            Victim {
                id,
                mission: 1,
                side: None,
            },
            hit,
            DamageRules {
                matrix: None,
                shield_down: 0.1,
                friendly_fire: false,
                clock: None,
            },
            &mut sink,
        )
    }
    fn explosion(&mut self, _: Explosion) {}
}
struct Noop;
impl DamageSite for Noop {
    fn dealer(&self, _: u64) -> Option<Dealer> {
        None
    }
}
#[test]
fn warmed_400_projectile_hit_damage_and_arena_reuse_allocate_nothing() {
    let before = CALLS.load(Ordering::Relaxed);
    std::hint::black_box(vec![1u8; 4096]);
    assert!(CALLS.load(Ordering::Relaxed) > before, "meter sensitivity");
    let mut fire = FireSystem::new(400, 800);
    let mut colliders = Vec::with_capacity(800);
    let pt = ProjectileType {
        power: 2.0,
        radius: 1.0,
        speed: 10.0,
        lifespan: 10.0,
        ..ProjectileType::default()
    };
    let shot = Shot {
        part_id: 1,
        mount: 0,
        scheduled: 0.0,
        born: 0.0,
        position: Vector::ZERO,
        velocity: Vector([10.0, 0.0, 0.0]),
        forward: Vector([1.0, 0.0, 0.0]),
        lifespan: 10.0,
        projectile: pt,
    };
    let mut site = Site {
        hits: 0,
        health: Health {
            fraction: 1.0,
            max_hp: 100.0,
            defense: 0,
            shield: None,
            threat_to_station: false,
            track: DamageTrack::new(0.0, 32),
        },
        shield: 0.0,
    };
    let mut run = |generation: u64| {
        colliders.clear();
        for i in 0..400 {
            let mut c = Collider::new(
                i,
                Kind::Ship,
                Vector([3.0, i as f32 * 10.0, 0.0]),
                Vector::ZERO,
                None,
                1.0,
                false,
            );
            c.ordinal = colliders.len();
            c.set_step(0.0, 1.0);
            colliders.push(c);
            let mut s = shot;
            s.position = Vector([0.0, i as f32 * 10.0, 0.0]);
            fire.insert(Projectile::from_shot(1000 + generation * 400 + i, None, s));
        }
        fire.append_colliders(&mut colliders, 1.0);
        fire.detect_and_resolve(&colliders, &[], 1.0, 1.0, &mut site)
            .unwrap();
    };
    for generation in 0..20 {
        run(generation);
    }
    let calls = CALLS.load(Ordering::Relaxed);
    let frees = FREES.load(Ordering::Relaxed);
    for generation in 20..120 {
        run(generation);
    }
    assert_eq!(
        CALLS.load(Ordering::Relaxed),
        calls,
        "steady-state allocation calls"
    );
    assert_eq!(FREES.load(Ordering::Relaxed), frees, "steady-state frees");
    assert_eq!(site.hits, 48000);
    // The same warmed meter also covers H40's actual weapon/resource state
    // and a many-dealer native damage track, not only projectile detection.
    use allegiance_server::{
        data::{
            core_parts::{Hull, Part},
            net_random::NetRandom,
        },
        sim::equipment,
    };
    let mut hull = vec![0u8; 570];
    hull[450] = 1;
    hull[451] = 1;
    hull[568] = 1;
    for (offset, value) in [(364, 1.0f32), (428, 120.0), (432, 1.75)] {
        hull[offset..offset + 4].copy_from_slice(&value.to_le_bytes());
    }
    hull[444..446].copy_from_slice(&180i16.to_le_bytes());
    let mut part = vec![0u8; 424];
    part[376..378].copy_from_slice(&1i16.to_le_bytes());
    part[400..404].copy_from_slice(&0.125f32.to_le_bytes());
    part[404..408].copy_from_slice(&1f32.to_le_bytes());
    part[412..414].copy_from_slice(&1i16.to_le_bytes());
    let part = Part::decode(&part).unwrap();
    let hull = Hull::decode(&hull).unwrap();
    let mut ship = equipment::Ship::new(hull, equipment::Env::identity(0.5), 0.0);
    ship.state_m = 32768;
    ship.mount_part(&part, 1, 0, 240);
    let mount = Mount {
        mount: 0,
        projectile: pt,
        dispersion: 0.1,
        muzzle: Vector::ZERO,
        carrier_position: Vector::ZERO,
        gunner: None,
        gunner_firing: false,
        target: None,
        speed_ammo: 1.0,
        lifespan_energy: 1.0,
    };
    struct Shots(usize);
    impl ShotSink for Shots {
        fn spawn(&mut self, _: Shot) {
            self.0 += 1;
        }
    }
    let mut shots = Shots(0);
    let mut random = NetRandom::new(41);
    let mut track = DamageTrack::new(0.0, 400);
    for id in 0..400 {
        track.apply(id, 1.0);
    }
    update_weapon(&mut ship, 0, mount, 0.25, &mut random, &mut shots);
    let count = CALLS.load(Ordering::Relaxed);
    let frees = FREES.load(Ordering::Relaxed);
    for i in 2..1002 {
        ship.energy = 120.0;
        ship.ammo = 180;
        update_weapon(
            &mut ship,
            0,
            mount,
            i as f64 * 0.25,
            &mut random,
            &mut shots,
        );
        track.apply(i % 400, 1.0);
    }
    assert_eq!(CALLS.load(Ordering::Relaxed), count);
    assert_eq!(FREES.load(Ordering::Relaxed), frees);
    assert!(shots.0 > 1000);
}
