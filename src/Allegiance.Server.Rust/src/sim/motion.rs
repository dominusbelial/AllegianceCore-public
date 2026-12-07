//! Exact scalar C# ShipKinematics/Ship.ExecuteMove port (RS-H35).
//!
//! Native Igc/shipIGC.cpp:2852-3054; expression width/order follows the live
//! C# oracle, including its non-increasing-time exception policy. This module
//! owns no world membership, position integration, equipment fuel pass or IO.
//! One simulation owner supplies resolved cold hull/side values and mutable
//! inline state; the step performs no allocation. RS-H36 owns stage ordering.
mod vector;
use crate::data::core_parts::{F32, Hull};
pub use vector::{Orientation, Vector};

/// Frozen C# ShipControlState.cs values. Native Igc/igc.h:803-835 defines
/// coast=4 through afterburner=512; this C# port uses coast=8 through
/// afterburner=1024. Preserve the unchanged C# client/server contract here;
/// the pre-existing native discrepancy is explicit in the parity CSV/report.
pub mod buttons {
    pub const COAST: i32 = 8;
    pub const BACKWARD: i32 = 16;
    pub const FORWARD: i32 = 32;
    pub const LEFT: i32 = 64;
    pub const RIGHT: i32 = 128;
    pub const UP: i32 = 256;
    pub const DOWN: i32 = 512;
    pub const AFTERBURNER: i32 = 1024;
    pub const MOVE: i32 = LEFT | RIGHT | UP | DOWN | FORWARD | BACKWARD;
}

#[derive(Clone, Copy, Debug, Default)]
pub struct Controls {
    pub axes: [f32; 3],
    pub throttle: f32,
}

/// Already-effective stats; mass remains hull mass (C# Ship.Mass).
#[derive(Clone, Copy, Debug)]
pub struct HullStats {
    pub thrust: f32,
    pub max_speed: f32,
    pub mass: f32,
    pub side_multiplier: f32,
    pub back_multiplier: f32,
    pub max_turn_rates: [f32; 3],
    pub turn_torques: [f32; 3],
}
impl HullStats {
    /// Native MyHullType GA products: Igc/shipIGC.cpp:4529-4542. The four
    /// factors are c_gaThrust, c_gaMaxSpeed, c_gaTurnRate, c_gaTurnTorque.
    /// The caller resolves the side (identity for sideless C# ships).
    pub fn from_hull(h: &Hull, ga: [f32; 4]) -> Self {
        Self {
            thrust: h.thrust.value() * ga[0],
            max_speed: h.speed.value() * ga[1],
            mass: h.mass.value(),
            side_multiplier: h.side_multiplier.value(),
            back_multiplier: h.back_multiplier.value(),
            max_turn_rates: h.max_turn_rates.map(|v| v.value() * ga[2]),
            turn_torques: h.turn_torques.map(|v| v.value() * ga[3]),
        }
    }
    /// Read the four named indexes directly from H19's immutable side/civ
    /// table shape. Missing/unresolved sides have identity factors, exactly
    /// C# Ship.SideGlobalAttributes (Igc/igc.h:585-589 for the indexes).
    pub fn from_side(h: &Hull, ga: Option<&[F32; 25]>) -> Self {
        let factors = ga.map_or([1.0; 4], |g| {
            [g[1].value(), g[0].value(), g[2].value(), g[3].value()]
        });
        Self::from_hull(h, factors)
    }
    /// Missing IDs use an explicitly resolved fallback hull, never invented
    /// numerical limits. Selection remains the caller's C#-equivalent policy.
    pub fn resolve(h: Option<&Hull>, fallback: &Hull, ga: [f32; 4]) -> Self {
        Self::from_hull(h.unwrap_or(fallback), ga)
    }
}
#[derive(Clone, Copy, Debug)]
pub struct Inputs {
    pub controls: Controls,
    pub state_m: i32,
    pub hull: HullStats,
    pub afterburner_max_thrust: f32,
    pub afterburner_power: f32,
    pub ripcording: bool,
}
#[derive(Clone, Copy, Debug, Default)]
pub struct Kinematics {
    pub velocity: Vector,
    pub orientation: Orientation,
    pub turn_rates: [f32; 3],
}

