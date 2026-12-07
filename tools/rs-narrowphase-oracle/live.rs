//! Drives the fixed H36 stage API using every clock/control from its live fixture.
use super::driver;
use allegiance_server::{
    collision::broadphase::*,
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
        sizes.insert(h, hull.length.value());
    }
    let mut now = 0.0;
    let mut tidi = tidi::Controller::new(tidi::Params::new(0.05));
    let mut motion_times = vec![0.0; m.sectors.len()];
    let mut previous_times = motion_times.clone();
    let mut starts = HashMap::new();
    let mut formed = Formation::new(32);
    let mut output = String::new();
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
            if e.stage != "collisionQueue" {
                return;
            }
            let bodies: Vec<_> = m.sectors[si]
                .members()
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
            formed.build(Pass::Native, &bodies, &[], &[], motion_times[si]);
            formed.set_step(Pass::Native, e.delta as f32);
            output += &driver::dump(
                tick,
                &format!("native.{}", e.sector),
                &formed.colliders,
                Filter::Native,
                true,
                e.delta as f32,
                &[],
            );
            if let Some(radius) = s.get("expandedRadius") {
                let expanded: Vec<_> = formed
                    .colliders
                    .iter()
                    .map(|c| {
                        let mut expanded = Collider::new(
                            c.object,
                            c.kind,
                            c.position,
                            c.velocity,
                            None,
                            driver::float(radius),
                            c.is_static,
                        );
                        expanded.ordinal = c.ordinal;
                        expanded.orientation = c.orientation;
                        expanded.set_step(0.0, e.delta as f32);
                        expanded
                    })
                    .collect();
                output += &driver::dump(
                    tick,
                    &format!("radius32.{}", e.sector),
                    &expanded,
                    Filter::Native,
                    true,
                    e.delta as f32,
                    &[],
                );
            }
        })
        .unwrap();
        tidi.observe(driver::time(&t["cost"]), driver::time(&t["wall"]));
    }
    output
}
