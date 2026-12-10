//! RS-H59 offline strategy oracle driver (Rust arm). No production backend is
//! enabled. `run` consumes the frozen tape and prints the canonical rows the
//! C# driver (`tools/rs-strategy-oracle/Program.cs`) emits; `selftest` is the
//! development probe used while porting.
mod driver;

use serde_json::Value;

fn main() {
    let args: Vec<_> = std::env::args().collect();
    if args.len() < 2 {
        eprintln!("usage: strategy_oracle selftest | strategy_oracle <tape.json>");
        std::process::exit(1);
    }
    let art =
        std::env::var("ALLEGIANCE_ARTWORK_PATH").unwrap_or_else(|_| "/srv/corpus/Artwork".into());
    let core = load(&art);
    if args[1] == "selftest" {
        driver::selftest(&core);
        return;
    }
    let tape: Value = serde_json::from_slice(&std::fs::read(&args[1]).unwrap()).unwrap();
    let trace = driver::run(&core, &tape);
    std::io::Write::write_all(&mut std::io::stdout().lock(), trace.as_bytes()).unwrap();
}

pub fn load(art: &str) -> allegiance_server::data::catalog::StaticCore {
    allegiance_server::rules::rotation::world::load_core(
        &std::path::Path::new(art).join("PCore001.igc"),
    )
    .expect("artwork core")
}
