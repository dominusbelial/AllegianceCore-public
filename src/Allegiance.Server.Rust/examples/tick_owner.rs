//! Offline H24 equality and benchmark entry point. No server backend.
#[path = "../../../tests/Allegiance.Server.Rust.Tests/support/tick_owner_scenario.rs"]
mod scenario;
use allegiance_server::data::canonical;
use std::{
    fs,
    io::{self, Write},
    path::Path,
};
fn main() {
    let args: Vec<_> = std::env::args().collect();
    let path = Path::new(&args[1]);
    let script = serde_json::from_slice(&fs::read(path).expect("script")).expect("JSON script");
    if args.get(2).map(String::as_str) == Some("bench") {
        scenario::bench(
            path.parent().unwrap(),
            &script,
            args[3].parse().unwrap(),
            args[4].parse().unwrap(),
        );
    } else {
        io::stdout()
            .write_all(&canonical::bytes(&scenario::run(
                &script,
                path.parent().unwrap(),
            )))
            .unwrap();
    }
}
