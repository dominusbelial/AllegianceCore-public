//! Ordered body contacts. Native Igc/clusterIGC.cpp:255-343,592-706;
//! Igc/shipIGC.cpp:479-616,719-1195. Exact C# policies are listed in
//! docs/parity/rs-h39-contacts.csv. No damage application or backend activation.
mod separate;
use super::{
    broadphase::{Broadphase, Collider, Filter, Kind},
    narrowphase::{self, HullSupport},
};
use crate::sim::motion::Vector;
pub use separate::{Separation, separate};
use std::{cmp::Ordering, collections::HashSet};

#[derive(Clone, Debug)]
pub struct Body<'a> {
    pub collider: Collider<'a>,
    pub mass: f32,
    /// Caller-computed Core CollisionHpPool (hull HP + mounted shield term).
    pub hp: f32,
    pub side: Option<i16>,
    pub lifepod: bool,
    pub live: bool,
    pub movement_start: f64,
    /// Mining/building exclusions and dock/board/rescue/carrier preemption
    /// belong to their owners; supplied synchronously for this contact only.
    pub excluded: bool,
}
impl<'a> Body<'a> {
    pub fn new(collider: Collider<'a>) -> Self {
        Self {
            collider,
            mass: 1.,
            hp: 0.,
            side: None,
            lifepod: false,
            live: true,
            movement_start: 0.,
            excluded: false,
        }
    }
}
#[derive(Clone, Copy, Debug)]
pub struct Entry {
    pub a: usize,
    pub b: usize,
    pub time: f32,
    pub shape_a: i32,
    pub shape_b: i32,
}
#[derive(Default)]
pub struct Queue {
    entries: Vec<Entry>,
}
impl Queue {
    pub fn add(&mut self, e: Entry) {
        self.entries.push(e);
    }
    pub fn clear(&mut self) {
        self.entries.clear();
    }
    pub fn entries(&self) -> &[Entry] {
        &self.entries
    }
    /// Core CollisionQueue.Sort: Single.CompareTo then A/B ordinal then shape key.
    /// Native _Utility/CollisionQueue.cpp:40-44; CollisionEntry.cpp:31-39 sorts only time; ties are port policy.
    pub fn sort(&mut self, c: &[Collider<'_>]) {
        self.entries.sort_unstable_by(|a, b| {
            compare(a.time, b.time)
                .then_with(|| c[a.a].ordinal.cmp(&c[b.a].ordinal))
                .then_with(|| c[a.b].ordinal.cmp(&c[b.b].ordinal))
                .then_with(|| {
                    a.shape_a
                        .wrapping_mul(8)
                        .wrapping_add(a.shape_b)
                        .cmp(&b.shape_a.wrapping_mul(8).wrapping_add(b.shape_b))
                })
        });
    }
}
fn compare(a: f32, b: f32) -> Ordering {
    if a < b {
        Ordering::Less
    } else if a > b {
        Ordering::Greater
    } else if a == b {
        Ordering::Equal
    } else if a.is_nan() {
        if b.is_nan() {
            Ordering::Equal
        } else {
            Ordering::Less
        }
    } else {
        Ordering::Greater
    }
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum KindOfEvent {
    Contact,
    Separation,
    Debounced,
    Collision,
    Damage,
    Resolved,
}
#[derive(Clone, Copy, Debug)]
pub struct Event {
    pub kind: KindOfEvent,
    pub a: u64,
    pub b: u64,
    pub time: f64,
    pub relative_time: f32,
    pub normal: Vector,
    pub position_a: Vector,
    pub position_b: Vector,
    pub velocity_a: Vector,
    pub velocity_b: Vector,
    /// Collision: audience jiggle intensities; Damage: proposed amounts A/B.
    pub amount_a: f32,
    pub amount_b: f32,
}
/// Synchronous integration seam. Damage events request application from H41;
/// its result suppresses corrections when either hit killed. A caller can also
/// update membership/preemption before each queued event. No callback is retained.
pub trait Sink {
    fn before(&mut self, _entry: Entry, _time: f64, _bodies: &mut [Body<'_>]) {}
    fn event(&mut self, _event: Event) {}
    /// Mining/building contact actions follow Separate (including RNG), while
    /// station/ship preemption belongs in before. Native shipIGC.cpp:872-893.
    fn separated(&mut self, _event: Event, _bodies: &mut [Body<'_>]) {}
    fn damage(&mut self, event: Event, _bodies: &mut [Body<'_>]) -> bool {
        self.event(event);
        false
    }
}
impl Sink for () {}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Mode {
    Legacy,
    Native,
}
#[derive(Default)]
pub struct Contacts<'a> {
    broad: Broadphase,
    narrow: narrowphase::Narrowphase,
    queue: Queue,
    colliders: Vec<Collider<'a>>,
    versions: Vec<u64>,
    handled: HashSet<(u64, u64, u64, u64)>,
}
impl<'a> Contacts<'a> {
    /// Native mode includes final deferred movement. Legacy mode is called at
    /// the post-model-update contact boundary and performs no extra integration.
    #[allow(clippy::too_many_arguments)]
    pub fn resolve(
        &mut self,
        bodies: &mut [Body<'a>],
        supports: &[HullSupport<'a>],
        start: f64,
        now: f64,
        mode: Mode,
        random: &mut impl FnMut() -> f64,
        sink: &mut impl Sink,
    ) {
        self.handled.clear();
        self.versions.clear();
        self.versions.resize(bodies.len(), 0);
        if mode == Mode::Legacy {
            for filter in [Filter::ShipAsteroid, Filter::All, Filter::ShipStation] {
                self.resolve_legacy_pass(bodies, supports, start, now, filter, random, sink);
            }
            return;
        }
        let mut motion = start;
        loop {
            let remaining = max_step(0., (now - motion) as f32);
            self.detect(bodies, supports, motion, remaining, Filter::Native, true);
            let mut recalculate = false;
            for k in 0..self.queue.entries.len() {
                let ev = self.queue.entries[k];
                let (i, j) = (ev.a, ev.b);
                if !bodies[i].live || !bodies[j].live {
                    continue;
                }
                let (av, bv) = (self.versions[i], self.versions[j]);
                if !self.handled.insert((
                    bodies[i].collider.object,
                    bodies[j].collider.object,
                    av,
                    bv,
                )) {
                    continue;
                }
                let time = max_time(
                    max_time(motion + ev.time as f64, start_of(&bodies[i], motion)),
                    start_of(&bodies[j], motion),
                );
                let ap = bodies[i].collider.position;
                let bp = bodies[j].collider.position;
                let va = bodies[i].collider.velocity;
                let vb = bodies[j].collider.velocity;
                sink.before(ev, time, bodies);
                self.dispatch(bodies, supports, ev, time, random, sink);
                // Vector3 record equality uses Single.Equals: NaNs compare equal.
                let changed_a = is_model(bodies[i].collider.kind)
                    && bodies[i].live
                    && (!equals(ap, bodies[i].collider.position)
                        || bodies[i].collider.kind == Kind::Ship
                            && !equals(va, bodies[i].collider.velocity));
                let changed_b = is_model(bodies[j].collider.kind)
                    && bodies[j].live
                    && (!equals(bp, bodies[j].collider.position)
                        || bodies[j].collider.kind == Kind::Ship
                            && !equals(vb, bodies[j].collider.velocity));
                if !changed_a && !changed_b {
                    continue;
                }
                advance(
                    bodies,
                    motion,
                    time,
                    if changed_a { Some(i) } else { None },
                    if changed_b { Some(j) } else { None },
                );
                motion = time;
                if changed_a {
                    self.versions[i] = av.wrapping_add(1);
                }
                if changed_b {
                    self.versions[j] = bv.wrapping_add(1);
                }
                recalculate = true;
                break;
            }
            if !recalculate {
                break;
            }
        }
        advance(bodies, motion, now, None, None);
    }
    /// Run one legacy stage using the exact eligible H37 formation for that
    /// pass. Filter::All denotes the ship/ship pass. This lets the sector owner
    /// preserve distinct per-pass membership gates and intervening callbacks.
    #[allow(clippy::too_many_arguments)]
    pub fn resolve_legacy_pass(
        &mut self,
        bodies: &mut [Body<'a>],
        supports: &[HullSupport<'a>],
        start: f64,
        now: f64,
        filter: Filter,
        random: &mut impl FnMut() -> f64,
        sink: &mut impl Sink,
    ) {
        let dt = (now - start) as f32;
        if dt <= 0. {
            return;
        }
        if matches!(filter, Filter::All) {
            let mut ships = bodies
                .iter()
                .filter(|b| b.live && b.collider.kind == Kind::Ship);
            if let Some(first) = ships.next()
                && ships.all(|b| {
                    let d = sub(b.collider.velocity, first.collider.velocity);
                    d.0.iter().all(|x| *x == 0.)
                })
            {
                return;
            }
        }
        self.detect(bodies, supports, start, dt, filter, false);
        for k in 0..self.queue.entries.len() {
            let ev = self.queue.entries[k];
            sink.before(ev, now, bodies);
            self.dispatch(bodies, supports, ev, now, random, sink);
        }
    }
    fn detect(
        &mut self,
        bodies: &[Body<'a>],
        supports: &[HullSupport<'a>],
        motion: f64,
        dt: f32,
        filter: Filter,
        native: bool,
    ) {
        self.colliders.clear();
        for (i, b) in bodies.iter().enumerate() {
            let mut c = b.collider.clone();
            c.ordinal = i;
            if native && is_model(c.kind) {
                c.position = sub(
                    c.position,
                    scale(c.velocity, max_time(0., b.movement_start - motion) as f32),
                );
            }
            c.set_step(0., dt);
            self.colliders.push(c);
        }
        let pairs = self.broad.generate_with(&self.colliders, |a, b| {
            // Inputs are original registration order; native formation/liveness
            // is rechecked by the owner before every dispatch.
            if !bodies[a.ordinal].live || !bodies[b.ordinal].live {
                return false;
            }
            if matches!(filter, Filter::All) {
                a.kind == Kind::Ship && b.kind == Kind::Ship
            } else {
                filter.accepts(a, b)
            }
        });
        self.queue.clear();
        if dt > 0. {
            self.narrow
                .detect(&self.colliders, pairs, supports, dt)
                .expect("positive contact step");
        }
        for (k, &(i, j)) in pairs.iter().enumerate() {
            let (a, b) = (&self.colliders[i], &self.colliders[j]);
            let mut hit = if dt > 0. {
                self.narrow.results()[k].test
            } else {
                test(a, b, supports, dt)
            };
            if !hit.found {
                continue;
            }
            if native {
                let born = max_time(
                    0.,
                    max_time(start_of(&bodies[i], motion), start_of(&bodies[j], motion)) - motion,
                ) as f32;
                if hit.time < born {
                    if born > dt {
                        continue;
                    }
                    let mut a = a.clone();
                    let mut b = b.clone();
                    a.position = add(a.position, scale(a.velocity, born));
                    b.position = add(b.position, scale(b.velocity, born));
                    hit = test(&a, &b, supports, dt - born);
                    if !hit.found {
                        continue;
                    }
                    hit.time += born;
                }
            }
            self.queue.add(Entry {
                a: i,
                b: j,
                time: hit.time,
                shape_a: hit.shape_a,
                shape_b: hit.shape_b,
            });
        }
        self.queue.sort(&self.colliders);
    }
    fn dispatch(
        &self,
        bodies: &mut [Body<'a>],
        supports: &[HullSupport<'a>],
        ev: Entry,
        time: f64,
        random: &mut impl FnMut() -> f64,
        sink: &mut impl Sink,
    ) {
        let (mut i, mut j) = (ev.a, ev.b);
        let (mut ha, mut hb) = (ev.shape_a, ev.shape_b);
        if !bodies[i].live || !bodies[j].live {
            return;
        }
        if bodies[i].collider.kind != Kind::Ship {
            std::mem::swap(&mut i, &mut j);
            std::mem::swap(&mut ha, &mut hb);
        }
        let equal = bodies[j].collider.kind == Kind::Ship;
        let mut event = Event {
            kind: KindOfEvent::Contact,
            a: bodies[ev.a].collider.object,
            b: bodies[ev.b].collider.object,
            time,
            relative_time: ev.time,
            normal: Vector::ZERO,
            position_a: Vector::ZERO,
            position_b: Vector::ZERO,
            velocity_a: Vector::ZERO,
            velocity_b: Vector::ZERO,
            amount_a: 0.,
            amount_b: 0.,
        };
        sink.event(event);
        if bodies[i].collider.kind != Kind::Ship
            || !matches!(
                bodies[j].collider.kind,
                Kind::Ship | Kind::Asteroid | Kind::Station
            )
        {
            return;
        }
        if bodies[j].collider.kind != Kind::Asteroid && (bodies[i].excluded || bodies[j].excluded) {
            return;
        }
        let v1 = bodies[i].collider.velocity;
        let v2 = bodies[j].collider.velocity;
        if equal && sub(v1, v2).0.iter().all(|x| *x == 0.) {
            return;
        }
        let a = &self.colliders[i];
        let b = &self.colliders[j];
        let sep = separate(
            a,
            support(a, supports),
            b,
            support(b, supports),
            ev.time,
            equal,
            ha,
            hb,
            random,
        );
        event.a = bodies[i].collider.object;
        event.b = bodies[j].collider.object;
        event.normal = sep.normal;
        event.position_a = sep.position_a;
        event.position_b = sep.position_b;
        event.velocity_a = v1;
        event.velocity_b = v2;
        event.kind = KindOfEvent::Separation;
        sink.event(event);
        sink.separated(event, bodies);
        if bodies[i].excluded || bodies[j].excluded {
            return;
        }
        let v1 = bodies[i].collider.velocity;
        let v2 = bodies[j].collider.velocity;
        event.velocity_a = v1;
        event.velocity_b = v2;
        let normal = sep.normal;
        if dot(if equal { sub(v1, v2) } else { v1 }, normal) >= 0. {
            event.kind = KindOfEvent::Debounced;
            sink.event(event);
            return;
        }
        let old1 = dot(v1, normal);
        let old2 = dot(v2, normal);
        let (nv1, nv2) = if equal {
            let m1 = bodies[i].mass;
            let m2 = bodies[j].mass;
            let ine = add(scale(v1, m1 / (m1 + m2)), scale(v2, m2 / (m1 + m2)));
            let speed1 = (old1 * (m1 - m2) + 2. * old2 * m2) / (m1 + m2);
            let speed2 = (old2 * (m2 - m1) + 2. * old1 * m1) / (m1 + m2);
            let e1 = add(sub(v1, scale(normal, old1)), scale(normal, speed1));
            let e2 = add(sub(v2, scale(normal, old2)), scale(normal, speed2));
            (
                add(scale(ine, 1. - 0.75), scale(e1, 0.75)),
                add(scale(ine, 1. - 0.75), scale(e2, 0.75)),
            )
        } else {
            (
                scale(sub(sub(v1, scale(normal, old1)), scale(normal, old1)), 0.75),
                v2,
            )
        };
        let dv1 = sub(v1, nv1);
        let dv2 = sub(v2, nv2);
        let base1 = dot(dv1, dv1) * (1. / 128.);
        let base2 = dot(dv2, dv2) * (1. / 128.);
        let (d1, d2) = if equal {
            (2. * base1 + base2, base1 + 2. * base2)
        } else {
            (2. * base1, base1)
        };
        event.kind = KindOfEvent::Collision;
        event.amount_a = if equal {
            (2. * d1 + d2) * (1. / 20.)
        } else {
            2. * d1 * (1. / 20.)
        };
        event.amount_b = if equal {
            (d1 + 2. * d2) * (1. / 20.)
        } else {
            0.
        };
        sink.event(event);
        let exempt = if equal {
            bodies[i].side == bodies[j].side && (bodies[i].lifepod || bodies[j].lifepod)
        } else {
            bodies[i].lifepod
        };
        let hp1 = bodies[i].hp;
        let hp2 = bodies[j].hp;
        let mut killed = false;
        if !exempt {
            event.kind = KindOfEvent::Damage;
            if hp2 > 0. {
                event.amount_a = hp2 * d1 / (hp2 + d1);
                event.amount_b = 0.;
                killed |= sink.damage(event, bodies);
            }
            if hp1 > 0. {
                event.amount_a = 0.;
                event.amount_b = hp1 * d2 / (hp1 + d2);
                killed |= sink.damage(event, bodies);
            }
        }
        if killed {
            return;
        }
        bodies[i].collider.position = sep.position_a;
        bodies[i].collider.velocity = nv1;
        if equal {
            bodies[j].collider.position = sep.position_b;
            bodies[j].collider.velocity = nv2;
        }
        event.kind = KindOfEvent::Resolved;
        event.amount_a = 0.;
        event.amount_b = 0.;
        event.velocity_a = nv1;
        event.velocity_b = nv2;
        sink.event(event);
    }
}
fn advance(b: &mut [Body<'_>], motion: f64, time: f64, a: Option<usize>, c: Option<usize>) {
    for (i, b) in b.iter_mut().enumerate() {
        if Some(i) == a || Some(i) == c || !b.live || !is_model(b.collider.kind) {
            continue;
        }
        let dt = max_time(0., time - max_time(motion, b.movement_start)) as f32;
        b.collider.position = add(b.collider.position, scale(b.collider.velocity, dt));
    }
}
fn support<'b, 'a>(c: &Collider<'a>, s: &'b [HullSupport<'a>]) -> Option<&'b HullSupport<'a>> {
    c.hull
        .and_then(|h| s.iter().find(|s| std::ptr::eq(s.file, h)))
}
fn test(
    a: &Collider<'_>,
    b: &Collider<'_>,
    s: &[HullSupport<'_>],
    dt: f32,
) -> narrowphase::CollisionTest {
    if dt > 0. {
        narrowphase::test_pair(a, support(a, s), b, support(b, s), dt).expect("positive step")
    } else {
        narrowphase::test_boundary_pair(a, support(a, s), b, support(b, s))
    }
}
fn equals(a: Vector, b: Vector) -> bool {
    a.0.into_iter()
        .zip(b.0)
        .all(|(a, b)| a == b || (a.is_nan() && b.is_nan()))
}
fn quiet(x: f32) -> f32 {
    if x.is_nan() {
        f32::from_bits(x.to_bits() | 0x0040_0000)
    } else {
        x
    }
}
fn mul(a: f32, b: f32) -> f32 {
    if a.is_nan() {
        quiet(a)
    } else if b.is_nan() {
        quiet(b)
    } else {
        a * b
    }
}
fn sum(a: f32, b: f32) -> f32 {
    if a.is_nan() {
        quiet(a)
    } else if b.is_nan() {
        quiet(b)
    } else {
        a + b
    }
}
fn add(a: Vector, b: Vector) -> Vector {
    Vector(std::array::from_fn(|k| sum(a.0[k], b.0[k])))
}
fn sub(a: Vector, b: Vector) -> Vector {
    Vector(std::array::from_fn(|k| {
        let x = a.0[k];
        let y = b.0[k];
        if x.is_nan() {
            quiet(x)
        } else if y.is_nan() {
            quiet(y)
        } else {
            x - y
        }
    }))
}
fn scale(a: Vector, s: f32) -> Vector {
    Vector(a.0.map(|x| mul(x, s)))
}
fn dot(a: Vector, b: Vector) -> f32 {
    sum(
        sum(mul(a.0[0], b.0[0]), mul(a.0[1], b.0[1])),
        mul(a.0[2], b.0[2]),
    )
}

// Math.Max/MathF.Max propagate NaNs and select positive zero, unlike Rust max.
fn max_time(a: f64, b: f64) -> f64 {
    if a.is_nan() {
        a
    } else if b.is_nan() {
        b
    } else if a > b || (a == b && b.is_sign_negative()) {
        a
    } else {
        b
    }
}
fn max_step(a: f32, b: f32) -> f32 {
    if a.is_nan() {
        quiet(a)
    } else if b.is_nan() {
        quiet(b)
    } else if a > b || (a == b && b.is_sign_negative()) {
        a
    } else {
        b
    }
}

fn is_model(k: Kind) -> bool {
    matches!(
        k,
        Kind::Ship | Kind::Projectile | Kind::Missile | Kind::Probe | Kind::Mine | Kind::Treasure
    )
}
fn start_of(b: &Body<'_>, motion: f64) -> f64 {
    if is_model(b.collider.kind) {
        b.movement_start
    } else {
        motion
    }
}
