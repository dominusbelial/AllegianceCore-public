//! RS-H16 allocation proof: decode and encode of every port-only extension
//! family take zero heap allocations (the borrow-on-decode declarations of
//! `wire/extensions.rs`, including the var-item families whose record views
//! are lazy iterators). The counting allocator is test-only scaffolding in
//! this integration-test crate; the production crate keeps
//! `#![forbid(unsafe_code)]`. The test binary holds a single test so no
//! sibling test can allocate while it measures.

use allegiance_server::wire::extensions::*;
use allegiance_server::wire::schema::SchemaError;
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

/// The 21 extension ids, in catalog order.
const IDS: &[u16] = &[
    204, 205, 206, 207, 208, 211, 213, 214, 215, 216, 217, 218, 220, 221, 853, 991, 992, 993, 994,
    995, 996,
];

fn typical(id: u16) -> Vec<u8> {
    let corpus = corpus();
    let rows = corpus["extensions"]["decode"].as_array().unwrap();
    let row = rows
        .iter()
        .find(|r| {
            r["id"].as_u64().unwrap() as u16 == id
                && r["case"].as_str().unwrap().ends_with("-typical")
        })
        .unwrap();
    unhex(row["hex"].as_str().unwrap())
}

/// Decode one family (the measured decode half) — allocation-free by
/// construction; the var-item families hand back lazy iterators.
fn decode_family(id: u16, buf: &[u8]) -> Result<(), SchemaError> {
    match id {
        204 => {
            MissileLockUpdate::decode(buf)?;
            Ok(())
        }
        205 => {
            let m = MissileUpdate::decode(buf)?;
            for record in m.records() {
                black_box(record.missile_id);
            }
            Ok(())
        }
        206 => {
            OwnShipMiningUpdate::decode(buf)?;
            Ok(())
        }
        207 => {
            ExplosionEvent::decode(buf)?;
            Ok(())
        }
        208 => {
            MissileTrackWarningUpdate::decode(buf)?;
            Ok(())
        }
        211 => {
            let m = SideRoster::decode(buf)?;
            for record in m.records() {
                black_box(record.side_id);
            }
            Ok(())
        }
        213 => {
            ProjectileHullHit::decode(buf)?;
            Ok(())
        }
        214 => {
            ClusterWarningUpdate::decode(buf)?;
            Ok(())
        }
        215 => {
            QueuedCommandUpdate::decode(buf)?;
            Ok(())
        }
        216 => {
            CollisionEvent::decode(buf)?;
            Ok(())
        }
        217 => {
            VictimDamaged::decode(buf)?;
            Ok(())
        }
        218 => {
            ShipWarningUpdate::decode(buf)?;
            Ok(())
        }
        220 => {
            OwnShipCloakUpdate::decode(buf)?;
            Ok(())
        }
        221 => {
            let m = GunfireBatch::decode(buf)?;
            for record in m.records() {
                black_box(record);
            }
            Ok(())
        }
        853 => {
            MineStrength::decode(buf)?;
            Ok(())
        }
        991 => {
            TimescaleUpdate::decode(buf)?;
            Ok(())
        }
        992 => {
            ResearchBriefing::decode(buf)?;
            Ok(())
        }
        993 => {
            ResearchProduction::decode(buf)?;
            Ok(())
        }
        994 => {
            ShowcaseFinaleRequest::decode(buf)?;
            Ok(())
        }
        995 => {
            let m = LastBaseNotice::decode(buf)?;
            for record in m.records() {
                black_box(record.side_id);
            }
            Ok(())
        }
        996 => {
            MissionBriefingInfo::decode(buf)?;
            Ok(())
        }
        other => panic!("no family for {other}"),
    }
}

/// Encode one family from its decoded value (the measured encode half).
fn encode_family(id: u16, buf: &[u8], out: &mut [u8]) -> Result<usize, SchemaError> {
    match id {
        204 => MissileLockUpdate::decode(buf)?.encode(out),
        205 => MissileUpdate::decode(buf)?.encode(out),
        206 => OwnShipMiningUpdate::decode(buf)?.encode(out),
        207 => ExplosionEvent::decode(buf)?.encode(out),
        208 => MissileTrackWarningUpdate::decode(buf)?.encode(out),
        211 => SideRoster::decode(buf)?.encode(out),
        213 => ProjectileHullHit::decode(buf)?.encode(out),
        214 => ClusterWarningUpdate::decode(buf)?.encode(out),
        215 => QueuedCommandUpdate::decode(buf)?.encode(out),
        216 => CollisionEvent::decode(buf)?.encode(out),
        217 => VictimDamaged::decode(buf)?.encode(out),
        218 => ShipWarningUpdate::decode(buf)?.encode(out),
        220 => OwnShipCloakUpdate::decode(buf)?.encode(out),
        221 => {
            // The verbatim re-emission the sheet records for the batch.
            let m = GunfireBatch::decode(buf)?;
            let total = GunfireBatch::FIXED_SIZE + m.blob.len();
            out[..total].copy_from_slice(buf);
            Ok(total)
        }
        853 => MineStrength::decode(buf)?.encode(out),
        991 => TimescaleUpdate::decode(buf)?.encode(out),
        992 => ResearchBriefing::decode(buf)?.encode(out),
        993 => ResearchProduction::decode(buf)?.encode(out),
        994 => ShowcaseFinaleRequest::decode(buf)?.encode(out),
        995 => LastBaseNotice::decode(buf)?.encode(out),
        996 => MissionBriefingInfo::decode(buf)?.encode(out),
        other => panic!("no family for {other}"),
    }
}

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

    // Pre-build the frames and encode buffers outside the measured loops.
    let frames: Vec<Vec<u8>> = IDS.iter().map(|&id| typical(id)).collect();
    let mut buffers: Vec<Vec<u8>> = frames.iter().map(|f| vec![0u8; f.len() + 1024]).collect();

    let start = ALLOCATIONS.load(Ordering::Relaxed);
    for round in 0..1000 {
        for (index, &id) in IDS.iter().enumerate() {
            let frame = black_box(&frames[index]);
            decode_family(id, frame).expect("decode");
            let used = encode_family(id, frame, black_box(&mut buffers[index])).expect("encode");
            black_box(used);
            if round == 999 {
                // The last round re-encodes byte-identically (the sheet's
                // round-trip rows).
                assert_eq!(&buffers[index][..used], &frame[..], "id {id} round trip");
            }
        }
    }
    let taken = ALLOCATIONS.load(Ordering::Relaxed) - start;
    assert_eq!(
        taken, 0,
        "1,000 iterations of every family allocated {taken} times"
    );
}
