#![allow(dead_code)]
use crate::{
    driver::{self, Driver, d, db, f, fb, hex, v, vb},
    orders, transit,
};
use allegiance_server::{
    data::core_parts::Constants,
    sim::{
        dock,
        jobs_econ::{
            self as jobs, Event, Job, Jobs, Rock, Scratch, Side, Site,
            building::{Building, StationType},
            layer::Expendable,
        },
    },
};
use serde_json::Value;
use std::{cell::RefCell, rc::Rc};
type Trace = Rc<RefCell<driver::Trace>>;
pub fn station_type(row: &Value) -> StationType {
    let b = hex(row.as_str().unwrap());
    StationType {
        id: i16::from_le_bytes(b[446..448].try_into().unwrap()),
        build_mask: i16::from_le_bytes(b[454..456].try_into().unwrap()),
        radius: f32::from_le_bytes(b[392..396].try_into().unwrap()),
        capabilities: i16::from_le_bytes(b[452..454].try_into().unwrap()),
    }
}
pub struct Host {
    pub trace: Trace,
    pub money: Vec<(i16, i64)>,
    pub classes: Vec<StationType>,
    pub rng: allegiance_server::data::net_random::NetRandom,
    pub draws: usize,
    pub probes: Vec<allegiance_server::sim::expendable::ProbeType>,
    pub created_probes: Vec<allegiance_server::sim::expendable::Probe>,
    pub mines: Vec<allegiance_server::sim::expendable::MineType>,
    pub created_mines: Vec<allegiance_server::sim::expendable::Mine>,
}
impl Site for Host {
    fn event(&mut self, j: &mut Jobs, _w: &mut dock::World, e: Event) {
        let line = match e {
            Event::Sale {
                ship,
                ore,
                proceeds,
                ..
            } => format!(
                "sale|{ship}|{}|{}",
                db(ore as f64),
                db((proceeds as i64) as f64)
            ),
            Event::LoadoutCleared { ship } => format!("removed|{ship}"),
            Event::OreReport { rock, fraction } => format!("ore-report|{rock}|{}", fb(fraction)),
            Event::BuildStarted { ship, rock, effect } => {
                let e = j.effects.iter().find(|e| e.id == effect).unwrap();
                format!(
                    "build-start|{ship}|{rock}|{}|{}",
                    db(e.start),
                    db(e.completion)
                )
            }
            Event::BuildInterrupted { rock, .. } => format!("build-stop|{rock}"),
            Event::BuildCompleted {
                ship,
                rock,
                station,
            } => {
                let t = j
                    .effects
                    .iter()
                    .find(|e| e.builder == ship && e.rock == rock && e.completed)
                    .unwrap()
                    .station_type
                    .id;
                format!("built|{ship}|{rock}|{station}|{t}")
            }
            _ => return,
        };
        self.trace.borrow_mut().add(line);
    }
    fn credit(&mut self, side: i16, money: i64) {
        self.money.iter_mut().find(|m| m.0 == side).unwrap().1 = self
            .money
            .iter()
            .find(|m| m.0 == side)
            .unwrap()
            .1
            .wrapping_add(money);
    }
    fn payday(&mut self, _j: &mut Jobs, _w: &mut dock::World, side: i16, money: f32) {
        self.trace
            .borrow_mut()
            .add(format!("payday|{side}|{}", fb(money)));
    }
    fn station_created(
        &mut self,
        j: &mut Jobs,
        _w: &mut dock::World,
        station: u64,
        rock: u64,
        _now: f64,
    ) {
        let e = j
            .effects
            .iter()
            .find(|e| e.rock == rock && e.completed)
            .unwrap();
        self.classes.push(StationType {
            id: station as i16,
            ..e.station_type
        });
    }
    fn deploy(&mut self, j: &mut Jobs, w: &mut dock::World, ship: u64, kind: Expendable, now: f64) {
        use allegiance_server::sim::expendable::Probe;
        let s = w.ship(ship).unwrap();
        if let Expendable::Probe(ty) = kind {
            let t = *self.probes.iter().find(|t| t.base.id == ty).unwrap();
            let p = Probe::new(
                9999,
                t,
                s.position,
                Some(ship),
                s.side,
                s.sector.unwrap(),
                now,
                now,
                self,
            );
            let blocked = t.ripcord >= 0.0
                && j.rocks.iter().any(|r| {
                    r.live
                        && Some(r.sector) == s.sector
                        && (s.position - r.position).length() < r.radius - 5.0
                });
            if !blocked {
                self.created_probes.push(p);
                self.trace.borrow_mut().add(format!(
                    "deploy|{ship}|1|{ty}|{}|{}|{}|{}|{}",
                    vb(p.position),
                    db(p.last_update),
                    crate::driver::ob(p.orientation),
                    db(p.expires),
                    p.ammo
                ));
            }
        } else if let Expendable::Mine(ty) = kind {
            let t = *self.mines.iter().find(|t| t.base.id == ty).unwrap();
            let m = allegiance_server::sim::expendable::Mine::new(
                9998,
                t,
                s.position,
                Some(ship),
                s.side,
                s.sector.unwrap(),
                now,
            );
            self.created_mines.push(m);
            self.trace.borrow_mut().add(format!(
                "deploy|{ship}|0|{ty}|{}|{}|{}|{}",
                vb(m.position),
                db(m.last_update),
                db(m.expires),
                fb(m.fraction)
            ));
        }
    }
    fn kill_layer(&mut self, _j: &mut Jobs, w: &mut dock::World, ship: u64, now: f64) {
        let s = w.ship(ship).unwrap();
        self.trace.borrow_mut().add(format!(
            "layer-kill|{ship}|{}|{}|{}|{}",
            db(now),
            s.equipment.ammo,
            fb(s.equipment.fuel),
            s.equipment.parts.len()
        ));
    }
}
impl allegiance_server::sim::expendable::Site for Host {
    fn target(&self, _id: u64) -> Option<allegiance_server::sim::expendable::Target> {
        None
    }
    fn target_at(&self, _index: usize) -> Option<allegiance_server::sim::expendable::Target> {
        None
    }
    fn random(&mut self) -> f64 {
        let x = self.rng.next_double();
        self.draws += 1;
        self.trace
            .borrow_mut()
            .add(format!("draw|{}|{}", self.draws, db(x)));
        x
    }
}
fn probe_type(r: &Value) -> allegiance_server::sim::expendable::ProbeType {
    use allegiance_server::sim::expendable::{BaseType, ProbeType};
    let b = hex(r["row"].as_str().unwrap());
    let rf = |off| f32::from_le_bytes(b[off..off + 4].try_into().unwrap());
    let ri = |off| i16::from_le_bytes(b[off..off + 2].try_into().unwrap());
    ProbeType {
        base: BaseType {
            id: ri(446),
            radius: rf(16),
            lifespan: rf(56),
            load_time: rf(52),
            signature: rf(60),
            hit_points: rf(440),
            defense: b[444],
            abilities: ri(448),
        },
        scanner: rf(464),
        burst: rf(468),
        dispersion: rf(472),
        accuracy: rf(476),
        ammo: ri(480),
        ripcord: rf(488),
        ..ProbeType::default()
    }
}
fn mine_type(r: &Value) -> allegiance_server::sim::expendable::MineType {
    use allegiance_server::sim::expendable::{BaseType, MineType};
    let b = hex(r.as_str().unwrap());
    let rf = |off| f32::from_le_bytes(b[off..off + 4].try_into().unwrap());
    let ri = |off| i16::from_le_bytes(b[off..off + 2].try_into().unwrap());
    MineType {
        base: BaseType {
            id: ri(446),
            radius: rf(16),
            lifespan: rf(56),
            load_time: rf(52),
            signature: rf(60),
            hit_points: rf(440),
            defense: b[444],
            abilities: ri(448),
        },
        mine_radius: rf(464),
        power: rf(468),
        endurance: rf(472),
        damage_type: b[476],
    }
}
pub struct Economy {
    pub jobs: Jobs,
    pub scratch: Scratch,
    pub host: Host,
    pub regeneration: f32,
    pub ga: [f32; 4],
    pub archive: Vec<Building>,
    pub initial_stations: Vec<u64>,
}
impl Economy {
    pub fn new(root: &Value, dock: &mut Driver) -> Self {
        let mut jobs = Jobs::new();
        let rows = &root["econ"];
        jobs.next_station = rows["nextStation"].as_u64().unwrap();
        jobs.time_scale = rows["scale"]
            .as_str()
            .map(|_| d(&rows["scale"]))
            .unwrap_or(1.0);
        let side_count = if root["chain"].as_bool().unwrap_or(false) {
            3
        } else {
            2
        };
        jobs.sides = (0..side_count).map(|id| Side { id, ally: None }).collect();
        for w in root["warps"].as_array().unwrap() {
            if let Some(to) = w["destination"].as_i64() {
                jobs.edges.push(jobs::Edge {
                    from: w["sector"].as_i64().unwrap() as i16,
                    to: to as i16,
                });
            }
        }
        for r in rows["rocks"].as_array().unwrap() {
            jobs.rocks.push(Rock {
                id: r["id"].as_u64().unwrap(),
                sector: r["sector"].as_i64().unwrap() as i16,
                position: v(&r["position"]),
                axis: v(&r["axis"]),
                radius: f(&r["radius"]),
                capabilities: r["mask"].as_i64().unwrap() as i16,
                ore: f(&r["ore"]),
                ore_max: f(&r["max"]),
                fraction: 1.0,
                live: true,
                effect: None,
                last_reported: f(&r["ore"]),
                pending_report: None,
                replacement: None,
            });
        }
        let constants = Constants::decode(&hex(root["constants"].as_str().unwrap())).unwrap();
        for row in rows["jobs"].as_array().unwrap() {
            let id = row["id"].as_u64().unwrap();
            let mut j = Job::new(id);
            j.ore = f(&row["ore"]);
            j.rate = f(&row["rate"]) * f(&root["ga"][17]);
            j.capacity = f(&row["capacity"]) * f(&root["ga"][19]);
            j.value = constants.float_constants[8].value() * f(&root["ga"][18]);
            // Native GA indices are verified against the C# raw-state outputs.
            j.rate = f(&row["rate"]) * f(&root["ga"][17]);
            j.mining_target = row["mining"].as_u64();
            j.builder_target = row["builder"].as_u64();
            j.layer_target = row["layer"].as_u64();
            j.native = root["native"].as_bool().unwrap_or(false);
            if row["buildType"].is_string() {
                j.build_type = Some(station_type(&row["buildType"]));
            }
            if let Some(ty) = row["laidType"].as_i64() {
                j.laid_type = match row["laidKind"].as_str() {
                    Some("mine") => Some(Expendable::Mine(ty as i16)),
                    Some("probe") => Some(Expendable::Probe(ty as i16)),
                    _ => None,
                };
            }
            jobs.register(j);
        }
        Self {
            jobs,
            scratch: Scratch::default(),
            host: Host {
                trace: dock.trace.clone(),
                money: (0..side_count).map(|id| (id, 0)).collect(),
                classes: Vec::new(),
                rng: dock.random.rng.clone(),
                draws: dock.random.draws,
                probes: root["probes"]
                    .as_array()
                    .map(|rows| rows.iter().map(probe_type).collect())
                    .unwrap_or_default(),
                created_probes: Vec::new(),
                mines: root["econMines"]
                    .as_array()
                    .map(|rows| rows.iter().map(mine_type).collect())
                    .unwrap_or_default(),
                created_mines: Vec::new(),
            },
            regeneration: constants.float_constants[14].value(),
            ga: [
                f(&root["ga"][1]),
                f(&root["ga"][0]),
                f(&root["ga"][2]),
                f(&root["ga"][3]),
            ],
            archive: Vec::new(),
            initial_stations: dock.world.stations.iter().map(|s| s.id).collect(),
        }
    }
    pub fn apply(
        &mut self,
        dock: &mut Driver,
        transit: &mut transit::DriverTransit,
        orders: &mut orders::Orders,
        c: &Value,
    ) {
        let now = c["now"].as_str().map(|_| d(&c["now"])).unwrap_or(1000.0);
        let id = c["id"].as_u64().unwrap_or(0);
        let sector = c["sector"].as_i64().unwrap_or(0) as i16;
        let world = &mut dock.world;
        for e in self.jobs.effects.iter().filter(|e| e.terminated) {
            if !self.archive.iter().any(|old| old.id == e.id) {
                self.archive.push(e.clone());
            }
        }
        match c["mode"].as_str().unwrap() {
            "kill" => {
                use allegiance_server::sim::fire::{
                    DamageRules, DamageSite, DamageTrack, Dealer, Health, Hit, Victim,
                };
                struct Damage;
                impl DamageSite for Damage {
                    fn dealer(&self, _id: u64) -> Option<Dealer> {
                        None
                    }
                }
                let s = world.ship_mut(id).unwrap();
                let mut health = Health {
                    fraction: s.fraction,
                    max_hp: s.equipment.hull.hit_points.value(),
                    defense: s.equipment.hull.defense_type,
                    shield: None,
                    threat_to_station: false,
                    track: DamageTrack::new(now, 0),
                };
                health.receive(
                    &mut s.equipment.shield_fraction,
                    Victim {
                        id,
                        mission: s.mission.unwrap(),
                        side: s.side,
                    },
                    Hit {
                        damage_type: 0,
                        amount: 1e9,
                        time: now,
                        position1: s.position,
                        position2: allegiance_server::sim::motion::Vector::ZERO,
                        launcher: None,
                    },
                    DamageRules {
                        matrix: None,
                        shield_down: 0.1,
                        friendly_fire: false,
                        clock: None,
                    },
                    &mut Damage,
                );
                s.fraction = health.fraction;
            }
            "pre" => self
                .jobs
                .preplot(world, id, now, &mut self.scratch, &mut self.host),
            "decide" => match world.ship(id).unwrap().pilot_type {
                jobs::MINER => self.jobs.decide_miner(
                    world,
                    id,
                    c["tapped"].as_bool().unwrap_or(false),
                    &mut self.scratch,
                    &mut self.host,
                ),
                jobs::LAYER => {
                    let rock =
                        self.jobs
                            .least_targeted(world, id, None, &mut self.scratch, &self.host);
                    self.jobs.job_mut(id).unwrap().layer_target = rock;
                }
                _ => self
                    .jobs
                    .preplot(world, id, now, &mut self.scratch, &mut self.host),
            },
            "mine" => self.jobs.mining_tick(
                world,
                sector,
                now,
                f(&c["dt"]),
                self.regeneration,
                &mut self.scratch,
                &mut self.host,
            ),
            "effects" => {
                self.jobs
                    .effects_tick(world, sector, now, &mut self.scratch, &mut self.host)
            }
            "start" => {
                self.jobs
                    .start_build(world, id, c["rock"].as_u64().unwrap(), now, &mut self.host)
                    .unwrap();
            }
            "build-order" => {
                self.jobs.set_build(id, c["rock"].as_u64().unwrap());
            }
            "parked" => {
                self.jobs.try_start_parked(world, id, now, &mut self.host);
            }
            "drill" => self.jobs.builder_controls(world, id),
            "mining-controls" => {
                self.jobs.mining_controls(world, id, now, self.ga);
            }
            "teleport-sell" => {
                self.jobs
                    .teleport_unload(world, id, &mut self.scratch, &mut self.host);
            }
            "dock-sell" => {
                let st = c["station"].as_u64().unwrap();
                if world.ship(id).unwrap().station.is_none() {
                    world.ship_mut(id).unwrap().set_station(Some(st), now);
                    dock.trace.borrow_mut().add(format!("membership|{id}|{st}"));
                    self.jobs.dock_sale(world, id, st, &mut self.host);
                    dock.trace.borrow_mut().add(format!("dock|{id}|{st}"));
                }
            }
            "lay" => {
                self.host.rng = dock.random.rng.clone();
                self.host.draws = dock.random.draws;
                self.jobs.try_lay(world, id, now, &mut self.host);
                dock.random.rng = self.host.rng.clone();
                dock.random.draws = self.host.draws;
            }
            "arm-layer" => {
                let w = transit
                    .transit
                    .warps
                    .iter()
                    .find(|w| w.id == c["warp"].as_i64().unwrap() as i16)
                    .unwrap();
                let mine = c["mineRadius"].as_u64().map(|_| f(&c["mineRadius"]));
                self.jobs.arm_layer(
                    world,
                    id,
                    w.sector,
                    w.position.unwrap(),
                    w.forward,
                    w.radius,
                    mine,
                );
            }
            "job-state" => {
                let j = self.jobs.job_mut(id).unwrap();
                for (key, slot) in [
                    ("mining", &mut j.mining_target),
                    ("builder", &mut j.builder_target),
                    ("plan", &mut j.plan),
                ] {
                    if c.get(key).is_some() {
                        *slot = c[key].as_u64();
                    }
                }
                if let Some(x) = c.get("ore") {
                    j.ore = f(x);
                }
                if let Some(x) = c["planCommand"].as_i64() {
                    j.plan_command = x as i16;
                }
                if let Some(x) = c["running"].as_bool() {
                    j.running = x;
                }
                if let Some(x) = c["drilling"].as_bool() {
                    j.drilling = x;
                }
                if let Some(x) = c["finished"].as_bool() {
                    j.layer_finished = x;
                }
                if let Some(x) = c["waits"].as_bool() {
                    j.waits_for_build = x;
                }
                if c["lay"].is_object() {
                    let g = &c["lay"];
                    j.lay = Some(jobs::LayGoal {
                        sector: g["sector"].as_i64().unwrap() as i16,
                        position: v(&g["position"]),
                        reach: f(&g["reach"]),
                    });
                    j.mining_target = None;
                    j.builder_target = None;
                    j.layer_target = None;
                    j.plan = None;
                    j.plan_command = -1;
                    j.goto = false;
                }
                if let Some(x) = c["dead"].as_bool() {
                    world.ship_mut(id).unwrap().fraction = if x { 0.0 } else { 1.0 };
                }
                if let Some(x) = c.get("rockOre") {
                    let r = self.jobs.rock_mut(c["rock"].as_u64().unwrap()).unwrap();
                    r.ore = f(x) / r.ore_max * r.ore_max;
                }
            }
            _ => orders.apply(dock, transit, c),
        }
    }
    // C# proof dumps keep original Ship references after sector removal.
    // Observe retained H43 records without restoring world membership.
    pub fn dump_transit(&self, dock: &Driver, transit: &transit::DriverTransit) {
        for s in &dock.world.ships {
            let f = transit.transit.flight(s.id).unwrap();
            let a = f.ripcord;
            dock.trace.borrow_mut().add(format!(
                "transit|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}",
                s.id,
                u8::from(f.npc),
                f.warp_state as u8,
                db(f.next_warp),
                f.arrival,
                f.intended,
                f.guard_blocks,
                a.map_or(-1, |a| a.kind.object_type()),
                a.map_or(-1, |a| a.wire_id as i64),
                a.map_or(-1, |a| a.sector),
                fb(f.time_left),
                u8::from(f.flag)
            ));
        }
    }
    pub fn dump(&self, dock: &Driver) {
        let mut trace = dock.trace.borrow_mut();
        for j in &self.jobs.jobs {
            let s = dock.world.ships.iter().find(|s| s.id == j.ship).unwrap();
            let eq = &s.equipment;
            let id = |x: Option<u64>| x.map(|x| x as i64).unwrap_or(-1);
            trace.add(format!("job|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}",j.ship,fb(j.ore),id(j.mining_target),id(j.mining),u8::from(j.is_mining),id(j.builder_target),id(j.layer_target),id(j.plan),j.plan_command,id(j.accepted),j.accepted_command,u8::from(j.building),u8::from(j.drilling),id(s.station),u8::from(s.dead()),u8::from(s.live&&s.sector.is_some_and(|sector|dock.world.members(sector).contains(&s.id))),fb(j.rate),fb(j.capacity),fb(j.value),fb(eq.inputs.controls.axes[0]),fb(eq.inputs.controls.axes[1]),fb(eq.inputs.controls.axes[2]),fb(eq.inputs.controls.throttle),eq.ammo,fb(eq.fuel),eq.parts.len(),dock.random.draws));
            trace.add(format!(
                "lay-goal|{}|{}|{}|{}",
                j.ship,
                j.lay.map(|g| g.sector).unwrap_or(-1),
                j.lay.map(|g| vb(g.position)).unwrap_or("none".into()),
                j.lay.map(|g| fb(g.reach)).unwrap_or("none".into())
            ));
        }
        for r in &self.jobs.rocks {
            trace.add(format!(
                "rock|{}|{}|{}|{}|{}",
                r.id,
                fb(r.ore),
                u8::from(r.effect.is_some()),
                r.replacement.map(|x| x as i64).unwrap_or(-1),
                u8::from(r.live)
            ));
        }
        let mut effects = self.archive.clone();
        for e in &self.jobs.effects {
            if let Some(slot) = effects.iter_mut().find(|old| old.id == e.id) {
                *slot = e.clone();
            } else {
                effects.push(e.clone());
            }
        }
        effects.sort_by_key(|e| e.id);
        for e in effects {
            trace.add(format!(
                "effect|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}",
                e.builder,
                e.rock,
                e.id,
                db(e.start),
                db(e.completion),
                vb(e.phase.position),
                fb(e.phase.radius),
                fb(e.phase.alpha),
                fb(e.phase.inner),
                fb(e.phase.outer),
                u8::from(e.completed),
                u8::from(e.terminated)
            ));
        }
        for (id, money) in &self.host.money {
            trace.add(format!("treasury|{id}|{money}"));
        }
        for s in &dock.world.stations {
            if self.initial_stations.contains(&s.id) {
                continue;
            }
            let e = self
                .jobs
                .effects
                .iter()
                .find(|e| self.jobs.rock(e.rock).unwrap().replacement == Some(s.id))
                .unwrap();
            let r = self.jobs.rock(e.rock).unwrap();
            let percent =
                allegiance_server::wire::compact::Percent::from_fraction(r.fraction).raw();
            trace.add(format!(
                "replacement|{}|{}|{}|{}|{}|{}|{}|{}|0|{}|{}|{}",
                s.id,
                e.station_type.id,
                s.side,
                s.sector,
                vb(s.position),
                fb(r.fraction),
                fb(0.0),
                percent,
                crate::driver::ob(s.orientation),
                fb(s.radius),
                s.capabilities
            ));
        }
    }
}
pub fn run(root: &Value) -> String {
    let mut dock = Driver::new(root);
    let mut transit = transit::DriverTransit::new(root, &mut dock);
    let mut orders = orders::Orders::new(root, &dock);
    let mut econ = Economy::new(root, &mut dock);
    for c in root["steps"].as_array().unwrap() {
        econ.apply(&mut dock, &mut transit, &mut orders, c);
        econ.dump(&dock);
        dock.trace.borrow_mut().tick += 1;
    }
    let out = std::mem::take(&mut dock.trace.borrow_mut().out);
    let keep = [
        "job",
        "lay-goal",
        "rock",
        "effect",
        "treasury",
        "replacement",
        "ore-report",
        "payday",
        "sale",
        "draw",
        "single",
        "deploy",
        "layer-kill",
        "built",
        "build-start",
        "build-stop",
    ];
    out.lines()
        .filter(|line| keep.contains(&line.split('|').nth(1).unwrap()))
        .map(|s| format!("{s}\n"))
        .collect()
}
