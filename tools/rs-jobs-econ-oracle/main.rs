#![forbid(unsafe_code)]
mod bench;
mod chain;
#[path = "../rs-dock-oracle/driver.rs"]
mod driver;
mod econ;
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
    if args.get(2).is_some_and(|s| s == "bench") {
        bench::run(
            &root,
            args[3].parse().unwrap(),
            args[4].parse().unwrap(),
            args.get(5).is_some_and(|s| s == "allocation-control"),
        );
        return;
    }
    let out = if root["chain"].as_bool().unwrap_or(false) && root["econ"].is_object() {
        chain::run(&root)
    } else if root["econ"].is_object() {
        econ::run(&root)
    } else if root["pure"].as_bool().unwrap_or(false) {
        pure::run(&root)
    } else if root["orders"].as_bool().unwrap_or(false) {
        orders::run(&root)
    } else if root["chain"].as_bool().unwrap_or(false) {
        chain::run(&root)
    } else {
        transit::run(&root)
    };
    print!("{out}");
}
