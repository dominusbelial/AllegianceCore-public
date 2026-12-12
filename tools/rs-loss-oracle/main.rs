//! Offline RS-H51 proof driver; no production backend is enabled.
//! Runs the frozen combat-aftermath script through `rules::loss` and prints
//! the canonical trace the C# driver (`tools/rs-loss-oracle/Program.cs`)
//! emits — same rows, same order, no tolerance anywhere.
//!
//! A counting global allocator (item 5, the performance note) backs the
//! RS_LOSS_BENCH=1 allocation receipt; it only ever counts, so the golden
//! trace is byte-identical with or without it.
mod driver;

use std::alloc::{GlobalAlloc, Layout, System};
use std::sync::atomic::{AtomicU64, Ordering};

struct CountingAlloc;
static ALLOCS: AtomicU64 = AtomicU64::new(0);
static BYTES: AtomicU64 = AtomicU64::new(0);

unsafe impl GlobalAlloc for CountingAlloc {
    unsafe fn alloc(&self, layout: Layout) -> *mut u8 {
        ALLOCS.fetch_add(1, Ordering::Relaxed);
        BYTES.fetch_add(layout.size() as u64, Ordering::Relaxed);
        unsafe { System.alloc(layout) }
    }
    unsafe fn dealloc(&self, ptr: *mut u8, layout: Layout) {
        unsafe { System.dealloc(ptr, layout) }
    }
}

#[global_allocator]
static ALLOC: CountingAlloc = CountingAlloc;

/// The running (count, bytes) totals, for the RS_LOSS_BENCH receipt.
pub fn alloc_counts() -> (u64, u64) {
    (
        ALLOCS.load(Ordering::Relaxed),
        BYTES.load(Ordering::Relaxed),
    )
}

fn main() {
    let args: Vec<_> = std::env::args().collect();
    if args.len() < 2 {
        eprintln!("usage: loss_oracle <script.json> [--map <map.igc>...]");
        std::process::exit(1);
    }
    // RS-F10 diagnostic: count a map's clusters/stations through the same
    // MissionMap::load the boot uses, so a scale fixture can name a map with
    // more sectors than the old fixed array allowed.
    if args[1] == "--map" {
        for path in &args[2..] {
            let raw = std::fs::read(path).unwrap();
            let file =
                allegiance_server::data::igc::File::parse(&raw, false).expect("parseable map");
            let map = allegiance_server::data::catalog::MissionMap::load(&file).expect("map loads");
            println!(
                "{} clusters={} stations={} asteroids={}",
                path,
                map.clusters.len(),
                map.stations.len(),
                map.asteroids.len()
            );
        }
        return;
    }
    let script = std::fs::read(&args[1]).unwrap();
    let value: serde_json::Value = serde_json::from_slice(&script).unwrap();
    let trace = driver::run(&value);
    std::io::Write::write_all(&mut std::io::stdout().lock(), trace.as_bytes()).unwrap();
}
