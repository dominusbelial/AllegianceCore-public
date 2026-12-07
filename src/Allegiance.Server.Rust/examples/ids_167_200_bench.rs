//! RS-H15 offline benchmark: ns per decode and per encode for the five most
//! frequent messages of ids 167–200 in the rotation recording —
//! HEAVY_SHIPS_UPDATE (176, 3593 distinct frames), ASTEROIDS_UPDATE (179, 17),
//! ASTEROID_MINED (198, 4), CREATE_BUCKETS (191, 2) and CHANGE_ALLIANCES
//! (197, 1 — CLUSTERINFO (200) ties it at 1 and is below the cut on id order;
//! see the RS-H15 report §3). Never starts a server backend. Buffers are sized
//! once, so the loop measures the codec, not the allocator; the
//! zero-allocation proof is
//! `tests/Allegiance.Server.Rust.Tests/wire_alloc_167_200.rs`.
//!
//!     cargo run --release --example ids_167_200_bench -- 1000000

use allegiance_server::wire::messages_167_200::{
    AsteroidMined, AsteroidsUpdate, ChangeAlliances, ClusterInfo, CreateBuckets,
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
        let rows = corpus["ids167_200"]["decode"].as_array().unwrap();
        let row = rows
            .iter()
            .find(|r| {
                r["id"].as_u64().unwrap() == id && r["case"].as_str().unwrap().ends_with("-typical")
            })
            .unwrap();
        unhex(row["hex"].as_str().unwrap())
    };
    let heavy_bytes = row(176);
    let asteroid_bytes = row(179);
    let mined_bytes = row(198);
    let buckets_bytes = row(191);
    let alliances_bytes = row(197);
    let _ = row(200); // CLUSTERINFO ties CHANGE_ALLIANCES at 1 (below the cut)

    let mut out = vec![0u8; 70_000];

    // The 176 composite: the record views are collected once, so the loop
    // measures the codec (the C# encoder allocates its result; the Rust one
    // does not).
    let heavy = allegiance_server::wire::compact::HeavyShipsUpdate::decode(&heavy_bytes).unwrap();
    let header = allegiance_server::wire::compact::HeavyShipsUpdateHeader::new(
        heavy.time_reference,
        heavy.position_reference,
        heavy.bp_target_hull,
        heavy.bp_target_shield,
        heavy.fractions,
    );
    let turrets: Vec<allegiance_server::wire::compact::TurretUpdateRecord> =
        heavy.turrets().collect();
    let entries: Vec<allegiance_server::wire::compact::HeavyShipUpdateRecord> =
        heavy.entries().collect();

    let asteroids = AsteroidsUpdate::decode(&asteroid_bytes).unwrap();
    let mined = AsteroidMined::decode(&mined_bytes).unwrap();
    let buckets = CreateBuckets::decode(&buckets_bytes).unwrap();
    let alliances = ChangeAlliances::decode(&alliances_bytes).unwrap();
    let _ = ClusterInfo::decode(&row(200)).unwrap(); // sanity: the tied id decodes

    println!("iterations={iterations} (release build; 0 heap allocations per operation)");
    report(
        "HEAVY_SHIPS_UPDATE (176)",
        iterations,
        || {
            allegiance_server::wire::compact::encode_heavy_ships_update(
                &header,
                &turrets,
                &entries,
                black_box(&mut out),
            )
            .unwrap()
        },
        || {
            black_box(
                allegiance_server::wire::compact::HeavyShipsUpdate::decode(&heavy_bytes).unwrap(),
            );
        },
    );
    report(
        "ASTEROIDS_UPDATE (179)",
        iterations,
        || asteroids.encode(black_box(&mut out)).unwrap(),
        || {
            black_box(AsteroidsUpdate::decode(&asteroid_bytes).unwrap());
        },
    );
    report(
        "ASTEROID_MINED (198)",
        iterations,
        || mined.encode(black_box(&mut out)).unwrap(),
        || {
            black_box(AsteroidMined::decode(&mined_bytes).unwrap());
        },
    );
    report(
        "CREATE_BUCKETS (191)",
        iterations,
        || buckets.encode(black_box(&mut out)).unwrap(),
        || {
            black_box(CreateBuckets::decode(&buckets_bytes).unwrap());
        },
    );
    report(
        "CHANGE_ALLIANCES (197)",
        iterations,
        || alliances.encode(black_box(&mut out)).unwrap(),
        || {
            black_box(ChangeAlliances::decode(&alliances_bytes).unwrap());
        },
    );
}
