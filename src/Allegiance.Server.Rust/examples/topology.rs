//! Offline RS-H22 graph/transcript dump and generation benchmark. No backend.
use allegiance_server::data::{
    canonical,
    net_random::NetRandom,
    topology::{self, MapGenType, Params, RecordingRandom, dump},
};
use serde_json::Value;
use std::{
    hint::black_box,
    io::{self, Write},
    time::Instant,
};
fn params(args: &[String]) -> (Params, i32, f32) {
    (
        Params {
            map_type: MapGenType(args[0].parse().unwrap()),
            teams: args[1].parse().unwrap(),
            map_size: args[2].parse().unwrap(),
            civ_ids: vec![0; args[4].parse().unwrap()],
        },
        args[3].parse().unwrap(),
        f32::from_bits(u32::from_str_radix(&args[5], 16).unwrap()),
    )
}
fn from_json(value: &Value) -> (Params, i32, f32) {
    (
        Params {
            map_type: MapGenType(value["Type"].as_i64().unwrap() as i32),
            teams: value["Teams"].as_i64().unwrap() as i32,
            map_size: value["MapSize"].as_i64().unwrap() as i32,
            civ_ids: vec![0; value["CivCount"].as_u64().unwrap() as usize],
        },
        value["Seed"].as_i64().unwrap() as i32,
        f32::from_bits(value["RadiusBits"].as_u64().unwrap() as u32),
    )
}
fn bytes(p: &Params, seed: i32, radius: f32) -> Vec<u8> {
    let mut rng = RecordingRandom::new(NetRandom::new(seed));
    let result = topology::generate(p, radius, &mut rng);
    canonical::bytes(&dump::outcome(&result, &rng.draws))
}
fn main() -> Result<(), Box<dyn std::error::Error>> {
    let args: Vec<String> = std::env::args().skip(1).collect();
    match args.first().map(String::as_str) {
        Some("topology")=>{let (p,seed,radius)=params(&args[1..]);io::stdout().lock().write_all(&bytes(&p,seed,radius))?;}
        Some("topology-stream")=>{
            let cases:Value=serde_json::from_slice(&std::fs::read(&args[1])?)?;
            let mut out=io::BufWriter::new(io::stdout().lock());
            for case in cases.as_array().unwrap() {
                let (p,seed,radius)=from_json(&case["options"]);
                let b=bytes(&p,seed,radius);
                out.write_all(&(b.len() as u32).to_le_bytes())?;out.write_all(&b)?;
            }
        }
        Some("topology-bench")=>{
            let (p,seed,radius)=params(&args[1..]);let count:usize=args[7].parse()?;
            for _ in 0..100 {black_box(topology::generate(&p,radius,&mut NetRandom::new(seed))?);}
            let start=Instant::now();
            for _ in 0..count {black_box(topology::generate(black_box(&p),radius,&mut NetRandom::new(seed))?);}
            println!("{}",serde_json::json!({"iterations":count,"nsPerGeneration":start.elapsed().as_nanos() as f64/count.max(1) as f64}));
        }
        _=>return Err("usage: topology topology TYPE TEAMS SIZE SEED CIVCOUNT RADIUS_BITS | topology-stream CASES | topology-bench TYPE TEAMS SIZE SEED CIVCOUNT RADIUS_BITS COUNT".into()),
    }
    Ok(())
}
