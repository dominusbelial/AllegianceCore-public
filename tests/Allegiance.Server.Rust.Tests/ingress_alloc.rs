//! A single-test binary avoids other tests perturbing allocation observations.
//! Only this test allocator uses unsafe; the production crate forbids it.
use allegiance_server::net::ingress::{Ingress, Limits, Settings};
use allegiance_server::wire::{frame::Frame, messages::Ping};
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
fn warm_ingress_has_zero_allocations_at_one_and_256_peers_in_both_modes() {
    let baseline = CALLS.load(Ordering::Relaxed);
    std::hint::black_box(vec![1u8; 4096]);
    assert!(
        CALLS.load(Ordering::Relaxed) > baseline,
        "allocation sensitivity control"
    );
    let body = [
        16, 0, 35, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x58, 0x9b, 0xc3, 0xdf,
    ];
    for predecode in [false, true] {
        for peers in [1, 256] {
            let mut queue = Ingress::new(Settings {
                predecode,
                ..Settings::default()
            });
            let producer = queue.producer();
            for peer in 1..=peers {
                producer.joined(peer, "p".into());
            }
            queue.drain(Limits::default(), |_, _| Ok::<_, ()>(()));
            let mut tick = || {
                for peer in 1..=peers {
                    producer
                        .receive_borrowed(peer, &body, |bytes| {
                            Frame::unpack(bytes).map(|frame| {
                                for m in frame.messages() {
                                    std::hint::black_box(Ping::decode(m).unwrap());
                                }
                                frame.len()
                            })
                        })
                        .unwrap();
                }
                queue.drain(Limits::default(), |_, event| {
                    std::hint::black_box(event);
                    Ok::<_, ()>(())
                });
            };
            for _ in 0..100 {
                tick();
            }
            let before = CALLS.load(Ordering::Relaxed);
            for _ in 0..1000 {
                tick();
            }
            let allocations = CALLS.load(Ordering::Relaxed) - before;
            assert_eq!(allocations, 0, "predecode={predecode} peers={peers}");
        }
    }
}
