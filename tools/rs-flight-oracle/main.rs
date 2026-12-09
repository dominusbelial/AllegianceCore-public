#![forbid(unsafe_code)]
#![allow(dead_code)]
mod bench;
mod chain;
#[path = "../rs-dock-oracle/driver.rs"]
mod driver;
#[path = "../rs-jobs-econ-oracle/econ.rs"]
mod econ;
mod flight;
#[path = "../rs-orders-oracle/orders.rs"]
mod orders;
#[path = "../rs-orders-oracle/pure.rs"]
mod pure;
#[path = "../rs-transit-oracle/transit.rs"]
mod transit;
fn main() {
    let args: Vec<_> = std::env::args().collect();
    let root: serde_json::Value =
        serde_json::from_slice(&std::fs::read(&args[1]).unwrap()).unwrap();
    if args.get(2).is_some_and(|s| s == "production-alloc") {
        bench::production(
            &root,
            &args[3],
            args[4].parse().unwrap(),
            args.get(5).is_some_and(|s| s == "allocation-control"),
        );
        return;
    }
    if args.get(2).is_some_and(|s| s == "bench") {
        bench::run(
            &root,
            args[3].parse().unwrap(),
            args[4].parse().unwrap(),
            args.get(5).is_some_and(|s| s == "allocation-control"),
        );
        return;
    }
    print!("{}", flight::run(&root));
}
