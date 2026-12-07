//! Proof-only input decoding/canonical text. The production algorithm is in
//! collision::broadphase; no pair generation lives in this adapter.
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
fn scalar_fields(c: &Collider<'_>) -> String {
    let mut out = String::new();
    for v in [
        c.original_radius,
        c.desired_radius,
        c.scale,
        c.effective_radius,
    ]
    .into_iter()
    .chain(c.ellipse_equation)
    .chain(c.position.0)
    .chain(c.velocity.0)
    .chain(c.step_start)
    .chain(c.step_stop)
    .chain(c.bounds_min)
    .chain(c.bounds_max)
    {
        write!(out, "|{:08x}", v.to_bits()).unwrap();
    }
    write!(out, "|{}|{}", c.true_shape, c.shape).unwrap();
    out
}
pub fn dump(
    step: usize,
    label: &str,
    c: &[Collider<'_>],
    f: Filter,
    enabled: bool,
    control: bool,
) -> String {
    let mut out = String::new();
    if control {
        for c in c {
            writeln!(out, "{step}|{label}|{}{}", c.ordinal, scalar_fields(c)).unwrap();
        }
        writeln!(out, "{step}|{label}|count|{}", c.len()).unwrap();
        return out;
    }
    let mut bp = Broadphase::new(c.len(), 0);
    let pairs = if enabled {
        bp.generate(c, f).to_vec()
    } else {
        Vec::new()
    };
    let algorithm = match bp.algorithm {
        Algorithm::Empty => "empty",
        Algorithm::Sparse => "sparse",
        Algorithm::Dense => "dense",
    };
    let mut all = Broadphase::default();
    let all_count = all.generate(c, Filter::All).len();
    let mut brute = Vec::new();
    if enabled {
        for i in 0..c.len() {
            for j in i + 1..c.len() {
                if f.accepts(&c[i], &c[j]) && overlap(&c[i], &c[j]) {
                    brute.push((i, j));
                }
            }
        }
    }
    writeln!(
        out,
        "{step}|{label}|summary|{}|{}|{all_count}|{algorithm}|{}|{}|{}|{}",
        c.len(),
        pairs.len(),
        bp.axis,
        bp.covering,
        usize::from(enabled),
        brute.len()
    )
    .unwrap();
    for c in c {
        write!(
            out,
            "{step}|{label}|collider|{}|{}|{}|{}|{}|{}{}",
            c.ordinal,
            c.object,
            c.kind as u8,
            c.category,
            c.mask,
            usize::from(c.is_static),
            scalar_fields(c)
        )
        .unwrap();
        for row in c.orientation.0 {
            for v in row {
                write!(out, "|{:08x}", v.to_bits()).unwrap();
            }
        }
        writeln!(out, "|{}", c.hull.map_or(-1, |h| h.hulls.len() as i32)).unwrap();
    }
    for (k, (i, j)) in pairs.into_iter().enumerate() {
        writeln!(out, "{step}|{label}|pair|{k}|{i}|{j}").unwrap();
    }
    for (k, (i, j)) in brute.into_iter().enumerate() {
        writeln!(out, "{step}|{label}|brute|{k}|{i}|{j}").unwrap();
    }
    out
}
pub fn trace(script: &Value, control: bool) -> String {
    let hulls: Vec<_> = script["hulls"]
        .as_array()
        .unwrap()
        .iter()
        .map(|v| cvh::File::parse(v.as_str().unwrap()).unwrap())
        .collect();
    let mut out = String::new();
    let mut formed = Formation::new(0);
    for (step, s) in script["steps"].as_array().unwrap().iter().enumerate() {
        if script["mode"] == "colliders" {
            let mut c: Vec<_> = s["colliders"]
                .as_array()
                .unwrap()
                .iter()
                .enumerate()
                .map(|(i, v)| collider(v, &hulls, i))
                .collect();
            for c in &mut c {
                c.set_step(s.get("start").map_or(0.0, float), float(&s["dt"]));
            }
            out += &dump(
                step,
                s["filter"].as_str().unwrap(),
                &c,
                filter(s["filter"].as_str().unwrap()),
                true,
                control,
            );
        } else {
            let mut models: Vec<_> = s["models"]
                .as_array()
                .unwrap()
                .iter()
                .map(|v| body(v, &hulls))
                .collect();
            if let Some(ops) = s["ops"].as_array() {
                let originals = models.clone();
                for op in ops {
                    let id = op["id"].as_u64().unwrap();
                    if op["op"] == "remove" {
                        if let Some(i) = models.iter().position(|b| b.object == id) {
                            models.remove(i);
                        }
                    } else {
                        models.push(originals.iter().find(|b| b.object == id).unwrap().clone());
                    }
                }
            }
            let rocks: Vec<_> = s["rocks"]
                .as_array()
                .unwrap()
                .iter()
                .map(|v| body(v, &hulls))
                .collect();
            let stations: Vec<_> = s["stations"]
                .as_array()
                .unwrap()
                .iter()
                .map(|v| body(v, &hulls))
                .collect();
            for p in s["passes"].as_array().unwrap() {
                let label = p.as_str().unwrap();
                let p = pass(label);
                formed.build(
                    p,
                    &models,
                    &rocks,
                    &stations,
                    s.get("nativeTime").map_or(0.0, time),
                );
                formed.set_step(p, float(&s["dt"]));
                out += &dump(
                    step,
                    label,
                    &formed.colliders,
                    p.filter(),
                    formed.detection_enabled,
                    control,
                );
            }
        }
    }
    out
}
