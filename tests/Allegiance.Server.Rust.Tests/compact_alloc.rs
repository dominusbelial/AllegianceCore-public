//! RS-H09 allocation proof: the compact primitives, the 39-byte heavy record
//! and the composite `FM_S_HEAVY_SHIPS_UPDATE` (176) encode/decode with **zero
//! heap allocations**.
//!
//! The counting allocator is test-only scaffolding in this integration-test
//! crate; the production crate keeps `#![forbid(unsafe_code)]`. The binary holds
//! a single test so no sibling test can allocate while it measures.

use allegiance_server::wire::{
    compact::{
        self, ControlAxis, Fractions, HeavyShipUpdateRecord, HeavyShipsUpdate,
        HeavyShipsUpdateHeader, OrientationQ, Percent, ShipWireSnapshot, TurnRate,
        TurretUpdateRecord, Velocity, encode_heavy_ships_update, heavy_ships_update_len,
    },
    messages::SingleShipUpdate,
};
use std::alloc::{GlobalAlloc, Layout, System};
use std::hint::black_box;
use std::sync::atomic::{AtomicUsize, Ordering};

struct Counting;

static ALLOCATIONS: AtomicUsize = AtomicUsize::new(0);

// SAFETY: forwards every call to the system allocator unchanged; only the
// counter is added.
unsafe impl GlobalAlloc for Counting {
    unsafe fn alloc(&self, layout: Layout) -> *mut u8 {
        ALLOCATIONS.fetch_add(1, Ordering::Relaxed);
        unsafe { System.alloc(layout) }
    }

    unsafe fn alloc_zeroed(&self, layout: Layout) -> *mut u8 {
        ALLOCATIONS.fetch_add(1, Ordering::Relaxed);
        unsafe { System.alloc_zeroed(layout) }
    }

    unsafe fn realloc(&self, ptr: *mut u8, layout: Layout, new_size: usize) -> *mut u8 {
        ALLOCATIONS.fetch_add(1, Ordering::Relaxed);
        unsafe { System.realloc(ptr, layout, new_size) }
    }

    unsafe fn dealloc(&self, ptr: *mut u8, layout: Layout) {
        unsafe { System.dealloc(ptr, layout) }
    }
}

#[global_allocator]
static ALLOCATOR: Counting = Counting;

fn snapshot(id: i16) -> ShipWireSnapshot {
    ShipWireSnapshot {
        id,
        state: 0x0020,
        controls: [0.25, -0.5, 0.0, 1.0],
        time: 0x0010_000A,
        position: [1300.0, -700.5, 150.25],
        orientation: [1.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 1.0],
        velocity: [10.0, -20.0, 3.5],
        turn_rates: [0.5, -0.25, 1.0],
        hull: 0.75,
        shield: 0.5,
        ammo: 1.0,
        fuel: 1.0,
        energy: 1.0,
        ore: 0.125,
        power: 1.0,
    }
}

#[test]
fn compact_encode_decode_allocate_nothing() {
    // Sensitize the counter: a real allocation must be observed, otherwise the
    // zero result below would prove nothing.
    let before = ALLOCATIONS.load(Ordering::Relaxed);
    let probe = vec![0u8; 8];
    assert!(
        ALLOCATIONS.load(Ordering::Relaxed) > before,
        "the counting allocator did not observe a plain Vec allocation"
    );
    drop(probe);

    let time_ref = 0x0010_0000u32;
    let pos_ref = [1234.5, -987.25, 321.0];
    let turrets = [TurretUpdateRecord::from(
        9,
        time_ref,
        time_ref + 5,
        [0.5, -0.25, 0.0, 0.0],
        [1.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 1.0],
    )];
    let entries = [
        snapshot(5).heavy_record(time_ref, pos_ref),
        snapshot(-7).heavy_record(time_ref, pos_ref),
    ];
    let header = HeavyShipsUpdateHeader::new(
        time_ref,
        pos_ref,
        200,
        255,
        Fractions::from_raw([240, 120, 240, 180, 60, 0]),
    );

    let mut record_out = [0u8; HeavyShipUpdateRecord::SIZE];
    let mut message_out = [0u8; 256];
    let mut single_out = [0u8; SingleShipUpdate::FIXED_SIZE];
    let single = SingleShipUpdate {
        ot_target: 0,
        oid_target: 5,
        ship_id: 5,
        state_m: 0x1020,
        yaw: ControlAxis::from_axis(0.5),
        pitch: ControlAxis::from_axis(0.0),
        roll: ControlAxis::from_axis(0.0),
        throttle: ControlAxis::from_axis(1.0),
        time: time_ref,
        position: pos_ref,
        orientation: OrientationQ::from_basis(compact::IDENTITY),
        velocity: Velocity::from_vector([0.0, 0.0, 0.0]),
        yaw_rate: TurnRate::from_rate(0.0),
        pitch_rate: TurnRate::from_rate(0.0),
        roll_rate: TurnRate::from_rate(0.0),
        fractions: Fractions::from_raw([240; 6]),
        power: Percent::from_fraction(1.0),
        is_ripcording: true,
    };

    let total = heavy_ships_update_len(turrets.len(), entries.len());
    assert_eq!(total, 130);
    encode_heavy_ships_update(&header, &turrets, &entries, &mut message_out[..total]).unwrap();

    let baseline = ALLOCATIONS.load(Ordering::Relaxed);
    for _ in 0..1_000 {
        black_box(snapshot(5).heavy_record(black_box(time_ref), black_box(pos_ref)));
        let record = entries[0];
        black_box(record.encode(black_box(&mut record_out)).unwrap());
        let decoded = HeavyShipUpdateRecord::decode(black_box(&record_out)).unwrap();
        black_box(decoded.controls());
        black_box(decoded.position(pos_ref));
        black_box(decoded.time(time_ref));
        black_box(decoded.basis());
        black_box(decoded.velocity());
        black_box(decoded.turn_rates());
        black_box(decoded.fractions());
        black_box(decoded.power.fraction());

        black_box(
            encode_heavy_ships_update(
                black_box(&header),
                black_box(&turrets),
                black_box(&entries),
                black_box(&mut message_out[..total]),
            )
            .unwrap(),
        );
        let message = HeavyShipsUpdate::decode(black_box(&message_out[..total])).unwrap();
        black_box(message.entry_count());
        black_box(message.turret_count());
        for entry in message.entries() {
            black_box(entry.ship_id);
            black_box(entry.position(pos_ref));
        }
        for turret in message.turrets() {
            black_box(turret.ship_id);
            black_box(turret.time(time_ref));
        }

        black_box(single.encode(black_box(&mut single_out)).unwrap());
        let back = SingleShipUpdate::decode(black_box(&single_out)).unwrap();
        black_box(back.drone_rip());
        black_box(back.velocity());
        black_box(back.fractions());
    }
    assert_eq!(
        ALLOCATIONS.load(Ordering::Relaxed),
        baseline,
        "compact encode/decode allocated on the heap"
    );
}
