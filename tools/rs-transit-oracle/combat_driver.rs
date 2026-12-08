use allegiance_server::{
    data::net_random::NetRandom,
    sim::{
        expendable::*,
        fire::*,
        motion::{Orientation, Vector},
    },
};
use serde_json::Value;
use std::{
    collections::{HashMap, HashSet, VecDeque},
    fmt::Write,
};
fn f(v: &Value) -> f32 {
    f32::from_bits(v.as_u64().unwrap() as u32)
}
fn d(v: &Value) -> f64 {
    f64::from_bits(u64::from_str_radix(v.as_str().unwrap(), 16).unwrap())
}
fn v(x: &Value) -> Vector {
    Vector(std::array::from_fn(|i| f(&x[i])))
}
fn fb(x: f32) -> String {
    format!("{:08x}", x.to_bits())
}
fn db(x: f64) -> String {
    format!("{:016x}", x.to_bits())
}
fn vb(x: Vector) -> String {
    x.0.map(fb).join("|")
}
fn ob(o: Orientation) -> String {
    o.0.map(|x| vb(Vector(x))).join("|")
}
fn hex(x: &Value) -> Vec<u8> {
    let s = x.as_str().unwrap();
    (0..s.len())
        .step_by(2)
        .map(|i| u8::from_str_radix(&s[i..i + 2], 16).unwrap())
        .collect()
}
fn rf(b: &[u8], i: usize) -> f32 {
    f32::from_le_bytes(b[i..i + 4].try_into().unwrap())
}
fn ri(b: &[u8], i: usize) -> i16 {
    i16::from_le_bytes(b[i..i + 2].try_into().unwrap())
}
fn name(b: &[u8], i: usize, n: usize) -> String {
    String::from_utf8_lossy(&b[i..i + n])
        .split('\0')
        .next()
        .unwrap()
        .to_owned()
}
fn base(b: &[u8]) -> BaseType {
    BaseType {
        id: ri(b, 446),
        radius: rf(b, 16),
        lifespan: rf(b, 56),
        load_time: rf(b, 52),
        signature: rf(b, 60),
        hit_points: rf(b, 440),
        defense: b[444],
        abilities: ri(b, 448),
    }
}
fn reason(r: EndReason) -> &'static str {
    match r {
        EndReason::Hit => "hit",
        EndReason::Expired => "expired",
        EndReason::ShotDown => "shot down",
        EndReason::Invalid => "invalid state",
    }
}
#[path = "combat_live.rs"]
mod live;
use live::LiveShip;
struct Actor {
    target: Target,
    orientation: Orientation,
    lock: f32,
    last_mine: f64,
    health: Health,
    track_created: bool,
    last_update: f64,
    shield: f32,
    live: Option<LiveShip>,
}
fn empty_health() -> Health {
    Health {
        fraction: 1.0,
        max_hp: 100.0,
        defense: 1,
        shield: None,
        threat_to_station: false,
        track: DamageTrack::new(1000.0, 8),
    }
}
pub struct World {
    clock: DamageClock,
    tick: usize,
    out: String,
    rng: NetRandom,
    draws: u64,
    next: u64,
    ships: Vec<Actor>,
    bodies: Vec<Body>,
    rounds: Vec<Projectile>,
    order: Vec<u64>,
    members: HashSet<u64>,
    departed: HashSet<u64>,
    warp_times: HashMap<u64, f64>,
    warp_delay: f64,
    missiles: HashMap<i16, MissileType>,
    mines: HashMap<i16, MineType>,
    chaffs: HashMap<i16, ChaffType>,
    probes: HashMap<i16, ProbeType>,
    names: HashMap<i16, String>,
    ga: [f32; 25],
    matrix: [[f32; 20]; 20],
    friendly_fire: bool,
    allies: Vec<(i16, i16)>,
    seen: HashMap<(u64, i16), bool>,
    pending: Option<(u64, i16, Option<i16>)>,
    rocks: Vec<SightBody>,
    mine_pass: MinePass,
    blasts: Option<BlastQueue>,
    secondary: VecDeque<Explosion>,
}
impl World {
    fn emit(&mut self, kind: &str, cells: String) {
        writeln!(self.out, "{}|{kind}|{cells}", self.tick).unwrap();
    }
    fn new(root: &Value) -> Self {
        let constants = hex(&root["constants"]);
        let mut projectiles = HashMap::new();
        for t in root["types"].as_array().unwrap() {
            if t["kind"] == 22 {
                let b = hex(&t["row"]);
                let id = ri(&b, 72);
                projectiles.insert(
                    id,
                    ProjectileType {
                        id,
                        speed: rf(&b, 64),
                        lifespan: rf(&b, 68),
                        radius: rf(&b, 16),
                        power: rf(&b, 52),
                        blast_power: rf(&b, 56),
                        blast_radius: rf(&b, 60),
                        damage_type: b[74],
                        absolute: b[75] != 0,
                    },
                );
            }
        }
        let mut w = Self {
            clock: DamageClock::new(1000.0),
            tick: 0,
            out: String::new(),
            rng: NetRandom::new(root["seed"].as_i64().unwrap() as i32),
            draws: 0,
            next: 1000,
            ships: Vec::new(),
            bodies: Vec::new(),
            rounds: Vec::new(),
            order: Vec::new(),
            members: HashSet::new(),
            departed: HashSet::new(),
            warp_times: HashMap::new(),
            warp_delay: rf(&constants, 32 * 4) as f64,
            missiles: HashMap::new(),
            mines: HashMap::new(),
            chaffs: HashMap::new(),
            probes: HashMap::new(),
            names: HashMap::new(),
            ga: std::array::from_fn(|i| f(&root["ga"][i])),
            matrix: std::array::from_fn(|i| {
                std::array::from_fn(|j| rf(&constants, 160 + (i * 20 + j) * 4))
            }),
            friendly_fire: root["friendlyFire"].as_bool().unwrap_or(false),
            allies: root["allies"]
                .as_array()
                .map(|a| {
                    a.iter()
                        .map(|x| (x[0].as_i64().unwrap() as i16, x[1].as_i64().unwrap() as i16))
                        .collect()
                })
                .unwrap_or_default(),
            seen: HashMap::new(),
            pending: None,
            rocks: root["rocks"]
                .as_array()
                .map(|rows| {
                    rows.iter()
                        .map(|r| SightBody {
                            position: v(&r["position"]),
                            radius: f(&r["radius"]),
                        })
                        .collect()
                })
                .unwrap_or_default(),
            mine_pass: MinePass::new(16),
            blasts: Some(BlastQueue::new(64)),
            secondary: VecDeque::with_capacity(64),
        };
        for t in root["types"].as_array().unwrap() {
            let b = hex(&t["row"]);
            if t["kind"] == 22 {
                continue;
            }
            let base = base(&b);
            let id = base.id;
            w.names.insert(id, name(&b, 99, 25));
            match t["kind"].as_i64().unwrap() {
                23 => {
                    w.missiles.insert(
                        id,
                        MissileType {
                            base,
                            acceleration: rf(&b, 464),
                            turn_rate: rf(&b, 468),
                            initial_speed: rf(&b, 472),
                            lock_time: rf(&b, 476),
                            ready_time: rf(&b, 480),
                            max_lock: rf(&b, 484),
                            chaff_resistance: rf(&b, 488),
                            lock_angle: rf(&b, 496),
                            power: rf(&b, 500),
                            blast_power: rf(&b, 504),
                            blast_radius: rf(&b, 508),
                            damage_type: b[516],
                        },
                    );
                }
                24 => {
                    w.mines.insert(
                        id,
                        MineType {
                            base,
                            mine_radius: rf(&b, 464),
                            power: rf(&b, 468),
                            endurance: rf(&b, 472),
                            damage_type: b[476],
                        },
                    );
                }
                25 => {
                    w.probes.insert(
                        id,
                        ProbeType {
                            base,
                            scanner: rf(&b, 464),
                            burst: rf(&b, 468),
                            dispersion: rf(&b, 472),
                            accuracy: rf(&b, 476),
                            ammo: ri(&b, 480),
                            ripcord: rf(&b, 488),
                            projectile: projectiles.get(&ri(&b, 482)).copied(),
                            emission: Vector::ZERO,
                        },
                    );
                }
                26 => {
                    w.chaffs.insert(
                        id,
                        ChaffType {
                            base,
                            strength: rf(&b, 464),
                        },
                    );
                }
                _ => panic!("bad kind"),
            }
        }
        for s in root["ships"].as_array().unwrap() {
            let b = hex(&s["hull"]);
            let p = &s["pose"];
            let id = s["id"].as_u64().unwrap();
            let side = s["side"].as_i64().map(|x| x as i16);
            let mut target = Target::ship(
                id,
                side,
                0,
                Vector(std::array::from_fn(|i| f(&p[i]))),
                Vector(std::array::from_fn(|i| f(&p[i + 3]))),
                0.5 * rf(&b, 424),
            );
            target.ecm = rf(&b, 420);
            target.signature = rf(&b, 368);
            target.signature_scale = w.ga[12];
            let orientation = Orientation(std::array::from_fn(|i| {
                std::array::from_fn(|j| f(&p[6 + i * 3 + j]))
            }));
            let mut health = empty_health();
            health.max_hp = rf(&b, 452);
            health.defense = b[458];
            w.ships.push(Actor {
                target,
                orientation,
                lock: 0.0,
                last_mine: 0.0,
                health,
                track_created: false,
                last_update: 1000.0,
                shield: 0.0,
                live: None,
            });
            w.members.insert(id);
        }
        if root["live"].as_bool().unwrap_or(false) {
            w.init_live(root);
        }
        w
    }
    fn body_index(&self, id: u64) -> usize {
        self.bodies.iter().position(|b| b.id() == id).unwrap()
    }
    fn body(&self, id: u64) -> Body {
        self.bodies[self.body_index(id)]
    }
    fn insert(&mut self, b: Body) {
        let id = b.id();
        self.bodies.push(b);
        self.order.push(id);
        self.members.insert(id);
    }
    fn ship_index(&self, id: u64) -> usize {
        self.ships.iter().position(|s| s.target.id == id).unwrap()
    }
    fn damage(&mut self, id: u64, hit: Hit) -> DamageResult {
        if self.ships.iter().any(|s| s.target.id == id) {
            let i = self.ship_index(id);
            let t = self.ships[i].target;
            let mut hp = std::mem::replace(&mut self.ships[i].health, empty_health());
            let matrix = self.matrix;
            let mut shield = self.ships[i].shield;
            if hit.amount >= 0.0
                && hit
                    .launcher
                    .is_some_and(|d| d.kind == DealerKind::Ship && d.mission == 1)
                && (self.friendly_fire
                    || !hit
                        .launcher
                        .is_some_and(|d| Site::allied(self, t.side, d.side)))
            {
                self.ships[i].track_created = true;
            }
            let result = hp.receive(
                &mut shield,
                Victim {
                    id,
                    mission: 1,
                    side: t.side,
                },
                hit,
                DamageRules {
                    matrix: Some(&matrix),
                    friendly_fire: self.friendly_fire,
                    shield_down: 0.1,
                    clock: Some(self.clock),
                },
                self,
            );
            self.ships[i].target.dead = hp.fraction <= 0.0;
            self.ships[i].health = hp;
            self.ships[i].shield = shield;
            if let Some(live) = &mut self.ships[i].live {
                live.eq.shield_fraction = shield;
            }
            result
        } else {
            let i = self.body_index(id);
            let mut b = self.bodies[i];
            let result = match &mut b {
                Body::Missile(m) => m.receive(hit, self),
                Body::Probe(p) => p.receive(hit, self),
                _ => DamageResult::None,
            };
            self.bodies[i] = b;
            result
        }
    }
    fn notice(&mut self, id: u64, active: bool) {
        let (kind, side) =
            if let Some((pending_id, kind, side)) = self.pending.filter(|p| p.0 == id) {
                let _ = pending_id;
                (kind, side)
            } else {
                match self.body(id) {
                    Body::Probe(p) => (p.kind.base.id, p.side),
                    _ => return,
                }
            };
        let owner = match side {
            Some(0) => "Amber",
            Some(1) => "Blue",
            Some(2) => "Cyan",
            _ => "",
        };
        let name = self.names[&kind].clone();
        let mut text = Vec::with_capacity(256);
        let mut packet = [0u8; 2048];
        for i in 0..self.ships.len() {
            let t = self.ships[i].target;
            let peer = NoticePeer {
                ship: t.id as i16,
                same_mission: !self.departed.contains(&t.id),
                side: t.side,
                seen: t
                    .side
                    .is_some_and(|s| *self.seen.get(&(id, s)).unwrap_or(&false)),
                friendly: Site::allied(self, side, t.side) || side == t.side,
            };
            if let Some(n) = probe_notice(
                Notice {
                    side,
                    owner_name: owner,
                    name: &name,
                    sector_name: "Synthetic sector",
                    active,
                },
                peer,
                &mut text,
                &mut packet,
            )
            .unwrap()
            {
                let h = packet[..n]
                    .iter()
                    .map(|b| format!("{b:02x}"))
                    .collect::<String>();
                self.emit("notify", format!("{}|{h}", t.id));
            }
        }
    }
    fn apply(&mut self, c: &Value) {
        let now = c.get("now").map(d).unwrap_or(1000.0);
        let id = c["id"].as_u64().unwrap_or(0);
        let ty = c["type"].as_i64().unwrap_or(1) as i16;
        let target = c["target"].as_u64();
        match c["mode"].as_str().unwrap() {
            "missile" => {
                let s = &self.ships[self.ship_index(id)];
                let k = self.missiles[&ty];
                let launch = Launch::from_ship(
                    self.next,
                    k,
                    s.target,
                    s.orientation,
                    s.last_update,
                    now,
                    target,
                    c.get("lock").map(f).unwrap_or(1.0),
                    c["dud"].as_bool().unwrap_or(false),
                );
                self.next += 1;
                let m = Missile::new(k, launch, self);
                self.insert(Body::Missile(m));
                self.emit("launch", m.id.to_string());
            }
            "mine" => {
                let s = self.ships[self.ship_index(id)].target;
                let m = Mine::new(
                    self.next,
                    self.mines[&ty],
                    s.position,
                    Some(id),
                    s.side,
                    0,
                    now,
                );
                self.next += 1;
                self.insert(Body::Mine(m));
                self.emit("launch", m.id.to_string());
            }
            "probe" | "probe-born" => {
                let s = self.ships[self.ship_index(id)].target;
                let k = self.probes[&ty];
                let next = self.next;
                self.next += 1;
                self.pending = Some((next, ty, s.side));
                let mut p = Probe::new(
                    next,
                    k,
                    s.position,
                    Some(id),
                    s.side,
                    0,
                    now,
                    c.get("created").map(d).unwrap_or(now),
                    self,
                );
                self.insert(Body::Probe(p));
                if c["mode"] == "probe" && p.reject_inside_asteroid(self) {
                    let index = self.body_index(p.id);
                    self.bodies.remove(index);
                    self.order.retain(|&id| id != p.id);
                } else {
                    self.emit("launch", p.id.to_string());
                }
                self.pending = None;
            }
            "chaff" => {
                let s = &self.ships[self.ship_index(id)];
                let mut velocity = s.target.velocity;
                if c["emission"].as_bool().unwrap_or(false) {
                    velocity = velocity + Vector(s.orientation.0[1]) * 5.0;
                }
                let ch = Chaff::new(
                    self.next,
                    self.chaffs[&ty],
                    s.target.position,
                    velocity,
                    now,
                );
                self.next += 1;
                self.insert(Body::Chaff(ch));
                let mut spoofed = Vec::new();
                for i in 0..self.bodies.len() {
                    if let Body::Missile(mut m) = self.bodies[i]
                        && self.members.contains(&m.id)
                    {
                        let before = self.out.len();
                        if spoof(&mut m, id, ch, self) {
                            spoofed.push(m.id);
                            let line = self.out[before..].rfind('\n').unwrap();
                            let _ = line;
                            let pos = self.out[..self.out.len() - 1]
                                .rfind('\n')
                                .map(|p| p + 1)
                                .unwrap_or(0);
                            self.out.truncate(pos);
                        }
                        self.bodies[i] = Body::Missile(m);
                    }
                }
                self.emit("launch", ch.id.to_string());
                for m in spoofed {
                    self.emit("spoof", format!("{m}|{}", ch.id));
                }
            }
            "lock" => {
                let i = self.ship_index(id);
                let t = self.ships[i].target;
                let mut l = self.ships[i].lock;
                update_lock(
                    &mut l,
                    self.missiles[&ty],
                    t,
                    self.ships[i].orientation,
                    target.and_then(|t| self.target(t)),
                    false,
                    d(&c["dt"]),
                    self,
                );
                self.ships[i].lock = l;
                self.emit("lock", format!("{id}|{}", fb(l)));
            }
            "live" => self.tick_live(c),
            "tick" => {
                let snapshot = self.order.clone();
                for id in snapshot {
                    if self.members.contains(&id) && self.bodies.iter().any(|b| b.id() == id) {
                        self.update_body(id, now);
                    }
                }
            }
            "flight" => self.update_body(id, now),
            "mines" => {
                self.mine_pass.clear();
                for i in 0..self.bodies.len() {
                    if let Body::Mine(mut m) = self.bodies[i]
                        && self.members.contains(&m.id)
                    {
                        for j in 0..self.ships.len() {
                            let mut t = self.ships[j].target;
                            t.present = self.members.contains(&t.id);
                            if let Some(hit) = m.contact(t, now, f(&c["dt"]), self) {
                                self.mine_pass.record(hit);
                            }
                            if !m.live {
                                break;
                            }
                        }
                        self.bodies[i] = Body::Mine(m);
                    }
                }
                let pass = std::mem::replace(&mut self.mine_pass, MinePass::new(0));
                for i in (0..self.ships.len()).rev() {
                    let mut last = self.ships[i].last_mine;
                    pass.apply(self.ships[i].target.id, &mut last, self);
                    self.ships[i].last_mine = last;
                }
                self.mine_pass = pass;
            }
            "damage" => {
                let position = c
                    .get("position")
                    .map(v)
                    .unwrap_or_else(|| self.target(id).unwrap().position);
                let hit = Hit {
                    damage_type: c["damage"].as_u64().unwrap() as u8,
                    amount: f(&c["amount"]),
                    time: now,
                    position1: position,
                    position2: Vector::ZERO,
                    launcher: target.and_then(|t| Site::dealer(self, t)),
                };
                let result = self.damage(id, hit);
                self.emit("receive", format!("{id}|{}", result as u8));
            }
            "strength" | "attrition" => {
                let i = self.body_index(id);
                let Body::Mine(mut m) = self.bodies[i] else {
                    panic!()
                };
                if c["mode"] == "strength" {
                    m.reduce_strength(f(&c["amount"]), self);
                } else {
                    let damage = m.attrition(f(&c["amount"]), self);
                    self.emit("attrition", format!("{id}|{}", fb(damage)));
                }
                self.bodies[i] = Body::Mine(m);
            }
            "target" => {
                let i = self.body_index(id);
                if let Body::Probe(ref mut p) = self.bodies[i] {
                    p.target = target;
                }
            }
            "scan-all" => {
                for i in 0..self.bodies.len() {
                    if let Body::Probe(p) = self.bodies[i]
                        && self.members.contains(&p.id)
                    {
                        for j in 0..self.ships.len() {
                            let target = self.ships[j].target;
                            let seen = p.in_scanner_range(target, self);
                            self.emit("scan", format!("{}|{}|{}", p.id, target.id, u8::from(seen)));
                        }
                    }
                }
            }
            "scan" => {
                let Body::Probe(p) = self.body(id) else {
                    panic!()
                };
                let target = self.target(target.unwrap()).unwrap();
                let seen = p.in_scanner_range(target, self);
                self.emit("scan", format!("{id}|{}|{}", target.id, u8::from(seen)));
            }
            "seen" => {
                self.seen.insert(
                    (id, c["side"].as_i64().unwrap() as i16),
                    c["seen"].as_bool().unwrap(),
                );
            }
            "notice" => self.notice(id, c["active"].as_bool().unwrap()),
            "set" => {
                if self.ships.iter().any(|s| s.target.id == id) {
                    let i = self.ship_index(id);
                    if let Some(p) = c.get("position") {
                        self.ships[i].target.position = v(p);
                    }
                    if let Some(p) = c.get("velocity") {
                        self.ships[i].target.velocity = v(p);
                    }
                } else {
                    let i = self.body_index(id);
                    let pos = c.get("position").map(v);
                    match &mut self.bodies[i] {
                        Body::Missile(x) => {
                            if let Some(p) = pos {
                                x.position = p;
                            }
                            if let Some(t) = c.get("clock") {
                                x.last_update = d(t);
                            }
                        }
                        Body::Mine(x) => {
                            if let Some(p) = pos {
                                x.position = p;
                            }
                        }
                        Body::Chaff(x) => {
                            if let Some(p) = pos {
                                x.position = p;
                            }
                        }
                        Body::Probe(x) => {
                            if let Some(p) = pos {
                                x.position = p;
                            }
                        }
                    }
                }
            }
            "mission-leave" => {
                self.departed.insert(id);
            }
            "remove" => {
                self.members.remove(&id);
            }
            "collide" => self.collide(now, f(&c["dt"])),
            "warp-contact" => {
                let i = self.body_index(id);
                let Body::Missile(mut m) = self.bodies[i] else {
                    panic!()
                };
                let mut warp = Target::ship(700, None, 0, Vector::ZERO, Vector::ZERO, 10.0);
                warp.kind = TargetKind::Warp;
                warp.damageable = false;
                self.members.insert(700);
                m.impact(warp, now, 0.1, v(&c["position"]), Vector::ZERO, self);
                self.bodies[i] = Body::Missile(m);
            }
            x => panic!("unknown mode {x}"),
        }
    }
    fn update_body(&mut self, id: u64, now: f64) {
        let i = self.body_index(id);
        let mut b = self.bodies[i];
        b.update(now, false, self);
        self.bodies[i] = b;
    }
    fn collide(&mut self, now: f64, dt: f32) {
        use allegiance_server::collision::broadphase::{Collider, Kind};
        let mut colliders = Vec::new();
        for a in &self.ships {
            if self.members.contains(&a.target.id) {
                colliders.push(Collider::new(
                    a.target.id,
                    Kind::Ship,
                    a.target.position,
                    a.target.velocity,
                    None,
                    a.target.radius,
                    false,
                ));
            }
        }
        for &id in &self.order {
            if !self.members.contains(&id) {
                continue;
            }
            if let Some(p) = self.rounds.iter().find(|p| p.id == id) {
                colliders.push(Collider::new(
                    id,
                    Kind::Projectile,
                    p.position,
                    p.velocity,
                    None,
                    p.projectile_type.radius,
                    false,
                ));
                continue;
            }
            match self.body(id) {
                Body::Missile(m) => colliders.push(Collider::new(
                    id,
                    Kind::Missile,
                    m.position,
                    m.velocity,
                    None,
                    m.kind.base.radius,
                    false,
                )),
                Body::Probe(p) => colliders.push(Collider::new(
                    id,
                    Kind::Probe,
                    p.position,
                    Vector::ZERO,
                    None,
                    p.kind.base.radius,
                    true,
                )),
                _ => {}
            }
        }
        for (i, c) in colliders.iter_mut().enumerate() {
            c.ordinal = i;
            c.set_step(0.0, dt);
        }
        let mut pass = CombatPass::new(colliders.len(), colliders.len() * 4);
        for contact in pass.detect(&colliders, &[], dt).unwrap() {
            let (a, b) = (&colliders[contact.a], &colliders[contact.b]);
            let (round, target) = if matches!(a.kind, Kind::Missile | Kind::Projectile) {
                (a, b)
            } else {
                (b, a)
            };
            if !self.members.contains(&round.object) {
                continue;
            }
            if round.kind == Kind::Missile {
                let i = self.body_index(round.object);
                let Body::Missile(mut m) = self.bodies[i] else {
                    panic!()
                };
                let target = self.target(target.object).unwrap();
                let p1 = m.position + m.velocity * contact.time;
                let p2 = target.position + target.velocity * contact.time;
                m.impact(target, now, contact.time, p1, p2, self);
                self.bodies[i] = Body::Missile(m);
            } else {
                // H41 owns projectile dispatch and damage; this proof invokes
                // its public ordered hit seam against the same combined list.
                let p = *self.rounds.iter().find(|p| p.id == round.object).unwrap();
                let mut system = FireSystem::new(1, 1);
                system.insert(p);
                system.resolve_hit(p.id, target, round.position, contact.time, now, self);
            }
        }
    }
    fn dump(&mut self) {
        self.emit("rng", self.draws.to_string());
        for i in 0..self.ships.len() {
            let s = &self.ships[i];
            self.emit(
                "ship",
                format!(
                    "{}|{}|{}|{}|{}|{}",
                    s.target.id,
                    vb(s.target.position),
                    vb(s.target.velocity),
                    fb(s.lock),
                    fb(s.health.fraction),
                    u8::from(self.members.contains(&s.target.id))
                ),
            );
        }
        self.dump_live();
        for id in self.order.clone() {
            if self.ships.iter().any(|s| s.live.is_some()) && !self.members.contains(&id) {
                continue;
            }
            let live = u8::from(self.members.contains(&id));
            if let Some(p) = self.rounds.iter().find(|p| p.id == id) {
                self.emit(
                    "projectile",
                    format!(
                        "{id}|{live}|{}|{}|{}|{}|{}",
                        vb(p.position),
                        vb(p.velocity),
                        vb(p.forward),
                        db(p.last_update),
                        db(p.expires)
                    ),
                );
                continue;
            }
            match self.body(id) {
                Body::Missile(m) => self.emit(
                    "missile",
                    format!(
                        "{id}|{live}|{}|{}|{}|{}|{}|{}|{}|{}|{}",
                        vb(m.position),
                        vb(m.velocity),
                        ob(m.orientation),
                        db(m.last_update),
                        db(m.expires),
                        fb(m.impact_time),
                        fb(m.fraction),
                        m.target.map(|x| x as i64).unwrap_or(-1),
                        reason(m.reason)
                    ),
                ),
                Body::Mine(m) => self.emit(
                    "mine",
                    format!(
                        "{id}|{live}|{}|{}|{}|{}",
                        vb(m.position),
                        db(m.last_update),
                        db(m.expires),
                        fb(m.fraction)
                    ),
                ),
                Body::Chaff(ch) => self.emit(
                    "chaff",
                    format!(
                        "{id}|{live}|{}|{}|{}|{}|{}",
                        vb(ch.position),
                        vb(ch.velocity),
                        db(ch.last_update),
                        db(ch.expires),
                        fb(ch.radius)
                    ),
                ),
                Body::Probe(p) => self.emit(
                    "probe",
                    format!(
                        "{id}|{live}|{}|{}|{}|{}|{}|{}|{}|{}",
                        vb(p.position),
                        ob(p.orientation),
                        db(p.last_update),
                        db(p.expires),
                        db(p.next_fire),
                        p.ammo,
                        fb(p.fraction),
                        p.target.map(|x| x as i64).unwrap_or(-1)
                    ),
                ),
            }
            if let Body::Probe(p) = self.body(id) {
                self.emit(
                    "probe-vision",
                    format!(
                        "{id}|{}|{}|{}|{}",
                        u8::from(p.seen_by_all),
                        u8::from(*self.seen.get(&(id, 0)).unwrap_or(&false)),
                        u8::from(*self.seen.get(&(id, 1)).unwrap_or(&false)),
                        u8::from(*self.seen.get(&(id, 2)).unwrap_or(&false))
                    ),
                );
            }
        }
    }
}
impl Site for World {
    fn random(&mut self) -> f64 {
        let value = self.rng.next_double();
        self.draws += 1;
        self.emit("draw", format!("{}|{}", self.draws, db(value)));
        value
    }
    fn rock(&self, index: usize) -> Option<SightBody> {
        self.rocks.get(index).copied()
    }
    fn target(&self, id: u64) -> Option<Target> {
        if let Some(s) = self.ships.iter().find(|s| s.target.id == id) {
            let mut t = s.target;
            t.present = self.members.contains(&id);
            return Some(t);
        }
        let b = self.bodies.iter().find(|b| b.id() == id)?;
        let mut t = Target::ship(id, None, 0, Vector::ZERO, Vector::ZERO, 0.0);
        t.present = self.members.contains(&id);
        match *b {
            Body::Missile(m) => {
                t.kind = TargetKind::Missile;
                t.position = m.position;
                t.velocity = m.velocity;
                t.radius = m.kind.base.radius;
                t.signature = m.kind.base.signature;
                t.side = m
                    .launcher
                    .and_then(|id| self.ships.iter().find(|s| s.target.id == id))
                    .and_then(|s| s.target.side);
                t.dead = m.fraction <= 0.0;
            }
            Body::Mine(m) => {
                t.kind = TargetKind::Mine;
                t.position = m.position;
                t.radius = m.kind.base.radius;
                t.signature = m.kind.base.signature;
                t.side = m.side;
                t.damageable = m.fraction > 0.0;
                t.dead = m.fraction <= 0.0;
            }
            Body::Chaff(ch) => {
                t.kind = TargetKind::Chaff;
                t.position = ch.position;
                t.velocity = ch.velocity;
                t.radius = ch.radius;
                t.damageable = false;
            }
            Body::Probe(p) => {
                t.kind = TargetKind::Probe;
                t.position = p.position;
                t.radius = p.kind.base.radius;
                t.signature = p.kind.base.signature;
                t.side = p.side;
                t.dead = p.fraction <= 0.0;
            }
        }
        t.signature_scale = self.ga[12];
        Some(t)
    }
    fn target_at(&self, index: usize) -> Option<Target> {
        let mut ids = self
            .ships
            .iter()
            .map(|s| s.target.id)
            .chain(self.order.iter().copied())
            .filter(|id| self.members.contains(id) && self.rounds.iter().all(|p| p.id != *id));
        self.target(ids.nth(index)?)
    }
    fn present(&self, id: u64) -> bool {
        self.members.contains(&id)
    }
    fn allied(&self, a: Option<i16>, b: Option<i16>) -> bool {
        a.is_some() && a == b
            || a.zip(b).is_some_and(|(a, b)| {
                self.allies.contains(&(a, b)) || self.allies.contains(&(b, a))
            })
    }
    fn dealer(&self, id: u64) -> Option<Dealer> {
        if let Some(s) = self.ships.iter().find(|s| s.target.id == id) {
            return Some(Dealer {
                id,
                mission: if self.departed.contains(&id) { 0 } else { 1 },
                side: s.target.side,
                kind: DealerKind::Ship,
                player: true,
                experience: 1.0,
            });
        }
        if let Some(Body::Probe(p)) = self.bodies.iter().find(|b| b.id() == id) {
            return Some(Dealer {
                id,
                mission: 1,
                side: p.side,
                kind: DealerKind::Probe,
                player: false,
                experience: 1.0,
            });
        }
        None
    }
    fn turn_factor(&self, _: Option<u64>) -> f32 {
        self.ga[16]
    }
    fn missile_damage(&self, _: Option<u64>) -> f32 {
        self.ga[22]
    }
    fn scan_factor(&self, _: Option<i16>) -> f32 {
        self.ga[11]
    }
    fn speed_ammo(&self, _: Option<i16>) -> f32 {
        self.ga[14]
    }
    fn lifespan_energy(&self, _: Option<i16>) -> f32 {
        self.ga[15]
    }
    fn friendly_fire(&self) -> bool {
        self.friendly_fire
    }
    fn damage_constant(&self, damage: u8, defense: u8) -> f32 {
        DamageRules {
            matrix: Some(&self.matrix),
            shield_down: 0.1,
            friendly_fire: self.friendly_fire,
            clock: None,
        }
        .constant(damage, defense)
    }
    fn event(&mut self, event: Event) {
        match event {
            Event::Launch(id) => self.emit("launch", id.to_string()),
            Event::Lock { ship, fraction } => self.emit("lock", format!("{ship}|{}", fb(fraction))),
            Event::Spoof { missile, chaff } => self.emit("spoof", format!("{missile}|{chaff}")),
            Event::Terminate(id) => {
                if let Some(&time) = self.warp_times.get(&id) {
                    self.emit("warp-armed", format!("{id}|{}", db(time)));
                }
                self.emit("terminate", id.to_string());
                self.members.remove(&id);
            }
            Event::MissileDestroyed { id, reason: r } => {
                self.emit("missile-destroy", format!("{id}|{}", reason(r)))
            }
            Event::MineDestroyed(id) => self.emit("mine-destroy", id.to_string()),
            Event::ProbeDestroyed(id) => self.emit("probe-destroy", id.to_string()),
            Event::Teleport { id, active } => {
                self.emit("teleport", format!("{id}|{}", u8::from(active)));
                self.notice(id, active);
            }
            Event::MineHit { mine, p1, p2, .. } => {
                self.emit("mine-hit", format!("{mine}|{}|{}", vb(p1), vb(p2)))
            }
            Event::Scan {
                probe,
                target,
                seen,
            } => self.emit("scan", format!("{probe}|{target}|{}", u8::from(seen))),
        }
    }
    fn shot(&mut self, probe: u64, launcher: Option<u64>, s: Shot) {
        // Creation owner resolves the original live source rule: a Ship still
        // in this mission, otherwise the probe itself (Probe.FireIfArmed).
        let launcher = launcher
            .filter(|&id| {
                Site::dealer(self, id).is_some_and(|d| d.kind == DealerKind::Ship && d.mission == 1)
            })
            .or(Some(probe));
        let id = self.next;
        self.next += 1;
        let mut p = Projectile::from_shot(id, launcher, s);
        p.origin_probe = Some(probe);
        self.rounds.push(p);
        self.members.insert(id);
        self.order.push(id);
        self.emit(
            "shot",
            format!(
                "{id}|{}|{probe}|{}|{}|{}|{}|{}|{}",
                launcher.map(|x| x as i64).unwrap_or(probe as i64),
                db(p.last_update),
                vb(p.position),
                vb(p.velocity),
                vb(p.forward),
                fb(p.initial_lifespan),
                db(p.expires)
            ),
        );
    }
    fn receive(&mut self, id: u64, hit: Hit) -> DamageResult {
        self.damage(id, hit)
    }
    fn victim_damaged(&mut self, launcher: u64, victim: u64, amount: f32) {
        self.emit("victim", format!("{launcher}|{victim}|{}", fb(amount)));
    }
    fn explosion(&mut self, e: Explosion) {
        self.emit(
            "blast",
            format!(
                "{}|{}|{}|{}|{}|{}",
                e.damage_type,
                fb(e.amount),
                fb(e.radius),
                db(e.time),
                vb(e.position),
                e.launcher.map(|x| x.id as i64).unwrap_or(-1)
            ),
        );
        if let Some(mut blasts) = self.blasts.take() {
            blasts.resolve(e, self);
            self.blasts = Some(blasts);
        } else {
            self.secondary.push_back(e);
        }
    }
    fn prepare_warp_bomb(&mut self, id: u64, _warp: u64, time: f64) {
        self.warp_times.insert(id, time + self.warp_delay);
    }
    fn warp_bomb(&mut self, id: u64, warp: u64, _time: f64) {
        self.emit(
            "warp-bomb",
            format!("{warp}|{id}|{}", db(self.warp_times[&id])),
        );
    }
    fn retire_dead(&mut self, id: u64) {
        if self.target(id).is_some_and(|t| t.dead) && self.members.remove(&id) {
            self.emit("terminate", id.to_string());
        }
    }
    fn reveal_probe(&mut self, probe: u64, owner: Option<i16>) -> bool {
        let mut sides: Vec<_> = (0..3)
            .map(|side| ProbeVision {
                side,
                known: *self.seen.get(&(probe, side)).unwrap_or(&false),
                scanner: self.ships.iter().any(|s| {
                    s.target.side == Some(side)
                        && s.target.present
                        && self.members.contains(&s.target.id)
                }),
                friendly: Site::allied(self, owner, Some(side)),
                retained: false,
            })
            .collect();
        let all = reveal_on_firing(&mut sides, false);
        for side in sides {
            self.seen.insert((probe, side.side), side.known);
        }
        all
    }
}
impl DamageSite for World {
    fn dealer(&self, id: u64) -> Option<Dealer> {
        Site::dealer(self, id)
    }
    fn allied(&self, a: Option<i16>, b: Option<i16>) -> bool {
        Site::allied(self, a, b)
    }
    fn damaged(&mut self, e: DamageEvent, _: &mut Health, _: &mut f32) {
        self.emit(
            "damaged",
            format!(
                "{}|{}|{}|{}|{}|{}|{}|{}",
                e.victim.id,
                e.hit.launcher.map(|x| x.id as i64).unwrap_or(-1),
                e.hit.damage_type,
                fb(e.hit.amount),
                fb(e.leakage),
                db(e.hit.time),
                vb(e.hit.position1),
                vb(e.hit.position2)
            ),
        );
    }
    fn killed(&mut self, e: DamageEvent, credit: Option<Dealer>, _: &mut Health, _: &mut f32) {
        self.emit(
            "killed",
            format!(
                "{}|{}|{}|{}|{}|{}",
                e.victim.id,
                credit.map(|x| x.id as i64).unwrap_or(-1),
                fb(e.hit.amount),
                db(e.hit.time),
                vb(e.hit.position1),
                vb(e.hit.position2)
            ),
        );
    }
}
pub fn run(root: &Value) -> String {
    let mut world = World::new(root);
    for (tick, c) in root["steps"].as_array().unwrap().iter().enumerate() {
        world.tick = tick;
        world.apply(c);
        world.dump();
    }
    world.out
}

