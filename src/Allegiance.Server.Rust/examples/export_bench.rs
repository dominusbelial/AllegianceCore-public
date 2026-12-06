//! RS-H11 offline benchmark: ns per decode and per encode for `FM_S_EXPORT`(26)'s
//! two most frequent subtypes — `OT_ship` (every teammate spawn / loadout change)
//! and `OT_station` (every sector-join sync). Never starts a server backend.
//! Buffers are sized once, so the loop measures the codec, not the allocator;
//! the zero-allocation proof (all eight subtypes) is
//! `tests/Allegiance.Server.Rust.Tests/wire_alloc.rs`.
//!
//!     cargo run --release --example export_bench -- 1000000

use allegiance_server::wire::export::{self, Export, ShipExport, StationExport};
use std::hint::black_box;
use std::path::Path;
use std::time::Instant;

fn unhex(text: &str) -> Vec<u8> {
    text.as_bytes()
        .chunks_exact(2)
        .map(|pair| u8::from_str_radix(std::str::from_utf8(pair).unwrap(), 16).unwrap())
        .collect()
}

fn corpus() -> serde_json::Value {
    let path = Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../tools/rs-oracle/schema/corpus/schema-corpus.json");
    serde_json::from_slice(&std::fs::read(path).unwrap()).unwrap()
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
    println!("{name:<18} encode {encode_ns:8.1} ns  decode {decode_ns:8.1} ns");
}

fn main() {
    let iterations: usize = std::env::args()
        .nth(1)
        .and_then(|arg| arg.parse().ok())
        .unwrap_or(1_000_000);
    let corpus = corpus();
    let row = |case: &str| -> Vec<u8> {
        let rows = corpus["export26"]["decode"].as_array().unwrap();
        let row = rows
            .iter()
            .find(|r| r["case"].as_str() == Some(case))
            .unwrap();
        unhex(row["hex"].as_str().unwrap())
    };
    let ship_bytes = row("00-ship-typical");
    let station_bytes = row("01-station-typical");

    let mut out = vec![0u8; 4_000];
    let ship = match export::decode(&ship_bytes).unwrap() {
        Export::Ship(message) => message,
        other => panic!("expected OT_ship, got {}", other.subtype_name()),
    };
    let station = match export::decode(&station_bytes).unwrap() {
        Export::Station(message) => message,
        other => panic!("expected OT_station, got {}", other.subtype_name()),
    };

    println!("iterations={iterations} (release build; 0 heap allocations per operation)");
    report(
        "EXPORT/OT_ship",
        iterations,
        || ship.encode(black_box(&mut out)).unwrap(),
        || {
            let message: ShipExport<'_> = ShipExport::decode(black_box(&ship_bytes)).unwrap();
            black_box(message.n_parts());
        },
    );
    report(
        "EXPORT/OT_station",
        iterations,
        || station.encode(black_box(&mut out)).unwrap(),
        || {
            let message: StationExport = StationExport::decode(black_box(&station_bytes)).unwrap();
            black_box(message.payload.cluster_id);
        },
    );
}
