use crate::pure;
use allegiance_server::sim::orders::native::{self, Options, Waypoints};
use serde_json::Value;
use std::{hint::black_box, io::Write, time::Instant};
pub fn run(root: &Value, ships: usize, ticks: usize, control: bool) {
    let cases = root["steps"].as_array().unwrap();
    let movers: Vec<_> = cases.iter().map(|c| pure::mover(&c["mover"])).collect();
    let targets: Vec<_> = cases.iter().map(|c| pure::target(&c["target"])).collect();
    let obstacles: Vec<_> = cases
        .iter()
        .map(|c| pure::obstacles(&c["obstacles"]))
        .collect();
    let bays: Vec<_> = cases.iter().map(|c| pure::bays(&c["bays"])).collect();
    let mut results: Vec<_> = (0..ships)
        .map(|i| {
            native::execute(
                &movers[i],
                &targets[i],
                &bays[i],
                &obstacles[i],
                Options::default(),
            )
        })
        .collect();
    let mut waypoints = vec![Waypoints::default(); ships];
    let mut tick = |tick: usize| {
        for i in 0..ships {
            let mut target = targets[i];
            target.position.0[0] = targets[i].position.0[0] + tick as f32 * 0.001;
            waypoints[i].refresh(1, &target);
            results[i] = native::execute(
                &movers[i],
                &target,
                &bays[i],
                &obstacles[i],
                Options {
                    dt: 0.05,
                    back: 0.5,
                    ..Options::default()
                },
            );
        }
        black_box(&results);
    };
    for i in 0..100 {
        tick(i);
    }
    let mut err = std::io::stderr();
    err.write_all(b"RS_H45_ORDERS_BEGIN\n").unwrap();
    let begin = Instant::now();
    for i in 0..ticks {
        tick(i);
        if control {
            black_box(vec![0u8; 4096]);
        }
    }
    let nanos = begin.elapsed().as_nanos() as f64;
    err.write_all(b"RS_H45_ORDERS_END\n").unwrap();
    let mut state = String::new();
    for i in 0..ships {
        pure::result(
            &mut state,
            0,
            i as i32,
            results[i],
            waypoints[i].mask,
            waypoints[i].warp_id,
            0,
        );
    }
    println!(
        "{}",
        serde_json::json!({"nsPerTick":nanos/ticks as f64,"state":state})
    );
}
