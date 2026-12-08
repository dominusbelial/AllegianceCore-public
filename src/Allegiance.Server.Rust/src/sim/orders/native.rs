//! NativeGotoPlan.cs, Igc/common.cpp:1157-2333. Preserve f32 expression order
//! and the explicit f64 drag solves. Dodge and diversion consume ZERO draws in
//! the C# oracle (the coincident diversion fallback is deterministic +X).
use super::{clamp, dot, max, min, neutral, normalize};
use crate::sim::{
    dock::approach::{self, Bay, Step, Turn, mask as m},
    motion::{Controls, Orientation, Vector, buttons as b},
};

#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum Kind {
    #[default]
    Point,
    Asteroid,
    Station,
    Ship,
    Warp,
    Probe,
    Mine,
}
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum Objective {
    #[default]
    Goto,
    Enter,
}
#[derive(Clone, Copy, Debug)]
pub struct Target {
    pub key: i32,
    pub cluster: i16,
    pub kind: Kind,
    pub objective: Objective,
    pub position: Vector,
    pub radius: f32,
    pub velocity: Vector,
    pub axis: Vector,
    pub pickup: bool,
    pub warp_destination: i16,
    pub present: bool,
}
impl Default for Target {
    fn default() -> Self {
        Self {
            key: 0,
            cluster: 0,
            kind: Kind::Point,
            objective: Objective::Goto,
            position: Vector::ZERO,
            radius: 0.0,
            velocity: Vector::ZERO,
            axis: Vector::ZERO,
            pickup: false,
            warp_destination: -1,
            present: true,
        }
    }
}
#[derive(Clone, Copy, Debug)]
pub struct Mover {
    pub position: Vector,
    pub velocity: Vector,
    pub orientation: Orientation,
    pub radius: f32,
    pub turn: Turn,
    pub max_roll: f32,
    pub torque_roll: f32,
    pub rate_roll: f32,
    pub experimental: bool,
}
#[derive(Clone, Copy, Debug)]
pub struct Obstacle {
    pub key: i32,
    pub kind: Kind,
    pub position: Vector,
    pub velocity: Vector,
    pub radius: f32,
    pub ignore: bool,
}
#[derive(Clone, Copy, Debug)]
pub struct ShipObstacle {
    pub id: i16,
    pub pilot: u8,
    pub capabilities: i16,
    pub friendly: bool,
    pub mining: bool,
    pub ripcording: bool,
}
/// Ship.FillNativeObstacles / IgnoreRipcordShip, common.cpp:1642-1690.
/// Dead/docked/parented filtering is the caller's membership walk, before this.
pub fn ignore_ship(id: i16, pilot: u8, capabilities: i16, other: ShipObstacle) -> bool {
    if !other.friendly && pilot < 10 {
        return true;
    }
    if other.id < id && pilot < 10 && other.pilot < 10 && !other.mining && !other.ripcording {
        return true;
    }
    other.friendly
        && (capabilities & 4 != 0 && other.capabilities & 2 != 0
            || capabilities & 2 != 0 && other.capabilities & 4 != 0
            || capabilities & 0x400 != 0 && other.capabilities & 0x10 != 0)
}
#[derive(Clone, Copy, Debug, Default)]
pub struct Waypoints {
    pub mask: i32,
    pub warp_id: i16,
    key: i32,
    cluster: i16,
    target_cluster: i16,
    objective: Objective,
}
impl Waypoints {
    /// igc.h:5285-5362, common.cpp:1845-1933, including Xynth's target-entry fix.
    pub fn refresh(&mut self, cluster: i16, t: &Target) -> bool {
        if self.mask != 0
            && self.key == t.key
            && self.objective == t.objective
            && self.cluster == cluster
            && self.target_cluster == t.cluster
        {
            return false;
        }
        let entered = self.mask != 0
            && self.key == t.key
            && self.cluster != cluster
            && t.kind == Kind::Warp
            && t.objective == Objective::Enter
            && t.warp_destination == cluster;
        self.key = t.key;
        self.objective = t.objective;
        self.cluster = cluster;
        self.target_cluster = t.cluster;
        self.mask = if entered { 0 } else { 1 };
        self.warp_id = -1;
        !entered
    }
    pub fn set_warp(&mut self, warp: i16) {
        self.warp_id = warp;
        self.mask = if warp < 0 { 1 } else { 3 };
    }
    pub fn reset(&mut self) {
        self.mask = 0;
        self.warp_id = -1;
    }
}
#[derive(Clone, Copy, Debug)]
pub struct Edge {
    pub from: i16,
    pub to: i16,
    pub warp_id: i16,
    pub position: Vector,
    pub visible: bool,
}
#[derive(Clone, Copy, Debug)]
pub struct Cluster {
    pub id: i16,
    pub friendly: bool,
}
#[derive(Default)]
pub struct PathScratch {
    queue: Vec<(i16, i16)>,
    explored: Vec<i16>,
}
impl PathScratch {
    pub fn with_capacity(edges: usize, clusters: usize) -> Self {
        Self {
            queue: Vec::with_capacity(edges + 1),
            explored: Vec::with_capacity(clusters + 1),
        }
    }
}
/// common.cpp:894-1011: distance-sort initial exits only; expand in warp order.
/// Separate from H44 legacy BFS, which deliberately uses registration order.
pub fn find_path(
    from: i16,
    to: i16,
    position: Vector,
    coward: bool,
    edges: &[Edge],
    clusters: &[Cluster],
    s: &mut PathScratch,
) -> i16 {
    if from == to {
        return -1;
    }
    s.queue.clear();
    s.explored.clear();
    s.explored.push(from);
    let allowed = |e: &Edge| {
        e.visible && (!coward || e.to == to || clusters.iter().any(|c| c.id == e.to && c.friendly))
    };
    for e in edges.iter().filter(|e| e.from == from && allowed(e)) {
        let distance = (e.position - position).length_squared();
        let mut at = s.queue.len();
        while at > 0 {
            let p = s.queue[at - 1];
            let prev = edges
                .iter()
                .find(|x| x.warp_id == p.1)
                .map_or(f32::MAX, |x| (x.position - position).length_squared());
            if distance >= prev || distance.is_nan() || prev.is_nan() {
                break;
            }
            at -= 1;
        }
        s.queue.insert(at, (e.to, e.warp_id));
    }
    let mut head = 0;
    while head < s.queue.len() {
        let (cluster, first) = s.queue[head];
        head += 1;
        if cluster == to {
            return first;
        }
        if s.explored.contains(&cluster) {
            continue;
        }
        s.explored.push(cluster);
        for e in edges.iter().filter(|e| e.from == cluster && allowed(e)) {
            if !s.explored.contains(&e.to) {
                s.queue.push((e.to, first));
            }
        }
    }
    -1
}
#[derive(Clone, Copy, Debug)]
pub struct Result {
    pub controls: Controls,
    pub buttons: i32,
    pub done: bool,
    pub want_boost: bool,
    pub step: Step,
}
#[derive(Clone, Copy, Debug)]
pub struct Options {
    pub dt: f32,
    pub back: f32,
    pub want_boost: bool,
    pub dodge: bool,
    pub active: bool,
    pub pending: bool,
    pub boost_target: Option<Vector>,
}
impl Default for Options {
    fn default() -> Self {
        Self {
            dt: 0.1,
            back: 0.5,
            want_boost: false,
            dodge: true,
            active: true,
            pending: false,
            boost_target: None,
        }
    }
}
pub fn stopping_distance(mover: &Mover, back: f32) -> f32 {
    approach::stopping_distance(
        mover.velocity.length(),
        mover.turn.thrust,
        mover.turn.mass,
        mover.turn.max_speed,
        back,
    )
}
fn empty_step() -> Step {
    Step {
        mask: 0,
        bay: 0,
        goal: Vector::ZERO,
        facing: Vector::ZERO,
    }
}
/// common.cpp:1793-2133: pending/hidden/idle distinctions and original-target boost.
pub fn execute(
    mover: &Mover,
    target: &Target,
    bays: &[Bay],
    obstacles: &[Obstacle],
    o: Options,
) -> Result {
    let has_plan = o.active || o.pending;
    let active = o.active && target.present;
    let dodge = o.dodge && (!has_plan || target.present);
    let speed = mover.velocity.length();
    let distance_rest = stopping_distance(mover, o.back);
    let rest = if speed > 0.1 {
        mover.position + mover.velocity * (distance_rest / speed)
    } else {
        mover.position
    };
    let step = if active {
        get_goto_position(mover, target, bays, distance_rest, rest)
    } else {
        empty_step()
    };
    let skip = if active && skip_target(step, target) {
        target.key
    } else {
        i32::MIN
    };
    let mut controls = neutral();
    let mut buttons = 0;
    let mut done = !has_plan;
    if dodge
        && step.mask & m::NO_DODGE == 0
        && self::dodge(mover, obstacles, skip, step.mask & m::DODGE_SHIPS != 0).is_some_and(
            |state| {
                buttons = state;
                true
            },
        )
    {
        let direction = if step.mask & (m::PIVOT | m::ENTER) != 0 {
            step.facing
        } else {
            step.goal - mover.position
        };
        if active {
            controls = face(mover, direction, o.dt);
        }
    } else if active {
        if step.mask & m::FINISHED != 0 && target.kind != Kind::Ship {
            done = true;
        } else if step.mask & m::PIVOT != 0 {
            controls = face(mover, step.facing, o.dt);
        } else if step.mask & m::KILL != 0 {
            controls = face(mover, step.goal - mover.position, o.dt);
            if target.kind == Kind::Ship {
                let vmax = mover.turn.max_speed as f64 * o.back as f64;
                let k = mover.turn.thrust as f64
                    / (mover.turn.mass as f64 * mover.turn.max_speed as f64);
                let mkt = if speed > 0.1 {
                    (vmax / (speed as f64 + vmax)).ln()
                } else {
                    0.0
                };
                let distance = (step.goal - mover.position).length() - mover.radius - target.radius;
                let target_speed = min(
                    dot(mover.orientation.forward(), target.velocity),
                    (k * distance as f64 - vmax * mkt) as f32,
                );
                controls.throttle = max(
                    -1.0,
                    if target_speed >= mover.turn.max_speed {
                        1.0
                    } else {
                        2.0 * target_speed / mover.turn.max_speed - 1.01
                    },
                );
            }
        } else if step.mask & m::ENTER != 0 {
            controls = face(mover, step.facing, o.dt);
            controls.throttle = 1.0;
            if step.mask & m::ROLL != 0 {
                controls.axes[2] = roll(mover, controls, o.dt);
            }
        } else {
            let original = step.goal - mover.position;
            let path = divert(mover, original, obstacles, skip);
            if path.length_squared() >= 0.1 {
                controls = face(mover, path, o.dt);
                if angle(mover.orientation, path) < std::f32::consts::PI / 8.0 {
                    controls.throttle = if step.mask & m::FAST == 0
                        && original.length_squared() < distance_rest * distance_rest
                    {
                        -1.0
                    } else if target.kind == Kind::Ship
                        && (original.length() < distance_rest * 2.0 || original.length() < 200.0)
                    {
                        let vmax = mover.turn.max_speed as f64 * o.back as f64;
                        let k = mover.turn.thrust as f64
                            / (mover.turn.mass as f64 * mover.turn.max_speed as f64);
                        let mkt = if speed > 0.1 {
                            (vmax / (speed as f64 + vmax)).ln()
                        } else {
                            0.0
                        };
                        let target_speed = max(
                            dot(mover.orientation.forward(), target.velocity),
                            (k * original.length() as f64 - vmax * mkt) as f32,
                        );
                        min(
                            1.0,
                            if target_speed >= mover.turn.max_speed {
                                1.0
                            } else {
                                2.0 * target_speed / mover.turn.max_speed - 0.99
                            },
                        )
                    } else if minefield_ahead(
                        mover,
                        path,
                        original.length_squared(),
                        distance_rest,
                        obstacles,
                    ) {
                        -0.5
                    } else {
                        1.0
                    };
                } else {
                    let k = if mover.turn.max_speed > 0.0 && mover.turn.mass > 0.0 {
                        mover.turn.thrust / (mover.turn.mass * mover.turn.max_speed)
                    } else {
                        0.0
                    };
                    buttons = direction(
                        if k > 0.0 {
                            path - mover.velocity / k
                        } else {
                            path
                        },
                        mover.orientation,
                    );
                }
            }
        }
    }
    let mut want_boost = o.want_boost;
    if want_boost {
        buttons |= b::AFTERBURNER;
        if has_plan
            && !done
            && (o.boost_target.unwrap_or(target.position) - mover.position).length_squared()
                < 4_000_000.0
        {
            buttons &= !b::AFTERBURNER;
            want_boost = false;
        }
    }
    Result {
        controls,
        buttons,
        done,
        want_boost,
        step,
    }
}
/// common.cpp:1324-1559, including native integer-division asteroid offset bug.
pub fn get_goto_position(
    mover: &Mover,
    t: &Target,
    bays: &[Bay],
    distance_rest: f32,
    rest: Vector,
) -> Step {
    let centers = t.position - mover.position;
    if t.objective == Objective::Goto {
        let radius = mover.radius + t.radius;
        if centers.length_squared() <= (radius + distance_rest) * (radius + distance_rest) {
            return Step {
                mask: m::PIVOT,
                bay: -1,
                goal: t.position,
                facing: centers,
            };
        }
        if (t.position - rest).length_squared() < (radius + 10.0) * (radius + 10.0) {
            return Step {
                mask: if distance_rest < 0.5 {
                    m::PIVOT | m::FINISHED
                } else {
                    m::KILL
                },
                bay: -1,
                goal: t.position,
                facing: centers,
            };
        }
        return Step {
            mask: 0,
            bay: -1,
            goal: t.position,
            facing: Vector::ZERO,
        };
    }
    if t.kind == Kind::Asteroid && t.axis.length_squared() > 0.0 {
        let strips = [
            Bay {
                center: Vector::ZERO,
                direction: t.axis,
            },
            Bay {
                center: Vector::ZERO,
                direction: -t.axis,
            },
        ];
        let mut s = approach(mover, t, &strips, distance_rest, rest);
        if s.mask & m::ENTER != 0 {
            s.mask |= m::FINISHED;
        }
        return s;
    }
    if t.kind == Kind::Ship && t.pickup {
        let (time, _) = solve_for_impact(centers, t.velocity, mover.turn.max_speed, 0.0);
        return Step {
            mask: m::FAST,
            bay: -1,
            goal: t.position + t.velocity * time,
            facing: Vector::ZERO,
        };
    }
    if matches!(t.kind, Kind::Station | Kind::Ship) && !bays.is_empty() {
        let mut s = approach(mover, t, bays, distance_rest, rest);
        if s.mask & m::ENTER != 0 {
            s.mask |= m::ROLL;
        }
        return s;
    }
    Step {
        mask: m::FAST,
        bay: -1,
        goal: t.position,
        facing: Vector::ZERO,
    }
}
fn skip_target(s: Step, t: &Target) -> bool {
    if t.objective == Objective::Goto {
        s.mask & m::PIVOT == 0 || s.mask & m::FINISHED != 0
    } else {
        s.mask & (m::NO_DODGE | m::FAST) != 0
    }
}
fn approach(mover: &Mover, t: &Target, bays: &[Bay], distance_rest: f32, rest: Vector) -> Step {
    let now = mover.position - t.position;
    let end = rest - t.position;
    let radius = mover.radius + t.radius + 10.0;
    let mut best_error = f32::MAX;
    let mut best_offset = 0.0;
    let mut best = 0;
    let mut goal = Vector::ZERO;
    for (i, bay) in bays.iter().enumerate() {
        let b = dot(bay.center, bay.direction);
        let c = bay.center.length_squared() - radius * radius;
        let time = if b * b < c {
            0.1
        } else {
            (b * b - c).sqrt() - b
        };
        let candidate = bay.center + bay.direction * time;
        let dn = now - bay.center;
        let dr = end - bay.center;
        let zn = dot(dn, bay.direction);
        let zr = dot(dr, bay.direction);
        let front = zn >= 0.0 || zr >= radius;
        let error = if front {
            dr.length_squared() - zr * zr
        } else {
            (end - candidate).length_squared()
        };
        if error >= best_error {
            continue;
        }
        best_error = error;
        best_offset = if front {
            dn.length_squared() - zn * zn
        } else {
            f32::MAX
        };
        best = i;
        goal = candidate;
    }
    if best_error > 36.0 {
        let d2 = (now - goal).length_squared();
        let mask = if d2 > distance_rest * distance_rest * 2.0
            || (end - goal).length_squared() <= d2 + 1.0
        {
            if dot(now - bays[best].center, bays[best].direction) >= 0.0 {
                m::DODGE_SHIPS
            } else {
                0
            }
        } else {
            m::PIVOT
        };
        return Step {
            mask,
            bay: best as i32,
            goal: goal + t.position,
            facing: goal + t.position - mover.position,
        };
    }
    if best_offset > 40.0 {
        return Step {
            mask: m::KILL | m::DODGE_SHIPS,
            bay: best as i32,
            goal: goal + t.position,
            facing: Vector::ZERO,
        };
    }
    let facing = bays[best].center + t.position - mover.position;
    let rate = if mover.experimental { 0.1 } else { 0.01 };
    let charge = mover.turn.rate_yaw * mover.turn.rate_yaw
        + mover.turn.rate_pitch * mover.turn.rate_pitch
        < rate * rate
        && approach::cos_forward2(mover.orientation, facing) > 0.999 * 0.999;
    Step {
        mask: (if charge { m::ENTER } else { m::PIVOT }) | m::NO_DODGE,
        bay: best as i32,
        goal: bays[best].center + t.position,
        facing,
    }
}
/// common.cpp:59-119. Both direction and sentinel are observable.
pub fn solve_for_impact(dp: Vector, dv: Vector, speed: f32, radius: f32) -> (f32, Vector) {
    let c = dot(dp, dp) - radius * radius;
    if c <= 0.0 {
        return (0.0, normalize(dp));
    }
    let a = dot(dv, dv) - speed * speed;
    let b = 2.0 * (dot(dv, dp) - radius * speed);
    let disc = b * b - 4.0 * a * c;
    if a == 0.0 || a > 0.0 && b > 0.0 || disc < 0.0 {
        return (f32::MAX / 500_000_000.0, Vector::ZERO);
    }
    let t = (b + disc.sqrt()) / (-2.0 * a);
    if t > 0.0 {
        (t, (dp + dv * t) / (t * speed + radius))
    } else {
        (0.0, normalize(dp))
    }
}
/// zlib/vector.cpp:6-35; intentionally preserves coincident-centre NaNs.
pub fn orthogonal(v: Vector) -> Vector {
    let [x, y, z] = v.0;
    let ax = x.abs();
    let ay = y.abs();
    let az = z.abs();
    if ax > ay {
        if ax > az {
            return Vector([-z - y * z / x, z, x]);
        }
    } else if ay > az {
        return Vector([y, -x - z * x / y, x]);
    }
    Vector([y, z, -y - x * y / z])
}
/// common.cpp:1693-1790: first strictly-earliest impact; slow mines excluded.
pub fn dodge(mover: &Mover, obstacles: &[Obstacle], skip: i32, ships_only: bool) -> Option<i32> {
    let mut best = f32::MAX;
    let mut winner = None;
    for o in obstacles {
        if o.ignore
            || o.key == skip
            || ships_only && o.kind != Kind::Ship
            || o.kind == Kind::Point
            || matches!(o.kind, Kind::Probe | Kind::Station) && o.radius <= 0.0
        {
            continue;
        }
        if o.kind == Kind::Mine && mover.velocity.length_squared() <= 2500.0 {
            continue;
        }
        let r = mover.radius + 1.0 + o.radius;
        let dp = o.position - mover.position;
        let t = if dp.length_squared() > r * r {
            solve_for_impact(dp, o.velocity - mover.velocity, 0.0, r).0
        } else {
            0.0
        };
        let accel = if mover.turn.mass > 0.0 {
            mover.turn.thrust / mover.turn.mass
        } else {
            0.0
        };
        let imminent = if accel > 0.0 {
            t * t <= 4.0 * r / accel
        } else {
            t <= f32::INFINITY
        };
        if t < best && imminent {
            best = t;
            winner = Some(o);
        }
    }
    let winner = winner?;
    let mut away = mover.position - winner.position;
    if best > 0.0 {
        let dv = mover.velocity - winner.velocity;
        away = if dv.length_squared() > 0.1 {
            away - dv * (dot(away, dv) / dv.length_squared())
        } else {
            away
        };
        if away.length_squared() < 0.1 {
            away = orthogonal(mover.position - winner.position);
        }
    }
    Some(direction(away, mover.orientation))
}
/// common.cpp:1575-1636; tie order is deliberately different from legacy's sort.
pub fn direction(direction: Vector, o: Orientation) -> i32 {
    let [dx, dy, dz] = o.times_inverse(direction).0;
    let x = dx.abs();
    let y = dy.abs();
    let z = dz.abs();
    let sx = if dx >= 0.0 { b::RIGHT } else { b::LEFT };
    let sy = if dy >= 0.0 { b::UP } else { b::DOWN };
    let sz = if dz <= 0.0 { b::FORWARD } else { b::BACKWARD };
    let select = |a: f32, b: f32, c: f32, sa: i32, sb: i32, sc: i32| {
        if a > 2.0 * b {
            sa
        } else if a > 2.0 * c {
            sa | sb
        } else {
            sa | sb | sc
        }
    };
    if x > y {
        if y > z {
            select(x, y, z, sx, sy, sz)
        } else if x > z {
            select(x, z, y, sx, sz, sy)
        } else {
            select(z, x, y, sz, sx, sy)
        }
    } else if x > z {
        select(y, x, z, sy, sx, sz)
    } else if y > z {
        select(y, z, x, sy, sz, sx)
    } else {
        select(z, y, x, sz, sy, sx)
    }
}
fn face(mover: &Mover, d: Vector, dt: f32) -> Controls {
    if d.length_squared() < 0.1 {
        return neutral();
    }
    dock_face(mover, d, dt)
}
pub(crate) fn dock_face(mover: &Mover, d: Vector, dt: f32) -> Controls {
    let len = d.length();
    if len <= 1e-3 {
        return neutral();
    }
    let dir = d / len;
    let o = mover.orientation;
    if dot(o.forward(), dir) <= -0.999 {
        return Controls {
            axes: [1.0, 0.0, 0.0],
            throttle: -1.0,
        };
    }
    let local = o.times_inverse(dir);
    let cosine = clamp(-local.0[2], -1.0, 1.0);
    let (y, p) = if cosine < 0.98 {
        let angle = cosine.acos();
        let twist = o.times_inverse(normalize(o.backward().cross(dir)));
        (-twist.0[1] * angle, twist.0[0] * angle)
    } else {
        (
            clamp(local.0[0], -1.0, 1.0).acos() - std::f32::consts::PI / 2.0,
            clamp(local.0[1], -1.0, 1.0).acos() - std::f32::consts::PI / 2.0,
        )
    };
    let turn = mover.turn;
    let fraction = if turn.max_speed > 0.0 {
        mover.velocity.length() / turn.max_speed
    } else {
        0.0
    };
    let tm = 0.5 + fraction / (fraction + 1.0);
    let axis = |error: f32, rate: f32, torque: f32, maximum: f32| {
        let drift = if torque > 0.0 {
            rate.abs() * 0.25 * rate * turn.mass / (tm * torque)
        } else {
            0.0
        };
        if maximum > 0.0 && dt > 0.0 {
            (error - drift) / (dt * maximum)
        } else {
            0.0
        }
    };
    let y = axis(y, turn.rate_yaw, turn.torque_yaw, turn.max_yaw);
    let p = axis(p, turn.rate_pitch, turn.torque_pitch, turn.max_pitch);
    let length = (y * y + p * p).sqrt();
    Controls {
        axes: if length > 1.0 {
            [y / length, p / length, 0.0]
        } else {
            [y, p, 0.0]
        },
        throttle: -1.0,
    }
}
pub fn angle(o: Orientation, d: Vector) -> f32 {
    let cosine = clamp(dot(o.forward(), d) / d.length(), -1.0, 1.0);
    if cosine < 0.98 {
        return cosine.acos();
    }
    let local = o.times_inverse(d / d.length());
    let y = clamp(local.0[0], -1.0, 1.0).acos() - std::f32::consts::PI / 2.0;
    let p = clamp(local.0[1], -1.0, 1.0).acos() - std::f32::consts::PI / 2.0;
    (y * y + p * p).sqrt()
}
fn roll(mover: &Mover, c: Controls, dt: f32) -> f32 {
    let cosine = mover.orientation.0[1][2];
    if cosine >= 0.99 || cosine <= -0.99 || mover.max_roll <= 0.0 || dt <= 0.0 {
        return 0.0;
    }
    let mut roll = if cosine >= 0.0 {
        -cosine.acos()
    } else {
        (-cosine).acos()
    };
    if mover.orientation.0[0][2] < 0.0 {
        roll = -roll;
    }
    let f = if mover.turn.max_speed > 0.0 {
        mover.velocity.length() / mover.turn.max_speed
    } else {
        0.0
    };
    let tm = 0.5 + f / (f + 1.0);
    if mover.torque_roll > 0.0 {
        roll -= mover.rate_roll.abs() * 0.25 * mover.rate_roll * mover.turn.mass
            / (tm * mover.torque_roll);
    }
    let r = roll / (dt * mover.max_roll);
    let d2 = c.axes[1] * c.axes[1] + c.axes[0] * c.axes[0];
    if d2 + r * r > 1.0 {
        (1.0 - min(d2, 1.0)).sqrt().copysign(r)
    } else {
        r
    }
}
/// common.cpp:2136-2226, deterministic +X degenerate fallback is C# policy.
pub fn divert(mover: &Mover, path: Vector, obstacles: &[Obstacle], skip: i32) -> Vector {
    let distance2 = path.length_squared();
    let mut closest = distance2;
    let mut block = None;
    for o in obstacles {
        if o.ignore
            || o.key == skip
            || matches!(o.kind, Kind::Point | Kind::Mine)
            || o.kind == Kind::Ship && o.velocity.length_squared() >= 1.0
        {
            continue;
        }
        let dp = o.position - mover.position;
        let d2 = dp.length_squared();
        let d = dot(dp, path);
        if d2 >= closest || d < 0.0 || distance2 == 0.0 {
            continue;
        }
        let r = mover.radius + 2.0 + o.radius + 10.0;
        if (path * (d / distance2) - dp).length_squared() >= r * r {
            continue;
        }
        closest = d2;
        block = Some(o);
    }
    let Some(block) = block else {
        return path;
    };
    let displacement = block.position - mover.position;
    let offset = path * (dot(displacement, path) / distance2) - displacement;
    let cross = if offset.length_squared() >= 0.5 {
        displacement.cross(offset.cross(displacement))
    } else {
        orthogonal(displacement)
    };
    let cross = if cross.length_squared() > 0.0 {
        normalize(cross)
    } else {
        Vector([1.0, 0.0, 0.0])
    };
    let radius = (mover.radius + 2.0 + block.radius + 10.0) as f64;
    let sin2 = radius * radius / displacement.length_squared() as f64;
    if sin2 >= 0.99 {
        return cross * radius as f32;
    }
    let tangent = displacement + cross * (radius * radius / (1.0 - sin2)).sqrt() as f32;
    let pca = tangent * (dot(displacement, tangent) / tangent.length_squared());
    pca + normalize(pca - displacement) * (radius * 0.02) as f32
}
fn minefield_ahead(
    mover: &Mover,
    path: Vector,
    distance2: f32,
    distance_rest: f32,
    obstacles: &[Obstacle],
) -> bool {
    obstacles.iter().any(|o| {
        if o.ignore || o.kind != Kind::Mine {
            return false;
        }
        let dp = o.position - mover.position;
        let d2 = dp.length_squared();
        let d = dot(dp, path);
        let r = mover.radius + 2.0 + o.radius;
        d2 < distance2
            && d >= 0.0
            && d2 <= (r + distance_rest) * (r + distance_rest)
            && (path * (d / distance2) - dp).length_squared() < r * r
    })
}
