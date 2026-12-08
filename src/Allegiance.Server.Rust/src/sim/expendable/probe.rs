use super::math::{lead, set_forward, turn};
use super::*;
#[derive(Clone, Copy, Debug, Default)]
pub struct ProbeType {
    pub base: BaseType,
    pub scanner: f32,
    pub burst: f32,
    pub dispersion: f32,
    pub accuracy: f32,
    pub ammo: i16,
    pub ripcord: f32,
    pub projectile: Option<ProjectileType>,
    pub emission: Vector,
}
#[derive(Clone, Copy, Debug)]
pub struct Probe {
    pub id: u64,
    pub kind: ProbeType,
    pub launcher: Option<u64>,
    pub side: Option<i16>,
    pub sector: i16,
    pub position: Vector,
    pub orientation: Orientation,
    pub target: Option<u64>,
    pub fraction: f32,
    pub born: f64,
    pub expires: f64,
    pub last_update: f64,
    pub next_fire: f64,
    pub ammo: i16,
    pub live: bool,
    pub seen_by_all: bool,
}
impl Probe {
    /// Igc/probeigc.cpp:93-154. Two construction draws, including unarmed
    /// probes. Backdated activation occurs before the creation callback.
    #[allow(clippy::too_many_arguments)]
    pub fn new(
        id: u64,
        kind: ProbeType,
        position: Vector,
        launcher: Option<u64>,
        side: Option<i16>,
        sector: i16,
        now: f64,
        created: f64,
        site: &mut impl Site,
    ) -> Self {
        let z = -1.0 + (site.random() * 2.0) as f32;
        let azimuth = (site.random() * (2.0 * std::f32::consts::PI) as f64) as f32;
        let radial = (1.0 - z * z).sqrt();
        let mut orientation = Orientation::default();
        set_forward(
            &mut orientation,
            Vector([radial * azimuth.cos(), radial * azimuth.sin(), z]),
        );
        let p = Self {
            id,
            kind,
            position,
            launcher,
            side,
            sector,
            orientation,
            target: None,
            fraction: 1.0,
            born: now,
            expires: now + kind.base.lifespan as f64,
            last_update: created,
            next_fire: now
                + if kind.base.abilities & 8 != 0 {
                    5.0
                } else {
                    30.0
                },
            ammo: kind.ammo,
            live: true,
            seen_by_all: false,
        };
        if kind.ripcord >= 0.0 && created - now >= kind.ripcord as f64 {
            site.event(Event::Teleport { id, active: true });
        }
        p
    }
    /// Igc/probeigc.h:248-254: +1 is f32 before promotion to the clock.
    pub fn can_ripcord(&self, now: f64, speed: f32) -> bool {
        self.kind.ripcord >= 0.0
            && now - self.born >= self.kind.ripcord as f64
            && now + (speed + 1.0) as f64 <= self.expires
    }
    pub fn remove(&mut self, site: &mut impl Site) {
        if !self.live {
            return;
        }
        site.event(Event::Terminate(self.id));
        self.live = false;
        if self.kind.ripcord >= 0.0 {
            site.event(Event::Teleport {
                id: self.id,
                active: false,
            });
        }
    }
    pub fn destroy(&mut self, site: &mut impl Site) {
        if self.live {
            self.remove(site);
            site.event(Event::ProbeDestroyed(self.id));
        }
    }
    /// Igc/probeigc.h:65-146. Armed friendly immunity excludes RescueAny.
    pub fn receive(&mut self, hit: Hit, site: &mut impl Site) -> DamageResult {
        if hit.amount >= 0.0
            && !site.friendly_fire()
            && hit.launcher.is_some_and(|d| site.allied(self.side, d.side))
            && self.kind.base.abilities & 0x4000 == 0
            && self.kind.projectile.is_some()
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
            return DamageResult::Hull;
        }
        if amount == 0.0 {
            return DamageResult::Hull;
        }
        let old = self.fraction;
        self.fraction = if hp > 0.0 {
            self.fraction - amount / hp
        } else {
            0.0
        };
        if self.fraction <= 0.0 {
            self.fraction = 0.0;
            if old > 0.0 {
                self.remove(site);
                site.event(Event::ProbeDestroyed(self.id));
                return DamageResult::Killed;
            }
        }
        DamageResult::Hull
    }
    pub fn in_scanner_range(&self, target: Target, site: &impl Site) -> bool {
        scanner_range(
            SightBody {
                position: self.position,
                radius: self.kind.base.radius,
            },
            self.kind.scanner * site.scan_factor(self.side),
            target,
            self.sector,
            site,
        )
    }
    fn consider(
        &self,
        t: Target,
        dt: f64,
        speed: f32,
        life: f32,
        distance: &mut f32,
        site: &impl Site,
    ) -> Option<Vector> {
        if !t.present
            || t.sector != self.sector
            || t.dead
            || t.lifepod
            || t.side == self.side
            || site.allied(self.side, t.side)
            || !t.damageable
        {
            return None;
        }
        let is_static = matches!(
            t.kind,
            TargetKind::Probe | TargetKind::Mine | TargetKind::Station | TargetKind::Asteroid
        );
        if !(is_static && self.side.is_some() && t.known || self.in_scanner_range(t, site)) {
            return None;
        }
        let dp = t.position - self.position + t.velocity * dt as f32;
        let d2 = dp.length_squared();
        if d2 >= *distance {
            return None;
        }
        let (time, dir) = lead(dp, t.velocity * self.kind.accuracy, speed, t.radius);
        if time > life {
            return None;
        }
        *distance = d2;
        Some(dir)
    }
    /// Igc/probeigc.cpp:333-532, including category precedence, strict fire
    /// clock, burst catch-up, reveal before emission and post-burst ammo wear.
    pub fn update(&mut self, now: f64, site: &mut impl Site) {
        if !self.live || now <= self.last_update {
            return;
        }
        if now >= self.expires {
            self.destroy(site);
            self.last_update = now;
            return;
        }
        let activation = self.born + self.kind.ripcord as f64;
        if self.kind.ripcord >= 0.0 && self.last_update < activation && activation <= now {
            site.event(Event::Teleport {
                id: self.id,
                active: true,
            });
        }
        if let Some(projectile) = self.kind.projectile
            && self.next_fire < now
        {
            self.fire(now, projectile, site);
        }
        self.last_update = now;
    }
    fn fire(&mut self, now: f64, projectile: ProjectileType, site: &mut impl Site) {
        let life = if self.kind.ammo == 0 {
            projectile.lifespan * site.lifespan_energy(self.side)
        } else {
            projectile.lifespan
        };
        let speed = if self.kind.ammo != 0 {
            projectile.speed * site.speed_ammo(self.side)
        } else {
            projectile.speed
        };
        if self.next_fire < self.last_update {
            self.next_fire = self.last_update;
        }
        let dt = self.next_fire - self.last_update;
        let limit = speed * life / 1.05;
        let mut distance = limit * limit;
        let abilities = self.kind.base.abilities;
        let mut direction = None;
        if abilities & 0x1000 != 0 {
            if let Some(mut t) = self.target.and_then(|id| site.target(id)) {
                if t.kind == TargetKind::Ship
                    && let Some(parent) = t.parent.and_then(|id| site.target(id))
                {
                    t = parent;
                }
                direction = self.consider(t, dt, speed, life, &mut distance, site);
            }
        } else {
            let aoe = projectile.blast_radius > 1.0;
            let categories = [
                (TargetKind::Station, abilities & 0x20 != 0),
                (TargetKind::Missile, aoe && abilities & 0x80 != 0),
                (TargetKind::Ship, abilities & 0x40 != 0),
                (TargetKind::Missile, !aoe && abilities & 0x80 != 0),
            ];
            for (kind, enabled) in categories {
                if !enabled || direction.is_some() {
                    continue;
                }
                let mut index = 0;
                while let Some(t) = site.target_at(index) {
                    index += 1;
                    if t.kind == kind
                        && let Some(dir) = self.consider(t, dt, speed, life, &mut distance, site)
                    {
                        direction = Some(dir);
                    }
                }
            }
        }
        let Some(direction) = direction else {
            self.next_fire = now;
            return;
        };
        if !self.seen_by_all {
            self.seen_by_all = site.reveal_probe(self.id, self.side);
        }
        turn(&mut self.orientation, direction);
        let position = self.position + self.orientation.times(self.kind.emission);
        let mut shots = 0i32;
        loop {
            let mut forward = direction;
            if self.kind.dispersion != 0.0 {
                let r = (site.random() * self.kind.dispersion as f64) as f32;
                let a = (site.random() * (2.0 * std::f32::consts::PI) as f64) as f32;
                forward = forward
                    + (Vector(self.orientation.0[0]) * (r * a.cos())
                        + Vector(self.orientation.0[1]) * (r * a.sin()));
                forward = super::super::fire::normalize(forward);
            }
            site.shot(
                self.id,
                self.launcher,
                Shot {
                    part_id: -1,
                    mount: 0,
                    scheduled: self.next_fire,
                    born: self.next_fire,
                    position,
                    velocity: forward * speed,
                    forward,
                    lifespan: life,
                    projectile,
                },
            );
            shots += 1;
            self.next_fire += self.kind.burst as f64;
            if self.next_fire >= now {
                break;
            }
        }
        if self.ammo > 0 {
            self.ammo = self.ammo.wrapping_sub(shots as i16);
            if self.ammo <= 0 {
                self.ammo = 0;
                self.destroy(site);
            }
        }
    }
}

