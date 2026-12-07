//! A single-test binary avoids other tests perturbing allocation observations.
//! Only this test allocator uses unsafe; the production crate forbids it.
use allegiance_server::net::ws_upgrade::*;
use std::alloc::{GlobalAlloc, Layout, System};
use std::net::IpAddr;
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

const REQUEST: &str = "GET /game HTTP/1.1\r\nHost: 127.0.0.1\r\nOrigin: http://localhost\r\n\
Upgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\n\
Sec-WebSocket-Version: 13\r\nSec-WebSocket-Protocol: allegiance-fed-v1\r\n\r\n";

#[test]
fn warmed_parse_decide_respond_allocate_zero_requests() {
    let settings = Settings {
        enabled: true,
        allowed_origins: vec!["http://localhost".into()],
        allow_loopback_development: true,
        attempts_per_window: 100_000_000,
        attempts_per_ip_per_window: 100_000_000,
        max_connections: 1_000_000,
        max_per_ip: 1_000_000,
        ..Settings::default()
    };
    let peer: IpAddr = "127.0.0.1".parse().expect("loopback");
    let bytes = REQUEST.as_bytes();
    let mut sources = Admission::new(&settings, &[]);
    let mut next_id = 0u64;
    let step = |sources: &mut Admission, next_id: &mut u64| {
        let head = parse_head(bytes).expect("head");
        let outcome = decide(&settings, true, peer, true, &head, 1, 0, sources, next_id);
        if let Decision::Accept { id } = outcome.decision {
            let response = Response::accept(
                head.first("Sec-WebSocket-Key").unwrap_or_default(),
                1_796_602_792,
            );
            std::hint::black_box((id, response.as_bytes()));
        }
        if let Some(lease) = outcome.lease {
            sources.release(lease);
        }
    };
    for _ in 0..200 {
        step(&mut sources, &mut next_id);
    }
    let baseline = CALLS.load(Ordering::Relaxed);
    std::hint::black_box(vec![1u8; 4096]);
    assert!(
        CALLS.load(Ordering::Relaxed) > baseline,
        "sensitivity control"
    );
    let warm = CALLS.load(Ordering::Relaxed);
    for _ in 0..100_000 {
        step(&mut sources, &mut next_id);
    }
    let requests = CALLS.load(Ordering::Relaxed) - warm;
    assert_eq!(requests, 0, "steady parse/decide/response allocated");
}
