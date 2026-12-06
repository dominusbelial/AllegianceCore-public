//! RS-H08 allocation proof: decode and encode of the three schema proofs take
//! zero heap allocations, and packet framing/unpacking borrows the input.
//!
//! The counting allocator is test-only scaffolding in this integration-test
//! crate; the production crate keeps `#![forbid(unsafe_code)]`. The test binary
//! holds a single test so no sibling test can allocate while it measures.

use allegiance_server::wire::{
    export,
    frame::{self, Frame},
    messages::{Ping, SetBriefingText, SideAttributeChange},
    messages_001_035::{
        ChatMessage, LogonRequest, PlayerInfo, SetCluster, ShipUpdate, TreasureSpawn,
    },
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

#[test]
fn decode_encode_pack_and_unpack_allocate_nothing() {
    let corpus = corpus();
    let ping_bytes = unhex(corpus["messages"][0]["hex"].as_str().unwrap());
    let side_bytes = unhex(corpus["messages"][1]["hex"].as_str().unwrap());
    let briefing_bytes = unhex(corpus["messages"][2]["hex"].as_str().unwrap());
    let packet = unhex(corpus["packets"][2]["packetHex"].as_str().unwrap());

    // Sensitize the counter: a real allocation must be seen, otherwise the
    // zero result below would prove nothing.
    let before = ALLOCATIONS.load(Ordering::Relaxed);
    let probe = vec![0u8; 8];
    assert!(
        ALLOCATIONS.load(Ordering::Relaxed) > before,
        "the counting allocator did not observe a plain Vec allocation"
    );
    drop(probe);

    let mut ping_out = [0u8; Ping::FIXED_SIZE];
    let mut side_out = [0u8; SideAttributeChange::FIXED_SIZE];
    let mut briefing_out = [0u8; 14];
    let mut packet_out = [0u8; 142];

    // RS-H10: one literal message per shape family from the ids 1–35 sheet.
    let sheet = &corpus["ids1_35"]["decode"];
    let row = |id: u64| -> Vec<u8> {
        let row = sheet
            .as_array()
            .unwrap()
            .iter()
            .find(|r| {
                r["id"].as_u64().unwrap() == id && r["case"].as_str().unwrap().ends_with("-typical")
            })
            .unwrap();
        unhex(row["hex"].as_str().unwrap())
    };
    let logon_bytes = row(1);
    let cluster_bytes = row(7);
    let info_bytes = row(10);
    let chat_bytes = row(23);
    let update_bytes = row(24);
    let treasure_bytes = row(28);
    let mut family_out = vec![0u8; 70_000];

    // RS-H11: one literal EXPORT message per object subtype (the eight subtypes
    // of the sheet), decoded through the consumers' dispatch and re-encoded.
    let export_rows: Vec<Vec<u8>> = corpus["export26"]["decode"]
        .as_array()
        .unwrap()
        .iter()
        .filter(|row| {
            row["case"].as_str().unwrap().ends_with("-typical") && row["dispatch"] == false
        })
        .map(|row| unhex(row["hex"].as_str().unwrap()))
        .collect();
    assert_eq!(export_rows.len(), 8, "one typical row per EXPORT subtype");
    let mut export_out = vec![0u8; 4_000];

    let baseline = ALLOCATIONS.load(Ordering::Relaxed);
    for _ in 0..1_000 {
        let ping = Ping::decode(black_box(&ping_bytes)).unwrap();
        black_box(ping.encode(&mut ping_out).unwrap());
        let side = SideAttributeChange::decode(black_box(&side_bytes)).unwrap();
        black_box(side.encode(&mut side_out).unwrap());
        let briefing = SetBriefingText::decode(black_box(&briefing_bytes)).unwrap();
        black_box(briefing.encode(&mut briefing_out).unwrap());
        let logon = LogonRequest::decode(black_box(&logon_bytes)).unwrap();
        black_box(logon.encode(&mut family_out).unwrap());
        let cluster = SetCluster::decode(black_box(&cluster_bytes)).unwrap();
        black_box(cluster.encode(&mut family_out).unwrap());
        let info = PlayerInfo::decode(black_box(&info_bytes)).unwrap();
        black_box(info.encode(&mut family_out).unwrap());
        black_box(info.persist_scores().count());
        let chat = ChatMessage::decode(black_box(&chat_bytes)).unwrap();
        black_box(chat.encode(&mut family_out).unwrap());
        let update = ShipUpdate::decode(black_box(&update_bytes)).unwrap();
        black_box(update.encode(&mut family_out).unwrap());
        black_box(update.state_m);
        for bytes in &export_rows {
            let message = export::decode(black_box(bytes)).unwrap();
            black_box(message.object_type());
            black_box(message.subtype_name());
            black_box(message.encode(&mut export_out).unwrap());
        }
        let treasure = TreasureSpawn::decode(black_box(&treasure_bytes)).unwrap();
        black_box(treasure.encode(&mut family_out).unwrap());
        let frame = Frame::unpack(black_box(&packet)).unwrap();
        black_box(frame.len());
        black_box(frame.messages().count());
        black_box(
            frame::pack_into(
                &[&ping_bytes, &side_bytes, &briefing_bytes],
                &mut packet_out,
            )
            .unwrap(),
        );
    }
    assert_eq!(
        ALLOCATIONS.load(Ordering::Relaxed),
        baseline,
        "decode/encode/pack/unpack allocated on the heap"
    );
}
