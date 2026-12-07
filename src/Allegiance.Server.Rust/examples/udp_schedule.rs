#[path = "../../../tests/Allegiance.Server.Rust.Tests/support/udp_schedule_bench.rs"]
mod bench;
#[path = "../../../tests/Allegiance.Server.Rust.Tests/support/udp_schedule_loopback.rs"]
mod loopback;
#[path = "../../../tests/Allegiance.Server.Rust.Tests/support/udp_schedule_scenario.rs"]
mod scenario;
fn main() {
    let args: Vec<_> = std::env::args().collect();
    if args[1] == "bench" {
        bench::run(args[2].parse().unwrap(), args[3].parse().unwrap());
        return;
    }
    if args[1] == "alloc-control" {
        bench::allocation_control();
        return;
    }
    if args[1] == "listen" {
        loopback::listen();
        return;
    }
    if args[1] == "fallback-listen" {
        loopback::fallback_listen();
        return;
    }
    let script = std::fs::read(&args[1]).unwrap();
    print!(
        "{}",
        String::from_utf8(scenario::bytes(&serde_json::from_slice(&script).unwrap())).unwrap()
    );
}
