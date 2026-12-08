//! Adapter only: original H43 ships/H44 transit; H45 owns planner metadata.
use crate::{
    driver::{self, Driver, d, db, f, fb, v, vb},
    transit::DriverTransit,
};
use allegiance_server::sim::{
    dock::{World, approach::Bay},
    motion::Vector,
    orders::{
        combat, legacy,
        native::{self, Kind, Target},
        navigation::{self, Navigation},
        slots::{self, Command, PlayerQueue, Reference, Slots, Type},
        travel,
    },
    transit::{self, Event, Transit},
};
use allegiance_server::visibility::math::SightBody;
use serde_json::Value;
pub fn object_type(t: Type) -> i16 {
    match t {
        Type::Ship => 0,
        Type::Station => 1,
        Type::Mine => 3,
        Type::Probe => 4,
        Type::Asteroid => 5,
        Type::Warp => 7,
        Type::Treasure => 8,
        Type::Buoy => 9,
    }
}
fn kind(ot: i64) -> Type {
    match ot {
        0 => Type::Ship,
        1 => Type::Station,
        3 => Type::Mine,
        4 => Type::Probe,
        5 => Type::Asteroid,
        7 => Type::Warp,
        8 => Type::Treasure,
        9 => Type::Buoy,
        _ => panic!("target type"),
    }
}
fn reference(c: &Value) -> Option<Reference> {
    if c.is_null() {
        None
    } else {
        let kind = kind(c["type"].as_i64().unwrap());
        let wire_id = c["id"].as_i64().unwrap() as i16;
        Some(Reference {
            handle: ((object_type(kind) as u64 + 1) << 32) | wire_id as u16 as u64,
            kind,
            wire_id,
        })
    }
}
fn target_text(t: Option<Reference>) -> String {
    t.map_or_else(
        || "-1|-1".into(),
        |t| format!("{}|{}", object_type(t.kind), t.wire_id),
    )
}
#[derive(Clone, Copy)]
struct Goto {
    kind: i32,
    sector: i16,
    position: Vector,
    reference: Option<Reference>,
}
#[derive(Default)]
struct Execution {
    goto: Option<Goto>,
    attack: Option<Reference>,
    station: Option<Reference>,
}
struct Entry {
    id: u64,
    slots: Slots,
    queue: PlayerQueue,
    navigation: Navigation,
    execution: Execution,
    combat: combat::Combat,
    weapon: Option<combat::Weapon>,
    accepted_attack: Option<Reference>,
}
struct Buoy {
    id: i16,
    sector: i16,
    position: Vector,
    visible: bool,
    consumers: i32,
}
struct SlotSite<'a> {
    trace: &'a mut driver::Trace,
    id: u64,
    buoys: &'a mut [Buoy],
    execution: &'a mut Execution,
    navigation: &'a mut Navigation,
    accepted_attack: &'a mut Option<Reference>,
    world: &'a allegiance_server::sim::dock::World,
}
impl slots::Site for SlotSite<'_> {
    fn consumer(&mut self, _slots: &mut Slots, target: Reference, add: bool) {
        let b = self
            .buoys
            .iter_mut()
            .find(|b| b.id == target.wire_id)
            .unwrap();
        b.consumers += if add { 1 } else { -1 };
    }
    fn changed(&mut self, _slots: &mut Slots, slot: usize, c: Command) {
        self.trace.add(format!(
            "command|{}|{slot}|{}|{}",
            self.id,
            c.id,
            target_text(c.target)
        ));
    }
    fn reset_plan(&mut self, s: &mut Slots, c: Command) {
        *self.accepted_attack = if s.commands[slots::ACCEPTED].id == slots::ATTACK {
            s.commands[slots::ACCEPTED].target
        } else {
            None
        };
        self.navigation.waypoints.reset();
        *self.execution = Execution::default();
        if let Some(t) = c.target {
            match c.id {
                slots::GOTO => {
                    if t.kind == Type::Station {
                        self.execution.station = Some(t);
                    } else {
                        let (sector, position) = if t.kind == Type::Buoy {
                            let b = self.buoys.iter().find(|b| b.id == t.wire_id).unwrap();
                            (b.sector, b.position)
                        } else if t.kind == Type::Ship {
                            let ship = self.world.ship(t.wire_id as u64).unwrap();
                            (ship.sector.unwrap_or(-1), ship.position)
                        } else {
                            (-1, Vector::ZERO)
                        };
                        self.navigation.new_order();
                        self.execution.goto = Some(Goto {
                            kind: 0,
                            sector,
                            position,
                            reference: Some(t),
                        });
                    }
                }
                slots::ATTACK => self.execution.attack = Some(t),
                _ => {}
            }
        }
        s.waypoints.reset();
    }
}
pub struct Orders {
    entries: Vec<Entry>,
    buoys: Vec<Buoy>,
    native: bool,
    scratch: navigation::Scratch,
    ga: [f32; 4],
    groups: Vec<(i16, i16)>,
    rocks: Vec<(i16, i16)>,
    builder_mask: Option<i16>,
    seen_warps: Vec<i16>,
    selected: Vec<u64>,
    trace_plans: bool,
}
impl Orders {
    pub fn new(root: &Value, dock: &Driver) -> Self {
        let training = root["training"].as_bool().unwrap_or(false);
        Self {
            entries: root["ships"]
                .as_array()
                .unwrap()
                .iter()
                .map(|r| {
                    let id = r["id"].as_u64().unwrap();
                    let ship = dock.world.ship(id).unwrap();
                    let mut slots = Slots::default();
                    slots.training = training;
                    slots.npc = r["npc"].as_bool().unwrap_or(false);
                    slots.pilot = r["pilot"].as_u64().unwrap_or(10) as u8;
                    slots.last_update = ship.equipment.last_update;
                    Entry {
                        id,
                        slots,
                        queue: PlayerQueue::default(),
                        navigation: Navigation::default(),
                        execution: Execution::default(),
                        combat: combat::Combat::default(),
                        weapon: weapon(root, r),
                        accepted_attack: None,
                    }
                })
                .collect(),
            buoys: root["buoys"].as_array().map_or_else(Vec::new, |rows| {
                rows.iter()
                    .map(|b| Buoy {
                        id: b["id"].as_i64().unwrap() as i16,
                        sector: b["sector"].as_i64().unwrap() as i16,
                        position: v(&b["position"]),
                        visible: b["visible"].as_bool().unwrap(),
                        consumers: 0,
                    })
                    .collect()
            }),
            native: root["native"].as_bool().unwrap_or(false),
            scratch: navigation::Scratch::with_capacity(64, 16),
            ga: [
                f(&root["ga"][1]),
                f(&root["ga"][0]),
                f(&root["ga"][2]),
                f(&root["ga"][3]),
            ],
            groups: root["allyGroups"].as_array().map_or_else(Vec::new, |rows| {
                rows.iter()
                    .map(|r| (r[0].as_i64().unwrap() as i16, r[1].as_i64().unwrap() as i16))
                    .collect()
            }),
            rocks: root["orderRocks"].as_array().map_or_else(Vec::new, |rows| {
                rows.iter()
                    .map(|r| {
                        (
                            r["id"].as_i64().unwrap() as i16,
                            r["mask"].as_i64().unwrap() as i16,
                        )
                    })
                    .collect()
            }),
            builder_mask: root["builderMask"].as_i64().map(|x| x as i16),
            selected: root["orderedIds"].as_array().map_or_else(Vec::new, |rows| {
                rows.iter().map(|i| i.as_u64().unwrap()).collect()
            }),
            trace_plans: !root["chain"].as_bool().unwrap_or(false),
            seen_warps: root["seenWarps"].as_array().map_or_else(Vec::new, |r| {
                r.iter().map(|x| x.as_i64().unwrap() as i16).collect()
            }),
        }
    }
    pub fn apply(&mut self, dock: &mut Driver, transit: &mut DriverTransit, c: &Value) {
        let id = c["id"].as_u64().unwrap_or(self.entries[0].id);
        let i = self.entries.iter().position(|e| e.id == id).unwrap();
        let now = c.get("now").map_or(1000.0, d);
        dock.world.mission_time = now;
        let e = &mut self.entries[i];
        e.slots.last_update = dock.world.ship(id).unwrap().equipment.last_update;
        e.slots.fraction = dock.world.ship(id).unwrap().fraction;
        match c["mode"].as_str().unwrap() {
            "legal-order" => {
                let ship = dock.world.ship(id).unwrap();
                let p = slots::Pilot {
                    id,
                    mission: ship.mission.unwrap_or(0),
                    pilot: e.slots.pilot,
                    parent: ship.parent.is_some(),
                    building: false,
                    drilling: e.slots.drilling,
                    capabilities: ship.equipment.hull.habm_capabilities.0,
                    builder_mask: self.builder_mask,
                };
                let t = reference(&c["target"]).map(|r| {
                    let other = if r.kind == Type::Ship {
                        dock.world.ship(r.wire_id as u64)
                    } else {
                        None
                    };
                    let st = if r.kind == Type::Station {
                        dock.world.station(r.wire_id as u64)
                    } else {
                        None
                    };
                    let side = other.and_then(|s| s.side).or(st.map(|s| s.side));
                    let friendly = ship.side.is_some()
                        && side.is_some()
                        && (ship.side == side
                            || dock.host.allies.iter().any(|&(a, b)| {
                                ship.side == Some(a) && side == Some(b)
                                    || ship.side == Some(b) && side == Some(a)
                            }));
                    let shape = match c["shape"].as_str() {
                        Some("goto") => slots::Shape::GotoOrder,
                        Some("layer") => slots::Shape::LayerBuild,
                        Some("body") if r.kind == Type::Station => slots::Shape::StationData,
                        Some("body") if r.kind == Type::Asteroid => slots::Shape::Asteroid,
                        _ => {
                            if r.kind == Type::Ship {
                                slots::Shape::Ship
                            } else {
                                slots::Shape::Model
                            }
                        }
                    };
                    let mask = self
                        .rocks
                        .iter()
                        .find(|x| x.0 == r.wire_id)
                        .map_or(0, |x| x.1);
                    slots::LegalTarget {
                        id: r.wire_id as u64,
                        mission: other.and_then(|s| s.mission).unwrap_or(p.mission),
                        kind: r.kind,
                        shape,
                        friendly,
                        pilot: other.map_or(10, |s| s.pilot_type),
                        in_space: other.is_some_and(|s| s.sector.is_some()),
                        capabilities: other.map_or(0, |s| s.equipment.hull.habm_capabilities.0),
                        asteroid_mask: mask,
                        can_mine: mask & 1 != 0,
                    }
                });
                let raw_t = t.map(|mut t| {
                    t.shape = if t.kind == Type::Ship {
                        slots::Shape::Ship
                    } else {
                        slots::Shape::Model
                    };
                    t
                });
                let sim_t = t.or_else(|| match c["shape"].as_str() {
                    Some("goto") | Some("layer") => Some(slots::LegalTarget {
                        id: 0,
                        mission: p.mission,
                        kind: Type::Buoy,
                        shape: if c["shape"] == "goto" {
                            slots::Shape::GotoOrder
                        } else {
                            slots::Shape::LayerBuild
                        },
                        friendly: false,
                        pilot: 10,
                        in_space: true,
                        capabilities: 0,
                        asteroid_mask: 0,
                        can_mine: false,
                    }),
                    _ => None,
                });
                let cid = c["cid"].as_i64().unwrap() as i16;
                dock.trace.borrow_mut().add(format!(
                    "legal|{id}|{cid}|{}|{}|{}",
                    u8::from(slots::legal(p, cid, sim_t)),
                    u8::from(slots::dispatch_legal(p, cid, raw_t)),
                    slots::default_order(p, t)
                ));
            }
            "command" | "autopilot" | "complete" | "retire-orders" => {
                let mut trace = dock.trace.borrow_mut();
                let mut site = SlotSite {
                    trace: &mut trace,
                    id,
                    buoys: &mut self.buoys,
                    execution: &mut e.execution,
                    navigation: &mut e.navigation,
                    accepted_attack: &mut e.accepted_attack,
                    world: &dock.world,
                };
                match c["mode"].as_str().unwrap() {
                    "command" => e.slots.set(
                        c["slot"].as_u64().unwrap() as usize,
                        Command {
                            target: reference(&c["target"]),
                            id: c["cid"].as_i64().unwrap() as i16,
                        },
                        &mut site,
                    ),
                    "autopilot" => e
                        .slots
                        .set_autopilot(c["value"].as_bool().unwrap(), &mut site),
                    "retire-orders" => e.slots.retire(&mut site),
                    _ => {
                        if let Some(t) = e.slots.commands[slots::PLAN].target {
                            e.slots.complete(t.handle, &mut site);
                        }
                        e.slots.set(slots::PLAN, Command::default(), &mut site);
                        e.execution.goto = None;
                    }
                }
            }
            "queue-order" => {
                let t = reference(&c["target"]);
                let wire = t.map_or((-1, -1), |t| (object_type(t.kind), t.wire_id));
                e.queue.queue(
                    &mut e.slots,
                    Command {
                        target: t,
                        id: c["cid"].as_i64().unwrap() as i16,
                    },
                    wire,
                    now,
                    dock.world.ship(id).unwrap().peer,
                );
            }
            "respond-order" => {
                e.queue
                    .respond(&mut e.slots, c["cid"].as_i64().unwrap() as i16, None);
            }
            "expire-orders" => {
                for e in &mut self.entries {
                    if dock.world.ship(e.id).unwrap().peer {
                        e.queue.expire(&mut e.slots, now);
                    }
                }
            }
            "order-state" => {
                if let Some(x) = c.get("lock") {
                    e.slots.missile_lock = f(x);
                }
                if let Some(x) = c.get("fraction") {
                    e.slots.fraction = f(x);
                    dock.world.ship_mut(id).unwrap().fraction = f(x);
                }
                if let Some(x) = c.get("gettingAmmo") {
                    e.slots.getting_ammo = x.as_bool().unwrap();
                }
                if let Some(x) = c.get("runningAway") {
                    e.slots.running_away = x.as_bool().unwrap();
                }
                if let Some(x) = c.get("cooldown") {
                    e.slots.check_cooldown = x.as_i64().unwrap() as i32;
                }
                if let Some(x) = c.get("seenTime") {
                    e.slots.target_first_not_seen = if x.is_null() { None } else { Some(d(x)) };
                }
                if let Some(x) = c.get("boost") {
                    e.navigation.want_boost = x.as_bool().unwrap();
                }
                if let Some(x) = c.get("side") {
                    dock.world.ship_mut(id).unwrap().side = x.as_i64().map(|x| x as i16);
                }
                if let Some(x) = c.get("dead") {
                    dock.world.ship_mut(id).unwrap().fraction =
                        if x.as_bool().unwrap() { 0.0 } else { 1.0 };
                }
                if let Some(x) = c.get("cloaking") {
                    dock.world.ship_mut(id).unwrap().equipment.cloaking = f(x);
                }
                if let Some(x) = c.get("native") {
                    self.native = x.as_bool().unwrap();
                }
                if let Some(x) = c.get("behaviour") {
                    e.combat.behaviour = x.as_i64().unwrap() as i32;
                }
                if let Some(x) = c.get("lastUpdate") {
                    dock.world.ship_mut(id).unwrap().equipment.last_update = d(x);
                    e.slots.last_update = d(x);
                }
            }
            "attack" => {
                e.execution = Execution {
                    attack: reference(&c["target"]),
                    ..Execution::default()
                };
                e.accepted_attack = e.execution.attack;
                set_attack(&mut e.slots, e.execution.attack);
            }
            "plot-combat" => self.plot_combat(dock, transit, i, now),
            "goto" => {
                if e.slots.npc {
                    e.slots.time_ran_away = e.slots.last_update;
                    e.slots.fraction_last_order = dock.world.ship(id).unwrap().fraction;
                    e.slots.running_away = false;
                    e.slots.getting_ammo = false;
                    e.slots.check_cooldown = 0;
                    e.slots.target_first_not_seen = None;
                }
                e.execution = Execution {
                    goto: Some(Goto {
                        kind: c["kind"].as_i64().unwrap() as i32,
                        sector: c["sector"].as_i64().unwrap() as i16,
                        position: v(&c["position"]),
                        reference: None,
                    }),
                    ..Execution::default()
                };
                e.navigation.new_order();
            }
            "plot-orders" => self.plot(dock, transit, i, now),
            _ => transit.apply(dock, c),
        }
    }
    fn plot_combat(&mut self, dock: &mut Driver, transit: &mut DriverTransit, i: usize, now: f64) {
        let id = self.entries[i].id;
        let mut attack = self.entries[i].execution.attack;
        if let Some(reference) = attack {
            let ship = dock.world.ship(id).unwrap();
            let other = dock.world.ship(reference.wire_id as u64).unwrap();
            if other.sector != ship.sector {
                let chase = travel::warp_chase(
                    ship.sector,
                    other.sector,
                    other.position,
                    other.fraction <= 0.0,
                    self.entries[i].accepted_attack == Some(reference),
                    ship.equipment.hull.scanner_range.value(),
                    self.entries[i].slots.getting_ammo,
                    &transit.transit.warps,
                );
                if chase == travel::Chase::Keep {
                    return;
                }
                let follow = matches!(chase, travel::Chase::Cluster(_));
                let e = &mut self.entries[i];
                e.execution.attack = None;
                set_attack(&mut e.slots, None);
                if follow {
                    e.execution.goto = Some(Goto {
                        kind: 1,
                        sector: other.sector.unwrap(),
                        position: Vector::ZERO,
                        reference: None,
                    });
                    e.navigation.reset();
                } else {
                    e.accepted_attack = None;
                }
                attack = None;
            }
        }
        if self.entries[i].execution.goto.is_some() {
            let accepted = self.entries[i].accepted_attack.and_then(|reference| {
                let ship = dock.world.ship(id).unwrap();
                let other = dock.world.ship(reference.wire_id as u64)?;
                let visible = other.sector == ship.sector
                    && other.station.is_none()
                    && other.fraction > 0.0
                    && other.side != ship.side
                    && allegiance_server::visibility::math::in_detect_range(
                        SightBody::new(ship.position, 0.5 * ship.equipment.hull.length.value()),
                        ship.equipment.hull.scanner_range.value(),
                        SightBody::new(other.position, 0.5 * other.equipment.hull.length.value()),
                        other.equipment.hull.signature.value() * other.equipment.cloaking,
                    );
                visible.then_some(reference)
            });
            let e = &mut self.entries[i];
            let decision = travel::goto_tick(
                &mut e.slots,
                &mut e.combat.behaviour,
                true,
                accepted,
                None,
                now,
            );
            if let Some(reference) = decision.reacquire {
                e.execution.goto = None;
                e.execution.attack = Some(reference);
                e.slots.commands[slots::CURRENT].target = Some(reference);
                attack = Some(reference);
            }
        }
        if attack.is_none() {
            self.plot(dock, transit, i, now);
            dock.world.ship_mut(id).unwrap().equipment.state_m &=
                !(combat::WEAPONS | combat::MISSILE | combat::MINE);
            return;
        }
        let reference = attack.unwrap();
        let ship = dock.world.ship(id).unwrap();
        let other = dock.world.ship(reference.wire_id as u64).unwrap();
        let mover = navigation::mover(ship, self.ga);
        let friendly = ship.side.is_some()
            && other.side.is_some()
            && (ship.side == other.side
                || dock.host.allies.iter().any(|&(a, b)| {
                    ship.side == Some(a) && other.side == Some(b)
                        || ship.side == Some(b) && other.side == Some(a)
                }));
        let visible = other.sector == ship.sector
            && other.station.is_none()
            && (ship.side == other.side
                || allegiance_server::visibility::math::in_detect_range(
                    SightBody::new(ship.position, mover.radius),
                    ship.equipment.hull.scanner_range.value(),
                    SightBody::new(other.position, 0.5 * other.equipment.hull.length.value()),
                    other.equipment.hull.signature.value() * other.equipment.cloaking,
                ));
        let target = combat::Target {
            id: reference.handle,
            position: other.position,
            velocity: other.equipment.kinematics.velocity,
            radius: 0.5 * other.equipment.hull.length.value(),
            local: other.sector == ship.sector,
            enemy: ship.side.is_some()
                && other.side.is_some()
                && !friendly
                && other.fraction > 0.0
                && other.station.is_none(),
            visible,
            accepted: self.entries[i].accepted_attack == Some(reference),
            investigate: true,
        };
        let mut obstacles = Vec::new();
        for other_ship in &dock.world.ships {
            if other_ship.sector != ship.sector
                || other_ship.id == id
                || other_ship.id == reference.wire_id as u64
                || other_ship.side != ship.side
                || ship.side.is_none()
            {
                continue;
            }
            obstacles.push(native::Obstacle {
                key: key(Kind::Ship, other_ship.id as i16),
                kind: Kind::Ship,
                position: other_ship.position,
                velocity: other_ship.equipment.kinematics.velocity,
                radius: 0.5 * other_ship.equipment.hull.length.value(),
                ignore: false,
            });
        }
        for st in &dock.world.stations {
            if Some(st.sector) == ship.sector && !st.dead {
                obstacles.push(native::Obstacle {
                    key: key(Kind::Station, st.id as i16),
                    kind: Kind::Station,
                    position: st.position,
                    velocity: Vector::ZERO,
                    radius: st.radius,
                    ignore: false,
                });
            }
        }
        let previous = ship.equipment.inputs.controls;
        let state = ship.equipment.state_m & !allegiance_server::sim::motion::buttons::MOVE;
        let weapon = self.entries[i].weapon;
        let range = weapon.map_or(0.0, |w| w.speed * w.lifespan);
        let prepared = legacy::attack(&mover, target, weapon, range, &obstacles, previous);
        if !prepared.dodged {
            self.entries[i].navigation.intended = -1;
        }
        let e = &mut self.entries[i];
        let result = e.combat.plot(
            &mover,
            &mut e.slots,
            combat::Input {
                target: Some(target),
                weapon,
                missile: None,
                controls: prepared.controls,
                before_plot: allegiance_server::sim::motion::Controls::default(),
                state,
                dt: (now - ship.equipment.last_update) as f32,
                dodged: prepared.dodged,
                dodge_state: prepared.dodge_state,
                defending: false,
                priority: None,
            },
        );
        let s = dock.world.ship_mut(id).unwrap();
        s.equipment.inputs.controls = result.controls;
        s.equipment.state_m = result.state;
        match result.action {
            combat::Action::Release => {
                e.execution.attack = None;
                e.accepted_attack = None;
                set_attack(&mut e.slots, None);
            }
            combat::Action::Investigate => {
                e.execution.attack = None;
                e.accepted_attack = None;
                e.execution.goto = Some(Goto {
                    kind: 0,
                    sector: s.sector.unwrap(),
                    position: target.position,
                    reference: None,
                });
                e.combat.behaviour |= 0x80;
                set_attack(&mut e.slots, None);
            }
            _ => {}
        }
    }
    fn plot(&mut self, dock: &mut Driver, transit: &mut DriverTransit, i: usize, now: f64) {
        let e = &self.entries[i];
        let id = e.id;
        let ship = dock.world.ship(id).unwrap();
        if ship.station.is_some()
            || ship.sector.is_none()
            || !e.slots.npc
                && e.execution.goto.is_none()
                && !(e.slots.autopilot && e.execution.station.is_some())
        {
            return;
        }
        let mover = navigation::mover(ship, self.ga);
        let sector = ship.sector.unwrap();
        let native = self.native && e.slots.npc;
        let friendly = |a: Option<i16>, b: Option<i16>| {
            a.is_some()
                && b.is_some()
                && (a == b
                    || self.groups.iter().any(|&(x, y)| {
                        a == Some(x) && b == Some(y) || a == Some(y) && b == Some(x)
                    }))
        };
        let mut target = None;
        let mut completion = navigation::Completion::Other;
        let mut bays = Vec::new();
        if let Some(g) = e.execution.goto {
            completion = if g.kind == 1 {
                navigation::Completion::Cluster
            } else {
                navigation::Completion::Waypoint
            };
            let mut t = Target {
                key: key(Kind::Point, 0),
                cluster: g.sector,
                position: g.position,
                radius: 20.0,
                ..Target::default()
            };
            if native && let Some(reference) = g.reference {
                match reference.kind {
                    Type::Buoy => {
                        let b = self
                            .buoys
                            .iter()
                            .find(|b| b.id == reference.wire_id)
                            .unwrap();
                        t.key = key(Kind::Point, b.id);
                        t.radius = if b.visible { 20.0 } else { 2.0 };
                        t.position = b.position;
                        t.cluster = b.sector;
                    }
                    Type::Ship => {
                        if let Some(other) = dock.world.ship(reference.wire_id as u64) {
                            t = Target {
                                key: key(Kind::Ship, reference.wire_id),
                                cluster: other.sector.unwrap_or(g.sector),
                                kind: Kind::Ship,
                                position: other.position,
                                velocity: other.equipment.kinematics.velocity,
                                radius: 0.5 * other.equipment.hull.length.value(),
                                present: navigation::target_present(
                                    other.fraction <= 0.0,
                                    other.station.is_some(),
                                    navigation::can_see(
                                        &mover,
                                        navigation::Visibility {
                                            side: ship.side,
                                            owner: other.side,
                                            side_seen: false,
                                            parent: ship.parent.is_some(),
                                            sector: ship.sector,
                                            target_sector: other.sector.unwrap_or(-1),
                                            position: other.position,
                                            radius: 0.5 * other.equipment.hull.length.value(),
                                            signature: other.equipment.hull.signature.value()
                                                * other.equipment.cloaking,
                                            signature_scale: 1.0,
                                            scanner: ship.equipment.hull.scanner_range.value(),
                                            flag: false,
                                        },
                                        &[],
                                    ),
                                ),
                                ..Target::default()
                            };
                        } else {
                            t.present = false;
                        }
                    }
                    _ => {}
                }
            }
            target = Some(t);
        } else if let Some(reference) = e.execution.station {
            let st = dock.world.station(reference.wire_id as u64).unwrap();
            let need = if ship.equipment.hull.habm_capabilities.0 & 0x80 != 0 {
                0x20
            } else {
                0x1000
            };
            let enter = friendly(ship.side, Some(st.side)) && st.capabilities & need != 0;
            target = Some(Target {
                key: key(Kind::Station, reference.wire_id),
                cluster: st.sector,
                kind: Kind::Station,
                objective: if enter {
                    native::Objective::Enter
                } else {
                    native::Objective::Goto
                },
                position: st.position,
                radius: st.radius,
                present: !st.dead,
                ..Target::default()
            });
            if let Some((_, geom)) = dock.host.station_bays.iter().find(|g| g.0 == st.id) {
                let count = if ship.equipment.hull.habm_capabilities.0 & 0x80 != 0 {
                    geom.lands.len()
                } else {
                    geom.capital_land_slots
                };
                for range in geom.lands.iter().take(count.min(64)) {
                    let p = &geom.planes[range.start];
                    bays.push(Bay {
                        center: st.orientation.times(Vector(p.position)),
                        direction: st.orientation.times(normalize(Vector(p.direction))),
                    });
                }
            }
        }
        let mut obstacles = Vec::new();
        for other in &dock.world.ships {
            if other.id == id || other.sector != Some(sector) {
                continue;
            }
            if native
                && (other.fraction <= 0.0 || other.station.is_some() || other.parent.is_some())
            {
                continue;
            }
            let ignore = if native {
                !friendly(ship.side, other.side) && ship.pilot_type < 10
                    || other.id < id
                        && ship.pilot_type < 10
                        && other.pilot_type < 10
                        && other.equipment.state_m & 0x2000 == 0
                        && transit
                            .transit
                            .flight(other.id)
                            .is_none_or(|f| f.ripcord.is_none())
            } else {
                other.side != ship.side || ship.side.is_none()
            };
            obstacles.push(native::Obstacle {
                key: key(Kind::Ship, other.id as i16),
                kind: Kind::Ship,
                position: other.position,
                velocity: other.equipment.kinematics.velocity,
                radius: 0.5 * other.equipment.hull.length.value(),
                ignore,
            });
        }
        for st in &dock.world.stations {
            if st.sector == sector && !st.dead {
                obstacles.push(native::Obstacle {
                    key: key(Kind::Station, st.id as i16),
                    kind: Kind::Station,
                    position: st.position,
                    velocity: Vector::ZERO,
                    radius: st.radius,
                    ignore: !native
                        && e.execution
                            .station
                            .is_some_and(|t| t.wire_id == st.id as i16),
                });
            }
        }
        if native {
            for w in &transit.transit.warps {
                if w.sector == sector {
                    obstacles.push(native::Obstacle {
                        key: key(Kind::Warp, w.id),
                        kind: Kind::Warp,
                        position: w.position.unwrap_or_default(),
                        velocity: Vector::ZERO,
                        radius: w.radius,
                        ignore: false,
                    });
                }
            }
        }
        let clusters: Vec<_> = dock
            .world
            .sectors
            .iter()
            .map(|s| native::Cluster {
                id: s.0,
                friendly: true,
            })
            .collect();
        let mut site = PlotSite {
            trace: dock.trace.clone(),
            completed: false,
            draws: dock.random.draws,
            allies: &dock.host.allies,
            seen_warps: &self.seen_warps,
            enabled: self.trace_plans,
        };
        let input = navigation::Input {
            native,
            npc: e.slots.npc,
            autopilot: e.slots.autopilot,
            ga: self.ga,
            now,
            target,
            completion,
            bays: &bays,
            legacy_dock: if e.execution.station.is_some() && !bays.is_empty() {
                Some(0)
            } else {
                None
            },
            obstacles: &obstacles,
            ripcord_obstacles: &obstacles,
            clusters: &clusters,
            view: 0,
            allow_ripcord: true,
        };
        self.entries[i].navigation.plot(
            &mut dock.world,
            id,
            &mut transit.transit,
            input,
            &mut self.scratch,
            &mut site,
        );
        if site.completed {
            let e = &mut self.entries[i];
            if native && let Some(t) = e.slots.commands[slots::PLAN].target {
                let mut trace = dock.trace.borrow_mut();
                let mut site = SlotSite {
                    trace: &mut trace,
                    id,
                    buoys: &mut self.buoys,
                    execution: &mut e.execution,
                    navigation: &mut e.navigation,
                    accepted_attack: &mut e.accepted_attack,
                    world: &dock.world,
                };
                e.slots.complete(t.handle, &mut site);
            }
            if !native && e.slots.training {
                let mut trace = dock.trace.borrow_mut();
                let mut site = SlotSite {
                    trace: &mut trace,
                    id,
                    buoys: &mut self.buoys,
                    execution: &mut e.execution,
                    navigation: &mut e.navigation,
                    accepted_attack: &mut e.accepted_attack,
                    world: &dock.world,
                };
                e.slots.replace_target(slots::PLAN, None, &mut site);
            }
            e.execution.goto = None;
        }
    }
    pub fn dump(&self, dock: &Driver) {
        let mut trace = dock.trace.borrow_mut();
        for e in &self.entries {
            if !self.selected.is_empty() && !self.selected.contains(&e.id) {
                continue;
            }
            let s = &e.slots;
            let ship = dock.world.ship(e.id).unwrap();
            let eq = &ship.equipment;
            trace.add(format!(
                "slots|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}",
                e.id,
                s.commands[0].id,
                target_text(s.commands[0].target),
                s.commands[1].id,
                target_text(s.commands[1].target),
                s.commands[2].id,
                target_text(s.commands[2].target),
                s.commands[3].id,
                target_text(s.commands[3].target),
                fb(s.missile_lock),
                fb(s.fraction_last_order),
                db(s.time_ran_away),
                u8::from(s.running_away),
                u8::from(s.getting_ammo),
                s.check_cooldown,
                s.target_first_not_seen.map_or_else(|| "none".into(), db),
                u8::from(s.drilling),
                db(e.queue.queued_at),
                s.queued_wire.0,
                s.queued_wire.1,
                s.accepted_wire.0,
                s.accepted_wire.1
            ));
            let g = e.execution.goto;
            let wp = e.navigation.waypoints;
            trace.add(format!(
                "flight|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}",
                e.id,
                wp.mask,
                wp.warp_id,
                u8::from(e.navigation.want_boost),
                e.navigation.intended,
                fb(eq.inputs.controls.axes[0]),
                fb(eq.inputs.controls.axes[1]),
                fb(eq.inputs.controls.axes[2]),
                fb(eq.inputs.controls.throttle),
                eq.state_m,
                g.map_or(-1, |g| g.kind),
                g.map_or(-1, |g| g.sector),
                g.map_or_else(|| "none".into(), |g| vb(g.position)),
                e.execution
                    .attack
                    .filter(|t| t.kind == Type::Ship)
                    .map_or(-1, |t| t.wire_id),
                dock.random.draws
            ));
        }
        for b in &self.buoys {
            trace.add(format!("buoy|{}|{}", b.id, b.consumers));
        }
    }
}
fn weapon(root: &Value, row: &Value) -> Option<combat::Weapon> {
    use allegiance_server::data::{
        core_parts::{Part, PartTail},
        records,
    };
    for part in row["parts"].as_array().unwrap() {
        if part["mount"] != 0 {
            continue;
        }
        let data = Part::decode(&driver::hex(part["part"].as_str().unwrap())).unwrap();
        if let PartTail::Weapon(w) = data.type_ {
            for p in root["projectiles"].as_array().unwrap() {
                let p = records::Projectile::decode(&driver::hex(p.as_str().unwrap())).unwrap();
                if p.projectile_type_id == w.projectile_type_id {
                    return Some(combat::Weapon {
                        speed: p.speed.value(),
                        lifespan: p.lifespan.value()
                            * if w.energy_per_shot.value() != 0.0 {
                                f(&root["ga"][15])
                            } else {
                                1.0
                            },
                        ammo: w.c_ammo_per_shot != 0,
                        speed_ammo: f(&root["ga"][14]),
                        absolute: p.absolute_f,
                    });
                }
            }
        }
    }
    None
}
fn set_attack(slots: &mut Slots, target: Option<Reference>) {
    slots.replace_target(slots::CURRENT, target, &mut ());
    slots.plan_changed();
}

