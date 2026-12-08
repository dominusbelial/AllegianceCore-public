#![allow(dead_code)]
use allegiance_server::{
    collision::broadphase::{Collider, Kind},
    data::{
        core_parts::{Constants, F32, Hull, Part},
        cvh::{Bay, Plane},
        net_random::NetRandom,
    },
    sim::{
        dock::{self, Event, Scratch, Ship, Site, Station, World, approach},
        equipment,
        fire::SpreadRandom,
        motion::{self, Orientation, Vector},
    },
};
use serde_json::Value;
use std::{cell::RefCell, fmt::Write, rc::Rc};
pub fn f(v: &Value) -> f32 {
    f32::from_bits(v.as_u64().unwrap() as u32)
}
pub fn d(v: &Value) -> f64 {
    f64::from_bits(u64::from_str_radix(v.as_str().unwrap(), 16).unwrap())
}
pub fn v(v: &Value) -> Vector {
    Vector(std::array::from_fn(|k| f(&v[k])))
}
pub fn literal(v: &Value) -> Vector {
    Vector(std::array::from_fn(|k| v[k].as_f64().unwrap() as f32))
}
pub fn hex(s: &str) -> Vec<u8> {
    (0..s.len())
        .step_by(2)
        .map(|i| u8::from_str_radix(&s[i..i + 2], 16).unwrap())
        .collect()
}
pub fn fb(v: f32) -> String {
    format!("{:08x}", v.to_bits())
}
pub fn db(v: f64) -> String {
    format!("{:016x}", v.to_bits())
}
pub fn vb(v: Vector) -> String {
    format!("{}|{}|{}", fb(v.0[0]), fb(v.0[1]), fb(v.0[2]))
}
pub fn ob(o: Orientation) -> String {
    o.0.iter()
        .map(|&r| vb(Vector(r)))
        .collect::<Vec<_>>()
        .join("|")
}
pub fn bay(b: &Value) -> Bay {
    let mut out = Bay {
        scale: 1.0,
        launches: Vec::new(),
        lands: Vec::new(),
        planes: Vec::new(),
        capital_land_slots: b["capitals"].as_u64().unwrap() as usize,
    };
    for slot in b["lands"].as_array().unwrap() {
        let start = out.planes.len();
        for p in slot.as_array().unwrap() {
            out.planes.push(Plane {
                position: literal(&p[0]).0,
                direction: literal(&p[1]).0,
            });
        }
        out.lands.push(start..out.planes.len());
    }
    for p in b["launches"].as_array().unwrap() {
        out.launches.push(Plane {
            position: literal(&p[0]).0,
            direction: literal(&p[1]).0,
        });
    }
    out
}
#[derive(Default)]
pub struct Trace {
    pub tick: usize,
    pub out: String,
    pub enabled: bool,
}
type Shared = Rc<RefCell<Trace>>;
impl Trace {
    pub fn add(&mut self, s: impl std::fmt::Display) {
        if self.enabled {
            writeln!(self.out, "{}|{s}", self.tick).unwrap();
        }
    }
}
pub struct Random {
    pub rng: NetRandom,
    pub draws: usize,
    trace: Shared,
}
impl SpreadRandom for Random {
    fn next_double(&mut self) -> f64 {
        let x = self.rng.next_double();
        self.draws += 1;
        self.trace
            .borrow_mut()
            .add(format!("draw|{}|{}", self.draws, db(x)));
        x
    }
}
pub struct Host {
    hulls: Vec<Hull>,
    pending: Vec<(u64, u64, bool)>,
    docking: bool,
    pub trace: Shared,
    pub pod: Hull,
    pub station_bays: Vec<(u64, Bay)>,
    pub carrier_bays: Vec<(u64, Bay)>,
    pub parts: Vec<Part>,
    pub allies: Vec<(i16, i16)>,
    pub probe_allies: Vec<(i16, i16)>,
    pub ff: bool,
    pub expires_dock: bool,
}
impl Site for Host {
    fn lifepod(&self, _: Option<i16>) -> Option<&Hull> {
        Some(&self.pod)
    }
    fn friendly(&self, a: i16, b: i16) -> bool {
        a == b || self.allies.contains(&(a, b)) || self.allies.contains(&(b, a))
    }
    fn probe_allied(&self, a: i16, b: i16) -> bool {
        a == b || self.probe_allies.contains(&(a, b)) || self.probe_allies.contains(&(b, a))
    }
    fn friendly_fire(&self) -> bool {
        self.ff
    }
    fn event(&mut self, w: &mut World, e: Event) {
        if matches!(e, Event::Dock { .. }) {
            self.docking = true;
        } else if matches!(e, Event::Landing { .. }) {
            self.docking = false;
        }
        let s = match e {
            Event::Allied { ship, station, pod } => {
                format!("allied|{ship}|{station}|{}", u8::from(pod))
            }
            Event::Denied {
                ship,
                target,
                reason,
            } => format!("deny|{ship}|{target}|{reason:?}"),
            Event::Hull { ship } => format!("hull|{ship}"),
            Event::RemovedParts { ship } => format!("removed|{ship}"),
            Event::Passenger {
                parent,
                child,
                added,
            } => format!("passenger|{parent}|{child}|{}", u8::from(added)),
            Event::Gunner {
                parent,
                child,
                mount,
            } => format!("gunner|{parent}|{}|{mount}", child.map_or(-1, |i| i as i64)),
            Event::Board {
                ship,
                parent,
                turret,
            } => format!("board|{ship}|{parent}|{}", turret.unwrap_or(-1)),
            Event::Leave { ship, parent } => format!("leave|{ship}|{parent}"),
            Event::Promote { ship, parent } => format!("promote|{ship}|{parent}"),
            Event::Dock { ship, station } => format!("dock|{ship}|{station}"),
            Event::Membership { ship, station } => {
                format!("membership|{ship}|{}", station.map_or(-1, |i| i as i64))
            }
            Event::Eject {
                ship,
                position,
                velocity,
                forward,
            } => format!(
                "eject|{ship}|{}|{}|{}",
                vb(position),
                vb(velocity),
                vb(forward)
            ),
            Event::PodExpire { ship, now } => format!("pod-expire|{ship}|{}", db(now)),
            Event::RescueAttempt { pod, rescuer } => {
                format!("rescue-attempt|{pod}|{}", rescuer.map_or(-1, |i| i as i64))
            }
            Event::Rescue { pod, rescuer } => {
                format!("rescue|{pod}|{}", rescuer.map_or(-1, |i| i as i64))
            }
            Event::Landing { lander, carrier } => format!("landing|{lander}|{carrier}"),
            Event::Relaunch {
                lander,
                carrier,
                slot,
            } => format!("relaunch|{lander}|{carrier}|{slot}"),
            Event::Mounted { ship, part, mount } => format!("mounted|{ship}|{part}|{mount}"),
            Event::ResetWarp { .. }
            | Event::Launch { .. }
            | Event::Move { .. }
            | Event::Capture { .. } => return,
        };
        self.trace.borrow_mut().add(s);
        if let Event::Mounted { ship, part, mount } = e
            && let Some(s) = w.ship(ship)
        {
            let p = if (mount as i8) < 0 {
                s.equipment.cargo[(-(mount as i8 as i32) - 1) as usize].as_ref()
            } else {
                s.equipment
                    .parts
                    .iter()
                    .rev()
                    .find(|p| p.part_id == part && p.mount_id == mount)
            };
            if let Some(p) = p {
                self.trace.borrow_mut().add(format!(
                    "mounted-state|{ship}|{part}|{mount}|{}|{}|{}",
                    p.amount,
                    fb(p.mounted_fraction),
                    db(p.time_loaded)
                ));
            }
        }
    }
    fn restock(&mut self, w: &mut World, id: u64) {
        let Some(s) = w.ship_mut(id) else {
            return;
        };
        if self.docking && !s.peer {
            return;
        }
        for i in (0..s.equipment.parts.len()).rev() {
            if let Some(row) = self
                .parts
                .iter()
                .find(|r| r.part_id == s.equipment.parts[i].part_id)
            {
                let amount = if row.price == 0 {
                    i16::MAX as i32
                } else {
                    s.equipment.parts[i].amount as i32
                };
                s.equipment.parts[i].amount = s.equipment.clamp_part_amount(row, amount);
            }
        }
        s.equipment.ammo = s.equipment.hull.max_ammo;
        s.equipment
            .set_fuel(s.equipment.hull.max_fuel.value() as i16 as f32);
        s.equipment.energy = s.equipment.effective_max_energy();
        s.fraction = 1.0;
        s.equipment.shield_fraction = 1.0;
    }
    fn dock_complete(&mut self, w: &mut World, id: u64, station: u64, action: Option<bool>) {
        if let Some(pod) = action
            && w.ship(id).is_some_and(|s| s.peer)
        {
            self.pending.push((id, station, pod));
        }
    }
    fn redirect_hull(&self, _: &World, _: u64, _: u64) -> Option<&Hull> {
        dock::free_home_hull(&self.hulls, |_| true)
    }
    fn expire(&mut self, w: &mut World, id: u64, now: f64) {
        if self.expires_dock
            && let Some(home) = w.home(id)
        {
            w.place_at_station(id, home, now, self);
        }
    }
    fn station_inside(&self, w: &World, id: u64, station: u64) -> Option<bool> {
        let b = &self.station_bays.iter().find(|b| b.0 == station)?.1;
        let s = w.ship(id)?;
        let st = w.station(station)?;
        let mut body = Collider::new(
            id,
            Kind::Ship,
            s.position,
            s.equipment.kinematics.velocity,
            None,
            s.radius(),
            false,
        );
        body.orientation = s.equipment.kinematics.orientation;
        Some(dock::geometry::station_inside(
            b,
            st.position,
            st.orientation,
            &body,
            None,
            s.has(dock::FIGHTER),
        ))
    }
    fn carrier_inside(&self, w: &World, lander: u64, carrier: u64) -> bool {
        let Some((_, bay)) = self.carrier_bays.iter().find(|b| b.0 == carrier) else {
            return false;
        };
        let l = w.ship(lander).unwrap();
        let c = w.ship(carrier).unwrap();
        dock::geometry::carrier_inside(
            bay,
            c.position,
            c.equipment.kinematics.velocity,
            c.equipment.kinematics.orientation,
            l.position,
            l.equipment.kinematics.velocity,
            l.radius(),
            0.0,
        )
    }
}
pub struct Driver {
    probes: Vec<dock::RescueProbe>,
    sector_count: i16,
    exit_speed: f32,
    pub world: World,
    pub host: Host,
    pub random: Random,
    pub scratch: Scratch,
    pub trace: Shared,
}
impl Driver {
    pub fn new(root: &Value) -> Self {
        let trace = Rc::new(RefCell::new(Trace {
            enabled: false,
            ..Default::default()
        }));
        let mut random = Random {
            rng: NetRandom::new(root["seed"].as_i64().unwrap() as i32),
            draws: 0,
            trace: trace.clone(),
        };
        let constants = Constants::decode(&hex(root["constants"].as_str().unwrap())).unwrap();
        let ga = std::array::from_fn(|i| F32(root["ga"][i].as_u64().unwrap() as u32));
        let mut world = World::default();
        world.mission_time = 1000.0;
        world.downed_shield = constants.float_constants[5].value();
        world.sectors = (0..root["sectorCount"].as_i64().unwrap_or(2) as i16)
            .map(|i| (i, Vec::new()))
            .collect();
        let mut parts = Vec::new();
        for row in root["ships"].as_array().unwrap() {
            let hull = Hull::decode(&hex(row["hull"].as_str().unwrap())).unwrap();
            let eq = equipment::Ship::new(
                hull,
                equipment::Env::new(&constants.float_constants, Some(&ga)),
                1000.0,
            );
            let mut s = Ship::new(row["id"].as_u64().unwrap(), eq);
            s.equipment.inputs.controls.throttle = -1.0;
            s.endurance = constants.float_constants[31].value() as f64;
            s.mission = Some(1);
            s.sector = Some(row["sector"].as_i64().unwrap() as i16);
            s.side = row["side"].as_i64().map(|x| x as i16);
            s.peer = row["peer"].as_bool().unwrap();
            s.admin = row["admin"].as_bool().unwrap();
            s.station = row["station"].as_u64();
            let p = &row["pose"];
            s.position = Vector(std::array::from_fn(|k| f(&p[k])));
            s.equipment.kinematics.velocity = Vector(std::array::from_fn(|k| f(&p[k + 3])));
            s.equipment.kinematics.orientation = Orientation(std::array::from_fn(|k| {
                std::array::from_fn(|j| f(&p[6 + k * 3 + j]))
            }));
            s.equipment.kinematics.turn_rates = std::array::from_fn(|k| f(&p[15 + k]));
            for pr in row["parts"].as_array().unwrap() {
                let part = Part::decode(&hex(pr["part"].as_str().unwrap())).unwrap();
                s.equipment.mount_part(
                    &part,
                    pr["amount"].as_i64().unwrap() as i32,
                    pr["mount"].as_u64().unwrap() as u8,
                    pr["fraction"].as_u64().unwrap() as i32,
                );
                if !parts.iter().any(|p: &Part| p.part_id == part.part_id) {
                    parts.push(part);
                }
            }
            if !row["fraction"].is_null() {
                s.fraction = f(&row["fraction"]);
            }
            if !row["shield"].is_null() {
                s.equipment.shield_fraction = f(&row["shield"]);
            }
            if !row["energy"].is_null() {
                s.equipment.energy = f(&row["energy"]);
            }
            if !row["ammo"].is_null() {
                s.equipment.set_ammo(row["ammo"].as_i64().unwrap() as i32);
            }
            if !row["fuel"].is_null() {
                s.equipment.set_fuel(f(&row["fuel"]));
            }
            world.register(s);
        }
        let mut station_bays = Vec::new();
        for row in root["stations"].as_array().unwrap() {
            let ty = hex(row["type"].as_str().unwrap());
            let fl = |offset| f32::from_le_bytes(ty[offset..offset + 4].try_into().unwrap());
            let si = |offset| i16::from_le_bytes(ty[offset..offset + 2].try_into().unwrap());
            let id = row["id"].as_u64().unwrap();
            world.stations.push(Station {
                id,
                mission: 1,
                sector: row["sector"].as_i64().unwrap() as i16,
                side: row["side"].as_i64().unwrap() as i16,
                position: v(&row["position"]),
                orientation: Orientation::default(),
                radius: fl(392),
                capabilities: si(452),
                shield: 1.0,
                dead: false,
                resolved: true,
                launch_position: 0,
                last_launch: f64::NEG_INFINITY,
            });
            if !row["geometry"].is_null() {
                station_bays.push((id, bay(&row["geometry"])));
            }
        }
        let mut carrier_bays = Vec::new();
        if let Some(bays) = root["carrierBays"].as_array() {
            for b in bays {
                carrier_bays.push((b["id"].as_u64().unwrap(), bay(&b["geometry"])));
            }
        }
        let allies = root["allies"].as_array().map_or(Vec::new(), |x| {
            x.iter()
                .map(|x| (x[0].as_i64().unwrap() as i16, x[1].as_i64().unwrap() as i16))
                .collect()
        });
        struct ProbeBirth<'a>(&'a mut Random);
        impl allegiance_server::sim::expendable::Site for ProbeBirth<'_> {
            fn target(&self, _: u64) -> Option<allegiance_server::sim::expendable::Target> {
                None
            }
            fn target_at(&self, _: usize) -> Option<allegiance_server::sim::expendable::Target> {
                None
            }
            fn random(&mut self) -> f64 {
                self.0.next_double()
            }
        }
        let mut probes = Vec::new();
        if let Some(rows) = root["probes"].as_array() {
            for row in rows {
                let record = allegiance_server::data::records::Probe::decode(&hex(row["row"]
                    .as_str()
                    .unwrap()))
                .unwrap();
                let kind = allegiance_server::sim::expendable::ProbeType::from(&record);
                let p = allegiance_server::sim::expendable::Probe::new(
                    row["id"].as_u64().unwrap(),
                    kind,
                    v(&row["position"]),
                    None,
                    row["side"].as_i64().map(|s| s as i16),
                    0,
                    1000.0,
                    1000.0,
                    &mut ProbeBirth(&mut random),
                );
                probes.push(dock::RescueProbe {
                    position: p.position,
                    radius: p.kind.base.radius,
                    side: p.side,
                    capabilities: p.kind.base.abilities,
                    sector: 0,
                    live: p.live,
                });
            }
        }
        let host = Host {
            hulls: root["ships"]
                .as_array()
                .unwrap()
                .iter()
                .map(|s| Hull::decode(&hex(s["hull"].as_str().unwrap())).unwrap())
                .chain(std::iter::once(
                    Hull::decode(&hex(root["lifepod"].as_str().unwrap())).unwrap(),
                ))
                .collect(),
            pending: Vec::new(),
            docking: false,
            trace: trace.clone(),
            pod: Hull::decode(&hex(root["lifepod"].as_str().unwrap())).unwrap(),
            station_bays,
            carrier_bays,
            parts,
            probe_allies: root["allyGroups"].as_array().map_or(Vec::new(), |rows| {
                rows.iter()
                    .map(|r| (r[0].as_i64().unwrap() as i16, r[1].as_i64().unwrap() as i16))
                    .collect()
            }),
            allies,
            ff: root["friendlyFire"].as_bool().unwrap_or(false),
            expires_dock: false,
        };
        trace.borrow_mut().enabled = true;
        Self {
            probes,
            sector_count: root["sectorCount"].as_i64().unwrap_or(2) as i16,
            exit_speed: constants.float_constants[4].value(),
            world,
            host,
            random,
            scratch: Scratch::default(),
            trace,
        }
    }
    pub fn apply(&mut self, c: &Value) {
        let w = &mut self.world;
        let host = &mut self.host;
        let now = if c["now"].is_null() {
            1000.0
        } else {
            d(&c["now"])
        };
        w.mission_time = now;
        let id = c["id"].as_u64().unwrap_or(0);
        let target = c["target"].as_u64().unwrap_or(0);
        let mut result = match c["mode"].as_str().unwrap() {
            "board" => Some(("board", w.board(id, target, now, host))),
            "leave" => Some(("leave", w.leave(id, target, host))),
            "promote" => Some(("promote", w.promote(id, false, host))),
            "dock" => {
                w.dock_at(id, target, now, host);
                Some(("dock", w.ship(id).unwrap().station == Some(target)))
            }
            "rescue-pairs" => {
                self.scratch.rescue_pairs(w, 0, host);
                None
            }
            "probe-rescue" => {
                self.scratch
                    .probe_rescue_pairs(w, 0, f(&c["dt"]), &self.probes, host);
                None
            }
            "station-rescue" => {
                self.scratch.station_rescue_pairs(w, 0, host);
                None
            }
            "contact" => Some(("contact", self.scratch.contact_rescue(w, id, target, host))),
            "begin" => {
                self.scratch.begin_tick();
                None
            }
            "drain" => {
                self.scratch.drain(w, now, host);
                None
            }
            "eject" => {
                let s = w.ship_mut(id).unwrap();
                if s.parent.is_none() {
                    s.clear_loadout();
                    s.equipment.ammo = 0;
                    s.equipment.energy = 0.0;
                    s.equipment.set_fuel(0.0);
                }
                let p = w.ship(id).unwrap().position;
                let look = if target == 0 {
                    Some(Vector([10.0, 20.0, 30.0]))
                } else {
                    let target = w.ship(target).unwrap();
                    if target.sector == w.ship(id).unwrap().sector {
                        Some(target.position)
                    } else {
                        None
                    }
                };
                Some(("eject", w.eject(id, p, look, &mut self.random, host)))
            }
            "oxygen" => {
                host.expires_dock = c["dock"].as_bool().unwrap_or(false);
                let last = w.ship(id).unwrap().equipment.last_update;
                if now > last {
                    let docked = w.ship(id).is_some_and(|s| {
                        s.station.is_some()
                            || s.parent
                                .and_then(|p| w.ship(p))
                                .is_some_and(|p| p.station.is_some())
                    });
                    if docked {
                        let s = w.ship_mut(id).unwrap();
                        s.equipment.state_m = 0;
                        s.equipment.kinematics.velocity = Vector::ZERO;
                    } else if !w.oxygen(id, now, host) {
                        let s = w.ship_mut(id).unwrap();
                        let dt = (now - last) as f32;
                        let stats = motion::HullStats::from_hull(&s.equipment.hull, [1.0; 4]);
                        s.equipment.inputs.hull = stats;
                        s.equipment.inputs.controls.throttle = -1.0;
                        s.equipment.inputs.state_m = s.equipment.state_m;
                        motion::step(&s.equipment.inputs, &mut s.equipment.kinematics, dt);
                        s.position = s.position + s.equipment.kinematics.velocity * dt;
                        s.equipment.tick(now);
                    }
                    w.ship_mut(id).unwrap().equipment.last_update = now;
                }
                None
            }
            "relaunch" => {
                let b = host
                    .carrier_bays
                    .iter()
                    .position(|b| b.0 == target)
                    .map(|i| host.carrier_bays.remove(i));
                let speed = self.exit_speed;
                w.relaunch(
                    id,
                    target,
                    b.as_ref().map(|b| &b.1),
                    speed,
                    &mut self.random,
                    host,
                );
                if let Some(b) = b {
                    host.carrier_bays.push(b);
                }
                None
            }
            "home" => {
                self.trace
                    .borrow_mut()
                    .add(format!("home|{id}|{}", w.home(id).map_or(-1, |s| s as i64)));
                None
            }
            "remove-station" => {
                let before = w.stations.len();
                w.stations.retain(|s| s.id != target);
                Some(("remove-station", w.stations.len() != before))
            }
            "station-state" => {
                let st = w.stations.iter_mut().find(|s| s.id == target).unwrap();
                if c.get("resolved").is_some() {
                    st.resolved = c["resolved"].as_bool().unwrap();
                }
                if c.get("shield").is_some() {
                    st.shield = f(&c["shield"]);
                }
                None
            }
            "station-garage" => {
                let inside = host.station_inside(w, id, target).unwrap();
                self.trace
                    .borrow_mut()
                    .add(format!("garage|{id}|{target}|{}", u8::from(inside)));
                None
            }
            "carrier-garage" => {
                let inside = host.carrier_inside(w, id, target);
                self.trace
                    .borrow_mut()
                    .add(format!("garage|{id}|{target}|{}", u8::from(inside)));
                None
            }
            "undock" => {
                let station = w.ship(id).and_then(|s| s.station).unwrap();
                let b = host
                    .station_bays
                    .iter()
                    .position(|b| b.0 == station)
                    .map(|i| host.station_bays.remove(i));
                w.undock(
                    id,
                    b.as_ref().map(|b| &b.1),
                    now,
                    self.exit_speed,
                    &mut self.random,
                    host,
                );
                if let Some(b) = b {
                    host.station_bays.push(b);
                }
                None
            }
            "set" => {
                if let Some(sector) = c["sector"].as_i64() {
                    w.move_to(id, sector as i16, host);
                }
                if let Some(mission) = c["mission"].as_bool() {
                    w.ship_mut(id).unwrap().mission = if mission { Some(1) } else { None };
                }
                if c.get("station").is_some() {
                    let st = c["station"].as_u64();
                    w.ship_mut(id).unwrap().set_station(st, now);
                    host.event(
                        w,
                        Event::Membership {
                            ship: id,
                            station: st,
                        },
                    );
                }
                let s = w.ship_mut(id).unwrap();
                if let Some(parts) = c["partState"].as_array() {
                    for row in parts {
                        let pid = row["part"].as_i64().unwrap() as i16;
                        if let Some(p) = s
                            .equipment
                            .parts
                            .iter_mut()
                            .chain(s.equipment.cargo.iter_mut().flatten())
                            .find(|p| p.part_id == pid)
                        {
                            p.mounted_fraction = f(&row["fraction"]);
                            p.time_loaded = d(&row["loaded"]);
                        }
                    }
                }
                if c.get("side").is_some() {
                    s.side = c["side"].as_i64().map(|s| s as i16);
                }
                if c.get("position").is_some() {
                    s.position = v(&c["position"]);
                }
                if c.get("velocity").is_some() {
                    s.equipment.kinematics.velocity = v(&c["velocity"]);
                }
                if c.get("lastLaunch").is_some() {
                    s.last_launch = d(&c["lastLaunch"]);
                }
                if c.get("lastWarp").is_some() {
                    s.last_warp = d(&c["lastWarp"]);
                }
                if c.get("afterburnerActive").is_some() {
                    s.equipment.afterburner.as_mut().unwrap().active =
                        c["afterburnerActive"].as_bool().unwrap();
                }
                if c.get("afterburnerPower").is_some() {
                    s.equipment.afterburner.as_mut().unwrap().power = f(&c["afterburnerPower"]);
                }
                if c.get("fraction").is_some() {
                    s.fraction = f(&c["fraction"]);
                }
                if c.get("shield").is_some() {
                    s.equipment.shield_fraction = f(&c["shield"]);
                }
                if c.get("energy").is_some() {
                    s.equipment.energy = f(&c["energy"]);
                }
                if c.get("ammo").is_some() {
                    s.equipment.set_ammo(c["ammo"].as_i64().unwrap() as i32);
                }
                if c.get("fuel").is_some() {
                    s.equipment.set_fuel(f(&c["fuel"]));
                }
                None
            }
            "math" => {
                math_case(c, &self.trace);
                None
            }
            "approach" => {
                let bays = c["bays"]
                    .as_array()
                    .unwrap()
                    .iter()
                    .map(|b| approach::Bay {
                        center: literal(&b[0]),
                        direction: literal(&b[1]),
                    })
                    .collect::<Vec<_>>();
                let p = v(&c["position"]);
                let distance = f(&c["distance"]);
                let step = approach::station(
                    approach::Approach {
                        position: p,
                        velocity: Vector::ZERO,
                        orientation: Orientation::default(),
                        target: Vector::ZERO,
                        distance_rest: distance,
                        position_rest: v(&c["rest"]),
                        radius: 30.0,
                        yaw_rate: f(&c["yaw"]),
                        pitch_rate: 0.0,
                        experimental: false,
                        preference: c["preference"].as_i64().unwrap() as i32,
                    },
                    &bays,
                    bays.len(),
                );
                self.trace.borrow_mut().add(format!(
                    "approach|{}|{}|{}|{}",
                    step.mask,
                    step.bay,
                    vb(step.goal),
                    vb(step.facing)
                ));
                let ctrl = approach::steer(
                    step,
                    p,
                    Orientation::default(),
                    Vector::ZERO,
                    distance,
                    2.0,
                    0.033,
                    2.0,
                    None,
                );
                self.trace.borrow_mut().add(format!(
                    "steer|{}|{}|{}|{}",
                    fb(ctrl.axes[0]),
                    fb(ctrl.axes[1]),
                    fb(ctrl.axes[2]),
                    fb(ctrl.throttle)
                ));
                None
            }
            x => panic!("unknown {x}"),
        };
        while !host.pending.is_empty() {
            let (ship, station, pod) = host.pending.remove(0);
            if pod {
                w.rehome_allied_pod(ship, host);
            } else {
                let b = host
                    .station_bays
                    .iter()
                    .position(|b| b.0 == station)
                    .map(|i| host.station_bays.remove(i));
                w.undock(
                    ship,
                    b.as_ref().map(|b| &b.1),
                    now,
                    self.exit_speed,
                    &mut self.random,
                    host,
                );
                if let Some(b) = b {
                    host.station_bays.push(b);
                }
            }
        }
        if let Some((kind, ok)) = &mut result
            && *kind == "dock"
        {
            *ok = w.ship(id).is_some_and(|s| s.station == Some(target));
        }
        if let Some((kind, ok)) = result {
            self.trace
                .borrow_mut()
                .add(format!("result|{kind}|{}", u8::from(ok)));
        }
    }
    pub fn dump(&self) {
        let w = &self.world;
        let mut t = self.trace.borrow_mut();
        t.add(format!("rng|{}", self.random.draws));
        for s in &w.ships {
            let eq = &s.equipment;
            t.add(
                vec![
                    "ship".to_string(),
                    s.id.to_string(),
                    u8::from(s.mission.is_some()).to_string(),
                    s.sector.unwrap_or(-1).to_string(),
                    s.side.unwrap_or(-1).to_string(),
                    s.station.map_or(-1, |x| x as i64).to_string(),
                    s.parent.map_or(-1, |x| x as i64).to_string(),
                    s.turret.unwrap_or(-1).to_string(),
                    eq.hull.hull_id.to_string(),
                    vb(s.position),
                    vb(eq.kinematics.velocity),
                    ob(eq.kinematics.orientation),
                    vb(Vector(eq.kinematics.turn_rates)),
                    vb(Vector(eq.inputs.controls.axes)),
                    fb(eq.inputs.controls.throttle),
                    fb(s.fraction),
                    fb(eq.shield_fraction),
                    fb(eq.energy),
                    (eq.ammo as u16).to_string(),
                    fb(eq.fuel),
                    eq.state_m.to_string(),
                    db(s.last_dock),
                    db(s.last_launch),
                    db(s.last_warp),
                    s.deadline.map_or("none".into(), db),
                    db(eq.last_update),
                    s.next_launch_slot.to_string(),
                ]
                .join("|"),
            );
            t.add(format!(
                "runtime|{}|{}|{}|{}|{}|{}|{}|{}",
                s.id,
                fb(eq.cloaking),
                u8::from(eq.cloak_active),
                fb(eq.cloak_level),
                u8::from(eq.afterburner.is_some_and(|a| a.active)),
                fb(eq.afterburner.map_or(0.0, |a| a.power)),
                db(eq.time_reload_ammo),
                db(eq.time_reload_fuel)
            ));
            t.add(format!(
                "children|{}|{}",
                s.id,
                s.children
                    .iter()
                    .map(u64::to_string)
                    .collect::<Vec<_>>()
                    .join(",")
            ));
            for p in &eq.parts {
                t.add(format!(
                    "part|{}|{}|{}|{}|{}|{}",
                    s.id,
                    p.part_id,
                    p.mount_id,
                    p.amount,
                    fb(p.mounted_fraction),
                    db(p.time_loaded)
                ));
                if let Some(wep) = p.weapon {
                    let gunner = s
                        .gunners
                        .iter()
                        .find(|g| g.0 == p.mount_id)
                        .map_or(-1, |g| g.1 as i64);
                    t.add(format!(
                        "weapon|{}|{}|{}|{}|{}|{}|{}",
                        s.id,
                        p.mount_id,
                        gunner,
                        db(wep.next_fire),
                        u8::from(wep.active),
                        u8::from(wep.firing_shot),
                        u8::from(wep.firing_burst)
                    ));
                }
            }
            for (k, p) in eq.cargo.iter().enumerate() {
                if let Some(p) = p {
                    t.add(format!(
                        "cargo|{}|{}|{}|{}|{}|{}",
                        s.id,
                        k,
                        p.part_id,
                        p.amount,
                        fb(p.mounted_fraction),
                        db(p.time_loaded)
                    ));
                }
            }
        }
        for st in w
            .sectors
            .iter()
            .flat_map(|(sector, _)| w.stations.iter().filter(move |st| st.sector == *sector))
        {
            t.add(format!(
                "station|{}|{}|{}|{}|{}",
                st.id,
                st.side,
                st.sector,
                st.launch_position,
                db(st.last_launch)
            ));
        }
        for sector in 0..self.sector_count {
            t.add(format!(
                "members|{}|{}",
                sector,
                w.members(sector)
                    .iter()
                    .map(u64::to_string)
                    .collect::<Vec<_>>()
                    .join(",")
            ));
        }
    }
}
pub fn run(root: &Value) -> String {
    let mut d = Driver::new(root);
    for (tick, c) in root["steps"].as_array().unwrap().iter().enumerate() {
        d.trace.borrow_mut().tick = tick;
        d.apply(c);
        d.dump();
    }

    std::mem::take(&mut d.trace.borrow_mut().out)
}
fn math_case(c: &Value, trace: &Shared) {
    let o = Orientation(std::array::from_fn(|k| {
        std::array::from_fn(|j| f(&c["basis"][k * 3 + j]))
    }));
    let t = &c["turn"];
    let turn = approach::Turn {
        mass: f(&t[0]),
        max_speed: f(&t[1]),
        max_yaw: f(&t[2]),
        max_pitch: f(&t[3]),
        torque_yaw: f(&t[4]),
        torque_pitch: f(&t[5]),
        rate_yaw: f(&t[6]),
        rate_pitch: f(&t[7]),
        thrust: f(&t[8]),
    };
    let s = approach::Step {
        mask: c["mask"].as_u64().unwrap() as u32,
        bay: 0,
        goal: v(&c["goal"]),
        facing: v(&c["facing"]),
    };
    let velocity = v(&c["velocity"]);
    let result = approach::steer(
        s,
        Vector::ZERO,
        o,
        velocity,
        f(&c["rest"]),
        2.0,
        f(&c["dt"]),
        2.0,
        Some(turn),
    );
    let x = &c["stop"];
    trace.borrow_mut().add(format!(
        "stopping|{}",
        fb(approach::stopping_distance(
            f(&x[0]),
            f(&x[1]),
            f(&x[2]),
            f(&x[3]),
            f(&x[4])
        ))
    ));
    trace.borrow_mut().add(format!(
        "math-steer|{}|{}|{}|{}|{}|{}",
        fb(result.axes[0]),
        fb(result.axes[1]),
        fb(result.axes[2]),
        fb(result.throttle),
        approach::movement_buttons(s, Vector::ZERO, o, velocity, turn),
        fb(approach::cos_forward2(o, s.facing))
    ));
}
