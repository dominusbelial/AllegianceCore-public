//! Collider state retained for H38. Native _Utility/HitTest.cpp:552-575,844-860.
use super::Kind;
use crate::{
    data::cvh,
    sim::motion::{Orientation, Vector},
};

pub const SHAPE_SPHERE: i32 = -3;
pub const SHAPE_ELLIPSE: i32 = -2;

#[derive(Clone, Debug)]
pub struct Collider<'a> {
    /// Opaque caller identity. Never used to sort or deduplicate candidates.
    pub object: u64,
    pub ordinal: usize,
    pub kind: Kind,
    pub category: u16,
    pub mask: u16,
    pub position: Vector,
    pub velocity: Vector,
    pub orientation: Orientation,
    /// Shared immutable H20 support data; no per-tick vertex copies/builds.
    pub hull: Option<&'a cvh::File<'a>>,
    pub is_static: bool,
    pub original_radius: f32,
    pub desired_radius: f32,
    pub scale: f32,
    pub effective_radius: f32,
    pub ellipse_equation: [f32; 3],
    pub true_shape: i32,
    pub shape: i32,
    pub step_start: [f32; 3],
    pub step_stop: [f32; 3],
    pub bounds_min: [f32; 3],
    pub bounds_max: [f32; 3],
}
impl<'a> Collider<'a> {
    pub fn new(
        object: u64,
        kind: Kind,
        position: Vector,
        velocity: Vector,
        hull: Option<&'a cvh::File<'a>>,
        radius: f32,
        is_static: bool,
    ) -> Self {
        let original_radius = hull.map_or(0.0, |h| h.radius);
        let scale = if hull.is_some() && original_radius > 0.0 {
            radius / original_radius
        } else {
            1.0
        };
        let true_shape = hull.map_or(SHAPE_SPHERE, |h| h.hulls.len() as i32);
        Self {
            object,
            ordinal: 0,
            kind,
            category: kind.category(),
            mask: u16::MAX,
            position,
            velocity,
            orientation: Orientation::default(),
            hull,
            is_static,
            original_radius,
            desired_radius: radius,
            scale,
            effective_radius: radius,
            ellipse_equation: hull.map_or([0.0; 3], |h| (Vector(h.ellipse_equation) * scale).0),
            true_shape,
            shape: true_shape,
            step_start: [0.0; 3],
            step_stop: [0.0; 3],
            bounds_min: [0.0; 3],
            bounds_max: [0.0; 3],
        }
    }

    /// C# Collider.SetShapeInternal caps detail but does not enlarge a convex
    /// hull's bound to enclose support vertices (HitTest.cpp:552-575).
    pub fn set_shape(&mut self, shape: i32) {
        let shape = shape.min(self.true_shape);
        if shape != self.shape {
            self.shape = shape;
            self.effective_radius = if shape == SHAPE_ELLIPSE {
                self.hull.map_or(self.desired_radius, |h| {
                    self.desired_radius * h.ellipse_radius_multiplier
                })
            } else {
                self.desired_radius
            };
        }
    }
    /// C# Collider.SetStep: retain f32 subtraction, vector multiply then add.
    /// Static bodies do not evaluate velocity*dt, including nonfinite inputs.
    /// Native SetBB/UpdateBB: _Utility/HitTest.cpp:14-110; MathF min/max signed
    /// zero and NaN semantics (rather than C++'s branch) are C# port policy.
    pub fn set_step(&mut self, start: f32, stop: f32) {
        self.step_start = self.position.0;
        self.step_stop = if self.is_static {
            self.position.0
        } else {
            (self.position + self.velocity * sub(stop, start))
                .0
                .map(quiet_nan)
        };
        for k in 0..3 {
            self.bounds_min[k] = sub(
                min(self.step_start[k], self.step_stop[k]),
                self.effective_radius,
            );
            self.bounds_max[k] = add(
                max(self.step_start[k], self.step_stop[k]),
                self.effective_radius,
            );
        }
    }
}
// MathF.Min/Max propagate NaNs and choose -0/+0 respectively. Rust f32::min
// ignores a single NaN and therefore cannot implement this contract.
fn min(a: f32, b: f32) -> f32 {
    if a.is_nan() {
        a
    } else if b.is_nan() {
        b
    } else if a < b || (a == b && a.is_sign_negative()) {
        a
    } else {
        b
    }
}
fn max(a: f32, b: f32) -> f32 {
    if a.is_nan() {
        a
    } else if b.is_nan() {
        b
    } else if a > b || (a == b && b.is_sign_negative()) {
        a
    } else {
        b
    }
}

// C# arithmetic quiets signaling NaNs while state copies retain original bits.
// Preserve the first NaN operand, as scalar SSE does; LLVM may otherwise commute
// additions and choose another payload. No finite operation is reassociated.
pub(super) fn quiet_nan(v: f32) -> f32 {
    if v.is_nan() {
        f32::from_bits(v.to_bits() | 0x0040_0000)
    } else {
        v
    }
}
fn add(a: f32, b: f32) -> f32 {
    if a.is_nan() {
        quiet_nan(a)
    } else if b.is_nan() {
        quiet_nan(b)
    } else {
        a + b
    }
}
fn sub(a: f32, b: f32) -> f32 {
    if a.is_nan() {
        quiet_nan(a)
    } else if b.is_nan() {
        quiet_nan(b)
    } else {
        a - b
    }
}
