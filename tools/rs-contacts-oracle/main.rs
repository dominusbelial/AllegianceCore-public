#![allow(dead_code)]
mod driver;
mod live;
fn main() {
    let args: Vec<_> = std::env::args().collect();
    let script: serde_json::Value =
        serde_json::from_slice(&std::fs::read(&args[1]).unwrap()).unwrap();
    if args.get(2).is_some_and(|a| a == "bench") {
        bench(&script, args[3].parse().unwrap(), args.get(4).is_some());
        return;
    }
    print!(
        "{}",
        if script["mode"] == "separate" {
            driver::direct(&script)
        } else if script["mode"] == "live" {
            live::trace(&script)
        } else {
            driver::trace(&script)
        }
    );
}

fn bench(s: &serde_json::Value, iterations: usize, control: bool) {
    use allegiance_server::{
        collision::contacts::*,
        data::{canonical::sha256, cvh},
    };
    let hulls: Vec<_> = s["hulls"]
        .as_array()
        .unwrap()
        .iter()
        .map(|v| cvh::File::parse(v.as_str().unwrap()).unwrap())
        .collect();
    let step = &s["steps"][0];
    let original = driver::bodies(step, &hulls);
    let mut bodies = original.clone();
    let mut contacts = Contacts::default();
    let dt = driver::float(&step["dt"]) as f64;
    let mode = if step["native"] == true {
        Mode::Native
    } else {
        Mode::Legacy
    };
    for _ in 0..20 {
        bodies.clone_from_slice(&original);
        contacts.resolve(&mut bodies, &[], 0., dt, mode, &mut || 0.25, &mut ());
    }
    eprintln!("RS_H39_CONTACTS_BEGIN");
    let start = std::time::Instant::now();
    for _ in 0..iterations {
        bodies.clone_from_slice(&original);
        contacts.resolve(
            std::hint::black_box(&mut bodies),
            &[],
            0.,
            dt,
            mode,
            &mut || 0.25,
            &mut (),
        );
        std::hint::black_box(&bodies);
    }
    if control {
        std::hint::black_box(vec![7u8; 4096]);
    }
    let elapsed = start.elapsed();
    eprintln!("RS_H39_CONTACTS_END");
    let mut raw = Vec::new();
    for b in bodies {
        for v in [b.collider.position, b.collider.velocity] {
            for x in v.0 {
                raw.extend_from_slice(&x.to_bits().to_le_bytes());
            }
        }
    }
    println!(
        "{}",
        serde_json::json!({"iterations":iterations,"nsPerStep":elapsed.as_nanos() as f64/iterations as f64,"positionsSha256":sha256(&raw)})
    );
}
