//! Isolated allocation meter; unsafe forwarding exists only in this test binary.
use allegiance_server::{collision::broadphase::*, sim::motion::Vector};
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
fn warmed_collider_formation_and_sparse_dense_candidates_allocate_nothing() {
    let before = CALLS.load(Ordering::Relaxed);
    std::hint::black_box(vec![7u8; 4096]);
    assert!(
        CALLS.load(Ordering::Relaxed) > before,
        "allocation meter positive control"
    );
    for n in [40, 400, 2000] {
        let mut bodies: Vec<_> = (0..n)
            .map(|i| {
                Body::new(
                    i as u64,
                    if i % 2 == 0 {
                        Kind::Ship
                    } else {
                        Kind::Projectile
                    },
                    Vector::ZERO,
                    Vector([1.0, 0.0, 0.0]),
                    2.0,
                )
            })
            .collect();
        let mut formation = Formation::new(n);
        let mut bp = Broadphase::new(n, n * (n - 1) / 2);
        // Warm every path and the complete dense high-water mark.
        formation.build(Pass::Combat, &bodies, &[], &[], 0.0);
        formation.set_step(Pass::Combat, 0.05);
        bp.generate(&formation.colliders, Filter::All);
        let before = CALLS.load(Ordering::Relaxed);
        let frees = FREES.load(Ordering::Relaxed);
        for step in 0..12 {
            for (i, b) in bodies.iter_mut().enumerate() {
                b.position = if step % 2 == 0 {
                    Vector([i as f32 * 4.0, 0.0, 0.0])
                } else {
                    Vector::ZERO
                };
            }
            // Real removal/insertion churn within retained capacity.
            let b = bodies.remove(0);
            bodies.push(b);
            formation.build(Pass::Combat, &bodies, &[], &[], 0.0);
            formation.set_step(Pass::Combat, 0.05);
            std::hint::black_box(bp.generate(
                &formation.colliders,
                if step % 3 == 0 {
                    Filter::All
                } else {
                    Filter::Combat
                },
            ));
        }
        assert_eq!(CALLS.load(Ordering::Relaxed), before, "colliders={n}");
        assert_eq!(
            FREES.load(Ordering::Relaxed),
            frees,
            "deallocation colliders={n}"
        );
    }
}
