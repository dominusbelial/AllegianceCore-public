use super::math::{dot, intercept, set_forward, turn_to};
use super::*;
#[derive(Clone, Copy, Debug, Default)]
pub struct MissileType {
    pub base: BaseType,
    pub acceleration: f32,
    pub turn_rate: f32,
    pub initial_speed: f32,
    pub lock_time: f32,
    pub ready_time: f32,
    pub max_lock: f32,
    pub chaff_resistance: f32,
    pub lock_angle: f32,
    pub power: f32,
    pub blast_power: f32,
    pub blast_radius: f32,
    pub damage_type: u8,
}
#[derive(Clone, Copy, Debug)]
pub struct Missile {
    pub id: u64,
    pub kind: MissileType,
    pub sector: i16,
    pub launcher: Option<u64>,
    pub target: Option<u64>,
    pub position: Vector,
    pub velocity: Vector,
    pub orientation: Orientation,
    pub lock_fraction: f32,
    pub dud: bool,
    pub fraction: f32,
    pub impact_time: f32,
    pub ready: f64,
    pub expires: f64,
    pub last_update: f64,
    pub live: bool,
    pub reason: EndReason,
}
#[derive(Clone, Copy, Debug)]
pub struct Launch {
    pub id: u64,
    pub sector: i16,
    pub launcher: Option<u64>,
    pub target: Option<u64>,
    pub position: Vector,
    pub velocity: Vector,
    pub forward: Vector,
    pub now: f64,
    pub lock_fraction: f32,
    pub dud: bool,
}
impl Missile {
    /// Igc/missileigc.cpp:78-128. Launch input contains inherited carrier
    /// velocity and extrapolated muzzle position (Ship.FireMissile policy).
    pub fn new(kind: MissileType, launch: Launch, site: &impl Site) -> Self {
        let mut orientation = Orientation::default();
        set_forward(&mut orientation, launch.forward);
        let impact_time = if let Some(target) = launch.target.and_then(|id| site.target(id))
            && kind.acceleration > 0.0
        {
            kind.ready_time
                + (2.0 / kind.acceleration
                    * (target.position - launch.position
                        + (target.velocity - launch.velocity) * kind.ready_time)
                        .length())
                .sqrt()
        } else {
            0.0
        };
        Self {
            id: launch.id,
            kind,
            sector: launch.sector,
            launcher: launch.launcher,
            target: launch.target,
            position: launch.position,
            velocity: launch.velocity,
            orientation,
            lock_fraction: launch.lock_fraction,
            dud: launch.dud,
            fraction: 1.0,
            impact_time,
            ready: launch.now + kind.ready_time as f64,
            expires: launch.now + kind.base.lifespan as f64,
            last_update: launch.now,
            live: true,
            reason: EndReason::Hit,
        }
    }
    pub fn forward(&self) -> Vector {
        self.orientation.forward()
    }
    fn blast(&self, now: f64, position: Vector, site: &mut impl Site) {
        if self.kind.blast_power != 0.0 {
            site.explosion(Explosion {
                damage_type: self.kind.damage_type,
                amount: self.kind.blast_power * site.missile_damage(self.launcher),
                radius: self.kind.blast_radius,
                time: now,
                position,
                launcher: self.launcher.and_then(|id| site.dealer(id)),
                source_part: self.kind.base.id,
            });
        }
    }
    pub fn terminate(&mut self, site: &mut impl Site) {
        if self.live {
            self.live = false;
            site.event(Event::Terminate(self.id));
        }
    }
    /// Igc/missileigc.cpp:354-419. No seeker RNG draw. Invalid-state and bounded
    /// intercept fallbacks are the explicit C# MSL-1 policies.
    pub fn update(&mut self, now: f64, deferred: bool, site: &mut impl Site) {
        if !self.live || now <= self.last_update {
            return;
        }
        if self.last_update >= self.expires {
            self.terminate(site);
            self.blast(now, self.position, site);
            self.reason = EndReason::Expired;
            site.event(Event::MissileDestroyed {
                id: self.id,
                reason: self.reason,
            });
            self.last_update = now;
            return;
        }
        let dt = (now - self.last_update) as f32;
        if now > self.ready {
            let active = (now - self.ready.max(self.last_update)) as f32;
            if let Some(id) = self.target
                && !site
                    .target(id)
                    .is_some_and(|t| t.present && t.sector == self.sector)
            {
                self.target = None;
            }
            if let Some(target) = self.target.and_then(|id| site.target(id))
                && self.kind.acceleration > 0.0
            {
                let dp = target.position - self.position;
                let dv = target.velocity * self.lock_fraction - self.velocity;
                self.impact_time = intercept(dp, dv, self.kind.acceleration, self.impact_time);
                let direction = dp + dv * self.impact_time;
                if direction.length_squared() > 0.0 {
                    turn_to(
                        &mut self.orientation,
                        direction,
                        self.kind.turn_rate * active * site.turn_factor(self.launcher),
                    );
                }
            }
            let delta = self.forward() * (self.kind.acceleration * active);
            self.velocity = self.velocity + delta;
            if self.ready > self.last_update {
                self.position = self.position + delta * (self.ready - self.last_update) as f32;
            }
            self.impact_time -= active;
        }
        if !deferred {
            self.position = self.position + self.velocity * dt;
        }
        if !self
            .position
            .0
            .iter()
            .chain(self.velocity.0.iter())
            .all(|x| x.is_finite())
            || !self.impact_time.is_finite()
        {
            self.terminate(site);
            self.reason = EndReason::Invalid;
            site.event(Event::MissileDestroyed {
                id: self.id,
                reason: self.reason,
            });
        }
        self.last_update = now;
    }
    /// Igc/missileigc.h:79-145; FedSrv.CPP:12524-12529 secondary explosion.
    pub fn receive(&mut self, hit: Hit, site: &mut impl Site) -> DamageResult {
        let side = self
            .launcher
            .and_then(|id| site.dealer(id))
            .and_then(|d| d.side);
        if hit.amount >= 0.0
            && !site.friendly_fire()
            && hit.launcher.is_some_and(|d| site.allied(side, d.side))
        {
            return DamageResult::None;
        }
        let mut amount = hit.amount * site.damage_constant(hit.damage_type, self.kind.base.defense);
        if let Some(d) = hit.launcher
            && d.kind == super::super::fire::DealerKind::Ship
        {
            amount *= d.experience;
        }
        let hp = self.kind.base.hit_points;
        if amount < 0.0 {
            if hp > 0.0 {
                self.fraction = super::math::min(1.0, self.fraction - amount / hp);
            }
        } else if amount != 0.0 {
            let old = self.fraction;
            self.fraction = if hp > 0.0 {
                super::math::max(0.0, self.fraction - amount / hp)
            } else {
                0.0
            };
            if self.fraction <= 0.0 && old > 0.0 {
                self.terminate(site);
                self.reason = EndReason::ShotDown;
                site.event(Event::MissileDestroyed {
                    id: self.id,
                    reason: self.reason,
                });
                if hit.position1 != Vector::ZERO {
                    self.blast(hit.time, hit.position1, site);
                }
                return DamageResult::Killed;
            }
        }
        DamageResult::Hull
    }
    /// H39/H38's ordered impact seam, Igc/missileigc.cpp:423-531. Host supplies
    /// actual impact placements and current target; duds ignore contacts.
    pub fn impact(
        &mut self,
        target: Target,
        time: f64,
        offset: f32,
        p1: Vector,
        p2: Vector,
        site: &mut impl Site,
    ) -> DamageResult {
        if !self.live
            || self.dud
            || !target.present
            || target.dead
            || !site.present(target.id)
            || Some(target.id) == self.launcher
        {
            return DamageResult::None;
        }
        if matches!(
            target.kind,
            TargetKind::Mine | TargetKind::Chaff | TargetKind::Missile
        ) {
            return DamageResult::None;
        }
        if target.kind == TargetKind::Warp {
            if self.kind.base.abilities & 6 != 0 {
                site.prepare_warp_bomb(self.id, target.id, time);
            } else {
                self.position = p1;
            }
            self.terminate(site);
            if self.kind.base.abilities & 6 != 0 {
                site.warp_bomb(self.id, target.id, time);
            } else {
                self.blast(time, p1, site);
            }
            if self.launcher.is_some() {
                site.event(Event::MissileDestroyed {
                    id: self.id,
                    reason: self.reason,
                });
            }
            return DamageResult::None;
        }
        if target.kind == TargetKind::Station && offset <= 0.0 {
            return DamageResult::None;
        }
        let launcher = self.launcher.and_then(|id| site.dealer(id));
        if target.kind == TargetKind::Ship
            && self.kind.power >= 0.0
            && launcher.is_some_and(|d| d.side.is_some() && d.side == target.side)
        {
            return DamageResult::None;
        }
        // C# only special-cases non-warp warp-bombs on the ship branch.
        if target.kind == TargetKind::Ship && self.kind.base.abilities & 6 != 0 {
            self.terminate(site);
            if self.launcher.is_some() {
                site.event(Event::MissileDestroyed {
                    id: self.id,
                    reason: self.reason,
                });
            }
            return DamageResult::None;
        }
        let amount = self.kind.power * site.missile_damage(self.launcher);
        let result = site.receive(
            target.id,
            Hit {
                damage_type: self.kind.damage_type,
                amount,
                time,
                position1: p1,
                position2: p2,
                launcher,
            },
        );
        if target.kind == TargetKind::Station
            && self.kind.base.abilities & 1 != 0
            && self.kind.base.abilities & 6 == 0
        {
            site.capture_station(self.id, target.id, time);
        }
        if target.kind == TargetKind::Ship
            && result != DamageResult::None
            && let Some(id) = self.launcher
        {
            site.victim_damaged(id, target.id, amount);
        }
        self.terminate(site);
        if self.kind.base.abilities & 1 == 0 {
            self.blast(time, p1, site);
        }
        site.retire_dead(target.id);
        if self.launcher.is_some() {
            site.event(Event::MissileDestroyed {
                id: self.id,
                reason: self.reason,
            });
        }
        result
    }
}
/// Igc/magazineigc.cpp:104-178. Target eligibility includes the C# docked,
/// present/visible and ECM guards; lock quality is normalized before launch.
#[allow(clippy::too_many_arguments)]
pub fn update_lock(
    lock: &mut f32,
    kind: MissileType,
    ship: Target,
    orientation: Orientation,
    target: Option<Target>,
    ripcord: bool,
    dt: f64,
    site: &impl Site,
) {
    let Some(target) = target.filter(|t| {
        !ripcord
            && ship.side.is_some()
            && !t.docked
            && t.present
            && t.sector == ship.sector
            && t.visible
            && !site.allied(ship.side, t.side)
            && if kind.base.abilities & 6 != 0 {
                t.kind == TargetKind::Warp
            } else {
                t.damageable && !t.dead
            }
    }) else {
        *lock = 0.0;
        return;
    };
    let dp = target.position - ship.position;
    let l = dp.length_squared();
    let life = kind.base.lifespan;
    let range = kind.initial_speed * life + 0.5 * kind.acceleration * life * life;
    if !(l > 1.0 && l < range * range) {
        *lock = 0.0;
        return;
    }
    if kind.max_lock == 0.0 {
        *lock = 1.0;
        return;
    }
    if kind.lock_angle <= 0.0 {
        *lock = 0.0;
        return;
    }
    let dir = super::super::fire::normalize(dp);
    let d = -dot(dir, orientation.backward()) as f64;
    let angle = if d >= 1.0 {
        0.0
    } else if d <= -1.0 {
        std::f32::consts::PI
    } else {
        (d as f32).acos()
    };
    let mut v = (kind.lock_angle - angle) / kind.lock_angle;
    if v < 0.0 {
        v *= kind.lock_time;
    }
    let ecm = if target.kind == TargetKind::Ship && target.ecm > 0.0 {
        target.ecm
    } else {
        1.0
    };
    *lock = (*lock + v * dt as f32 / (kind.lock_time * ecm)).clamp(0.0, 1.0);
}
/// Magazine load/readiness and server early-request policy (FedSrv.CPP:5433-
/// 5434,5507-5510). Caller performs original target validation and cargo reload
/// after the synchronous creation callback, against H40's mounted part state.
#[allow(clippy::too_many_arguments)]
pub fn prepare_launch(
    kind: MissileType,
    amount: i16,
    mounted: f32,
    time_loaded: &mut f64,
    lock: &mut f32,
    now: f64,
    client: bool,
    requested: Option<f32>,
) -> Option<(f32, bool)> {
    if amount <= 0 || (!client && (mounted < 1.0 || *time_loaded >= now)) {
        return None;
    }
    let dud = client && (mounted < 1.0 || now + 0.5 < *time_loaded);
    *time_loaded = now.max(*time_loaded) + kind.base.load_time as f64;
    let mut requested = requested
        .filter(|l| l.is_finite())
        .map(|l| l.clamp(0.0, 1.0))
        .unwrap_or(*lock);
    if client {
        requested = requested.min(*lock);
    }
    let fraction = requested * kind.max_lock;
    *lock = 0.0;
    Some((fraction, dud))
}
impl Launch {
    /// Ship.FireMissile's literal origin extrapolation and inherited velocity.
    /// Native FedSrv.CPP:5468-5494; hull muzzle offset is a C# port policy.
    #[allow(clippy::too_many_arguments)]
    pub fn from_ship(
        id: u64,
        kind: MissileType,
        ship: Target,
        orientation: Orientation,
        last_update: f64,
        now: f64,
        target: Option<u64>,
        lock_fraction: f32,
        dud: bool,
    ) -> Self {
        let forward = orientation.forward();
        Self {
            id,
            sector: ship.sector,
            launcher: Some(ship.id),
            target,
            position: ship.position + ship.velocity * (now - last_update) as f32,
            velocity: forward * kind.initial_speed + ship.velocity,
            forward,
            now,
            lock_fraction,
            dud,
        }
    }
}
