//! Proof-only input decoding/canonical text. The production algorithm is in
//! collision::broadphase; no pair generation lives in this adapter.
use allegiance_server::collision::narrowphase::*;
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
pub fn body<'a>(v: &Value, hulls: &'a [cvh::File<'a>]) -> Body<'a> {
    let mut b = Body::new(
        v["id"].as_u64().unwrap(),
        kind(&v["kind"]),
        vector(&v["position"]),
        vector(&v["velocity"]),
        float(&v["size"]),
    );
    b.orientation = orientation(&v["orientation"]);
    b.hull = v["hull"].as_u64().map(|i| &hulls[i as usize]);
    b.cached_ship_hull = v["cachedHull"].as_u64().map(|i| &hulls[i as usize]);
    b.dead = v["dead"] == true;
    b.docked = v["docked"] == true;
    b.parent = v["parent"] == true;
    b.has_mission = v["mission"] != false;
    b.in_sector = v["inSector"] != false;
    b.member = v["member"] != false;
    b.rescue_pending = v["rescue"] == true;
    b.valid_position = v["validPosition"] != false;
    b.movement_start = v.get("movementStart").map_or(0.0, time);
    b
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
fn bits(out: &mut String, v: Vector) {
    for x in v.0 {
        write!(out, "|{:08x}", x.to_bits()).unwrap();
    }
}
#[allow(clippy::too_many_arguments)]
pub fn dump(
    step: usize,
    label: &str,
    c: &[Collider<'_>],
    f: Filter,
    enabled: bool,
    dt: f32,
    supports: &[HullSupport<'_>],
) -> String {
    let mut out = String::new();
    let mut bp = Broadphase::default();
    let pairs = if enabled { bp.generate(c, f) } else { &[] };
    writeln!(out, "{step}|{label}|summary|{}|{}", c.len(), pairs.len()).unwrap();
    let support = |body: &Collider<'_>| {
        body.hull
            .and_then(|h| supports.iter().find(|s| std::ptr::eq(s.file, h)))
    };
    for (k, &(i, j)) in pairs.iter().enumerate() {
        let a = &c[i];
        let b = &c[j];
        let sa = support(a);
        let sb = support(b);
        let t = if dt == 0.0 {
            test_boundary_pair(a, sa, b, sb)
        } else {
            test_pair(a, sa, b, sb, dt).unwrap()
        };
        write!(
            out,
            "{step}|{label}|pair|{k}|{i}|{j}|{}|{:08x}|{}|{}",
            u8::from(t.found),
            t.time.to_bits(),
            t.shape_a,
            t.shape_b
        )
        .unwrap();
        if let Some(w) = impact_witness(a, sa, b, sb, t) {
            bits(&mut out, w.normal);
            bits(&mut out, w.point_a);
            bits(&mut out, w.point_b);
        }
        out.push('\n');
    }
    if dt > 0.0 && c.len() >= 2 && enabled {
        let mut np = Narrowphase::default();
        np.detect(c, pairs, supports, dt).unwrap();
        let mut hits: Vec<_> = np.results().iter().filter(|r| r.test.found).collect();
        hits.sort_by(|a, b| {
            a.test
                .time
                .partial_cmp(&b.test.time)
                .unwrap()
                .then_with(|| a.pair.cmp(&b.pair))
        });
        writeln!(
            out,
            "{step}|{label}|cache|{}|{}",
            np.geometric_pair_tests,
            hits.len()
        )
        .unwrap();
        for h in hits {
            writeln!(
                out,
                "{step}|{label}|hit|{}|{}|{:08x}|{}|{}",
                h.pair.0,
                h.pair.1,
                h.test.time.to_bits(),
                h.test.shape_a,
                h.test.shape_b
            )
            .unwrap();
        }
    }
    out
}
pub fn trace(script: &Value) -> String {
    if script["mode"] == "simplex" {
        return simplex_trace(script);
    }
    let hulls: Vec<_> = script["hulls"]
        .as_array()
        .unwrap()
        .iter()
        .map(|v| cvh::File::parse(v.as_str().unwrap()).unwrap())
        .collect();
    let supports: Vec<_> = hulls.iter().map(HullSupport::new).collect();
    let mut out = String::new();
    for (step, s) in script["steps"].as_array().unwrap().iter().enumerate() {
        let mut c: Vec<_> = s["colliders"]
            .as_array()
            .unwrap()
            .iter()
            .enumerate()
            .map(|(i, v)| collider(v, &hulls, i))
            .collect();
        let dt = float(&s["dt"]);
        for c in &mut c {
            c.set_step(0.0, dt);
        }
        let label = s["filter"].as_str().unwrap();
        out += &dump(step, label, &c, filter(label), true, dt, &supports);
    }
    out
}

fn simplex_trace(script: &Value) -> String {
    let mut out = String::new();
    for (step, s) in script["steps"].as_array().unwrap().iter().enumerate() {
        let mut points = [Vector::ZERO; 4];
        let input = s["points"].as_array().unwrap();
        for (i, v) in input.iter().enumerate() {
            points[i] = vector(v);
        }
        let (count, cp, ids) = closest_simplex(input.len(), &points);
        write!(out, "{step}|johnson|simplex|{count}").unwrap();
        bits(&mut out, cp);
        if count < 4 {
            for id in ids.iter().take(count) {
                write!(out, "|{id}").unwrap();
            }
        }
        out.push('\n');
    }
    out
}
