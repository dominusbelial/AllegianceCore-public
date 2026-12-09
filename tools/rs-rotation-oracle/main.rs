//! Offline RS-H52B proof driver; no production backend is enabled. Runs the
//! frozen restart/rotation script through `rules::rotation` and prints the
//! canonical trace the C# driver (`tools/rs-rotation-oracle/Program.cs` +
//! `Diff.cs`) emits — same rows, same order, no tolerance anywhere.
//!
//! The script's `initial` block is the C#-measured boot state; the driver
//! re-derives the boot world through the same population path and fails closed
//! if the frozen facts disagree.

mod driver;

fn main() {
    let args: Vec<_> = std::env::args().collect();
    if args.len() < 2 {
        eprintln!("usage: rotation_oracle <script.json>");
        std::process::exit(1);
    }
    let script = std::fs::read(&args[1]).expect("script readable");
    let value: serde_json::Value = serde_json::from_slice(&script).expect("script is JSON");
    match driver::run(&value) {
        Ok(trace) => {
            std::io::Write::write_all(&mut std::io::stdout().lock(), trace.as_bytes())
                .expect("stdout writable");
        }
        Err(e) => {
            // A config-validation refusal is a compared result, not a crash.
            let expect_error = serde_json::from_slice::<serde_json::Value>(&script)
                .ok()
                .and_then(|v| v.get("expectError").and_then(|b| b.as_bool()))
                == Some(true);
            if expect_error {
                let out = serde_json::json!({"error": e});
                println!("{}", serde_json::to_string(&out).unwrap_or_default());
                return;
            }
            eprintln!("rotation oracle: {e}");
            std::process::exit(1);
        }
    }
}
