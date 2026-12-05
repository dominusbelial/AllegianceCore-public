#![forbid(unsafe_code)]
//! Offline dump and complete CVH parse + geometry startup benchmark.
use allegiance_server::data::{
    canonical,
    cvh::{self, Bay, File, dump},
};
use std::{hint::black_box, io::Write, path::Path, time::Instant};
fn run() -> Result<(), Box<dyn std::error::Error>> {
    let args: Vec<_> = std::env::args().skip(1).collect();
    if args.len() < 2 {
        return Err(
            "dump FILE [OPTIONS.json] | cache FILE REQUESTS.json | bench DIR ITERATIONS".into(),
        );
    }
    match args[0].as_str() {
        "dump" | "cache" => {
            let raw = if Path::new(&args[1]).is_file() {
                Some(std::fs::read(&args[1])?)
            } else {
                None
            };
            let decoded = raw.as_deref().map(cvh::decode_text);
            let text = decoded.as_deref();
            let value = if args[0] == "cache" {
                let options = serde_json::from_slice(&std::fs::read(
                    args.get(2).ok_or("missing requests")?,
                )?)?;
                dump::cache(text, &options)?
            } else if let Some(path) = args.get(2) {
                let options = serde_json::from_slice(&std::fs::read(path)?)?;
                dump::decode(
                    text,
                    dump::bits(&options, "length")?,
                    dump::bits(&options, "radius")?,
                    &dump::points(&options)?,
                )
            } else {
                dump::decode(text, 13.25, 7.75, dump::HARDPOINTS)
            };
            std::io::stdout()
                .lock()
                .write_all(&canonical::bytes(&value))?;
        }
        "resolve" => {
            let catalog =
                serde_json::from_slice(&std::fs::read(args.get(2).ok_or("missing catalog")?)?)?;
            let value = dump::resolve(Path::new(&args[1]), &catalog)?;
            std::io::stdout()
                .lock()
                .write_all(&canonical::bytes(&value))?;
        }
        "digests" => {
            let mut paths = std::fs::read_dir(&args[1])?
                .map(|v| v.map(|e| e.path()))
                .collect::<Result<Vec<_>, _>>()?;
            paths.retain(|p| p.extension().is_some_and(|v| v == "cvh"));
            paths.sort();
            let mut receipts = Vec::new();
            for path in paths {
                let raw = std::fs::read(&path)?;
                let text = cvh::decode_text(&raw);
                let value = dump::decode(Some(&text), 13.25, 7.75, dump::HARDPOINTS);
                receipts.push(serde_json::json!({"file":path.file_name().ok_or("missing filename")?.to_str().ok_or("non-UTF8 name")?,
                    "inputSha256":canonical::sha256(&raw),"dumpSha256":canonical::sha256(&canonical::bytes(&value))}));
            }
            std::io::stdout()
                .lock()
                .write_all(&canonical::bytes(&serde_json::Value::Array(receipts)))?;
        }
        "bench" => {
            let count: usize = args.get(2).ok_or("missing iterations")?.parse()?;
            let mut paths = std::fs::read_dir(&args[1])?
                .map(|v| v.map(|e| e.path()))
                .collect::<Result<Vec<_>, _>>()?;
            paths.retain(|p| p.extension().is_some_and(|v| v == "cvh"));
            paths.sort();
            let raw = paths
                .iter()
                .map(|path| std::fs::read(path).map(|raw| cvh::decode_text(&raw).into_owned()))
                .collect::<Result<Vec<_>, _>>()?;
            let load = || {
                for text in &raw {
                    if let Ok(file) = File::parse(black_box(text)) {
                        black_box(Bay::hull(&file, 13.25));
                        black_box(Bay::station(&file, 7.75));
                        black_box(cvh::muzzles(Some(&file), 13.25, dump::HARDPOINTS));
                        black_box(file);
                    }
                }
            };
            for _ in 0..100 {
                load();
            }
            let start = Instant::now();
            for _ in 0..count {
                load();
            }
            let ns = start.elapsed().as_nanos();
            println!(
                "files={} iterations={count} elapsed_ns={ns} ns_per_set={}",
                raw.len(),
                ns as f64 / count.max(1) as f64
            );
        }
        _ => return Err("unknown command".into()),
    }
    Ok(())
}
fn main() {
    if let Err(e) = run() {
        eprintln!("{e}");
        std::process::exit(1);
    }
}
