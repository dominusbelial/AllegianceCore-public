//! Unsafe forwarding is restricted to this isolated allocator test binary.
use allegiance_server::sim::{
    dock::World,
    motion::Vector,
    orders::{
        native::{Cluster, Target},
        navigation::{self, Completion, Input, Navigation},
        slots::{self, Command, PlayerQueue, Reference, Slots, Type},
    },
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
impl allegiance_server::sim::transit::Site for Host {}
impl navigation::Site for Host {
    fn planned(
        &mut self,
        _: u64,
        _: allegiance_server::sim::orders::native::Result,
        _: &Navigation,
    ) {
        self.0 += 1;
    }
    fn completed(&mut self, _: &mut World, _: u64) {
        self.0 += 1;
    }
}
#[test]
fn warmed_two_hundred_ship_planning_slots_routes_and_expiry_allocate_and_free_nothing() {
    let control = CALLS.load(Ordering::Relaxed);
    std::hint::black_box(vec![1u8; 4096]);
    assert!(CALLS.load(Ordering::Relaxed) > control);
    let (mut world, mut transit) = world(200);
    let mut plans = vec![Navigation::default(); 200];
    let mut slots = vec![Slots::default(); 200];
    let mut queues = vec![PlayerQueue::default(); 200];
    let mut scratch = navigation::Scratch::with_capacity(4, 2);
    let mut host = Host(0);
    let clusters = [
        Cluster {
            id: 0,
            friendly: true,
        },
        Cluster {
            id: 1,
            friendly: true,
        },
    ];
    for slot in &mut slots {
        slot.training = true;
        slot.npc = true;
        slot.pilot = 2;
        slot.autopilot = true;
    }
    for lap in 0..120 {
        for (i, plan) in plans.iter_mut().enumerate() {
            if lap % 10 == 0 {
                plan.new_order();
            }
            let id = i as u64 + 1;
            let t = Target {
                key: 7,
                cluster: 1,
                position: Vector([0.0, 0.0, -5000.0]),
                present: lap % 17 != 0,
                ..Target::default()
            };
            plan.plot(
                &mut world,
                id,
                &mut transit,
                Input {
                    native: lap % 2 == 0,
                    npc: true,
                    autopilot: true,
                    ga: [1.0; 4],
                    now: 1000.1,
                    target: Some(t),
                    completion: Completion::Waypoint,
                    bays: &[],
                    legacy_dock: None,
                    obstacles: &[],
                    ripcord_obstacles: &[],
                    clusters: &clusters,
                    view: lap / 5,
                    allow_ripcord: false,
                },
                &mut scratch,
                &mut host,
            );
            let s = &mut slots[i];
            s.set(
                slots::ACCEPTED,
                Command {
                    target: Some(Reference {
                        handle: 7,
                        kind: Type::Buoy,
                        wire_id: 7,
                    }),
                    id: slots::GOTO,
                },
                &mut (),
            );
            s.complete(7, &mut ());
            s.npc = false;
            queues[i].queue(
                s,
                Command {
                    target: None,
                    id: slots::GOTO,
                },
                (-1, -1),
                1000.0,
                true,
            );
            queues[i].expire(s, 1015.0);
            s.npc = true;
        }
        if lap == 19 {
            CALLS.store(0, Ordering::Relaxed);
            FREES.store(0, Ordering::Relaxed);
        }
    }
    let calls = CALLS.load(Ordering::Relaxed);
    let frees = FREES.load(Ordering::Relaxed);
    assert_eq!((calls, frees), (0, 0));
    assert!(host.0 > 1000);
}
