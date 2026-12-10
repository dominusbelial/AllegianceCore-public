use allegiance_server::service::metrics::{Metrics, console::Console};
use std::alloc::{GlobalAlloc, Layout, System};
use std::sync::atomic::{AtomicUsize, Ordering};
struct Counting;
static ALLOCS: AtomicUsize = AtomicUsize::new(0);
// SAFETY: test-only allocator forwards each pointer/layout unchanged to System.
unsafe impl GlobalAlloc for Counting {
    unsafe fn alloc(&self, l: Layout) -> *mut u8 {
        ALLOCS.fetch_add(1, Ordering::Relaxed);
        unsafe { System.alloc(l) }
    }
    unsafe fn alloc_zeroed(&self, l: Layout) -> *mut u8 {
        ALLOCS.fetch_add(1, Ordering::Relaxed);
        unsafe { System.alloc_zeroed(l) }
    }
    unsafe fn realloc(&self, p: *mut u8, l: Layout, s: usize) -> *mut u8 {
        ALLOCS.fetch_add(1, Ordering::Relaxed);
        unsafe { System.realloc(p, l, s) }
    }
    unsafe fn dealloc(&self, p: *mut u8, l: Layout) {
        unsafe { System.dealloc(p, l) }
    }
}
#[global_allocator]
static A: Counting = Counting;
#[test]
fn every_switch_off_allocates_zero_and_invokes_no_external_sampler() {
    let mut m = Metrics {
        console: Some(Console::new(false)),
        ..Metrics::default()
    };
    let mut c = Console::new(false);
    let calls = std::cell::Cell::new(0);
    let before = ALLOCS.load(Ordering::SeqCst);
    for _ in 0..100_000 {
        std::hint::black_box(&mut m).tick(|| {
            calls.set(calls.get() + 1);
            panic!("clock/runtime/syscall sampler called")
        });
        m.capture(true, &[1, 2, 3]);
        c.verbose(|| {
            calls.set(calls.get() + 1);
            format!("expensive {}", calls.get())
        });
    }
    assert_eq!(ALLOCS.load(Ordering::SeqCst) - before, 0);
    assert_eq!(calls.get(), 0);
    let before = ALLOCS.load(Ordering::SeqCst);
    std::hint::black_box(vec![0u8; 512]);
    assert!(ALLOCS.load(Ordering::SeqCst) > before);
    println!(
        "100000 disabled ticks: allocations=0 sampler calls=0; allocator positive control passed"
    );
}
