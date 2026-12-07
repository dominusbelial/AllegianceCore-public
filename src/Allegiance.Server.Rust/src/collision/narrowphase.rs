//! RS-H38 scalar narrowphase. Native _Utility/HitTest.cpp:114-206,921-1136,
//! 1226-1948. C# is the executable oracle; see docs/parity/rs-h38-narrowphase.csv.
//! Geometry/support storage is caller owned. No SIMD, approximate math or FMA.
mod simplex;
mod support;
use crate::{
    collision::broadphase::{Collider, Pair},
    sim::motion::{Orientation, Vector},
};
use std::collections::HashMap;
use support::Shape;
pub use support::{HullSupport, Witness};

#[derive(Clone, Copy, Debug, PartialEq)]
pub struct CollisionTest {
    pub found: bool,
    pub time: f32,
    pub shape_a: i32,
    pub shape_b: i32,
}
impl CollisionTest {
    pub const MISS: Self = Self {
        found: false,
        time: 0.0,
        shape_a: -3,
        shape_b: -3,
    };
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum TestError {
    InvalidDuration,
}

/// Support preparation is cold and borrows the H20 file. Pass None only for a
/// missing hull or primitive shape. The same support serves all scaled bodies.
pub fn test_pair(
    a: &Collider<'_>,
    sa: Option<&HullSupport<'_>>,
    b: &Collider<'_>,
    sb: Option<&HullSupport<'_>>,
    dt: f32,
) -> Result<CollisionTest, TestError> {
    if dt.partial_cmp(&0.0) != Some(std::cmp::Ordering::Greater) {
        return Err(TestError::InvalidDuration);
    }
    Ok(window(
        Shape {
            body: a,
            support: sa,
        },
        Shape {
            body: b,
            support: sb,
        },
        dt,
    ))
}
/// Native inclusive endpoint path (P906); ordinary sweeps require positive dt.
pub fn test_boundary_pair(
    a: &Collider<'_>,
    sa: Option<&HullSupport<'_>>,
    b: &Collider<'_>,
    sb: Option<&HullSupport<'_>>,
) -> CollisionTest {
    window(
        Shape {
            body: a,
            support: sa,
        },
        Shape {
            body: b,
            support: sb,
        },
        0.0,
    )
}
pub fn impact_witness(
    a: &Collider<'_>,
    sa: Option<&HullSupport<'_>>,
    b: &Collider<'_>,
    sb: Option<&HullSupport<'_>>,
    hit: CollisionTest,
) -> Option<Witness> {
    hit.found.then(|| {
        support::witness(
            Shape {
                body: a,
                support: sa,
            },
            Shape {
                body: b,
                support: sb,
            },
            hit,
        )
    })
}
fn window(a: Shape<'_, '_>, b: Shape<'_, '_>, dt: f32) -> CollisionTest {
    let dp = a.body.position - b.body.position;
    let r = b.body.effective_radius + a.body.effective_radius;
    let c = dot(dp, dp) as f64 - (r * r) as f64;
    let dv = b.body.velocity - a.body.velocity;
    let half_b = dot(dp, dv) as f64;
    let mut collision = false;
    let mut time = 0.0;
    let mut max = 0.0;
    if half_b > 0.0 {
        let aq = dot(dv, dv) as f64;
        if aq > 0.0 {
            let disc = half_b * half_b - aq * c;
            if disc >= 0.0 {
                let s = disc.sqrt();
                time = if c <= 0.0 {
                    0.0
                } else {
                    ((half_b - s) / aq) as f32
                };
                max = ((half_b + s) / aq) as f32;
                if max > dt {
                    max = dt;
                }
                collision = true;
            }
        }
    } else if c < 0.0 {
        max = f32::MAX;
        if half_b != 0.0 {
            let aq = dot(dv, dv) as f64;
            if aq > 0.0 {
                max = ((half_b + (half_b * half_b - aq * c).sqrt()) / aq) as f32;
            }
        }
        if max > dt {
            max = dt;
        }
        collision = true;
    }
    if collision && time >= 0.0 && time <= dt + 1.0 / 128.0 {
        if a.body.shape <= -3 && b.body.shape <= -3 {
            return CollisionTest {
                found: true,
                time,
                shape_a: a.body.shape,
                shape_b: b.body.shape,
            };
        }
        return hull_collide(time, max + 1.0 / 128.0, a, b, dp, dv);
    }
    CollisionTest::MISS
}
fn hull_collide(
    mut start: f32,
    mut max: f32,
    a: Shape<'_, '_>,
    b: Shape<'_, '_>,
    dp: Vector,
    dv: Vector,
) -> CollisionTest {
    let ob = b.body.orientation;
    let o = compose_inverse(a.body.orientation, ob);
    let p = ob.times_inverse(dp);
    let v = ob.times_inverse(dv);
    let speed = dv.length() as f64;
    let delta = if speed == 0.0 {
        f32::MAX
    } else {
        (0.25 / speed) as f32
    };
    let ha = a.body.shape;
    let hb = b.body.shape;
    let mut ia = if ha < 0 { ha } else { 0 };
    let original = start;
    let mut result = CollisionTest::MISS;
    loop {
        let mut ib = if hb < 0 { hb } else { 0 };
        loop {
            if interval(original, max, delta, a, ia, b, ib, p, v, o, &mut start) {
                result = CollisionTest {
                    found: true,
                    time: start,
                    shape_a: ia,
                    shape_b: ib,
                };
                max = start;
            }
            ib += 1;
            if ib >= hb {
                break;
            }
        }
        ia += 1;
        if ia >= ha {
            break;
        }
    }
    result
}
#[allow(clippy::too_many_arguments)]
fn interval(
    start: f32,
    stop: f32,
    max_delta: f32,
    a: Shape<'_, '_>,
    ha: i32,
    b: Shape<'_, '_>,
    hb: i32,
    dp: Vector,
    dv: Vector,
    o: Orientation,
    time: &mut f32,
) -> bool {
    let middle = (start + stop) / 2.0;
    let mut d = dp - dv * middle;
    if ha >= 0 {
        d = d + o.times(a.center(ha));
    }
    if hb >= 0 {
        d = d - b.center(hb);
    }
    // Preserve incoming time; do not replace it with the midpoint here.
    if d.0.iter().all(|x| *x == 0.0) {
        return true;
    }
    d = normalize(d);
    let ps = dp - dv * start;
    let pe = dp - dv * stop;
    let mut ea = [Vector::ZERO; 4];
    let mut eb = [Vector::ZERO; 4];
    for attempt in 0..4 {
        ea[attempt] = a.min(ha, if dot(d, dv) >= 0.0 { pe } else { ps }, o, d);
        eb[attempt] = b.max(hb, d);
        let diff = ea[attempt] - eb[attempt];
        let distance = dot(diff, d) as f64;
        if distance > 0.0 {
            return false;
        }
        if attempt >= 3 {
            break;
        }
        let denom = diff.length_squared() as f64;
        if denom == 0.0 {
            break;
        }
        d = d - diff * ((2.0 * dot(d, diff) as f64 / denom) as f32);
    }
    let simplex = std::array::from_fn(|i| ea[i] - eb[i]);
    if !simplex::gilbert(a, ha, ps, pe, dv, o, b, hb, simplex) {
        return false;
    }
    if stop - start <= max_delta {
        *time = middle;
        true
    } else {
        interval(start, middle, max_delta, a, ha, b, hb, dp, dv, o, time)
            || interval(middle, stop, max_delta, a, ha, b, hb, dp, dv, o, time)
    }
}
fn compose_inverse(a: Orientation, b: Orientation) -> Orientation {
    let mut rows = a.0.map(|r| b.times_inverse(Vector(r)).0);
    // C# SetForward(-backward) performs both unary negations, retaining ±0.
    rows[2] = (-(-Vector(rows[2]))).0;
    Orientation(rows)
}
fn normalize(v: Vector) -> Vector {
    let l = v.length_squared();
    if l == 1.0 {
        v
    } else if l == 0.0 {
        Vector::ZERO
    } else {
        v / l.sqrt()
    }
}
fn dot(a: Vector, b: Vector) -> f32 {
    // Quiet signaling NaNs exactly when used in arithmetic, preserve first payload.
    fn q(x: f32) -> f32 {
        f32::from_bits(x.to_bits() | 0x0040_0000)
    }
    fn mul(x: f32, y: f32) -> f32 {
        if x.is_nan() {
            q(x)
        } else if y.is_nan() {
            q(y)
        } else {
            x * y
        }
    }
    fn add(x: f32, y: f32) -> f32 {
        if x.is_nan() {
            q(x)
        } else if y.is_nan() {
            q(y)
        } else {
            x + y
        }
    }
    add(
        add(mul(a.0[0], b.0[0]), mul(a.0[1], b.0[1])),
        mul(a.0[2], b.0[2]),
    )
}

/// C# CollisionDetector.Geometry: bitwise geometry, reference identity for hulls,
/// deliberately excluding object, ordinal, kind, masks and static bounds policy.
#[derive(Clone, Copy, Debug, Hash, PartialEq, Eq)]
struct Geometry {
    hull: usize,
    shape: i32,
    radius: u32,
    scale: u32,
    position: [u32; 3],
    velocity: [u32; 3],
    orientation: [[u32; 3]; 3],
}
impl Geometry {
    fn of(c: &Collider<'_>) -> Self {
        Self {
            hull: c.hull.map_or(0, |h| std::ptr::from_ref(h) as usize),
            shape: c.shape,
            radius: c.effective_radius.to_bits(),
            scale: c.scale.to_bits(),
            position: c.position.0.map(f32::to_bits),
            velocity: c.velocity.0.map(f32::to_bits),
            orientation: c.orientation.0.map(|r| r.map(f32::to_bits)),
        }
    }
}
#[derive(Clone, Copy, Debug)]
pub struct PairResult {
    pub pair: Pair,
    pub object_a: u64,
    pub object_b: u64,
    pub test: CollisionTest,
}
/// Detect-call scratch, reset before every solve; never reuses a motion result
/// across calls. Persistent storage holds only capacity, not borrowed hulls.
#[derive(Default)]
pub struct Narrowphase {
    groups: HashMap<Geometry, usize>,
    ids: Vec<usize>,
    support_ids: Vec<Option<usize>>,
    solved: HashMap<(usize, usize), CollisionTest>,
    direct: Vec<Option<CollisionTest>>,
    results: Vec<PairResult>,
    pub geometric_pair_tests: usize,
    pub cache_hits: usize,
}
impl Narrowphase {
    pub fn new(collider_capacity: usize, pair_capacity: usize) -> Self {
        Self {
            groups: HashMap::with_capacity(collider_capacity),
            ids: Vec::with_capacity(collider_capacity),
            support_ids: Vec::with_capacity(collider_capacity),
            solved: HashMap::with_capacity(pair_capacity),
            direct: Vec::new(),
            results: Vec::with_capacity(pair_capacity),
            ..Self::default()
        }
    }
    pub fn results(&self) -> &[PairResult] {
        &self.results
    }
    /// Candidates must be the H37 stream. Prepared hulls may be shared across
    /// all instances; only asset preparation and new capacity peaks allocate.
    /// Zero dt explicitly selects the inclusive boundary API.
    pub fn detect(
        &mut self,
        c: &[Collider<'_>],
        pairs: &[Pair],
        supports: &[HullSupport<'_>],
        dt: f32,
    ) -> Result<&[PairResult], TestError> {
        if dt != 0.0 && dt.partial_cmp(&0.0) != Some(std::cmp::Ordering::Greater) {
            return Err(TestError::InvalidDuration);
        }
        self.groups.clear();
        self.ids.clear();
        self.support_ids.clear();
        self.solved.clear();
        self.results.clear();
        self.geometric_pair_tests = 0;
        self.cache_hits = 0;
        for body in c {
            let n = self.groups.len();
            let id = *self.groups.entry(Geometry::of(body)).or_insert(n);
            self.ids.push(id);
            self.support_ids.push(
                body.hull
                    .and_then(|h| supports.iter().position(|s| std::ptr::eq(s.file, h))),
            );
        }
        let n = self.groups.len();
        let direct = n * 2 <= c.len() && n <= 256;
        if direct {
            self.direct.resize(n * n, None);
            self.direct.fill(None);
        }
        let repeated = n < c.len();
        for &(i, j) in pairs {
            let key = (self.ids[i], self.ids[j]);
            let index = key.0 * n + key.1;
            let cached = if direct {
                self.direct[index]
            } else if repeated {
                self.solved.get(&key).copied()
            } else {
                None
            };
            let test = if let Some(t) = cached {
                self.cache_hits += 1;
                t
            } else {
                let a = Shape {
                    body: &c[i],
                    support: self.support_ids[i].map(|id| &supports[id]),
                };
                let b = Shape {
                    body: &c[j],
                    support: self.support_ids[j].map(|id| &supports[id]),
                };
                let t = window(a, b, dt);
                self.geometric_pair_tests += 1;
                if direct {
                    self.direct[index] = Some(t);
                } else if repeated {
                    self.solved.insert(key, t);
                }
                t
            };
            self.results.push(PairResult {
                pair: (i, j),
                object_a: c[i].object,
                object_b: c[j].object,
                test,
            });
        }
        Ok(&self.results)
    }
}

/// Scalar Johnson query used by geometry diagnostics. Inputs/indices retain
/// native simplex order; for count < 4 only that many indices are meaningful.
/// Native _Utility/HitTest.cpp:1226-1856.
pub fn closest_simplex(count: usize, points: &[Vector; 4]) -> (usize, Vector, [usize; 3]) {
    assert!((1..=4).contains(&count));
    simplex::johnson(count, points)
}
