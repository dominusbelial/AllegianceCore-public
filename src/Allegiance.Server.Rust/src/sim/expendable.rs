//! RS-H42 expendables. Native anchors and C# port policies are enumerated in
//! docs/parity/rs-h42-expendables.csv. Host identities and all callbacks are
//! synchronous; callers publish deferred movement at the H36 boundary.
mod combat;
mod math;
mod mine;
mod missile;
mod notify;
mod probe;
mod system;
use super::{
    fire::{DamageResult, Dealer, Explosion, Hit, ProjectileType, Shot},
    motion::{Orientation, Vector},
};
pub use combat::*;
pub use math::{SightBody, scanner_range};
pub use mine::*;
pub use missile::*;
pub use notify::*;
pub use probe::*;
pub use system::*;

#[derive(Clone, Copy, Debug, Default)]
pub struct BaseType {
    pub id: i16,
    pub radius: f32,
    pub lifespan: f32,
    pub load_time: f32,
    pub signature: f32,
    pub hit_points: f32,
    pub defense: u8,
    pub abilities: i16,
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum TargetKind {
    Ship,
    Missile,
    Probe,
    Mine,
    Station,
    Asteroid,
    Warp,
    Chaff,
}
/// Live host view. `visible` is the original ownership/visibility predicate;
/// `known` permits already-seen static probe targets to bypass scanner geometry.
#[derive(Clone, Copy, Debug)]
pub struct Target {
    pub id: u64,
    pub kind: TargetKind,
    pub position: Vector,
    pub velocity: Vector,
    pub radius: f32,
    pub side: Option<i16>,
    pub sector: i16,
    pub present: bool,
    pub dead: bool,
    pub damageable: bool,
    pub visible: bool,
    pub known: bool,
    pub docked: bool,
    pub lifepod: bool,
    pub carries_flag: bool,
    pub signature: f32,
    pub signature_scale: f32,
    pub ecm: f32,
    pub parent: Option<u64>,
}
impl Target {
    pub fn ship(
        id: u64,
        side: Option<i16>,
        sector: i16,
        position: Vector,
        velocity: Vector,
        radius: f32,
    ) -> Self {
        Self {
            id,
            side,
            sector,
            position,
            velocity,
            radius,
            kind: TargetKind::Ship,
            present: true,
            dead: false,
            damageable: true,
            visible: true,
            known: false,
            docked: false,
            lifepod: false,
            carries_flag: false,
            signature: 1.0,
            signature_scale: 1.0,
            ecm: 1.0,
            parent: None,
        }
    }
}
#[derive(Clone, Copy, Debug)]
pub enum Event {
    Launch(u64),
    Lock {
        ship: u64,
        fraction: f32,
    },
    Spoof {
        missile: u64,
        chaff: u64,
    },
    Terminate(u64),
    MissileDestroyed {
        id: u64,
        reason: EndReason,
    },
    MineDestroyed(u64),
    ProbeDestroyed(u64),
    Teleport {
        id: u64,
        active: bool,
    },
    MineHit {
        mine: u64,
        ship: u64,
        p1: Vector,
        p2: Vector,
    },
    Scan {
        probe: u64,
        target: u64,
        seen: bool,
    },
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum EndReason {
    Hit,
    Expired,
    ShotDown,
    Invalid,
}
/// Allocation-free host seam. `target_at` follows the original registration
/// order; return None at its end, including still-present candidates only.
/// `present` must reflect earlier synchronous callbacks. Shots go straight to
/// H41's reusable FireSystem; `receive` routes H41 health/tracking/kill credit.
pub trait Site {
    fn random(&mut self) -> f64;
    fn target(&self, id: u64) -> Option<Target>;
    fn target_at(&self, index: usize) -> Option<Target>;
    fn present(&self, _id: u64) -> bool {
        true
    }
    fn allied(&self, a: Option<i16>, b: Option<i16>) -> bool {
        a.is_some() && a == b
    }
    fn dealer(&self, _id: u64) -> Option<Dealer> {
        None
    }
    fn turn_factor(&self, _launcher: Option<u64>) -> f32 {
        1.0
    }
    fn missile_damage(&self, _launcher: Option<u64>) -> f32 {
        1.0
    }
    fn scan_factor(&self, _side: Option<i16>) -> f32 {
        1.0
    }
    fn speed_ammo(&self, _side: Option<i16>) -> f32 {
        1.0
    }
    fn lifespan_energy(&self, _side: Option<i16>) -> f32 {
        1.0
    }
    fn friendly_fire(&self) -> bool {
        false
    }
    fn damage_constant(&self, _damage: u8, _defense: u8) -> f32 {
        1.0
    }
    fn rock(&self, _index: usize) -> Option<SightBody> {
        None
    }
    fn event(&mut self, _event: Event) {}
    fn shot(&mut self, _probe: u64, _launcher: Option<u64>, _shot: Shot) {}
    fn receive(&mut self, _target: u64, _hit: Hit) -> DamageResult {
        DamageResult::None
    }
    fn victim_damaged(&mut self, _launcher: u64, _victim: u64, _amount: f32) {}
    fn explosion(&mut self, _explosion: Explosion) {}
    fn reveal_probe(&mut self, _probe: u64, _side: Option<i16>) -> bool {
        false
    }
    /// Transit owner prepares the timed effect before termination callbacks.
    fn prepare_warp_bomb(&mut self, _missile: u64, _warp: u64, _time: f64) {}
    fn warp_bomb(&mut self, _missile: u64, _warp: u64, _time: f64) {}
    fn retire_dead(&mut self, _target: u64) {}
    fn capture_station(&mut self, _missile: u64, _station: u64, _time: f64) {}
}

#[derive(Clone, Copy, Debug)]
pub struct ChaffType {
    pub base: BaseType,
    pub strength: f32,
}
#[derive(Clone, Copy, Debug)]
pub struct Chaff {
    pub id: u64,
    pub kind: ChaffType,
    pub position: Vector,
    pub velocity: Vector,
    pub born: f64,
    pub last_update: f64,
    pub expires: f64,
    pub radius: f32,
    pub live: bool,
}
impl Chaff {
    /// Igc/chaffigc.cpp:50-61; hull emission (FedSrv.CPP:5683-5684) is resolved
    /// by the host, preserving Ship.DeployChaff's optional emission policy.
    pub fn new(id: u64, kind: ChaffType, position: Vector, velocity: Vector, now: f64) -> Self {
        Self {
            id,
            kind,
            position,
            velocity,
            born: now,
            last_update: now,
            expires: now + kind.base.lifespan as f64,
            radius: 1.0,
            live: true,
        }
    }
    pub fn update(&mut self, now: f64, deferred: bool, site: &mut impl Site) {
        if !self.live || now <= self.last_update {
            return;
        }
        let left = self.expires - now;
        if left <= 0.0 {
            self.live = false;
            site.event(Event::Terminate(self.id));
        } else {
            if self.kind.base.lifespan > 0.0 {
                let r =
                    self.kind.base.radius * (1.0 - left / self.kind.base.lifespan as f64) as f32;
                self.radius = if r > 1.0 { r } else { 1.0 };
            }
            if !deferred {
                self.position = self.position + self.velocity * (now - self.last_update) as f32;
            }
        }
        self.last_update = now;
    }
}
/// FedSrv/FedSrv.CPP:5694-5707; exactly one double draw per missile targeting
/// this ship, including zero-strength cases. The seeker itself consumes none.
pub fn spoof(missile: &mut Missile, ship: u64, chaff: Chaff, site: &mut impl Site) -> bool {
    if !missile.live || missile.target != Some(ship) {
        return false;
    }
    let strength = chaff.kind.strength;
    let resistance = missile.kind.chaff_resistance;
    let cm = strength * resistance;
    let f = if strength > resistance {
        cm - 0.5 * resistance * resistance
    } else {
        0.5 * strength * strength
    };
    let roll = (site.random() * cm as f64) as f32;
    if roll <= f {
        missile.target = Some(chaff.id);
        site.event(Event::Spoof {
            missile: missile.id,
            chaff: chaff.id,
        });
        true
    } else {
        false
    }
}

// Resolve immutable H19 rows once, outside the hot tick. Projectile resolution
// for a probe remains an explicit lookup, never a second copy of core storage.
macro_rules! base_from {
    ($p:ident) => {
        BaseType {
            id: $p.expendable_type_id,
            radius: $p.radius.value(),
            lifespan: $p.lifespan.value(),
            load_time: $p.load_time.value(),
            signature: $p.signature.value(),
            hit_points: $p.hit_points.value(),
            defense: $p.defense_type,
            abilities: $p.eabm_capabilities.0,
        }
    };
}
impl From<&crate::data::records::Missile> for MissileType {
    fn from(p: &crate::data::records::Missile) -> Self {
        Self {
            base: base_from!(p),
            acceleration: p.acceleration.value(),
            turn_rate: p.turn_rate.value(),
            initial_speed: p.initial_speed.value(),
            lock_time: p.lock_time.value(),
            ready_time: p.ready_time.value(),
            max_lock: p.max_lock.value(),
            chaff_resistance: p.chaff_resistance.value(),
            lock_angle: p.lock_angle.value(),
            power: p.power.value(),
            blast_power: p.blast_power.value(),
            blast_radius: p.blast_radius.value(),
            damage_type: p.damage_type,
        }
    }
}
impl From<&crate::data::records::Mine> for MineType {
    fn from(p: &crate::data::records::Mine) -> Self {
        Self {
            base: base_from!(p),
            mine_radius: p.mine_radius.value(),
            power: p.power.value(),
            endurance: p.endurance.value(),
            damage_type: p.damage_type,
        }
    }
}
impl From<&crate::data::records::Chaff> for ChaffType {
    fn from(p: &crate::data::records::Chaff) -> Self {
        Self {
            base: base_from!(p),
            strength: p.chaff_strength.value(),
        }
    }
}
impl From<&crate::data::records::Probe> for ProbeType {
    fn from(p: &crate::data::records::Probe) -> Self {
        Self {
            base: base_from!(p),
            scanner: p.scanner_range.value(),
            burst: p.dtime_burst.value(),
            dispersion: p.dispersion.value(),
            accuracy: p.accuracy.value(),
            ammo: p.ammo,
            ripcord: p.dt_ripcord.value(),
            projectile: None,
            emission: Vector::ZERO,
        }
    }
}
impl Chaff {
    /// Ship.DeployChaff: plain pose by default; optional resolved hull-local
    /// frame offset and +up*5 emission (FedSrv.CPP:5683-5684).
    pub fn from_ship(
        id: u64,
        kind: ChaffType,
        ship: Target,
        orientation: Orientation,
        now: f64,
        hull_emission: Option<Vector>,
    ) -> Self {
        let (position, velocity) = if let Some(local) = hull_emission {
            (
                ship.position + orientation.times(local),
                ship.velocity + Vector(orientation.0[1]) * 5.0,
            )
        } else {
            (ship.position, ship.velocity)
        };
        Self::new(id, kind, position, velocity, now)
    }
}
