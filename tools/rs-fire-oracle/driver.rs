#![allow(dead_code)]
use allegiance_server::{
    collision::broadphase::{Body, Formation, Kind, Pass},
    data::{
        core_parts::{Hull, Part, PartTail},
        net_random::NetRandom,
        records,
    },
    sim::{
        equipment,
        fire::*,
        motion::{self, Orientation, Vector},
        stages::{self, Event, Mission, Model, ShipMotion},
    },
};
use serde_json::Value;
use std::{cell::RefCell, collections::VecDeque, fmt::Write, rc::Rc};
fn f(v: &Value) -> f32 {
    f32::from_bits(v.as_u64().unwrap() as u32)
}
fn d(v: &Value) -> f64 {
    f64::from_bits(u64::from_str_radix(v.as_str().unwrap(), 16).unwrap())
}
fn vec(v: &Value) -> Vector {
    Vector(std::array::from_fn(|i| f(&v[i])))
}
fn hex(v: &Value) -> Vec<u8> {
    let s = v.as_str().unwrap();
    (0..s.len())
        .step_by(2)
        .map(|i| u8::from_str_radix(&s[i..i + 2], 16).unwrap())
        .collect()
}
fn fb(v: f32) -> String {
    format!("{:08x}", v.to_bits())
}
fn db(v: f64) -> String {
    format!("{:016x}", v.to_bits())
}
fn vb(v: Vector) -> String {
    v.0.map(fb).join("|")
}
fn ob(o: Orientation) -> String {
    o.0.map(|v| vb(Vector(v))).join("|")
}
#[derive(Default)]
struct Trace {
    tick: usize,
    out: String,
    enabled: bool,
}
type Output = Rc<RefCell<Trace>>;
fn emit(t: &Output, kind: &str, cells: String) {
    let mut t = t.borrow_mut();
    if t.enabled {
        let tick = t.tick;
        writeln!(t.out, "{tick}|{kind}|{cells}").unwrap();
    }
}
struct Random {
    rng: NetRandom,
    draws: u64,
    trace: Output,
}
impl SpreadRandom for Random {
    fn next_double(&mut self) -> f64 {
        let v = self.rng.next_double();
        self.draws += 1;
        emit(&self.trace, "draw", format!("{}|{}", self.draws, db(v)));
        v
    }
}
struct Shots<'a> {
    fire: &'a mut FireSystem,
    launcher: u64,
    next: &'a mut u64,
    trace: Output,
}
impl ShotSink for Shots<'_> {
    fn spawn(&mut self, s: Shot) {
        let id = *self.next;
        *self.next += 1;
        let p = Projectile::from_shot(id, Some(self.launcher), s);
        emit(
            &self.trace,
            "shot",
            format!(
                "{id}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}",
                self.launcher,
                s.part_id,
                s.mount,
                db(s.scheduled),
                db(p.born),
                vb(p.position),
                vb(p.velocity),
                vb(p.forward),
                fb(p.initial_lifespan),
                db(p.expires)
            ),
        );
        self.fire.insert(p);
    }
}
struct Actor {
    id: u64,
    side: Option<i16>,
    mission: u64,
    player: bool,
    eq: equipment::Ship,
    health: Option<Health>,
    position: Vector,
    member: bool,
    mounts: Vec<Mount>,
    weapon_scratch: WeaponScratch,
    stages: Mission,
    handle: allegiance_server::world::arena::Handle,
    track_created: bool,
    experience: f32,
    repair: f32,
    revive: bool,
    remove_on_kill: Option<usize>,
}
pub struct World {
    contacts: bool,
    contact_engine: Option<allegiance_server::collision::contacts::Contacts<'static>>,
    contact_bodies: Vec<allegiance_server::collision::contacts::Body<'static>>,
    actors: Vec<Actor>,
    allies: Vec<(i16, i16)>,
    fire: Option<FireSystem>,
    blasts: Option<BlastQueue>,
    trace: Output,
    random: Random,
    next: u64,
    station: StationHealth,
    asteroid: AsteroidHealth,
    bounds: [f32; 3],
    matrix: [[f32; 20]; 20],
    guns: f32,
    side_kills: [u32; 3],
    crowding: f32,
    down: f32,
    clock: DamageClock,
    friendly_fire: bool,
    formation: Formation<'static>,
    bodies: Vec<Body<'static>>,
}
impl World {
    pub fn new(script: &Value) -> Self {
        let trace = Rc::new(RefCell::new(Trace {
            enabled: true,
            ..Trace::default()
        }));
        let constants = hex(&script["constants"]);
        let read = |off: usize| f32::from_le_bytes(constants[off..off + 4].try_into().unwrap());
        let ga: [f32; 25] = std::array::from_fn(|i| f(&script["ga"][i]));
        let pts: Vec<_> = script["projectiles"]
            .as_array()
            .unwrap()
            .iter()
            .map(|p| records::Projectile::decode(&hex(p)).unwrap())
            .collect();
        let mut actors = Vec::new();
        for s in script["ships"].as_array().unwrap() {
            let hull = Hull::decode(&hex(&s["hull"])).unwrap();
            let stats = motion::HullStats::from_hull(&hull, [1.0; 4]);
            let mut eq = equipment::Ship::new(
                hull,
                equipment::Env {
                    mount_rate: read(40),
                    reload_debounce: 0.5 / read(40) as f64,
                    ga: [ga[1], ga[9], ga[10], ga[13]],
                },
                1000.0,
            );
            eq.inputs.controls = motion::Controls {
                axes: [0.0; 3],
                throttle: -1.0,
            };
            let pose = &s["pose"];
            let position = Vector(std::array::from_fn(|i| f(&pose[i])));
            eq.kinematics.velocity = Vector(std::array::from_fn(|i| f(&pose[3 + i])));
            eq.kinematics.orientation = Orientation(std::array::from_fn(|i| {
                std::array::from_fn(|j| f(&pose[6 + i * 3 + j]))
            }));
            eq.kinematics.turn_rates = std::array::from_fn(|i| f(&pose[15 + i]));
            let mut mounts = Vec::new();
            let mut shield = None;
            for p in s["parts"].as_array().unwrap() {
                let part = Part::decode(&hex(&p["part"])).unwrap();
                let mount = p["mount"].as_i64().unwrap() as u8;
                eq.mount_part(
                    &part,
                    p["amount"].as_i64().unwrap() as i32,
                    mount,
                    p["fraction"].as_i64().unwrap() as i32,
                );
                if let PartTail::Weapon(w) = &part.type_ {
                    let pt = pts
                        .iter()
                        .find(|pt| pt.projectile_type_id == w.projectile_type_id)
                        .unwrap();
                    mounts.push(Mount {
                        mount,
                        projectile: pt.into(),
                        dispersion: w.dispersion.value(),
                        muzzle: vec(&s["muzzles"][mount as usize]),
                        carrier_position: position,
                        gunner: None,
                        gunner_firing: false,
                        target: None,
                        speed_ammo: ga[14],
                        lifespan_energy: ga[15],
                    });
                }
                if let PartTail::Shield(st) = &part.type_
                    && p["fraction"].as_i64().unwrap() >= 240
                {
                    shield = Some(Shield {
                        max_strength: st.max_strength.value() * ga[9],
                        defense: st.defense_type,
                    });
                }
            }
            eq.shield_fraction = f(&s["shield"]);
            if !s["energy"].is_null() {
                eq.energy = f(&s["energy"]);
            }
            if let Some(ammo) = s["ammo"].as_i64() {
                eq.set_ammo(ammo as i32);
            }
            let id = s["id"].as_u64().unwrap();
            let health = Health {
                fraction: f(&s["fraction"]),
                max_hp: eq.hull.hit_points.value() * ga[8],
                defense: eq.hull.defense_type,
                shield,
                threat_to_station: eq.hull.habm_capabilities.0 & 0x200 != 0,
                track: DamageTrack::new(1000.0, 32),
            };
            let mut stages = Mission::new(1000.0, 1);
            stages.sectors.push(stages::Sector::new(0, 1000.0, 4));
            let mut model = Model::new(id as i16, 1000.0);
            model.position = position;
            model.ship = Some(ShipMotion {
                inputs: eq.inputs_with(stats),
                kinematics: eq.kinematics,
                afterburner: eq.afterburner,
                fuel: eq.fuel,
            });
            let handle = stages.insert(model, 0);
            actors.push(Actor {
                id,
                side: s["side"].as_i64().map(|v| v as i16),
                mission: 1,
                player: s["player"].as_bool().unwrap_or(true),
                eq,
                health: Some(health),
                position,
                member: true,
                mounts,
                weapon_scratch: WeaponScratch::new(8),
                stages,
                handle,
                track_created: false,
                experience: if s["experience"].is_null() {
                    0.0
                } else {
                    f(&s["experience"])
                },
                repair: 0.0,
                revive: s["revive"].as_bool().unwrap_or(false),
                remove_on_kill: s["removeOnKill"].as_u64().map(|v| v as usize),
            });
        }
        Self {
            contacts: script["contacts"].as_bool().unwrap_or(false),
            contact_engine: Some(Default::default()),
            contact_bodies: Vec::with_capacity(16),
            actors,
            allies: script["allies"].as_array().map_or(Vec::new(), |v| {
                v.iter()
                    .map(|p| (p[0].as_i64().unwrap() as i16, p[1].as_i64().unwrap() as i16))
                    .collect()
            }),
            fire: Some(FireSystem::new(4096, 65536)),
            blasts: Some(BlastQueue::new(32)),
            trace: trace.clone(),
            random: Random {
                rng: NetRandom::new(script["seed"].as_i64().unwrap() as i32),
                draws: 0,
                trace,
            },
            next: 10000,
            station: StationHealth {
                armor: 1.0,
                shield: 1.0,
                max_armor: 100.0,
                max_shield: 80.0,
                armor_defense: 1,
                shield_defense: 3,
                pedestal: false,
                destruction_recorded: false,
            },
            asteroid: AsteroidHealth {
                fraction: 1.0,
                max_hp: 100.0,
            },
            bounds: [read(0), read(4), read(8)],
            matrix: std::array::from_fn(|i| std::array::from_fn(|j| read(160 + (i * 20 + j) * 4))),
            guns: ga[21],
            side_kills: [0; 3],
            crowding: if script["crowding"].is_null() {
                0.0
            } else {
                f(&script["crowding"])
            },
            down: read(20),
            clock: DamageClock::new(1000.0),
            friendly_fire: script["friendlyFire"].as_bool().unwrap_or(false),
            formation: Formation::new(8192),
            bodies: Vec::with_capacity(8192),
        }
    }
    fn index(&self, id: u64) -> usize {
        self.actors.iter().position(|a| a.id == id).unwrap()
    }
    fn dealer_at(&self, index: usize) -> Dealer {
        let a = &self.actors[index];
        Dealer {
            id: a.id,
            side: a.side,
            mission: a.mission,
            kind: DealerKind::Ship,
            player: a.player,
            experience: experience_multiplier(a.experience),
        }
    }
    fn target(&self, index: usize) -> Victim {
        let a = &self.actors[index];
        Victim {
            id: a.id,
            side: a.side,
            mission: 1,
        }
    }
    fn receive_hit(&mut self, index: usize, hit: Hit) -> DamageResult {
        let victim = self.target(index);
        let matrix = self.matrix;
        let rules = DamageRules {
            matrix: Some(&matrix),
            shield_down: self.down,
            friendly_fire: self.friendly_fire,
            clock: Some(self.clock),
        };
        let mut health = self.actors[index].health.take().unwrap();
        let mut shield = self.actors[index].eq.shield_fraction;
        let suppressed = hit.amount >= 0.0
            && !self.friendly_fire
            && hit.launcher.is_some_and(|d| {
                (victim.side.is_some() && victim.side == d.side)
                    || DamageSite::allied(self, victim.side, d.side)
            });
        if !suppressed
            && hit
                .launcher
                .is_some_and(|d| d.kind == DealerKind::Ship && d.mission == victim.mission)
            && !matches!(
                (hit.amount * hit.launcher.unwrap().experience).partial_cmp(&0.0),
                Some(std::cmp::Ordering::Less)
            )
        {
            self.actors[index].track_created = true;
        }
        let result = health.receive(&mut shield, victim, hit, rules, self);
        self.actors[index].eq.shield_fraction = shield;
        // Core instrumentation sees the experience-scaled amount unless the
        // early friendly guard returned before the experience multiplication.
        emit(
            &self.trace,
            "receive",
            format!(
                "{}|{}|{}|{}|{}|{}|{}|{}",
                victim.id,
                hit.damage_type,
                fb(
                    if hit.amount >= 0.0
                        && !self.friendly_fire
                        && hit
                            .launcher
                            .is_some_and(|d| (victim.side.is_some() && d.side == victim.side)
                                || DamageSite::allied(self, victim.side, d.side))
                    {
                        hit.amount
                    } else {
                        hit.amount * hit.launcher.map_or(1.0, |d| d.experience)
                    }
                ),
                db(hit.time),
                hit.launcher.map_or(-1, |d| d.id as i64),
                result as u8,
                fb(health.fraction),
                fb(shield)
            ),
        );
        self.actors[index].health = Some(health);
        result
    }
    fn fire(&mut self, index: usize, now: f64) {
        let a = &mut self.actors[index];
        for m in &mut a.mounts {
            m.carrier_position = a.position;
        }
        let mut sink = Shots {
            fire: self.fire.as_mut().unwrap(),
            launcher: a.id,
            next: &mut self.next,
            trace: self.trace.clone(),
        };
        // Direct Weapon.Update cases use mount-list order, just like C# driver.
        for i in 0..a.eq.parts.len() {
            if a.eq.parts[i].weapon.is_some() {
                let m = *a
                    .mounts
                    .iter()
                    .find(|m| m.mount == a.eq.parts[i].mount_id)
                    .unwrap();
                update_weapon(&mut a.eq, i, m, now, &mut self.random, &mut sink);
            }
        }
    }
    fn tick_actor(&mut self, index: usize, now: f64) {
        let a = &mut self.actors[index];
        if !a.member {
            return;
        }
        a.health.as_mut().unwrap().track.synchronize(self.clock);
        {
            let m = a.stages.model_mut(a.handle).unwrap();
            m.position = a.position;
            let sm = m.ship.as_mut().unwrap();
            sm.kinematics = a.eq.kinematics;
            sm.inputs =
                a.eq.inputs_with(motion::HullStats::from_hull(&a.eq.hull, [1.0; 4]));
            sm.afterburner = a.eq.afterburner;
            sm.fuel = a.eq.fuel;
        }
        let handle = a.handle;
        let trace = self.trace.clone();
        let fire = self.fire.as_mut().unwrap();
        let random = &mut self.random;
        let next = &mut self.next;
        let eq = &mut a.eq;
        let mounts = &mut a.mounts;
        let scratch = &mut a.weapon_scratch;
        let launcher = a.id;
        let mut hook = |mission: &mut Mission, event: Event| match event.stage {
            "energy" => {
                eq.kinematics = mission
                    .model(handle)
                    .unwrap()
                    .ship
                    .as_ref()
                    .unwrap()
                    .kinematics;
                eq.recharge_energy(event.delta as f32);
            }
            "mounts" => eq.advance_flight_mounts(event.delta as f32),
            "cloak" => eq.update_cloak(event.delta as f32),
            "weapons" => {
                for m in mounts.iter_mut() {
                    m.carrier_position = mission.model(handle).unwrap().position;
                }
                let mut sink = Shots {
                    fire,
                    launcher,
                    next,
                    trace: trace.clone(),
                };
                scratch.update(eq, mounts, event.time, random, &mut sink);
            }
            "shield" => eq.update_shield(event.delta as f32),
            "afterburner" => eq.update_afterburner(event.delta as f32, true),
            _ => {}
        };
        a.stages.update_sector(0, now, &mut hook);
        a.position = a.stages.model(handle).unwrap().position;
        a.eq.kinematics = a
            .stages
            .model(handle)
            .unwrap()
            .ship
            .as_ref()
            .unwrap()
            .kinematics;
        a.eq.last_update = now;
    }
    fn collide(&mut self, now: f64, dt: f32) {
        self.bodies.clear();
        for a in &self.actors {
            if a.member {
                let mut b = Body::new(
                    a.id,
                    Kind::Ship,
                    a.position,
                    a.eq.kinematics.velocity,
                    a.eq.hull.length.value(),
                );
                b.orientation = a.eq.kinematics.orientation;
                self.bodies.push(b);
            }
        }
        let mut fire = self.fire.take().unwrap();
        for p in fire.projectiles() {
            self.bodies.push(Body::new(
                p.id,
                Kind::Projectile,
                p.position,
                p.velocity,
                p.projectile_type.radius,
            ));
        }
        self.formation
            .build(Pass::Combat, &self.bodies, &[], &[], 0.0);
        self.formation.set_step(Pass::Combat, dt);
        let formation = std::mem::replace(&mut self.formation, Formation::new(0));
        fire.detect_and_resolve(&formation.colliders, &[], dt, now, self)
            .unwrap();
        self.formation = formation;
        self.fire = Some(fire);
    }
    fn update_rounds(&mut self, now: f64) {
        let mut fire = self.fire.take().unwrap();
        fire.update(now, false, self);
        self.fire = Some(fire);
    }
    fn resolve_contacts(&mut self, start: f64, now: f64) {
        use allegiance_server::collision::{
            broadphase::{Collider, Filter},
            contacts::{self, KindOfEvent},
        };
        self.contact_bodies.clear();
        for a in &self.actors {
            if a.member && a.health.as_ref().unwrap().fraction > 0.0 && a.mission != 0 {
                let mut c = Collider::new(
                    a.id,
                    Kind::Ship,
                    a.position,
                    a.eq.kinematics.velocity,
                    None,
                    a.eq.hull.length.value() * 0.5,
                    false,
                );
                c.orientation = a.eq.kinematics.orientation;
                c.ordinal = self.contact_bodies.len();
                let mut b = contacts::Body::new(c);
                b.mass = a.eq.mass();
                b.side = a.side;
                b.hp = Self::collision_hp(a);
                b.lifepod = a.eq.hull.habm_capabilities.0 & 4 != 0;
                self.contact_bodies.push(b);
            }
        }
        struct Bridge<'a> {
            world: &'a mut World,
            next_a: bool,
        }
        impl contacts::Sink for Bridge<'_> {
            fn before(&mut self, _: contacts::Entry, _: f64, bodies: &mut [contacts::Body<'_>]) {
                for b in bodies {
                    let a = &self.world.actors[self.world.index(b.collider.object)];
                    b.live = a.member && a.health.as_ref().unwrap().fraction > 0.0;
                    b.hp = World::collision_hp(a);
                }
                self.next_a = true;
            }
            fn event(&mut self, e: contacts::Event) {
                match e.kind {
                    KindOfEvent::Collision => emit(
                        &self.world.trace,
                        "bodycontact",
                        format!(
                            "{}|{}|{}|{}|{}",
                            e.a,
                            e.b,
                            vb(e.position_a),
                            fb(e.amount_a),
                            fb(e.amount_b)
                        ),
                    ),
                    KindOfEvent::Resolved => {
                        emit(
                            &self.world.trace,
                            "bodyresolved",
                            format!("{}|{}|{}|{}", e.a, e.b, vb(e.position_a), vb(e.velocity_a)),
                        );
                        emit(
                            &self.world.trace,
                            "bodyresolved",
                            format!("{}|{}|{}|{}", e.b, e.a, vb(e.position_b), vb(e.velocity_b)),
                        );
                        for (id, p, v) in [
                            (e.a, e.position_a, e.velocity_a),
                            (e.b, e.position_b, e.velocity_b),
                        ] {
                            let i = self.world.index(id);
                            self.world.actors[i].position = p;
                            self.world.actors[i].eq.kinematics.velocity = v;
                        }
                    }
                    _ => {}
                }
            }
            fn damage(&mut self, e: contacts::Event, bodies: &mut [contacts::Body<'_>]) -> bool {
                let first = if e.amount_a != 0.0 {
                    true
                } else if e.amount_b != 0.0 {
                    false
                } else {
                    self.next_a
                };
                self.next_a = false;
                let (target, source, amount, p1, p2) = if first {
                    (e.a, e.b, e.amount_a, e.position_a, e.position_b)
                } else {
                    (e.b, e.a, e.amount_b, e.position_b, e.position_a)
                };
                let i = self.world.index(target);
                let launcher = self.world.dealer_at(self.world.index(source));
                let result = self.world.receive_hit(
                    i,
                    Hit {
                        damage_type: COLLISION_DAMAGE,
                        amount,
                        time: e.time,
                        position1: p1,
                        position2: p2,
                        launcher: Some(launcher),
                    },
                );
                if result == DamageResult::Killed
                    && self.world.actors[i].health.as_ref().unwrap().fraction <= 0.0
                {
                    CombatSite::terminate_target(self.world, target);
                    for b in bodies {
                        if b.collider.object == target {
                            b.live = false;
                        }
                    }
                }
                result == DamageResult::Killed
            }
        }
        let mut engine = self.contact_engine.take().unwrap();
        let mut bodies = std::mem::take(&mut self.contact_bodies);
        let mut random = std::mem::replace(
            &mut self.random,
            Random {
                rng: NetRandom::new(0),
                draws: 0,
                trace: self.trace.clone(),
            },
        );
        engine.resolve_legacy_pass(
            &mut bodies,
            &[],
            start,
            now,
            Filter::All,
            &mut || random.next_double(),
            &mut Bridge {
                world: self,
                next_a: true,
            },
        );
        self.random = random;
        for b in &bodies {
            let i = self.index(b.collider.object);
            if b.live {
                self.actors[i].position = b.collider.position;
                self.actors[i].eq.kinematics.velocity = b.collider.velocity;
            }
        }
        self.contact_bodies = bodies;
        self.contact_engine = Some(engine);
    }
    fn collision_hp(a: &Actor) -> f32 {
        let h = a.health.as_ref().unwrap();
        let mut hp = h.fraction * h.max_hp;
        if let Some(s) =
            a.eq.parts
                .iter()
                .find(|p| p.equipment == allegiance_server::data::core_parts::Equipment::Shield)
                .and_then(|p| p.shield_type)
        {
            hp += a.eq.shield_fraction * (s.max_strength * a.eq.env.ga[1]);
        }
        hp
    }
    pub fn apply(&mut self, c: &Value) {
        let now = if c["now"].is_null() {
            1000.0
        } else {
            d(&c["now"])
        };
        let index = c["ship"].as_u64().unwrap_or(0) as usize;
        match c["mode"].as_str().unwrap() {
            "gunner" => {
                let j = c["gunner"].as_u64().unwrap() as usize;
                let orientation = self.actors[j].eq.kinematics.orientation;
                self.actors[j].eq.state_m = c["state"].as_i64().unwrap() as i32;
                let aim = c["target"].as_u64().map(|i| {
                    let t = &self.actors[i as usize];
                    AimTarget {
                        position: t.position,
                        velocity: t.eq.kinematics.velocity,
                    }
                });
                for m in &mut self.actors[index].mounts {
                    m.gunner = Some(orientation);
                    m.gunner_firing = c["state"].as_i64().unwrap() as i32 & 49152 != 0;
                    m.target = aim;
                }
            }
            "fire" => {
                self.actors[index].eq.state_m = c["state"].as_i64().unwrap() as i32;
                if let Some(i) = c["target"].as_u64() {
                    let t = &self.actors[i as usize];
                    let target = AimTarget {
                        position: t.position,
                        velocity: t.eq.kinematics.velocity,
                    };
                    for m in &mut self.actors[index].mounts {
                        m.target = Some(target);
                    }
                }
                self.fire(index, now);
            }
            "tick" => {
                self.clock.update(now);
                for control in c["controls"].as_array().unwrap() {
                    let a = &mut self.actors[control["ship"].as_u64().unwrap() as usize];
                    a.eq.state_m = control["state"].as_i64().unwrap() as i32;
                    a.eq.inputs.controls = motion::Controls {
                        axes: std::array::from_fn(|i| f(&control["values"][i])),
                        throttle: f(&control["values"][3]),
                    };
                }
                for i in 0..self.actors.len() {
                    self.tick_actor(i, now);
                    if self.crowding > 0.0
                        && self.actors[i].member
                        && self.actors[i].health.as_ref().unwrap().fraction > 0.0
                    {
                        let a = &self.actors[i];
                        let h = a.health.as_ref().unwrap();
                        let installed =
                            a.eq.parts
                                .iter()
                                .find(|p| {
                                    p.equipment
                                        == allegiance_server::data::core_parts::Equipment::Shield
                                        && p.mount_id == 0
                                })
                                .and_then(|p| p.shield_type)
                                .map(|s| s.max_strength * a.eq.env.ga[1]);
                        let hit = crowding_hit(self.crowding, h.max_hp, installed, now, a.position);
                        self.receive_hit(i, hit);
                    }
                }
                self.update_rounds(now);
                self.collide(now, (now - d(&c["previous"])) as f32);
                if self.contacts {
                    self.resolve_contacts(d(&c["previous"]), now);
                }
            }
            "flight" => self.update_rounds(now),
            "collide" => self.collide(now, f(&c["dt"])),
            "hit" => {
                let launcher = c["launcher"].as_u64().map(|i| self.dealer_at(i as usize));
                let a = &self.actors[index];
                let hit = Hit {
                    damage_type: c["type"].as_u64().unwrap() as u8,
                    amount: f(&c["amount"]),
                    time: now,
                    position1: a.position,
                    position2: Vector::ZERO,
                    launcher,
                };
                self.receive_hit(index, hit);
            }
            "blast" => {
                let launcher = c["launcher"].as_u64().map(|i| self.dealer_at(i as usize));
                CombatSite::explosion(
                    self,
                    Explosion {
                        damage_type: c["type"].as_u64().unwrap() as u8,
                        amount: f(&c["amount"]),
                        radius: f(&c["radius"]),
                        time: now,
                        position: vec(&c["position"]),
                        launcher,
                        source_part: -1,
                    },
                );
            }
            "station" => {
                let rules = DamageRules {
                    matrix: Some(&self.matrix),
                    shield_down: self.down,
                    friendly_fire: self.friendly_fire,
                    clock: None,
                };
                let hit = Hit {
                    damage_type: c["type"].as_u64().unwrap() as u8,
                    amount: f(&c["amount"]),
                    time: now,
                    position1: Vector::ZERO,
                    position2: Vector::ZERO,
                    launcher: Some(self.dealer_at(1)),
                };
                struct Sink(Output);
                impl StationDamageSite for Sink {
                    fn damaged(&mut self, _: &mut StationHealth, e: DamageEvent) {
                        emit(
                            &self.0,
                            "station-damage",
                            format!("{}|{}", e.hit.damage_type, fb(e.hit.amount)),
                        );
                    }
                }
                let result = self.station.receive(
                    Victim {
                        id: 500,
                        mission: 1,
                        side: Some(0),
                    },
                    hit,
                    rules,
                    &mut Sink(self.trace.clone()),
                );
                emit(
                    &self.trace,
                    "static",
                    format!(
                        "station|{}|{}|{}|{}",
                        result as u8,
                        fb(self.station.armor),
                        fb(self.station.shield),
                        u8::from(self.station.destruction_recorded)
                    ),
                );
            }
            "asteroid" => {
                let rules = DamageRules {
                    matrix: Some(&self.matrix),
                    shield_down: self.down,
                    friendly_fire: self.friendly_fire,
                    clock: None,
                };
                let hit = Hit {
                    damage_type: c["type"].as_u64().unwrap() as u8,
                    amount: f(&c["amount"]),
                    time: now,
                    position1: Vector::ZERO,
                    position2: Vector::ZERO,
                    launcher: Some(self.dealer_at(1)),
                };
                let result = self.asteroid.receive(hit, rules);
                emit(
                    &self.trace,
                    "static",
                    format!("asteroid|{}|{}", result as u8, fb(self.asteroid.fraction)),
                );
            }
            "bounds" => {
                let victim = self.target(index);
                let mut health = self.actors[index].health.take().unwrap();
                let mut shield = self.actors[index].eq.shield_fraction;
                let p = self.actors[index].position;
                out_of_bounds(
                    &mut health,
                    &mut shield,
                    victim,
                    p,
                    now,
                    f(&c["dt"]),
                    self.bounds[0],
                    self.bounds[1],
                    self.bounds[2],
                    self,
                );
                self.actors[index].health = Some(health);
                self.actors[index].eq.shield_fraction = shield;
            }
            "clock" => {
                self.clock.update(now);
                for a in &mut self.actors {
                    a.health.as_mut().unwrap().track.synchronize(self.clock);
                }
            }
            "set" => {
                let a = &mut self.actors[index];
                if !c["position"].is_null() {
                    a.position = vec(&c["position"]);
                }
                if !c["velocity"].is_null() {
                    a.eq.kinematics.velocity = vec(&c["velocity"]);
                }
                if !c["shield"].is_null() {
                    a.eq.shield_fraction = f(&c["shield"]);
                }
                if !c["fraction"].is_null() {
                    a.health.as_mut().unwrap().fraction = f(&c["fraction"]);
                }
                if !c["energy"].is_null() {
                    a.eq.energy = f(&c["energy"]);
                }
                if let Some(n) = c["ammo"].as_i64() {
                    a.eq.set_ammo(n as i32);
                }
                if !c["lastUpdate"].is_null() {
                    a.eq.last_update = d(&c["lastUpdate"]);
                    a.stages.model_mut(a.handle).unwrap().last_update = a.eq.last_update;
                }
            }
            "missionLeave" => self.actors[index].mission = 0,
            "remove" => self.actors[index].member = false,
            mode => panic!("mode {mode}"),
        }
    }
    pub fn dump(&mut self) {
        emit(&self.trace, "rng", self.random.draws.to_string());
        emit(
            &self.trace,
            "clock",
            format!("{}|{}", self.clock.generation, db(self.clock.next)),
        );
        for a in &mut self.actors {
            let h = a.health.as_mut().unwrap();
            h.track.synchronize(self.clock);
            emit(
                &self.trace,
                "ship",
                format!(
                    "{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}",
                    a.id,
                    fb(h.fraction),
                    fb(a.eq.shield_fraction),
                    fb(a.eq.energy),
                    a.eq.ammo as u16,
                    fb(a.eq.fuel),
                    fb(a.eq.cloaking),
                    fb(a.experience),
                    fb(a.repair),
                    vb(a.position),
                    vb(a.eq.kinematics.velocity),
                    ob(a.eq.kinematics.orientation),
                    db(a.eq.last_update),
                    db(a.eq.time_reload_ammo),
                    db(a.eq.time_reload_fuel),
                    u8::from(h.fraction <= 0.0),
                    u8::from(a.member)
                ),
            );
            for p in &a.eq.parts {
                emit(
                    &self.trace,
                    "part",
                    format!(
                        "{}|{}|{}|{}|{}|{}",
                        a.id,
                        p.part_id,
                        p.mount_id,
                        fb(p.mounted_fraction),
                        p.amount,
                        db(p.time_loaded)
                    ),
                );
                if let Some(w) = p.weapon {
                    emit(
                        &self.trace,
                        "weapon",
                        format!(
                            "{}|{}|{}|{}|{}|{}",
                            a.id,
                            p.mount_id,
                            u8::from(w.active),
                            u8::from(w.firing_shot),
                            u8::from(w.firing_burst),
                            db(w.next_fire)
                        ),
                    );
                }
            }
            for (slot, cargo) in a.eq.cargo.iter().enumerate() {
                emit(
                    &self.trace,
                    "cargo",
                    format!(
                        "{}|{}|{}",
                        a.id,
                        slot,
                        cargo
                            .as_ref()
                            .map_or("----".to_owned(), |p| format!("{:04x}", p.amount as u16))
                    ),
                );
            }
            if a.track_created {
                emit(
                    &self.trace,
                    "track",
                    format!("{}|{}|{}", a.id, h.track.slot, h.track.generation),
                );
            }
            for b in h.track.buckets() {
                emit(
                    &self.trace,
                    "bucket",
                    format!(
                        "{}|{}|{}|{}",
                        a.id,
                        b.dealer,
                        fb(b.total),
                        b.slots.map(fb).join("|")
                    ),
                );
            }
        }
        for p in self.fire.as_ref().unwrap().projectiles() {
            emit(
                &self.trace,
                "projectile",
                format!(
                    "{}|{}|{}|{}|{}|{}|{}|{}",
                    p.id,
                    p.launcher.map_or(-1, |i| i as i64),
                    vb(p.position),
                    vb(p.velocity),
                    vb(p.forward),
                    db(p.last_update),
                    db(p.expires),
                    fb(p.initial_lifespan)
                ),
            );
        }
    }
}
impl DamageSite for World {
    fn allied(&self, a: Option<i16>, b: Option<i16>) -> bool {
        if let (Some(a), Some(b)) = (a, b) {
            self.allies.contains(&(a, b)) || self.allies.contains(&(b, a))
        } else {
            false
        }
    }
    fn repaired(&mut self, d: Dealer, amount: f32) {
        let i = self.index(d.id);
        self.actors[i].repair += amount;
    }
    fn dealer(&self, id: u64) -> Option<Dealer> {
        self.actors
            .iter()
            .position(|a| a.id == id)
            .map(|i| self.dealer_at(i))
    }
    fn incoming(&mut self, e: DamageEvent) {
        emit(
            &self.trace,
            "incoming",
            format!("{}|{}", e.victim.id, fb(e.hit.amount)),
        );
    }
    fn damaged(&mut self, e: DamageEvent, _h: &mut Health, _s: &mut f32) {
        emit(
            &self.trace,
            "damaged",
            format!(
                "{}|{}|{}|{}|{}|{}|{}|{}",
                e.victim.id,
                e.hit.launcher.map_or(-1, |d| d.id as i64),
                e.hit.damage_type,
                fb(e.hit.amount),
                fb(e.leakage),
                db(e.hit.time),
                vb(e.hit.position1),
                vb(e.hit.position2)
            ),
        );
    }
    fn killed(
        &mut self,
        e: DamageEvent,
        credit: Option<Dealer>,
        health: &mut Health,
        _shield: &mut f32,
    ) {
        emit(
            &self.trace,
            "killed",
            format!(
                "{}|{}|{}|{}|{}|{}",
                e.victim.id,
                credit.map_or(-1, |d| d.id as i64),
                fb(e.hit.amount),
                db(e.hit.time),
                vb(e.hit.position1),
                vb(e.hit.position2)
            ),
        );
        award_death(
            &health.track,
            e.victim,
            credit,
            KillContext {
                amount: e.hit.amount,
                lifepod: self.actors[self.index(e.victim.id)]
                    .eq
                    .hull
                    .habm_capabilities
                    .0
                    & 4
                    != 0,
                killer_side_exists: credit.is_some_and(|d| d.side.is_some()),
            },
            self,
        );
        let i = self.index(e.victim.id);
        if self.actors[i].revive {
            health.fraction = 1.0;
            emit(&self.trace, "revive", e.victim.id.to_string());
        }
        if let Some(j) = self.actors[i].remove_on_kill {
            self.actors[j].member = false;
            emit(&self.trace, "remove", self.actors[j].id.to_string());
        }
    }
}
impl KillCreditSite for World {
    fn add_kill(&mut self, d: Dealer) {
        emit(&self.trace, "credit", d.id.to_string());
    }
    fn add_experience(&mut self, d: Dealer) {
        let i = self.index(d.id);
        self.actors[i].experience += 1.0;
        emit(
            &self.trace,
            "experience",
            format!("{}|{}", d.id, fb(self.actors[i].experience)),
        );
    }
    fn side_kill(&mut self, d: Dealer) {
        let side = d.side.unwrap() as usize;
        self.side_kills[side] += 1;
        emit(
            &self.trace,
            "sidekill",
            format!("{}|{}", side, self.side_kills[side]),
        );
    }
}
impl CreditSite for World {
    fn assist(&mut self, d: Dealer) {
        emit(&self.trace, "assist", d.id.to_string());
    }
    fn partial_kill(&mut self, d: Dealer, share: f32) {
        emit(&self.trace, "share", format!("{}|{}", d.id, fb(share)));
    }
}
impl CombatSite for World {
    fn collision_radius(&self, id: u64, frozen: f32) -> f32 {
        self.actors
            .iter()
            .find(|a| a.id == id)
            .map_or(frozen, |a| a.eq.hull.length.value() * 0.5)
    }
    fn collision_position(&self, id: u64, frozen: Vector) -> Vector {
        self.actors
            .iter()
            .find(|a| a.id == id)
            .map_or(frozen, |a| a.position)
    }
    fn collision_velocity(&self, id: u64, frozen: Vector) -> Vector {
        self.actors
            .iter()
            .find(|a| a.id == id)
            .map_or(frozen, |a| a.eq.kinematics.velocity)
    }
    fn damage_guns(&self, launcher: Option<u64>) -> f32 {
        if launcher.is_some() { self.guns } else { 1.0 }
    }
    fn dealer(&self, id: u64) -> Option<Dealer> {
        DamageSite::dealer(self, id)
    }
    fn live(&self, id: u64) -> bool {
        self.actors
            .iter()
            .find(|a| a.id == id)
            .is_some_and(|a| a.member && a.health.as_ref().unwrap().fraction > 0.0)
    }
    fn receive(&mut self, target: u64, hit: Hit) -> DamageResult {
        self.receive_hit(self.index(target), hit)
    }
    fn impact(&mut self, i: Impact) {
        emit(
            &self.trace,
            "impact",
            format!(
                "{}|{}|{}|{}|{}|{}|{}",
                i.projectile,
                i.target,
                fb(i.offset),
                db(i.time),
                vb(i.position1),
                vb(i.position2),
                i.result as u8
            ),
        );
    }
    fn victim_damaged(&mut self, a: u64, v: u64, amount: f32) {
        emit(&self.trace, "victim", format!("{a}|{v}|{}", fb(amount)));
    }
    fn terminate_projectile(&mut self, p: Projectile) {
        emit(&self.trace, "terminate", p.id.to_string());
    }
    fn terminate_target(&mut self, id: u64) {
        let i = self.index(id);
        if self.actors[i].member {
            emit(&self.trace, "terminate", id.to_string());
            self.actors[i].member = false;
        }
    }
    fn explosion(&mut self, e: Explosion) {
        emit(
            &self.trace,
            "blast",
            format!(
                "{}|{}|{}|{}|{}|{}",
                e.damage_type,
                fb(e.amount),
                fb(e.radius),
                db(e.time),
                vb(e.position),
                e.launcher.map_or(-1, |d| d.id as i64)
            ),
        );
        let mut blasts = self.blasts.take().unwrap();
        blasts.resolve(e, self);
        self.blasts = Some(blasts);
    }
    fn projectile_hit(&mut self, i: Impact, n: Vector, r: f32, absorbed: bool) {
        emit(
            &self.trace,
            "spark",
            format!(
                "{}|{}|{}|{}|{}|{}",
                i.projectile,
                i.target,
                vb(i.position1),
                vb(n),
                fb(r),
                u8::from(absorbed)
            ),
        );
    }
}
impl ExplosionSite for World {
    fn current_launcher(&self, supplied: Option<Dealer>) -> Option<Dealer> {
        supplied.and_then(|d| DamageSite::dealer(self, d.id))
    }
    fn snapshot(&mut self, t: &mut Vec<ExplosionTarget>, _m: &mut Vec<ExplosionTarget>) {
        for a in &self.actors {
            if a.member {
                t.push(ExplosionTarget {
                    id: a.id,
                    position: a.position,
                    velocity: a.eq.kinematics.velocity,
                    state_time: a.eq.last_update,
                    radius: 0.5 * a.eq.hull.length.value(),
                });
            }
        }
    }
    fn live(&self, id: u64) -> bool {
        CombatSite::live(self, id)
    }
    fn current(&self, t: ExplosionTarget) -> ExplosionTarget {
        let a = &self.actors[self.index(t.id)];
        ExplosionTarget {
            position: a.position,
            velocity: a.eq.kinematics.velocity,
            state_time: a.eq.last_update,
            ..t
        }
    }
    fn damage(&mut self, id: u64, hit: Hit, _secondary: &mut VecDeque<Explosion>) {
        let i = self.index(id);
        self.receive_hit(i, hit);
        if self.actors[i].health.as_ref().unwrap().fraction <= 0.0 {
            self.actors[i].member = false;
        }
    }
    fn reduce_mine(&mut self, _id: u64, _amount: f32) {}
}
pub fn trace(script: &Value) -> String {
    let mut w = World::new(script);
    for (i, c) in script["steps"].as_array().unwrap().iter().enumerate() {
        w.trace.borrow_mut().tick = i;
        w.apply(c);
        w.dump();
    }
    w.trace.borrow().out.clone()
}
