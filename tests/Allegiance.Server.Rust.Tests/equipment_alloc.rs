//! Isolated allocation meter for the RS-H40 equipment tick; unsafe forwarding
//! exists only in this test binary (the server crate keeps
//! `#![forbid(unsafe_code)]`).
#[path = "../../tools/rs-equipment-oracle/driver.rs"]
mod driver;
use driver::{Command, Mode, World};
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

#[test]
fn steady_state_equipment_tick_allocates_zero_at_1_and_400_ships() {
    let root = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../tests/Allegiance.Server.Rust.Tests/fixtures/equipment");
    let script =
        serde_json::from_slice(&std::fs::read(root.join("scripted.script.json")).unwrap()).unwrap();
    let tick = || Command {
        ship: 0,
        mode: Mode::BenchTick,
    };
    // Sensitivity control: the meter sees real requests.
    let before = CALLS.load(Ordering::Relaxed);
    std::hint::black_box(vec![7_u8; 4096]);
    assert!(CALLS.load(Ordering::Relaxed) > before);
    for count in [1, 400] {
        // Setup (world + loadout + warmup) is outside the measured window.
        let mut worlds: Vec<_> = (0..count).map(|_| World::new(&script)).collect();
        for w in worlds.iter_mut() {
            for _ in 0..64 {
                std::hint::black_box(w.apply(tick()));
            }
        }
        let start = CALLS.load(Ordering::Relaxed);
        for k in 0..1000 {
            std::hint::black_box(worlds[k % count].apply(tick()));
        }
        let used = CALLS.load(Ordering::Relaxed) - start;
        assert_eq!(
            used, 0,
            "{count} ships: steady-state equipment tick allocated {used} times"
        );
    }
}
