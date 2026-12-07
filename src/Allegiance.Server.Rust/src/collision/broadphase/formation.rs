//! Sector pass formation. Native: Igc/clusterIGC.cpp:255-321;
//! shipIGC.cpp:1416-1419, projectileIGC.cpp:53-69, probeigc.cpp:115-118,
//! asteroidigc.cpp:36-39, stationIGC.cpp:244-249, mineigc.cpp:103-116,
//! treasureIGC.cpp:193. Separate lists, eligibility and filters are C# port
//! policy: Model/Sector.cs:2313-2374,2908-2938,3204-3238,3477-3504;
//! Model/Sector.TickOrder.cs:124-167. These are not native attribute bitmasks.
use super::{Collider, SHAPE_SPHERE};
use crate::{
    data::cvh,
    sim::motion::{Orientation, Vector},
};

#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
#[repr(u8)]
pub enum Kind {
    #[default]
    Other = 0,
    Ship = 1,
    Projectile = 2,
    Missile = 3,
    Probe = 4,
    Mine = 5,
    Treasure = 6,
    Asteroid = 7,
    Station = 8,
}
impl Kind {
    pub fn category(self) -> u16 {
        if self == Self::Other {
            0
        } else {
            1 << (self as u8 - 1)
        }
    }
    fn ordnance(self) -> bool {
        matches!(self, Self::Projectile | Self::Missile)
    }
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Filter {
    All,
    Combat,
    ShipAsteroid,
    ShipStation,
    Native,
    Masks,
}
impl Filter {
    pub fn accepts(self, a: &Collider<'_>, b: &Collider<'_>) -> bool {
        let combat_target =
            |k| matches!(k, Kind::Ship | Kind::Probe | Kind::Asteroid | Kind::Station);
        let physical_target = |k| {
            matches!(
                k,
                Kind::Ship
                    | Kind::Asteroid
                    | Kind::Station
                    | Kind::Probe
                    | Kind::Mine
                    | Kind::Treasure
            )
        };
        let combat = (a.kind.ordnance() && combat_target(b.kind))
            || (b.kind.ordnance() && combat_target(a.kind));
        match self {
            Self::All => true,
            Self::Combat => combat,
            Self::ShipAsteroid => {
                (a.kind == Kind::Ship && b.kind == Kind::Asteroid)
                    || (b.kind == Kind::Ship && a.kind == Kind::Asteroid)
            }
            Self::ShipStation => {
                (a.kind == Kind::Ship && b.kind == Kind::Station)
                    || (b.kind == Kind::Ship && a.kind == Kind::Station)
            }
            Self::Native => {
                combat
                    || (a.kind == Kind::Ship && physical_target(b.kind))
                    || (b.kind == Kind::Ship && physical_target(a.kind))
            }
            Self::Masks => a.category & b.mask != 0 && b.category & a.mask != 0,
        }
    }
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Pass {
    Combat,
    ShipAsteroid,
    ShipShip,
    ShipStation,
    Native,
}
impl Pass {
    pub fn filter(self) -> Filter {
        match self {
            Self::Combat => Filter::Combat,
            Self::ShipAsteroid => Filter::ShipAsteroid,
            Self::ShipShip => Filter::All,
            Self::ShipStation => Filter::ShipStation,
            Self::Native => Filter::Native,
        }
    }
}

/// Read-only view of one ordered model/list entry at the stage callback. Caller
/// supplies live membership (including duplicate logical entries), H20 resolved
/// geometry and current native per-model movement starts. No wire-ID sorting.
#[derive(Clone, Debug)]
pub struct Body<'a> {
    pub object: u64,
    pub kind: Kind,
    pub position: Vector,
    /// C# CollisionVelocity: ordinary velocity for ships/ordnance, analytical
    /// swept velocity for treasure. Static probe/mine velocities are ignored.
    pub velocity: Vector,
    pub orientation: Orientation,
    /// Hull type length for ships, type radius for ordnance/probes/stations,
    /// mine proximity radius for mines. Treasure uses native pickup radius 5.
    pub size: f32,
    pub hull: Option<&'a cvh::File<'a>>,
    /// Existing ship.Hull takes precedence only in combat/native formation.
    pub cached_ship_hull: Option<&'a cvh::File<'a>>,
    pub dead: bool,
    pub docked: bool,
    pub parent: bool,
    pub has_mission: bool,
    pub in_sector: bool,
    pub member: bool,
    pub rescue_pending: bool,
    pub valid_position: bool,
    pub movement_start: f64,
}
impl<'a> Body<'a> {
    pub fn new(object: u64, kind: Kind, position: Vector, velocity: Vector, size: f32) -> Self {
        Self {
            object,
            kind,
            position,
            velocity,
            size,
            orientation: Orientation::default(),
            hull: None,
            cached_ship_hull: None,
            dead: false,
            docked: false,
            parent: false,
            has_mission: true,
            in_sector: true,
            member: true,
            rescue_pending: false,
            valid_position: true,
            movement_start: 0.0,
        }
    }
    fn native_live(&self) -> bool {
        match self.kind {
            Kind::Ship => {
                !self.dead
                    && !self.docked
                    && !self.parent
                    && self.in_sector
                    && !self.rescue_pending
                    && self.member
            }
            Kind::Missile | Kind::Probe => !self.dead && self.member,
            Kind::Asteroid | Kind::Station => !self.dead,
            _ => self.member,
        }
    }
}

/// Reusable collider table in registration order, rebuilt at every detect call.
/// Keeping H20 geometry borrowed also prevents accidentally retaining a disposed
/// world's hulls. The owner must freeze source views until H38 finishes reading.
#[derive(Default)]
pub struct Formation<'a> {
    pub colliders: Vec<Collider<'a>>,
    /// False for original early returns (including uniform ship velocities).
    pub detection_enabled: bool,
}
impl<'a> Formation<'a> {
    pub fn new(capacity: usize) -> Self {
        Self {
            colliders: Vec::with_capacity(capacity),
            detection_enabled: false,
        }
    }
    pub fn build(
        &mut self,
        pass: Pass,
        models: &[Body<'a>],
        rocks: &[Body<'a>],
        stations: &[Body<'a>],
        native_motion_time: f64,
    ) {
        self.colliders.clear();
        self.detection_enabled = false;
        let gated = match pass {
            Pass::Combat => !models.iter().any(|m| m.kind.ordnance()),
            Pass::ShipAsteroid => models.is_empty() || rocks.is_empty(),
            Pass::ShipShip => models.len() < 2,
            Pass::ShipStation => models.is_empty() || stations.is_empty(),
            Pass::Native => false,
        };
        if gated {
            return;
        }
        for b in models {
            let include = match pass {
                Pass::Combat => b.kind.ordnance() || matches!(b.kind, Kind::Ship | Kind::Probe),
                Pass::ShipAsteroid => b.kind == Kind::Ship && !b.dead,
                Pass::ShipShip | Pass::ShipStation => {
                    b.kind == Kind::Ship && !b.dead && b.has_mission && !b.docked
                }
                Pass::Native => {
                    b.native_live()
                        && matches!(
                            b.kind,
                            Kind::Ship
                                | Kind::Projectile
                                | Kind::Missile
                                | Kind::Probe
                                | Kind::Mine
                                | Kind::Treasure
                        )
                }
            };
            if include {
                self.add(b, pass, native_motion_time);
            }
        }
        if matches!(pass, Pass::Combat | Pass::ShipAsteroid | Pass::Native) {
            for b in rocks {
                if b.valid_position && (pass != Pass::Native || !b.dead) {
                    self.add(b, pass, native_motion_time);
                }
            }
        }
        if matches!(pass, Pass::Combat | Pass::ShipStation | Pass::Native) {
            for b in stations {
                if (pass == Pass::Native && !b.dead) || (pass != Pass::Native && b.valid_position) {
                    self.add(b, pass, native_motion_time);
                }
            }
        }
        self.detection_enabled = true;
        if pass == Pass::ShipShip {
            self.detection_enabled = self.colliders.len() >= 2
                && !self.colliders.iter().all(|c| {
                    let d = c.velocity - self.colliders[0].velocity;
                    d.0[0] == 0.0 && d.0[1] == 0.0 && d.0[2] == 0.0
                });
        }
    }
    fn add(&mut self, b: &Body<'a>, pass: Pass, native_motion_time: f64) {
        let is_static = matches!(
            b.kind,
            Kind::Probe | Kind::Mine | Kind::Asteroid | Kind::Station
        );
        let velocity = if is_static { Vector::ZERO } else { b.velocity };
        let radius = match b.kind {
            Kind::Ship => 0.5 * b.size,
            Kind::Treasure => 5.0,
            _ => b.size,
        };
        let hull = if b.kind == Kind::Ship && matches!(pass, Pass::Combat | Pass::Native) {
            b.cached_ship_hull.or(b.hull)
        } else if matches!(b.kind, Kind::Ship | Kind::Asteroid | Kind::Station) {
            b.hull
        } else {
            None
        };
        let position = if pass == Pass::Native && !matches!(b.kind, Kind::Asteroid | Kind::Station)
        {
            // Math.Max(0, NaN) propagates NaN. f64::max would ignore it.
            let dt = b.movement_start - native_motion_time;
            let dt = if dt.is_nan() || dt > 0.0 { dt } else { 0.0 };
            Vector(
                (b.position - velocity * dt as f32)
                    .0
                    .map(super::collider::quiet_nan),
            )
        } else if pass == Pass::Native && b.kind == Kind::Station && !b.valid_position {
            Vector::ZERO
        } else {
            b.position
        };
        let mut c = Collider::new(
            b.object, b.kind, position, velocity, hull, radius, is_static,
        );
        c.ordinal = self.colliders.len();
        if b.kind == Kind::Ship {
            c.orientation = b.orientation;
        }
        debug_assert!(c.true_shape >= 0 || c.true_shape == SHAPE_SPHERE);
        self.colliders.push(c);
    }
    /// CollisionDetector.Detect returns before SetStep with fewer than two
    /// colliders; native zero-duration boundary detection explicitly steps all.
    pub fn set_step(&mut self, pass: Pass, dt: f32) {
        if self.detection_enabled
            && (self.colliders.len() >= 2 || (pass == Pass::Native && dt <= 0.0))
        {
            for c in &mut self.colliders {
                c.set_step(0.0, dt);
            }
        }
    }
}