impl CombatSite for World {
    fn dealer(&self, id: u64) -> Option<Dealer> {
        Site::dealer(self, id)
    }
    fn live(&self, id: u64) -> bool {
        self.target(id).is_some_and(|t| t.present && !t.dead)
    }
    fn projectile_live(&self, id: u64) -> bool {
        self.members.contains(&id)
    }
    fn receive(&mut self, id: u64, hit: Hit) -> DamageResult {
        self.damage(id, hit)
    }
    fn victim_damaged(&mut self, a: u64, b: u64, amount: f32) {
        Site::victim_damaged(self, a, b, amount);
    }
    fn terminate_projectile(&mut self, p: Projectile) {
        if self.members.remove(&p.id) {
            self.emit("terminate", p.id.to_string());
        }
    }
    fn terminate_target(&mut self, id: u64) {
        Site::retire_dead(self, id);
    }
    fn explosion(&mut self, e: Explosion) {
        Site::explosion(self, e);
    }
}
impl ExplosionSite for World {
    fn snapshot(&mut self, targets: &mut Vec<ExplosionTarget>, mines: &mut Vec<ExplosionTarget>) {
        for id in self
            .ships
            .iter()
            .map(|s| s.target.id)
            .chain(self.order.iter().copied())
        {
            let Some(t) = self.target(id) else {
                continue;
            };
            if !t.present {
                continue;
            }
            let row = ExplosionTarget {
                id,
                position: t.position,
                velocity: t.velocity,
                state_time: self.state_time(id),
                radius: t.radius,
            };
            if t.kind == TargetKind::Mine {
                mines.push(row);
            } else if matches!(
                t.kind,
                TargetKind::Ship | TargetKind::Missile | TargetKind::Probe
            ) {
                targets.push(row);
            }
        }
    }
    fn live(&self, id: u64) -> bool {
        self.target(id).is_some_and(|t| t.present && !t.dead)
    }
    fn current(&self, old: ExplosionTarget) -> ExplosionTarget {
        let t = self.target(old.id).unwrap();
        ExplosionTarget {
            position: t.position,
            velocity: t.velocity,
            state_time: self.state_time(t.id),
            radius: if t.kind == TargetKind::Mine {
                match self.body(t.id) {
                    Body::Mine(m) => m.kind.mine_radius,
                    _ => unreachable!(),
                }
            } else {
                t.radius
            },
            ..old
        }
    }
    fn damage(&mut self, id: u64, hit: Hit, secondary: &mut VecDeque<Explosion>) {
        self.damage(id, hit);
        secondary.append(&mut self.secondary);
        if self
            .ships
            .iter()
            .any(|s| s.target.id == id && s.health.fraction <= 0.0)
        {
            self.members.remove(&id);
        }
    }
    fn reduce_mine(&mut self, id: u64, amount: f32) {
        let i = self.body_index(id);
        if let Body::Mine(mut m) = self.bodies[i] {
            m.reduce_strength(amount, self);
            self.bodies[i] = Body::Mine(m);
        }
    }
}
impl World {
    fn state_time(&self, id: u64) -> f64 {
        if let Some(s) = self.ships.iter().find(|s| s.target.id == id) {
            s.last_update
        } else {
            match self.body(id) {
                Body::Missile(x) => x.last_update,
                Body::Mine(x) => x.last_update,
                Body::Probe(x) => x.last_update,
                Body::Chaff(x) => x.last_update,
            }
        }
    }
}
