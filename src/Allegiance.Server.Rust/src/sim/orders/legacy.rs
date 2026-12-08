//! C# legacy travel law (Ship.cs:7234-7302), an explicit port policy over
//! native Igc/common.cpp:1936-2133. Native mode uses native::execute instead.
use super::{
    clamp, dot,
    native::{self, Mover, Obstacle},
    neutral,
};
use crate::sim::dock::approach::{self, Approach, Bay, mask as m};
use crate::sim::motion::{Controls, Vector};
pub fn steer(
    mover: &Mover,
    target: Vector,
    arrival: f32,
    brake: f32,
    brake_on_arrival: bool,
    previous: Controls,
) -> Controls {
    let delta = target - mover.position;
    let distance = delta.length();
    if distance <= 1e-3 {
        return Controls {
            throttle: -1.0,
            ..previous
        };
    }
    let dir = delta / distance;
    let forward = mover.orientation.forward();
    let mut body = mover.orientation.times_inverse(forward.cross(dir));
    if dot(forward, dir) < 0.0 && body.length_squared() < 1e-4 {
        body = Vector([0.0, 1.0, 0.0]);
    }
    let yaw = clamp(2.0 * body.0[1], -1.0, 1.0);
    let pitch = clamp(2.0 * -body.0[0], -1.0, 1.0);
    let dist = if brake_on_arrival && distance < brake {
        clamp((distance - arrival) / (brake - arrival), 0.0, 1.0)
    } else {
        1.0
    };
    let alignment = clamp(-mover.orientation.times_inverse(dir).0[2], 0.0, 1.0);
    Controls {
        axes: [yaw, pitch, 0.0],
        throttle: clamp(2.0 * dist * alignment - 1.0, -1.0, 1.0),
    }
}
/// ShipDodgeLaw.cs:67-130, first strictly-earliest obstacle, 520-unit goal;
/// legacy caller supplies ships/rocks/stations in exactly that order and folds
/// the legacy same-side/target exemptions into Ignore (not native Ignore).
pub fn dodge_goal(mover: &Mover, obstacles: &[Obstacle]) -> Option<Vector> {
    let mut best = f32::MAX;
    let mut winner = None;
    for o in obstacles {
        if o.ignore {
            continue;
        }
        let r = o.radius + (mover.radius + 1.0);
        let rel = o.position - mover.position;
        let t = if rel.length_squared() > r * r {
            native::solve_for_impact(rel, o.velocity - mover.velocity, 0.0, r).0
        } else {
            0.0
        };
        let acceleration = if mover.turn.mass > 0.0 {
            mover.turn.thrust / mover.turn.mass
        } else {
            0.0
        };
        let imminent = if acceleration > 0.0 {
            t * t <= 4.0 * r / acceleration
        } else {
            t <= 3.0
        };
        if t < best && imminent {
            best = t;
            winner = Some(o);
        }
    }
    let w = winner?;
    let dp = mover.position - w.position;
    let mut away = dp;
    if best != 0.0 {
        let dv = mover.velocity - w.velocity;
        let ldv2 = dv.length_squared();
        away = if ldv2 > 0.1 {
            dp - dv * (dot(dp, dv) / ldv2)
        } else {
            dp
        };
        if away.length_squared() < 0.1 {
            away = native::orthogonal(dp);
        }
    }
    let len = away.length();
    if len < 1e-3 {
        None
    } else {
        Some(mover.position + away * (520.0 / len))
    }
}
pub fn travel(
    mover: &Mover,
    goal: Option<Vector>,
    warp: bool,
    obstacles: &[Obstacle],
    previous: Controls,
) -> Controls {
    if let Some(dodge) = dodge_goal(mover, obstacles) {
        return steer(mover, dodge, 60.0, 420.0, true, previous);
    }
    goal.map_or_else(neutral, |goal| {
        steer(mover, goal, 60.0, 420.0, !warp, previous)
    })
}
/// Ship.ComputeWingmanRangeThrottle, native shipIGC.cpp:2492-2512. Legacy
/// travel applies this only inside its engagement standoff, after steering.
pub fn range_throttle(mover: &Mover, target_velocity: Vector) -> f32 {
    let own = -mover.orientation.times_inverse(mover.velocity).0[2];
    let theirs = -mover.orientation.times_inverse(target_velocity).0[2];
    let relative = own - theirs;
    if relative < -20.0 {
        1.0
    } else if relative > 20.0 {
        -1.0
    } else if theirs >= mover.turn.max_speed {
        1.0
    } else if theirs <= 0.0 {
        -1.0
    } else {
        2.0 * theirs / mover.turn.max_speed - 1.0
    }
}
/// Ship.TryDockApproach: H43 owns geometry and bay selection; the legacy
/// wrapper has DockApproach's roll/time guards, distinct from native Roll.
pub fn dock(
    mover: &Mover,
    target: Vector,
    target_radius: f32,
    bays: &[Bay],
    preference: i32,
    dt: f32,
    back: f32,
) -> (Controls, i32) {
    let distance = super::native::stopping_distance(mover, back);
    let speed = mover.velocity.length();
    let rest = if speed > 0.1 {
        mover.position + mover.velocity * (distance / speed)
    } else {
        mover.position
    };
    let step = approach::station(
        Approach {
            position: mover.position,
            velocity: mover.velocity,
            orientation: mover.orientation,
            target,
            distance_rest: distance,
            position_rest: rest,
            radius: mover.radius + target_radius + 10.0,
            yaw_rate: mover.turn.rate_yaw,
            pitch_rate: mover.turn.rate_pitch,
            experimental: false,
            preference,
        },
        bays,
        bays.len(),
    );
    let (path, throttle, roll) = if step.mask & (m::PIVOT | m::KILL | m::ENTER) == 0 {
        let path = step.goal - mover.position;
        let near = step.mask & m::FAST == 0 && path.length_squared() < distance * distance;
        let cosine = (std::f32::consts::PI / 8.0).cos();
        let turning = approach::cos_forward2(mover.orientation, path) <= cosine * cosine;
        (path, if near || turning { -1.0 } else { 1.0 }, false)
    } else if step.mask & (m::PIVOT | m::KILL) != 0 {
        (
            if step.mask & m::PIVOT != 0 {
                step.facing
            } else {
                step.goal - mover.position
            },
            -1.0,
            false,
        )
    } else {
        (step.facing, 1.0, step.mask & m::ROLL != 0)
    };
    let mut controls = native::dock_face(mover, path, dt);
    controls.throttle = throttle;
    if roll {
        let c = mover.orientation.0[1][2];
        let max_roll = dt * mover.max_roll;
        let skip_roll = c >= 0.99 || c <= -0.99 || max_roll <= 1e-5;
        if !skip_roll {
            let mut r = if c >= 0.0 {
                -clamp(c, -1.0, 1.0).acos()
            } else {
                clamp(-c, -1.0, 1.0).acos()
            };
            if mover.orientation.0[0][2] < 0.0 {
                r = -r;
            }
            r /= max_roll;
            let mut d = controls.axes[1] * controls.axes[1] + controls.axes[0] * controls.axes[0];
            controls.axes[2] = if d + r * r > 1.0 {
                if d > 1.0 {
                    d = 1.0;
                }
                let f = (1.0 - d).sqrt();
                if r > 0.0 { f } else { -f }
            } else {
                r
            };
        }
    }
    (
        controls,
        approach::movement_buttons(
            step,
            mover.position,
            mover.orientation,
            mover.velocity,
            mover.turn,
        ),
    )
}
/// Legacy attack approach before the native combat plot (shipIGC.cpp:2463-2512;
/// C# Ship.cs:6643-6674,6735-6745). Native-mode wingman combat uses this same leg.
pub struct AttackApproach {
    pub controls: Controls,
    pub dodged: bool,
    pub dodge_state: i32,
}
pub fn attack(
    mover: &Mover,
    target: super::combat::Target,
    weapon: Option<super::combat::Weapon>,
    range: f32,
    obstacles: &[Obstacle],
    previous: Controls,
) -> AttackApproach {
    if let Some(goal) = dodge_goal(mover, obstacles) {
        return AttackApproach {
            controls: steer(mover, goal, 60.0, 420.0, true, previous),
            dodged: true,
            dodge_state: dodge_buttons(goal - mover.position, mover.orientation),
        };
    }
    let mut goal = target.position;
    if let Some(w) = weapon {
        let delta = target.velocity * 0.75
            - if w.absolute {
                Vector::ZERO
            } else {
                mover.velocity
            };
        let speed = if w.ammo {
            w.speed * w.speed_ammo
        } else {
            w.speed
        };
        let direction = native::solve_for_impact(
            target.position - mover.position,
            delta,
            speed,
            target.radius,
        )
        .1;
        if direction.length_squared() > 1e-6 {
            goal = mover.position + direction * (target.position - mover.position).length();
        }
    }
    let standoff = clamp(range * 0.7, 60.0, 350.0);
    let mut controls = steer(
        mover,
        goal,
        standoff,
        super::max(420.0, standoff + 200.0),
        true,
        previous,
    );
    if (target.position - mover.position).length() <= standoff {
        controls.throttle = range_throttle(mover, target.velocity);
    }
    AttackApproach {
        controls,
        dodged: false,
        dodge_state: 0,
    }
}
/// WingmanDodgeButtons' strict stable swaps, common.cpp:1580-1644. The pure
/// native planner's separate tie-order implementation remains native::direction.
pub fn dodge_buttons(away: Vector, orientation: crate::sim::motion::Orientation) -> i32 {
    use crate::sim::motion::buttons as b;
    let local = orientation.times_inverse(away).0;
    let mut magnitudes = local.map(f32::abs);
    let mut buttons = [
        if local[0] >= 0.0 { b::RIGHT } else { b::LEFT },
        if local[1] >= 0.0 { b::UP } else { b::DOWN },
        if local[2] <= 0.0 {
            b::FORWARD
        } else {
            b::BACKWARD
        },
    ];
    for i in 0..2 {
        for j in i + 1..3 {
            if magnitudes[j] > magnitudes[i] {
                magnitudes.swap(i, j);
                buttons.swap(i, j);
            }
        }
    }
    if magnitudes[0] > 2.0 * magnitudes[1] {
        buttons[0]
    } else if magnitudes[0] > 2.0 * magnitudes[2] {
        buttons[0] | buttons[1]
    } else {
        buttons[0] | buttons[1] | buttons[2]
    }
}
