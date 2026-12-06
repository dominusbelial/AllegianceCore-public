//! RS-H12 allocation proof: decode and encode of every ids 36–69 family take
//! zero heap allocations (the borrow-on-decode declarations of
//! `messages_036_069.rs`). The counting allocator is test-only scaffolding in
//! this integration-test crate; the production crate keeps
//! `#![forbid(unsafe_code)]`. The test binary holds a single test so no sibling
//! test can allocate while it measures.

use allegiance_server::wire::messages_036_069::{
    AutoAccept, BucketDonate, BucketStatus, ChangeTeamCiv, DelPositionReq, DockedClient,
    DockedNotify, ForceTeamReady, GameOver, GameOverPlayers, LockLobby, LockSides, MissionDef,
    MissionStage, MoneyChange, PlayerDonate, PlayerReady, PositionAck, PositionReq,
    PositionReqBroadcast, SideInactive, StationCapture, StationDestroyed, StationsUpdate,
    TeamReady, UrlRoot,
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

/// One typical frame per coded id, from the oracle sheet.
fn typical(id: u16) -> Vec<u8> {
    let corpus = corpus();
    let rows = corpus["ids36_69"]["decode"].as_array().unwrap();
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
        36u16, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46, 47, 48, 51, 52, 57, 58, 59, 60, 61, 62, 63,
        64, 65, 67, 68,
    ]
    .into_iter()
    .map(|id| {
        let bytes = if id == 36 {
            // URLROOT has no C# codec; one synthetic header + empty var item.
            vec![8, 0, 36, 0, 8, 0, 0, 0]
        } else {
            typical(id)
        };
        (id, bytes)
    })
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
                36 => {
                    let m = UrlRoot::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                37 => {
                    let m = MissionStage::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                38 => {
                    let m = MissionDef::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                39 => {
                    let m = PositionReq::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                40 => {
                    let m = PositionReqBroadcast::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                41 => {
                    let m = PositionAck::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                42 => {
                    let m = DelPositionReq::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                43 => {
                    let m = LockLobby::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                44 => {
                    let m = LockSides::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                45 => {
                    let m = PlayerReady::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                46 => {
                    let m = TeamReady::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                47 => {
                    let m = ForceTeamReady::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                48 => {
                    let m = DockedClient::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                51 => {
                    let m = ChangeTeamCiv::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                52 => {
                    let m = AutoAccept::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                57 => {
                    let m = StationsUpdate::decode(bytes).unwrap();
                    black_box(m.entries().count());
                    black_box(m.encode(&mut out).unwrap());
                }
                58 => {
                    let m = StationCapture::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                59 => {
                    let m = StationDestroyed::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                60 => {
                    let m = MoneyChange::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                61 => {
                    let m = DockedNotify::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                62 => {
                    let m = GameOver::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                63 => {
                    let m = GameOverPlayers::decode(bytes).unwrap();
                    black_box(m.entries().count());
                    black_box(m.encode(&mut out).unwrap());
                }
                64 => {
                    let m = BucketDonate::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                65 => {
                    let m = BucketStatus::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                67 => {
                    let m = PlayerDonate::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                68 => {
                    let m = SideInactive::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                other => unreachable!("{other}"),
            }
        }
    }
    let allocations = ALLOCATIONS.load(Ordering::Relaxed) - baseline;
    assert_eq!(allocations, 0, "decode+encode must not allocate");
}
