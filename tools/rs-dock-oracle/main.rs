#![forbid(unsafe_code)]
mod bench;
mod chain;
mod driver;
fn main() {
    let args: Vec<_> = std::env::args().collect();
    let root: serde_json::Value =
        serde_json::from_slice(&std::fs::read(&args[1]).unwrap()).unwrap();
    if args.get(2).is_some_and(|s| s == "bench") {
        bench::run(&root, args[4].parse().unwrap(), args.get(5).is_some());
        return;
    }
    let result = if root["chain"].as_bool().unwrap_or(false) {
        chain::run(&root)
    } else {
        driver::run(&root)
    };
    print!("{result}");
}
