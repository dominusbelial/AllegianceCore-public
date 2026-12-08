//! Unsafe forwarding is restricted to this isolated allocator test binary.
use allegiance_server::{
    data::net_random::NetRandom,
    sim::{dock::World, motion::Vector, transit::*},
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
#[path = "transit_support.rs"]
mod support;
use support::*;
struct Host(usize);
impl Site for Host {
    fn use_ripcord(&mut self, _: &mut Transit, _: &mut World, _: u64, _: Anchor) -> Use {
        Use::Queue
    }
    fn event(&mut self, _: &mut Transit, _: &mut World, _: Event) {
        self.0 += 1;
    }
}
#[test]
fn warmed_many_ship_transit_routing_countdowns_and_queue_churn_allocate_nothing() {
    let control = CALLS.load(Ordering::Relaxed);
    std::hint::black_box(vec![1u8; 4096]);
    assert!(CALLS.load(Ordering::Relaxed) > control);
    let (mut w, mut t) = world(400);
    w.stations.push(station());
    let mut site = Host(0);
    let mut rng = NetRandom::new(440044);
    let mut scratch = Scratch::default();
    for lap in 0..120 {
        for id in 1..=400 {
            let f = t.flight_mut(id).unwrap();
            f.npc = true;
            t.hit_warp(&mut w, id, 10, &mut rng, &mut site);
        }
        for id in 1..=400 {
            t.hit_warp(&mut w, id, 11, &mut rng, &mut site);
            w.ship_mut(id).unwrap().position = Vector::ZERO;
        }
        for id in 1..=400 {
            t.route(&w, id, 0, 1, &mut scratch, &site);
            t.request(&mut w, id, Some(1), &mut site);
        }
        t.countdown(&mut w, 0, 2.0, &mut scratch, &mut rng, &mut site);
        t.drain_teleports(&mut w, &mut rng, &mut site);
        for id in 1..=400 {
            t.move_to(&mut w, id, 0, &mut site);
        }
        if lap == 19 {
            CALLS.store(0, Ordering::Relaxed);
            FREES.store(0, Ordering::Relaxed);
        }
    }
    let calls = CALLS.load(Ordering::Relaxed);
    let frees = FREES.load(Ordering::Relaxed);
    assert_eq!((calls, frees), (0, 0));
    assert!(site.0 > 400 * 100);
}
