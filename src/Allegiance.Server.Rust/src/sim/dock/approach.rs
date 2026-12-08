//! DockApproach.cs scalar planner. Native Igc/common.cpp:1157-1320,1505-1545,
//! 1936-1983,2030-2170; zlib/orientation.cpp:441-444. Stable rotated bay ties,
//! defensive zero guards and legacy face law are explicit C# port policies.
use super::dot;
use crate::sim::motion::{Controls, Orientation, Vector, buttons};

pub mod mask {
    pub const KILL: u32 = 1;
    pub const FINISHED: u32 = 2;
    pub const PIVOT: u32 = 4;
    pub const ENTER: u32 = 8;
    pub const NO_DODGE: u32 = 16;
    pub const FAST: u32 = 64;
    pub const DODGE_SHIPS: u32 = 128;
    pub const ROLL: u32 = 256;
}
#[derive(Clone, Copy, Debug)]
pub struct Bay {
    pub center: Vector,
    pub direction: Vector,
}
#[derive(Clone, Copy, Debug)]
pub struct Step {
    pub mask: u32,
    pub bay: i32,
    pub goal: Vector,
    pub facing: Vector,
}
#[derive(Clone, Copy, Debug)]
pub struct Approach {
    pub position: Vector,
    pub velocity: Vector,
    pub orientation: Orientation,
    pub target: Vector,
    pub distance_rest: f32,
    pub position_rest: Vector,
    pub radius: f32,
    pub yaw_rate: f32,
    pub pitch_rate: f32,
    pub experimental: bool,
    pub preference: i32,
}
#[derive(Clone, Copy, Debug)]
pub struct Turn {
    pub mass: f32,
    pub max_speed: f32,
    pub max_yaw: f32,
    pub max_pitch: f32,
    pub torque_yaw: f32,
    pub torque_pitch: f32,
    pub rate_yaw: f32,
    pub rate_pitch: f32,
    pub thrust: f32,
}
pub fn stopping_distance(speed: f32, thrust: f32, mass: f32, max_speed: f32, back: f32) -> f32 {
    if speed <= 0.1 || thrust <= 0.0 || mass <= 0.0 || max_speed <= 0.0 || back <= 0.0 {
        return 0.0;
    }
    let vmax = max_speed as f64 * back as f64;
    let k = thrust as f64 / (mass as f64 * max_speed as f64);
    ((speed as f64 - vmax * (1.0 + speed as f64 / vmax).ln()) / k) as f32
}
pub fn station(a: Approach, bays: &[Bay], n: usize) -> Step {
    if n == 0 {
        return Step {
            mask: mask::FAST,
            bay: -1,
            goal: a.target,
            facing: Vector::ZERO,
        };
    }
    let mut s = plan(a, &bays[..n]);
    if s.mask & mask::ENTER != 0 {
        s.mask |= mask::ROLL;
    }
    s
}
pub fn bays_for_class(fighter: bool, count: usize, capitals: usize) -> usize {
    if fighter { count } else { count.min(capitals) }
}
pub fn plan(a: Approach, bays: &[Bay]) -> Step {
    let now = a.position - a.target;
    let rest = a.position_rest - a.target;
    let mut best = -1;
    let mut center = Vector::ZERO;
    let mut direction = Vector::ZERO;
    let mut goal = Vector::ZERO;
    let mut error_best = f32::MAX;
    let mut offset_best = f32::MAX;
    let n = bays.len();
    let first = if n > 0 {
        a.preference.rem_euclid(n as i32) as usize
    } else {
        0
    };
    for offset in 0..n {
        let i = (first + offset) % n;
        let b = bays[i];
        let d = dot(b.center, b.direction);
        let c = dot(b.center, b.center) - a.radius * a.radius;
        let disc = d * d - c;
        let t = if disc < 0.0 { 0.1 } else { disc.sqrt() - d };
        let g = b.center + b.direction * t;
        let dn = now - b.center;
        let dr = rest - b.center;
        let zn = dot(dn, b.direction);
        let zr = dot(dr, b.direction);
        let (error, offset) = if zn >= 0.0 || zr >= a.radius {
            (dr.length_squared() - zr * zr, dn.length_squared() - zn * zn)
        } else {
            ((rest - g).length_squared(), f32::MAX)
        };
        if error < error_best {
            best = i as i32;
            center = b.center;
            direction = b.direction;
            goal = g;
            error_best = error;
            offset_best = offset;
        }
    }
    let mut facing = Vector::ZERO;
    let (mask, goal) = if error_best > 36.0 {
        let g = goal + a.target;
        let d2 = (now - goal).length_squared();
        let m = if d2 > a.distance_rest * a.distance_rest * 2.0
            || (rest - goal).length_squared() <= d2 + 1.0
        {
            if dot(now - center, direction) >= 0.0 {
                mask::DODGE_SHIPS
            } else {
                0
            }
        } else {
            facing = g - a.position;
            mask::PIVOT
        };
        (m, g)
    } else if offset_best > 40.0 {
        (mask::KILL | mask::DODGE_SHIPS, goal + a.target)
    } else {
        let g = center + a.target;
        facing = g - a.position;
        let r2 = a.yaw_rate * a.yaw_rate + a.pitch_rate * a.pitch_rate;
        let max = if a.experimental { 0.10 } else { 0.01 };
        let m = if r2 < max * max && cos_forward2(a.orientation, facing) > 0.999 * 0.999 {
            mask::ENTER
        } else {
            mask::PIVOT
        };
        (m | mask::NO_DODGE, g)
    };
    Step {
        mask,
        bay: best,
        goal,
        facing,
    }
}
pub fn cos_forward2(o: Orientation, v: Vector) -> f32 {
    let d = dot(o.forward(), v);
    let l = v.length_squared();
    if l == 0.0 {
        return 0.0;
    }
    let s = (d * d) / l;
    if d >= 0.0 { s } else { -s }
}
#[allow(clippy::too_many_arguments)]
pub fn steer(
    s: Step,
    p: Vector,
    o: Orientation,
    v: Vector,
    rest: f32,
    gain: f32,
    dt: f32,
    max_roll: f32,
    turn: Option<Turn>,
) -> Controls {
    let (path, throttle, roll) = if s.mask & (mask::PIVOT | mask::KILL | mask::ENTER) == 0 {
        let path = s.goal - p;
        let near = s.mask & mask::FAST == 0 && path.length_squared() < rest * rest;
        let c = (std::f32::consts::PI / 8.0).cos();
        let turning = turn.is_some() && cos_forward2(o, path) <= c * c;
        (path, if near || turning { -1.0 } else { 1.0 }, false)
    } else if s.mask & (mask::PIVOT | mask::KILL) != 0 {
        (
            if s.mask & mask::PIVOT != 0 {
                s.facing
            } else {
                s.goal - p
            },
            -1.0,
            false,
        )
    } else {
        (s.facing, 1.0, s.mask & mask::ROLL != 0)
    };
    let (yaw, pitch) = face(o, path, gain, turn, v.length(), dt);
    Controls {
        axes: [
            yaw,
            pitch,
            if roll {
                compute_roll(o, yaw, pitch, dt, max_roll)
            } else {
                0.0
            },
        ],
        throttle,
    }
}
pub fn movement_buttons(s: Step, p: Vector, o: Orientation, v: Vector, t: Turn) -> i32 {
    if s.mask & (mask::PIVOT | mask::KILL | mask::ENTER | mask::FINISHED) != 0 {
        return 0;
    }
    let path = s.goal - p;
    let c = (std::f32::consts::PI / 8.0).cos();
    if path.length_squared() < 0.1 || cos_forward2(o, path) > c * c {
        return 0;
    }
    let k = if t.mass > 0.0 && t.max_speed > 0.0 {
        t.thrust / (t.mass * t.max_speed)
    } else {
        0.0
    };
    let l = o.times_inverse(if k > 0.0 { path - v / k } else { path }).0;
    let mut axes = [
        (
            l[0].abs(),
            if l[0] >= 0.0 {
                buttons::RIGHT
            } else {
                buttons::LEFT
            },
        ),
        (
            l[1].abs(),
            if l[1] >= 0.0 {
                buttons::UP
            } else {
                buttons::DOWN
            },
        ),
        (
            l[2].abs(),
            if l[2] <= 0.0 {
                buttons::FORWARD
            } else {
                buttons::BACKWARD
            },
        ),
    ];
    axes.sort_by(|a, b| float_cmp(b.0, a.0));
    if axes[0].0 > 2.0 * axes[1].0 {
        axes[0].1
    } else if axes[0].0 > 2.0 * axes[2].0 {
        axes[0].1 | axes[1].1
    } else {
        axes[0].1 | axes[1].1 | axes[2].1
    }
}
fn float_cmp(a: f32, b: f32) -> std::cmp::Ordering {
    a.partial_cmp(&b).unwrap_or_else(|| {
        if a.is_nan() {
            if b.is_nan() {
                std::cmp::Ordering::Equal
            } else {
                std::cmp::Ordering::Less
            }
        } else {
            std::cmp::Ordering::Greater
        }
    })
}
fn clamp(x: f32, min: f32, max: f32) -> f32 {
    if x < min {
        min
    } else if x > max {
        max
    } else {
        x
    }
}
fn face(
    o: Orientation,
    direction: Vector,
    gain: f32,
    t: Option<Turn>,
    speed: f32,
    dt: f32,
) -> (f32, f32) {
    let l = direction.length();
    if l <= 1e-3 {
        return (0.0, 0.0);
    }
    let d = direction / l;
    if dot(o.forward(), d) <= -0.999 {
        return (1.0, 0.0);
    }
    if let Some(t) = t {
        let local = o.times_inverse(d);
        let cosine = clamp(-local.0[2], -1.0, 1.0);
        let (y, p) = if cosine < 0.98 {
            let angle = cosine.acos();
            let cross = o.backward().cross(d);
            let twist = o.times_inverse(cross / cross.length());
            (-twist.0[1] * angle, twist.0[0] * angle)
        } else {
            (
                clamp(local.0[0], -1.0, 1.0).acos() - std::f32::consts::PI / 2.0,
                clamp(local.0[1], -1.0, 1.0).acos() - std::f32::consts::PI / 2.0,
            )
        };
        let f = if t.max_speed > 0.0 {
            speed / t.max_speed
        } else {
            0.0
        };
        let tm = 0.5 + f / (f + 1.0);
        let axis = |error: f32, rate: f32, torque: f32, maximum: f32| {
            let drift = if torque > 0.0 {
                rate.abs() * 0.25 * rate * t.mass / (tm * torque)
            } else {
                0.0
            };
            if maximum > 0.0 && dt > 0.0 {
                (error - drift) / (dt * maximum)
            } else {
                0.0
            }
        };
        let y = axis(y, t.rate_yaw, t.torque_yaw, t.max_yaw);
        let p = axis(p, t.rate_pitch, t.torque_pitch, t.max_pitch);
        let l = (y * y + p * p).sqrt();
        return if l > 1.0 { (y / l, p / l) } else { (y, p) };
    }
    let body = o.times_inverse(o.forward().cross(d));
    (
        clamp(gain * body.0[1], -1.0, 1.0),
        clamp(gain * -body.0[0], -1.0, 1.0),
    )
}
fn compute_roll(o: Orientation, y: f32, p: f32, dt: f32, max: f32) -> f32 {
    let c = o.0[1][2];
    if c >= 0.99 || c <= -0.99 {
        return 0.0;
    }
    let mut roll = if c >= 0.0 {
        -clamp(c, -1.0, 1.0).acos()
    } else {
        clamp(-c, -1.0, 1.0).acos()
    };
    if o.0[0][2] < 0.0 {
        roll = -roll;
    }
    let max = dt * max;
    if max <= 1e-5 {
        return 0.0;
    }
    let r = roll / max;
    let mut d = p * p + y * y;
    if d + r * r > 1.0 {
        if d > 1.0 {
            d = 1.0;
        }
        let f = (1.0 - d).sqrt();
        if r > 0.0 { f } else { -f }
    } else {
        r
    }
}
