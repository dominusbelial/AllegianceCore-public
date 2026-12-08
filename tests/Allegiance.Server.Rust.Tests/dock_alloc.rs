//! Unsafe forwarding is restricted to this isolated allocator test binary.
use allegiance_server::{
    data::{
        core_parts::{Hull, Part},
        net_random::NetRandom,
    },
    sim::{dock::*, equipment, motion::Vector},
};
use std::{
    alloc::{GlobalAlloc, Layout, System},
    sync::atomic::{AtomicUsize, Ordering},
};
struct Meter;
static CALLS: AtomicUsize = AtomicUsize::new(0);
static FREES: AtomicUsize = AtomicUsize::new(0);
// SAFETY: exact pointer/layout forwarding to System; counters only observe.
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
fn hull(cap: i16) -> Hull {
    let mut b = [0u8; 660];
    b[494..496].copy_from_slice(&cap.to_le_bytes());
    b[450] = 4;
    b[451] = 2;
    b[364..368].copy_from_slice(&10f32.to_le_bytes());
    b[424..428].copy_from_slice(&10f32.to_le_bytes());
    Hull::decode(&b).unwrap()
}
fn ship(id: u64, cap: i16) -> Ship {
    let mut s = Ship::new(
        id,
        equipment::Ship::new(hull(cap), equipment::Env::identity(0.5), 1000.0),
    );
    s.mission = Some(1);
    s.side = Some(0);
    s.sector = Some(0);
    s.peer = true;
    s
}
struct Host {
    pod: Hull,
    events: usize,
}
impl Site for Host {
    fn lifepod(&self, _: Option<i16>) -> Option<&Hull> {
        Some(&self.pod)
    }
    fn event(&mut self, _: &mut World, _: Event) {
        self.events += 1;
    }
}
#[test]
fn warmed_rescue_dock_seat_churn_eject_oxygen_and_promotion_allocate_nothing() {
    let control = CALLS.load(Ordering::Relaxed);
    std::hint::black_box(vec![1u8; 4096]);
    assert!(CALLS.load(Ordering::Relaxed) > control);
    let mut w = World::default();
    w.mission_time = 1000.0;
    w.stations.push(Station {
        id: 10000,
        mission: 1,
        sector: 0,
        side: 0,
        position: Vector::ZERO,
        orientation: Default::default(),
        radius: 100.0,
        capabilities: LAND | CAPITAL_LAND | RESTART,
        shield: 1.0,
        dead: false,
        resolved: true,
        launch_position: 0,
        last_launch: f64::NEG_INFINITY,
    });
    for i in 0..400 {
        let cap = if i % 2 == 0 { LIFE_POD } else { RESCUE };
        let mut s = ship(i, cap);
        s.position = Vector([i as f32 * 100.0, 0.0, 0.0]);
        if i % 2 == 1 {
            s.position.0[0] -= 100.0;
        }
        w.register(s);
    }
    let mut c = ship(1000, CARRIER);
    c.station = Some(10000);
    let mut b = [0u8; 424];
    b[376..378].copy_from_slice(&1i16.to_le_bytes());
    let p = Part::decode(&b).unwrap();
    c.equipment.mount_part(&p, 1, 2, 255);
    w.register(c);
    let mut a = ship(1001, FIGHTER);
    a.station = Some(10000);
    w.register(a);
    let mut h = Host {
        pod: hull(LIFE_POD),
        events: 0,
    };
    let mut rng = NetRandom::new(430043);
    let mut scratch = Scratch::with_capacity(402);
    fn step(w: &mut World, h: &mut Host, rng: &mut NetRandom, scratch: &mut Scratch) {
        for i in (0..400).step_by(2) {
            w.ships[i].position = Vector([i as f32 * 100.0, 0.0, 0.0]);
            w.ships[i].set_station(None, 1000.0);
            w.ships[i].deadline = Some(1000.0);
        }
        scratch.begin_tick();
        scratch.rescue_pairs(w, 0, h);
        scratch.drain(w, 1000.0, h);
        for i in (0..400).step_by(2) {
            w.ships[i].set_station(None, 1000.0);
            w.oxygen(i as u64, 1001.0, h);
            w.eject(i as u64, Vector::ZERO, None, rng, h);
            w.dock_at(i as u64, 10000, 1001.0, h);
        }
        let pilot = if !w.ship(1000).unwrap().equipment.parts.is_empty() {
            1000
        } else {
            1001
        };
        let gunner = if pilot == 1000 { 1001 } else { 1000 };
        assert!(w.board(gunner, pilot, 1001.0, h));
        assert!(w.promote(gunner, false, h));
        assert!(w.leave(pilot, gunner, h));
    }
    for _ in 0..20 {
        step(&mut w, &mut h, &mut rng, &mut scratch);
    }
    let calls = CALLS.load(Ordering::Relaxed);
    let frees = FREES.load(Ordering::Relaxed);
    for _ in 0..100 {
        step(&mut w, &mut h, &mut rng, &mut scratch);
    }
    assert_eq!(CALLS.load(Ordering::Relaxed) - calls, 0);
    assert_eq!(FREES.load(Ordering::Relaxed) - frees, 0);
    assert!(h.events > 10000);
}
