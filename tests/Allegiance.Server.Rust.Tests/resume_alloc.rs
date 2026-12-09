//! RS-H57 — the per-tick grace sweep's steady-state allocation: no lease due
//! (or no lease at all) must not allocate, however many seats/leases exist.
//! The same counting-allocation pattern the other `*_alloc` proofs use.
use allegiance_server::session::resume::engine::{LINK_DEAD, ResumeSession};
use allegiance_server::session::resume::model::{Config, Mission, Seat, Side};
use std::alloc::{GlobalAlloc, Layout, System};
use std::sync::atomic::{AtomicU64, Ordering};

struct Counting;
static ALLOCS: AtomicU64 = AtomicU64::new(0);
thread_local! {
    static LOCAL: std::cell::Cell<u64> = const { std::cell::Cell::new(0) };
    static ON: std::cell::Cell<bool> = const { std::cell::Cell::new(false) };
}
unsafe impl GlobalAlloc for Counting {
    unsafe fn alloc(&self, layout: Layout) -> *mut u8 {
        if ON.with(|on| on.get()) {
            LOCAL.with(|cell| cell.set(cell.get() + 1));
        }
        ALLOCS.fetch_add(1, Ordering::Relaxed);
        unsafe { System.alloc(layout) }
    }
    unsafe fn dealloc(&self, ptr: *mut u8, layout: Layout) {
        unsafe { System.dealloc(ptr, layout) }
    }
}
#[global_allocator]
static ALLOC: Counting = Counting;

fn measured<F: FnMut()>(mut body: F) -> u64 {
    ON.with(|on| on.set(true));
    LOCAL.with(|cell| cell.set(0));
    body();
    ON.with(|on| on.set(false));
    LOCAL.with(|cell| cell.get())
}

fn session(leases: u32) -> ResumeSession {
    let mut session = ResumeSession::new(Config {
        grace_enabled: true,
        grace_seconds: 30.0,
        ..Config::default()
    });
    session.add_mission(
        Mission {
            cookie: 1,
            epoch: 0,
            stage: 2,
            owner_side: None,
        },
        vec![Side {
            id: 0,
            leader: None,
            auto_accept: true,
            active: true,
        }],
    );
    for i in 0..leases {
        let peer = 100 + i;
        let ship = 8096 + i as i16;
        session.accepted(peer, 0);
        session.seat(
            Seat {
                peer,
                ship,
                name: format!("Pilot {i}"),
                side: 0,
                sector: 5,
                station: Some(9),
                hull: 13,
                token: 0x1234 + i,
                ready: false,
                account: None,
                wallet: 0,
                value: 0,
                controls_neutral: true,
            },
            0,
        );
        session.disconnect(peer, false, LINK_DEAD, 1000);
    }
    session
}

#[test]
fn idle_sweep_allocates_nothing() {
    let mut session = session(200);
    assert_eq!(session.leases.len(), 200);
    // One warm-up call grows the sweep scratch; the steady state must not.
    session.advance(2000);
    let allocations = measured(|| {
        for step in 0..1000 {
            let _ = session.advance(2000 + step);
        }
    });
    assert_eq!(
        allocations, 0,
        "idle lease sweep allocated {allocations} times"
    );
}

#[test]
fn empty_sweep_allocates_nothing() {
    let mut session = session(0);
    session.advance(2000);
    let allocations = measured(|| {
        for step in 0..1000 {
            let _ = session.advance(2000 + step);
        }
    });
    assert_eq!(
        allocations, 0,
        "empty lease table allocated {allocations} times"
    );
}
