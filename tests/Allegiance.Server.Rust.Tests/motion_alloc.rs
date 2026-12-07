//! Isolated allocation meter; unsafe forwarding exists only in this test binary.
use allegiance_server::sim::motion::*;
use std::{
    alloc::{GlobalAlloc, Layout, System},
    sync::atomic::{AtomicUsize, Ordering},
};
struct Counting;
static CALLS: AtomicUsize = AtomicUsize::new(0);
// SAFETY: all operations forward the original pointer/layout to System unchanged.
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
fn scalar_motion_afterburner_and_turret_allocate_zero_at_1_and_400_ships() {
    let before = CALLS.load(Ordering::Relaxed);
    std::hint::black_box(vec![1_u8; 4096]);
    assert!(CALLS.load(Ordering::Relaxed) > before);
    for count in [1, 400] {
        let mut states = vec![Kinematics::default(); count];
        let mut ab = vec![
            Afterburner {
                max_thrust: 30000.0,
                on_rate: 2.0,
                off_rate: 1.0,
                ..Default::default()
            };
            count
        ];
        let mut i = Inputs {
            controls: Controls {
                axes: [0.6341, -0.8117, 0.0993],
                throttle: 0.5876,
            },
            state_m: 0,
            hull: HullStats {
                thrust: 52800.0,
                max_speed: 120.0,
                mass: 535.0,
                side_multiplier: 4.0,
                back_multiplier: 4.0,
                max_turn_rates: [4.666, 4.444, 5.022],
                turn_torques: [5100.0, 4900.0, 4700.0],
            },
            afterburner_max_thrust: 0.0,
            afterburner_power: 0.0,
            ripcording: false,
        };
        let before = CALLS.load(Ordering::Relaxed);
        for n in 0..100_000 {
            let k = n % count;
            i.state_m = if n % 2 == 0 {
                buttons::AFTERBURNER | buttons::FORWARD
            } else {
                buttons::COAST
            };
            execute_move(
                std::hint::black_box(&i),
                std::hint::black_box(&mut states[k]),
                Some(&mut ab[k]),
                100.0,
                0.0,
                0.015625,
            )
            .unwrap();
            if n % 7 == 0 {
                turret_move(i.controls, &mut states[k], 0.0, -0.01);
            }
        }
        assert_eq!(CALLS.load(Ordering::Relaxed), before, "population {count}");
    }
}
