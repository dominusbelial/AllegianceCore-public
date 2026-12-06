#![forbid(unsafe_code)]
//! Offline H18 dump and measured load loop; never starts a server backend.
use allegiance_server::data::{
    canonical,
    catalog::{MissionMap, StaticCore},
    core_parts::CoreParts,
    igc::{File, Wrapper},
};
use std::{hint::black_box, io::Write, time::Instant};

fn run() -> Result<(), Box<dyn std::error::Error>> {
    let args: Vec<String> = std::env::args().skip(1).collect();
    if args.len() < 2 {
        return Err(
            "usage: igc_tables dump|dump-full FILE [--encrypted] | bench|bench-full FILE ITERATIONS [--parse] [--catalogs ART --plans ROOT --core-name NAME] | catalogs ART ROOT CORE_NAME CORE_FILE".into(),
        );
    }
    if args[0] == "catalogs" && args.len() == 5 {
        use allegiance_server::data::{canonical::Canonical, catalog_files, research};
        use std::path::Path;
        let raw = std::fs::read(&args[4])?;
        let core = StaticCore::load(&File::parse(&raw, false)?)?;
        let maps = catalog_files::load_maps(&Path::new(&args[1]).join("maps.txt"))?;
        let ranks = catalog_files::load_ranks(&Path::new(&args[1]).join("ranks.txt"))?;
        let plans = research::validate_directory(&core, &args[3], Path::new(&args[2]))?;
        let value = canonical::object([
            ("Maps", maps.canonical()),
            ("Ranks", ranks.canonical()),
            ("Plans", plans.canonical()),
        ]);
        std::io::stdout()
            .lock()
            .write_all(&canonical::bytes(&value))?;
        return Ok(());
    }
    let raw = std::fs::read(&args[1])?;
    let encrypted = args.iter().any(|s| s == "--encrypted");
    let file = File::parse(&raw, encrypted)?;
    match args[0].as_str() {
        "dump" | "dump-full" => {
            let locator = std::path::Path::new(&args[1])
                .file_name()
                .ok_or("missing filename")?
                .to_str()
                .ok_or("non-UTF8 filename")?;
            let input = if args[0] == "dump" {
                CoreParts::load(&file)?.dump_input(&file, &raw, locator, encrypted)
            } else if file.wrapper == Wrapper::VersionAndDataSize {
                StaticCore::load(&file)?.dump_input(&file, &raw, locator, encrypted)
            } else {
                MissionMap::load(&file)?.dump_input(&file, &raw, locator, encrypted)
            };
            let value = serde_json::json!({
                "schema": "rs-decoded-tables/1",
                "canonical": "JSON indented two spaces, sorted property names, LF, f32/f64 lowercase raw-bit hex objects; original row order; final LF",
                "inputs": [input],
            });
            std::io::stdout()
                .lock()
                .write_all(&canonical::bytes(&value))?;
        }
        "bench" | "bench-full" => {
            let count: usize = args.get(2).ok_or("missing iteration count")?.parse()?;
            let parse = args.iter().any(|s| s == "--parse");
            let option = |key: &str| {
                args.iter()
                    .position(|s| s == key)
                    .and_then(|i| args.get(i + 1))
            };
            let catalogs = option("--catalogs");
            let plans = option("--plans");
            let core_name = option("--core-name").map_or("PCore001", String::as_str);
            let tables = |f: &File<'_>| -> Result<(), Box<dyn std::error::Error>> {
                if args[0] == "bench-full" {
                    let core = StaticCore::load(f)?;
                    if let Some(art) = catalogs {
                        use allegiance_server::data::{catalog_files, research};
                        use std::path::Path;
                        black_box(catalog_files::load_maps(&Path::new(art).join("maps.txt"))?);
                        black_box(catalog_files::load_ranks(
                            &Path::new(art).join("ranks.txt"),
                        )?);
                        black_box(research::validate_directory(
                            &core,
                            core_name,
                            Path::new(plans.map_or("", String::as_str)),
                        )?);
                    }
                    black_box(core);
                } else {
                    black_box(CoreParts::load(f)?);
                }
                Ok(())
            };
            let load = || -> Result<(), Box<dyn std::error::Error>> {
                if parse {
                    tables(&File::parse(black_box(&raw), encrypted)?)
                } else {
                    tables(black_box(&file))
                }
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
