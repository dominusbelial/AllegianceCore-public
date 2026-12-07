//! Test-only counting allocator; no unsafe code in the server crate.
use allegiance_server::net::udp_frame::*;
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
fn warmed_pack_unpack_and_fragment_reassembly_allocate_zero() {
    let before = CALLS.load(Ordering::Relaxed);
    std::hint::black_box(vec![7u8; 4096]);
    assert!(CALLS.load(Ordering::Relaxed) > before);
    for order in [[0, 1, 2, 2], [2, 2, 0, 1]] {
        let full = [7; 2500];
        let mut receiver = Receiver::new(ReceiveSettings::host());
        let mut out = [0; MTU];
        let mut deliveries = 0;
        let mut tick = |seq| {
            for index in order {
                let record = Record {
                    flags: 1,
                    key: 1,
                    sequence: seq,
                    size: 2500,
                    index,
                };
                let start = index * PAYLOAD;
                let n = record.fragment_length().unwrap();
                let mut builder = PacketBuilder::new(&mut out, [0; 16], 1, &[], MTU).unwrap();
                assert!(builder.push(record, &full[start..start + n]).unwrap());
                let data = builder.bytes();
                let mut offset = HEADER;
                let r = Record::read(data, &mut offset).unwrap();
                receiver
                    .receive(r, &data[offset..], true, 0, |data, _| {
                        assert_eq!(data, full);
                        deliveries += 1;
                        Ok(())
                    })
                    .unwrap();
            }
        };
        for seq in 1..=100 {
            tick(seq);
        }
        let before = CALLS.load(Ordering::Relaxed);
        for seq in 101..=10100 {
            tick(seq);
        }
        assert_eq!(CALLS.load(Ordering::Relaxed) - before, 0, "order={order:?}");
        assert_eq!(deliveries, 10100);
    }
    host_steady_path_and_stateless_cookie_generation_allocate_zero();
}

struct FixedSink {
    challenge: [u8; 64],
    delivered: usize,
}
impl Sink for FixedSink {
    fn event(&mut self, event: Event<'_>) -> bool {
        match event {
            Event::Datagram { bytes, .. } if bytes[4] == 2 => self.challenge.copy_from_slice(bytes),
            Event::Delivered { bytes, .. } => self.delivered += bytes.len(),
            _ => {}
        }
        true
    }
}
fn host_steady_path_and_stateless_cookie_generation_allocate_zero() {
    let ep = "[::ffff:127.0.0.1]:41000".parse().unwrap();
    let clock = Clock {
        monotonic_ms: 10000,
        unix_seconds: 1700000000,
    };
    let mut entropy = |out: &mut [u8]| {
        out.fill(7);
        Ok(())
    };
    let mut host = Host::new(Settings::default(), clock, &mut entropy).unwrap();
    let mut sink = FixedSink {
        challenge: [0; 64],
        delivered: 0,
    };
    let mut hello = [0; 64];
    hello[..4].copy_from_slice(&MAGIC.to_le_bytes());
    hello[4] = 1;
    host.receive(&hello, ep, clock, true, &mut sink);
    let mut confirm = sink.challenge;
    confirm[4] = 3;
    host.receive(&confirm, ep, clock, true, &mut sink);
    let token = host.peer(ep).unwrap().token;
    let mut out = [0; MTU];
    let mut p = PacketBuilder::new(&mut out, token, 1, &[], MTU).unwrap();
    assert!(
        p.push(
            Record {
                flags: 3,
                key: 0,
                sequence: 0,
                size: 0,
                index: 0
            },
            &[]
        )
        .unwrap()
    );
    host.receive(p.bytes(), ep, clock, true, &mut sink);
    let mut tick = |seq| {
        let mut p = PacketBuilder::new(&mut out, token, seq + 1, &[], MTU).unwrap();
        assert!(
            p.push(
                Record {
                    flags: 1,
                    key: 1,
                    sequence: seq,
                    size: 20,
                    index: 0
                },
                &[3; 20]
            )
            .unwrap()
        );
        host.receive(p.bytes(), ep, clock, true, &mut sink);
    };
    for seq in 1..=1000 {
        tick(seq);
    }
    let before = CALLS.load(Ordering::Relaxed);
    for seq in 1001..=11000 {
        tick(seq);
    }
    assert_eq!(CALLS.load(Ordering::Relaxed) - before, 0);
    assert_eq!(sink.delivered, 220000);
    let before = CALLS.load(Ordering::Relaxed);
    for i in 1..=10000 {
        host.receive(
            &hello,
            ep,
            Clock {
                monotonic_ms: 10000 + i * 16,
                ..clock
            },
            true,
            &mut sink,
        );
    }
    assert_eq!(CALLS.load(Ordering::Relaxed) - before, 0);
}
