//! RS-H13 allocation proof: decode and encode of every ids 70–112 family take
//! zero heap allocations (the borrow-on-decode declarations of
//! `messages_070_112.rs`). The counting allocator is test-only scaffolding in
//! this integration-test crate; the production crate keeps
//! `#![forbid(unsafe_code)]`. The test binary holds a single test so no sibling
//! test can allocate while it measures.

use allegiance_server::wire::messages::SingleShipUpdate;
use allegiance_server::wire::messages_070_112::{
    ActiveTurretUpdate, AsteroidDestroyed, AutoDonate, BoardShip, ChatBuoy, CreateChaff, Eject,
    EndSpoofing, FireExpendable, FireExpendableRequest, FireMissile, IcqChatAck,
    InactiveTurretUpdate, JoinedMission, KillShip, LeaveShip, LoadoutChange, MineDestroyed,
    MissileDestroyed, MissileSpoofed, OrderChange, ProbeDestroyed, ProbesUpdate, SetWingId,
    ShipStatus, SideTechChange, Suicide, TeleportAck, TreasureSets, ViewClusterRequest,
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
    let rows = corpus["ids70_112"]["decode"].as_array().unwrap();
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
        70u16, 75, 76, 77, 78, 80, 82, 83, 84, 85, 86, 87, 89, 90, 92, 93, 94, 95, 96, 99, 100,
        102, 103, 104, 105, 106, 107, 108, 109, 110, 111, 112,
    ]
    .into_iter()
    .map(|id| {
        let bytes = if id == 107 {
            // ICQ_CHAT_ACK has no C# codec; one synthetic header + empty
            // CB_ZTS item (the declared inactive shape).
            vec![13, 0, 107, 0, 12, 0, 1, 0, 0, 0, 0, 0, 0]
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
                70 => {
                    let m = FireMissile::decode(bytes).unwrap();
                    black_box(m.entries().count());
                    black_box(m.encode(&mut out).unwrap());
                }
                75 => {
                    let m = SideTechChange::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                76 => {
                    let m = allegiance_server::wire::messages::SideAttributeChange::decode(bytes)
                        .unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                77 => {
                    let m = Eject::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                78 => {
                    let m = SingleShipUpdate::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                80 => {
                    let m = Suicide::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                82 => {
                    let m = FireExpendableRequest::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                83 => {
                    let m = MissileDestroyed::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                84 => {
                    let m = MineDestroyed::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                85 => {
                    let m = ProbeDestroyed::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                86 => {
                    let m = AsteroidDestroyed::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                87 => {
                    let m = FireExpendable::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                89 => {
                    let m = TreasureSets::decode(bytes).unwrap();
                    black_box(m.sets().count());
                    black_box(m.encode(&mut out).unwrap());
                }
                90 => {
                    let m = ShipStatus::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                92 => {
                    let m = ProbesUpdate::decode(bytes).unwrap();
                    black_box(m.entries().count());
                    black_box(m.encode(&mut out).unwrap());
                }
                93 => {
                    let m = OrderChange::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                94 => {
                    let m = LeaveShip::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                95 => {
                    let m = JoinedMission::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                96 => {
                    let m = LoadoutChange::decode(bytes).unwrap();
                    black_box(m.parts().count());
                    black_box(m.passengers().count());
                    black_box(m.encode(&mut out).unwrap());
                }
                99 => {
                    let m = ActiveTurretUpdate::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                100 => {
                    let m = InactiveTurretUpdate::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                102 => {
                    let m = TeleportAck::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                103 => {
                    let m = BoardShip::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                104 => {
                    let m = ViewClusterRequest::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                105 => {
                    let m = KillShip::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                106 => {
                    let m = SetWingId::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                107 => {
                    let m = IcqChatAck::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                108 => {
                    let m = ChatBuoy::decode(bytes).unwrap();
                    black_box(m.message().map(<[u8]>::len));
                    black_box(m.encode(&mut out).unwrap());
                }
                109 => {
                    let m = CreateChaff::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                110 => {
                    let m = MissileSpoofed::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                111 => {
                    let m = EndSpoofing::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                112 => {
                    let m = AutoDonate::decode(bytes).unwrap();
                    black_box(m.encode(&mut out).unwrap());
                }
                other => unreachable!("{other}"),
            }
        }
    }
    let allocations = ALLOCATIONS.load(Ordering::Relaxed) - baseline;
    assert_eq!(allocations, 0, "decode+encode must not allocate");
}
