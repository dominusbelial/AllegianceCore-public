//! Offline RS-H47 proof driver; no production backend is enabled.
mod driver;
use serde_json::{Value, json};
use std::{hint::black_box, io::Write, time::Instant};

fn main() {
    let args: Vec<_> = std::env::args().collect();
    let script: Value = serde_json::from_slice(&std::fs::read(&args[1]).unwrap()).unwrap();
    if args.get(2).is_some_and(|s| s == "bench") {
        let iterations: usize = args[3].parse().unwrap();
        // One scripted world; the measured loop runs the treasure tick
        // (analytical drift + expiry leg) and the sector pickup resolve.
        let mut world = driver::World::new(&script);
        // Warmup outside the window: buffers reach steady capacity.
        for k in 0..64 {
            black_box(world.bench_tick(1000.0 + (k as f64) * 0.05));
        }
        let mut stderr = std::io::stderr().lock();
        stderr.write_all(b"RS_H47_TREASURE_BEGIN\n").unwrap();
        let start = Instant::now();
        for k in 0..iterations {
            black_box(world.bench_tick(1064.0 + (k as f64) * 0.05));
        }
        if args.get(4).is_some_and(|s| s == "alloc-control") {
            black_box(vec![7_u8; 4096]);
        }
        let elapsed = start.elapsed().as_nanos() as f64;
        stderr.write_all(b"RS_H47_TREASURE_END\n").unwrap();
        println!(
            "{}",
            json!({"iterations": iterations, "nsPerStep": elapsed / iterations as f64})
        );
        return;
    }
    print!("{}", driver::trace(&script));
}
