use super::*;
#[derive(Clone, Copy, Debug, Default)]
pub struct MineType {
    pub base: BaseType,
    pub mine_radius: f32,
    pub power: f32,
    pub endurance: f32,
    pub damage_type: u8,
}
#[derive(Clone, Copy, Debug)]
pub struct Mine {
    pub id: u64,
    pub kind: MineType,
    pub position: Vector,
    pub launcher: Option<u64>,
    pub side: Option<i16>,
    pub sector: i16,
    pub born: f64,
    pub last_update: f64,
    pub expires: f64,
    pub fraction: f32,
    pub live: bool,
}
impl Mine {
    /// Igc/mineigc.cpp:88-116; C# retains launcher unconditionally.
    pub fn new(
        id: u64,
        kind: MineType,
        position: Vector,
        launcher: Option<u64>,
        side: Option<i16>,
        sector: i16,
        now: f64,
    ) -> Self {
        Self {
            id,
            kind,
            position,
            launcher,
            side,
            sector,
            born: now,
            last_update: now,
            expires: now + kind.base.lifespan as f64,
            fraction: 1.0,
            live: true,
        }
    }
    pub fn destroy(&mut self, site: &mut impl Site) {
        if self.live {
            self.live = false;
            site.event(Event::Terminate(self.id));
        }
        if self.launcher.is_some() {
            site.event(Event::MineDestroyed(self.id));
        }
    }
    /// Igc/mineigc.cpp:150-156 strict expiry, unlike probe/chaff equality.
    pub fn update(&mut self, now: f64, site: &mut impl Site) {
        if !self.live || now <= self.last_update {
            return;
        }
        if now > self.expires {
            self.destroy(site);
        }
        self.last_update = now;
    }
    fn decay(&mut self, amount: f32) -> (f32, f32) {
        let endurance = self.kind.endurance;
        if endurance <= 0.0 {
            self.fraction = 0.0;
            return (0.0, 0.0);
        }
        let old = endurance * self.fraction;
        let new = old * (-amount / endurance).exp();
        self.fraction = new / endurance;
        (old - new, new)
    }
    /// Igc/mineigc.h:170-181; zero-endurance guard is C# port policy.
    pub fn reduce_strength(&mut self, amount: f32, site: &mut impl Site) {
        self.decay(amount);
        if self.fraction < 0.25 {
            self.destroy(site);
        }
    }
    /// Igc/mineigc.h:116-142: contact wear uses endurance < 1, not fraction.
    pub fn attrition(&mut self, amount: f32, site: &mut impl Site) -> f32 {
        let (damage, new) = self.decay(amount);
        if new < 1.0 {
            self.destroy(site);
        }
        damage
    }
    /// C# Sector.ResolveMineDetonations: tick-start overlap and exit dwell,
    /// moving enemy ships only. Worst-hit accumulation is owned by MinePass.
    pub fn contact(
        &mut self,
        ship: Target,
        now: f64,
        dt: f32,
        site: &mut impl Site,
    ) -> Option<MineHit> {
        if !self.live
            || now < self.born + 1.0
            || ship.kind != TargetKind::Ship
            || ship.dead
            || Some(ship.id) == self.launcher
            || self.side.is_some() && ship.side == self.side
        {
            return None;
        }
        let [vx, vy, vz] = ship.velocity.0;
        let a = vx * vx + vy * vy + vz * vz;
        if a <= 1.0 {
            return None;
        }
        let rme = self.kind.mine_radius;
        let rhim = ship.radius;
        let r = rme + rhim;
        let dp = ship.position - self.position;
        let dp2 = dp.length_squared();
        if dp2 > r * r {
            return None;
        }
        let [px, py, pz] = (self.position - ship.position).0;
        let half = px as f64 * vx as f64 + py as f64 * vy as f64 + pz as f64 * vz as f64;
        let c = dp2 as f64 - r as f64 * r as f64;
        let disc = half * half - a as f64 * c;
        if disc < 0.0 {
            return None;
        }
        let exit = ((half + disc.sqrt()) / a as f64) as f32;
        if exit <= 0.0 {
            return None;
        }
        let dwell = if exit < dt { exit } else { dt };
        let amount =
            dwell * a * self.kind.power * rhim * rhim * (1.0 / (5.0 * 5.0 * 100.0)) / (2.0 * rme);
        let damage = self.attrition(amount, site);
        if damage <= 0.0 {
            return None;
        }
        Some(MineHit {
            mine: self.id,
            ship: ship.id,
            launcher: self.launcher,
            damage_type: self.kind.damage_type,
            damage,
            time: now,
            p1: ship.position,
            p2: ship.position
                + ship.velocity * ((10.0 + rhim) / a.sqrt())
                + random_position(10.0, now, ship.id as i32, self.id as i32),
        })
    }
}
#[derive(Clone, Copy, Debug)]
pub struct MineHit {
    pub mine: u64,
    pub ship: u64,
    pub launcher: Option<u64>,
    pub damage_type: u8,
    pub damage: f32,
    pub time: f64,
    pub p1: Vector,
    pub p2: Vector,
}
/// C# deterministic mine spark policy, Sector.cs DeterministicRandomPosition;
/// native mineigc.h:132 uses its global RNG instead. No mission stream draws.
fn random_position(radius: f32, time: f64, ship: i32, mine: i32) -> Vector {
    let mut s = time.to_bits()
        ^ (ship as u32 as u64).wrapping_mul(0x9E3779B97F4A7C15)
        ^ (mine as u32 as u64).wrapping_mul(0xBF58476D1CE4E5B9);
    if s == 0 {
        s = 0x9E3779B97F4A7C15;
    }
    let u1 = split(&mut s);
    let u2 = split(&mut s);
    let u3 = split(&mut s);
    let theta = u1 * std::f32::consts::PI * 2.0;
    let z = 2.0 * u2 - 1.0;
    let sr = (1.0 - z * z).max(0.0).sqrt();
    let r = radius * u3.cbrt();
    Vector([sr * theta.cos() * r, sr * theta.sin() * r, z * r])
}
fn split(s: &mut u64) -> f32 {
    *s = s.wrapping_add(0x9E3779B97F4A7C15);
    let mut z = *s;
    z = (z ^ (z >> 30)).wrapping_mul(0xBF58476D1CE4E5B9);
    z = (z ^ (z >> 27)).wrapping_mul(0x94D049BB133111EB);
    z ^= z >> 31;
    (z & 0xffffff) as f32 / 16777216.0
}
/// Reusable worst-hit store. Feed mines and ships in registration order then
/// apply ships in reverse order (clusterIGC.cpp:322-335, shipIGC.h:1998-2035).
pub struct MinePass {
    hits: Vec<MineHit>,
}
impl MinePass {
    pub fn new(capacity: usize) -> Self {
        Self {
            hits: Vec::with_capacity(capacity),
        }
    }
    pub fn clear(&mut self) {
        self.hits.clear();
    }
    pub fn record(&mut self, hit: MineHit) {
        if let Some(old) = self.hits.iter_mut().find(|h| h.ship == hit.ship) {
            if hit.damage > old.damage {
                *old = hit;
            }
        } else {
            self.hits.push(hit);
        }
    }
    pub fn hit(&self, ship: u64) -> Option<MineHit> {
        self.hits.iter().find(|h| h.ship == ship).copied()
    }
    pub fn apply(&self, ship: u64, last_explosion: &mut f64, site: &mut impl Site) {
        if let Some(h) = self.hit(ship)
            && site.present(ship)
        {
            if h.time > *last_explosion + 0.5 {
                *last_explosion = h.time;
                site.event(Event::MineHit {
                    mine: h.mine,
                    ship,
                    p1: h.p1,
                    p2: h.p2,
                });
            }
            site.receive(
                ship,
                Hit {
                    damage_type: h.damage_type,
                    amount: h.damage,
                    time: h.time,
                    position1: h.p1,
                    position2: h.p2,
                    launcher: h.launcher.and_then(|id| site.dealer(id)),
                },
            );
        }
    }
}
