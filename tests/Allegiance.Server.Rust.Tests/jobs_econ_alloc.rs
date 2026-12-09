//! Unsafe forwarding is restricted to this isolated allocator test binary.
use allegiance_server::sim::motion::Vector;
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
#[path = "jobs_econ_support.rs"]
mod support;
#[test]
fn warmed_two_hundred_miners_and_builders_allocate_and_free_nothing() {
    let control = CALLS.load(Ordering::Relaxed);
    std::hint::black_box(vec![1u8; 4096]);
    assert!(CALLS.load(Ordering::Relaxed) > control);
    let (mut w, mut jobs, mut scratch) = support::fixture(200);
    jobs.rocks.clear();
    for id in 1..=200 {
        let mut rock = support::fixture(0).1.rocks.remove(0);
        rock.id = 700 + id;
        rock.position = Vector([id as f32 * 1000.0, 0.0, 0.0]);
        jobs.rocks.push(rock);
        let j = jobs.job_mut(id).unwrap();
        j.mining_target = Some(700 + id);
        w.ship_mut(id).unwrap().position = Vector([id as f32 * 1000.0, 0.0, 40.0]);
        if id > 100 {
            support::builder(&mut w, &mut jobs, id);
            jobs.job_mut(id).unwrap().builder_target = Some(700 + id);
            jobs.start_build(&mut w, id, 700 + id, 1000.0, &mut ());
        }
    }
    for _ in 0..3 {
        jobs.mining_tick(&mut w, 0, 1001.0, 0.01, 0.0, &mut scratch, &mut ());
        jobs.effects_tick(&mut w, 0, 1001.0, &mut scratch, &mut ());
    }
    let a = CALLS.load(Ordering::Relaxed);
    let f = FREES.load(Ordering::Relaxed);
    for _ in 0..100 {
        for job in &mut jobs.jobs {
            job.ore = 0.0;
        }
        jobs.mining_tick(&mut w, 0, 1001.0, 0.01, 0.0, &mut scratch, &mut ());
        jobs.effects_tick(&mut w, 0, 1001.0, &mut scratch, &mut ());
    }
    assert_eq!(CALLS.load(Ordering::Relaxed) - a, 0);
    assert_eq!(FREES.load(Ordering::Relaxed) - f, 0);
}
