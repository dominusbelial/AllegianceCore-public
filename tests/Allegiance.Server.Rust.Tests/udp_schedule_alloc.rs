//! Isolated counting allocator; server crate remains forbid(unsafe_code).
use allegiance_server::net::{
    udp_frame::{HEADER, MAGIC, write_var},
    udp_schedule::*,
};
use std::{
    alloc::{GlobalAlloc, Layout, System},
    sync::atomic::{AtomicUsize, Ordering},
};
struct Counting;
static CALLS: AtomicUsize = AtomicUsize::new(0);
// SAFETY: the test allocator forwards every allocation/deallocation unchanged.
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
        unsafe { System.dealloc(p, l) }
    }
}
#[global_allocator]
static ALLOCATOR: Counting = Counting;
#[test]
fn warmed_scheduling_ack_retry_and_supersession_allocate_zero_at_1_and_256_peers() {
    let before = CALLS.load(Ordering::Relaxed);
    std::hint::black_box(vec![7; 4096]);
    assert!(CALLS.load(Ordering::Relaxed) > before);
    for count in [1, 256] {
        let mut peers: Vec<_> = (0..count)
            .map(|i| Peer::new(i as u32, [0; 16], true, 10000, Settings::default()))
            .collect();
        let mut sink = |_: Event<'_>| true;
        let mut operation = |i: usize| {
            let p = &mut peers[i % count];
            let now = 10000 + (i / count) as i64 * 40;
            p.enqueue(&[3; 20], true, 0, false, now, &mut sink).unwrap();
            p.tick(now, &mut sink);
            std::hint::black_box(p.next_due(now));
            let mut d = [0; 64];
            d[..4].copy_from_slice(&MAGIC.to_le_bytes());
            d[4] = 6;
            d[5] = 1;
            let mut offset = HEADER;
            write_var(&mut d, &mut offset, p.next_packet);
            p.receive(&d[..offset], now + 20, &mut sink);
        };
        for i in 0..1000 * count {
            operation(i);
        }
        let before = CALLS.load(Ordering::Relaxed);
        for i in 1000 * count..2000 * count {
            operation(i);
        }
        assert_eq!(
            CALLS.load(Ordering::Relaxed) - before,
            0,
            "ACK cohort {count}"
        );
        assert!(peers.iter().all(|p| p.in_flight == 0 && p.buffered == 0));
    }
    let mut p = Peer::new(1, [0; 16], true, 10000, Settings::default());
    let mut sink = |_: Event<'_>| true;
    let mut operation = |i: i64| {
        let now = 10000 + i * 10000;
        p.last_receive = now;
        p.enqueue(&[3; 2500], true, 1, false, now, &mut sink)
            .unwrap();
        p.tick(now, &mut sink);
        p.tick(now + 3000, &mut sink);
        p.enqueue(&[4; 2500], true, 1, false, now + 3001, &mut sink)
            .unwrap();
        p.tick(now + 3001, &mut sink);
        let mut ids = [0; 512];
        let mut n = 0;
        for (id, _) in p.flight.iter() {
            ids[n] = id;
            n += 1;
        }
        for id in &ids[..n] {
            p.ack(*id, now + 3020);
        }
        p.tick(now + 3030, &mut sink);
        let mut n = 0;
        for (id, _) in p.flight.iter() {
            ids[n] = id;
            n += 1;
        }
        for id in &ids[..n] {
            p.ack(*id, now + 3040);
        }
    };
    for i in 0..1000 {
        operation(i);
    }
    let before = CALLS.load(Ordering::Relaxed);
    for i in 1000..11000 {
        operation(i);
    }
    assert_eq!(
        CALLS.load(Ordering::Relaxed) - before,
        0,
        "retry and supersession"
    );
    assert!(p.stats.retransmits > 0);
    // A sliding 256-datagram window exercises new packet IDs through the
    // flight index's deletion/reuse path, beyond the one-flight benchmark.
    let mut p = Peer::new(1, [0; 16], true, 10000, Settings::default());
    p.cwnd = 307200.0;
    let mut operation = |i: i64| {
        let now = 10000 + i;
        p.last_receive = now;
        p.enqueue(&[3; 20], true, 0, false, now, &mut sink).unwrap();
        p.tick(now, &mut sink);
        if p.next_packet > 256 {
            p.ack(p.next_packet - 256, now);
        }
    };
    for i in 0..2000 {
        operation(i);
    }
    let before = CALLS.load(Ordering::Relaxed);
    for i in 2000..12000 {
        operation(i);
    }
    assert_eq!(
        CALLS.load(Ordering::Relaxed) - before,
        0,
        "sliding flight window"
    );
    assert_eq!(p.flight.len(), 256);
}
