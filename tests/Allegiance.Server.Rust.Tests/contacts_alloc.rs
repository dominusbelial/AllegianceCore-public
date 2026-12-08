//! Isolated allocation meter; unsafe forwarding exists only in this test binary.
use allegiance_server::{
    collision::broadphase::{Collider, Kind},
    collision::contacts::{Body, Contacts, Mode},
    collision::narrowphase::HullSupport,
    data::cvh,
    sim::motion::Vector,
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
fn warmed_contacts_both_modes_allocate_and_free_nothing() {
    use std::hint::black_box;
    let count = CALLS.load(Ordering::Relaxed);
    black_box(vec![7u8; 4096]);
    assert!(CALLS.load(Ordering::Relaxed) > count, "positive control");
    let file=cvh::File::parse("2 1 1 1 1\n1\n4 12 0 0 0\n-1 -1 -1 3\n1 2 3\n1 1 -1 3\n0 2 3\n1 -1 1 3\n0 1 3\n-1 1 1 3\n0 1 2\n").unwrap();
    let supports = [HullSupport::new(&file)];
    for mode in [Mode::Legacy, Mode::Native] {
        for hull in [None, Some(&file)] {
            for dense in [false, true] {
                let original: Vec<_> = (0..if dense { 16 } else { 40 })
                    .map(|i| {
                        let x = if dense {
                            (i % 4) as f32 * 0.2
                        } else {
                            (i / 2) as f32 * 10. + if i % 2 == 0 { -3. } else { 0. }
                        };
                        let mut b = Body::new(Collider::new(
                            i,
                            Kind::Ship,
                            Vector([x, if dense { (i / 4) as f32 * 0.2 } else { 0.1 }, 0.2]),
                            Vector([if i % 2 == 0 { 4. } else { 0. }, 0., 0.]),
                            hull,
                            1.,
                            false,
                        ));
                        b.hp = 100.;
                        b
                    })
                    .collect();
                let mut bodies = original.clone();
                let mut contacts = Contacts::default();
                for _ in 0..2 {
                    bodies.clone_from_slice(&original);
                    contacts.resolve(&mut bodies, &supports, 0., 0.5, mode, &mut || 0.25, &mut ());
                }
                let calls = CALLS.load(Ordering::Relaxed);
                let frees = FREES.load(Ordering::Relaxed);
                for _ in 0..4 {
                    bodies.clone_from_slice(&original);
                    contacts.resolve(
                        black_box(&mut bodies),
                        &supports,
                        0.,
                        0.5,
                        mode,
                        &mut || 0.25,
                        &mut (),
                    );
                    black_box(&bodies);
                }
                assert_eq!(
                    (
                        CALLS.load(Ordering::Relaxed) - calls,
                        FREES.load(Ordering::Relaxed) - frees
                    ),
                    (0, 0),
                    "{mode:?} dense={dense} hull={}",
                    hull.is_some()
                );
            }
        }
    }
}
