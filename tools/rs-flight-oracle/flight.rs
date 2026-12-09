#[path = "production.rs"]
pub mod production;
use crate::{
    driver::{self, Driver, d, db, f, fb, hex, vb},
    transit::DriverTransit,
};
use allegiance_server::{
    data::core_parts::Hull,
    session::flight::{self, Actor, FlightSession, Outcome, ProductionRequest, ViewTarget},
    sim::{
        dock,
        orders::{self, slots},
        transit,
    },
    wire::{frame, messages_070_112 as b, messages_167_200 as z},
};
use serde_json::Value;
use std::fmt::Write;
pub type OfferStore = std::rc::Rc<std::cell::RefCell<Vec<(u64, (i16, i16))>>>;

pub struct Resources {
    pub treasures:
        std::rc::Rc<std::cell::RefCell<Vec<allegiance_server::sim::treasure::TreasureData>>>,
    pub social: allegiance_server::session::social::SocialSession,
    pub offers: OfferStore,
    pub next_object: i16,
    pub npc_state: bool,
    pub production: Option<production::State>,
    pub pickup: std::rc::Rc<std::cell::RefCell<Vec<(u64, u64)>>>,
}
pub fn new_social() -> allegiance_server::session::social::SocialSession {
    social_with_budget(1000)
}
pub fn social_with_budget(budget: i32) -> allegiance_server::session::social::SocialSession {
    use allegiance_server::session::{join, social, team};
    social::SocialSession::new(
        team::TeamSession::new(
            join::JoinSession::new(join::Config::default()),
            vec![],
            16,
            true,
            false,
        ),
        social::Config {
            chat_budget_max: budget,
            ..Default::default()
        },
    )
}
impl Default for Resources {
    fn default() -> Self {
        Self {
            treasures: Default::default(),
            social: new_social(),
            offers: Default::default(),
            next_object: 1500,
            npc_state: false,
            production: None,
            pickup: Default::default(),
        }
    }
}
struct DropRandom<'a>(&'a mut driver::Random);
impl allegiance_server::data::topology::MapRandom for DropRandom<'_> {
    fn next(&mut self) -> i32 {
        panic!("unexpected drop draw operation")
    }
    fn next_range(&mut self, _: i32, _: i32) -> i32 {
        panic!("unexpected drop draw operation")
    }
    fn next_double(&mut self) -> f64 {
        allegiance_server::sim::fire::SpreadRandom::next_double(self.0)
    }
}
pub struct Host<'a> {
    pub treasures:
        std::rc::Rc<std::cell::RefCell<Vec<allegiance_server::sim::treasure::TreasureData>>>,
    pub production: &'a mut Option<production::State>,
    pub social: &'a mut allegiance_server::session::social::SocialSession,
    pub dock: &'a mut driver::Host,
    pub random: &'a mut driver::Random,
    pub next_object: &'a mut i16,
    pub trace: std::rc::Rc<std::cell::RefCell<driver::Trace>>,
    pub peers: Vec<(u64, u32)>,
    pub offers: OfferStore,
    pub pickup: std::rc::Rc<std::cell::RefCell<Vec<(u64, u64)>>>,
}
impl dock::Site for Host<'_> {
    fn lifepod(&self, side: Option<i16>) -> Option<&Hull> {
        dock::Site::lifepod(self.dock, side)
    }
    fn friendly(&self, a: i16, b: i16) -> bool {
        dock::Site::friendly(self.dock, a, b)
    }
    fn refund(&mut self, w: &mut dock::World, id: u64) {
        dock::Site::refund(self.dock, w, id);
    }
    fn event(&mut self, w: &mut dock::World, e: dock::Event) {
        if let dock::Event::Leave { ship, .. } = e {
            let mut msg = [0u8; 6];
            b::LeaveShip {
                sid_child: ship as i16,
            }
            .encode(&mut msg)
            .unwrap();
            let side = w.ship(ship).unwrap().side;
            let mission = w.ship(ship).unwrap().mission;
            for (id, peer) in &self.peers {
                if w.ship(*id)
                    .is_some_and(|s| s.side == side && s.mission == mission)
                {
                    self.packet(*peer, &msg);
                }
            }
        }
    }
}
impl transit::Site for Host<'_> {
    fn event(&mut self, _t: &mut transit::Transit, w: &mut dock::World, e: transit::Event) {
        use transit::Event;
        let (ship, all, msg) = match e {
            Event::Start {
                ship,
                anchor,
                requested,
                first,
            } => {
                let mut b = [0u8; 12];
                z::RipcordActivate {
                    ship_id_ripcord: ship as i16,
                    ot_ripcord: anchor.kind.object_type(),
                    oid_ripcord: anchor.wire_id,
                    sid_ripcord: requested,
                }
                .encode(&mut b)
                .unwrap();
                (ship, first, b.to_vec())
            }
            Event::Cancel { ship } => {
                let mut b = [0u8; 6];
                z::RipcordAborted {
                    ship_id_ripcord: ship as i16,
                }
                .encode(&mut b)
                .unwrap();
                (ship, true, b.to_vec())
            }
            Event::Denied {
                ship,
                reason: transit::Denial::NoAnchor,
            } => (ship, false, vec![4, 0, 186, 0]),
            _ => return,
        };
        for (id, peer) in &self.peers {
            if if all {
                w.ship(*id).and_then(|s| s.sector) == w.ship(ship).and_then(|s| s.sector)
            } else {
                *id == ship
            } {
                self.packet(*peer, &msg);
            }
        }
    }
    fn friendly(&self, a: i16, b: i16) -> bool {
        dock::Site::friendly(self.dock, a, b)
    }
}
impl Host<'_> {
    fn packet(&self, peer: u32, msg: &[u8]) {
        let mut out = vec![0u8; msg.len() + 4];
        frame::pack_into(&[msg], &mut out).unwrap();
        self.trace
            .borrow_mut()
            .add(format!("packet|{peer}|{}", to_hex(&out)));
    }
}
impl flight::Site for Host<'_> {
    fn send(&mut self, peer: u32, packet: &[u8]) {
        if !self.trace.borrow().enabled {
            return;
        }
        self.trace
            .borrow_mut()
            .add(format!("packet|{peer}|{}", to_hex(packet)));
    }
    fn receipt(&mut self, peer: u32, fmid: u16, outcome: Outcome) {
        if !self.trace.borrow().enabled {
            return;
        }
        if matches!(fmid, 4 | 33 | 34) && outcome != Outcome::RoutedToProduction {
            self.trace
                .borrow_mut()
                .add(format!("routing-result|{peer}|{}", outcome.name()));
        }
        if fmid == 24 {
            self.trace
                .borrow_mut()
                .add(format!("receipt|{peer}|{}", outcome.name()));
        }
    }
    fn trap(&mut self, peer: u32, _: i16, t: flight::Trap) {
        self.trace.borrow_mut().add(format!(
            "trap|{peer}|{}|{}|{}",
            match t.kind {
                flight::TrapKind::Log => "log",
                flight::TrapKind::Boot => "boot",
                flight::TrapKind::BootNoPlayer => "boot-no-player",
            },
            t.check,
            t.native_site
        ));
    }
    fn bad_packet(&mut self, _: u32, _: &frame::FrameError) {}
    fn route_to_production(
        &mut self,
        _: u32,
        _: u64,
        request: ProductionRequest<'_>,
    ) -> &mut allegiance_server::rules::production::Production {
        let state = self
            .production
            .as_mut()
            .expect("production owner configured");
        state.buying = matches!(request, ProductionRequest::Buy(_));
        state.moved = match request {
            ProductionRequest::Swap(u) if u.mount_old != u.mount_new => {
                Some((u.et_old, u.mount_old, u.mount_new))
            }
            _ => None,
        };
        let owner = &mut state.owner;
        owner.clear_messages();
        owner
    }
    fn production_outcome(&mut self, ship: u64, result: flight::production::Result) {
        if !self.trace.borrow().enabled {
            return;
        }
        self.trace
            .borrow_mut()
            .add(format!("routing-result|{ship}|{}", result.name()));
    }
    fn view_target(&self, w: &dock::World, viewer: u64, kind: i16, id: i16) -> Option<ViewTarget> {
        let viewer = w.ship(viewer)?;
        if kind == 0 {
            let s = w
                .ships
                .iter()
                .find(|s| s.id == id as u64 && s.mission == viewer.mission)?;
            Some(ViewTarget {
                position: s.position,
                sector: s.sector?,
                seen: s.side == viewer.side,
            })
        } else if kind == 1 {
            let s = w.stations.iter().find(|s| s.id == id as u64)?;
            Some(ViewTarget {
                position: s.position,
                sector: s.sector,
                seen: Some(s.side) == viewer.side,
            })
        } else {
            None
        }
    }
    fn sector_exists(&self, s: i16) -> bool {
        (0..3).contains(&s)
    }
    fn fire_missile(&mut self, _: &mut dock::World, ship: u64, lock: f32) -> bool {
        self.trace.borrow_mut().add(format!(
            "owner|{ship}|{ship}|{ship}|missile:{:08x}",
            lock.to_bits()
        ));
        false
    }
    fn fire_expendable(&mut self, _: &mut dock::World, ship: u64, _: i16) -> bool {
        self.trace
            .borrow_mut()
            .add(format!("owner|{ship}|{ship}|{ship}|expendable"));
        false
    }
    fn take_treasure_offer(&mut self, id: u64) -> Option<(i16, i16)> {
        let mut offers = self.offers.borrow_mut();
        let i = offers.iter().position(|o| o.0 == id)?;
        Some(offers.remove(i).1)
    }
    fn part_type(&self, id: i16) -> Option<&allegiance_server::data::core_parts::Part> {
        self.dock.parts.iter().find(|p| p.part_id == id)
    }
    fn launcher_treasure_ack(
        &mut self,
        _: &mut dock::World,
        _: u64,
        _: i16,
        _: i16,
        _: u8,
        _: f64,
    ) -> bool {
        false
    }
    fn decline_treasure(
        &mut self,
        w: &mut dock::World,
        id: u64,
        part: i16,
        amount: i16,
        now: f64,
    ) -> bool {
        let s = w.ship(id).unwrap();
        let sector = s.sector.unwrap();
        let object = *self.next_object;
        *self.next_object += 1;
        let t = allegiance_server::sim::treasure::drop_treasure(
            part,
            1,
            amount,
            s.position,
            s.equipment.kinematics.velocity,
            s.equipment.hull.length.value(),
            25.0,
            120.0,
            sector as usize,
            sector,
            now,
            (now * 1000.0) as u32,
            object,
            &mut DropRandom(self.random),
        );
        let data = t.data;
        let u = allegiance_server::wire::messages_001_035::TreasureSpawn {
            p0: data.p0,
            v0: data.v0,
            lifespan: data.lifespan,
            time0: data.time0,
            object_id: data.object_id,
            treasure_id: data.treasure_id,
            cluster_id: data.cluster_id,
            amount: data.amount,
            treasure_code: data.code,
            create_now: data.create_now,
        };
        let mut bytes = [0u8; 48];
        u.encode(&mut bytes).unwrap();
        self.treasures.borrow_mut().push(data);
        use allegiance_server::visibility::math::{self, SightBody};
        for (peer_id, peer) in &self.peers {
            let Some(recipient) = w.ship(*peer_id) else {
                continue;
            };
            let seen = w.ships.iter().any(|scanner| {
                scanner.live
                    && scanner.sector == Some(sector)
                    && scanner.station.is_none()
                    && scanner.parent.is_none()
                    && scanner.side == recipient.side
                    && math::in_scanner_range(
                        SightBody::new(scanner.position, scanner.radius()),
                        scanner.equipment.hull.scanner_range.value(),
                        Some(sector),
                        SightBody::new(t.position, 5.0),
                        1.0,
                        Some(sector),
                        &[],
                        false,
                    )
            });
            if recipient.sector == Some(sector) && seen {
                self.packet(*peer, &bytes);
            }
        }
        true
    }
    fn inventory_changed(&mut self, w: &mut dock::World, id: u64) {
        if let Some(state) = self.production.as_ref() {
            state.project(w, id);
        }
    }
    fn suicide(&mut self, w: &mut dock::World, ship: u64) -> bool {
        self.trace
            .borrow_mut()
            .add(format!("pod-expire|{ship}|{}", db(w.mission_time)));
        true
    }
    fn build_order(
        &mut self,
        _: &mut dock::World,
        sender: u64,
        target: u64,
        _: b::OrderChange,
    ) -> bool {
        self.trace
            .borrow_mut()
            .add(format!("owner|{sender}|{sender}|{target}|build"));
        false
    }
    fn pickup_target(&mut self, _: &mut dock::World, target: u64, sender: u64) {
        let mut pickup = self.pickup.borrow_mut();
        pickup.retain(|p| p.0 != target);
        pickup.push((target, sender));
    }
    fn nearest_npc_station(&self, w: &dock::World, id: u64, cap: i16) -> Option<slots::Reference> {
        let s = w.ship(id)?;
        w.stations
            .iter()
            .filter(|t| {
                !t.dead
                    && t.capabilities & cap != 0
                    && dock::Site::friendly(self, s.side.unwrap_or(-1), t.side)
            })
            .min_by(|a, b| {
                (s.position - a.position)
                    .length_squared()
                    .total_cmp(&(s.position - b.position).length_squared())
            })
            .map(|t| slots::Reference {
                handle: t.id,
                kind: slots::Type::Station,
                wire_id: t.id as i16,
            })
    }
    fn launch_npc(&mut self, w: &mut dock::World, id: u64, now: f64) {
        w.undock(id, None, now, 50.0, self.random, self.dock);
    }
    fn npc_state_changed(&mut self, _: &mut dock::World, _: u64, _: flight::NpcCommands) {}
    fn voice_event(&mut self, _: u64) {}
    fn command_target(
        &self,
        w: &dock::World,
        mission: Option<u64>,
        kind: i16,
        id: i16,
    ) -> Option<slots::Reference> {
        let kind = match kind {
            0 => slots::Type::Ship,
            1 => slots::Type::Station,
            5 => slots::Type::Asteroid,
            7 => slots::Type::Warp,
            _ => return None,
        };
        let exists = if kind == slots::Type::Ship {
            w.ships
                .iter()
                .any(|s| s.live && s.mission == mission && s.id == id as u64)
        } else if kind == slots::Type::Station {
            w.stations.iter().any(|s| s.id == id as u64)
        } else {
            false
        };
        exists.then_some(slots::Reference {
            handle: id as u64,
            kind,
            wire_id: id,
        })
    }
    fn charge_relay(&mut self, peer: u32) -> bool {
        self.social.charge_flight_relay(peer)
    }
    fn refresh_status(&mut self, w: &dock::World, id: u64) {
        let s = w.ship(id).unwrap();
        let hull = if s.parent.is_some() {
            -1
        } else {
            s.equipment.hull.hull_id
        };
        let state = if s.parent.is_some() {
            if s.turret.is_some() { 5 } else { 4 }
        } else if s.station.is_some() {
            2
        } else {
            3
        };
        let mut msg = [0u8; 24];
        msg[..2].copy_from_slice(&24u16.to_le_bytes());
        msg[2..4].copy_from_slice(&90u16.to_le_bytes());
        for (offset, value) in [
            (4, id as i16),
            (8, hull),
            (10, s.sector.unwrap_or(0)),
            (12, s.station.map_or(-1, |s| s as i16)),
            (14, s.parent.map_or(-1, |s| s as i16)),
        ] {
            msg[offset..offset + 2].copy_from_slice(&value.to_le_bytes());
        }
        msg[16] = state;
        for (id, peer) in &self.peers {
            if w.ship(*id)
                .is_some_and(|t| t.mission == s.mission && t.side == s.side)
            {
                self.packet(*peer, &msg);
            }
        }
    }
    fn promoted(&mut self, _: &dock::World, _: u64, _: u64) {}
    fn buoy_consumer(&mut self, _: slots::Reference, _: bool) {}
}
pub fn to_hex(bytes: &[u8]) -> String {
    let mut out = String::with_capacity(bytes.len() * 2);
    for b in bytes {
        write!(out, "{b:02x}").unwrap();
    }
    out
}
pub fn setup(root: &Value, dock: &Driver) -> FlightSession {
    let mut session = FlightSession::with_capacity(dock.world.ships.len());
    session.now = 1000.0;
    session.local_training = root["localTraining"].as_bool().unwrap_or(false);
    for s in &dock.world.ships {
        let row = root["ships"]
            .as_array()
            .unwrap()
            .iter()
            .find(|r| r["id"].as_u64() == Some(s.id))
            .unwrap();
        let mut a = Actor::new(s.id, s.id as i16, s.peer.then_some(s.id as u32));
        a.spectator_admin = s.admin;
        a.orders.npc = row["npc"].as_bool().unwrap_or(false);
        a.orders.pilot = s.pilot_type;
        a.orders.training = root["training"].as_bool().unwrap_or(false);
        session.register(a);
    }
    session
}
pub fn apply(
    session: &mut FlightSession,
    dock: &mut Driver,
    transit: &mut DriverTransit,
    c: &Value,
    resources: &mut Resources,
) {
    let now = c.get("now").map_or(1000.0, d);
    session.now = now;
    session.now_ms = (now * 1000.0) as i64;
    dock.world.mission_time = now;
    match c["mode"].as_str().unwrap() {
        "wire" | "route" => {
            let bytes = hex(c["hex"].as_str().unwrap());
            dock.trace.borrow_mut().add(format!(
                "input|{}|{}",
                c["peer"].as_u64().unwrap(),
                to_hex(&bytes)
            ));
            if let Some(p) = resources.production.as_mut() {
                p.refresh(&dock.world);
            }
            let mut host = Host {
                production: &mut resources.production,
                treasures: resources.treasures.clone(),
                social: &mut resources.social,
                dock: &mut dock.host,
                random: &mut dock.random,
                next_object: &mut resources.next_object,
                trace: dock.trace.clone(),
                peers: session
                    .actors
                    .iter()
                    .filter_map(|a| a.peer.map(|p| (a.ship, p)))
                    .collect(),
                offers: resources.offers.clone(),
                pickup: resources.pickup.clone(),
            };
            if c["packet"].as_bool().unwrap_or(false) {
                session.packet(
                    c["peer"].as_u64().unwrap() as u32,
                    &bytes,
                    &mut dock.world,
                    &mut transit.transit,
                    &mut host,
                );
            } else {
                session.message(
                    c["peer"].as_u64().unwrap() as u32,
                    &bytes,
                    &mut dock.world,
                    &mut transit.transit,
                    &mut host,
                );
            }
        }
        "production-state" => {
            if let Some(amount) = c["cargoAmount"].as_i64() {
                dock.world
                    .ship_mut(c["id"].as_u64().unwrap())
                    .unwrap()
                    .equipment
                    .cargo[0]
                    .as_mut()
                    .unwrap()
                    .amount = amount as i16;
            }
            if let Some(wallet) = c["wallet"].as_i64() {
                let id = c["id"].as_i64().unwrap() as i16;
                let p = resources.production.as_mut().unwrap();
                p.owner.cfg.players[..p.owner.cfg.player_count]
                    .iter_mut()
                    .find(|p| p.ship_id == id)
                    .unwrap()
                    .wallet = wallet as i32;
            }
        }
        "state" => {
            if let Some(stage) = c["stage"].as_i64() {
                dock.world.started = stage == 2;
                transit.transit.started = stage == 2;
            }
            let id = c["id"].as_u64().unwrap();
            let s = dock.world.ship_mut(id).unwrap();
            let a = session.actors.iter_mut().find(|a| a.ship == id).unwrap();
            if let Some(offer) = c["offer"].as_array() {
                let mut offers = resources.offers.borrow_mut();
                offers.retain(|o| o.0 != id);
                offers.push((
                    id,
                    (
                        offer[0].as_i64().unwrap() as i16,
                        offer[1].as_i64().unwrap() as i16,
                    ),
                ));
            }
            if let Some(clock) = c.get("clock") {
                s.equipment.last_update = d(clock);
            }
            if let Some(wing) = c["wing"].as_i64() {
                a.wing = wing as i16;
            }
            if let Some(ghost) = c["ghost"].as_bool() {
                a.ghost = ghost;
            }
            if let Some(cookie) = c["cookie"].as_u64() {
                a.pose.cookie = cookie as u8;
            }
            if let Some(native) = c["native"].as_bool() {
                a.pose.native_client = native;
            }
            if c["sectorNull"].as_bool().unwrap_or(false) {
                s.sector = None;
            }
            if let Some(leader) = c["leader"].as_bool() {
                a.leader = leader;
            }
            if let Some(parent) = c.get("parent") {
                s.parent = parent.as_u64();
                s.turret = c["turret"].as_i64().map(|x| x as i16);
            }
            if let Some(turn) = c["turn"].as_array() {
                s.equipment.kinematics.turn_rates = std::array::from_fn(|i| f(&turn[i]));
            }
            if let Some(queued) = c["queued"].as_array() {
                a.queued.queue(
                    &mut a.orders,
                    orders::Command {
                        target: Some(slots::Reference {
                            handle: queued[1].as_u64().unwrap(),
                            kind: slots::Type::Ship,
                            wire_id: queued[1].as_i64().unwrap() as i16,
                        }),
                        id: queued[0].as_i64().unwrap() as i16,
                    },
                    (0, queued[1].as_i64().unwrap() as i16),
                    now,
                    true,
                );
                let mut msg = [0u8; 12];
                let q = allegiance_server::wire::extensions::QueuedCommandUpdate {
                    command_id: queued[0].as_i64().unwrap() as i16,
                    target_type: 0,
                    target_id: queued[1].as_i64().unwrap() as i16,
                    sender_id: -1,
                };
                q.encode(&mut msg).unwrap();
                let mut out = [0u8; 16];
                frame::pack_into(&[&msg], &mut out).unwrap();
                dock.trace
                    .borrow_mut()
                    .add(format!("packet|{}|{}", id, to_hex(&out)));
            }
        }
        _ => {
            let enabled = dock.trace.borrow().enabled;
            dock.trace.borrow_mut().enabled = false;
            transit_step(session, dock, transit, c);
            dock.trace.borrow_mut().enabled = enabled;
        }
    }
}
fn transit_step(
    session: &mut FlightSession,
    dock: &mut Driver,
    transit: &mut DriverTransit,
    c: &Value,
) {
    let before: Vec<_> = dock
        .world
        .ships
        .iter()
        .map(|s| {
            (
                s.id,
                s.last_warp,
                s.position,
                transit.transit.flight(s.id).and_then(|f| f.ripcord),
            )
        })
        .collect();
    let mode = c["mode"].as_str().unwrap();
    let enabled = dock.trace.borrow().enabled;
    let start = dock.trace.borrow().out.len();
    if mode == "eject" {
        dock.trace.borrow_mut().enabled = true;
    }
    transit.apply(dock, c);
    if mode == "eject" {
        let ok = dock.trace.borrow().out[start..].contains("|result|eject|1");
        dock.trace.borrow_mut().out.truncate(start);
        dock.trace.borrow_mut().enabled = enabled;
        if ok {
            session.authorized_reposition(c["id"].as_u64().unwrap());
        }
    }
    for (id, _last_warp, position, anchor) in before {
        if let Some(s) = dock.world.ship(id) {
            let teleported = anchor.is_some()
                && transit
                    .transit
                    .flight(id)
                    .is_some_and(|f| f.ripcord.is_none())
                && s.position != position;
            if teleported {
                session.authorized_reposition(id);
            }
        }
    }
}
pub fn dump(
    session: &FlightSession,
    dock: &Driver,
    transit: &DriverTransit,
    resources: &Resources,
) {
    let mut trace = dock.trace.borrow_mut();
    trace.add(format!("rng|{}", dock.random.draws));
    for a in &session.actors {
        let s = dock.world.ships.iter().find(|s| s.id == a.ship).unwrap();
        let eq = &s.equipment;
        let k = &eq.kinematics;
        let c = eq.inputs.controls;
        let basis = k
            .orientation
            .0
            .iter()
            .flat_map(|row| row.iter())
            .map(|x| fb(*x))
            .collect::<Vec<_>>()
            .join("|");
        trace.add(format!(
            "state|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}",
            s.id,
            vb(s.position),
            vb(k.velocity),
            basis,
            fb(k.turn_rates[0]),
            fb(k.turn_rates[1]),
            fb(k.turn_rates[2]),
            fb(c.axes[0]),
            fb(c.axes[1]),
            fb(c.axes[2]),
            fb(c.throttle),
            fb(eq.energy),
            fb(eq.fuel),
            eq.ammo,
            eq.state_m,
            eq.hull.hull_id,
            s.parent.map_or(-1, |i| i as i64),
            s.turret.unwrap_or(-1),
            s.station.map_or(-1, |i| i as i64),
            s.sector.unwrap_or(-1),
            u8::from(s.mission.is_some()),
            a.wing
        ));
        if resources.npc_state {
            let accepted = a.npc.accepted;
            let queued = a.npc.queued;
            let pickup = resources
                .pickup
                .borrow()
                .iter()
                .find(|p| p.0 == s.id)
                .map_or(-1, |p| p.1 as i64);
            trace.add(format!(
                "npc|{}|{}|{}|{}|{}|{}",
                s.id,
                u8::from(a.npc.stay_docked),
                accepted.id,
                accepted.target.map_or(-1, |r| r.wire_id),
                queued.target.map_or(-1, |r| r.wire_id),
                pickup
            ));
        }
        let offer = resources
            .offers
            .borrow()
            .iter()
            .find(|o| o.0 == a.ship)
            .map_or((-1, -1), |o| o.1);
        trace.add(format!("offer|{}|{}|{}", a.ship, offer.0, offer.1));
        let p = a.pose;
        let t = transit.transit.flight(s.id).unwrap();
        trace.add(format!(
            "authority|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}",
            s.id,
            p.cookie,
            u8::from(p.native_client),
            u8::from(p.has_client_time),
            p.last_client_time,
            db(p.last_pose_at),
            u8::from(p.has_anchor),
            db(p.budget_at),
            fb(p.credit),
            vb(p.anchor),
            p.accepted,
            p.rejected,
            t.warp_state as i32,
            db(t.next_warp)
        ));
        if let Some(r) = a.last_turret {
            let basis = r
                .orientation
                .0
                .iter()
                .flatten()
                .map(|x| fb(*x))
                .collect::<Vec<_>>()
                .join("|");
            trace.add(format!(
                "relay|{}|{}|{}|{}|{}|{}|{}|{}",
                s.id,
                u8::from(a.turret_relay.is_some()),
                r.time,
                fb(r.controls.axes[0]),
                fb(r.controls.axes[1]),
                fb(r.controls.axes[2]),
                fb(r.controls.throttle),
                basis
            ));
        }
        let q = &a.orders.commands;
        let target = |i: usize| q[i].target.map_or(-1, |r| r.wire_id);
        trace.add(format!(
            "orders|{}|{}|{}|{}|{}|{}|{}|{}",
            s.id,
            q[0].id,
            target(0),
            q[1].id,
            target(1),
            q[2].id,
            target(2),
            fb(a.orders.missile_lock)
        ));
        for p in &eq.parts {
            trace.add(format!(
                "part|{}|{}|{}|{}|{}|{}",
                s.id,
                p.part_id,
                p.mount_id,
                p.amount,
                fb(p.mounted_fraction),
                db(p.time_loaded)
            ));
        }
        for (i, p) in eq.cargo.iter().enumerate() {
            if let Some(p) = p {
                trace.add(format!(
                    "cargo|{}|{i}|{}|{}|{}|{}",
                    s.id,
                    p.part_id,
                    p.amount,
                    fb(p.mounted_fraction),
                    db(p.time_loaded)
                ));
            }
        }
    }
    for t in resources.treasures.borrow().iter() {
        trace.add(format!(
            "treasure|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}",
            t.object_id,
            vb(allegiance_server::sim::motion::Vector(t.p0)),
            vb(allegiance_server::sim::motion::Vector(t.v0)),
            fb(t.lifespan),
            t.time0,
            t.treasure_id,
            t.cluster_id,
            t.amount,
            t.code,
            u8::from(t.create_now)
        ));
    }
}
pub fn run(root: &Value) -> String {
    let mut dock = Driver::new(root);
    let mut transit = DriverTransit::new(root, &mut dock);
    let mut session = setup(root, &dock);
    for row in root["ships"].as_array().unwrap() {
        if let Some(value) = row["refundableHull"].as_i64() {
            dock.world
                .ship_mut(row["id"].as_u64().unwrap())
                .unwrap()
                .refundable_hull = value as i32;
        }
    }
    let mut resources = Resources {
        next_object: 1500,
        npc_state: root["npcFlightState"].as_bool().unwrap_or(false),
        ..Resources::default()
    };
    if root["production"].as_bool().unwrap_or(false) {
        resources.production = Some(production::State::new(root, &dock));
    }
    let chain = root["chain"].as_bool().unwrap_or(false);
    let mut combat = chain.then(|| crate::chain::combat::Bridge::new(root));
    let mut orders = crate::orders::Orders::new(root, &dock);
    let mut econ = root["econ"]
        .is_object()
        .then(|| crate::econ::Economy::new(root, &mut dock));
    for (tick, c) in root["steps"].as_array().unwrap().iter().enumerate() {
        dock.trace.borrow_mut().tick = tick;
        session.tick = tick as u32;
        if let Some(combat) = combat.as_mut() {
            let prior = std::mem::take(&mut dock.trace.borrow_mut().out);
            dock.trace.borrow_mut().enabled = false;
            for a in c["before"].as_array().unwrap() {
                transit_step(&mut session, &mut dock, &mut transit, a);
            }
            if let Some(actions) = c["orderBefore"].as_array() {
                for a in actions {
                    orders.apply(&mut dock, &mut transit, a);
                }
            }
            if let Some(ids) = root["orderedIds"].as_array() {
                for id in ids {
                    orders.apply(
                        &mut dock,
                        &mut transit,
                        &serde_json::json!({"mode":"plot-orders","id":id,"now":c["now"]}),
                    );
                }
            }
            if let Some(actions) = c["econBefore"].as_array() {
                for a in actions {
                    econ.as_mut()
                        .unwrap()
                        .apply(&mut dock, &mut transit, &mut orders, a);
                }
            }
            combat.advance(&mut dock, c, &transit.transit);
            for a in c["after"].as_array().unwrap() {
                transit_step(&mut session, &mut dock, &mut transit, a);
            }
            if let Some(actions) = c["econAfter"].as_array() {
                for a in actions {
                    econ.as_mut()
                        .unwrap()
                        .apply(&mut dock, &mut transit, &mut orders, a);
                }
            }
            dock.trace.borrow_mut().out = prior;
            dock.trace.borrow_mut().enabled = true;
            if let Some(commands) = c["flight"].as_array() {
                for command in commands {
                    apply(
                        &mut session,
                        &mut dock,
                        &mut transit,
                        command,
                        &mut resources,
                    );
                }
            }
        } else {
            apply(&mut session, &mut dock, &mut transit, c, &mut resources);
        }
        dump(&session, &dock, &transit, &resources);
        if let Some(p) = resources.production.as_mut() {
            p.refresh(&dock.world);
            p.dump(&dock.world, &dock.trace);
        }
    }
    std::mem::take(&mut dock.trace.borrow_mut().out)
}
