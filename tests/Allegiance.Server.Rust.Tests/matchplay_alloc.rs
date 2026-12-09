//! Test-only allocator forwarding; production and the main test forbid unsafe.
use allegiance_server::{rules::matchplay::*, world::Stage};
use std::{
    alloc::{GlobalAlloc, Layout, System},
    sync::atomic::{AtomicUsize, Ordering},
};
struct Meter;
static CALLS: AtomicUsize = AtomicUsize::new(0);
// SAFETY: pointers and layouts are forwarded unchanged to System.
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
        unsafe { System.dealloc(p, l) }
    }
}
#[global_allocator]
static ALLOC: Meter = Meter;
#[test]
fn predicates_countdown_and_frozen_result_are_allocation_free_after_boot() {
    let mut m = Match::new(
        vec![Side::new(0, "Alpha"), Side::new(1, "Bravo")],
        vec![],
        13,
        (0..101)
            .map(|i| Player::new(i, format!("Pilot {i}"), Some((i % 2) as i16)))
            .collect(),
        vec![1.0; 30],
    );
    m.stage = Stage::Started;
    m.goals.kills = 5;
    m.goals.flags = 5;
    m.goals.artifacts = 5;
    m.goals.money = 1.0;
    m.goals.territory = 70;
    m.goals.duration = 60.0;
    let before = CALLS.load(Ordering::Relaxed);
    let clock = std::time::Instant::now();
    let mut packets = 0;
    for _ in 0..10_000 {
        std::hint::black_box(m.countdown(59.0, false));
        std::hint::black_box(m.flags_kills());
        std::hint::black_box(m.prosperity_artifacts());
        std::hint::black_box(m.stations_decision(None));
        std::hint::black_box(m.inactive(false));
        std::hint::black_box(m.last_restart_bases().count());
    }
    let predicate_ns = clock.elapsed().as_nanos();
    m.declare(
        60.1,
        Some(0),
        "Alpha won by dominating their opponents",
        &mut |e: Output<'_>| {
            if let Output::Publish { packet, .. } = e {
                std::hint::black_box(packet);
                packets += 1;
            }
        },
    );
    let after = CALLS.load(Ordering::Relaxed);
    assert_eq!(after - before, 0, "predicate or finalization allocated");
    assert_eq!(packets, 101);
    eprintln!(
        "matchplay allocation proof: 10000 predicate batches + 101-player/3-chunk game over; allocations=0; predicate_ns={predicate_ns}"
    );
}
