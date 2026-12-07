//! Immutable octant warm starts and ordered adjacency climb.
//! Native _Utility/HitTest.cpp:304-357,461-549,865-909. C# Collider.cs:313-364
//! starts each octant at the first strict global argmax (port policy).
use super::{dot, normalize};
use crate::{
    collision::broadphase::Collider,
    data::cvh,
    sim::motion::{Orientation, Vector},
};

#[derive(Debug)]
pub struct HullSupport<'a> {
    pub file: &'a cvh::File<'a>,
    octants: Vec<[usize; 8]>,
}
impl<'a> HullSupport<'a> {
    /// Cold asset preparation only. Keep this alongside the immutable H20 file.
    pub fn new(file: &'a cvh::File<'a>) -> Self {
        let octants = file
            .hulls
            .iter()
            .map(|h| {
                std::array::from_fn(|o| {
                    let d = Vector(std::array::from_fn(|k| {
                        if o & (1 << k) != 0 { 1.0 } else { -1.0 }
                    }));
                    let mut best = 0;
                    let mut maximum = dot(d, Vector(file.vertices[h.vertices.start].position));
                    for (i, v) in file.vertices[h.vertices.clone()].iter().enumerate().skip(1) {
                        let value = dot(d, Vector(v.position));
                        if value > maximum {
                            maximum = value;
                            best = i;
                        }
                    }
                    climb(file, h, best, d)
                })
            })
            .collect();
        Self { file, octants }
    }
    pub fn extreme(&self, shape: usize, direction: Vector) -> Vector {
        let h = &self.file.hulls[shape];
        let o = direction
            .0
            .iter()
            .enumerate()
            .fold(0, |o, (k, x)| o + if *x < 0.0 { 0 } else { 1 << k });
        let i = climb(self.file, h, self.octants[shape][o], direction);
        Vector(self.file.vertices[h.vertices.start + i].position)
    }
}
fn climb(file: &cvh::File<'_>, h: &cvh::Hull, mut i: usize, d: Vector) -> usize {
    loop {
        let v = &file.vertices[h.vertices.start + i];
        let mut maximum = dot(d, Vector(v.position));
        let mut next = None;
        for &adj in &file.adjacencies[v.adjacencies.clone()] {
            let adj = adj as usize;
            let value = dot(d, Vector(file.vertices[h.vertices.start + adj].position));
            if value > maximum {
                maximum = value;
                next = Some(adj);
            }
        }
        if let Some(n) = next {
            i = n;
        } else {
            return i;
        }
    }
}
#[derive(Clone, Copy)]
pub(super) struct Shape<'a, 'b> {
    pub body: &'b Collider<'a>,
    pub support: Option<&'b HullSupport<'a>>,
}
impl Shape<'_, '_> {
    pub fn center(self, h: i32) -> Vector {
        Vector(self.body.hull.expect("convex shape needs hull").hulls[h as usize].center)
            * self.body.scale
    }
    pub fn hull(self, h: i32, d: Vector) -> Vector {
        self.support
            .expect("convex shape needs prepared support")
            .extreme(h as usize, d)
            * self.body.scale
    }
    pub fn ellipse(self, d: Vector) -> Vector {
        let [x, y, z] = self.body.ellipse_equation;
        let a2 = (x * x) as f64;
        let b2 = (y * y) as f64;
        let c2 = (z * z) as f64;
        let [dx, dy, dz] = d.0.map(f64::from);
        let rk = 1.0 / (a2 * dx * dx + b2 * dy * dy + c2 * dz * dz).sqrt();
        Vector([
            (dx * a2 * rk) as f32,
            (dy * b2 * rk) as f32,
            (dz * c2 * rk) as f32,
        ])
    }
    pub fn min(self, h: i32, p: Vector, o: Orientation, d: Vector) -> Vector {
        match h {
            -4 => p,
            -3 => p - d * self.body.effective_radius,
            -2 => p + o.times(self.ellipse(o.times_inverse(-d))),
            -1 => panic!("cone shapes are not implemented in this slice"),
            _ => p + o.times(self.hull(h, o.times_inverse(-d))),
        }
    }
    pub fn max(self, h: i32, d: Vector) -> Vector {
        match h {
            -4 => Vector::ZERO,
            -3 => d * self.body.effective_radius,
            -2 => self.ellipse(d),
            -1 => panic!("cone shapes are not implemented in this slice"),
            _ => self.hull(h, d),
        }
    }
}
/// Diagnostic witness only: seed normal and the two support points in world
/// space at impact. NarrowPhase returns no contact normal; H39 owns separation.
#[derive(Clone, Copy, Debug)]
pub struct Witness {
    pub normal: Vector,
    pub point_a: Vector,
    pub point_b: Vector,
}
pub(super) fn witness(a: Shape<'_, '_>, b: Shape<'_, '_>, t: super::CollisionTest) -> Witness {
    let pa = a.body.position + a.body.velocity * t.time;
    let pb = b.body.position + b.body.velocity * t.time;
    let o = super::compose_inverse(a.body.orientation, b.body.orientation);
    let p = b.body.orientation.times_inverse(pa - pb);
    let mut d = p;
    if t.shape_a >= 0 {
        d = d + o.times(a.center(t.shape_a));
    }
    if t.shape_b >= 0 {
        d = d - b.center(t.shape_b);
    }
    let d = normalize(d);
    // Every witness component has undergone arithmetic; SSE quiets sNaNs.
    let quiet = |v: Vector| {
        Vector(v.0.map(|x| {
            if x.is_nan() {
                f32::from_bits(x.to_bits() | 0x0040_0000)
            } else {
                x
            }
        }))
    };
    Witness {
        normal: quiet(b.body.orientation.times(d)),
        point_a: quiet(pb + b.body.orientation.times(a.min(t.shape_a, p, o, d))),
        point_b: quiet(pb + b.body.orientation.times(b.max(t.shape_b, d))),
    }
}
