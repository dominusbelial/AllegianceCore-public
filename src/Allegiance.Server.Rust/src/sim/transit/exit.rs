//! Native FedSrv/fsship.cpp:90-132, zlib/zmath.h:114-117. C# keeps the
//! t=0 warp frame and hull-only mass. Draws: pitch, yaw, roll, up, right.
use super::{Warp, dot};
use crate::sim::{
    dock::face_forward,
    motion::{Orientation, Vector},
};
#[derive(Clone, Copy, Debug)]
pub struct Exit {
    pub position: Vector,
    pub velocity: Vector,
    pub orientation: Orientation,
    pub roll_delta: f32,
    pub error: f32,
}
fn native_random(rng: &mut impl super::Random, min: f32, max: f32) -> f32 {
    rng.next_single() * (max * (1.0 - 1.192_092_9e-7) - min) + min
}
#[allow(clippy::too_many_arguments)]
pub fn aleph(
    source: Warp,
    dest: Warp,
    position: Vector,
    velocity: Vector,
    mass: f32,
    radius: f32,
    bonus: f32,
    rng: &mut impl super::Random,
) -> Exit {
    let mut orientation = face_forward(dest.forward);
    let speed2 = velocity.length_squared();
    let speed = speed2.sqrt();
    let mut error = 0.0;
    let mut roll_delta = 0.0;
    if speed2 > 0.0 {
        let dp = source.position.unwrap_or(Vector::ZERO) - position;
        let t = dot(dp, velocity) / speed2;
        let d = (dp - velocity * t).length_squared();
        error = d / (source.radius * source.radius) + 0.125;
        if mass > 300.0 {
            error *= 300.0 / mass;
        }
        orientation.pitch(native_random(rng, -error, error));
        orientation.yaw(native_random(rng, -error, error));
        roll_delta = native_random(
            rng,
            std::f32::consts::PI * 0.5 * error,
            std::f32::consts::PI * 1.5 * error,
        );
    }
    let backward = orientation.backward();
    let velocity = backward * -(speed + bonus);
    let up_off = native_random(rng, 2.0, 5.0);
    let right_off = native_random(rng, 2.0, 5.0);
    let position = dest.position.unwrap_or(Vector::ZERO)
        + Vector(orientation.0[1]) * up_off
        + Vector(orientation.0[0]) * right_off
        - backward * (radius + 5.0);
    Exit {
        position,
        velocity,
        orientation,
        roll_delta,
        error,
    }
}
/// Native vector.cpp:37-49; C# Server.RandomDirection uses double draws and
/// double PI before its float yaw conversion (unlike warp's NextSingle).
pub fn direction(rng: &mut impl super::Random) -> Vector {
    let sin_pitch = (rng.next_double() * 2.0 - 1.0) as f32;
    let cos_pitch = (1.0 - sin_pitch * sin_pitch).sqrt();
    let yaw = (rng.next_double() * 2.0 * std::f64::consts::PI) as f32;
    Vector([yaw.cos() * cos_pitch, yaw.sin() * cos_pitch, sin_pitch])
}
