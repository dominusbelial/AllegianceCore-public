//! A single-test binary avoids other tests perturbing allocation observations.
//! Only this test allocator uses unsafe; the production crate forbids it.
use allegiance_server::net::ws_peer::{Peer, Settings, Turn};
use std::alloc::{GlobalAlloc, Layout, System};
use std::io::Write;
use std::net::{TcpListener, TcpStream};
use std::sync::atomic::{AtomicUsize, Ordering};
use std::time::Duration;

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

const MASK: [u8; 4] = [0x12, 0x34, 0x56, 0x78];

fn frame(opcode: u8, payload: &[u8]) -> Vec<u8> {
    let mut out = vec![0x80 | opcode];
    if payload.len() < 126 {
        out.push(0x80 | payload.len() as u8);
    } else {
        out.push(0x80 | 126);
        out.extend_from_slice(&(payload.len() as u16).to_be_bytes());
    }
    out.extend_from_slice(&MASK);
    for (index, byte) in payload.iter().enumerate() {
        out.push(byte ^ MASK[index & 3]);
    }
    out
}

/// Steady-state receive (parse/assemble/deliver) and send (pooled enqueue /
/// take / complete) must not allocate after warmup: the staging and assembly
/// buffers and the queue's payload pool are rented once.
#[test]
fn warmed_receive_and_send_allocate_zero_requests() {
    let listener = TcpListener::bind(("127.0.0.1", 0)).expect("bind");
    let mut client = TcpStream::connect(listener.local_addr().expect("addr")).expect("connect");
    let (server, _) = listener.accept().expect("accept");
    client.set_nodelay(true).ok();
    client
        .set_read_timeout(Some(Duration::from_millis(100)))
        .ok();
    let mut peer = Peer::new(server, Settings::default(), 0).expect("peer");
    let mut clock = || 1_000;
    let payload = vec![0x5Au8; 512];
    let bytes = frame(0x2, &payload);
    let mut delivered = 0usize;
    let mut step = |peer: &mut Peer, client: &mut TcpStream, delivered: &mut usize| {
        client.write_all(&bytes).expect("client write");
        for _ in 0..4 {
            if peer.read_ready(&mut clock, |_| *delivered += 1) != Turn::Message {
                break;
            }
        }
        peer.send(&payload, 1_000);
        // `write_ready` frames the payload into the peer's reusable outbound
        // buffer; the socket is not written here, so the loop stays bounded.
        std::hint::black_box(peer.write_ready(1_000));
    };
    for _ in 0..200 {
        step(&mut peer, &mut client, &mut delivered);
    }
    let baseline = CALLS.load(Ordering::Relaxed);
    std::hint::black_box(vec![1u8; 4096]);
    assert!(
        CALLS.load(Ordering::Relaxed) > baseline,
        "sensitivity control"
    );
    let warm = CALLS.load(Ordering::Relaxed);
    for _ in 0..2_000 {
        step(&mut peer, &mut client, &mut delivered);
    }
    let requests = CALLS.load(Ordering::Relaxed) - warm;
    assert_eq!(requests, 0, "steady receive/queue path allocated");
    assert_eq!(delivered, 2_200);
}
