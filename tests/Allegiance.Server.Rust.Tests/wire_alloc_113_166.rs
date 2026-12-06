//! RS-H14 allocation proof: decode and encode of every ids 113–166 family take
//! zero heap allocations (the borrow-on-decode declarations of
//! `messages_113_166.rs`). The counting allocator is test-only scaffolding in
//! this integration-test crate; the production crate keeps
//! `#![forbid(unsafe_code)]`. The test binary holds a single test so no sibling
//! test can allocate while it measures.

use allegiance_server::wire::messages_113_166::{
    AcquireTreasure, AddPart, AutoDonateUpdate, EnterGame, EnterLifepod, GainFlag, GameState,
    JoinSide, MissionParams, Mute, Payday, QuitMission, QuitSide, Reload, SetMissionOwner,
    SetMoney, SetTeamInvestor, SetTeamLeader, StartGame, Threat, TreasureAck,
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

    // SAFETY: forwarding dealloc is sound with the forwarding alloc above.
    unsafe fn dealloc(&self, ptr: *mut u8, layout: Layout) {
        unsafe { System.dealloc(ptr, layout) }
    }
}

#[global_allocator]
static ALLOCATOR: Counting = Counting;

fn unhex(text: &str) -> Vec<u8> {
    text.as_bytes()
        .chunks_exact(2)
        .map(|pair| u8::from_str_radix(std::str::from_utf8(pair).unwrap(), 16).unwrap())
        .collect()
}

fn corpus() -> serde_json::Value {
    let path = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../tools/rs-oracle/schema/corpus/schema-corpus.json");
    serde_json::from_slice(&std::fs::read(path).unwrap()).unwrap()
}

/// One typical frame per coded id, from the oracle sheet; the three inactive
/// ids (no C# codec) get one synthetic header-shaped frame each, exactly as
/// RS-H12's URLROOT did.
fn typical(id: u16) -> Vec<u8> {
    if matches!(id, 117 | 122 | 131) {
        let (fmid, extra): (u16, &[u8]) = match id {
            117 => (117, &[1u8, 0, 1, 0]), // MUTE: ship id 1, bMute true, pad
            122 => (122, &[1u8, 0, 2, 0]), // SET_TEAM_INVESTOR: side 1, ship 2
            _ => (131, &[]),               // THREAT: header shape only (commented out in native)
        };
        let mut frame = vec![0u8; 4 + extra.len()];
        frame[0..2].copy_from_slice(&((4 + extra.len()) as u16).to_le_bytes());
        frame[2..4].copy_from_slice(&fmid.to_le_bytes());
        frame[4..].copy_from_slice(extra);
        return frame;
    }
    let corpus = corpus();
    let rows = corpus["ids113_166"]["decode"].as_array().unwrap();
    let row = rows
        .iter()
        .find(|r| {
            r["id"].as_u64().unwrap() as u16 == id
                && r["case"].as_str().unwrap().ends_with("-typical")
        })
        .unwrap();
    unhex(row["hex"].as_str().unwrap())
}

#[test]
fn every_family_decode_encode_takes_zero_heap_allocations() {
    // Every frame is read first (the JSON parse allocates); the measured loop
    // only decodes from and encodes into pre-sized buffers.
    let frames: Vec<(u16, Vec<u8>)> = [
        113u16, 114, 115, 116, 117, 121, 122, 123, 124, 125, 126, 128, 129, 131, 155, 156, 157,
        162, 163, 164, 166,
    ]
    .into_iter()
    .map(|id| (id, typical(id)))
    .collect();
    let mut out = vec![0u8; 70_000];

    // Sensitize the counter: a real allocation must be seen, otherwise the
    // zero result below would prove nothing.
    let probe_before = ALLOCATIONS.load(Ordering::Relaxed);
    let probe = vec![0u8; 8];
    assert!(
        ALLOCATIONS.load(Ordering::Relaxed) > probe_before,
        "the counting allocator did not observe a plain Vec allocation"
    );
    drop(probe);
    let baseline = ALLOCATIONS.load(Ordering::Relaxed);

    for _ in 0..1_000 {
        for (id, bytes) in &frames {
            match *id {
                113 => {
                    let m = MissionParams::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                114 => {
                    let m = Payday::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                115 => {
                    let m = SetMoney::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                116 => {
                    let m = AutoDonateUpdate::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                117 => {
                    let m = Mute::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                121 => {
                    let m = SetTeamLeader::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                122 => {
                    let m = SetTeamInvestor::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                123 => {
                    let m = SetMissionOwner::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                124 => {
                    let m = QuitMission::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                125 => {
                    let m = JoinSide::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                126 => {
                    let m = QuitSide::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                128 => {
                    let m = EnterGame::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                129 => {
                    let m = Reload::decode(bytes).unwrap();
                    black_box(m.entries().count());
                    black_box(m.encode(&mut out).unwrap());
                }
                131 => {
                    let m = Threat::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                155 => {
                    let m = GameState::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                156 => {
                    let m = GainFlag::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                157 => {
                    let m = StartGame::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                162 => {
                    let m = AcquireTreasure::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                163 => {
                    let m = TreasureAck::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                164 => {
                    let m = AddPart::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                166 => {
                    let m = EnterLifepod::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                other => unreachable!("{other}"),
            }
        }
    }

    let used = ALLOCATIONS.load(Ordering::Relaxed) - baseline;
    assert_eq!(
        used, 0,
        "decode+encode of every ids 113–166 family allocated {used} times"
    );
}
