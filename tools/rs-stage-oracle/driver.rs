//! Proof-only script parsing and canonical formatting; stages live in the library.
use allegiance_server::{
    data::core_parts::Hull,
    sim::{
        motion::*,
        stages::{self, Event, Hook, tidi},
    },
    world::{Stage, arena::Handle},
};
use serde_json::Value;
use std::{collections::HashMap, fmt::Write};

fn time(e: &Value, key: &str, default: f64) -> f64 {
    e.get(key).map_or(default, |v| {
        f64::from_bits(u64::from_str_radix(v.as_str().unwrap(), 16).unwrap())
    })
}
fn float(e: &Value) -> f32 {
    f32::from_bits(e.as_u64().unwrap() as u32)
}
fn id(e: &Value, key: &str) -> i16 {
    e[key].as_i64().unwrap() as i16
}
fn stage(s: &str) -> Stage {
    match s {
        "starting" => Stage::Starting,
        "over" => Stage::Over,
        "notStarted" => Stage::NotStarted,
        _ => Stage::Started,
    }
}
fn hex(s: &str) -> Vec<u8> {
    (0..s.len())
        .step_by(2)
        .map(|i| u8::from_str_radix(&s[i..i + 2], 16).unwrap())
        .collect()
}
fn spawn(m: &mut stages::Mission, v: &Value) -> Handle {
    let mut model = stages::Model::new(id(v, "id"), time(v, "clock", m.last_update));
    if let Some(hull) = v.get("hull") {
        let h = Hull::decode(&hex(hull.as_str().unwrap())).unwrap();
        let a: Vec<_> = v["initial"].as_array().unwrap().iter().map(float).collect();
        model.position = Vector(a[0..3].try_into().unwrap());
        model.ship = Some(stages::ShipMotion {
            inputs: Inputs {
                controls: Controls {
                    throttle: -1.0,
                    ..Controls::default()
                },
                state_m: 0,
                hull: HullStats::from_hull(&h, [1.0; 4]),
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
    }
    model.oxygen_deadline = v.get("oxygen").map(|_| time(v, "oxygen", 0.0));
    model.docked = v["docked"] == true;
    model.dead = v["dead"] == true;
    model.parent = v.get("parent").is_some();
    if let Some(parent) = v.get("parent") {
        model.parent_docked = m
            .sectors
            .iter()
            .flat_map(|s| s.members())
            .filter_map(|&h| m.model(h))
            .any(|p| p.id == parent.as_i64().unwrap() as i16 && p.docked);
    }
    m.insert(model, v["sector"].as_u64().unwrap() as usize)
}
pub struct Recorder {
    pub tick: usize,
    pub output: String,
    hooks: Vec<(Value, bool)>,
    pub handles: Vec<Handle>,
    by_id: HashMap<i16, Handle>,
    pub tracing: bool,
}
impl Hook for Recorder {
    fn call(&mut self, m: &mut stages::Mission, e: Event) {
        if self.tracing {
            writeln!(
                self.output,
                "{}|{}|{}|{}|{:016x}|{:016x}",
                self.tick,
                e.stage,
                e.sector,
                e.object,
                e.time.to_bits(),
                e.delta.to_bits()
            )
            .unwrap();
        }
        for k in 0..self.hooks.len() {
            let (v, fired) = &self.hooks[k];
            if *fired
                || v["tick"].as_u64().unwrap() as usize != self.tick
                || v["stage"].as_str().unwrap() != e.stage
                || id(v, "sector") != e.sector
                || id(v, "object") != e.object
            {
                continue;
            }
            let v = v.clone();
            self.hooks[k].1 = true;
            let target = v
                .get("target")
                .map(|v| self.by_id[&(v.as_i64().unwrap() as i16)]);
            let si = m.sectors.iter().position(|s| s.id == e.sector);
            let op = v["op"].as_str().unwrap();
            let callback_id = target
                .and_then(|h| m.model(h).map(|m| m.id))
                .unwrap_or_else(|| {
                    v.get("token")
                        .map(|v| v.as_i64().unwrap() as i16)
                        .or_else(|| v.get("model").map(|v| id(v, "id")))
                        .unwrap_or(e.object)
                });
            if self.tracing {
                writeln!(
                    self.output,
                    "{}|callback.{}|{}|{}|{:016x}|{:016x}",
                    self.tick,
                    op,
                    e.sector,
                    callback_id,
                    e.time.to_bits(),
                    e.delta.to_bits()
                )
                .unwrap();
            }
            match op {
                "remove" => {
                    m.remove(si.unwrap(), target.unwrap());
                }
                "add" => m.add(si.unwrap(), target.unwrap()),
                "move" => {
                    m.transfer(
                        si.unwrap(),
                        v["to"].as_u64().unwrap() as usize,
                        target.unwrap(),
                    );
                }
                "spawn" => {
                    let h = spawn(m, &v["model"]);
                    self.handles.push(h);
                    self.by_id.insert(id(&v["model"], "id"), h);
                }
                "stop" => m.model_mut(target.unwrap()).unwrap().plot_stopped = true,
                "unstop" => m.model_mut(target.unwrap()).unwrap().plot_stopped = false,
                "clock" => {
                    m.model_mut(target.unwrap()).unwrap().last_update = time(&v, "time", 0.0)
                }
                "schedule" => m.sectors[si.unwrap()].schedule(stages::Timer {
                    deadline: time(&v, "time", 0.0),
                    token: id(&v, "token"),
                }),
                "stage" => m.stage = stage(v["value"].as_str().unwrap()),
                "active" => m.sectors[si.unwrap()].active = v["value"].as_bool().unwrap(),
                "nest" => m.update_sector(si.unwrap(), time(&v, "time", 0.0), self),
                op => panic!("unknown hook {op}"),
            }
        }
    }
}
pub struct Harness {
    pub mission: stages::Mission,
    pub recorder: Recorder,
    pub tidi: tidi::Controller,
    now: f64,
    enabled: bool,
}
impl Harness {
    pub fn new(v: &Value) -> Self {
        let mut m = stages::Mission::new(0.0, 512);
        m.native_ship_phases = v["native"].as_bool().unwrap();
        m.next_payday = time(v, "nextPayday", 0.0);
        m.countdown_duration = time(v, "countdown", 0.0) as f32;
        m.countdown_start = time(v, "countdownStart", 0.0);
        m.native_collision_queue = v["queue"].as_bool().unwrap();
        m.sides = v["sides"]
            .as_array()
            .unwrap()
            .iter()
            .map(|v| v.as_i64().unwrap() as i16)
            .collect();
        m.sectors = (0..v["sectors"].as_u64().unwrap() as i16)
            .map(|id| stages::Sector::new(id, 0.0, 512))
            .collect();
        let mut recorder = Recorder {
            tick: 0,
            output: String::new(),
            handles: Vec::new(),
            by_id: HashMap::new(),
            hooks: v["hooks"]
                .as_array()
                .unwrap()
                .iter()
                .map(|v| (v.clone(), false))
                .collect(),
            tracing: true,
        };
        for spec in v["models"].as_array().unwrap() {
            let h = spawn(&mut m, spec);
            recorder.handles.push(h);
            recorder.by_id.insert(id(spec, "id"), h);
        }
        for t in v["timers"].as_array().unwrap() {
            m.sectors[t["sector"].as_u64().unwrap() as usize].schedule(stages::Timer {
                deadline: time(t, "time", 0.0),
                token: id(t, "token"),
            });
        }
        Self {
            mission: m,
            recorder,
            tidi: tidi::Controller::new(tidi::Params::new(0.05)),
            now: 0.0,
            enabled: true,
        }
    }
    pub fn tick(&mut self, t: &Value) {
        let m = &mut self.mission;
        let r = &mut self.recorder;
        if t.get("countdown").is_some() {
            m.countdown_duration = time(t, "countdown", 0.0) as f32;
        }
        if t.get("countdownStart").is_some() {
            m.countdown_start = time(t, "countdownStart", 0.0);
        }
        for &h in &r.handles {
            if let Some(m) = m.model_mut(h) {
                m.plot_stopped = false;
            }
        }
        if let Some(v) = t.get("native") {
            m.native_ship_phases = v.as_bool().unwrap();
        }
        if let Some(v) = t.get("queue") {
            m.native_collision_queue = v.as_bool().unwrap();
        }
        if let Some(v) = t.get("stage") {
            m.stage = stage(v.as_str().unwrap());
        }
        if let Some(v) = t.get("tidi") {
            self.enabled = v.as_bool().unwrap();
        }
        if t.get("manual").is_some() {
            self.tidi.set_manual(time(t, "manual", 0.0));
        }
        if t.get("clear").is_some() {
            self.tidi.clear_manual();
        }
        if let Some(controls) = t.get("controls") {
            for c in controls.as_array().unwrap() {
                let s = m
                    .model_mut(r.by_id[&id(c, "id")])
                    .unwrap()
                    .ship
                    .as_mut()
                    .unwrap();
                s.inputs.controls = Controls {
                    axes: std::array::from_fn(|k| float(&c["values"][k])),
                    throttle: float(&c["values"][3]),
                };
                s.inputs.state_m = c["state"].as_i64().unwrap() as i32;
            }
        }
        let mut outcome = "ok";
        if t["pause"] == true {
            r.call(
                m,
                Event {
                    stage: "paused",
                    sector: -1,
                    object: -1,
                    time: self.now,
                    delta: 0.0,
                },
            );
        } else {
            self.now += time(t, "dt", 0.05) * if self.enabled { self.tidi.scale } else { 1.0 };
            outcome = match m.update(self.now, r) {
                Ok(()) => "ok",
                Err(stages::ClockError::Backwards) => "backwards",
                Err(stages::ClockError::TenMinutes) => "tenMinutes",
            };
            if self.enabled {
                self.tidi
                    .observe(time(t, "cost", 0.02), time(t, "wall", 0.05));
            }
        }
        if r.tracing {
            writeln!(
                r.output,
                "{}|clock|-1|-1|{:016x}|{:016x}|{:016x}|{:016x}|{}|{}|{:016x}|{}",
                r.tick,
                self.now.to_bits(),
                m.last_update.to_bits(),
                self.tidi.scale.to_bits(),
                self.tidi.smoothed_cost.to_bits(),
                u8::from(self.tidi.engaged),
                u8::from(self.tidi.manual),
                m.next_payday.to_bits(),
                outcome
            )
            .unwrap();
            for s in &m.sectors {
                write!(
                    r.output,
                    "{}|sectorState|{}|-1|{:016x}|{}|{}|",
                    r.tick,
                    s.id,
                    s.last_update.to_bits(),
                    s.updates,
                    u8::from(s.cluster_update_due)
                )
                .unwrap();
                for (k, &h) in s.members().iter().enumerate() {
                    if k > 0 {
                        r.output.push(',');
                    }
                    write!(r.output, "{}", m.model(h).unwrap().id).unwrap();
                }
                r.output.push('\n');
            }
            for &h in &r.handles {
                let Some(model) = m.model(h) else {
                    continue;
                };
                let si = m
                    .sectors
                    .iter()
                    .find(|s| s.contains(h))
                    .map_or(-1, |s| s.id);
                write!(
                    r.output,
                    "{}|state|{}|{}|{:016x}",
                    r.tick,
                    si,
                    model.id,
                    model.last_update.to_bits()
                )
                .unwrap();
                for f in model.position.0 {
                    write!(r.output, "|{:08x}", f.to_bits()).unwrap();
                }
                if let Some(ship) = &model.ship {
                    for f in ship
                        .kinematics
                        .velocity
                        .0
                        .into_iter()
                        .chain(ship.kinematics.orientation.0.into_iter().flatten())
                        .chain(ship.kinematics.turn_rates)
                    {
                        write!(r.output, "|{:08x}", f.to_bits()).unwrap();
                    }
                }
                r.output.push('\n');
            }
        }
        r.tick += 1;
    }
    #[allow(dead_code)] // benchmark entrypoint, also compiled by the golden test
    pub fn benchmark_step(&mut self, period: f64, cost: f64, wall: f64) {
        self.now += period * self.tidi.scale;
        self.mission.update(self.now, &mut self.recorder).unwrap();
        self.tidi.observe(cost, wall);
        self.recorder.tick += 1;
    }
    #[allow(dead_code)] // benchmark entrypoint, also compiled by the golden test
    pub fn disable_tracing(&mut self) {
        self.recorder.tracing = false;
        self.recorder.hooks.clear();
    }
}
pub fn trace(script: &Value) -> String {
    let mut h = Harness::new(script);
    for t in script["ticks"].as_array().unwrap() {
        h.tick(t);
    }
    assert!(
        h.recorder.hooks.iter().all(|(_, fired)| *fired),
        "script callback never executed"
    );
    h.recorder.output
}