/// Igc/shipIGC.h:542-549. No additional speed clamp.
pub fn torque_multiplier(velocity: Vector, max_speed: f32) -> f32 {
    let fraction = velocity.length() / max_speed;
    0.50 + (1.0 - 0.50) * 2.0 * fraction / (fraction + 1.0)
}

/// Pure step; like ShipKinematics.Step it does not validate dt or move position.
/// Use execute_move for the public Ship.ExecuteMove time contract.
pub fn step(i: &Inputs, s: &mut Kinematics, dt: f32) {
    let h = i.hull;
    let thrust = h.thrust;
    let thrust2 = thrust * thrust;
    let thrust_to_velocity = dt / h.mass;
    // Igc/shipIGC.cpp:2885-2910: spherical controls, torque-limited ramp.
    if !i.ripcording {
        let [yaw, pitch, roll] = i.controls.axes;
        let l = yaw * yaw + pitch * pitch + roll * roll;
        let l = if l > 1.0 { 1.0 / l.sqrt() } else { 1.0 };
        let tm = torque_multiplier(s.velocity, h.max_speed) * thrust_to_velocity;
        for k in 0..3 {
            let desired = i.controls.axes[k] * l * h.max_turn_rates[k];
            let max_delta = tm * h.turn_torques[k];
            if desired < s.turn_rates[k] - max_delta {
                s.turn_rates[k] -= max_delta;
            } else if desired > s.turn_rates[k] + max_delta {
                s.turn_rates[k] += max_delta;
            } else {
                s.turn_rates[k] = desired;
            }
        }
    }
    integrate_orientation(s, dt);
    let backward = s.orientation.backward();
    let speed = s.velocity.length();
    // Igc/shipIGC.cpp:2926-2934: f64 exp and division, cast once to f32.
    let f = (-(thrust) as f64 * thrust_to_velocity as f64 / h.max_speed as f64).exp();
    let mut drag = s.velocity * ((1.0 - f) / thrust_to_velocity as f64) as f32;
    let after = i.state_m & buttons::AFTERBURNER != 0;
    let ratio = if after {
        i.afterburner_max_thrust / thrust
    } else {
        0.0
    };
    if i.afterburner_power != 0.0 {
        drag = drag + backward * (i.afterburner_power * i.afterburner_max_thrust);
    }
    // Igc/shipIGC.cpp:2961-3037: manual, vector lock, cruise and thrust clip.
    let mut engine = Vector::ZERO;
    if !i.ripcording {
        let local = if i.state_m & buttons::MOVE != 0 {
            let bit = |b| if i.state_m & b != 0 { 1 } else { 0 };
            let x = -bit(buttons::LEFT) + bit(buttons::RIGHT);
            let y = -bit(buttons::DOWN) + bit(buttons::UP);
            let z = bit(buttons::BACKWARD) - bit(buttons::FORWARD);
            if x != 0 || y != 0 || z != 0 {
                Vector([thrust * x as f32, thrust * y as f32, thrust * z as f32])
            } else {
                Vector::ZERO
            }
        } else if i.state_m & buttons::COAST != 0 && !after {
            s.orientation.times_inverse(drag)
        } else {
            let neg_desired = if after {
                h.max_speed * (-1.0 - ratio)
            } else {
                (-0.5 * (1.0 + i.controls.throttle))
                    * if speed > h.max_speed {
                        speed
                    } else {
                        h.max_speed
                    }
            };
            let desired = backward * neg_desired;
            s.orientation
                .times_inverse((desired - s.velocity) / thrust_to_velocity + drag)
        };
        let [x, y, z] = local.0;
        let scaled = Vector([
            x / h.side_multiplier,
            y / h.side_multiplier,
            if z <= 0.0 { z } else { z / h.back_multiplier },
        ]);
        let r2 = scaled.length_squared();
        if r2 == 0.0 {
            engine = Vector::ZERO;
        } else if r2 <= thrust2 {
            engine = s.orientation.times(local);
        } else {
            engine = s.orientation.times(local) * (thrust / r2.sqrt());
        }
    }
    s.velocity = s.velocity + (engine - drag) * thrust_to_velocity;
}
fn integrate_orientation(s: &mut Kinematics, dt: f32) {
    // Igc/shipIGC.cpp:2913-2918,1648-1650; orientation.cpp:514-584.
    s.orientation.yaw(s.turn_rates[0] * dt);
    s.orientation.pitch(-s.turn_rates[1] * dt);
    s.orientation.roll(s.turn_rates[2] * dt);
    s.orientation.renormalize();
}

