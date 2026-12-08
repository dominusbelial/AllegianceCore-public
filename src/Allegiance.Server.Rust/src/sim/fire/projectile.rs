use super::{DamageResult, Dealer, Hit, NO_DEBRIS, NO_WARN, Shot, normalize};
use crate::{
    collision::{
        broadphase::{Broadphase, Collider, Filter, Kind},
        narrowphase::{HullSupport, Narrowphase, TestError},
    },
    sim::motion::Vector,
};
use std::collections::{HashMap, VecDeque};

#[derive(Clone, Copy, Debug, Default)]
pub struct ProjectileType {
    pub id: i16,
    pub speed: f32,
    pub lifespan: f32,
    pub radius: f32,
    pub power: f32,
    pub blast_power: f32,
    pub blast_radius: f32,
    pub damage_type: u8,
    pub absolute: bool,
}
#[derive(Clone, Copy, Debug)]
pub struct Projectile {
    pub id: u64,
    pub launcher: Option<u64>,
    pub origin_probe: Option<u64>,
    pub source_part: i16,
    pub projectile_type: ProjectileType,
    pub position: Vector,
    pub velocity: Vector,
    pub forward: Vector,
    pub born: f64,
    pub last_update: f64,
    pub expires: f64,
    pub initial_lifespan: f32,
    pub live: bool,
}
impl Projectile {
    pub fn from_shot(id: u64, launcher: Option<u64>, s: Shot) -> Self {
        Self {
            id,
            launcher,
            origin_probe: None,
            source_part: s.part_id,
            projectile_type: s.projectile,
            position: s.position,
            velocity: s.velocity,
            forward: normalize(s.forward),
            born: s.born,
            last_update: s.born,
            expires: s.born + s.lifespan as f64,
            initial_lifespan: s.lifespan,
            live: true,
        }
    }
}
#[derive(Clone, Copy, Debug)]
pub struct Explosion {
    pub damage_type: u8,
    pub amount: f32,
    pub radius: f32,
    pub time: f64,
    pub position: Vector,
    pub launcher: Option<Dealer>,
    pub source_part: i16,
}
#[derive(Clone, Copy, Debug)]
pub struct Impact {
    pub projectile: u64,
    pub target: u64,
    pub time: f64,
    pub offset: f32,
    pub position1: Vector,
    pub position2: Vector,
    pub result: DamageResult,
}
/// Caller owns recipients and synchronous lifecycle effects. Each callback runs
/// at its original C# call point. Target membership is rechecked per impact.
pub trait CombatSite {
    fn dealer(&self, id: u64) -> Option<Dealer>;
    fn live(&self, target: u64) -> bool;
    /// Model membership may change in an earlier synchronous callback. False
    /// means its owner has already retired/notified this projectile.
    fn projectile_live(&self, _projectile: u64) -> bool {
        true
    }
    fn deferred_movement(&self) -> bool {
        false
    }
    fn collision_position(&self, _id: u64, frozen: Vector) -> Vector {
        frozen
    }
    fn collision_velocity(&self, _id: u64, frozen: Vector) -> Vector {
        frozen
    }
    fn collision_radius(&self, _id: u64, frozen: f32) -> f32 {
        frozen
    }
    fn damage_guns(&self, _launcher: Option<u64>) -> f32 {
        1.0
    }
    fn receive(&mut self, target: u64, hit: Hit) -> DamageResult;
    fn impact(&mut self, _impact: Impact) {}
    fn victim_damaged(&mut self, _attacker: u64, _victim: u64, _amount: f32) {}
    fn terminate_projectile(&mut self, _projectile: Projectile) {}
    fn terminate_target(&mut self, _target: u64) {}
    fn explosion(&mut self, explosion: Explosion);
    fn projectile_hit(&mut self, _impact: Impact, _normal: Vector, _radius: f32, _absorbed: bool) {}
}
#[derive(Clone, Copy)]
struct Collision {
    a: usize,
    b: usize,
    time: f32,
    shape_a: i32,
    shape_b: i32,
}
/// Arena slots recycle while registration order remains stable. No qualifying
/// projectile/hit is capped. H37/H38 own broad/narrow detection, unchanged.
pub struct FireSystem {
    slots: Vec<Projectile>,
    order: Vec<usize>,
    free: Vec<usize>,
    ids: HashMap<u64, usize>,
    broad: Broadphase,
    narrow: Narrowphase,
    collisions: Vec<Collision>,
}
impl FireSystem {
    pub fn new(projectiles: usize, pairs: usize) -> Self {
        Self {
            slots: Vec::with_capacity(projectiles),
            order: Vec::with_capacity(projectiles),
            free: Vec::with_capacity(projectiles),
            ids: HashMap::with_capacity(projectiles),
            broad: Broadphase::new(projectiles, pairs),
            narrow: Narrowphase::new(projectiles, pairs),
            collisions: Vec::with_capacity(pairs),
        }
    }
    pub fn projectiles(&self) -> impl Iterator<Item = &Projectile> {
        self.order
            .iter()
            .map(|&i| &self.slots[i])
            .filter(|p| p.live)
    }
    pub fn get(&self, id: u64) -> Option<&Projectile> {
        self.ids
            .get(&id)
            .map(|&i| &self.slots[i])
            .filter(|p| p.live)
    }
    /// The stage/queue owner publishes deferred movement at its original
    /// boundary. Stable handles and membership remain owned by this arena.
    pub fn get_mut(&mut self, id: u64) -> Option<&mut Projectile> {
        let index = *self.ids.get(&id)?;
        self.slots.get_mut(index).filter(|p| p.live)
    }
    pub fn insert(&mut self, p: Projectile) {
        assert!(
            !self.ids.contains_key(&p.id),
            "duplicate live projectile handle"
        );
        let i = if let Some(i) = self.free.pop() {
            self.slots[i] = p;
            i
        } else {
            self.slots.push(p);
            self.slots.len() - 1
        };
        self.ids.insert(p.id, i);
        self.order.push(i);
    }
    pub fn remove(&mut self, id: u64, site: &mut impl CombatSite) {
        if let Some(i) = self.ids.remove(&id)
            && self.slots[i].live
        {
            self.slots[i].live = false;
            site.terminate_projectile(self.slots[i]);
            // Recycling waits for compact so a snapshot walk never sees a new
            // model at the retired slot (native model ownership boundary).
        }
    }
    pub fn compact(&mut self) {
        self.order.retain(|&i| {
            if self.slots[i].live {
                true
            } else {
                self.free.push(i);
                false
            }
        });
    }
    /// Igc/projectileIGC.cpp:120-143: burnout at exact expiry position, full
    /// tick movement, termination on NEXT update when previous clock >= expiry.
    pub fn update(&mut self, now: f64, deferred: bool, site: &mut impl CombatSite) {
        let count = self.order.len();
        for k in 0..count {
            let i = self.order[k];
            let p = self.slots[i];
            if !p.live || now <= p.last_update {
                continue;
            }
            if !site.projectile_live(p.id) {
                self.slots[i].live = false;
                self.ids.remove(&p.id);
                continue;
            }
            if p.last_update >= p.expires {
                self.remove(p.id, site);
                continue;
            }
            if now >= p.expires && p.projectile_type.blast_power != 0.0 {
                site.explosion(Explosion {
                    damage_type: p.projectile_type.damage_type,
                    amount: p.projectile_type.blast_power * site.damage_guns(p.launcher),
                    radius: p.projectile_type.blast_radius,
                    time: p.expires,
                    position: p.position + p.velocity * (p.expires - p.last_update) as f32,
                    launcher: p.launcher.and_then(|id| site.dealer(id)),
                    source_part: p.source_part,
                });
            }
            if !deferred {
                self.slots[i].position = p.position + p.velocity * (now - p.last_update) as f32;
            }
            self.slots[i].last_update = now;
        }
        self.compact();
    }
    pub fn append_colliders<'a>(&self, out: &mut Vec<Collider<'a>>, dt: f32) {
        for p in self.projectiles() {
            let mut c = Collider::new(
                p.id,
                Kind::Projectile,
                p.position,
                p.velocity,
                None,
                p.projectile_type.radius,
                false,
            );
            c.ordinal = out.len();
            c.set_step(0.0, dt);
            out.push(c);
        }
    }
    /// Legacy combat pass, C# Sector.cs:2383-2524: sorted time/registration/shape,
    /// self and same-side positive rounds pass through; spent rounds cannot hit
    /// a second body. Native queue owners may call resolve_hit at their seam.
    pub fn detect_and_resolve(
        &mut self,
        c: &[Collider<'_>],
        supports: &[HullSupport<'_>],
        dt: f32,
        now: f64,
        site: &mut impl CombatSite,
    ) -> Result<(), TestError> {
        // Ordinary combat sweeps use NarrowPhase.TestPair's positive-step
        // contract. Native inclusive zero-time tails dispatch through H39's
        // boundary detection and resolve_hit instead (NarrowPhase.cs:50-60).
        if dt.partial_cmp(&0.0) != Some(std::cmp::Ordering::Greater) {
            return Err(TestError::InvalidDuration);
        }
        let pairs = self.broad.generate(c, Filter::Combat);
        let results = self.narrow.detect(c, pairs, supports, dt)?;
        self.collisions.clear();
        for r in results {
            if r.test.found {
                self.collisions.push(Collision {
                    a: r.pair.0,
                    b: r.pair.1,
                    time: r.test.time,
                    shape_a: r.test.shape_a,
                    shape_b: r.test.shape_b,
                });
            }
        }
        self.collisions.sort_unstable_by(|a, b| {
            compare_time(a.time, b.time)
                .then_with(|| c[a.a].ordinal.cmp(&c[b.a].ordinal))
                .then_with(|| c[a.b].ordinal.cmp(&c[b.b].ordinal))
                .then_with(|| {
                    a.shape_a
                        .wrapping_mul(8)
                        .wrapping_add(a.shape_b)
                        .cmp(&b.shape_a.wrapping_mul(8).wrapping_add(b.shape_b))
                })
        });
        for k in 0..self.collisions.len() {
            let hit = self.collisions[k];
            let (a, b) = (&c[hit.a], &c[hit.b]);
            let (round, target) = if a.kind == Kind::Projectile {
                (a, b)
            } else if b.kind == Kind::Projectile {
                (b, a)
            } else {
                continue;
            };
            self.resolve_hit(round.object, target, round.position, hit.time, now, site);
        }
        self.compact();
        Ok(())
    }
    /// Dispatch at a queue's collision boundary. Collider positions are the
    /// original detection geometry; C# deferred mode uses that frozen position.
    pub fn resolve_hit(
        &mut self,
        id: u64,
        target: &Collider<'_>,
        round_position: Vector,
        offset: f32,
        now: f64,
        site: &mut impl CombatSite,
    ) {
        let Some(p) = self.get(id).copied() else {
            return;
        };
        if !site.projectile_live(id) {
            if let Some(i) = self.ids.remove(&id) {
                self.slots[i].live = false;
            }
            return;
        }
        if !site.live(target.object)
            || p.launcher == Some(target.object)
            || p.origin_probe == Some(target.object)
        {
            return;
        }
        let launcher = p.launcher.and_then(|id| site.dealer(id));
        // The projectile-vs-ship same-side gate is unconditional in C# even if
        // ReceiveDamage's mission friendly-fire setting permits allied damage.
        if target.kind == Kind::Ship
            && p.projectile_type.power >= 0.0
            && let (Some(a), Some(b)) = (launcher, site.dealer(target.object))
            && a.kind == super::DealerKind::Ship
            && a.side.is_some()
            && a.side == b.side
        {
            return;
        }
        let scale = site.damage_guns(p.launcher);
        let frozen = site.deferred_movement();
        let source_position = if frozen {
            round_position
        } else {
            site.collision_position(id, p.position)
        };
        let target_position = if frozen {
            target.position
        } else {
            site.collision_position(target.object, target.position)
        };
        let p1 = source_position + site.collision_velocity(id, p.velocity) * offset;
        let p2 = target_position + site.collision_velocity(target.object, target.velocity) * offset;
        let result = site.receive(
            target.object,
            Hit {
                damage_type: p.projectile_type.damage_type,
                amount: p.projectile_type.power * scale,
                time: now,
                position1: p1,
                position2: p2,
                launcher,
            },
        );
        let impact = Impact {
            projectile: id,
            target: target.object,
            time: now,
            offset,
            position1: p1,
            position2: p2,
            result,
        };
        site.impact(impact);
        if result != DamageResult::None
            && target.kind == Kind::Ship
            && let Some(d) = launcher
            && d.kind == super::DealerKind::Ship
        {
            site.victim_damaged(d.id, target.object, p.projectile_type.power * scale);
        }
        self.remove(id, site);
        if p.projectile_type.blast_power != 0.0 {
            site.explosion(Explosion {
                damage_type: p.projectile_type.damage_type,
                amount: p.projectile_type.blast_power * scale,
                radius: p.projectile_type.blast_radius,
                time: now,
                position: p1,
                launcher,
                source_part: p.source_part,
            });
        } else if result != DamageResult::None
            && p.projectile_type.damage_type & NO_DEBRIS == 0
            && launcher.is_some_and(|d| d.kind == super::DealerKind::Ship)
        {
            let delta = p1 - p2;
            if delta.length_squared() > 0.0 {
                site.projectile_hit(
                    impact,
                    normalize(delta),
                    site.collision_radius(target.object, target.effective_radius),
                    result == DamageResult::Shield,
                );
            }
        }
        if !site.live(target.object) {
            site.terminate_target(target.object);
        }
    }
}

/// Native clusterIGC.cpp:409-431: strict surface-distance radius and squared
/// falloff. Recipient position must be projected to the explosion timestamp.
pub fn explosion_amount(e: Explosion, position: Vector, radius: f32) -> Option<f32> {
    let d = (e.position - position).length() - radius;
    if !matches!(d.partial_cmp(&e.radius), Some(std::cmp::Ordering::Less)) {
        return None;
    }
    let mut amount = e.amount;
    if d > 0.0 {
        let f = 1.0 - d / e.radius;
        amount *= f * f;
    }
    Some(amount)
}
#[derive(Clone, Copy, Debug)]
pub struct ExplosionTarget {
    pub id: u64,
    pub position: Vector,
    pub velocity: Vector,
    pub state_time: f64,
    pub radius: f32,
}
pub trait ExplosionSite {
    /// Explosion holds a model reference in Core, not a snapshot of its side
    /// or experience. A preceding kill can change those before the next target.
    fn current_launcher(&self, supplied: Option<Dealer>) -> Option<Dealer> {
        supplied
    }

    /// Fill first 500 eligible pickables/stations/asteroids and independently
    /// first 500 mines in original order, ONCE per chained batch (P872).
    fn snapshot(&mut self, targets: &mut Vec<ExplosionTarget>, mines: &mut Vec<ExplosionTarget>);
    fn live(&self, id: u64) -> bool;
    /// Recheck live position/state after each synchronous callback.
    fn current(&self, target: ExplosionTarget) -> ExplosionTarget {
        target
    }
    fn damage(&mut self, id: u64, hit: Hit, secondary: &mut VecDeque<Explosion>);
    fn reduce_mine(&mut self, id: u64, amount: f32);
}
pub struct BlastQueue {
    pending: VecDeque<Explosion>,
    targets: Vec<ExplosionTarget>,
    mines: Vec<ExplosionTarget>,
}
impl Default for BlastQueue {
    fn default() -> Self {
        Self::new(16)
    }
}
impl BlastQueue {
    pub fn new(capacity: usize) -> Self {
        Self {
            pending: VecDeque::with_capacity(capacity),
            targets: Vec::with_capacity(500),
            mines: Vec::with_capacity(500),
        }
    }
    pub fn resolve(&mut self, e: Explosion, site: &mut impl ExplosionSite) {
        self.pending.push_back(e);
        self.targets.clear();
        self.mines.clear();
        site.snapshot(&mut self.targets, &mut self.mines);
        // Bounds are C# gameplay policy, not internal capacity truncation.
        self.targets.truncate(500);
        self.mines.truncate(500);
        while let Some(e) = self.pending.pop_front() {
            for &old in &self.targets {
                if !site.live(old.id) {
                    continue;
                }
                let t = site.current(old);
                let p = t.position + t.velocity * (e.time - t.state_time) as f32;
                if let Some(amount) = explosion_amount(e, p, t.radius) {
                    site.damage(
                        t.id,
                        Hit {
                            damage_type: e.damage_type | NO_WARN | NO_DEBRIS,
                            amount,
                            time: e.time,
                            position1: p,
                            position2: e.position,
                            launcher: site.current_launcher(e.launcher),
                        },
                        &mut self.pending,
                    );
                }
            }
            for &old in &self.mines {
                if site.live(old.id) {
                    // Membership is frozen for this batch; the mine's position
                    // and type radius remain live (Sector.cs:4220-4223).
                    let t = site.current(old);
                    if let Some(amount) = explosion_amount(e, t.position, t.radius) {
                        site.reduce_mine(t.id, amount);
                    }
                }
            }
        }
    }
}

impl From<&crate::data::records::Projectile> for ProjectileType {
    fn from(p: &crate::data::records::Projectile) -> Self {
        Self {
            id: p.projectile_type_id,
            speed: p.speed.value(),
            lifespan: p.lifespan.value(),
            radius: p.radius.value(),
            power: p.power.value(),
            blast_power: p.blast_power.value(),
            blast_radius: p.blast_radius.value(),
            damage_type: p.damage_type,
            absolute: p.absolute_f,
        }
    }
}

fn compare_time(a: f32, b: f32) -> std::cmp::Ordering {
    use std::cmp::Ordering;
    a.partial_cmp(&b).unwrap_or_else(|| {
        if a.is_nan() {
            if b.is_nan() {
                Ordering::Equal
            } else {
                Ordering::Less
            }
        } else {
            Ordering::Greater
        }
    })
}
