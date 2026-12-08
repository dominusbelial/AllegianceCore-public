//! RS-H60 item 5 (report only): the publication cost of the Rust publisher
//! at 1 and 200 recipients, with a counting allocator so the steady-state
//! allocation claim is measured, not asserted. Each tick builds one snapshot
//! with N frozen deliveries (a 24-byte payload, alternating lanes), then the
//! measured window is submit+flush — the same shape as the C# bench
//! (`tools/rs-publisher-oracle/Bench.cs`).
//!
//!      cargo run --release --locked --example publisher_bench -- 300

use std::alloc::{GlobalAlloc, Layout, System};
use std::sync::atomic::{AtomicUsize, Ordering};
use std::time::Instant;

use allegiance_server::broadcast::publisher::{Category, Offer, Options, Publisher, SendFailure};

struct Counting;
static ALLOCS: AtomicUsize = AtomicUsize::new(0);
// SAFETY: allocation/deallocation are forwarded with their original arguments.
unsafe impl GlobalAlloc for Counting {
    unsafe fn alloc(&self, layout: Layout) -> *mut u8 {
        ALLOCS.fetch_add(1, Ordering::Relaxed);
        unsafe { System.alloc(layout) }
    }
    unsafe fn alloc_zeroed(&self, layout: Layout) -> *mut u8 {
        ALLOCS.fetch_add(1, Ordering::Relaxed);
        unsafe { System.alloc_zeroed(layout) }
    }
    unsafe fn realloc(&self, ptr: *mut u8, layout: Layout, size: usize) -> *mut u8 {
        ALLOCS.fetch_add(1, Ordering::Relaxed);
        unsafe { System.realloc(ptr, layout, size) }
    }
    unsafe fn dealloc(&self, ptr: *mut u8, layout: Layout) {
        unsafe { System.dealloc(ptr, layout) }
    }
}
#[global_allocator]
static ALLOCATOR: Counting = Counting;

fn main() {
    let ticks: i64 = std::env::args()
        .nth(1)
        .and_then(|t| t.parse().ok())
        .unwrap_or(300);
    for recipients in [1usize, 200] {
        let offers = std::sync::Arc::new(AtomicUsize::new(0));
        let counter = std::sync::Arc::clone(&offers);
        let publisher = Publisher::new(
            Box::new(move |_: &Offer<'_>| {
                counter.fetch_add(1, Ordering::Relaxed);
                Ok::<(), SendFailure>(())
            }),
            Options {
                pending_stream_index: true,
            },
        );
        let mut payload = vec![0u8; 24];
        for (i, byte) in payload.iter_mut().enumerate() {
            *byte = (i + recipients) as u8;
        }
        // Warm-up: pools, scratch, slots and the stream index reach their
        // high-water.
        for tick in 0..100 {
            one_tick(&publisher, recipients, &payload, tick);
        }
        let warm_allocs = ALLOCS.load(Ordering::Relaxed);
        let start = Instant::now();
        for tick in 100..100 + ticks {
            one_tick(&publisher, recipients, &payload, tick);
        }
        let elapsed = start.elapsed();
        let steady_allocs = ALLOCS.load(Ordering::Relaxed) - warm_allocs;
        let mean_ns = elapsed.as_nanos() as f64 / ticks as f64;
        println!(
            "recipients={recipients} mean_us_per_tick={:.1} mean_ns_per_delivery={:.0} \
steady_allocs={steady_allocs} containers_created={} offers={}",
            mean_ns / 1000.0,
            mean_ns / recipients as f64,
            publisher.counters().snapshot_containers_created,
            offers.load(Ordering::Relaxed),
        );
        publisher.shutdown();
    }
}

fn one_tick(publisher: &Publisher, recipients: usize, payload: &[u8], tick: i64) {
    let mut builder = publisher.begin(1000 + tick).unwrap();
    for i in 0..recipients {
        builder.queue_frozen(
            (i + 1) as u32,
            payload,
            if i == 0 { 0 } else { (i % 7) as i32 + 1 },
            i % 2 == 0,
            match i % 5 {
                0 => Category::Other,
                1 => Category::HeavyShipUpdates,
                2 => Category::LightRankedPose,
                3 => Category::ReliableKeyed,
                _ => Category::ChatLobby,
            },
        );
    }
    builder.complete();
    publisher.flush();
}
