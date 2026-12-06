//! RS-H08 offline benchmark: ns per decode and per encode for the three schema
//! proofs. Never starts a server backend. The capacity of every buffer is fixed
//! once, so the loop measures the codec, not the allocator (the allocation
//! proof is `tests/Allegiance.Server.Rust.Tests/wire_alloc.rs`).
//!
//!     cargo run --release --example wire_bench -- 500000

use allegiance_server::wire::{
    frame::{self, Frame},
    messages::{Ping, SetBriefingText, SideAttributeChange},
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
        .unwrap_or(500_000);
    let corpus = corpus();
    let ping_bytes = unhex(corpus["messages"][0]["hex"].as_str().unwrap());
    let side_bytes = unhex(corpus["messages"][1]["hex"].as_str().unwrap());
    let briefing_bytes = unhex(corpus["messages"][2]["hex"].as_str().unwrap());
    let packet = unhex(corpus["packets"][2]["packetHex"].as_str().unwrap());

    let mut ping_out = [0u8; Ping::FIXED_SIZE];
    let mut side_out = [0u8; SideAttributeChange::FIXED_SIZE];
    let mut briefing_out = [0u8; 14];
    let mut packet_out = [0u8; 142];

    let ping = Ping::decode(&ping_bytes).unwrap();
    let side = SideAttributeChange::decode(&side_bytes).unwrap();
    let briefing = SetBriefingText::decode(&briefing_bytes).unwrap();

    println!("iterations={iterations} (release build; 0 heap allocations per operation)");
    report(
        "PING",
        iterations,
        || ping.encode(black_box(&mut ping_out)).unwrap(),
        || {
            black_box(Ping::decode(&ping_bytes).unwrap());
        },
    );
    report(
        "SIDE_ATTRIBUTE_CHANGE",
        iterations,
        || side.encode(black_box(&mut side_out)).unwrap(),
        || {
            black_box(SideAttributeChange::decode(&side_bytes).unwrap());
        },
    );
    report(
        "SET_BRIEFING_TEXT",
        iterations,
        || briefing.encode(black_box(&mut briefing_out)).unwrap(),
        || {
            black_box(SetBriefingText::decode(&briefing_bytes).unwrap());
        },
    );
    report(
        "pack/unpack 3-message",
        iterations,
        || {
            frame::pack_into(
                &[&ping_bytes, &side_bytes, &briefing_bytes],
                black_box(&mut packet_out),
            )
            .unwrap()
        },
        || {
            black_box(Frame::unpack(&packet).unwrap().messages().count());
        },
    );
}
