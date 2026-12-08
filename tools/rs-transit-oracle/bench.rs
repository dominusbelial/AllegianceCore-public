use crate::{
    driver::{Driver, db, fb, ob, vb},
    transit::DriverTransit,
};
use allegiance_server::{
    data::net_random::NetRandom,
    sim::{
        dock::World,
        transit::{Event, Site, Transit, WarpState},
    },
};
use std::{fmt::Write, io::Write as _};
struct Host;
impl Site for Host {
    fn event(&mut self, _: &mut Transit, _: &mut World, _: Event) {}
}
pub fn run(root: &serde_json::Value, count: usize, ticks: usize) {
    let mut dock = Driver::new(root);
    let mut proof = DriverTransit::new(root, &mut dock);
    let t = &mut proof.transit;
    let ids: Vec<_> = dock.world.ships.iter().take(count).map(|s| s.id).collect();
    let mut rng = NetRandom::new(root["seed"].as_i64().unwrap() as i32);
    let mut site = Host;
    let mut step = |t: &mut Transit, w: &mut World, r: &mut NetRandom| {
        for &id in &ids {
            t.flight_mut(id).unwrap().warp_state = WarpState::Ready;
            t.hit_warp(w, id, 10, r, &mut site);
        }
        for &id in &ids {
            t.flight_mut(id).unwrap().warp_state = WarpState::Ready;
            t.hit_warp(w, id, 11, r, &mut site);
        }
    };
    for _ in 0..100 {
        step(t, &mut dock.world, &mut rng);
    }
    let mut stderr = std::io::stderr().lock();
    let control = std::env::args().any(|s| s == "allocation-control");
    let started = std::time::Instant::now();
    stderr.write_all(b"RS_H44_TRANSIT_BEGIN\n").unwrap();
    if control {
        std::hint::black_box(vec![1u8; 4096]);
    } else {
        for _ in 0..ticks {
            step(t, &mut dock.world, &mut rng);
        }
    }
    stderr.write_all(b"RS_H44_TRANSIT_END\n").unwrap();
    let seconds = started.elapsed().as_secs_f64();
    let mut state = String::new();
    for &id in &ids {
        let s = dock.world.ship(id).unwrap();
        writeln!(
            state,
            "{id}|{}|{}|{}|{}",
            vb(s.position),
            vb(s.equipment.kinematics.velocity),
            ob(s.equipment.kinematics.orientation),
            fb(s.equipment.kinematics.turn_rates[2])
        )
        .unwrap();
    }
    writeln!(state, "{}", db(rng.next_double())).unwrap();
    println!(
        "{}",
        serde_json::json!({"ships":count,"ticks":ticks,"transits":2*count*ticks,"microsecondsPerTick":seconds*1e6/ticks as f64,"state":state})
    );
}
