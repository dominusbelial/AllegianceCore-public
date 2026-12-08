//! Drives the fixed H36 stage API using every clock/control from its live fixture.
use super::driver;
use allegiance_server::{
    collision::{
        broadphase::*,
        contacts::{Body as ContactBody, Contacts, Mode},
    },
    data::core_parts::Hull,
    sim::{
        motion::*,
        stages::{self, Event, tidi},
    },
};
use serde_json::Value;
use std::collections::HashMap;
pub fn trace(s: &Value) -> String {
    let mut m = stages::Mission::new(0.0, 32);
    m.native_ship_phases = true;
    m.native_collision_queue = true;
    m.sides = s["sides"]
        .as_array()
        .unwrap()
        .iter()
        .map(|v| v.as_i64().unwrap() as i16)
        .collect();
    m.sectors = (0..s["sectors"].as_u64().unwrap())
        .map(|i| stages::Sector::new(i as i16, 0.0, 32))
        .collect();
    let mut by_id = HashMap::new();
    let mut sizes = HashMap::new();
    let mut masses = HashMap::new();
    let mut hp = HashMap::new();
    for v in s["models"].as_array().unwrap() {
        let text = v["hull"].as_str().unwrap();
        let raw: Vec<_> = (0..text.len())
            .step_by(2)
            .map(|i| u8::from_str_radix(&text[i..i + 2], 16).unwrap())
            .collect();
        let hull = Hull::decode(&raw).unwrap();
        let a: Vec<_> = v["initial"]
            .as_array()
            .unwrap()
            .iter()
            .map(driver::float)
            .collect();
        let mut model = stages::Model::new(v["id"].as_i64().unwrap() as i16, 0.0);
        model.position = Vector(a[..3].try_into().unwrap());
        model.ship = Some(stages::ShipMotion {
            inputs: Inputs {
                controls: Controls {
                    throttle: -1.0,
                    ..Controls::default()
                },
                hull: HullStats::from_hull(&hull, [1.0; 4]),
                state_m: 0,
                afterburner_max_thrust: 0.0,
                afterburner_power: 0.0,
                ripcording: false,
            },
            kinematics: Kinematics {
                velocity: Vector(a[3..6].try_into().unwrap()),
                orientation: Orientation(std::array::from_fn(|r| {
                    std::array::from_fn(|c| a[6 + 3 * r + c])
                })),
                turn_rates: a[15..18].try_into().unwrap(),
            },
            afterburner: None,
            fuel: 0.0,
        });
        let h = m.insert(model, v["sector"].as_u64().unwrap() as usize);
        by_id.insert(v["id"].as_u64().unwrap(), h);
        masses.insert(h, hull.mass.value());
        hp.insert(
            h,
            s.get("contactHp")
                .map_or(hull.hit_points.value(), driver::float),
        );
        sizes.insert(
            h,
            s.get("expandedRadius")
                .map_or(hull.length.value(), |r| driver::float(r) * 2.),
        );
    }
    let mut now = 0.0;
    let mut tidi = tidi::Controller::new(tidi::Params::new(0.05));
    let walls: Vec<_> = s
        .get("walls")
        .and_then(Value::as_array)
        .map_or_else(Vec::new, |a| {
            a.iter()
                .map(|v| {
                    (
                        v["sector"].as_u64().unwrap() as usize,
                        Body::new(
                            v["id"].as_u64().unwrap(),
                            driver::kind(&v["kind"]),
                            driver::vector(&v["position"]),
                            Vector::ZERO,
                            driver::float(&v["radius"]),
                        ),
                    )
                })
                .collect()
        });
    let mut motion_times = vec![0.0; m.sectors.len()];
    let mut previous_times = motion_times.clone();
    let mut starts = HashMap::new();
    let mut formed = Formation::new(32);
    let mut output = driver::Trace {
        ships: by_id.keys().copied().collect(),
        ..driver::Trace::default()
    };
    let mut contacts = Contacts::default();
    let mut solved = HashMap::new();
    let mut draws = 0;
    for (tick, t) in s["ticks"].as_array().unwrap().iter().enumerate() {
        for c in t["controls"].as_array().unwrap() {
            let ship = m
                .model_mut(by_id[&c["id"].as_u64().unwrap()])
                .unwrap()
                .ship
                .as_mut()
                .unwrap();
            ship.inputs.controls = Controls {
                axes: std::array::from_fn(|k| driver::float(&c["values"][k])),
                throttle: driver::float(&c["values"][3]),
            };
            ship.inputs.state_m = c["state"].as_i64().unwrap() as i32;
        }
        now += driver::time(&t["dt"]) * tidi.scale;
        m.update(now, &mut |m: &mut stages::Mission, e: Event| {
            let Some(si) = m.sectors.iter().position(|s| s.id == e.sector) else {
                return;
            };
            if e.stage == "prepare" {
                motion_times[si] = previous_times[si];
                previous_times[si] = e.time;
            }
            if e.stage == "model" {
                for &h in m.sectors[si].members() {
                    if m.model(h).is_some_and(|m| m.id == e.object) {
                        starts.insert(h, m.model(h).unwrap().last_update);
                    }
                }
            }
            if e.stage == "warpBombs" {
                // H36 still contains its placeholder final movement. The contact
                // owner has already integrated the exact tail; replace that
                // placeholder result at the immediate next synchronous hook.
                for (&h, &p) in &solved {
                    if m.model(h).is_some_and(|m| m.sector == Some(si)) {
                        m.model_mut(h).unwrap().position = p;
                    }
                }
            }
            if e.stage == "resolutionBoundary" {
                output.tick = tick;
                output.label = format!("live.{}", e.sector);
                for &h in m.sectors[si].members() {
                    let model = m.model(h).unwrap();
                    let ship = model.ship.unwrap();
                    let c = Collider::new(
                        model.id as u64,
                        Kind::Ship,
                        model.position,
                        ship.kinematics.velocity,
                        None,
                        sizes[&h] * 0.5,
                        false,
                    );
                    output.state(&ContactBody::new(c));
                }
                for (_, w) in walls.iter().filter(|(sector, _)| *sector == si) {
                    output.state(&ContactBody::new(Collider::new(
                        w.object,
                        w.kind,
                        w.position,
                        Vector::ZERO,
                        None,
                        w.size,
                        true,
                    )));
                }
            }
            if e.stage != "collisionQueue" {
                return;
            }
            let handles = m.sectors[si].members().to_vec();
            let bodies: Vec<_> = handles
                .iter()
                .filter_map(|&h| {
                    let model = m.model(h)?;
                    let ship = model.ship?;
                    let mut b = Body::new(
                        model.id as u64,
                        Kind::Ship,
                        model.position,
                        ship.kinematics.velocity,
                        sizes[&h],
                    );
                    b.orientation = ship.kinematics.orientation;
                    b.dead = model.dead;
                    b.docked = model.docked;
                    b.parent = model.parent;
                    b.in_sector = model.sector == Some(si);
                    b.movement_start = starts.get(&h).copied().unwrap_or(model.last_update);
                    Some(b)
                })
                .collect();
            let rocks: Vec<_> = walls
                .iter()
                .filter(|(sector, b)| *sector == si && b.kind == Kind::Asteroid)
                .map(|(_, b)| b.clone())
                .collect();
            let stations: Vec<_> = walls
                .iter()
                .filter(|(sector, b)| *sector == si && b.kind == Kind::Station)
                .map(|(_, b)| b.clone())
                .collect();
            formed.build(Pass::Native, &bodies, &rocks, &stations, motion_times[si]);
            let mut cb: Vec<_> = formed
                .colliders
                .iter()
                .map(|c| {
                    let mut c = c.clone();
                    if c.kind != Kind::Ship {
                        let mut b = ContactBody::new(c);
                        b.hp = 1000.;
                        return b;
                    }
                    let source = bodies.iter().find(|b| b.object == c.object).unwrap();
                    // Formation supplies the conservative backwards extension; the
                    // contact owner takes actual creation-time positions.
                    c.position = source.position;
                    let mut b = ContactBody::new(c);
                    b.mass = masses[&handles
                        .iter()
                        .copied()
                        .find(|&h| m.model(h).unwrap().id as u64 == b.collider.object)
                        .unwrap()];
                    b.hp = hp[&handles
                        .iter()
                        .copied()
                        .find(|&h| m.model(h).unwrap().id as u64 == b.collider.object)
                        .unwrap()];
                    b.side = s["contactSide"].as_i64().map(|x| x as i16);
                    b.movement_start = source.movement_start;
                    b
                })
                .collect();
            output.tick = tick;
            output.label = format!("live.{}", e.sector);
            contacts.resolve(
                &mut cb,
                &[],
                motion_times[si],
                e.time,
                Mode::Native,
                &mut || {
                    draws += 1;
                    if draws % 2 == 1 { 0.25 } else { 0.625 }
                },
                &mut output,
            );
            for b in cb {
                if b.collider.kind != Kind::Ship {
                    continue;
                }
                let h = handles
                    .iter()
                    .copied()
                    .find(|&h| m.model(h).unwrap().id as u64 == b.collider.object)
                    .unwrap();
                let model = m.model_mut(h).unwrap();
                model.position = b.collider.position;
                model.ship.as_mut().unwrap().kinematics.velocity = b.collider.velocity;
                solved.insert(h, model.position);
            }
        })
        .unwrap();
        tidi.observe(driver::time(&t["cost"]), driver::time(&t["wall"]));
    }
    output.output
}
