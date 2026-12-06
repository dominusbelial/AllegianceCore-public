//! A single-test binary avoids other tests perturbing allocation observations.
//! Only this test allocator uses unsafe; the production crate forbids it.
use allegiance_server::net::mux::Mux;
use allegiance_server::net::writer::*;
use std::alloc::{GlobalAlloc, Layout, System};
use std::sync::atomic::{AtomicUsize, Ordering};
struct Counting;
static CALLS: AtomicUsize = AtomicUsize::new(0);
// SAFETY: allocation/deallocation are forwarded with their original arguments.
unsafe impl GlobalAlloc for Counting {
    unsafe fn alloc(&self, layout: Layout) -> *mut u8 {
        CALLS.fetch_add(1, Ordering::Relaxed);
        unsafe { System.alloc(layout) }
    }
    unsafe fn alloc_zeroed(&self, layout: Layout) -> *mut u8 {
        CALLS.fetch_add(1, Ordering::Relaxed);
        unsafe { System.alloc_zeroed(layout) }
    }
    unsafe fn realloc(&self, ptr: *mut u8, layout: Layout, size: usize) -> *mut u8 {
        CALLS.fetch_add(1, Ordering::Relaxed);
        unsafe { System.realloc(ptr, layout, size) }
    }
    unsafe fn dealloc(&self, ptr: *mut u8, layout: Layout) {
        unsafe { System.dealloc(ptr, layout) }
    }
}
#[global_allocator]
static ALLOCATOR: Counting = Counting;
#[test]
fn warm_writer_and_shared_fanout_allocate_zero_in_both_modes() {
    let baseline = CALLS.load(Ordering::Relaxed);
    std::hint::black_box(vec![1u8; 4096]);
    assert!(
        CALLS.load(Ordering::Relaxed) > baseline,
        "sensitivity control"
    );
    for mode in [Mode::Pool, Mode::Legacy] {
        for batch_writes in [false, true] {
            for peers in [1, 256] {
                let pool = FramePool::default();
                let mut mux = Mux::default();
                mux.add_listener();
                let mut writers: Vec<_> = (0..peers)
                    .map(|_| {
                        Writer::new(
                            Settings {
                                mode,
                                batch_writes,
                                ..Settings::default()
                            },
                            pool.clone(),
                            0,
                        )
                    })
                    .collect();
                let ids: Vec<_> = writers
                    .iter()
                    .enumerate()
                    .map(|(i, w)| {
                        let id = mux.joined(0, i as u32).unwrap();
                        mux.bind_sender(id, w.sender());
                        id
                    })
                    .collect();
                let mut tick = || {
                    for key in [0, 1, 2, 2] {
                        let frame = pool.data(&[1; 20]);
                        mux.fan_out(&ids, &frame, key == 0, key, 0);
                    }
                    for w in &mut writers {
                        while w.drain(0, |segments| {
                            Outcome::Sent(segments.iter().map(|s| s.len()).sum())
                        }) == Drain::Wrote
                        {}
                    }
                };
                for _ in 0..100 {
                    tick();
                }
                let before = CALLS.load(Ordering::Relaxed);
                for _ in 0..1000 {
                    tick();
                }
                assert_eq!(
                    CALLS.load(Ordering::Relaxed) - before,
                    0,
                    "mode={mode:?} batch={batch_writes} peers={peers}"
                );
            }
        }
    }
}
