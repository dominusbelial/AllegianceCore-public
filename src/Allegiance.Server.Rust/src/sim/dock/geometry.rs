//! Native Igc/stationIGC.cpp:385-439 and shipIGC.cpp:4386-4436.
//! Station uses every current H20 convex sub-hull; carrier uses the C# sphere
//! simplification. Bay and plane walks descend. Frame vectors stay unnormalized.
use super::dot;
use crate::{
    collision::{broadphase::Collider, narrowphase::HullSupport},
    data::cvh::Bay,
    sim::motion::{Orientation, Vector},
};

#[allow(clippy::too_many_arguments)]
pub fn carrier_inside(
    bay: &Bay,
    carrier_position: Vector,
    carrier_velocity: Vector,
    orientation: Orientation,
    lander_position: Vector,
    lander_velocity: Vector,
    lander_radius: f32,
    collision_time: f32,
) -> bool {
    let dp = (lander_position - carrier_position)
        + (lander_velocity - carrier_velocity) * collision_time;
    for slot in bay.lands.iter().rev() {
        if slot.clone().rev().all(|j| {
            let p = bay.planes[j];
            let d = orientation.times(Vector(p.direction));
            let point = orientation.times(Vector(p.position));
            dot(dp - d * lander_radius - point, d).partial_cmp(&0.0)
                != Some(std::cmp::Ordering::Less)
        }) {
            return true;
        }
    }
    false
}
pub fn station_inside(
    bay: &Bay,
    station_position: Vector,
    orientation: Orientation,
    lander: &Collider<'_>,
    support: Option<&HullSupport<'_>>,
    fighter: bool,
) -> bool {
    let dp = lander.position - station_position;
    let mut o = lander.orientation;
    if lander.hull.is_some() {
        o.0[0] = o.0[0].map(|x| -x);
    }
    let (min, max) = if lander.true_shape > 0 {
        (0, lander.true_shape)
    } else {
        (lander.true_shape, lander.true_shape + 1)
    };
    let slots = if fighter {
        bay.lands.len()
    } else {
        bay.capital_land_slots
    };
    for slot in bay.lands[..slots].iter().rev() {
        let mut inside = true;
        for j in slot.clone().rev() {
            let p = bay.planes[j];
            let d = orientation.times(Vector(p.direction));
            let point = orientation.times(Vector(p.position));
            for k in min..max {
                let extreme = min_extreme(lander, support, k, dp, o, d);
                // Negated rejection: a NaN projection does not reject in C#.
                if dot(extreme - point, d) < 0.0 {
                    inside = false;
                    break;
                }
            }
            if !inside {
                break;
            }
        }
        if inside {
            return true;
        }
    }
    false
}
fn min_extreme(
    c: &Collider<'_>,
    support: Option<&HullSupport<'_>>,
    shape: i32,
    p: Vector,
    o: Orientation,
    d: Vector,
) -> Vector {
    match shape {
        -4 => p,
        -3 => p - d * c.effective_radius,
        -2 => {
            let local = o.times_inverse(-d);
            let [x, y, z] = c.ellipse_equation;
            let [dx, dy, dz] = local.0.map(f64::from);
            let a = (x * x) as f64;
            let b = (y * y) as f64;
            let cc = (z * z) as f64;
            let rk = 1.0 / (a * dx * dx + b * dy * dy + cc * dz * dz).sqrt();
            p + o.times(Vector([
                (dx * a * rk) as f32,
                (dy * b * rk) as f32,
                (dz * cc * rk) as f32,
            ]))
        }
        k if k >= 0 => {
            p + o.times(
                support
                    .expect("current convex hull needs H38 support")
                    .extreme(k as usize, o.times_inverse(-d))
                    * c.scale,
            )
        }
        _ => panic!("unsupported C# cone shape"),
    }
}
