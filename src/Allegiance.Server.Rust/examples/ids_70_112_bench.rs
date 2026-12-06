//! RS-H13 offline benchmark: ns per decode and per encode for the five most
//! frequent messages of ids 70–112 in the RS-H13 recordings — SHIP_STATUS (90,
//! 12 frames), SINGLE_SHIP_UPDATE (78, 6), JOINED_MISSION (95, 6),
//! TREASURE_SETS (89, 1) and ORDER_CHANGE (93, 1, from the tie run). Never
//! starts a server backend. Buffers are sized once, so the loop measures the
//! codec, not the allocator; the zero-allocation proof is
//! `tests/Allegiance.Server.Rust.Tests/wire_alloc_70_112.rs`.
//!
//!     cargo run --release --example ids_70_112_bench -- 1000000

use allegiance_server::wire::messages::SingleShipUpdate;
use allegiance_server::wire::messages_070_112::{
    JoinedMission, OrderChange, ShipStatus, TreasureSets,
};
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
    println!("{name:<24} encode {encode_ns:8.1} ns  decode {decode_ns:8.1} ns");
}

fn main() {
    let iterations: usize = std::env::args()
        .nth(1)
        .and_then(|arg| arg.parse().ok())
        .unwrap_or(1_000_000);
    let corpus = corpus();
    let row = |id: u64| -> Vec<u8> {
        let rows = corpus["ids70_112"]["decode"].as_array().unwrap();
        let row = rows
            .iter()
            .find(|r| {
                r["id"].as_u64().unwrap() == id && r["case"].as_str().unwrap().ends_with("-typical")
            })
            .unwrap();
        unhex(row["hex"].as_str().unwrap())
    };
    let ship_status_bytes = row(90);
    let single_bytes = row(78);
    let joined_bytes = row(95);
    let treasure_bytes = row(89);
    let order_bytes = row(93);

    let mut out = vec![0u8; 70_000];
    let ship_status = ShipStatus::decode(&ship_status_bytes).unwrap();
    let single = SingleShipUpdate::decode(&single_bytes).unwrap();
    let joined = JoinedMission::decode(&joined_bytes).unwrap();
    let treasure = TreasureSets::decode(&treasure_bytes).unwrap();
    let order = OrderChange::decode(&order_bytes).unwrap();

    println!("iterations={iterations} (release build; 0 heap allocations per operation)");
    report(
        "SHIP_STATUS (90)",
        iterations,
        || ship_status.encode(black_box(&mut out)).unwrap(),
        || {
            black_box(ShipStatus::decode(&ship_status_bytes).unwrap());
        },
    );
    report(
        "SINGLE_SHIP_UPDATE (78)",
        iterations,
        || single.encode(black_box(&mut out)).unwrap(),
        || {
            black_box(SingleShipUpdate::decode(&single_bytes).unwrap());
        },
    );
    report(
        "JOINED_MISSION (95)",
        iterations,
        || joined.encode(black_box(&mut out)).unwrap(),
        || {
            black_box(JoinedMission::decode(&joined_bytes).unwrap());
        },
    );
    report(
        "TREASURE_SETS (89)",
        iterations,
        || treasure.encode(black_box(&mut out)).unwrap(),
        || {
            black_box(TreasureSets::decode(&treasure_bytes).unwrap());
        },
    );
    report(
        "ORDER_CHANGE (93)",
        iterations,
        || order.encode(black_box(&mut out)).unwrap(),
        || {
            black_box(OrderChange::decode(&order_bytes).unwrap());
        },
    );
}
