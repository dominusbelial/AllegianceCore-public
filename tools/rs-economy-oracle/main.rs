//! Offline RS-H48 proof driver; no production backend is enabled.
//! Runs the frozen economy script through `rules::economy` and prints the
//! canonical trace the C# driver (`tools/rs-economy-oracle/Program.cs`)
//! emits — same rows, same order, no tolerance anywhere.
mod driver;

fn main() {
    let args: Vec<_> = std::env::args().collect();
    if args.len() < 2 {
        eprintln!("usage: economy_oracle <script.json>");
        std::process::exit(1);
    }
    let script = std::fs::read(&args[1]).unwrap();
    let value: serde_json::Value = serde_json::from_slice(&script).unwrap();
    if args.len() == 4 && args[3] == "bench" {
        let iterations: usize = args[2].parse().unwrap();
        let mut engine = driver::build(&value);
        engine.initial_payday(0.0);
        engine.player_mut(0).unwrap().wallet = 100000;
        engine.bucket_donate(0, 2, 72000);
        driver::bench(&mut engine, iterations);
        return;
    }
    let trace = driver::run(&value);
    std::io::Write::write_all(&mut std::io::stdout().lock(), trace.as_bytes()).unwrap();
}
