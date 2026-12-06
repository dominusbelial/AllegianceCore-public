//! RS-H14 offline benchmark: ns per decode and per encode for the five most
//! frequent messages of ids 113–166 in the rotation recording — SET_MONEY
//! (115, 6 frames), SET_TEAM_LEADER (121, 4), PAYDAY (114, 2), SET_MISSION_OWNER
//! (123, 2) and JOIN_SIDE (125, 2); ENTER_GAME (128) and GAME_STATE (155) are
//! below the cut. Never starts a server backend. Buffers are sized once, so the
//! loop measures the codec, not the allocator; the zero-allocation proof is
//! `tests/Allegiance.Server.Rust.Tests/wire_alloc_113_166.rs`.
//!
//!     cargo run --release --example ids_113_166_bench -- 1000000

use allegiance_server::wire::messages_113_166::{
    JoinSide, Payday, SetMissionOwner, SetMoney, SetTeamLeader,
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
    println!("{name:<20} encode {encode_ns:8.1} ns  decode {decode_ns:8.1} ns");
}

fn main() {
    let iterations: usize = std::env::args()
        .nth(1)
        .and_then(|arg| arg.parse().ok())
        .unwrap_or(1_000_000);
    let corpus = corpus();
    let row = |id: u64| -> Vec<u8> {
        let rows = corpus["ids113_166"]["decode"].as_array().unwrap();
        let row = rows
            .iter()
            .find(|r| {
                r["id"].as_u64().unwrap() == id && r["case"].as_str().unwrap().ends_with("-typical")
            })
            .unwrap();
        unhex(row["hex"].as_str().unwrap())
    };
    let set_money_bytes = row(115);
    let team_leader_bytes = row(121);
    let payday_bytes = row(114);
    let mission_owner_bytes = row(123);
    let join_side_bytes = row(125);

    let mut out = vec![0u8; 70_000];
    let set_money = SetMoney::decode(&set_money_bytes).unwrap();
    let team_leader = SetTeamLeader::decode(&team_leader_bytes).unwrap();
    let payday = Payday::decode(&payday_bytes).unwrap();
    let mission_owner = SetMissionOwner::decode(&mission_owner_bytes).unwrap();
    let join_side = JoinSide::decode(&join_side_bytes).unwrap();

    println!("iterations={iterations} (release build; 0 heap allocations per operation)");
    report(
        "SET_MONEY (115)",
        iterations,
        || set_money.encode(black_box(&mut out)).unwrap(),
        || {
            black_box(SetMoney::decode(&set_money_bytes).unwrap());
        },
    );
    report(
        "SET_TEAM_LEADER (121)",
        iterations,
        || team_leader.encode(black_box(&mut out)).unwrap(),
        || {
            black_box(SetTeamLeader::decode(&team_leader_bytes).unwrap());
        },
    );
    report(
        "PAYDAY (114)",
        iterations,
        || payday.encode(black_box(&mut out)).unwrap(),
        || {
            black_box(Payday::decode(&payday_bytes).unwrap());
        },
    );
    report(
        "SET_MISSION_OWNER (123)",
        iterations,
        || mission_owner.encode(black_box(&mut out)).unwrap(),
        || {
            black_box(SetMissionOwner::decode(&mission_owner_bytes).unwrap());
        },
    );
    report(
        "JOIN_SIDE (125)",
        iterations,
        || join_side.encode(black_box(&mut out)).unwrap(),
        || {
            black_box(JoinSide::decode(&join_side_bytes).unwrap());
        },
    );
}
