//! RS-H16 offline benchmark: ns per decode and per encode for GUNFIRE_BATCH
//! (221) and the four most frequent extensions of the combat recording —
//! OWN_SHIP_MINING_UPDATE (206), MISSILE_TRACK_WARNING_UPDATE (208),
//! SHIP_WARNING_UPDATE (218) and OWN_SHIP_CLOAK_UPDATE (220), the owner-only
//! per-tick channels at 4488 distinct frames each (see the RS-H16 report
//! §3/§7). Never starts a server backend. Buffers are sized once, so the loop
//! measures the codec, not the allocator; the zero-allocation proof is
//! `tests/Allegiance.Server.Rust.Tests/wire_alloc_extensions.rs`.
//!
//!     cargo run --release --example extensions_bench -- 1000000

use allegiance_server::wire::extensions::{
    GunfireBatch, MissileTrackWarningUpdate, OwnShipCloakUpdate, OwnShipMiningUpdate,
    ShipWarningUpdate,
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
        let rows = corpus["extensions"]["decode"].as_array().unwrap();
        let row = rows
            .iter()
            .find(|r| {
                r["id"].as_u64().unwrap() == id && r["case"].as_str().unwrap().ends_with("-typical")
            })
            .unwrap();
        unhex(row["hex"].as_str().unwrap())
    };
    let mining_bytes = row(206);
    let track_bytes = row(208);
    let warning_bytes = row(218);
    let cloak_bytes = row(220);
    let gunfire_bytes = row(221);

    let mut out = vec![0u8; 70_000];

    report(
        "OWN_SHIP_MINING_UPDATE",
        iterations,
        || {
            let m = OwnShipMiningUpdate::decode(&mining_bytes).unwrap();
            m.encode(&mut out).unwrap()
        },
        || {
            black_box(OwnShipMiningUpdate::decode(&mining_bytes).unwrap());
        },
    );
    report(
        "MISSILE_TRACK_WARNING",
        iterations,
        || {
            let m = MissileTrackWarningUpdate::decode(&track_bytes).unwrap();
            m.encode(&mut out).unwrap()
        },
        || {
            black_box(MissileTrackWarningUpdate::decode(&track_bytes).unwrap());
        },
    );
    report(
        "SHIP_WARNING_UPDATE",
        iterations,
        || {
            let m = ShipWarningUpdate::decode(&warning_bytes).unwrap();
            m.encode(&mut out).unwrap()
        },
        || {
            black_box(ShipWarningUpdate::decode(&warning_bytes).unwrap());
        },
    );
    report(
        "OWN_SHIP_CLOAK_UPDATE",
        iterations,
        || {
            let m = OwnShipCloakUpdate::decode(&cloak_bytes).unwrap();
            m.encode(&mut out).unwrap()
        },
        || {
            black_box(OwnShipCloakUpdate::decode(&cloak_bytes).unwrap());
        },
    );
    // GUNFIRE_BATCH: the verbatim re-emission the sheet records for the batch
    // (the C# batch encoder re-quantizes; the Rust side proves the outcome
    // and the ordered expansion — see the RS-H16 report §2).
    report(
        "GUNFIRE_BATCH",
        iterations,
        || {
            let m = GunfireBatch::decode(&gunfire_bytes).unwrap();
            let total = allegiance_server::wire::extensions::GUNFIRE_HEADER_SIZE + m.blob.len();
            out[..total].copy_from_slice(&gunfire_bytes[..total]);
            total
        },
        || {
            let m = GunfireBatch::decode(&gunfire_bytes).unwrap();
            for record in m.records() {
                black_box(record);
            }
        },
    );
}
