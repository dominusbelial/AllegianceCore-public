use super::*;
pub fn dot(a: Vector, b: Vector) -> f32 {
    a.0[0] * b.0[0] + a.0[1] * b.0[1] + a.0[2] * b.0[2]
}
pub fn set_forward(o: &mut Orientation, forward: Vector) {
    let l = forward.length_squared();
    if l != 0.0 {
        let mut up = Vector([-1.0, 0.0, 0.0]).cross(forward);
        if up.length_squared() < l * 0.01 {
            up = Vector([0.0, -1.0, 0.0]).cross(forward);
        }
        o.set(forward, up);
    } else {
        *o = Orientation::default();
    }
}
fn cos(o: Vector, v: Vector) -> f32 {
    let l = v.length_squared();
    if l != 0.0 { dot(o, v) / l.sqrt() } else { 0.0 }
}
fn cos2(o: Vector, v: Vector) -> f32 {
    let d = dot(o, v);
    let l = v.length_squared();
    if l == 0.0 {
        0.0
    } else if d >= 0.0 {
        d * d / l
    } else {
        -d * d / l
    }
}
pub fn turn(o: &mut Orientation, v: Vector) {
    let d = cos2(Vector(o.0[1]), v);
    let up = if d < -0.99 {
        o.forward()
    } else if d > 0.99 {
        -o.forward()
    } else {
        Vector(o.0[1])
    };
    o.set(v, up);
}
/// zlib/orientation.cpp:233-304,595-603. The host's H35 basis is unchanged.
pub fn turn_to(o: &mut Orientation, v: Vector, max: f32) {
    let c2 = -cos2(o.backward(), v);
    if c2 < 0.96 {
        let c = if c2 < 0.0 {
            -(-(c2 as f64)).sqrt()
        } else {
            (c2 as f64).sqrt()
        };
        let angle = if c <= -1.0 {
            std::f32::consts::PI
        } else if c >= 1.0 {
            0.0
        } else {
            c.acos() as f32
        };
        if angle <= max {
            turn(o, v);
            return;
        }
        if c < -0.999 {
            o.yaw(max);
        } else {
            let axis = -o.backward().cross(v);
            let l = axis.length();
            if l != 0.0 && max != 0.0 {
                let x = axis.0[0] / l;
                let y = axis.0[1] / l;
                let z = axis.0[2] / l;
                let c = max.cos();
                let s = max.sin();
                let t = 1.0 - c;
                let xx = x * x * t;
                let yy = y * y * t;
                let zz = z * z * t;
                let xy = x * y * t;
                let xz = x * z * t;
                let yz = y * z * t;
                let sx = s * x;
                let sy = s * y;
                let sz = s * z;
                for r in &mut o.0 {
                    let [a, b, d] = *r;
                    *r = [
                        (xx + c) * a + (xy - sz) * b + (xz + sy) * d,
                        (xy + sz) * a + (yy + c) * b + (yz - sx) * d,
                        (xz - sy) * a + (yz + sx) * b + (zz + c) * d,
                    ];
                }
                o.renormalize();
            }
        }
    } else {
        let yaw = cos(Vector(o.0[0]), v).acos() - 0.5 * std::f32::consts::PI;
        let pitch = 0.5 * std::f32::consts::PI - cos(Vector(o.0[1]), v).acos();
        let angle = (yaw * yaw + pitch * pitch).sqrt();
        if angle <= max {
            turn(o, v);
            return;
        }
        let f = max / angle;
        o.yaw(yaw * f);
        o.pitch(pitch * f);
    }
    o.renormalize();
}
fn newton(a: f64, b: f64, c: f64, d: f64, guess: f64, inflection: Option<f64>) -> f64 {
    let mut t = guess;
    for cycle in 0..20 {
        let t2 = t * t;
        let t3 = t2 * t;
        let f = a + b * t + c * t2 - d * t3 * t;
        if f.abs() < 0.1 {
            return t;
        }
        let slope = b + 2.0 * c * t - 4.0 * d * t3;
        if inflection.is_some() && slope >= 0.0 {
            return -1.0;
        }
        let next = t - f / slope;
        if inflection.is_some_and(|i| next > i) {
            return -1.0;
        }
        if cycle == 19 {
            return t;
        }
        t = next;
    }
    t
}
/// Igc/missileigc.cpp:171-352; the MSL-1 bounded late-root fallback is C# policy.
pub fn intercept(dp: Vector, dv: Vector, acceleration: f32, guess: f32) -> f32 {
    let a = dot(dp, dp) as f64;
    let c = dot(dv, dv) as f64;
    let d = (acceleration * acceleration) as f64 / 4.0;
    if c == 0.0 {
        return (a / d).powf(0.25) as f32;
    }
    let b = 2.0 * dot(dp, dv) as f64;
    let inflection = (c / (6.0 * d)).sqrt();
    let epsilon = -0.001;
    let slope = |t: f64| b + 2.0 * c * t - 4.0 * d * t * t * t;
    if b + (4.0 / 3.0) * c * inflection <= epsilon {
        return newton(a, b, c, d, guess as f64, None) as f32;
    }
    if b < 0.0 {
        let mut early = guess as f64;
        if early < inflection && slope(early) > epsilon {
            early = 0.0;
        }
        early = newton(a, b, c, d, early, Some(inflection));
        if early >= 0.0 {
            return early as f32;
        }
    }
    let mut late = guess as f64;
    if late < inflection {
        late = inflection + 1.0;
    }
    let mut steps = 0;
    while slope(late) > epsilon {
        steps += 1;
        if steps > 10_000 {
            let start = late;
            let s = |t: f64| slope(t) - epsilon;
            let mut hi = late.max(1.0);
            for _ in 0..2100 {
                if s(hi) <= 0.0 {
                    break;
                }
                hi *= 2.0;
            }
            let mut t = hi;
            for _ in 0..100 {
                let sl = 2.0 * c - 12.0 * d * t * t;
                if sl >= 0.0 || sl.is_nan() {
                    break;
                }
                let next = t - s(t) / sl;
                if next >= t || next < start || next.is_nan() {
                    break;
                }
                t = next;
            }
            if t.is_finite() && t > start {
                late = start + (t - start).ceil();
                for _ in 0..4 {
                    if s(late) <= 0.0 {
                        break;
                    }
                    late += 1.0;
                }
            }
            break;
        }
        late += 1.0;
    }
    let t = newton(a, b, c, d, late, None) as f32;
    if t.is_finite() { t } else { late as f32 }
}
/// Igc/common.cpp:59-119, same f32 expression order as ShipDodgeLaw.
pub fn lead(dp: Vector, dv: Vector, speed: f32, radius: f32) -> (f32, Vector) {
    let c = dot(dp, dp) - radius * radius;
    if c <= 0.0 {
        return (0.0, super::super::fire::normalize(dp));
    }
    let a = dot(dv, dv) - speed * speed;
    let b = 2.0 * (dot(dv, dp) - radius * speed);
    let disc = b * b - 4.0 * a * c;
    if a == 0.0 || (a > 0.0 && b > 0.0) || disc < 0.0 {
        return (f32::MAX / 500000000.0, Vector::ZERO);
    }
    let t = (b + disc.sqrt()) / (-2.0 * a);
    if t > 0.0 {
        (t, (dp + dv * t) / (t * speed + radius))
    } else {
        (0.0, super::super::fire::normalize(dp))
    }
}
#[derive(Clone, Copy, Debug)]
pub struct SightBody {
    pub position: Vector,
    pub radius: f32,
}
/// Igc/probeigc.h:163-191 and common.cpp:2324-2398; no intermediate allocation.
pub fn scanner_range(
    scanner: SightBody,
    range: f32,
    target: Target,
    sector: i16,
    site: &impl Site,
) -> bool {
    if !target.present || target.sector != sector {
        return false;
    }
    if target.carries_flag {
        return true;
    }
    let signature = if target.signature_scale > 0.0 {
        target.signature / target.signature_scale
    } else {
        target.signature
    };
    let r = scanner.radius + target.radius + range * signature;
    if (scanner.position - target.position).length_squared() > r * r {
        return false;
    }
    let v12 = target.position - scanner.position;
    let l12 = v12.length_squared();
    let inv12 = 1.0 / l12.sqrt();
    let n = v12 * inv12;
    let visible = (target.radius * inv12).asin();
    let mut index = 0;
    while let Some(rock) = site.rock(index) {
        index += 1;
        let v13 = rock.position - scanner.position;
        let l13 = v13.length_squared();
        if l13 < l12 {
            let d = dot(n, v13);
            if d > 0.0 {
                let inv13 = 1.0 / l13.sqrt();
                let cos = d * inv13;
                let radius = rock.radius * 0.5;
                if cos >= 0.0 && (1.0 - cos) + visible >= 1.571 * radius * inv13 + 1e-3 {
                    continue;
                }
                if cos.acos() + visible < (radius * inv13).asin() {
                    return false;
                }
            }
        }
    }
    true
}
pub fn min(a: f32, b: f32) -> f32 {
    if a.is_nan() {
        a
    } else if b.is_nan() {
        b
    } else if a == b {
        if a == 0.0 {
            f32::from_bits(a.to_bits() | b.to_bits())
        } else {
            a
        }
    } else if a < b {
        a
    } else {
        b
    }
}
pub fn max(a: f32, b: f32) -> f32 {
    if a.is_nan() {
        a
    } else if b.is_nan() {
        b
    } else if a == b {
        if a == 0.0 {
            f32::from_bits(a.to_bits() & b.to_bits())
        } else {
            a
        }
    } else if a > b {
        a
    } else {
        b
    }
}
