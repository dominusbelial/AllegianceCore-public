//! RS-H50 — the two cross-side-visibility predicates (C# `Sim/VisibilityMath.cs`;
//! native `IscannerIGC::InScannerRange` at `Igc/stationIGC.h:308-328`,
//! `Igc/shipIGC.h:341-369`, `Igc/probeigc.h:163-186`, and the free
//! `LineOfSightExist` at `Igc/common.cpp:2324-2398`).
//!
//! Identical float width and expression order — no reassociation, no FMA.
//! `Vector` (sim/motion/vector.rs) is the port's `Collision.Vector3` equivalent:
//! `length_squared` is `x*x + y*y + z*z` and scalar `*` is component-wise, the
//! same expressions `Vector3.cs:18,33,44` uses. The dot product is written out
//! here because `Vector` deliberately exposes no public dot.
use crate::sim::motion::Vector;

#[inline]
fn dot(a: Vector, b: Vector) -> f32 {
    a.0[0] * b.0[0] + a.0[1] * b.0[1] + a.0[2] * b.0[2]
}

/// A body taking part in visibility geometry: a centre and its occlusion radius
/// (the port's sphere convention: `0.5 * hull.Length` for ships, the station /
/// probe / warp / rock record radius otherwise).
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct SightBody {
    pub position: Vector,
    pub radius: f32,
}

impl SightBody {
    pub fn new(position: Vector, radius: f32) -> Self {
        Self { position, radius }
    }
}

/// The effective detection radius of a scanner-target pair:
/// `GetRadius() + pModel->GetRadius() + m` with `m = scannerRange * targetSignature`
/// (`Igc/stationIGC.h:315-320`, `Igc/shipIGC.h:352-357`, `Igc/probeigc.h:175-177`).
/// The target side's `c_gaSignature` divisor is folded in by the caller, as C#
/// `Sector.ResolveCrossSideVisibility` does when it builds a participant.
pub fn detection_radius(
    scanner_radius: f32,
    scanner_range: f32,
    target_radius: f32,
    target_signature: f32,
) -> f32 {
    scanner_radius + target_radius + scanner_range * target_signature
}

/// The range half only, no line of sight: `(GetPosition() - pModel->GetPosition())
/// .LengthSquared() <= r*r` (`Igc/stationIGC.h:321`).
pub fn in_detect_range(
    scanner: SightBody,
    scanner_range: f32,
    target: SightBody,
    target_signature: f32,
) -> bool {
    let r = detection_radius(
        scanner.radius,
        scanner_range,
        target.radius,
        target_signature,
    );
    (scanner.position - target.position).length_squared() <= r * r
}

/// The full `InScannerRange`: same cluster, in range, line of sight. A flag /
/// artifact carrier bypasses range, signature and occlusion after the
/// same-cluster check (`Igc/shipIGC.h:351-369`).
#[allow(clippy::too_many_arguments)] // the native signature's own argument set
pub fn in_scanner_range(
    scanner: SightBody,
    scanner_range: f32,
    scanner_cluster: Option<i16>,
    target: SightBody,
    target_signature: f32,
    target_cluster: Option<i16>,
    asteroids: &[SightBody],
    target_carries_flag: bool,
) -> bool {
    if scanner_cluster.is_none() || scanner_cluster != target_cluster {
        return false; // stationIGC.h:311-313
    }
    if target_carries_flag {
        return true; // shipIGC.h:351-369
    }
    if !in_detect_range(scanner, scanner_range, target, target_signature) {
        return false;
    }
    line_of_sight_exist(scanner.position, target, asteroids) // stationIGC.h:322
}

/// `LineOfSightExist(pcluster, pmodel1, pmodel2)` (`Igc/common.cpp:2324-2398`):
/// the asteroid-occlusion cone test over the cluster's rocks, unchanged.
pub fn line_of_sight_exist(eye: Vector, target: SightBody, asteroids: &[SightBody]) -> bool {
    // V12 = P2 - P1; fOverLengthV12 = 1/|V12|; V12 normalised (common.cpp:2336-2341)
    let v12 = target.position - eye;
    let len_sq12 = v12.length_squared();
    let over_len12 = 1.0 / len_sq12.sqrt();
    let v12n = v12 * over_len12;

    // Angle subtended by the target from the eye (common.cpp:2344)
    let visible_angle = (target.radius * over_len12).asin();

    for obstacle in asteroids {
        // The native skips the target itself (pmodel2 != pmodel); a body is never
        // both target and asteroid here, so no identity check is needed.
        let v13 = obstacle.position - eye; // V13 = P3 - P1
        let len_sq13 = v13.length_squared();
        if len_sq13 < len_sq12 {
            let d = dot(v12n, v13);
            if d > 0.0 {
                let over_len13 = 1.0 / len_sq13.sqrt();
                let cos_sep = d * over_len13; // cosine of separation (common.cpp:2362-2363)
                let radius3 = obstacle.radius * 0.5; // dense-core half-radius (common.cpp:2368)

                // P835 conservative pre-filter, kept exactly as the C# port has it:
                // occlusion needs Acos(cosSep)+visibleAngle < Asin(radius3*overLen13);
                // when the lower bound of the left side already reaches the upper
                // bound of the right side the exact test cannot hold (result-preserving).
                if cos_sep >= 0.0
                    && (1.0 - cos_sep) + visible_angle >= 1.571 * radius3 * over_len13 + 1e-3
                {
                    continue;
                }

                let covered = (radius3 * over_len13).asin();
                let sep = cos_sep.acos();
                let max_sep = sep + visible_angle;
                if max_sep < covered {
                    return false; // common.cpp:2376-2378 (strict <)
                }
            }
        }
    }
    true
}
