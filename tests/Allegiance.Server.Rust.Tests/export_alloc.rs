//! RS-H61 — the zero steady-state allocation proof for the export sweeps: after
//! warm-up (every latch set, the audience cache, the encoded-identity cache and
//! all scratch at their high-water) a steady tick — no new first sight, no
//! audience change — must not allocate. A single-test binary avoids other tests
//! perturbing allocation observations. Only this test allocator uses unsafe; the
//! production crate forbids it.
use std::alloc::{GlobalAlloc, Layout, System};
use std::sync::atomic::{AtomicUsize, Ordering};

use allegiance_server::broadcast::export::{
    Config, ExportSweeper, Mine, ModelRef, Offers, Peer, Ship, World,
};
use allegiance_server::broadcast::publisher::Category;
use allegiance_server::visibility::state::SideVisibility;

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

#[derive(Default)]
struct Sink;

impl Offers for Sink {
    fn offer(&mut self, _peer: u32, _bytes: &[u8], _category: Category) {}
}

fn name(text: &str) -> [u8; 25] {
    let mut out = [0u8; 25];
    let bytes = text.as_bytes();
    let len = bytes.len().min(24);
    out[..len].copy_from_slice(&bytes[..len]);
    out
}

#[test]
fn steady_export_ticks_allocate_zero() {
    let baseline = CALLS.load(Ordering::Relaxed);
    std::hint::black_box(vec![1u8; 1024]);
    assert!(
        CALLS.load(Ordering::Relaxed) > baseline,
        "the counting allocator is live"
    );

    let mut world = World {
        sides: vec![0, 1],
        peers: vec![Peer {
            conn: 1,
            ship: 0,
            sector: 0,
            side: Some(0),
            name: name("a"),
        }],
        ships: Vec::new(),
        stage_started: true,
        tick: 0,
        ..World::default()
    };
    for id in 10..60i16 {
        let mut ship = Ship::new(id, Some(1), 0, 3000 + id);
        ship.vis = SideVisibility::new(false);
        ship.vis.set_side_visibility(0, true);
        ship.vis.set_last_spotter(0, 0, id);
        world.ships.push(ship);
        world.models.push(ModelRef::Ship(world.ships.len() - 1));
    }
    let mut mine = Mine {
        id: 900,
        side: Some(1),
        sector: 0,
        position: [1.0, 2.0, 3.0],
        type_id: 56,
        fraction: 1.0,
        launcher: None,
        vis: SideVisibility::new(false),
    };
    mine.vis.set_side_visibility(0, true);
    world.mines.push(mine);
    world.models.push(ModelRef::Mine(0));

    let mut sweeper = ExportSweeper::new(Config::default());
    let mut sink = Sink;
    // Warm-up: every latch set, the audience cache and the scratch reach their
    // high-water; the identity cache fills.
    for tick in 1..=4 {
        world.tick = tick;
        sweeper.sweep_ship_exports(&world, &mut sink).unwrap();
        sweeper.sweep_mine_exports(&world, &mut sink).unwrap();
        sweeper.sweep_discovery_exports(&world, &mut sink).unwrap();
        sweeper.sweep_ship_statuses(&world, &mut sink).unwrap();
    }

    let before = CALLS.load(Ordering::Relaxed);
    for tick in 5..=104 {
        world.tick = tick;
        sweeper.sweep_ship_exports(&world, &mut sink).unwrap();
        sweeper.sweep_mine_exports(&world, &mut sink).unwrap();
        sweeper.sweep_discovery_exports(&world, &mut sink).unwrap();
        sweeper.sweep_ship_statuses(&world, &mut sink).unwrap();
    }
    let allocated = CALLS.load(Ordering::Relaxed) - before;
    assert_eq!(
        allocated, 0,
        "steady export ticks allocated {allocated} times"
    );
}
