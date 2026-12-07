mod driver;
use serde_json::{Value, json};
use std::{hint::black_box, time::Instant};
fn main() {
    let args: Vec<_> = std::env::args().collect();
    let script: Value = serde_json::from_slice(&std::fs::read(&args[1]).unwrap()).unwrap();
    if args.get(2).is_some_and(|v| v == "bench") {
        let iterations: usize = args[3].parse().unwrap();
        let mut h = driver::Harness::new(&script);
        h.disable_tracing();
        // Parse the script once, outside warmup and the measured stage loop.
        let time = |name: &str| {
            f64::from_bits(
                u64::from_str_radix(script["ticks"][0][name].as_str().unwrap(), 16).unwrap(),
            )
        };
        let (period, cost, wall) = (time("dt"), time("cost"), time("wall"));
        for _ in 0..1000 {
            h.benchmark_step(period, cost, wall);
        }
        eprintln!("RS_H36_STAGE_BEGIN");
        let start = Instant::now();
        for _ in 0..iterations {
            h.benchmark_step(black_box(period), black_box(cost), black_box(wall));
        }
        if args.get(4).is_some_and(|v| v == "alloc-control") {
            black_box(vec![7_u8; 4096]);
        }
        let ns = start.elapsed().as_nanos() as f64 / iterations as f64;
        eprintln!("RS_H36_STAGE_END");
        println!(
            "{}",
            json!({"sectors":h.mission.sectors.len(),"ships":h.recorder.handles.len(),"iterations":iterations,"nsPerTick":ns})
        );
    } else {
        print!("{}", driver::trace(&script));
    }
}
