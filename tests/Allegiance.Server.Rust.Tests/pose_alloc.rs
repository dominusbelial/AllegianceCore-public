use std::alloc::{GlobalAlloc, Layout, System};
use std::sync::atomic::{AtomicUsize, Ordering};

use allegiance_server::broadcast::pose::*;
use allegiance_server::broadcast::publisher::{Options, Publisher};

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
fn moving_fanout_allocates_zero_after_warmup() {
    let before = CALLS.load(Ordering::SeqCst);
    std::hint::black_box(vec![0u8; 4096]);
    assert!(CALLS.load(Ordering::SeqCst) > before);
    for native in [false, true] {
        for tiers in [false, true] {
            let mut ships: Vec<_> = (0..200)
                .map(|i| {
                    let mut s = Ship::new(i, i as u64 + 1);
                    s.side = Some(i % 4);
                    s.pose.position = [i as f32 * 90., 0., 0.];
                    s
                })
                .collect();
            let peers: Vec<_> = (0..4)
                .map(|i| Peer {
                    id: i as u32 + 1,
                    ship: i,
                    sector: 0,
                    admin: false,
                })
                .collect();
            let publisher = Publisher::new(Box::new(|_| Ok(())), Options::default());
            let mut p = PoseProjector::new(
                Config {
                    native,
                    tiers,
                    ..Config::default()
                },
                ships.len(),
                peers.len(),
            )
            .unwrap();
            let mut tick = |t| {
                for s in &mut ships {
                    s.pose.position[0] += 1.;
                }
                let mut b = publisher.begin(t as i64).unwrap();
                p.project(
                    &ships,
                    &peers,
                    t,
                    t as f64 / 20.,
                    1000. + t as f64 / 20.,
                    &mut b,
                )
                .unwrap();
                b.complete();
                publisher.flush();
            };
            for t in 0..1000 {
                tick(t);
            }
            let before = CALLS.load(Ordering::SeqCst);
            for t in 1000..2000 {
                tick(t);
            }
            let allocations = CALLS.load(Ordering::SeqCst) - before;
            assert_eq!(allocations, 0, "native={native} tiers={tiers}");
            publisher.shutdown();
        }
    }
}
