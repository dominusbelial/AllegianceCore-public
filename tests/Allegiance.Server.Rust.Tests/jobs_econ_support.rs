#![allow(dead_code)]
#[path = "transit_support.rs"]
mod base;
use allegiance_server::sim::{
    dock,
    jobs_econ::{building::StationType, *},
    motion::Vector,
};
pub fn fixture(n: u64) -> (dock::World, Jobs, Scratch) {
    let (mut w, _) = base::world(n);
    let mut j = Jobs::new();
    j.next_station = 1000;
    j.sides = vec![Side { id: 0, ally: None }, Side { id: 1, ally: None }];
    for id in 1..=n {
        w.ship_mut(id).unwrap().pilot_type = MINER;
        w.ship_mut(id).unwrap().position = Vector([0.0, 0.0, 40.0]);
        let mut job = Job::new(id);
        job.mining_target = Some(700);
        j.register(job);
    }
    j.rocks.push(Rock {
        id: 700,
        sector: 0,
        position: Vector::ZERO,
        axis: Vector::ZERO,
        radius: 20.0,
        capabilities: 9,
        ore: 10000.0,
        ore_max: 10000.0,
        fraction: 1.0,
        live: true,
        effect: None,
        last_reported: 10000.0,
        pending_report: None,
        replacement: None,
    });
    let mut st = base::station();
    st.sector = 0;
    st.capabilities = UNLOAD | LAND;
    w.stations.push(st);
    (w, j, Scratch::default())
}
pub fn builder(w: &mut dock::World, j: &mut Jobs, id: u64) {
    w.ship_mut(id).unwrap().pilot_type = BUILDER;
    let job = j.job_mut(id).unwrap();
    job.mining_target = None;
    job.builder_target = Some(700);
    job.build_type = Some(StationType {
        id: 200,
        build_mask: 8,
        radius: 100.0,
        capabilities: 0x25,
    });
}
