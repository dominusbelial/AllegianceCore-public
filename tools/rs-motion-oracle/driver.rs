//! Proof-only script/canonical IO, shared by the offline Rust driver and tests.
use allegiance_server::{data::core_parts::Hull, sim::motion::*};
use serde_json::Value;
use std::fmt::Write;

pub fn float(v: &Value) -> f32 {
    f32::from_bits(v.as_u64().expect("f32 bits") as u32)
}
fn floats<const N: usize>(v: &Value) -> [f32; N] {
    assert_eq!(v.as_array().unwrap().len(), N);
    std::array::from_fn(|k| float(&v[k]))
}
fn hex(s: &str) -> Vec<u8> {
    (0..s.len())
        .step_by(2)
        .map(|k| u8::from_str_radix(&s[k..k + 2], 16).unwrap())
        .collect()
}
#[derive(Clone, Copy)]
pub struct Command {
    pub ship: usize,
    pub mode: u8,
    pub start: f64,
    pub stop: f64,
    pub controls: Controls,
    pub state: i32,
    pub ripcord: bool,
    pub fuel: Option<f32>,
}
impl Command {
    pub fn parse(v: &Value) -> Self {
        let [yaw, pitch, roll, throttle] = floats(&v["controls"]);
        let time =
            |key: &str| f64::from_bits(u64::from_str_radix(v[key].as_str().unwrap(), 16).unwrap());
        Self {
            ship: v["ship"].as_u64().unwrap() as usize,
            mode: match v["mode"].as_str().unwrap() {
                "execute" => 0,
                "pure" => 1,
                "turret" => 2,
                _ => panic!("mode"),
            },
            start: time("start"),
            stop: time("stop"),
            controls: Controls {
                axes: [yaw, pitch, roll],
                throttle,
            },
            state: v["state"].as_i64().unwrap() as i32,
            ripcord: v["ripcord"].as_bool().unwrap(),
            fuel: v.get("fuel").map(float),
        }
    }
}
pub struct Actor {
    pub position: Vector,
    pub k: Kinematics,
    pub i: Inputs,
    pub ab: Option<Afterburner>,
    pub fuel: f32,
    pub max_fuel: f32,
    pub energy: f32,
}
impl Actor {
    pub fn new(v: &Value) -> Self {
        let fallback = Hull::decode(&hex(v["fallback"].as_str().unwrap())).unwrap();
        let hull = v["hull"].as_str().map(|s| Hull::decode(&hex(s)).unwrap());
        let side: Option<[allegiance_server::data::core_parts::F32; 25]> =
            v.get("ga").filter(|_| v["unknownSide"] != true).map(|a| {
                std::array::from_fn(|k| {
                    allegiance_server::data::core_parts::F32(a[k].as_u64().unwrap() as u32)
                })
            });
        let h = HullStats::from_side(hull.as_ref().unwrap_or(&fallback), side.as_ref());
        let a = floats::<20>(&v["initial"]);
        let resolved = hull.as_ref().unwrap_or(&fallback);
        let ab = v.get("ab").map(|b| {
            let [max_thrust, on_rate, off_rate] = floats(b);
            let mut raw = [0_u8; 416];
            raw[376..378].copy_from_slice(&7_i16.to_le_bytes());
            raw[400..404].copy_from_slice(&max_thrust.to_le_bytes());
            raw[404..408].copy_from_slice(&on_rate.to_le_bytes());
            raw[408..412].copy_from_slice(&off_rate.to_le_bytes());
            let row = allegiance_server::data::core_parts::Part::decode(&raw).unwrap();
            let allegiance_server::data::core_parts::PartTail::Afterburner(part) = row.type_ else {
                panic!("afterburner decoder")
            };
            Afterburner::from_type(
                &part,
                side.as_ref(),
                v.get("mountedFraction").map_or(1.0, float),
            )
        });
        Self {
            position: Vector(a[0..3].try_into().unwrap()),
            k: Kinematics {
                velocity: Vector(a[3..6].try_into().unwrap()),
                orientation: Orientation(std::array::from_fn(|r| {
                    std::array::from_fn(|c| a[6 + 3 * r + c])
                })),
                turn_rates: a[15..18].try_into().unwrap(),
            },
            i: Inputs {
                controls: Controls::default(),
                state_m: 0,
                hull: h,
                afterburner_max_thrust: 0.0,
                afterburner_power: 0.0,
                ripcording: false,
            },
            ab,
            fuel: a[18].clamp(0.0, resolved.max_fuel.value()),
            max_fuel: resolved.max_fuel.value(),
            energy: a[19],
        }
    }
    pub fn apply(&mut self, c: Command) -> &'static str {
        self.i.controls = c.controls;
        self.i.state_m = c.state;
        self.i.ripcording = c.ripcord;
        if let Some(fuel) = c.fuel {
            self.fuel = fuel.clamp(0.0, self.max_fuel);
        }
        match c.mode {
            2 => {
                turret_move(c.controls, &mut self.k, c.start, c.stop);
                "ok"
            }
            1 => {
                let mut i = self.i;
                i.afterburner_max_thrust = 0.0;
                i.afterburner_power = 0.0;
                step(&i, &mut self.k, (c.stop - c.start) as f32);
                "ok"
            }
            _ => {
                if execute_move(
                    &self.i,
                    &mut self.k,
                    self.ab.as_mut(),
                    self.fuel,
                    c.start,
                    c.stop,
                )
                .is_ok()
                {
                    "ok"
                } else {
                    "invalid-time"
                }
            }
        }
    }
    pub fn dump(&self, step: usize, ship: usize, outcome: &str) -> String {
        let mut out = format!("{step}|{ship}|{outcome}");
        let mut f = |f: f32| {
            write!(out, "|{:08x}", f.to_bits()).unwrap();
        };
        for x in self
            .position
            .0
            .into_iter()
            .chain(self.k.velocity.0)
            .chain(self.k.orientation.0.into_iter().flatten())
            .chain(self.k.turn_rates)
            .chain([
                self.fuel,
                self.energy,
                self.ab.as_ref().map_or(0.0, |a| a.power),
            ])
        {
            f(x);
        }
        writeln!(
            out,
            "|{:08x}|{}|{}",
            self.i.state_m as u32,
            u8::from(self.i.ripcording),
            u8::from(self.ab.as_ref().is_some_and(|a| a.active))
        )
        .unwrap();
        out
    }
}
pub fn trace(script: &Value) -> String {
    let mut actors: Vec<_> = script["ships"]
        .as_array()
        .unwrap()
        .iter()
        .map(Actor::new)
        .collect();
    let mut out = String::new();
    for (step, v) in script["steps"].as_array().unwrap().iter().enumerate() {
        let c = Command::parse(v);
        let a = &mut actors[c.ship];
        let outcome = a.apply(c);
        out.push_str(&a.dump(step, c.ship, outcome));
    }
    out
}
