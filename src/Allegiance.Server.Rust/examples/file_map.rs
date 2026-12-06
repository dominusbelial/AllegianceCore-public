#![forbid(unsafe_code)]
//! Offline authored boot dump/benchmark. No backend, tick or generated data.
use allegiance_server::data::{
    canonical,
    catalog::{MissionMap, StaticCore},
    file_map::{self, BootOptions},
    igc::File,
};
use std::{hint::black_box, io::Write, time::Instant};
fn run() -> Result<(), Box<dyn std::error::Error>> {
    let args: Vec<_> = std::env::args().skip(1).collect();
    if args.len() < 4 {
        return Err("usage: file_map boot|boot-bench CORE MAP OPTIONS [ITERATIONS]".into());
    }
    let options = BootOptions::from_value(&serde_json::from_slice(&std::fs::read(&args[3])?)?)?;
    let raw_core = std::fs::read(&args[1])?;
    if args[0] == "boot" && !options.generated && !std::path::Path::new(&args[2]).is_file() {
        let value = file_map::dump::result(Err(file_map::BootError {
            class: "System.IO.InvalidDataException",
            message: format!("map '{}' not found under artPath", args[2]),
        }));
        std::io::stdout()
            .lock()
            .write_all(&canonical::bytes(&value))?;
        return Ok(());
    }
    let raw_map = if options.generated {
        Vec::new()
    } else {
        std::fs::read(&args[2])?
    };
    if args[0] == "boot" {
        std::io::stdout()
            .lock()
            .write_all(&canonical::bytes(&file_map::dump::from_bytes(
                &raw_core, &raw_map, &options,
            )))?;
    } else if args[0] == "boot-bench" {
        let core = StaticCore::load(&File::parse(&raw_core, false)?)?;
        let map = if options.generated {
            MissionMap::default()
        } else {
            MissionMap::load(&File::parse(&raw_map, false)?)?
        };
        let count: usize = args.get(4).ok_or("missing count")?.parse()?;
        for _ in 0..100 {
            black_box(file_map::assemble_bootstrap(&core, &map, &options)?);
        }
        let start = Instant::now();
        for _ in 0..count {
            black_box(file_map::assemble_bootstrap(&core, &map, &options)?);
        }
        println!(
            "{}",
            serde_json::json!({"iterations":count,"nsPerBoot":start.elapsed().as_nanos() as f64/count.max(1) as f64})
        );
    } else {
        return Err("unknown command".into());
    }
    Ok(())
}
fn main() {
    if let Err(e) = run() {
        eprintln!("{e}");
        std::process::exit(1);
    }
}
