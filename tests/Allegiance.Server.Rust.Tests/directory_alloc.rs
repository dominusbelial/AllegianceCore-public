//! A single-test binary avoids other tests perturbing allocation observations.
//! Only this test allocator uses unsafe; the production crate forbids it.
use allegiance_server::service::directory::discovery::{Engine, HostLink, Snapshot};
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

/// The steady-state reply path (parse → rate gate → encode into the caller's
/// buffer) must not allocate after warmup: the reply buffer is borrowed, the
/// request scanner owns no storage and the nonce is re-escaped in place.
#[test]
fn warmed_reply_path_allocates_zero_requests() {
    let snapshot = Snapshot {
        name: "RS-H32 Rust Discovery",
        map: "PCore001.igc",
        players: 12,
        max_players: 32,
        version: "216",
        game_port: 6073,
        udp_port: Some(6074),
        host_link: HostLink::Unknown,
    };
    let request = b"{\"magic\":\"allegiance-disc\",\"v\":1,\"nonce\":\"0123456789ABCDEF\"}";
    let escaped = b"{\"magic\":\"allegiance-disc\",\"v\":1,\"nonce\":\"a\\u0041b\\\"c\"}";
    let mut engine = Engine::new(0, 6074, usize::MAX);
    let mut out = Vec::with_capacity(512);
    for _ in 0..64 {
        engine.handle(0, request, &mut out, &snapshot, HostLink::Unknown);
        engine.handle(0, escaped, &mut out, &snapshot, HostLink::Unknown);
    }
    let capacity = out.capacity();
    let before = CALLS.load(Ordering::Relaxed);
    for _ in 0..10_000 {
        assert!(
            engine
                .handle(0, request, &mut out, &snapshot, HostLink::Unknown)
                .is_some()
        );
        assert!(
            engine
                .handle(0, escaped, &mut out, &snapshot, HostLink::Unknown)
                .is_some()
        );
    }
    let after = CALLS.load(Ordering::Relaxed);
    assert_eq!(before, after, "steady-state reply path allocated");
    assert_eq!(
        capacity,
        out.capacity(),
        "reply buffer grew during the loop"
    );
    assert!(engine.answered == 20_128);
}
