#[path = "../../../tests/Allegiance.Server.Rust.Tests/support/udp_scenario.rs"]
mod udp_scenario;
fn main() {
    let args: Vec<_> = std::env::args().collect();
    if args[1] == "listen" {
        loopback::listen();
        return;
    }
    if args[1] == "alloc-control" {
        bench::allocation_control();
        return;
    }
    if args[1] == "bench" {
        bench::run(args[2].parse().unwrap(), &args[3]);
        return;
    }
    let input = std::fs::read(&args[1]).unwrap();
    let result = udp_scenario::scenario(&serde_json::from_slice(&input).unwrap());
    print!(
        "{}",
        String::from_utf8(allegiance_server::data::canonical::bytes(&result)).unwrap()
    );
}
#[path = "../../../tests/Allegiance.Server.Rust.Tests/support/udp_bench.rs"]
mod bench;
#[path = "../../../tests/Allegiance.Server.Rust.Tests/support/udp_loopback.rs"]
mod loopback;
