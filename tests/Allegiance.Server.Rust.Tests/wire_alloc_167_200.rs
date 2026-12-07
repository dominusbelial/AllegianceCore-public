//! RS-H15 allocation proof: decode and encode of every ids 167–200 family take
//! zero heap allocations (the borrow-on-decode declarations of
//! `messages_167_200.rs`, the RS-H09 `compact` composite for HEAVY_SHIPS_UPDATE
//! (176) and the `encode_raw` replay paths). The counting allocator is
//! test-only scaffolding in this integration-test crate; the production crate
//! keeps `#![forbid(unsafe_code)]`. The test binary holds a single test so no
//! sibling test can allocate while it measures.

use allegiance_server::wire::messages_167_200::{
    AsteroidDrained, AsteroidMined, AsteroidsUpdate, Bandwidth, BoardNack, BuildingEffectDestroyed,
    ChangeAlliance, ChangeAlliances, ClusterInfo, CreateBuckets, HighlightCluster,
    LightShipsUpdate, PingData, Promote, PromoteRequest, ReqPingData, RipcordAborted,
    RipcordActivate, RipcordDenied, RipcordRequest, ShipReset, ViewCluster, WarpBomb,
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

/// One typical frame per coded id, from the oracle sheet; the two inactive ids
/// (no C# codec) get one synthetic header-shaped frame each, exactly as
/// RS-H14's MUTE/SET_TEAM_INVESTOR/THREAT did.
fn typical(id: u16) -> Vec<u8> {
    if matches!(id, 180 | 193) {
        let (fmid, extra): (u16, &[u8]) = match id {
            180 => (180, &[1u8, 0, 2, 0]), // ASTEROID_DRAINED: cluster 1, asteroid 2
            _ => (193, &[]),               // BANDWIDTH: header shape only (commented out in native)
        };
        let mut frame = vec![0u8; 4 + extra.len()];
        frame[0..2].copy_from_slice(&((4 + extra.len()) as u16).to_le_bytes());
        frame[2..4].copy_from_slice(&fmid.to_le_bytes());
        frame[4..].copy_from_slice(extra);
        return frame;
    }
    let corpus = corpus();
    let rows = corpus["ids167_200"]["decode"].as_array().unwrap();
    let row = rows
        .iter()
        .find(|r| {
            r["id"].as_u64().unwrap() as u16 == id
                && r["case"].as_str().unwrap().ends_with("-typical")
        })
        .unwrap();
    unhex(row["hex"].as_str().unwrap())
}

/// The coded ids with a C# codec (the sheet's 24 message rows).
const CODED_IDS: &[u16] = &[
    175, 176, 177, 178, 179, 181, 182, 183, 184, 185, 186, 187, 188, 189, 190, 191, 192, 194, 195,
    196, 197, 198, 199, 200,
];

#[test]
fn every_family_decode_and_encode_takes_zero_allocations() {
    // Sensitise the counter first: a plain Vec must be counted.
    let before = ALLOCATIONS.load(Ordering::Relaxed);
    let probe: Vec<u8> = vec![0u8; 64];
    assert!(probe.len() == 64);
    drop(probe);
    assert!(
        ALLOCATIONS.load(Ordering::Relaxed) > before,
        "the counting allocator must count a plain Vec"
    );

    // Pre-build everything the measured loops need (the HEAVY_SHIPS_UPDATE
    // record collection and every encode buffer are built here, outside the
    // loops — the C# encoders allocate their result, the Rust ones do not).
    let mut buffers: Vec<Vec<u8>> = Vec::new();
    let all_ids: Vec<u16> = CODED_IDS
        .iter()
        .chain([180u16, 193].iter())
        .copied()
        .collect();
    let frames: Vec<Vec<u8>> = all_ids.iter().map(|&id| typical(id)).collect();
    buffers.extend(frames.iter().map(|f| vec![0u8; f.len() + 1024]));

    // The 176 composite needs its record views collected once up front.
    let heavy_index = CODED_IDS.iter().position(|&id| id == 176).unwrap();
    let heavy_decoded =
        allegiance_server::wire::compact::HeavyShipsUpdate::decode(&frames[heavy_index]).unwrap();
    let heavy_header = allegiance_server::wire::compact::HeavyShipsUpdateHeader::new(
        heavy_decoded.time_reference,
        heavy_decoded.position_reference,
        heavy_decoded.bp_target_hull,
        heavy_decoded.bp_target_shield,
        heavy_decoded.fractions,
    );
    let heavy_turrets: Vec<allegiance_server::wire::compact::TurretUpdateRecord> =
        heavy_decoded.turrets().collect();
    let heavy_entries: Vec<allegiance_server::wire::compact::HeavyShipUpdateRecord> =
        heavy_decoded.entries().collect();

    // The two inactive families' synthetic encode values.
    let drained = AsteroidDrained {
        cluster_id: 1,
        asteroid_id: 2,
    };
    let bandwidth = Bandwidth {};

    let baseline = ALLOCATIONS.load(Ordering::Relaxed);
    for _ in 0..1_000 {
        for (index, frame) in frames.iter().enumerate() {
            let id = all_ids[index];
            let out = &mut buffers[index];
            match id {
                175 => {
                    black_box(LightShipsUpdate::decode(frame).unwrap());
                    let m = LightShipsUpdate::decode(frame).unwrap();
                    black_box(m.encode(black_box(out)).unwrap());
                }
                176 => {
                    black_box(
                        allegiance_server::wire::compact::HeavyShipsUpdate::decode(frame).unwrap(),
                    );
                    black_box(
                        allegiance_server::wire::compact::encode_heavy_ships_update(
                            &heavy_header,
                            &heavy_turrets,
                            &heavy_entries,
                            black_box(out),
                        )
                        .unwrap(),
                    );
                }
                177 => {
                    black_box(ViewCluster::decode(frame).unwrap());
                    let m = ViewCluster::decode(frame).unwrap();
                    black_box(m.encode(black_box(out)).unwrap());
                }
                178 => {
                    black_box(BoardNack::decode(frame).unwrap());
                    let m = BoardNack::decode(frame).unwrap();
                    black_box(m.encode(black_box(out)).unwrap());
                }
                179 => {
                    black_box(AsteroidsUpdate::decode(frame).unwrap());
                    let m = AsteroidsUpdate::decode(frame).unwrap();
                    black_box(m.encode(black_box(out)).unwrap());
                }
                180 => {
                    black_box(AsteroidDrained::decode(frame).unwrap());
                    black_box(drained.encode(black_box(out)).unwrap());
                }
                181 => {
                    black_box(BuildingEffectDestroyed::decode(frame).unwrap());
                    let m = BuildingEffectDestroyed::decode(frame).unwrap();
                    black_box(m.encode(black_box(out)).unwrap());
                }
                182 => {
                    black_box(
                        allegiance_server::wire::messages_167_200::RequestMoney::decode(frame)
                            .unwrap(),
                    );
                    let m = allegiance_server::wire::messages_167_200::RequestMoney::decode(frame)
                        .unwrap();
                    black_box(m.encode(black_box(out)).unwrap());
                }
                183 => {
                    black_box(ShipReset::decode(frame).unwrap());
                    let m = ShipReset::decode(frame).unwrap();
                    black_box(m.encode(black_box(out)).unwrap());
                }
                184 => {
                    black_box(RipcordRequest::decode(frame).unwrap());
                    let m = RipcordRequest::decode(frame).unwrap();
                    black_box(m.encode(black_box(out)).unwrap());
                }
                185 => {
                    black_box(RipcordActivate::decode(frame).unwrap());
                    let m = RipcordActivate::decode(frame).unwrap();
                    black_box(m.encode(black_box(out)).unwrap());
                }
                186 => {
                    black_box(RipcordDenied::decode(frame).unwrap());
                    let m = RipcordDenied::decode(frame).unwrap();
                    black_box(m.encode(black_box(out)).unwrap());
                }
                187 => {
                    black_box(RipcordAborted::decode(frame).unwrap());
                    let m = RipcordAborted::decode(frame).unwrap();
                    black_box(m.encode(black_box(out)).unwrap());
                }
                188 => {
                    black_box(WarpBomb::decode(frame).unwrap());
                    let m = WarpBomb::decode(frame).unwrap();
                    black_box(m.encode(black_box(out)).unwrap());
                }
                189 => {
                    black_box(Promote::decode(frame).unwrap());
                    let m = Promote::decode(frame).unwrap();
                    black_box(m.encode(black_box(out)).unwrap());
                }
                190 => {
                    black_box(PromoteRequest::decode(frame).unwrap());
                    let m = PromoteRequest::decode(frame).unwrap();
                    black_box(m.encode(black_box(out)).unwrap());
                }
                191 => {
                    black_box(CreateBuckets::decode(frame).unwrap());
                    let m = CreateBuckets::decode(frame).unwrap();
                    black_box(m.encode(black_box(out)).unwrap());
                }
                192 => {
                    black_box(
                        allegiance_server::wire::messages_167_200::RelaunchShip::decode(frame)
                            .unwrap(),
                    );
                    let m = allegiance_server::wire::messages_167_200::RelaunchShip::decode(frame)
                        .unwrap();
                    black_box(m.encode_raw(black_box(out)).unwrap());
                }
                193 => {
                    black_box(Bandwidth::decode(frame).unwrap());
                    black_box(bandwidth.encode(black_box(out)).unwrap());
                }
                194 => {
                    black_box(PingData::decode(frame).unwrap());
                    let m = PingData::decode(frame).unwrap();
                    black_box(m.encode(black_box(out)).unwrap());
                }
                195 => {
                    black_box(ReqPingData::decode(frame).unwrap());
                    let m = ReqPingData::decode(frame).unwrap();
                    black_box(m.encode(black_box(out)).unwrap());
                }
                196 => {
                    black_box(ChangeAlliance::decode(frame).unwrap());
                    let m = ChangeAlliance::decode(frame).unwrap();
                    black_box(m.encode(black_box(out)).unwrap());
                }
                197 => {
                    black_box(ChangeAlliances::decode(frame).unwrap());
                    let m = ChangeAlliances::decode(frame).unwrap();
                    black_box(m.encode(black_box(out)).unwrap());
                }
                198 => {
                    black_box(AsteroidMined::decode(frame).unwrap());
                    let m = AsteroidMined::decode(frame).unwrap();
                    black_box(m.encode(black_box(out)).unwrap());
                }
                199 => {
                    black_box(HighlightCluster::decode(frame).unwrap());
                    let m = HighlightCluster::decode(frame).unwrap();
                    black_box(m.encode(black_box(out)).unwrap());
                }
                200 => {
                    black_box(ClusterInfo::decode(frame).unwrap());
                    let m = ClusterInfo::decode(frame).unwrap();
                    black_box(m.encode(black_box(out)).unwrap());
                }
                _ => unreachable!(),
            }
        }
    }
    let allocations = ALLOCATIONS.load(Ordering::Relaxed) - baseline;
    assert_eq!(
        allocations, 0,
        "decode+encode of every ids 167–200 family must allocate nothing"
    );
}
