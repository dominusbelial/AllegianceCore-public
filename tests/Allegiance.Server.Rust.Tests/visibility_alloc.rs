//! Isolated allocation meter for the RS-H50 visibility steady state; unsafe
//! forwarding exists only in this test binary (the server crate keeps
//! `#![forbid(unsafe_code)]`). The measured window is the cross-side sweep over a
//! fixed participant set with no flag edges — the production pass must allocate
//! nothing.
use allegiance_server::sim::motion::Vector;
use allegiance_server::visibility::{
    state::SideVisibility,
    sweep::{Participant, Resolution, SideInfo},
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

#[allow(clippy::too_many_arguments)]
fn participant(
    body: usize,
    side: Option<i16>,
    p: (f32, f32, f32),
    radius: f32,
    range: f32,
    signature: f32,
    ot: i16,
    oid: i16,
    is_scanner: bool,
) -> Participant {
    Participant {
        body,
        side,
        position: Vector([p.0, p.1, p.2]),
        radius,
        scanner_range: range,
        signature,
        ot,
        oid,
        is_scanner,
        carries_flag: false,
    }
}

fn world() -> (
    Vec<Participant>,
    Vec<SideVisibility>,
    Vec<SideInfo>,
    Vec<allegiance_server::visibility::math::SightBody>,
) {
    let mut parts = Vec::new();
    let mut states = Vec::new();
    // 30 ships per side inside the scanner net (positions on a small lattice), so
    // every target is seen with a recorded spotter on the first sweep.
    for s in 0..3i16 {
        for i in 0..30 {
            let idx = states.len();
            states.push(SideVisibility::new(false));
            parts.push(participant(
                idx,
                Some(s),
                (i as f32 * 40.0, s as f32 * 200.0, 0.0),
                150.0,
                3600.0,
                1.5,
                0,
                (1000 + idx) as i16,
                true,
            ));
        }
    }
    // 20 rocks out of everyone's reach: latched-seen only if they ever are; they
    // never are, and they are the LOS occluders the pass iterates.
    for i in 0..20 {
        let idx = states.len();
        states.push(SideVisibility::new(true));
        parts.push(participant(
            idx,
            None,
            (50_000.0 + i as f32 * 900.0, 0.0, 0.0),
            50.0,
            0.0,
            1.0,
            0,
            (2000 + idx) as i16,
            false,
        ));
    }
    let sides: Vec<SideInfo> = (0..3)
        .map(|id| SideInfo {
            id,
            ally_group: None,
            signature_resistance: 1.0,
        })
        .collect();
    let occluders = Vec::new();
    (parts, states, sides, occluders)
}

#[test]
fn steady_state_visibility_sweep_allocates_zero() {
    // Sensitivity control: the meter sees real requests.
    let before = CALLS.load(Ordering::Relaxed);
    std::hint::black_box(vec![7_u8; 4096]);
    assert!(CALLS.load(Ordering::Relaxed) > before);

    let (parts, mut states, sides, occluders) = world();
    let mut r = Resolution::new();
    // Warmup: scratch containers and every per-side map entry reach steady state.
    for _ in 0..64 {
        r.resolve(
            0,
            &parts,
            &sides,
            &[],
            false,
            &occluders,
            &mut states,
            &[],
            &[],
        );
        std::hint::black_box(());
    }
    let start = CALLS.load(Ordering::Relaxed);
    for _ in 0..1000 {
        r.resolve(
            0,
            &parts,
            &sides,
            &[],
            false,
            &occluders,
            &mut states,
            &[],
            &[],
        );
        std::hint::black_box(());
    }
    let used = CALLS.load(Ordering::Relaxed) - start;
    assert_eq!(
        used, 0,
        "steady-state visibility sweep allocated {used} times"
    );
}
