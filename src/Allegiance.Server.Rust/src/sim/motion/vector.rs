//! Scalar vector and row-basis operations. Native zlib/vector.h:97,158-166,
//! vector.cpp:62; orientation.cpp:173,358-390,514-584; orientation.h:156,190.
//! Deliberately separate products/additions: no horizontal reassociation/FMA.
use std::ops::{Add, Div, Mul, Neg, Sub};

// LLVM may commute ordinary floating-point operands even without fast-math:
// IEEE leaves NaN payload selection unspecified. The C# scalar SSE oracle
// retains the FIRST NaN operand. Preserve it explicitly on the cold NaN path;
// never canonicalize signed NaNs in the trace or perturb finite expressions.
fn mul(a: f32, b: f32) -> f32 {
    if a.is_nan() {
        a
    } else if b.is_nan() {
        b
    } else {
        a * b
    }
}
fn add(a: f32, b: f32) -> f32 {
    if a.is_nan() {
        a
    } else if b.is_nan() {
        b
    } else {
        a + b
    }
}
fn sub(a: f32, b: f32) -> f32 {
    if a.is_nan() {
        a
    } else if b.is_nan() {
        b
    } else {
        a - b
    }
}
fn dot(a: [f32; 3], b: [f32; 3]) -> f32 {
    add(add(mul(a[0], b[0]), mul(a[1], b[1])), mul(a[2], b[2]))
}
fn cross(a: Vector, b: Vector) -> Vector {
    let [x, y, z] = a.0;
    let [bx, by, bz] = b.0;
    Vector([
        sub(mul(y, bz), mul(by, z)),
        sub(mul(z, bx), mul(bz, x)),
        sub(mul(x, by), mul(bx, y)),
    ])
}
fn divide(a: Vector, b: f32) -> Vector {
    let reciprocal = if b.is_nan() { b } else { 1.0 / b };
    Vector(a.0.map(|v| mul(v, reciprocal)))
}

#[derive(Clone, Copy, Debug, Default, PartialEq)]
pub struct Vector(pub [f32; 3]);
impl Vector {
    pub const ZERO: Self = Self([0.0; 3]);
    fn has_nan(self) -> bool {
        self.0.iter().any(|v| v.is_nan())
    }
    pub fn length_squared(self) -> f32 {
        if self.has_nan() {
            return dot(self.0, self.0);
        }
        self.0[0] * self.0[0] + self.0[1] * self.0[1] + self.0[2] * self.0[2]
    }
    pub fn length(self) -> f32 {
        self.length_squared().sqrt()
    }
    pub fn cross(self, b: Self) -> Self {
        if self.has_nan() || b.has_nan() {
            return cross(self, b);
        }
        let [x, y, z] = self.0;
        let [bx, by, bz] = b.0;
        Self([y * bz - by * z, z * bx - bz * x, x * by - bx * y])
    }
}
impl Add for Vector {
    type Output = Self;
    fn add(self, b: Self) -> Self {
        if self.has_nan() || b.has_nan() {
            Self(std::array::from_fn(|k| add(self.0[k], b.0[k])))
        } else {
            Self(std::array::from_fn(|k| self.0[k] + b.0[k]))
        }
    }
}
impl Sub for Vector {
    type Output = Self;
    fn sub(self, b: Self) -> Self {
        if self.has_nan() || b.has_nan() {
            Self(std::array::from_fn(|k| sub(self.0[k], b.0[k])))
        } else {
            Self(std::array::from_fn(|k| self.0[k] - b.0[k]))
        }
    }
}
impl Neg for Vector {
    type Output = Self;
    fn neg(self) -> Self {
        Self(self.0.map(|v| -v))
    }
}
impl Mul<f32> for Vector {
    type Output = Self;
    fn mul(self, s: f32) -> Self {
        if self.has_nan() || s.is_nan() {
            Self(self.0.map(|v| mul(v, s)))
        } else {
            Self(self.0.map(|v| v * s))
        }
    }
}
impl Div<f32> for Vector {
    type Output = Self;
    fn div(self, s: f32) -> Self {
        let reciprocal = 1.0 / s;
        self * reciprocal
    }
}

