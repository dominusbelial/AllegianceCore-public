//! RS-H09 offline benchmark: ns per encode and per decode for the compact
//! primitives, the 39-byte heavy record and the composite
//! `FM_S_HEAVY_SHIPS_UPDATE` (176). Never starts a server backend. Every buffer
//! is fixed once, so the loop measures the codec, not the allocator (the
//! allocation proof is `tests/Allegiance.Server.Rust.Tests/compact_alloc.rs`).
//!
//!     cargo run --release --example compact_bench -- 1000000

use allegiance_server::wire::compact::{
    Fractions, HeavyShipUpdateRecord, HeavyShipsUpdate, HeavyShipsUpdateHeader, ShipWireSnapshot,
    TurretUpdateRecord, encode_heavy_ships_update, heavy_ships_update_len,
};
use std::hint::black_box;
use std::time::Instant;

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

fn report(name: &str, iterations: usize, mut encode: impl FnMut() -> usize, decode: impl Fn()) {
    for _ in 0..50_000 {
        black_box(encode());
        decode();
    }
    let watch = Instant::now();
    for _ in 0..iterations {
        black_box(encode());
    }
    let encode_ns = watch.elapsed().as_secs_f64() * 1e9 / iterations as f64;
    let watch = Instant::now();
    for _ in 0..iterations {
        decode();
    }
    let decode_ns = watch.elapsed().as_secs_f64() * 1e9 / iterations as f64;
    println!("{name:<28} encode {encode_ns:8.1} ns  decode {decode_ns:8.1} ns");
}

fn main() {
    let iterations: usize = std::env::args()
        .nth(1)
        .and_then(|arg| arg.parse().ok())
        .unwrap_or(1_000_000);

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
    entries[0].encode(&mut record_out).unwrap();
    let record_in = record_out;

    let total = heavy_ships_update_len(turrets.len(), entries.len());
    let mut message_out = [0u8; 256];
    encode_heavy_ships_update(&header, &turrets, &entries, &mut message_out[..total]).unwrap();
    let mut message_in = [0u8; 256];
    message_in[..total].copy_from_slice(&message_out[..total]);

    println!("iterations={iterations} (release build; 0 heap allocations per operation)");
    report(
        "heavy record (39 B)",
        iterations,
        || entries[0].encode(black_box(&mut record_out)).unwrap(),
        || {
            black_box(HeavyShipUpdateRecord::decode(black_box(&record_in)).unwrap());
        },
    );
    report(
        "176 composite (130 B)",
        iterations,
        || {
            encode_heavy_ships_update(
                black_box(&header),
                black_box(&turrets),
                black_box(&entries),
                black_box(&mut message_out[..total]),
            )
            .unwrap()
        },
        || {
            let message = HeavyShipsUpdate::decode(black_box(&message_in[..total])).unwrap();
            let mut ships = 0i32;
            for entry in message.entries() {
                ships += i32::from(entry.ship_id);
            }
            for turret in message.turrets() {
                ships += i32::from(turret.ship_id);
            }
            black_box(ships);
        },
    );
    report(
        "ShipWireSnapshot→record",
        iterations,
        || {
            black_box(snapshot(5).heavy_record(black_box(time_ref), black_box(pos_ref)));
            1
        },
        || {
            black_box(snapshot(-7).heavy_record(black_box(time_ref), black_box(pos_ref)));
        },
    );
}
