//! Offline RS-H35 proof driver; no production backend is enabled.
mod driver;
use driver::{Actor, Command};
use serde_json::{Value, json};
use std::{hint::black_box, io::Write, time::Instant};
fn main() {
    let args: Vec<_> = std::env::args().collect();
    let script: Value = serde_json::from_slice(&std::fs::read(&args[1]).unwrap()).unwrap();
    if args.get(2).is_some_and(|s| s == "bench") {
        let count: usize = args[3].parse().unwrap();
        let iterations: usize = args[4].parse().unwrap();
        let mut fleet: Vec<_> = (0..count)
            .map(|_| Actor::new(&script["ships"][0]))
            .collect();
        let c = script["steps"]
            .as_array()
            .unwrap()
            .iter()
            .map(Command::parse)
            .find(|c| c.mode == 0 && c.stop > c.start)
            .unwrap();
        for k in 0..10000 {
            black_box(fleet[k % count].apply(black_box(c)));
        }
        let mut stderr = std::io::stderr().lock();
        stderr.write_all(b"RS_H35_MOTION_BEGIN\n").unwrap();
        let start = Instant::now();
        for k in 0..iterations {
            black_box(fleet[k % count].apply(black_box(c)));
        }
        if args.get(5).is_some_and(|s| s == "alloc-control") {
            black_box(vec![7_u8; 4096]);
        }
        let elapsed = start.elapsed().as_nanos() as f64;
        stderr.write_all(b"RS_H35_MOTION_END\n").unwrap();
        println!(
            "{}",
            json!({"ships":count,"iterations":iterations,"nsPerStep":elapsed/iterations as f64})
        );
        for (k, a) in fleet.iter().enumerate() {
            print!("{}", a.dump(k, k, "ok"));
        }
    } else {
        print!("{}", driver::trace(&script));
    }
}
