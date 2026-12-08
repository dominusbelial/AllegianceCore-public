//! RS-H41 weapons, ballistic rounds and damage. C# is the arithmetic and ordering
//! oracle. Native anchors and explicit port policies: docs/parity/rs-h41-fire.csv.
//! All hot storage is reusable; capacity grows only at new population peaks.
//! The caller owns stable identities, membership and synchronous site callbacks.
mod damage;
mod projectile;
mod recipients;
mod tracking;
mod weapon;
pub use damage::*;
pub use projectile::*;
pub use recipients::*;
pub use tracking::*;
pub use weapon::*;

use super::motion::Vector;

/// Vector::Normalize, including the C# zero-vector fallback (vector.h:97).
pub fn normalize(v: Vector) -> Vector {
    let length = v.length_squared();
    if length == 1.0 {
        v
    } else if length == 0.0 {
        Vector::ZERO
    } else {
        v / length.sqrt()
    }
}
