use crate::driver::{Driver, d, db, f, fb, hex, v, vb};
use allegiance_server::{
    data::records,
    sim::{
        dock::World,
        transit::{self, Anchor, Event, Flight, Probe, Site, Transit, Use, Warp, WarpState},
    },
};
use serde_json::Value;
type SharedTrace = std::rc::Rc<std::cell::RefCell<crate::driver::Trace>>;
struct Random<'a> {
    random: &'a mut crate::driver::Random,
    trace: SharedTrace,
}
impl allegiance_server::sim::fire::SpreadRandom for Random<'_> {
    fn next_double(&mut self) -> f64 {
        self.random.next_double()
    }
}
impl transit::Random for Random<'_> {
    fn next_single(&mut self) -> f32 {
        let x = self.random.rng.next_single();
        self.random.draws += 1;
        self.trace
            .borrow_mut()
            .add(format!("single|{}|{}", self.random.draws, fb(x)));
        x
    }
}
pub struct Host<'a> {
    pub trace: SharedTrace,
    pub allies: &'a [(i16, i16)],
    pub groups: &'a [(i16, i16)],
    pub bays: &'a [(u64, allegiance_server::data::cvh::Bay)],
    pub action: Use,
}
impl Site for Host<'_> {
    fn friendly(&self, a: i16, b: i16) -> bool {
        a == b
            || self.allies.contains(&(a, b))
            || self.allies.contains(&(b, a))
            || self.allied(a, b)
    }
    fn allied(&self, a: i16, b: i16) -> bool {
        a == b || self.groups.contains(&(a, b)) || self.groups.contains(&(b, a))
    }
    fn event(&mut self, _t: &mut Transit, _w: &mut World, e: Event) {
        let s = match e {
            Event::Approach { ship, warp, goal } => format!(
                "approach|{ship}|{}|{}",
                warp.unwrap_or(-1),
                goal.map_or("none".into(), vb)
            ),
            Event::EnterAleph { ship, warp } => format!("enter-aleph|{ship}|{warp}"),
            Event::ExitPlacement {
                ship,
                warp,
                error,
                roll,
            } => format!("exit-placement|{ship}|{warp}|{}|{}", fb(error), fb(roll)),
            Event::Leave { ship, sector } => format!("sector-leave|{ship}|{sector}"),
            Event::Enter { ship, sector } => format!("sector-enter|{ship}|{sector}"),
            Event::Warped { ship, from, to } => format!("warped|{ship}|{from}|{to}"),
            Event::ChangeCluster { ship, from, to } => {
                format!("change-cluster|{ship}|{}|{to}", from.unwrap_or(-1))
            }
            Event::Start {
                ship,
                anchor,
                requested,
                first,
            } => format!(
                "ripcord-start|{ship}|{}|{}|{}|{requested}|{}",
                anchor.kind.object_type(),
                anchor.wire_id,
                anchor.sector,
                u8::from(first)
            ),
            Event::Cancel { ship } => format!("ripcord-cancel|{ship}"),
            Event::Teleport { ship, anchor } => format!(
                "ripcord-teleport|{ship}|{}|{}|{}",
                anchor.kind.object_type(),
                anchor.wire_id,
                anchor.sector
            ),
            Event::Abort { ship, reason } => format!("ripcord-abort|{ship}|{reason:?}"),
            Event::Denied { ship, reason } => format!("deny-transit|{ship}|{reason:?}"),
        };
        self.trace.borrow_mut().add(s);
    }
    fn launch(
        &mut self,
        w: &mut World,
        id: u64,
        station: u64,
        now: f64,
        speed: f32,
        rng: &mut impl transit::Random,
    ) {
        w.launch_pose(
            id,
            station,
            self.bays.iter().find(|b| b.0 == station).map(|b| &b.1),
            now,
            speed,
            rng,
        );
    }
    fn use_ripcord(&mut self, _t: &mut Transit, _w: &mut World, _ship: u64, _a: Anchor) -> Use {
        self.action
    }
}
pub struct DriverTransit {
    hulls: Vec<(u64, Vec<u8>)>,
    pub transit: Transit,
    pub scratch: transit::Scratch,
}
impl DriverTransit {
    pub fn new(root: &Value, dock: &mut Driver) -> Self {
        let mut t = Transit::default();
        t.sectors = dock.world.sectors.iter().map(|s| (s.0, 1000.0)).collect();
        t.reentry_guard = root["reentryGuard"].as_bool().unwrap_or(false);
        t.allow_allied = root["allowAllied"].as_bool().unwrap_or(false);
        t.seen_routing = root["seenRouting"].as_bool().unwrap_or(false);
        let constants =
            allegiance_server::data::core_parts::Constants::decode(&hex(root["constants"]
                .as_str()
                .unwrap()))
            .unwrap();
        t.exit_warp_speed = constants.float_constants[3].value();
        t.exit_station_speed = constants.float_constants[4].value();
        for r in root["ships"].as_array().unwrap() {
            let id = r["id"].as_u64().unwrap();
            let mut f = Flight::new(id);
            f.npc = r["npc"].as_bool().unwrap_or(false);
            f.ripcord_factor = f32::from_bits(root["ga"][20].as_u64().unwrap() as u32);
            t.register(f);
            if r["peer"].as_bool().unwrap() {
                t.peers.push(id);
            }
            if let Some(p) = r["pilot"].as_u64() {
                dock.world.ship_mut(id).unwrap().pilot_type = p as u8;
            }
        }
        if let Some(warps) = root["warps"].as_array() {
            for w in warps {
                t.warps.push(Warp {
                    id: w["id"].as_i64().unwrap() as i16,
                    sector: w["sector"].as_i64().unwrap() as i16,
                    destination: w["destination"].as_i64().map(|s| s as i16),
                    partner: w["partner"].as_i64().unwrap() as i16,
                    position: (!w["position"].is_null()).then(|| v(&w["position"])),
                    forward: v(&w["forward"]),
                    radius: w["radius"].as_f64().unwrap() as f32,
                    mass_limit: f(&w["mass"]),
                });
            }
        }
        if let Some(probes) = root["probes"].as_array() {
            for p in probes {
                let row = records::Probe::decode(&hex(p["row"].as_str().unwrap())).unwrap();
                t.probes.push(Probe {
                    id: p["id"].as_u64().unwrap(),
                    sector: p["sector"].as_i64().unwrap_or(0) as i16,
                    side: p["side"].as_i64().map(|s| s as i16),
                    position: v(&p["position"]),
                    radius: row.radius.value(),
                    deploy: 1000.0,
                    expire: 1000.0 + row.lifespan.value() as f64,
                    delay: row.dt_ripcord.value(),
                    live: true,
                });
            }
        }
        Self {
            hulls: root["ships"]
                .as_array()
                .unwrap()
                .iter()
                .map(|s| (s["id"].as_u64().unwrap(), hex(s["hull"].as_str().unwrap())))
                .collect(),
            transit: t,
            scratch: transit::Scratch::default(),
        }
    }
    pub fn apply(&mut self, dock: &mut Driver, c: &Value) {
        let mode = c["mode"].as_str().unwrap();
        let id = c["id"].as_u64().unwrap_or(0);
        let target = c["target"].as_i64().unwrap_or(-1) as i16;
        let now = c.get("now").map(d).unwrap_or(1000.0);
        dock.world.mission_time = now;
        let mut host = Host {
            trace: dock.trace.clone(),
            allies: &dock.host.allies,
            groups: &dock.host.probe_allies,
            bays: &dock.host.station_bays,
            action: if c["queue"].as_bool().unwrap_or(false) {
                Use::Queue
            } else if c["retry"].as_bool().unwrap_or(false) {
                Use::Retry
            } else {
                Use::Immediate
            },
        };
        let mut random = Random {
            random: &mut dock.random,
            trace: dock.trace.clone(),
        };
        let t = &mut self.transit;
        match mode {
            "hit" => {
                t.hit_warp(&mut dock.world, id, target, &mut random, &mut host);
            }
            "both-aleph" => {
                for sector in 0..dock.world.sectors.len() {
                    let sec = dock.world.sectors[sector].0;
                    t.aleph_pass(
                        &mut dock.world,
                        sec,
                        now,
                        f(&c["dt"]),
                        &mut self.scratch,
                        &mut random,
                        &mut host,
                    );
                }
            }
            "aleph" => {
                let sec = c["sector"]
                    .as_i64()
                    .map(|x| x as i16)
                    .or_else(|| dock.world.ship(id).and_then(|s| s.sector))
                    .unwrap();
                t.aleph_pass(
                    &mut dock.world,
                    sec,
                    now,
                    f(&c["dt"]),
                    &mut self.scratch,
                    &mut random,
                    &mut host,
                );
            }
            "approach" => {
                t.approach(&mut dock.world, id, target, 0, &mut self.scratch, &mut host);
            }
            "route" => {
                let from = dock.world.ship(id).unwrap().sector.unwrap();
                let w = t.route(&dock.world, id, from, target, &mut self.scratch, &host);
                dock.trace
                    .borrow_mut()
                    .add(format!("route|{id}|{}", w.unwrap_or(-1)));
            }
            "request" => {
                let target = (target >= 0).then_some(target);
                if c["core"].as_bool().unwrap_or(false) {
                    t.request_core(&mut dock.world, id, target, &mut host);
                } else {
                    t.request(&mut dock.world, id, target, &mut host);
                }
            }
            "countdown" => {
                let sector = c["sector"]
                    .as_i64()
                    .map(|x| x as i16)
                    .or_else(|| dock.world.ship(id).and_then(|s| s.sector))
                    .unwrap_or(0);
                t.countdown(
                    &mut dock.world,
                    sector,
                    f(&c["dt"]),
                    &mut self.scratch,
                    &mut random,
                    &mut host,
                );
                t.pending_aborts.clear();
            }
            "drain-transit" => t.drain_teleports(&mut dock.world, &mut random, &mut host),
            "teleport" => {
                t.teleport(&mut dock.world, id, &mut random, &mut host);
            }
            "accepted" => t.flight_mut(id).unwrap().accepted_update(now),
            "sector-clock" => {
                t.sectors.iter_mut().find(|s| s.0 == target).unwrap().1 = now;
            }
            "replace-anchor" => {
                let victim = target as u64;
                let old = dock.world.ship(victim).unwrap();
                let mut fresh = allegiance_server::sim::dock::Ship::new(
                    victim,
                    allegiance_server::sim::equipment::Ship::new(
                        allegiance_server::data::core_parts::Hull::decode(
                            &self.hulls.iter().find(|h| h.0 == victim).unwrap().1,
                        )
                        .unwrap(),
                        old.equipment.env,
                        old.equipment.last_update,
                    ),
                );
                fresh.mission = old.mission;
                fresh.side = old.side;
                fresh.sector = old.sector;
                fresh.peer = old.peer;
                fresh.position = old.position;
                fresh.equipment.kinematics.velocity = old.equipment.kinematics.velocity;
                fresh.equipment.kinematics.orientation = old.equipment.kinematics.orientation;
                fresh.equipment.inputs.controls.throttle = -1.0;
                dock.world.retire(victim);
                dock.world.register(fresh);
                t.retire(victim);
                t.register(Flight::new(victim));
                t.peers.push(victim);
            }
            "remove-anchor" => {
                let victim = target as u64;
                for (sector, list) in &mut dock.world.sectors {
                    let existed = list.contains(&victim);
                    list.retain(|&s| s != victim);
                    if existed {
                        dock.trace
                            .borrow_mut()
                            .add(format!("sector-leave|{victim}|{sector}"));
                    }
                }
                for p in &mut t.probes {
                    if p.id == victim {
                        p.live = false;
                    }
                }
            }
            "transit-set" => {
                if let Some(x) = c["guard"].as_bool() {
                    t.reentry_guard = x;
                }
                if let Some(x) = c["allowAllied"].as_bool() {
                    t.allow_allied = x;
                }
                if let Some(x) = c["started"].as_bool() {
                    t.started = x;
                }
                if let Some(s) = dock.world.ship_mut(id)
                    && let Some(x) = c["state"].as_i64()
                {
                    s.equipment.state_m = x as i32;
                }
                let goal = c["goalShip"]
                    .as_u64()
                    .and_then(|g| dock.world.ship(g))
                    .and_then(|g| g.sector.map(|sector| (sector, g.position)));
                if let Some(s) = t.flight_mut(id) {
                    if c.get("goalShip").is_some() {
                        s.goal = goal;
                    }
                    if let Some(x) = c["warpState"].as_i64() {
                        s.warp_state = match x {
                            0 => WarpState::NoUpdate,
                            1 => WarpState::Waiting,
                            _ => WarpState::Ready,
                        };
                    }
                    if let Some(x) = c["arrival"].as_i64() {
                        s.arrival = x as i16;
                    }
                    if let Some(x) = c["intended"].as_i64() {
                        s.intended = x as i16;
                    }
                    if let Some(x) = c["flag"].as_bool() {
                        s.flag = x;
                    }
                    if let Some(x) = c.get("commandProbe") {
                        s.command_probe = x.as_u64();
                    }
                    if let Some(x) = c["layerSector"].as_i64() {
                        s.layer_sector = Some(x as i16);
                    }
                }
            }
            _ => dock.apply(c),
        }
    }
    pub fn dump(&self, dock: &Driver) {
        for s in &dock.world.ships {
            if !s.live {
                continue;
            }
            let f = self.transit.flight(s.id).unwrap();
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
}
pub fn run(root: &Value) -> String {
    let mut dock = Driver::new(root);
    let mut transit = DriverTransit::new(root, &mut dock);
    for (tick, c) in root["steps"].as_array().unwrap().iter().enumerate() {
        dock.trace.borrow_mut().tick = tick;
        transit.apply(&mut dock, c);
        dock.dump();
        transit.dump(&dock);
    }
    std::mem::take(&mut dock.trace.borrow_mut().out)
}
