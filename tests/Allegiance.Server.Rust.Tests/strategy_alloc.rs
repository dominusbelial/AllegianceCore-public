//! RS-H59 — test-only allocator forwarding; production and the main test forbid
//! unsafe. Proves the steady-state receipt path allocates nothing per tick.
use allegiance_server::{
    data::{catalog::StaticCore, research::ResearchSettings},
    rules::strategy::{self, Hit, HitKind, SideCoverage, SideRuntime, Strategy, WorldFacts},
};
use std::{
    alloc::{GlobalAlloc, Layout, System},
    path::Path,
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

fn core() -> Option<StaticCore> {
    let art = std::env::var("ALLEGIANCE_ARTWORK_PATH").ok()?;
    allegiance_server::rules::rotation::world::load_core(&Path::new(&art).join("PCore001.igc")).ok()
}

#[test]
fn steady_state_receipts_allocate_nothing() {
    let Some(core) = core() else { return };
    let identity = strategy::core_identity(&core);
    let world = WorldFacts {
        match_no: 1,
        cookie: 1,
        sides: vec![(0, 18, vec![1050]), (1, 4, vec![1051])],
    };
    let mut s = Strategy::new(true, "PCore001".into(), 0.15, 1.0);
    s.initialize(
        &core,
        &identity,
        &world,
        &ResearchSettings::default(),
        60.0,
        999,
        "m2xspiderw.igc",
        None,
        false,
        Some(1.0),
        "",
    )
    .unwrap();
    // Prime every receipt key once; only then measure.
    s.record_inventory(7, 0, 14, &[(33, 1), (130, 2)], 0.0);
    s.event(0, "part", 33, 14, 1.0, 0.0);
    s.event(0, "launched", 14, 14, 1.0, 0.0);
    s.event(0, "completed:gunner", 33, 14, 1.0, 0.0);
    s.record_damage(
        0,
        14,
        Some(0),
        Hit {
            kind: HitKind::Gun,
            weapon_kind: HitKind::None,
            source_id: 33,
        },
        2,
        1.0,
        0.5,
    );
    s.record_ore(0, 1.0, 1.0);
    s.record_payday(0, 1.0);
    s.record_station(1, Some(0));
    let runtime = vec![
        SideRuntime {
            coverage: SideCoverage {
                side: 0,
                civ: 18,
                ..SideCoverage::default()
            },
            miners: 0,
            ore_aboard: 0.0,
        },
        SideRuntime {
            coverage: SideCoverage {
                side: 1,
                civ: 4,
                ..SideCoverage::default()
            },
            miners: 0,
            ore_aboard: 0.0,
        },
    ];
    // One flush primes coverage cursors (that path is per-minute, not per-tick).
    let _ = s.flush(&core, &world, 60.0, false, true, &runtime);

    // Warm-up tick: the very first mutable receipt access after priming may
    // lazily touch a map node; steady state is measured after it.
    s.record_inventory(7, 0, 14, &[(33, 1), (130, 2)], 60.5);
    s.event(0, "part", 33, 14, 1.0, 60.5);
    s.event(0, "launched", 14, 14, 1.0, 60.5);
    s.event(0, "completed:gunner", 33, 14, 1.0, 60.5);
    s.record_damage(
        0,
        14,
        Some(0),
        Hit {
            kind: HitKind::Gun,
            weapon_kind: HitKind::None,
            source_id: 33,
        },
        2,
        1.0,
        0.5,
    );
    s.record_ore(0, 1.0, 1.0);
    s.record_payday(0, 1.0);
    s.record_station(1, Some(0));

    let before = CALLS.load(Ordering::Relaxed);
    for tick in 0..10_000 {
        let now = 61.0 + f64::from(tick);
        s.record_inventory(7, 0, 14, &[(33, 1), (130, 2)], now);
        s.event(0, "part", 33, 14, 1.0, now);
        s.event(0, "launched", 14, 14, 1.0, now);
        s.event(0, "completed:gunner", 33, 14, 1.0, now);
        s.record_damage(
            0,
            14,
            Some(0),
            Hit {
                kind: HitKind::Gun,
                weapon_kind: HitKind::None,
                source_id: 33,
            },
            2,
            1.0,
            0.5,
        );
        s.record_ore(0, 1.0, 1.0);
        s.record_payday(0, 1.0);
        s.record_station(1, Some(0));
    }
    let after = CALLS.load(Ordering::Relaxed);
    assert_eq!(
        after - before,
        0,
        "steady-state receipts allocated {} times over 10000 ticks",
        after - before
    );
}
