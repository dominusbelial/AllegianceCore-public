//! Isolated allocation meter; unsafe forwarding exists only in this test binary.
use allegiance_server::{
    collision::broadphase::*, collision::narrowphase::*, data::cvh, sim::motion::Vector,
};
use std::{
    alloc::{GlobalAlloc, Layout, System},
    sync::atomic::{AtomicUsize, Ordering},
};
struct Counting;
static FREES: AtomicUsize = AtomicUsize::new(0);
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
        FREES.fetch_add(1, Ordering::Relaxed);
        unsafe { System.dealloc(p, l) }
    }
}
#[global_allocator]
static ALLOCATOR: Counting = Counting;
#[test]
fn warmed_hull_solves_and_direct_sparse_unique_geometry_paths_allocate_and_free_nothing() {
    use std::hint::black_box;
    let count = CALLS.load(Ordering::Relaxed);
    black_box(vec![7u8; 4096]);
    assert!(
        CALLS.load(Ordering::Relaxed) > count,
        "meter positive control"
    );
    let file=cvh::File::parse("2 1 1 1 1\n1\n4 12 0 0 0\n-1 -1 -1 3\n1 2 3\n1 1 -1 3\n0 2 3\n1 -1 1 3\n0 1 3\n-1 1 1 3\n0 1 2\n").unwrap();
    let supports = [HullSupport::new(&file)];
    for (n, groups) in [(40, 1), (40, 2), (40, 40), (302, 301)] {
        let mut c: Vec<_> = (0..n)
            .map(|i| {
                Collider::new(
                    i as u64,
                    Kind::Ship,
                    Vector([(i % groups) as f32 * 0.00001, 0.1, 0.2]),
                    Vector([-0.01, 0.0, 0.0]),
                    Some(&file),
                    2.0,
                    false,
                )
            })
            .collect();
        let mut bp = Broadphase::default();
        let mut np = Narrowphase::default();
        for _ in 0..2 {
            for c in &mut c {
                c.set_step(0.0, 0.05);
            }
            np.detect(&c, bp.generate(&c, Filter::All), &supports, 0.05)
                .unwrap();
        }
        let allocations = CALLS.load(Ordering::Relaxed);
        let frees = FREES.load(Ordering::Relaxed);
        for _ in 0..4 {
            np.detect(black_box(&c), black_box(bp.pairs()), &supports, 0.05)
                .unwrap();
            black_box(np.results());
        }
        let allocation_delta = CALLS.load(Ordering::Relaxed) - allocations;
        let free_delta = FREES.load(Ordering::Relaxed) - frees;
        assert_eq!(
            (allocation_delta, free_delta),
            (0, 0),
            "n={n} groups={groups}"
        );
    }
}
