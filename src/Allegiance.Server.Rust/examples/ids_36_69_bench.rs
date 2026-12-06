//! RS-H12 offline benchmark: ns per decode and per encode for the five most
//! frequent messages of ids 36–69 in the rotation recording — BUCKET_STATUS
//! (65, 1892 frames), STATIONS_UPDATE (57, 606), MISSION_STAGE (37, 18),
//! MISSIONDEF (38, 12) and TEAM_READY (46, 6; tied with DOCKED 6). Never
//! starts a server backend. Buffers are sized once, so the loop measures the
//! codec, not the allocator; the zero-allocation proof is
//! `tests/Allegiance.Server.Rust.Tests/wire_alloc_36_69.rs`.
//!
//!     cargo run --release --example ids_36_69_bench -- 1000000

use allegiance_server::wire::messages_036_069::{
    BucketStatus, MissionDef, MissionStage, StationsUpdate, TeamReady,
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
    println!("{name:<18} encode {encode_ns:8.1} ns  decode {decode_ns:8.1} ns");
}

fn main() {
    let iterations: usize = std::env::args()
        .nth(1)
        .and_then(|arg| arg.parse().ok())
        .unwrap_or(1_000_000);
    let corpus = corpus();
    let row = |id: u64| -> Vec<u8> {
        let rows = corpus["ids36_69"]["decode"].as_array().unwrap();
        let row = rows
            .iter()
            .find(|r| {
                r["id"].as_u64().unwrap() == id && r["case"].as_str().unwrap().ends_with("-typical")
            })
            .unwrap();
        unhex(row["hex"].as_str().unwrap())
    };
    let status_bytes = row(65);
    let stations_bytes = row(57);
    let stage_bytes = row(37);
    let mission_def_bytes = row(38);
    let team_ready_bytes = row(46);

    let mut out = vec![0u8; 70_000];
    let status = BucketStatus::decode(&status_bytes).unwrap();
    let stations = StationsUpdate::decode(&stations_bytes).unwrap();
    let stage = MissionStage::decode(&stage_bytes).unwrap();
    let mission_def = MissionDef::decode(&mission_def_bytes).unwrap();
    let team_ready = TeamReady::decode(&team_ready_bytes).unwrap();

    println!("iterations={iterations} (release build; 0 heap allocations per operation)");
    report(
        "BUCKET_STATUS (65)",
        iterations,
        || status.encode(black_box(&mut out)).unwrap(),
        || {
            black_box(BucketStatus::decode(&status_bytes).unwrap());
        },
    );
    report(
        "STATIONS_UPDATE (57)",
        iterations,
        || stations.encode(black_box(&mut out)).unwrap(),
        || {
            black_box(StationsUpdate::decode(&stations_bytes).unwrap());
        },
    );
    report(
        "MISSION_STAGE (37)",
        iterations,
        || stage.encode(black_box(&mut out)).unwrap(),
        || {
            black_box(MissionStage::decode(&stage_bytes).unwrap());
        },
    );
    report(
        "MISSIONDEF (38)",
        iterations,
        || mission_def.encode(black_box(&mut out)).unwrap(),
        || {
            black_box(MissionDef::decode(&mission_def_bytes).unwrap());
        },
    );
    report(
        "TEAM_READY (46)",
        iterations,
        || team_ready.encode(black_box(&mut out)).unwrap(),
        || {
            black_box(TeamReady::decode(&team_ready_bytes).unwrap());
        },
    );
}
