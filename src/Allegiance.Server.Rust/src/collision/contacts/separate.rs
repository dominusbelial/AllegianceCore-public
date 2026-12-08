//! Native Igc/shipIGC.cpp:479-616. Support geometry is borrowed from H20/H38.
use super::*;
use crate::sim::motion::Orientation;
const H: f32 = std::f32::consts::FRAC_1_SQRT_2;
const T: f32 = 0.577_350_26;
const DIRECTIONS: [[f32; 3]; 26] = [
    [1., 0., 0.],
    [-1., 0., 0.],
    [0., 1., 0.],
    [0., -1., 0.],
    [0., 0., 1.],
    [0., 0., -1.],
    [H, H, 0.],
    [-H, H, 0.],
    [H, -H, 0.],
    [-H, -H, 0.],
    [H, 0., H],
    [-H, 0., H],
    [H, 0., -H],
    [-H, 0., -H],
    [0., H, H],
    [0., -H, H],
    [0., H, -H],
    [0., -H, -H],
    [T, T, T],
    [-T, T, T],
    [T, -T, T],
    [-T, -T, T],
    [T, T, -T],
    [-T, T, -T],
    [T, -T, -T],
    [-T, -T, -T],
];
#[derive(Clone, Copy, Debug)]
pub struct Separation {
    pub position_a: Vector,
    pub position_b: Vector,
    pub normal: Vector,
}
/// RNG draws are supplied by the mission owner, exactly two only at coincidence.
/// C# Separate.RandomDirection: f64 spherical draw math then f32 components;
/// native zlib/vector.cpp:37-46 supplies the random-direction intent.
#[allow(clippy::too_many_arguments)]
pub fn separate(
    a: &Collider<'_>,
    sa: Option<&HullSupport<'_>>,
    b: &Collider<'_>,
    sb: Option<&HullSupport<'_>>,
    time: f32,
    equal: bool,
    ha: i32,
    hb: i32,
    random: &mut impl FnMut() -> f64,
) -> Separation {
    let mut pa = add(a.position, scale(a.velocity, time));
    let mut pb = if equal {
        add(b.position, scale(b.velocity, time))
    } else {
        b.position
    };
    let mut dp = sub(pa, pb);
    if dp.0.iter().all(|x| *x == 0.) {
        let u = random() * 2. - 1.;
        let phi = random() * 2. * std::f64::consts::PI;
        let r = (1. - u * u).max(0.).sqrt();
        dp = Vector([(r * phi.cos()) as f32, (r * phi.sin()) as f32, u as f32]);
        pa = add(pa, dp);
    }
    let o = Orientation(a.orientation.0.map(|r| inverse(b.orientation, Vector(r)).0));
    let p = inverse(b.orientation, dp);
    let mut d = p;
    if ha >= 0 {
        d = add(d, times(o, center(a, ha)));
    }
    if hb >= 0 {
        d = sub(d, center(b, hb));
    }
    let l = dot(d, d);
    d = if l == 1. {
        d
    } else if l == 0. {
        Vector::ZERO
    } else {
        scale(d, 1. / l.sqrt())
    };
    let mut best = dot(sub(min(a, sa, ha, p, o, d), max(b, sb, hb, d)), d) as f64;
    for direction in DIRECTIONS.map(Vector) {
        let distance = dot(
            sub(min(a, sa, ha, p, o, direction), max(b, sb, hb, direction)),
            direction,
        ) as f64;
        if distance >= 0. {
            d = direction;
            best = 0.;
            break;
        }
        if distance > best {
            d = direction;
            best = distance;
        }
    }
    let normal = times(b.orientation, d);
    let s = (best - 0.5) as f32;
    pa = sub(pa, scale(normal, s * if equal { 0.5 } else { 1. }));
    if equal {
        pb = add(pb, scale(normal, s * 0.5));
    }
    Separation {
        position_a: pa,
        position_b: pb,
        normal,
    }
}
fn center(c: &Collider<'_>, h: i32) -> Vector {
    scale(
        Vector(c.hull.expect("convex shape requires hull").hulls[h as usize].center),
        c.scale,
    )
}
fn ellipse(c: &Collider<'_>, d: Vector) -> Vector {
    let [x, y, z] = c.ellipse_equation;
    let [a, b, e] = [(x * x) as f64, (y * y) as f64, (z * z) as f64];
    let [dx, dy, dz] = d.0.map(f64::from);
    let r = 1. / (a * dx * dx + b * dy * dy + e * dz * dz).sqrt();
    Vector([
        (dx * a * r) as f32,
        (dy * b * r) as f32,
        (dz * e * r) as f32,
    ])
}
fn max(c: &Collider<'_>, s: Option<&HullSupport<'_>>, h: i32, d: Vector) -> Vector {
    match h {
        -4 => Vector::ZERO,
        -3 => scale(d, c.effective_radius),
        -2 => ellipse(c, d),
        -1 => panic!("cone unsupported by Core Separate"),
        _ => scale(
            s.expect("convex shape requires prepared support")
                .extreme(h as usize, d),
            c.scale,
        ),
    }
}
fn min(
    c: &Collider<'_>,
    s: Option<&HullSupport<'_>>,
    h: i32,
    p: Vector,
    o: Orientation,
    d: Vector,
) -> Vector {
    match h {
        -4 => p,
        -3 => sub(p, scale(d, c.effective_radius)),
        _ => add(p, times(o, max(c, s, h, inverse(o, -d)))),
    }
}
// Core's non-inlined Orientation transforms keep the XY prefix in the
// original order, but the x64 JIT emits the final Z add as (zProduct, xy).
// Only the dual-NaN payload winner differs; finite arithmetic remains xy + z.
// Original/pristine direct step 106 and the captured FullOpts disassembly pin
// this C# policy. Do not apply it to ordinary vector dot/length operations.
fn frame_dot(v: Vector, c: Vector, component: usize) -> f32 {
    let xy = sum(mul(v.0[0], c.0[0]), mul(v.0[1], c.0[1]));
    let z = mul(v.0[2], c.0[2]);
    if component == 2 && z.is_nan() {
        quiet(z)
    } else {
        sum(xy, z)
    }
}
fn times(o: Orientation, v: Vector) -> Vector {
    Vector(std::array::from_fn(|k| {
        frame_dot(v, Vector([o.0[0][k], o.0[1][k], o.0[2][k]]), k)
    }))
}
fn inverse(o: Orientation, v: Vector) -> Vector {
    Vector(std::array::from_fn(|k| frame_dot(v, Vector(o.0[k]), k)))
}
