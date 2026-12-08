use crate::collision::{
    broadphase::{Broadphase, Collider, Filter},
    narrowphase::{HullSupport, Narrowphase, TestError},
};
#[derive(Clone, Copy, Debug)]
pub struct Contact {
    pub a: usize,
    pub b: usize,
    pub time: f32,
    pub shape_a: i32,
    pub shape_b: i32,
}
/// Original Sector.ResolveCombatCollisions ordering, using unchanged H37/H38
/// geometry. One combined ordnance pass lets the host dispatch H41 projectiles
/// and H42 missiles without changing interleaving. H39 native queues instead
/// invoke Missile::impact directly at their synchronous dispatch boundary.
pub struct CombatPass {
    broad: Broadphase,
    narrow: Narrowphase,
    contacts: Vec<Contact>,
}
impl CombatPass {
    pub fn new(bodies: usize, pairs: usize) -> Self {
        Self {
            broad: Broadphase::new(bodies, pairs),
            narrow: Narrowphase::new(bodies, pairs),
            contacts: Vec::with_capacity(pairs),
        }
    }
    pub fn detect(
        &mut self,
        bodies: &[Collider<'_>],
        supports: &[HullSupport<'_>],
        dt: f32,
    ) -> Result<&[Contact], TestError> {
        let pairs = self.broad.generate(bodies, Filter::Combat);
        let results = self.narrow.detect(bodies, pairs, supports, dt)?;
        self.contacts.clear();
        for r in results {
            if r.test.found {
                self.contacts.push(Contact {
                    a: r.pair.0,
                    b: r.pair.1,
                    time: r.test.time,
                    shape_a: r.test.shape_a,
                    shape_b: r.test.shape_b,
                });
            }
        }
        self.contacts.sort_unstable_by(|a, b| {
            let time = if a.time.is_nan() {
                if b.time.is_nan() {
                    std::cmp::Ordering::Equal
                } else {
                    std::cmp::Ordering::Less
                }
            } else if b.time.is_nan() {
                std::cmp::Ordering::Greater
            } else {
                a.time.partial_cmp(&b.time).unwrap()
            };
            time.then_with(|| bodies[a.a].ordinal.cmp(&bodies[b.a].ordinal))
                .then_with(|| bodies[a.b].ordinal.cmp(&bodies[b.b].ordinal))
                .then_with(|| {
                    a.shape_a
                        .wrapping_mul(8)
                        .wrapping_add(a.shape_b)
                        .cmp(&b.shape_a.wrapping_mul(8).wrapping_add(b.shape_b))
                })
        });
        Ok(&self.contacts)
    }
}
