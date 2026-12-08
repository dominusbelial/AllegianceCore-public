use allegiance_server::sim::{expendable::*, motion::Vector};
use serde_json::Value;
use std::io::Write as IoWrite;
use std::{fmt::Write, time::Instant};
struct Host {
    target: Target,
}
impl Site for Host {
    fn random(&mut self) -> f64 {
        0.0
    }
    fn target(&self, id: u64) -> Option<Target> {
        if self.target.id == id {
            Some(self.target)
        } else {
            None
        }
    }
    fn target_at(&self, index: usize) -> Option<Target> {
        if index == 0 { Some(self.target) } else { None }
    }
}
fn hex(x: &Value) -> Vec<u8> {
    let s = x.as_str().unwrap();
    (0..s.len())
        .step_by(2)
        .map(|i| u8::from_str_radix(&s[i..i + 2], 16).unwrap())
        .collect()
}
fn fb(x: f32) -> String {
    format!("{:08x}", x.to_bits())
}
fn vb(x: Vector) -> String {
    x.0.map(fb).join("|")
}
pub fn run(root: &Value, count: usize, ticks: usize) {
    let p = &root["ships"][1]["pose"];
    let vec = |start| {
        Vector(std::array::from_fn(|i| {
            f32::from_bits(p[start + i].as_u64().unwrap() as u32)
        }))
    };
    let mut host = Host {
        target: Target::ship(901, Some(1), 0, vec(0), vec(3), 5.0),
    };
    let mut mt = MissileType::from(
        &allegiance_server::data::records::Missile::decode(&hex(&root["types"][0]["row"])).unwrap(),
    );
    mt.base.lifespan = 1000000.0;
    mt.blast_power = 0.0;
    let mut nt = MineType::from(
        &allegiance_server::data::records::Mine::decode(&hex(&root["types"][1]["row"])).unwrap(),
    );
    nt.base.lifespan = 1000000.0;
    let mut missiles = Vec::with_capacity(count);
    let mut mines = Vec::with_capacity(count);
    for i in 0..count {
        missiles.push(Missile::new(
            mt,
            Launch {
                id: (1000 + i) as u64,
                sector: 0,
                launcher: Some(900),
                target: Some(901),
                position: Vector::ZERO,
                velocity: Vector::ZERO,
                forward: Vector([0.0, 0.0, -1.0]),
                now: 1000.0,
                lock_fraction: 1.0,
                dud: false,
            },
            &host,
        ));
        mines.push(Mine::new(
            (2000 + i) as u64,
            nt,
            Vector::ZERO,
            Some(900),
            Some(0),
            0,
            1000.0,
        ));
    }
    let mut tick = |t: usize| {
        let now = 1000.0 + (t + 1) as f64 * 0.01;
        for i in 0..count {
            missiles[i].update(now, false, &mut host);
            mines[i].reduce_strength(0.001, &mut host);
        }
    };
    for t in 0..100 {
        tick(t);
    }
    let allocation_control = std::env::args().any(|s| s == "allocation-control");
    let _ = std::io::stderr().write_all(b"RS_H42_EXPENDABLE_BEGIN\n");
    let start = Instant::now();
    for t in 100..100 + ticks {
        tick(t);
    }
    let elapsed = start.elapsed();
    if allocation_control {
        std::hint::black_box(vec![1u8; 4096]);
    }
    let _ = std::io::stderr().write_all(b"RS_H42_EXPENDABLE_END\n");
    let mut state = String::new();
    for i in 0..count {
        let m = missiles[i];
        writeln!(
            state,
            "{}|{}|{}|{}|{:016x}|{}",
            vb(m.position),
            vb(m.velocity),
            m.orientation.0.map(|r| vb(Vector(r))).join("|"),
            fb(m.impact_time),
            m.last_update.to_bits(),
            fb(mines[i].fraction)
        )
        .unwrap();
    }
    println!(
        "{}",
        serde_json::json!({"nsPerTick":elapsed.as_nanos() as f64/ticks as f64,"state":state})
    );
}
