//! RS-H60 — the zero steady-state allocation proof for the publisher: after
//! warm-up (containers, lease slabs, packet slots, scratch and the stream
//! index all at their high-water), a full begin/queue/complete/flush cycle
//! must not allocate. A single-test binary avoids other tests perturbing
//! allocation observations. Only this test allocator uses unsafe; the
//! production crate forbids it.
use std::alloc::{GlobalAlloc, Layout, System};
use std::sync::atomic::{AtomicUsize, Ordering};

use allegiance_server::broadcast::publisher::{Category, Offer, Options, Publisher, SendFailure};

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
fn warm_publish_cycles_allocate_zero() {
    // Sensitivity control: the allocator is live.
    let baseline = CALLS.load(Ordering::Relaxed);
    std::hint::black_box(vec![1u8; 1024]);
    assert!(CALLS.load(Ordering::Relaxed) > baseline);

    static OFFERS: AtomicUsize = AtomicUsize::new(0);
    let sink = Box::new(move |_: &Offer<'_>| {
        OFFERS.fetch_add(1, Ordering::Relaxed);
        Ok::<(), SendFailure>(())
    });
    let server = Publisher::new(
        sink,
        Options {
            pending_stream_index: true,
        },
    );
    let message = vec![0x5au8; 47]; // a pose-shaped body
    let event: Vec<u8> = (0..64u32).map(|i| i as u8).collect();

    // Warm-up: containers, slabs, slots, scratch and the index reach their
    // high-water; the first cycles allocate.
    for tick in 1..=8i64 {
        let mut builder = server.begin(tick).unwrap();
        let lease = builder.rent_lease(64);
        builder.write_lease(lease, &message);
        builder.queue_lease(1, lease, message.len(), 7, true, Category::LightRankedPose);
        builder.queue_frozen(2, &event, 0, true, Category::Other);
        builder.queue_frozen(3, &event, 3, false, Category::Other);
        builder.complete();
        server.flush();
    }
    let warm = CALLS.load(Ordering::Relaxed);

    // Steady state: the same shape, 200 cycles, zero allocations.
    for tick in 9..209i64 {
        let mut builder = server.begin(tick).unwrap();
        let lease = builder.rent_lease(64);
        builder.write_lease(lease, &message);
        builder.queue_lease(1, lease, message.len(), 7, true, Category::LightRankedPose);
        builder.queue_frozen(2, &event, 0, true, Category::Other);
        builder.queue_frozen(3, &event, 3, false, Category::Other);
        builder.complete();
        server.flush();
    }
    let steady = CALLS.load(Ordering::Relaxed);
    assert_eq!(steady - warm, 0, "steady-state publish cycles allocated");
    assert_eq!(OFFERS.load(Ordering::Relaxed), 208 * 3);
    assert_eq!(server.counters().published_snapshots, 208);
    assert_eq!(server.counters().dropped_stream_frames, 0);
    server.shutdown();
}
