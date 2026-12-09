//! Offline RS-H57 proof driver. Replays a frozen reconnect/departure script
//! through `session::join` (seating / fresh-logon fallback) and
//! `session::resume` (grace leases, rejoin, expiry, rotation drop, voluntary
//! departure) and prints the canonical trace the C# driver
//! (`tools/rs-resume-oracle/Diff.cs`) emits — same rows, same order, no
//! tolerance anywhere.

mod driver;

fn main() {
    let args: Vec<_> = std::env::args().collect();
    if args.len() < 2 {
        eprintln!("usage: resume_oracle <script.json>");
        std::process::exit(1);
    }
    let script = std::fs::read_to_string(&args[1]).expect("script readable");
    let value: serde_json::Value = serde_json::from_str(&script).expect("script is JSON");
    match driver::run(&value, &args[1]) {
        Ok(trace) => {
            std::io::Write::write_all(&mut std::io::stdout().lock(), trace.as_bytes())
                .expect("stdout writable");
        }
        Err(error) => {
            eprintln!("resume oracle: {error}");
            std::process::exit(1);
        }
    }
}