fn normalize(v: Vector) -> Vector {
    let l = v.length();
    if l == 0.0 { Vector::ZERO } else { v / l }
}
fn key(kind: Kind, id: i16) -> i32 {
    (kind as i32 + 1) * 65536 + id as u16 as i32
}
struct PlotSite<'a> {
    trace: std::rc::Rc<std::cell::RefCell<driver::Trace>>,
    completed: bool,
    draws: usize,
    allies: &'a [(i16, i16)],
    seen_warps: &'a [i16],
    enabled: bool,
}
impl transit::Site for PlotSite<'_> {
    fn can_see_warp(&self, world: &World, id: u64, warp: transit::Warp) -> bool {
        if self.seen_warps.contains(&warp.id) {
            return true;
        }
        let ship = world.ship(id).unwrap();
        let mover = navigation::mover(ship, [1.0; 4]);
        navigation::can_see(
            &mover,
            navigation::Visibility {
                side: ship.side,
                owner: None,
                side_seen: false,
                parent: ship.parent.is_some(),
                sector: ship.sector,
                target_sector: warp.sector,
                position: warp.position.unwrap_or_default(),
                radius: warp.radius,
                signature: 0.0,
                signature_scale: 1.0,
                scanner: ship.equipment.hull.scanner_range.value(),
                flag: false,
            },
            &[],
        )
    }

    fn friendly(&self, a: i16, b: i16) -> bool {
        a == b || self.allies.contains(&(a, b)) || self.allies.contains(&(b, a))
    }
    fn event(&mut self, _t: &mut Transit, _w: &mut World, e: Event) {
        if let Event::Start {
            ship,
            anchor,
            requested,
            first,
        } = e
        {
            self.trace.borrow_mut().add(format!(
                "ripcord-start|{ship}|{}|{}|{}|{requested}|{}",
                anchor.kind.object_type(),
                anchor.wire_id,
                anchor.sector,
                u8::from(first)
            ));
        }
    }
}
impl navigation::Site for PlotSite<'_> {
    fn completed(&mut self, _world: &mut World, _ship: u64) {
        self.completed = true;
    }
    fn planned(&mut self, ship: u64, r: native::Result, nav: &Navigation) {
        if !self.enabled {
            return;
        }
        let mut trace = self.trace.borrow_mut();
        let tick = trace.tick;
        crate::pure::result(
            &mut trace.out,
            tick,
            ship as i32,
            r,
            nav.waypoints.mask,
            nav.waypoints.warp_id,
            self.draws,
        );
    }
}
pub fn run(root: &Value) -> String {
    let mut dock = Driver::new(root);
    let mut transit = DriverTransit::new(root, &mut dock);
    let mut orders = Orders::new(root, &dock);
    for (tick, c) in root["steps"].as_array().unwrap().iter().enumerate() {
        dock.trace.borrow_mut().tick = tick;
        orders.apply(&mut dock, &mut transit, c);
        if c["mode"] != "legal-order" {
            orders.dump(&dock);
        }
    }
    std::mem::take(&mut dock.trace.borrow_mut().out)
}
