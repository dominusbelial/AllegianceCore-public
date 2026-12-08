//! Isolated allocation meter for the RS-H47 treasure steady state; unsafe
//! forwarding exists only in this test binary (the server crate keeps
//! `#![forbid(unsafe_code)]`). The measured window is the treasure tick plus
//! the pickup-grid resolve with no queued events — the production steady
//! state must allocate nothing.
use allegiance_server::sim::{
    motion::Vector,
    treasure::{self, *},
};
use std::{
    alloc::{GlobalAlloc, Layout, System},
    sync::atomic::{AtomicUsize, Ordering},
};
struct Counting;
static CALLS: AtomicUsize = AtomicUsize::new(0);
// SAFETY: all operations forward the original pointer/layout to System unchanged.
unsafe impl GlobalAlloc for Counting {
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
        unsafe { System.dealloc(p, l) }
    }
}
#[global_allocator]
static ALLOCATOR: Counting = Counting;

fn world() -> (Sector, Vec<ModelRef>, Vec<ShipScan>, ScanOut) {
    let mut sector = Sector::new(false);
    // 40 spread treasures: past the 16-entry indexing threshold, two cells.
    for i in 0..40 {
        sector.treasures.push(Treasure::new(
            TreasureData {
                p0: [i as f32 * 300.0, 5000.0, 0.0],
                v0: [1.0, 0.0, 0.0],
                lifespan: 100000.0,
                time0: 0,
                object_id: i as i16,
                treasure_id: 500,
                cluster_id: 0,
                amount: -1,
                code: CODE_CASH,
                create_now: true,
            },
            0,
            1000.0,
        ));
    }
    let models: Vec<ModelRef> = (0..sector.treasures.len())
        .map(ModelRef::Treasure)
        .collect();
    // Ships far from every treasure: no touches, no queued events.
    let ships = vec![
        ShipScan {
            index: 0,
            position: Vector([-50000.0, 0.0, 0.0]),
            collision_velocity: Vector([50.0, 0.0, 0.0]),
            hull_length: 40.0,
            pilot_type: 10,
            side_id: Some(0),
            dead: false,
            station_docked: false,
            habm_rescue: true,
            flag: None,
        },
        ShipScan {
            index: 1,
            position: Vector([-50000.0, 5000.0, 0.0]),
            collision_velocity: Vector::ZERO,
            hull_length: 40.0,
            pilot_type: 10,
            side_id: Some(1),
            dead: false,
            station_docked: false,
            habm_rescue: true,
            flag: None,
        },
    ];
    (sector, models, ships, ScanOut::default())
}

#[test]
fn steady_state_treasure_tick_and_grid_allocate_zero() {
    // Sensitivity control: the meter sees real requests.
    let before = CALLS.load(Ordering::Relaxed);
    std::hint::black_box(vec![7_u8; 4096]);
    assert!(CALLS.load(Ordering::Relaxed) > before);

    let (mut sector, models, ships, mut out) = world();
    // Setup + warmup (grid/candidate/record buffers reach steady capacity).
    for k in 0..64 {
        let now = 1000.0 + (k as f64) * 0.05;
        for t in sector.treasures.iter_mut() {
            std::hint::black_box(t.update(now, false));
        }
        sector.pickups.clear();
        treasure::scan_pickups(&mut sector, &models, &ships, now, 0.05, &mut out);
        std::hint::black_box(());
    }
    let start = CALLS.load(Ordering::Relaxed);
    for k in 64..1064 {
        let now = 1000.0 + (k as f64) * 0.05;
        for t in sector.treasures.iter_mut() {
            std::hint::black_box(t.update(now, false));
        }
        sector.pickups.clear();
        treasure::scan_pickups(&mut sector, &models, &ships, now, 0.05, &mut out);
        std::hint::black_box(());
    }
    let used = CALLS.load(Ordering::Relaxed) - start;
    assert_eq!(
        used, 0,
        "steady-state treasure tick/grid allocated {used} times"
    );
}
