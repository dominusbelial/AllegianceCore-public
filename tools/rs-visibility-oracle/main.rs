//! Offline RS-H50 proof driver; no production backend is enabled.
mod driver;
use serde_json::Value;

fn main() {
    let args: Vec<String> = std::env::args().collect();
    if args.len() == 3 && args[1] == "catalog" {
        // Private-corpus class table -> the port's VisibilityMath rows.
        print!("{}", driver::catalog(&args[2]));
        return;
    }
    let script: Value = serde_json::from_slice(&std::fs::read(&args[1]).unwrap()).unwrap();
    if args.get(2).is_some_and(|s| s == "bench") {
        let iterations: usize = args[3].parse().unwrap();
        println!("{}", driver::bench(&script, iterations));
        return;
    }
    print!("{}", driver::trace(&script));
}