/// Rows are right, up, backward (not forward). Native orientation.h:83-100.
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct Orientation(pub [[f32; 3]; 3]);
impl Default for Orientation {
    fn default() -> Self {
        Self([[1.0, 0.0, 0.0], [0.0, 1.0, 0.0], [0.0, 0.0, 1.0]])
    }
}
impl Orientation {
    pub fn backward(self) -> Vector {
        Vector(self.0[2])
    }
    pub fn forward(self) -> Vector {
        -self.backward()
    }
    pub fn yaw(&mut self, theta: f32) {
        let c = theta.cos();
        let s = theta.sin();
        if self.has_nan() || c.is_nan() || s.is_nan() {
            let old = self.0;
            for k in [0, 1, 2] {
                self.0[0][k] = sub(mul(c, old[0][k]), mul(s, old[2][k]));
                self.0[2][k] = add(mul(c, old[2][k]), mul(s, old[0][k]));
            }
            return;
        }
        let old = self.0;
        for k in [0, 1, 2] {
            self.0[0][k] = c * old[0][k] - s * old[2][k];
            self.0[2][k] = c * old[2][k] + s * old[0][k];
        }
    }
    pub fn pitch(&mut self, theta: f32) {
        let c = theta.cos();
        let s = theta.sin();
        if self.has_nan() || c.is_nan() || s.is_nan() {
            let old = self.0;
            for k in [0, 1, 2] {
                self.0[1][k] = add(mul(c, old[1][k]), mul(s, old[2][k]));
                self.0[2][k] = sub(mul(c, old[2][k]), mul(s, old[1][k]));
            }
            return;
        }
        let old = self.0;
        for k in [0, 1, 2] {
            self.0[1][k] = c * old[1][k] + s * old[2][k];
            self.0[2][k] = c * old[2][k] - s * old[1][k];
        }
    }
    pub fn roll(&mut self, theta: f32) {
        let c = theta.cos();
        let s = theta.sin();
        if self.has_nan() || c.is_nan() || s.is_nan() {
            let old = self.0;
            for k in [0, 1, 2] {
                self.0[0][k] = add(mul(c, old[0][k]), mul(s, old[1][k]));
                self.0[1][k] = sub(mul(c, old[1][k]), mul(s, old[0][k]));
            }
            return;
        }
        let old = self.0;
        for k in [0, 1, 2] {
            self.0[0][k] = c * old[0][k] + s * old[1][k];
            self.0[1][k] = c * old[1][k] - s * old[0][k];
        }
    }
    pub fn set(&mut self, forward: Vector, up: Vector) {
        if forward.has_nan() || up.has_nan() {
            self.set_nan(forward, up);
            return;
        }
        let right = forward.cross(up);
        let lr = right.length();
        let lf = forward.length();
        let up = right.cross(forward);
        let lu = up.length();
        if lr != 0.0 && lu != 0.0 && lf != 0.0 {
            self.0 = [(right / lr).0, (up / lu).0, (-(forward / lf)).0];
        } else {
            *self = Self::default();
        }
    }
    #[cold]
    fn set_nan(&mut self, forward: Vector, up: Vector) {
        let right = cross(forward, up);
        let lr = dot(right.0, right.0).sqrt();
        let lf = dot(forward.0, forward.0).sqrt();
        let up = cross(right, forward);
        let lu = dot(up.0, up.0).sqrt();
        if lr != 0.0 && lu != 0.0 && lf != 0.0 {
            self.0 = [
                divide(right, lr).0,
                divide(up, lu).0,
                (-divide(forward, lf)).0,
            ];
        } else {
            *self = Self::default();
        }
    }
    fn has_nan(self) -> bool {
        self.0.iter().flatten().any(|v| v.is_nan())
    }
    pub fn renormalize(&mut self) {
        self.set(self.forward(), Vector(self.0[1]));
    }
    pub fn times_inverse(self, v: Vector) -> Vector {
        if self.has_nan() || v.has_nan() {
            return Vector(self.0.map(|r| dot(v.0, r)));
        }
        Vector(
            self.0
                .map(|r| v.0[0] * r[0] + v.0[1] * r[1] + v.0[2] * r[2]),
        )
    }
    pub fn times(self, v: Vector) -> Vector {
        if self.has_nan() || v.has_nan() {
            return Vector(std::array::from_fn(|k| {
                dot(v.0, [self.0[0][k], self.0[1][k], self.0[2][k]])
            }));
        }
        Vector(std::array::from_fn(|k| {
            v.0[0] * self.0[0][k] + v.0[1] * self.0[1][k] + v.0[2] * self.0[2][k]
        }))
    }
}
