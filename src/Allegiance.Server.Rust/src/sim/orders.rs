//! RS-H45 command slots and flight planning. The C# oracle is authoritative;
//! native anchors and explicit port policies: docs/parity/rs-h45-orders.csv.
//! No world, equipment, transit or random stream is duplicated here. Host
//! references are generation-qualified identities; ordered input slices retain
//! registration order. NPC job selection belongs to H46, dispatch to H56.
pub mod combat;
pub mod legacy;
pub mod native;
pub mod navigation;
pub mod slots;
pub mod travel;
use crate::sim::motion::{Controls, Vector};
pub use native::{Kind, Mover, Objective, Obstacle, Target, Waypoints};
pub use slots::{Command, CommandId, Slots};

pub(crate) fn dot(a: Vector, b: Vector) -> f32 {
    a.0[0] * b.0[0] + a.0[1] * b.0[1] + a.0[2] * b.0[2]
}
pub(crate) fn normalize(v: Vector) -> Vector {
    let l = v.length();
    if l == 0.0 { Vector::ZERO } else { v / l }
}
pub fn neutral() -> Controls {
    Controls {
        axes: [0.0; 3],
        throttle: -1.0,
    }
}
// Math.Clamp, unlike Rust's min/max, propagates the operand NaN.
pub(crate) fn clamp(v: f32, lo: f32, hi: f32) -> f32 {
    if v < lo {
        lo
    } else if v > hi {
        hi
    } else {
        v
    }
}
pub(crate) fn min(a: f32, b: f32) -> f32 {
    if a.is_nan() || a < b || a == b && a.is_sign_negative() {
        a
    } else {
        b
    }
}
pub(crate) fn max(a: f32, b: f32) -> f32 {
    if a.is_nan() || a > b || a == b && !a.is_sign_negative() {
        a
    } else {
        b
    }
}