#[derive(Clone, Copy, Debug)]
pub struct ProbeVision {
    pub side: i16,
    pub known: bool,
    pub scanner: bool,
    pub friendly: bool,
    pub retained: bool,
}
/// Igc/probeigc.cpp:444-465. `scanner` means an actual scanner in this cluster:
/// stations, probes, or unboarded/undocked ships (clusterIGC.h:145-148).
/// The host resolves side groups and scanner membership live before each call.
pub fn reveal_on_firing(sides: &mut [ProbeVision], allow_allied_viz: bool) -> bool {
    let mut all = true;
    for side in sides {
        if side.known {
            side.retained = true;
        } else if side.scanner || allow_allied_viz && side.friendly {
            side.known = true;
            side.retained = true;
        } else {
            all = false;
        }
    }
    all
}
impl Probe {
    /// Factory post-registration rejection (probeigc.cpp:200-212,
    /// missionigc.cpp:3370-3378). Call before the creation/export callback.
    /// Construction activation and the removal notification still occur.
    pub fn reject_inside_asteroid(&mut self, site: &mut impl Site) -> bool {
        if self.kind.ripcord < 0.0 {
            return false;
        }
        let mut index = 0;
        while let Some(rock) = site.rock(index) {
            index += 1;
            if (self.position - rock.position).length() < rock.radius - 5.0 {
                self.remove(site);
                return true;
            }
        }
        false
    }
}
