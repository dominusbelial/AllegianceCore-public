//! C# AlephConeHitTest scalar policy; native cone support is
//! _Utility/HitTest.cpp:254-283 and Igc/modelIGC.cpp:127-130.
use super::{Warp, dot};
use crate::sim::{fire::normalize, motion::Vector};
#[derive(Clone, Copy, Debug)]
pub struct Cone {
    pub centre: Vector,
    pub backward: Vector,
    pub radius: f32,
}
impl Cone {
    pub fn new(w: Warp) -> Self {
        let mut f = normalize(w.forward);
        if f.length_squared() == 0.0 {
            f = Vector([0.0, 0.0, -1.0]);
        }
        Self {
            centre: w.position.unwrap_or(Vector([0.0, 0.0, -1.0])),
            backward: -f,
            radius: w.radius,
        }
    }
    pub fn distance(self, p: Vector) -> f32 {
        let d = p - self.centre;
        let z = dot(d, self.backward);
        let rho = (d - self.backward * z).length();
        if z >= 0.0 && rho >= 0.0 && rho + z <= self.radius {
            return 0.0;
        }
        let a = segment(rho, z, 0.0, 0.0, self.radius, 0.0);
        let b = segment(rho, z, self.radius, 0.0, 0.0, self.radius);
        let c = segment(rho, z, 0.0, self.radius, 0.0, 0.0);
        min(a, min(b, c))
    }
    pub fn sweep(self, start: Vector, end: Vector, mut r: f32) -> Option<f32> {
        if r < 0.0 {
            r = 0.0;
        }
        let delta = end - start;
        let travel = delta.length();
        if travel <= 0.0 {
            return (self.distance(start) <= r).then_some(0.0);
        }
        let z0 = dot(start - self.centre, self.backward);
        let z1 = dot(end - self.centre, self.backward);
        if (z0 < -r && z1 < -r) || (z0 > self.radius + r && z1 > self.radius + r) {
            return None;
        }
        let reach = self.radius + r;
        let ap = self.centre - start;
        let len2 = delta.length_squared();
        let u = if len2 == 0.0 {
            0.0
        } else {
            (dot(ap, delta) / len2).clamp(0.0, 1.0)
        };
        if (ap - delta * u).length_squared() > reach * reach {
            return None;
        }
        if self.distance(start) <= r {
            return Some(0.0);
        }
        const INV_PHI: f32 = 0.618_034;
        let (mut lo, mut hi) = (0.0, 1.0);
        let mut x1 = hi - INV_PHI * (hi - lo);
        let mut x2 = lo + INV_PHI * (hi - lo);
        let mut f1 = self.distance(start + delta * x1);
        let mut f2 = self.distance(start + delta * x2);
        for _ in 0..40 {
            let best = min(f1, f2);
            if best <= r {
                break;
            }
            if best - travel * (hi - lo) > r {
                return None;
            }
            if travel * (hi - lo) <= 1e-3 {
                break;
            }
            if f1 < f2 {
                hi = x2;
                x2 = x1;
                f2 = f1;
                x1 = hi - INV_PHI * (hi - lo);
                f1 = self.distance(start + delta * x1);
            } else {
                lo = x1;
                x1 = x2;
                f1 = f2;
                x2 = lo + INV_PHI * (hi - lo);
                f2 = self.distance(start + delta * x2);
            }
        }
        let best_t = if f1 <= f2 { x1 } else { x2 };
        if min(f1, f2).partial_cmp(&r).is_none_or(|o| o.is_gt()) {
            return None;
        }
        let (mut a, mut b) = (0.0, best_t);
        for _ in 0..30 {
            if (b - a) * travel <= 1e-4 {
                break;
            }
            let mid = 0.5 * (a + b);
            if self.distance(start + delta * mid) <= r {
                b = mid;
            } else {
                a = mid;
            }
        }
        Some(b)
    }
}
fn segment(px: f32, py: f32, ax: f32, ay: f32, bx: f32, by: f32) -> f32 {
    let ex = bx - ax;
    let ey = by - ay;
    let wx = px - ax;
    let wy = py - ay;
    let len2 = ex * ex + ey * ey;
    let t = if len2 == 0.0 {
        0.0
    } else {
        ((wx * ex + wy * ey) / len2).clamp(0.0, 1.0)
    };
    let dx = wx - ex * t;
    let dy = wy - ey * t;
    (dx * dx + dy * dy).sqrt()
}

// MathF.Min propagates NaN; Rust's minimum-number primitive does not.
fn min(a: f32, b: f32) -> f32 {
    if a.is_nan() {
        a
    } else if b.is_nan() {
        b
    } else {
        a.min(b)
    }
}
