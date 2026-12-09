#![forbid(unsafe_code)]
#[path = "bench.rs"]
mod bench;
#[path = "support.rs"]
mod support;
fn main() {
    let args: Vec<_> = std::env::args().collect();
    let root: serde_json::Value =
        serde_json::from_slice(&std::fs::read(&args[1]).unwrap()).unwrap();
    if args.get(2).is_some_and(|s| s == "bench") {
        print!(
            "{}",
            bench::run(&root, args[3].parse().unwrap(), args[4].parse().unwrap())
        );
        return;
    }
    print!("{}", support::run(&root));
}
