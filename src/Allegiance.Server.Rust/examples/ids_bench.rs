//! RS-H10 offline benchmark: ns per decode and per encode for the five most
//! frequent messages of ids 1–35 (except 26) — PING (35), SHIP_UPDATE (24),
//! SET_CLUSTER (7), CHATMESSAGE (23) and PLAYERINFO (10). Never starts a server
//! backend. Buffers are sized once, so the loop measures the codec, not the
//! allocator; the zero-allocation proof is `tests/Allegiance.Server.Rust.Tests/wire_alloc.rs`.
//!
//!     cargo run --release --example ids_bench -- 1000000

use allegiance_server::wire::messages::Ping;
use allegiance_server::wire::messages_001_035::{ChatMessage, PlayerInfo, SetCluster, ShipUpdate};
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
        let rows = corpus["ids1_35"]["decode"].as_array().unwrap();
        let row = rows
            .iter()
            .find(|r| {
                r["id"].as_u64().unwrap() == id && r["case"].as_str().unwrap().ends_with("-typical")
            })
            .unwrap();
        unhex(row["hex"].as_str().unwrap())
    };
    let ping_bytes = row(35);
    let update_bytes = row(24);
    let cluster_bytes = row(7);
    let chat_bytes = row(23);
    let info_bytes = row(10);

    let mut out = vec![0u8; 70_000];
    let ping = Ping::decode(&ping_bytes).unwrap();
    let update = ShipUpdate::decode(&update_bytes).unwrap();
    let cluster = SetCluster::decode(&cluster_bytes).unwrap();
    let chat = ChatMessage::decode(&chat_bytes).unwrap();
    let info = PlayerInfo::decode(&info_bytes).unwrap();

    println!("iterations={iterations} (release build; 0 heap allocations per operation)");
    report(
        "PING (35)",
        iterations,
        || ping.encode(black_box(&mut out)).unwrap(),
        || {
            black_box(Ping::decode(&ping_bytes).unwrap());
        },
    );
    report(
        "SHIP_UPDATE (24)",
        iterations,
        || update.encode(black_box(&mut out)).unwrap(),
        || {
            black_box(ShipUpdate::decode(&update_bytes).unwrap());
        },
    );
    report(
        "SET_CLUSTER (7)",
        iterations,
        || cluster.encode(black_box(&mut out)).unwrap(),
        || {
            black_box(SetCluster::decode(&cluster_bytes).unwrap());
        },
    );
    report(
        "CHATMESSAGE (23)",
        iterations,
        || chat.encode(black_box(&mut out)).unwrap(),
        || {
            black_box(ChatMessage::decode(&chat_bytes).unwrap());
        },
    );
    report(
        "PLAYERINFO (10)",
        iterations,
        || info.encode(black_box(&mut out)).unwrap(),
        || {
            black_box(PlayerInfo::decode(&info_bytes).unwrap());
        },
    );
}
