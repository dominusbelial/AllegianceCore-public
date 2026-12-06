#[path = "../../../tests/Allegiance.Server.Rust.Tests/support/output_bench.rs"]
mod benchmark;
#[path = "../../../tests/Allegiance.Server.Rust.Tests/support/output_bot.rs"]
mod bot;
#[path = "../../../tests/Allegiance.Server.Rust.Tests/support/output_scenario.rs"]
mod scenario;
fn main() {
    let args: Vec<_> = std::env::args().collect();
    if args[1] == "bench" {
        benchmark::bench(&args);
        return;
    }
    if args[1] == "alloc-control" {
        benchmark::control();
        return;
    }
    if args[1] == "listen" {
        bot::listen(&args);
        return;
    }
    let root: serde_json::Value =
        serde_json::from_slice(&std::fs::read(&args[1]).unwrap()).unwrap();
    println!(
        "{}",
        serde_json::to_string_pretty(&scenario::run(&root, args.iter().any(|a| a == "--real")))
            .unwrap()
    );
}
