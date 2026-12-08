//! Wingman flight/aim leg from Ship.NpcUpdates.cs, native shipIGC.cpp:2350-2790.
//! H41 owns weapons/projectiles, H46 owns NPC work and default target selection.
//! The host supplies ordered priority/investigation facts and executes Action at
//! this boundary. No random draw is part of this C# combat/dodge controller.
use super::{
    clamp, dot,
    native::{self, Mover},
    normalize,
    slots::Slots,
};
use crate::sim::motion::{Controls, Vector, buttons as b};
pub const WEAPONS: i32 = 0xc000;
pub const MISSILE: i32 = 0x10000;
pub const MINE: i32 = 0x20000;
pub const SELECTED: i32 = 3;
#[derive(Clone, Copy, Debug)]
pub struct Target {
    pub id: u64,
    pub position: Vector,
    pub velocity: Vector,
    pub radius: f32,
    pub local: bool,
    pub enemy: bool,
    pub visible: bool,
    pub accepted: bool,
    pub investigate: bool,
}
#[derive(Clone, Copy, Debug)]
pub struct Weapon {
    pub speed: f32,
    pub lifespan: f32,
    pub ammo: bool,
    pub speed_ammo: f32,
    pub absolute: bool,
}
#[derive(Clone, Copy, Debug)]
pub struct Missile {
    pub lock: f32,
    pub max_lock: f32,
    pub mounted_launcher: bool,
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Action {
    None,
    Release,
    Investigate,
    Retarget(u64),
}
#[derive(Clone, Copy, Debug)]
pub struct Result {
    pub controls: Controls,
    pub state: i32,
    pub action: Action,
    pub missile_target: bool,
    pub intercept: f32,
    pub angle: f32,
}
#[derive(Clone, Copy, Debug)]
pub struct Input {
    pub target: Option<Target>,
    pub weapon: Option<Weapon>,
    pub missile: Option<Missile>,
    pub controls: Controls,
    pub before_plot: Controls,
    pub state: i32,
    pub dt: f32,
    pub dodged: bool,
    pub dodge_state: i32,
    pub defending: bool,
    pub priority: Option<u64>,
}
#[derive(Clone, Copy, Debug)]
pub struct Combat {
    pub dodge_cooldown: i32,
    pub behaviour: i32,
}
impl Default for Combat {
    fn default() -> Self {
        Self {
            dodge_cooldown: 0,
            behaviour: 0x22,
        }
    }
}
impl Combat {
    pub fn plot(&mut self, mover: &Mover, slots: &mut Slots, i: Input) -> Result {
        let mut out = Result {
            controls: i.controls,
            state: i.state & !(WEAPONS | MISSILE | MINE),
            action: Action::None,
            missile_target: false,
            intercept: 0.0,
            angle: 0.0,
        };
        let Some(target) = i.target else {
            return out;
        };
        out.state &= !(b::MOVE | b::AFTERBURNER);
        if !target.local || !target.enemy {
            out.action = Action::Release;
            return out;
        }
        let Some(weapon) = i.weapon else {
            return out;
        };
        let mut skill = 0.75;
        if !i.defending && slots.check_cooldown > 0 {
            slots.check_cooldown -= 1;
        }
        let mut state = if i.dodged { i.dodge_state } else { 0 };
        if !target.visible {
            if !i.dodged {
                state |= b::FORWARD;
            }
            if let Some(first) = slots.target_first_not_seen {
                let elapsed = slots.last_update - first;
                if elapsed > 5.0 {
                    out.action = if target.accepted && target.investigate {
                        Action::Investigate
                    } else {
                        Action::Release
                    };
                    return out;
                }
                if elapsed > 3.0 {
                    out.controls = i.before_plot;
                    out.state = (out.state & SELECTED) | state;
                    return out;
                }
                skill = 0.5;
            } else {
                slots.target_first_not_seen = Some(slots.last_update);
            }
        }
        let speed = if weapon.ammo {
            weapon.speed * weapon.speed_ammo
        } else {
            weapon.speed
        };
        let mut delta = target.velocity * skill;
        if !weapon.absolute {
            delta = delta - mover.velocity;
        }
        let (time, direction) = native::solve_for_impact(
            target.position - mover.position,
            delta,
            speed,
            target.radius,
        );
        out.intercept = time;
        if direction.length_squared() < 1e-6 {
            return out;
        }
        let (mut controls, angle) = turn_to_face(mover, direction, i.dt, 0.75, out.controls);
        out.angle = angle;
        controls.throttle = 0.5 + (std::f32::consts::PI - angle) / (2.0 * std::f32::consts::PI);
        if i.dodged {
            self.dodge_cooldown = 100;
        } else if self.dodge_cooldown > 0 {
            self.dodge_cooldown -= 1;
            state = i.state & !(WEAPONS | MISSILE | MINE);
        } else if angle < std::f32::consts::PI * 0.5 {
            let own = dot(mover.orientation.forward(), mover.velocity);
            let theirs = dot(mover.orientation.forward(), target.velocity);
            let relative = own - theirs;
            if time < weapon.lifespan * 0.45 {
                if relative < -20.0 {
                    state |= b::FORWARD;
                } else if relative > 20.0 {
                    state |= b::BACKWARD;
                } else {
                    controls.throttle = if theirs >= mover.turn.max_speed {
                        1.0
                    } else if theirs <= 0.0 {
                        -1.0
                    } else {
                        2.0 * theirs / mover.turn.max_speed - 1.0
                    };
                }
            } else if time < weapon.lifespan * 0.9 {
                if relative > 50.0 {
                    state |= b::BACKWARD;
                } else if relative < 10.0 {
                    state |= b::FORWARD;
                    if relative < -30.0 || relative < -15.0 && i.state & b::AFTERBURNER != 0 {
                        state |= b::AFTERBURNER;
                    }
                }
            } else if time < weapon.lifespan * 1.5 {
                if relative > 120.0 {
                    state |= b::BACKWARD;
                } else if relative < 80.0 {
                    state |= b::FORWARD;
                    if relative < 20.0 {
                        state |= b::AFTERBURNER;
                    }
                }
            } else if self.behaviour & 0x40 != 0
                && slots.time_ran_away + 10.0 <= slots.last_update + i.dt as f64
                && i.priority.is_some()
            {
                out.action = Action::Retarget(i.priority.unwrap());
            } else {
                state |= b::AFTERBURNER;
            }
            if self.behaviour & 2 != 0
                && let Some(missile) = i.missile
                && missile.lock >= 1.0
                && missile.mounted_launcher
            {
                let velocity = mover.orientation.times_inverse(target.velocity);
                if (velocity.0[0] * velocity.0[0] + velocity.0[1] * velocity.0[1]).sqrt()
                    < 20.0 + missile.max_lock * 30.0
                {
                    out.missile_target = true;
                    state |= MISSILE;
                }
            }
        } else if time <= weapon.lifespan * 0.95 && self.behaviour & 1 != 0 {
            state |= b::LEFT;
        }
        if angle <= 0.1 && time <= weapon.lifespan * 0.95 {
            state |= 0x8000;
        }
        out.controls = controls;
        out.state = (out.state & SELECTED) | state;
        out
    }
}
/// Ship.TurnWingmanToFace: unlike DockApproach.Face this uses skill * .5
/// angular drift, and tests the already-normalized direction's local cosine.
pub fn turn_to_face(
    mover: &Mover,
    direction: Vector,
    dt: f32,
    skill: f32,
    mut controls: Controls,
) -> (Controls, f32) {
    let local = mover.orientation.times_inverse(direction);
    let cosine = clamp(-local.0[2], -1.0, 1.0);
    if cosine <= -0.999 {
        controls.axes = [1.0, 0.0, 0.0];
        return (controls, std::f32::consts::PI);
    }
    let (angle, yaw, pitch) = if cosine < 0.98 {
        let angle = cosine.acos();
        let twist = mover
            .orientation
            .times_inverse(normalize(mover.orientation.backward().cross(direction)));
        (angle, -twist.0[1] * angle, twist.0[0] * angle)
    } else {
        let yaw = clamp(local.0[0], -1.0, 1.0).acos() - std::f32::consts::PI * 0.5;
        let pitch = clamp(local.0[1], -1.0, 1.0).acos() - std::f32::consts::PI * 0.5;
        ((yaw * yaw + pitch * pitch).sqrt(), yaw, pitch)
    };
    let fraction = if mover.turn.max_speed > 0.0 {
        mover.velocity.length() / mover.turn.max_speed
    } else {
        0.0
    };
    let tm = 0.5 + fraction / (fraction + 1.0);
    let axis = |error: f32, rate: f32, torque: f32, max: f32| {
        let torque = tm * torque;
        let drift = if torque > 0.0 {
            skill * rate.abs() * (0.5 * rate * mover.turn.mass / torque)
        } else {
            0.0
        };
        let maximum = dt * max;
        if maximum > 0.0 {
            (error - drift) / maximum
        } else {
            0.0
        }
    };
    let mut yaw = axis(
        yaw,
        mover.turn.rate_yaw,
        mover.turn.torque_yaw,
        mover.turn.max_yaw,
    );
    let mut pitch = axis(
        pitch,
        mover.turn.rate_pitch,
        mover.turn.torque_pitch,
        mover.turn.max_pitch,
    );
    let length = (yaw * yaw + pitch * pitch).sqrt();
    if length > 1.0 {
        yaw /= length;
        pitch /= length;
    }
    controls.axes = [yaw, pitch, 0.0];
    (controls, angle)
}
/// ModelHasTargetPriority, shipIGC.cpp:2000-2027. The host scans ordered ships
/// before probes and stops at the first passing target (never nearest).
pub fn priority(mover: &Mover, target: Target, behaviour: i32) -> bool {
    if !target.local || !target.enemy || !target.visible {
        return false;
    }
    if behaviour & 0x80 != 0 {
        return true;
    }
    let dp = target.position - mover.position;
    let distance = dp.length();
    if distance >= 800.0 || distance <= 0.0 {
        return false;
    }
    let relative = dot(mover.velocity - target.velocity, dp / distance);
    relative > 0.0 && relative < 100.0
        || distance < 550.0 && relative > -20.0 && relative < 150.0
        || distance < 400.0 && relative > -100.0 && relative < 200.0
}
