#![forbid(unsafe_code)]
mod bench;
mod chain;
#[path = "../rs-dock-oracle/driver.rs"]
mod driver;
mod transit;
fn main() {
    let args: Vec<_> = std::env::args().collect();
    let root: serde_json::Value =
        serde_json::from_slice(&std::fs::read(&args[1]).unwrap()).unwrap();
    if args.get(2).is_some_and(|s| s == "bench") {
        bench::run(&root, args[3].parse().unwrap(), args[4].parse().unwrap());
        return;
    }
    let out = if root["chain"].as_bool().unwrap_or(false) {
        chain::run(&root)
    } else {
        transit::run(&root)
    };
    print!("{out}");
}
