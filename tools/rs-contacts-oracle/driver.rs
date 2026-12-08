//! Proof-only input decoding/canonical text. The production algorithm is in
//! collision::broadphase; no pair generation lives in this adapter.
use allegiance_server::collision::contacts::Body;
use allegiance_server::collision::{contacts::*, narrowphase::HullSupport};
use allegiance_server::{
    collision::broadphase::*,
    data::cvh,
    sim::motion::{Orientation, Vector},
};
use serde_json::Value;
use std::fmt::Write;

pub fn float(v: &Value) -> f32 {
    f32::from_bits(v.as_u64().unwrap() as u32)
}
pub fn time(v: &Value) -> f64 {
    f64::from_bits(u64::from_str_radix(v.as_str().unwrap(), 16).unwrap())
}
pub fn vector(v: &Value) -> Vector {
    Vector(std::array::from_fn(|k| float(&v[k])))
}
pub fn kind(v: &Value) -> Kind {
    match v.as_str().unwrap_or("other") {
        "ship" => Kind::Ship,
        "projectile" => Kind::Projectile,
        "missile" => Kind::Missile,
        "probe" => Kind::Probe,
        "mine" => Kind::Mine,
        "treasure" => Kind::Treasure,
        "asteroid" => Kind::Asteroid,
        "station" => Kind::Station,
        _ => Kind::Other,
    }
}
pub fn filter(v: &str) -> Filter {
    match v {
        "combat" => Filter::Combat,
        "asteroid" => Filter::ShipAsteroid,
        "station" => Filter::ShipStation,
        "native" => Filter::Native,
        "masks" => Filter::Masks,
        _ => Filter::All,
    }
}
pub fn pass(v: &str) -> Pass {
    match v {
        "combat" => Pass::Combat,
        "asteroid" => Pass::ShipAsteroid,
        "station" => Pass::ShipStation,
        "native" => Pass::Native,
        "ship" => Pass::ShipShip,
        _ => panic!("bad pass"),
    }
}
fn orientation(v: &Value) -> Orientation {
    if v.is_null() {
        Orientation::default()
    } else {
        Orientation(std::array::from_fn(|r| {
            std::array::from_fn(|c| float(&v[3 * r + c]))
        }))
    }
}
pub fn collider<'a>(v: &Value, hulls: &'a [cvh::File<'a>], ordinal: usize) -> Collider<'a> {
    let mut c = Collider::new(
        v["id"].as_u64().unwrap(),
        kind(&v["kind"]),
        vector(&v["position"]),
        vector(&v["velocity"]),
        v["hull"].as_u64().map(|i| &hulls[i as usize]),
        float(&v["radius"]),
        v["static"] == true,
    );
    c.ordinal = ordinal;
    c.orientation = orientation(&v["orientation"]);
    if let Some(x) = v["fallback"].as_i64() {
        c.true_shape = x as i32;
        c.shape = x as i32;
    }
    if let Some(x) = v["shape"].as_i64() {
        c.set_shape(x as i32);
    }
    if let Some(x) = v["category"].as_u64() {
        c.category = x as u16;
    }
    if let Some(x) = v["mask"].as_u64() {
        c.mask = x as u16;
    }
    c
}
pub fn bits(out: &mut String, v: Vector) {
    for x in v.0 {
        write!(out, "|{:08x}", x.to_bits()).unwrap();
    }
}
#[derive(Default)]
pub struct Trace {
    pub tick: usize,
    pub label: String,
    pub output: String,
    pub ships: Vec<u64>,
}
impl Sink for Trace {
    fn event(&mut self, e: Event) {
        if e.kind == KindOfEvent::Collision {
            write!(
                self.output,
                "{}|{}|control|collision|{}|{}",
                self.tick,
                self.label,
                e.a,
                if self.equal(e.b) { e.b } else { 0 }
            )
            .unwrap();
            bits(&mut self.output, e.position_a);
            writeln!(
                self.output,
                "|{:08x}|{:08x}",
                e.amount_a.to_bits(),
                e.amount_b.to_bits()
            )
            .unwrap();
        }
        if e.kind == KindOfEvent::Resolved {
            write!(
                self.output,
                "{}|{}|control|resolved|{}|{}",
                self.tick, self.label, e.a, e.b
            )
            .unwrap();
            bits(&mut self.output, e.position_a);
            bits(&mut self.output, e.velocity_a);
            self.output.push('\n');
            // Equal-bounce is indicated by the dispatch metadata set below.
            if self.equal(e.b) {
                write!(
                    self.output,
                    "{}|{}|control|resolved|{}|{}",
                    self.tick, self.label, e.b, e.a
                )
                .unwrap();
                bits(&mut self.output, e.position_b);
                bits(&mut self.output, e.velocity_b);
                self.output.push('\n');
            }
        }
        let kind = match e.kind {
            KindOfEvent::Contact => "contact",
            KindOfEvent::Separation => "separation",
            KindOfEvent::Debounced => "debounced",
            KindOfEvent::Collision => "collision",
            KindOfEvent::Damage => "damage",
            KindOfEvent::Resolved => "resolved",
        };
        write!(
            self.output,
            "{}|{}|{}|{}|{}|{:016x}|{:08x}",
            self.tick,
            self.label,
            kind,
            e.a,
            e.b,
            e.time.to_bits(),
            e.relative_time.to_bits()
        )
        .unwrap();
        for v in [
            e.normal,
            e.position_a,
            e.position_b,
            e.velocity_a,
            e.velocity_b,
        ] {
            bits(&mut self.output, v);
        }
        writeln!(
            self.output,
            "|{:08x}|{:08x}",
            e.amount_a.to_bits(),
            e.amount_b.to_bits()
        )
        .unwrap();
    }
}
impl Trace {
    fn equal(&self, id: u64) -> bool {
        self.ships.contains(&id)
    }
    pub fn state(&mut self, b: &Body<'_>) {
        write!(
            self.output,
            "{}|{}|state|{}",
            self.tick, self.label, b.collider.object
        )
        .unwrap();
        bits(&mut self.output, b.collider.position);
        bits(&mut self.output, b.collider.velocity);
        self.output.push('\n');
    }
}
pub fn bodies<'a>(s: &Value, hulls: &'a [cvh::File<'a>]) -> Vec<Body<'a>> {
    s["bodies"]
        .as_array()
        .unwrap()
        .iter()
        .enumerate()
        .map(|(i, v)| {
            let mut b = Body::new(collider(v, hulls, i));
            b.collider.is_static = b.collider.kind != Kind::Ship;
            b.mass = v.get("mass").map_or(1., float);
            b.hp = v.get("hp").map_or(0., float);
            b.side = v["side"].as_i64().map(|x| x as i16);
            b.lifepod = v["lifepod"] == true;
            b.movement_start = v.get("movementStart").map_or(0., time);
            b
        })
        .collect()
}
pub fn trace(s: &Value) -> String {
    let hulls: Vec<_> = s["hulls"]
        .as_array()
        .unwrap()
        .iter()
        .map(|v| cvh::File::parse(v.as_str().unwrap()).unwrap())
        .collect();
    let supports: Vec<_> = hulls.iter().map(HullSupport::new).collect();
    let mut out = Trace::default();
    let mut solver = Contacts::default();
    for (i, step) in s["steps"].as_array().unwrap().iter().enumerate() {
        out.tick = i;
        out.label = step["name"].as_str().unwrap().into();
        let mut b = bodies(step, &hulls);
        out.ships = b
            .iter()
            .filter(|b| b.collider.kind == Kind::Ship)
            .map(|b| b.collider.object)
            .collect();
        let start = step.get("start").map_or(0., time);
        let now = start + float(&step["dt"]) as f64;
        let mut draws = 0;
        solver.resolve(
            &mut b,
            &supports,
            start,
            now,
            if step["native"] == true {
                Mode::Native
            } else {
                Mode::Legacy
            },
            &mut || {
                draws += 1;
                if draws % 2 == 1 { 0.25 } else { 0.625 }
            },
            &mut out,
        );
        for b in &b {
            out.state(b);
        }
    }
    out.output
}
pub fn direct(s: &Value) -> String {
    let hulls: Vec<_> = s["hulls"]
        .as_array()
        .unwrap()
        .iter()
        .map(|v| cvh::File::parse(v.as_str().unwrap()).unwrap())
        .collect();
    let supports: Vec<_> = hulls.iter().map(HullSupport::new).collect();
    let mut out = String::new();
    for (i, step) in s["steps"].as_array().unwrap().iter().enumerate() {
        let a = collider(&step["a"], &hulls, 0);
        let b = collider(&step["b"], &hulls, 1);
        let support = |c: &Collider<'_>| {
            c.hull
                .and_then(|h| supports.iter().find(|s| std::ptr::eq(s.file, h)))
        };
        let mut draws = 0;
        let sep = separate(
            &a,
            support(&a),
            &b,
            support(&b),
            float(&step["dt"]),
            step["equal"] == true,
            step["ha"].as_i64().unwrap() as i32,
            step["hb"].as_i64().unwrap() as i32,
            &mut || {
                draws += 1;
                if draws % 2 == 1 { 0.25 } else { 0.625 }
            },
        );
        write!(out, "{i}|direct|separate").unwrap();
        for v in [sep.position_a, sep.position_b, sep.normal] {
            bits(&mut out, v);
        }
        writeln!(out, "|{draws}").unwrap();
    }
    out
}
