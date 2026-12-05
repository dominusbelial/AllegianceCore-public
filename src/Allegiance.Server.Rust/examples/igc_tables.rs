#![forbid(unsafe_code)]
//! Offline H18 dump and measured load loop; never starts a server backend.
use allegiance_server::data::{canonical, core_parts::CoreParts, igc::File};
use std::{hint::black_box, io::Write, time::Instant};

fn run() -> Result<(), Box<dyn std::error::Error>> {
    let args: Vec<String> = std::env::args().skip(1).collect();
    if args.len() < 2 {
        return Err(
            "usage: igc_tables dump FILE [--encrypted] | bench FILE ITERATIONS [--parse]".into(),
        );
    }
    let raw = std::fs::read(&args[1])?;
    let encrypted = args.iter().any(|s| s == "--encrypted");
    let file = File::parse(&raw, encrypted)?;
    match args[0].as_str() {
        "dump" => {
            let core = CoreParts::load(&file)?;
            let locator = std::path::Path::new(&args[1])
                .file_name()
                .ok_or("missing filename")?
                .to_str()
                .ok_or("non-UTF8 filename")?;
            let value = serde_json::json!({
                "schema": "rs-decoded-tables/1",
                "canonical": "JSON indented two spaces, sorted property names, LF, f32/f64 lowercase raw-bit hex objects; original row order; final LF",
                "inputs": [core.dump_input(&file,&raw,locator,encrypted)],
            });
            std::io::stdout()
                .lock()
                .write_all(&canonical::bytes(&value))?;
        }
        "bench" => {
            let count: usize = args.get(2).ok_or("missing iteration count")?.parse()?;
            let parse = args.iter().any(|s| s == "--parse");
            let load = || -> Result<(), Box<dyn std::error::Error>> {
                if parse {
                    let f = File::parse(black_box(&raw), encrypted)?;
                    black_box(CoreParts::load(&f)?);
                } else {
                    black_box(CoreParts::load(black_box(&file))?);
                }
                Ok(())
            };
            for _ in 0..100 {
                load()?;
            }
            let start = Instant::now();
            for _ in 0..count {
                load()?;
            }
            let ns = start.elapsed().as_nanos();
            println!(
                "iterations={count} elapsed_ns={ns} ns_per_load={} parse={parse}",
                ns as f64 / count.max(1) as f64
            );
        }
        _ => return Err("unknown command".into()),
    }
    Ok(())
}
fn main() {
    if let Err(error) = run() {
        eprintln!("{error}");
        std::process::exit(1);
    }
}
