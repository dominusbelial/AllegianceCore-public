mod driver;
mod live;
use serde_json::Value;
fn main() {
    let args: Vec<_> = std::env::args().collect();
    let s: Value = serde_json::from_slice(&std::fs::read(&args[1]).unwrap()).unwrap();
    if s["mode"] == "live" {
        print!("{}", live::trace(&s));
    } else if args.get(2).is_some_and(|s| s == "bench" || s == "digest") {
        bench(
            &s,
            args.get(3).map_or(0, |v| v.parse().unwrap()),
            args.get(4).is_some(),
            args[2] == "digest",
        );
    } else {
        print!(
            "{}",
            driver::trace(&s, args.get(2).is_some_and(|s| s == "control"))
        );
    }
}
fn bench(s: &Value, iterations: usize, control: bool, digest: bool) {
    use allegiance_server::{collision::broadphase::*, data::cvh};
    use std::{hint::black_box, time::Instant};
    let hulls: Vec<_> = s["hulls"]
        .as_array()
        .unwrap()
        .iter()
        .map(|v| cvh::File::parse(v.as_str().unwrap()).unwrap())
        .collect();
    let v = &s["steps"][0];
    let c: Vec<_> = v["colliders"]
        .as_array()
        .unwrap()
        .iter()
        .enumerate()
        .map(|(i, v)| driver::collider(v, &hulls, i))
        .collect();
    let mut c = c;
    for c in &mut c {
        c.set_step(0.0, driver::float(&v["dt"]));
    }
    let f = driver::filter(v["filter"].as_str().unwrap());
    let mut bp = Broadphase::default();
    if digest {
        let mut raw = Vec::new();
        for &(i, j) in bp.generate(&c, f) {
            raw.extend_from_slice(&(i as u32).to_le_bytes());
            raw.extend_from_slice(&(j as u32).to_le_bytes());
        }
        println!(
            "{}",
            serde_json::json!({"pairs":bp.pairs().len(),"sha256":allegiance_server::data::canonical::sha256(&raw)})
        );
        return;
    }
    for _ in 0..100 {
        black_box(bp.generate(&c, f));
    }
    eprintln!("RS_H37_BROADPHASE_BEGIN");
    let start = Instant::now();
    let mut total = 0;
    for _ in 0..iterations {
        total += black_box(bp.generate(black_box(&c), f)).len();
    }
    if control {
        black_box(vec![7u8; 4096]);
    }
    let elapsed = start.elapsed().as_nanos();
    eprintln!("RS_H37_BROADPHASE_END");
    println!(
        "{}",
        serde_json::json!({"iterations":iterations,"colliders":c.len(),"totalPairs":total,"nsPerStep":elapsed as f64 / iterations.max(1) as f64})
    );
}
