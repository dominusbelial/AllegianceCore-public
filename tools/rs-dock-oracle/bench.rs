//! Report-only paired kernel timing. Formatting/construction excluded.
use crate::driver::{Driver, db};
use allegiance_server::sim::dock::{Scratch, Site, World};
use serde_json::Value;
use std::{io::Write, time::Instant};
struct Host;
impl Site for Host {}
pub fn run(root: &Value, ticks: usize, control: bool) {
    let mut d = Driver::new(root);
    let mut h = Host;
    let mut scratch = Scratch::with_capacity(d.world.ships.len());
    fn tick(w: &mut World, s: &mut Scratch, h: &mut Host) {
        for ship in &mut w.ships {
            ship.set_station(None, 1000.0);
        }
        s.begin_tick();
        s.rescues.clear();
        s.rescue_pairs(w, 0, h);
        w.docks(0, 1001.0, s, h);
    }
    for _ in 0..100 {
        tick(&mut d.world, &mut scratch, &mut h);
    }
    let mut stderr = std::io::stderr();
    stderr.write_all(b"RS_H43_DOCK_BEGIN\n").unwrap();
    let start = Instant::now();
    if control {
        std::hint::black_box(vec![1u8; 4096]);
    }
    for _ in 0..ticks {
        tick(&mut d.world, &mut scratch, &mut h);
    }
    let elapsed = start.elapsed().as_nanos() as f64;
    stderr.write_all(b"RS_H43_DOCK_END\n").unwrap();
    d.dump();
    d.trace.borrow_mut().add(format!(
        "pairs|{}",
        scratch
            .rescues
            .iter()
            .map(|(a, b)| format!("{a}:{b}"))
            .collect::<Vec<_>>()
            .join(",")
    ));
    let state = std::mem::take(&mut d.trace.borrow_mut().out);
    let _ = db(0.0);
    print!(
        "{}",
        serde_json::json!({"nsPerTick":elapsed/ticks as f64,"state":state})
    );
}
