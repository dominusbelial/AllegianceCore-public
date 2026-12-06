#![forbid(unsafe_code)]
//! Offline full boot, stream comparison and benchmark; no running backend.
use allegiance_server::data::{
    canonical,
    catalog::{MissionMap, StaticCore},
    file_map::{self, BootOptions},
    igc::File,
    net_random::NetRandom,
    population, topology,
};
use std::{hint::black_box, io::Write, time::Instant};
fn run() -> Result<(), Box<dyn std::error::Error>> {
    let args: Vec<_> = std::env::args().skip(1).collect();
    if args.len() < 4 {
        return Err("usage: population population|population-stream|population-bench CORE MAP OPTIONS_OR_CASES [COUNT]".into());
    }
    let raw_core = std::fs::read(&args[1])?;
    let core = StaticCore::load(&File::parse(&raw_core, false)?)?;
    if args[0] == "population-stream" {
        let raw_map = std::fs::read(&args[2])?;
        let map = MissionMap::load(&File::parse(&raw_map, false)?)?;
        let cases: serde_json::Value = serde_json::from_slice(&std::fs::read(&args[3])?)?;
        let mut stdout = std::io::stdout().lock();
        for case in cases.as_array().ok_or("cases must be array")? {
            let options = BootOptions::from_value(&case["options"])?;
            let directory = std::path::Path::new(&args[3])
                .parent()
                .ok_or("manifest parent missing")?;
            let changed_core = case["coreFile"]
                .as_str()
                .filter(|&s| s != "core.bin")
                .map(|s| std::fs::read(directory.join(s)))
                .transpose()?;
            let changed_map = case["mapFile"]
                .as_str()
                .filter(|&s| s != "map.bin")
                .map(|s| std::fs::read(directory.join(s)))
                .transpose()?;
            let loaded_core = changed_core
                .as_ref()
                .map(|b| File::parse(b, false).and_then(|f| StaticCore::load(&f)))
                .transpose()?;
            let loaded_map = changed_map
                .as_ref()
                .map(|b| File::parse(b, false).and_then(|f| MissionMap::load(&f)))
                .transpose()?;
            let bytes = canonical::bytes(&population::dump::outcome(
                loaded_core.as_ref().unwrap_or(&core),
                loaded_map.as_ref().unwrap_or(&map),
                &options,
                false,
            ));
            stdout.write_all(&(bytes.len() as u32).to_le_bytes())?;
            stdout.write_all(&bytes)?;
        }
        return Ok(());
    }
    let options = BootOptions::from_value(&serde_json::from_slice(&std::fs::read(&args[3])?)?)?;
    if !options.generated && !std::path::Path::new(&args[2]).is_file() {
        let value = serde_json::json!({"Schema":"rs-decoded-tables/1","BootVersion":"rs-populated-boot/1","Seed":null,"Outcome":null,"Error":{"Class":"System.IO.InvalidDataException","Message":format!("map '{}' not found under artPath",args[2])},"MapDraws":[],"MissionDraws":[]});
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
    if args[0] == "population" {
        std::io::stdout()
            .lock()
            .write_all(&population::dump::bytes(&raw_core, &raw_map, &options))?;
        return Ok(());
    }
    let map = if options.generated {
        MissionMap::default()
    } else {
        MissionMap::load(&File::parse(&raw_map, false)?)?
    };
    if args[0] == "population-phase-bench" {
        let count: usize = args.get(4).ok_or("missing count")?.parse()?;
        let mut static_ns = 0u128;
        let mut runtime_ns = 0u128;
        let prepared = population::assemble_static(&core, &map, &options)?;
        let mut ids: Vec<i32> = prepared
            .sides
            .iter()
            .map(|s| i32::from(s.civilization.civilization_id))
            .collect();
        if prepared.swapped {
            ids.reverse();
        }
        for i in 0..100 + count {
            if i == 100 {
                mark(b"RS_H23_POPULATION_RESET\n")?;
            }
            let mut mission = NetRandom::new(options.population.mission_seed);
            let seed = topology::select_seed(
                options.population.rotation_seed,
                options.population.seed,
                Some(&mut mission),
                || unreachable!(),
            );
            let mut rng = NetRandom::new(seed);
            let generated_map;
            let static_map = if options.generated {
                let p = topology::Params {
                    map_type: options.population.map_type,
                    teams: options.teams,
                    civ_ids: ids.clone(),
                    map_size: options.population.map_size,
                };
                let graph = topology::generate(
                    &p,
                    f32::from_bits(core.constants.float_constants[1].0),
                    &mut rng,
                )?;
                mark(b"RS_H23_POPULATION_BEGIN\n")?;
                let start = Instant::now();
                generated_map = population::populate_generated(
                    &core,
                    &p,
                    &options.population,
                    graph,
                    &mut rng,
                )?;
                let elapsed = start.elapsed().as_nanos();
                mark(b"RS_H23_POPULATION_END\n")?;
                if i >= 100 {
                    static_ns += elapsed;
                }
                &generated_map
            } else {
                &map
            };
            let mut world = population::assemble_static(&core, static_map, &options)?;
            mark(b"RS_H23_POPULATION_BEGIN\n")?;
            let start = Instant::now();
            population::populate_world(&mut world, &mut rng, &mut mission)?;
            let elapsed = start.elapsed().as_nanos();
            mark(b"RS_H23_POPULATION_END\n")?;
            if i >= 100 {
                runtime_ns += elapsed;
            }
            black_box(world);
        }
        if count == 0 {
            mark(b"RS_H23_POPULATION_RESET\n")?;
        }
        println!(
            "{}",
            serde_json::json!({"iterations":count,"staticNs":static_ns as f64/count.max(1) as f64,"runtimeNs":runtime_ns as f64/count.max(1) as f64,"nsPerPopulation":(static_ns+runtime_ns) as f64/count.max(1) as f64})
        );
        return Ok(());
    }
    if args[0] == "population-bench" {
        let count: usize = args.get(4).ok_or("missing count")?.parse()?;
        let build = || -> file_map::Result<()> {
            let mut mission = NetRandom::new(options.population.mission_seed);
            let seed = topology::select_seed(
                options.population.rotation_seed,
                options.population.seed,
                Some(&mut mission),
                || unreachable!(),
            );
            let mut rng = NetRandom::new(seed);
            black_box(population::boot_with(
                &core,
                &map,
                &options,
                &mut rng,
                &mut mission,
            )?);
            Ok(())
        };
        for _ in 0..100 {
            build()?;
        }
        let start = Instant::now();
        for _ in 0..count {
            build()?;
        }
        println!(
            "{}",
            serde_json::json!({"iterations":count,"nsPerBoot":start.elapsed().as_nanos() as f64/count.max(1) as f64})
        );
        return Ok(());
    }
    Err("unknown command".into())
}
// Safe IO markers let the external glibc shim count only the timed regions.
// No allocator API or unsafe Rust is introduced. Without the shim these are
// diagnostic stderr lines, captured by the performance runner.
fn mark(bytes: &[u8]) -> std::io::Result<()> {
    std::io::stderr().lock().write_all(bytes)
}
fn main() {
    if let Err(e) = run() {
        eprintln!("{e}");
        std::process::exit(1);
    }
}
