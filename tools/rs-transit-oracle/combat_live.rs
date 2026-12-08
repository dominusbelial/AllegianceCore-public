//! Proof-only composition of the unchanged H35/H36/H39/H40/H41 kernels.
use super::*;
use allegiance_server::{
    data::{
        core_parts::{Hull, Part, PartTail},
        records,
    },
    sim::{
        equipment, motion,
        stages::{self, Mission, Model, ShipMotion},
    },
};
use std::cell::RefCell;
pub(super) struct LiveShip {
    pub eq: equipment::Ship,
    mounts: Vec<Mount>,
    scratch: WeaponScratch,
    stages: Mission,
    handle: allegiance_server::world::arena::Handle,
}
struct Shots<'a, 'b> {
    next: &'a mut u64,
    rounds: &'a mut Vec<Projectile>,
    order: &'a mut Vec<u64>,
    members: &'a mut HashSet<u64>,
    out: &'a RefCell<&'b mut String>,
    tick: usize,
    launcher: u64,
}
impl ShotSink for Shots<'_, '_> {
    fn spawn(&mut self, s: Shot) {
        let id = *self.next;
        *self.next += 1;
        let p = Projectile::from_shot(id, Some(self.launcher), s);
        self.rounds.push(p);
        self.order.push(id);
        self.members.insert(id);
        writeln!(
            &mut **self.out.borrow_mut(),
            "{}|shot|{id}|{}|-1|{}|{}|{}|{}|{}|{}",
            self.tick,
            self.launcher,
            db(p.last_update),
            vb(p.position),
            vb(p.velocity),
            vb(p.forward),
            fb(p.initial_lifespan),
            db(p.expires)
        )
        .unwrap();
    }
}
struct Random<'a, 'b> {
    rng: &'a mut NetRandom,
    draws: &'a mut u64,
    out: &'a RefCell<&'b mut String>,
    tick: usize,
}
impl SpreadRandom for Random<'_, '_> {
    fn next_double(&mut self) -> f64 {
        let value = self.rng.next_double();
        *self.draws += 1;
        writeln!(
            &mut **self.out.borrow_mut(),
            "{}|draw|{}|{}",
            self.tick,
            self.draws,
            db(value)
        )
        .unwrap();
        value
    }
}
impl World {
    pub(super) fn init_live(&mut self, root: &Value) {
        let constants = hex(&root["constants"]);
        let ga = self.ga;
        let pts: Vec<_> = root["types"]
            .as_array()
            .unwrap()
            .iter()
            .filter(|x| x["kind"] == 22)
            .map(|x| records::Projectile::decode(&hex(&x["row"])).unwrap())
            .collect();
        for (i, s) in root["ships"].as_array().unwrap().iter().enumerate() {
            let hull = Hull::decode(&hex(&s["hull"])).unwrap();
            let stats = motion::HullStats::from_hull(&hull, [1.0; 4]);
            let mut eq = equipment::Ship::new(
                hull,
                equipment::Env {
                    mount_rate: rf(&constants, 40),
                    reload_debounce: 0.5 / rf(&constants, 40) as f64,
                    ga: [ga[1], ga[9], ga[10], ga[13]],
                },
                1000.0,
            );
            eq.inputs.controls = motion::Controls {
                axes: [0.0; 3],
                throttle: -1.0,
            };
            let pose = &s["pose"];
            eq.kinematics.velocity = self.ships[i].target.velocity;
            eq.kinematics.orientation = self.ships[i].orientation;
            eq.kinematics.turn_rates = std::array::from_fn(|j| f(&pose[15 + j]));
            let mut mounts = Vec::new();
            let mut shield = None;
            for p in s["parts"].as_array().unwrap() {
                let part = Part::decode(&hex(&p["part"])).unwrap();
                let mount = p["mount"].as_u64().unwrap() as u8;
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
                        muzzle: v(&s["muzzles"][mount as usize]),
                        carrier_position: self.ships[i].target.position,
                        gunner: None,
                        gunner_firing: false,
                        target: None,
                        speed_ammo: ga[14],
                        lifespan_energy: ga[15],
                    });
                }
                if let PartTail::Shield(st) = &part.type_
                    && p["fraction"].as_u64().unwrap() >= 240
                {
                    shield = Some(Shield {
                        max_strength: st.max_strength.value() * ga[9],
                        defense: st.defense_type,
                    });
                }
            }
            eq.shield_fraction = f(&s["shield"]);
            if let Some(x) = s.get("energy") {
                eq.energy = f(x);
            }
            if let Some(x) = s["ammo"].as_i64() {
                eq.set_ammo(x as i32);
            }
            let a = &mut self.ships[i];
            a.health.fraction = f(&s["fraction"]);
            a.health.shield = shield;
            a.health.max_hp = eq.hull.hit_points.value() * ga[8];
            a.shield = eq.shield_fraction;
            let mut stages = Mission::new(1000.0, 1);
            stages.sectors.push(stages::Sector::new(0, 1000.0, 4));
            let mut model = Model::new(a.target.id as i16, 1000.0);
            model.position = a.target.position;
            model.ship = Some(ShipMotion {
                inputs: eq.inputs_with(stats),
                kinematics: eq.kinematics,
                afterburner: eq.afterburner,
                fuel: eq.fuel,
            });
            let handle = stages.insert(model, 0);
            a.live = Some(LiveShip {
                eq,
                mounts,
                scratch: WeaponScratch::new(8),
                stages,
                handle,
            });
        }
    }
    fn tick_ship(&mut self, index: usize, now: f64) {
        let a = &mut self.ships[index];
        if !self.members.contains(&a.target.id) {
            return;
        }
        a.health.track.synchronize(self.clock);
        let l = a.live.as_mut().unwrap();
        {
            let model = l.stages.model_mut(l.handle).unwrap();
            model.position = a.target.position;
            let ship = model.ship.as_mut().unwrap();
            ship.kinematics = l.eq.kinematics;
            ship.inputs =
                l.eq.inputs_with(motion::HullStats::from_hull(&l.eq.hull, [1.0; 4]));
            ship.inputs.ripcording = l.eq.inputs.ripcording;
            ship.afterburner = l.eq.afterburner;
            ship.fuel = l.eq.fuel;
        }
        let handle = l.handle;
        let eq = &mut l.eq;
        let mounts = &mut l.mounts;
        let scratch = &mut l.scratch;
        let output = RefCell::new(&mut self.out);
        let mut sink = Shots {
            next: &mut self.next,
            rounds: &mut self.rounds,
            order: &mut self.order,
            members: &mut self.members,
            out: &output,
            tick: self.tick,
            launcher: a.target.id,
        };
        // A single stream is shared by ship dispersion, probes and spoofing.
        let mut rng = Random {
            rng: &mut self.rng,
            draws: &mut self.draws,
            out: &output,
            tick: self.tick,
        };
        let mut hook = |mission: &mut Mission, event: stages::Event| match event.stage {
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
                scratch.update(eq, mounts, event.time, &mut rng, &mut sink);
            }
            "shield" => eq.update_shield(event.delta as f32),
            "afterburner" => eq.update_afterburner(event.delta as f32, true),
            _ => {}
        };
        l.stages.update_sector(0, now, &mut hook);
        a.target.position = l.stages.model(handle).unwrap().position;
        a.target.velocity = l.eq.kinematics.velocity;
        a.orientation = l.eq.kinematics.orientation;
        a.last_update = now;
        l.eq.last_update = now;
        a.shield = l.eq.shield_fraction;
    }
    pub(super) fn tick_live(&mut self, c: &Value) {
        let now = d(&c["now"]);
        let previous = d(&c["previous"]);
        self.clock.update(now);
        for control in c["controls"].as_array().unwrap() {
            let i = control["ship"].as_u64().unwrap() as usize;
            let a = self.ships[i].live.as_mut().unwrap();
            a.eq.state_m = control["state"].as_i64().unwrap() as i32;
            a.eq.inputs.controls = motion::Controls {
                axes: std::array::from_fn(|j| f(&control["values"][j])),
                throttle: f(&control["values"][3]),
            };
        }
        if let Some(actions) = c["actions"].as_array() {
            for action in actions {
                self.apply(action);
            }
        }
        let snapshot = self.order.clone();
        for i in 0..self.ships.len() {
            self.tick_ship(i, now);
        }
        for id in snapshot {
            if !self.members.contains(&id) {
                continue;
            }
            if self.bodies.iter().any(|b| b.id() == id) {
                self.update_body(id, now);
            } else {
                self.update_round(id, now);
            }
        }
        self.apply(&serde_json::json!({"mode":"mines","now":c["now"],"dt":((now-previous) as f32).to_bits()}));
        self.collide(now, (now - previous) as f32);
        self.contacts_live(previous, now);
    }
    fn update_round(&mut self, id: u64, now: f64) {
        let i = self.rounds.iter().position(|p| p.id == id).unwrap();
        let mut fire = FireSystem::new(1, 1);
        fire.insert(self.rounds[i]);
        fire.update(now, false, self);
        if let Some(p) = fire.get(id) {
            self.rounds[i] = *p;
        } else {
            self.rounds[i].last_update = now;
        }
    }
}
impl World {
    pub(super) fn dump_live(&mut self) {
        for i in 0..self.ships.len() {
            let a = &self.ships[i];
            let Some(l) = &a.live else {
                continue;
            };
            let id = a.target.id;
            let mut rows = String::new();
            writeln!(
                rows,
                "{}|ship-live|{id}|{}|{}|{}|{}|{}|{}|{}|{}",
                self.tick,
                ob(a.orientation),
                db(a.last_update),
                fb(a.shield),
                fb(l.eq.energy),
                l.eq.ammo as u16,
                fb(l.eq.fuel),
                fb(l.eq.cloaking),
                fb(0.0)
            )
            .unwrap();
            for p in &l.eq.parts {
                writeln!(
                    rows,
                    "{}|part|{id}|{}|{}|{}|{}|{}",
                    self.tick,
                    p.part_id,
                    p.mount_id,
                    fb(p.mounted_fraction),
                    p.amount,
                    db(p.time_loaded)
                )
                .unwrap();
                if let Some(w) = p.weapon {
                    writeln!(
                        rows,
                        "{}|weapon|{id}|{}|{}|{}|{}|{}",
                        self.tick,
                        p.mount_id,
                        u8::from(w.active),
                        u8::from(w.firing_shot),
                        u8::from(w.firing_burst),
                        db(w.next_fire)
                    )
                    .unwrap();
                }
            }
            if a.track_created {
                writeln!(
                    rows,
                    "{}|track|{id}|{}|{}",
                    self.tick, a.health.track.slot, a.health.track.generation
                )
                .unwrap();
                for bucket in a.health.track.buckets() {
                    writeln!(
                        rows,
                        "{}|bucket|{id}|{}|{}|{}",
                        self.tick,
                        bucket.dealer,
                        fb(bucket.total),
                        bucket.slots.map(fb).join("|")
                    )
                    .unwrap();
                }
            }
            self.out.push_str(&rows);
        }
    }
}
impl World {
    fn contacts_live(&mut self, start: f64, now: f64) {
        use allegiance_server::collision::{
            broadphase::{Collider, Filter, Kind},
            contacts::{self, KindOfEvent},
        };
        let mut bodies = Vec::new();
        for a in &self.ships {
            if !self.members.contains(&a.target.id) || a.health.fraction <= 0.0 {
                continue;
            }
            let l = a.live.as_ref().unwrap();
            let mut c = Collider::new(
                a.target.id,
                Kind::Ship,
                a.target.position,
                a.target.velocity,
                None,
                a.target.radius,
                false,
            );
            c.orientation = a.orientation;
            c.ordinal = bodies.len();
            let mut b = contacts::Body::new(c);
            b.mass = l.eq.mass();
            b.side = a.target.side;
            b.hp = a.health.fraction * a.health.max_hp
                + a.shield * a.health.shield.map_or(0.0, |s| s.max_strength);
            b.lifepod = a.target.lifepod;
            bodies.push(b);
        }
        struct Bridge<'a, 'b> {
            world: &'a RefCell<&'b mut World>,
            first: bool,
        }
        impl contacts::Sink for Bridge<'_, '_> {
            fn before(&mut self, _: contacts::Entry, _: f64, bodies: &mut [contacts::Body<'_>]) {
                let w = self.world.borrow();
                for b in bodies {
                    let a = &w.ships[w.ship_index(b.collider.object)];
                    b.live = w.members.contains(&a.target.id) && a.health.fraction > 0.0;
                    b.hp = a.health.fraction * a.health.max_hp
                        + a.shield * a.health.shield.map_or(0.0, |s| s.max_strength);
                }
                self.first = true;
            }
            fn event(&mut self, e: contacts::Event) {
                let w = &mut **self.world.borrow_mut();
                match e.kind {
                    KindOfEvent::Collision => w.emit(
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
                        w.emit(
                            "bodyresolved",
                            format!("{}|{}|{}|{}", e.a, e.b, vb(e.position_a), vb(e.velocity_a)),
                        );
                        w.emit(
                            "bodyresolved",
                            format!("{}|{}|{}|{}", e.b, e.a, vb(e.position_b), vb(e.velocity_b)),
                        );
                        for (id, p, v) in [
                            (e.a, e.position_a, e.velocity_a),
                            (e.b, e.position_b, e.velocity_b),
                        ] {
                            let i = w.ship_index(id);
                            w.ships[i].target.position = p;
                            w.ships[i].target.velocity = v;
                            w.ships[i].live.as_mut().unwrap().eq.kinematics.velocity = v;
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
                    self.first
                };
                self.first = false;
                let (target, source, amount, p1, p2) = if first {
                    (e.a, e.b, e.amount_a, e.position_a, e.position_b)
                } else {
                    (e.b, e.a, e.amount_b, e.position_b, e.position_a)
                };
                let w = &mut **self.world.borrow_mut();
                let hit = Hit {
                    damage_type: COLLISION_DAMAGE,
                    amount,
                    time: e.time,
                    position1: p1,
                    position2: p2,
                    launcher: Site::dealer(w, source),
                };
                let result = w.damage(target, hit);
                if result == DamageResult::Killed
                    && w.ships[w.ship_index(target)].health.fraction <= 0.0
                {
                    Site::retire_dead(w, target);
                    for b in bodies {
                        if b.collider.object == target {
                            b.live = false;
                        }
                    }
                }
                result == DamageResult::Killed
            }
        }
        let mut engine = contacts::Contacts::default();
        let world = RefCell::new(&mut *self);
        engine.resolve_legacy_pass(
            &mut bodies,
            &[],
            start,
            now,
            Filter::All,
            &mut || Site::random(&mut **world.borrow_mut()),
            &mut Bridge {
                world: &world,
                first: true,
            },
        );
        for b in bodies {
            let i = self.ship_index(b.collider.object);
            if b.live {
                self.ships[i].target.position = b.collider.position;
                self.ships[i].target.velocity = b.collider.velocity;
                self.ships[i].live.as_mut().unwrap().eq.kinematics.velocity = b.collider.velocity;
            }
        }
    }
}

impl LiveShip {
    pub(super) fn rebase_clock(&mut self) {
        self.stages.model_mut(self.handle).unwrap().last_update = self.eq.last_update;
    }
}
