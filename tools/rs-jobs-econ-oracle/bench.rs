use crate::{driver::Driver, econ::Economy, orders, transit};
use serde_json::Value;
use std::{hint::black_box, io::Write, time::Instant};
pub fn run(root: &Value, warm: usize, ticks: usize, control: bool) {
    let mut dock = Driver::new(root);
    let mut transit = transit::DriverTransit::new(root, &mut dock);
    let mut orders = orders::Orders::new(root, &dock);
    let mut econ = Economy::new(root, &mut dock);
    dock.trace.borrow_mut().enabled = false;
    for r in root["econ"]["jobs"].as_array().unwrap() {
        if r["builder"].is_number() {
            econ.apply(
                &mut dock,
                &mut transit,
                &mut orders,
                &serde_json::json!({"mode":"start","id":r["id"],"rock":r["builder"]}),
            );
        }
    }
    let mut tick = || {
        for j in &mut econ.jobs.jobs {
            j.ore = 0.0;
        }
        econ.jobs.mining_tick(
            &mut dock.world,
            0,
            1001.0,
            0.01,
            econ.regeneration,
            &mut econ.scratch,
            &mut (),
        );
        econ.jobs
            .effects_tick(&mut dock.world, 0, 1001.0, &mut econ.scratch, &mut ());
        black_box(&econ.jobs);
    };
    for _ in 0..warm {
        tick();
    }
    let mut err = std::io::stderr();
    err.write_all(b"RS_H46A_JOBS_BEGIN\n").unwrap();
    let start = Instant::now();
    for _ in 0..ticks {
        tick();
        if control {
            black_box(vec![0u8; 4096]);
        }
    }
    let nanos = start.elapsed().as_nanos() as f64;
    err.write_all(b"RS_H46A_JOBS_END\n").unwrap();
    dock.trace.borrow_mut().enabled = true;
    econ.dump(&dock);
    let state = std::mem::take(&mut dock.trace.borrow_mut().out);
    println!(
        "{}",
        serde_json::json!({"nanoseconds":nanos/ticks as f64,"state":state,"warm":warm,"ticks":ticks})
    );
}
