//! Isolated allocation meter for the RS-H48 economy tick; unsafe forwarding
//! exists only in this test binary (the server crate keeps
//! `#![forbid(unsafe_code)]`). Steady state — a funded-bucket world ticking
//! across payday boundaries — must allocate nothing: the message pool, the
//! event record and the packet scratch buffers are all reused.
use allegiance_server::rules::economy::{Economy, WorldConfig};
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

fn funded_world() -> Economy {
    let mut cfg = WorldConfig::empty();
    cfg.payday_interval = 60.0;
    cfg.income_per_payday = 600.0;
    cfg.starting_money_per_side = 16000.0;
    cfg.sides[0].id = 0;
    cfg.sides[0].civ_income = 0.125;
    cfg.sides[1].id = 1;
    cfg.side_count = 2;
    for (i, (conn, ship, side, wallet)) in [
        (700u32, 10000i16, 0i16, 5000i32),
        (701, 10001, 0, 3000),
        (702, 10002, 1, 1000),
    ]
    .into_iter()
    .enumerate()
    {
        cfg.players[i].conn = conn;
        cfg.players[i].ship_id = ship;
        cfg.players[i].side = side;
        cfg.players[i].wallet = wallet;
    }
    cfg.player_count = 3;
    cfg.buckets[0].side = 0;
    cfg.buckets[0].id = 2;
    cfg.buckets[0].item_type = 3;
    cfg.buckets[0].dev_id = 1;
    cfg.buckets[0].price = 72000;
    cfg.buckets[0].time_to_build = 600;
    cfg.buckets[0].can_buy = true;
    for g in cfg.buckets[0].gas.iter_mut() {
        *g = 1.0;
    }
    cfg.bucket_count = 1;
    let mut engine = Economy::new(cfg);
    engine.set_started(true);
    engine
}

#[test]
fn steady_state_economy_tick_allocates_zero_across_paydays() {
    let mut engine = funded_world();
    // Setup + warmup (the pools reach their steady capacity here); the
    // measured window is only the ticking below.
    engine.initial_payday(0.0);
    engine.bucket_donate(0, 2, 72000);
    for k in 0..64 {
        engine.tick(1.0 + k as f64);
        engine.clear_messages();
        engine.clear_events();
    }
    // Sensitivity control: the meter sees real requests.
    let before = CALLS.load(Ordering::Relaxed);
    std::hint::black_box(vec![7_u8; 4096]);
    assert!(CALLS.load(Ordering::Relaxed) > before);
    // 10,000 ticks across ~166 payday boundaries: zero allocations.
    let start = CALLS.load(Ordering::Relaxed);
    let mut now = 65.0;
    for _ in 0..10_000 {
        now += 0.05;
        engine.tick(now);
        std::hint::black_box(&engine);
        engine.clear_messages();
        engine.clear_events();
    }
    let used = CALLS.load(Ordering::Relaxed) - start;
    assert_eq!(used, 0, "steady-state economy tick allocated {used} times");
}
