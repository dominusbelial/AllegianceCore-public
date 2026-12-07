//! Isolated allocation meter; unsafe forwarding exists only in this test binary.
use allegiance_server::sim::{
    motion::*,
    stages::{Event, Mission, Model, Sector, ShipMotion, Timer},
};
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
fn stage_walks_reuse_scratch_at_1_and_40_sectors_and_nested_mutation() {
    let before = CALLS.load(Ordering::Relaxed);
    std::hint::black_box(vec![1_u8; 4096]);
    assert!(
        CALLS.load(Ordering::Relaxed) > before,
        "allocation meter control"
    );
    for sectors in [1, 40] {
        for native in [false, true] {
            for queue in [false, true] {
                let mut m = Mission::new(0.0, 512);
                m.native_ship_phases = native;
                m.native_collision_queue = queue;
                m.sectors = (0..sectors)
                    .map(|i| Sector::new(i as i16, 0.0, 512))
                    .collect();
                let mut handles = Vec::with_capacity(400);
                for i in 0..400 {
                    let mut model = Model::new(i, 0.0);
                    model.ship = Some(ShipMotion {
                        inputs: Inputs {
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
                        },
                        kinematics: Kinematics::default(),
                        afterburner: None,
                        fuel: 0.0,
                    });
                    handles.push(m.insert(model, i as usize % sectors));
                }
                let mut hook = |m: &mut Mission, e: Event| {
                    // Mutate membership without growing its peak; timers are also
                    // inserted/drained every tick within retained capacity.
                    if e.stage == "prepare" && e.sector == 0 {
                        let h = handles[0];
                        assert!(m.remove(0, h));
                        m.add(0, h);
                        m.sectors[0].schedule(Timer {
                            deadline: e.time,
                            token: 1,
                        });
                    }
                    if e.stage == "model" && e.object == 0 {
                        // A real nested snapshot while the outer one is leased.
                        // Only its first warmed high-water allocation is allowed.
                        m.update_sector(0, e.time + 0.001, &mut |_: &mut Mission, _: Event| {});
                    }
                };
                for k in 1..=32 {
                    m.update(k as f64 * 0.05, &mut hook).unwrap();
                }
                let before = CALLS.load(Ordering::Relaxed);
                for k in 33..=1032 {
                    m.update(k as f64 * 0.05, &mut hook).unwrap();
                }
                assert_eq!(
                    CALLS.load(Ordering::Relaxed),
                    before,
                    "sectors={sectors} native={native} queue={queue}"
                );
            }
        }
    }
}
