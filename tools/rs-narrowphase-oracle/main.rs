#![allow(dead_code)]
mod driver;
mod live;
use serde_json::Value;
fn main() {
    let args: Vec<_> = std::env::args().collect();
    let script: Value = serde_json::from_slice(&std::fs::read(&args[1]).unwrap()).unwrap();
    if script["mode"] == "live" {
        print!("{}", live::trace(&script));
    } else if args.get(2).is_some_and(|s| s == "bench" || s == "kernel") {
        bench(
            &script,
            args[3].parse().unwrap(),
            args[2] == "kernel",
            args.get(4).is_some(),
        );
    } else {
        print!("{}", driver::trace(&script));
    }
}
fn bench(s: &Value, iterations: usize, kernel: bool, allocation_control: bool) {
    use allegiance_server::{
        collision::{broadphase::*, narrowphase::*},
        data::cvh,
    };
    let hulls: Vec<_> = s["hulls"]
        .as_array()
        .unwrap()
        .iter()
        .map(|v| cvh::File::parse(v.as_str().unwrap()).unwrap())
        .collect();
    let supports: Vec<_> = hulls.iter().map(HullSupport::new).collect();
    let step = &s["steps"][0];
    let dt = driver::float(&step["dt"]);
    let mut c: Vec<_> = step["colliders"]
        .as_array()
        .unwrap()
        .iter()
        .enumerate()
        .map(|(i, v)| driver::collider(v, &hulls, i))
        .collect();
    let filter = driver::filter(step["filter"].as_str().unwrap());
    let mut bp = Broadphase::default();
    let mut np = Narrowphase::default();
    for _ in 0..50 {
        for c in &mut c {
            c.set_step(0.0, dt);
        }
        np.detect(&c, bp.generate(&c, filter), &supports, dt)
            .unwrap();
    }
    if kernel {
        let pairs = bp.generate(&c, filter);
        let mut hits = 0;
        let support = |body: &Collider<'_>| {
            body.hull
                .and_then(|h| supports.iter().find(|s| std::ptr::eq(s.file, h)))
        };
        for _ in 0..20 {
            for &(i, j) in pairs {
                std::hint::black_box(
                    test_pair(&c[i], support(&c[i]), &c[j], support(&c[j]), dt).unwrap(),
                );
            }
        }
        eprintln!("RS_H38_NARROWPHASE_BEGIN");
        let start = std::time::Instant::now();
        for _ in 0..iterations {
            for &(i, j) in pairs {
                hits += usize::from(
                    std::hint::black_box(
                        test_pair(&c[i], support(&c[i]), &c[j], support(&c[j]), dt).unwrap(),
                    )
                    .found,
                );
            }
        }
        let elapsed = start.elapsed();
        eprintln!("RS_H38_NARROWPHASE_END");
        println!(
            "{}",
            serde_json::json!({"iterations":iterations,"pairs":pairs.len(),"hits":hits,"nsPerStep":elapsed.as_nanos() as f64/iterations.max(1) as f64})
        );
        return;
    }
    let mut ordered = Vec::with_capacity(np.results().len());
    ordered_hits(&np, &mut ordered);
    eprintln!("RS_H38_NARROWPHASE_BEGIN");
    let start = std::time::Instant::now();
    let mut hits = 0;
    for _ in 0..iterations {
        for c in &mut c {
            c.set_step(0.0, dt);
        }
        np.detect(
            std::hint::black_box(&c),
            bp.generate(&c, filter),
            &supports,
            dt,
        )
        .unwrap();
        ordered_hits(&np, &mut ordered);
        hits += std::hint::black_box(ordered.len());
    }
    if allocation_control {
        std::hint::black_box(vec![7u8; 4096]);
    }
    let elapsed = start.elapsed();
    eprintln!("RS_H38_NARROWPHASE_END");
    // Full ordered hit bytes are verified outside the timed/allocation window.
    let mut raw = Vec::new();
    for &i in &ordered {
        let r = np.results()[i];
        for x in [
            r.pair.0 as u32,
            r.pair.1 as u32,
            r.test.time.to_bits(),
            r.test.shape_a as u32,
            r.test.shape_b as u32,
        ] {
            raw.extend_from_slice(&x.to_le_bytes());
        }
    }
    let ordered_hit_sha256 = allegiance_server::data::canonical::sha256(&raw);
    println!(
        "{}",
        serde_json::json!({"iterations":iterations,"pairs":bp.pairs().len(),"hits":hits,"geometricPairTests":np.geometric_pair_tests,"cacheHits":np.cache_hits,"orderedHitSha256":ordered_hit_sha256,"nsPerStep":elapsed.as_nanos() as f64/iterations as f64})
    );
}

// Benchmark adapter only. H39 owns the production collision queue. Include the
// same ordered-hit output contract in both complete-detection measurements.
fn ordered_hits(np: &allegiance_server::collision::narrowphase::Narrowphase, ids: &mut Vec<usize>) {
    let results = np.results();
    ids.clear();
    ids.extend((0..results.len()).filter(|&i| results[i].test.found));
    if ids
        .windows(2)
        .any(|w| results[w[0]].test.time > results[w[1]].test.time)
    {
        ids.sort_unstable_by(|&i, &j| {
            results[i]
                .test
                .time
                .partial_cmp(&results[j].test.time)
                .unwrap()
                .then_with(|| results[i].pair.cmp(&results[j].pair))
        });
    }
}
