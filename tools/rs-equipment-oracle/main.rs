//! Offline RS-H40 proof driver; no production backend is enabled.
mod driver;
use serde_json::{Value, json};
use std::{hint::black_box, io::Write, time::Instant};

fn main() {
    let args: Vec<_> = std::env::args().collect();
    if args.len() == 3 && args[2] == "slots" {
        print!("{}", driver::slots(&args[1]));
        return;
    }
    let script: Value = serde_json::from_slice(&std::fs::read(&args[1]).unwrap()).unwrap();
    if args.get(2).is_some_and(|s| s == "bench") {
        let count: usize = args[3].parse().unwrap();
        let iterations: usize = args[4].parse().unwrap();
        // One fully-loaded ship per slot; the measured loop runs the real
        // stage-order tick (equipment legs + H35 motion) per ship.
        let mut fleet: Vec<_> = (0..count).map(|_| driver::World::new(&script)).collect();
        let command = script["steps"]
            .as_array()
            .unwrap()
            .iter()
            .map(driver::Command::parse)
            .find(|c| matches!(c.mode, driver::Mode::Tick(_) | driver::Mode::BenchTick))
            .unwrap();
        for k in 0..10000 {
            black_box(fleet[k % count].apply(command.clone()));
        }
        let mut stderr = std::io::stderr().lock();
        stderr.write_all(b"RS_H40_EQUIPMENT_BEGIN\n").unwrap();
        let start = Instant::now();
        for k in 0..iterations {
            black_box(fleet[k % count].apply(command.clone()));
        }
        if args.get(5).is_some_and(|s| s == "alloc-control") {
            black_box(vec![7_u8; 4096]);
        }
        let elapsed = start.elapsed().as_nanos() as f64;
        stderr.write_all(b"RS_H40_EQUIPMENT_END\n").unwrap();
        println!(
            "{}",
            json!({"ships":count,"iterations":iterations,"nsPerStep":elapsed/iterations as f64})
        );
        for (k, w) in fleet.iter().enumerate() {
            print!("{}", w.dump_row(k, k, 0, "ok"));
        }
    } else {
        print!("{}", driver::trace(&script));
    }
}
