//! Test-only allocator forwarding; production and the main test forbid unsafe.
use allegiance_server::{
    rules::{matchplay::*, showcase::*},
    world::Stage,
};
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
fn full_showcase_tick_and_changing_objectives_allocate_nothing() {
    let c = Config {
        tech_mode: "research".into(),
        match_cap_seconds: 0.,
        finale_timeout_seconds: 3600.,
        ..Config::default()
    };
    let mut m = Match::new(
        vec![Side::new(0, "Alpha"), Side::new(1, "Beta")],
        vec![],
        1,
        (0..400)
            .map(|id| Player::new(id, format!("Pilot {id}"), Some((id % 2) as i16)))
            .collect(),
        vec![1.; 30],
    );
    m.stage = Stage::Started;
    let mut s = Showcase::new("epoch".into(), &c, Game::default());
    s.apply(&c, &mut m);
    assert!(s.arm(
        &c,
        &m,
        0.,
        Request {
            in_mission: true,
            seated_side: Some(0),
            winner: 0,
            epoch: "epoch"
        }
    ));
    let mut o = Objectives::default();
    o.peers = (0..400).map(Peer::new).collect();
    let mut clock = Clock::new(0., 1., true);
    let before = CALLS.load(Ordering::Relaxed);
    let mut sends = 0;
    for _ in 0..1000 {
        let now = clock.advance(1.).unwrap();
        s.advance_countdown(
            &mut m,
            now,
            &mut |_: allegiance_server::rules::matchplay::Output<'_>| {},
        );
        s.advance_finale(
            &mut m,
            now,
            true,
            &mut |_: allegiance_server::rules::matchplay::Output<'_>| {},
        );
        o.advance(&m, s.finale(), now, |_, b| {
            std::hint::black_box(b);
            sends += 1;
        });
        std::hint::black_box(income(100., 0.5, 7, 5000.));
    }
    clock.set_paused(true).unwrap();
    for _ in 0..1000 {
        std::hint::black_box(clock.advance(1.));
    }
    let mut results = 0;
    s.advance_finale(&mut m, 3600., true, &mut |event: Output<'_>| {
        if let Output::Publish { packet, .. } = event {
            std::hint::black_box(packet);
            results += 1;
        }
    });
    let after = CALLS.load(Ordering::Relaxed);
    assert_eq!(after - before, 0);
    assert_eq!(sends, 400_000);
    assert_eq!(results, 1200);
    eprintln!(
        "showcase allocation proof: 1000 active + 1000 paused ticks / 400000 changed notices + 1200 summary/result deliveries; allocations=0"
    );
}