/// Mounted afterburner's prediction state. ExecuteMove does NOT consume fuel:
/// Igc/shipIGC.cpp:2950 calls IncrementalUpdate(...,false). The later fuel pass
/// belongs to equipment/stage work, not this motion boundary.
#[derive(Clone, Copy, Debug)]
pub struct Afterburner {
    pub mounted_fraction: f32,
    pub max_thrust: f32,
    pub on_rate: f32,
    pub off_rate: f32,
    pub power: f32,
    pub active: bool,
}
impl Default for Afterburner {
    fn default() -> Self {
        Self {
            mounted_fraction: 1.0,
            max_thrust: 0.0,
            on_rate: 0.0,
            off_rate: 0.0,
            power: 0.0,
            active: false,
        }
    }
}
impl Afterburner {
    /// Resolve the mounted H19 part row and side thrust factor once at the
    /// loadout/GA boundary. Native Igc/afterburnerIGC.h:113-116; prediction
    /// uses these on/off rates (afterburnerIGC.cpp:127-146), not fuel burn.
    pub fn from_type(
        part: &crate::data::core_parts::Afterburner,
        ga: Option<&[F32; 25]>,
        mounted_fraction: f32,
    ) -> Self {
        Self {
            mounted_fraction,
            max_thrust: part.max_thrust.value() * ga.map_or(1.0, |g| g[1].value()),
            on_rate: part.on_rate.value(),
            off_rate: part.off_rate.value(),
            ..Self::default()
        }
    }
    /// Prediction never advances a partial mount; the equipment fuel pass owns it.
    /// Igc/afterburnerIGC.cpp:127-146, afterburnerIGC.h:160-165.
    pub fn predict(&mut self, dt: f32, state_m: i32, fuel: f32) {
        if self.mounted_fraction < 1.0 {
            if self.active {
                self.active = false;
                self.power = 0.0;
            }
            return;
        }
        let activated = state_m & buttons::AFTERBURNER != 0 && fuel != 0.0;
        if activated && !self.active {
            self.active = true;
            self.power = 0.0;
        }
        if self.active {
            if activated {
                self.power += dt * self.on_rate;
                if self.power > 1.0 {
                    self.power = 1.0;
                }
            } else {
                self.power -= dt * self.off_rate;
                if self.power <= 0.0 {
                    self.power = 0.0;
                    self.active = false;
                }
            }
        }
    }
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct InvalidTime;
/// C# Ship.ExecuteMove: reject before mutating state; f64 difference → f32.
/// Native Igc/shipIGC.cpp:2857-2860 guards rather than throws; this refusal is
/// the C# port policy. No tiny/large positive dt clamp exists in this entrypoint.
pub fn execute_move(
    i: &Inputs,
    s: &mut Kinematics,
    ab: Option<&mut Afterburner>,
    fuel: f32,
    start: f64,
    stop: f64,
) -> Result<(), InvalidTime> {
    if stop.partial_cmp(&start) != Some(std::cmp::Ordering::Greater) {
        return Err(InvalidTime);
    }
    let dt = (stop - start) as f32;
    let mut effective = *i;
    if let Some(ab) = ab {
        ab.predict(dt, i.state_m, fuel);
        effective.afterburner_power = ab.power;
        effective.afterburner_max_thrust = ab.max_thrust;
    }
    step(&effective, s, dt);
    Ok(())
}
/// Native Igc/shipIGC.cpp:1618-1702: reverse/zero time allowed, no hardpoint
/// clamp (native block is commented out). Rates assigned outright.
pub fn turret_move(controls: Controls, s: &mut Kinematics, start: f64, stop: f64) {
    let [yaw, pitch, roll] = controls.axes;
    let l = yaw * yaw + pitch * pitch + roll * roll;
    let l = if l > 1.0 { 1.0 / l.sqrt() } else { 1.0 };
    const MIN: f32 = 7.5 * std::f32::consts::PI / 180.0;
    const MAX: f32 = 75.0 * std::f32::consts::PI / 180.0;
    let slew = (MIN + 0.5 * (MAX - MIN)) + (0.5 * (MAX - MIN)) * controls.throttle;
    s.turn_rates = controls.axes.map(|v| v * l * slew);
    integrate_orientation(s, (stop - start) as f32);
}
