use crate::driver::{f, fb, v, vb};
use allegiance_server::sim::{
    dock::approach::{Bay, Turn},
    motion::{Controls, Orientation},
    orders::{
        legacy,
        native::{
            self as g, Cluster, Edge, Kind, Mover, Objective, Obstacle, Options, PathScratch,
            Target, Waypoints,
        },
    },
};
use serde_json::Value;
use std::fmt::Write;
pub fn kind(n: i64) -> Kind {
    match n {
        0 => Kind::Point,
        1 => Kind::Asteroid,
        2 => Kind::Station,
        3 => Kind::Ship,
        4 => Kind::Warp,
        5 => Kind::Probe,
        6 => Kind::Mine,
        _ => panic!("kind"),
    }
}
pub fn mover(x: &Value) -> Mover {
    let t = &x["turn"];
    Mover {
        position: v(&x["position"]),
        velocity: v(&x["velocity"]),
        orientation: Orientation(std::array::from_fn(|i| {
            std::array::from_fn(|j| f(&x["orientation"][i * 3 + j]))
        })),
        radius: f(&x["radius"]),
        turn: Turn {
            mass: f(&t[0]),
            max_speed: f(&t[1]),
            max_yaw: f(&t[2]),
            max_pitch: f(&t[3]),
            torque_yaw: f(&t[4]),
            torque_pitch: f(&t[5]),
            rate_yaw: f(&t[6]),
            rate_pitch: f(&t[7]),
            thrust: f(&t[8]),
        },
        max_roll: f(&x["maxRoll"]),
        torque_roll: f(&x["torqueRoll"]),
        rate_roll: f(&x["rateRoll"]),
        experimental: x["experimental"].as_bool().unwrap(),
    }
}
pub fn target(x: &Value) -> Target {
    Target {
        key: x["key"].as_i64().unwrap() as i32,
        cluster: x["cluster"].as_i64().unwrap() as i16,
        kind: kind(x["kind"].as_i64().unwrap()),
        objective: if x["objective"] == 0 {
            Objective::Goto
        } else {
            Objective::Enter
        },
        position: v(&x["position"]),
        radius: f(&x["radius"]),
        velocity: v(&x["velocity"]),
        axis: v(&x["axis"]),
        pickup: x["pickup"].as_bool().unwrap(),
        warp_destination: x["warpDestination"].as_i64().unwrap() as i16,
        present: x["present"].as_bool().unwrap(),
    }
}
pub fn obstacles(x: &Value) -> Vec<Obstacle> {
    x.as_array()
        .unwrap()
        .iter()
        .map(|x| Obstacle {
            key: x["key"].as_i64().unwrap() as i32,
            kind: kind(x["kind"].as_i64().unwrap()),
            position: v(&x["position"]),
            velocity: v(&x["velocity"]),
            radius: f(&x["radius"]),
            ignore: x["ignore"].as_bool().unwrap(),
        })
        .collect()
}
pub fn bays(x: &Value) -> Vec<Bay> {
    x.as_array()
        .unwrap()
        .iter()
        .map(|x| Bay {
            center: v(&x[0]),
            direction: v(&x[1]),
        })
        .collect()
}
pub fn options(x: &Value) -> Options {
    Options {
        dt: f(&x["dt"]),
        back: f(&x["back"]),
        want_boost: x["boost"].as_bool().unwrap(),
        dodge: x["dodge"].as_bool().unwrap(),
        active: x["active"].as_bool().unwrap(),
        pending: x["pending"].as_bool().unwrap(),
        boost_target: if x["boostTarget"].is_null() {
            None
        } else {
            Some(v(&x["boostTarget"]))
        },
    }
}
pub fn result(
    out: &mut String,
    tick: usize,
    ship: i32,
    r: g::Result,
    mask: i32,
    warp: i16,
    draws: usize,
) {
    writeln!(
        out,
        "{tick}|planner|{ship}|{mask}|{warp}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{draws}",
        fb(r.controls.axes[0]),
        fb(r.controls.axes[1]),
        fb(r.controls.axes[2]),
        fb(r.controls.throttle),
        r.buttons,
        i32::from(r.done),
        i32::from(r.want_boost),
        r.step.mask,
        r.step.bay,
        vb(r.step.goal),
        vb(r.step.facing)
    )
    .unwrap();
}
pub fn run(root: &Value) -> String {
    let mut out = String::new();
    let mut state = Waypoints::default();
    let mut work = PathScratch::default();
    for (tick, c) in root["steps"].as_array().unwrap().iter().enumerate() {
        let mover = mover(&c["mover"]);
        let target = target(&c["target"]);
        let obstacles = obstacles(&c["obstacles"]);
        let bays = bays(&c["bays"]);
        match c["op"].as_str().unwrap() {
            "route" => {
                let edges: Vec<_> = c["edges"]
                    .as_array()
                    .unwrap()
                    .iter()
                    .map(|e| Edge {
                        from: e["from"].as_i64().unwrap() as i16,
                        to: e["to"].as_i64().unwrap() as i16,
                        warp_id: e["warp"].as_i64().unwrap() as i16,
                        position: v(&e["position"]),
                        visible: e["visible"].as_bool().unwrap(),
                    })
                    .collect();
                let clusters: Vec<_> = c["clusters"]
                    .as_array()
                    .unwrap()
                    .iter()
                    .map(|c| Cluster {
                        id: c[0].as_i64().unwrap() as i16,
                        friendly: c[1].as_bool().unwrap(),
                    })
                    .collect();
                let path = g::find_path(
                    c["cluster"].as_i64().unwrap() as i16,
                    target.cluster,
                    mover.position,
                    c["coward"].as_bool().unwrap(),
                    &edges,
                    &clusters,
                    &mut work,
                );
                writeln!(out, "{tick}|path|900|{path}").unwrap();
            }
            "legacy-dock" => {
                let dt = f(&c["options"]["dt"]);
                let dt = if dt < 0.001 { 0.001 } else { dt };
                let (controls, buttons) = legacy::dock(
                    &mover,
                    target.position,
                    target.radius,
                    &bays,
                    0,
                    dt,
                    f(&c["options"]["back"]),
                );
                writeln!(
                    out,
                    "{tick}|legacy-dock|900|{}|{}|{}|{}|{buttons}",
                    fb(controls.axes[0]),
                    fb(controls.axes[1]),
                    fb(controls.axes[2]),
                    fb(controls.throttle)
                )
                .unwrap();
            }
            "legacy" => {
                let a = &c["legacy"];
                let p = &c["previous"];
                let previous = Controls {
                    axes: [f(&p[0]), f(&p[1]), f(&p[2])],
                    throttle: f(&p[3]),
                };
                let controls = legacy::steer(
                    &mover,
                    target.position,
                    f(&a[0]),
                    f(&a[1]),
                    a[2].as_bool().unwrap(),
                    previous,
                );
                let goal = legacy::dodge_goal(&mover, &obstacles);
                writeln!(
                    out,
                    "{tick}|legacy|900|{}|{}|{}|{}|{}|{}|0",
                    fb(controls.axes[0]),
                    fb(controls.axes[1]),
                    fb(controls.axes[2]),
                    fb(controls.throttle),
                    i32::from(goal.is_some()),
                    vb(goal.unwrap_or_default())
                )
                .unwrap();
            }
            _ => {
                if c["reset"].as_bool().unwrap() {
                    state.reset();
                }
                let refresh = state.refresh(c["cluster"].as_i64().unwrap() as i16, &target);
                if let Some(warp) = c["warp"].as_i64() {
                    state.set_warp(warp as i16);
                }
                writeln!(
                    out,
                    "{tick}|waypoints|900|{}|{}|{}",
                    i32::from(refresh),
                    state.mask,
                    state.warp_id
                )
                .unwrap();
                let r = g::execute(&mover, &target, &bays, &obstacles, options(&c["options"]));
                result(&mut out, tick, 900, r, state.mask, state.warp_id, 0);
            }
        }
    }
    out
}
