//! RS-H46B support-jobs differential driver. Reads the same scripted tape as
//! the C# runner (World.cs) and replays it through the `sim::jobs_support`
//! model, publishing the identical raw-bit trace. Host facts (visibility
//! booleans, priority scans, resupply candidates, repair target rows, turn
//! parameters) come from the tape exactly as the C# arm reads them from the
//! live world; any disagreement shows up as a differing trace line.
#![forbid(unsafe_code)]
use allegiance_server::sim::{
    jobs_support::{
        Goto, GotoKind, Support,
        carrier::{self},
        chatter,
        repair::{self, Credit, Input, Order, Target, Weapon},
        resupply::{self, CarrierFact, CarrierHealth, Facts, Started, StationFact},
        wingman::{self, Kind, Own, Seen},
    },
    motion::{Controls, Orientation, Vector},
    orders::{
        native::Mover,
        slots::{self, Command, Reference, Slots, Type},
    },
    transit::Warp,
};
#[path = "defend_retreat.rs"]
mod defend_retreat;
use serde_json::Value;
use std::collections::HashMap;

fn f32_bits(x: f32) -> String {
    format!("{:08x}", x.to_bits())
}
fn f64_bits(x: f64) -> String {
    format!("{:016x}", x.to_bits())
}
fn hex_f32(row: &str, offset: usize) -> f32 {
    let bytes: Vec<u8> = (0..row.len())
        .step_by(2)
        .map(|i| u8::from_str_radix(&row[i..i + 2], 16).unwrap())
        .collect();
    f32::from_bits(u32::from_le_bytes([
        bytes[offset],
        bytes[offset + 1],
        bytes[offset + 2],
        bytes[offset + 3],
    ]))
}
fn hex_u16(row: &str, offset: usize) -> i16 {
    let bytes: Vec<u8> = (0..row.len())
        .step_by(2)
        .map(|i| u8::from_str_radix(&row[i..i + 2], 16).unwrap())
        .collect();
    i16::from_le_bytes([bytes[offset], bytes[offset + 1]])
}
fn bits(v: &Value) -> f32 {
    f32::from_bits(v.as_u64().unwrap() as u32)
}
fn vec(v: &Value) -> Vector {
    Vector([bits(&v[0]), bits(&v[1]), bits(&v[2])])
}
fn hex64(v: &Value) -> f64 {
    f64::from_bits(u64::from_str_radix(v.as_str().unwrap(), 16).unwrap())
}
fn type_of(t: i64) -> Type {
    match t {
        0 => Type::Ship,
        1 => Type::Station,
        4 => Type::Probe,
        other => panic!("unsupported target type {other}"),
    }
}
fn kind_of(s: &str) -> Kind {
    match s {
        "ship" => Kind::Ship,
        "probe" => Kind::Probe,
        "station" => Kind::Station,
        other => panic!("unsupported kind {other}"),
    }
}
fn reference(v: &Value) -> Reference {
    let id = v["id"].as_i64().unwrap() as i16;
    Reference {
        handle: id as u64,
        kind: type_of(v["type"].as_i64().unwrap()),
        wire_id: id,
    }
}
fn goto_kind(k: GotoKind) -> i32 {
    match k {
        GotoKind::Waypoint => 0,
        GotoKind::Cluster => 1,
    }
}

struct ShipState {
    extra: defend_retreat::Extra,
    support: Support,
    slots: Slots,
    behaviour: i32,
    sector: Option<i16>,
    side: Option<i16>,
    position: Vector,
    velocity: Vector,
    radius: f32,
    scanner: f32,
    controls: Controls,
    state_m: i32,
    last_update: f64,
    fraction: f32,
    ammo: i16,
    dead: bool,
    docked: bool,
    drone_clock: bool,
    hull: String,
    /// The ship's live TurnRates (pose[15..18]) — native's Drift term reads
    /// TurnRates, while the Axis maximum reads the hull MaxTurnRates.
    turn_rates: [f32; 3],
}

impl ShipState {
    fn mover(&self) -> Mover {
        Mover {
            position: self.position,
            velocity: self.velocity,
            orientation: Orientation::default(),
            radius: self.radius,
            turn: allegiance_server::sim::dock::approach::Turn {
                mass: hex_f32(&self.hull, 364),
                max_speed: hex_f32(&self.hull, 372),
                max_yaw: hex_f32(&self.hull, 376),
                max_pitch: hex_f32(&self.hull, 380),
                torque_yaw: hex_f32(&self.hull, 388),
                torque_pitch: hex_f32(&self.hull, 392),
                rate_yaw: self.turn_rates[0],
                rate_pitch: self.turn_rates[1],
                thrust: 0.0,
            },
            max_roll: 2.0,
            torque_roll: 0.0,
            rate_roll: 0.0,
            experimental: false,
        }
    }
    fn own(&self) -> Own {
        Own {
            sector: self.sector,
            side: self.side,
            position: self.position,
            radius: self.radius,
            scanner: self.scanner,
        }
    }
}

pub fn run(root: &Value) -> String {
    let mut out = String::new();
    let mut ships: HashMap<i16, ShipState> = HashMap::new();
    let mut order: Vec<i16> = Vec::new();
    let mut watch: Vec<i16> = Vec::new();
    let mut warps: Vec<Warp> = Vec::new();
    let mut credits: HashMap<i16, Credit> = HashMap::new();
    if let Some(w) = root.get("watch") {
        for id in w.as_array().unwrap() {
            watch.push(id.as_i64().unwrap() as i16);
        }
    }
    for row in root["ships"].as_array().unwrap() {
        let id = row["id"].as_i64().unwrap() as i16;
        let hull = row["hull"].as_str().unwrap().to_string();
        let pose = &row["pose"];
        let mut slots = Slots::default();
        slots.npc = row.get("npc").and_then(Value::as_bool).unwrap_or(false);
        slots.pilot = row.get("pilot").and_then(Value::as_u64).unwrap_or(10) as u8;
        // The tape assembles every ship at initialTime 1000 (InitClock).
        slots.last_update = 1000.0;
        let position = Vector([bits(&pose[0]), bits(&pose[1]), bits(&pose[2])]);
        let velocity = Vector([bits(&pose[3]), bits(&pose[4]), bits(&pose[5])]);
        let state = ShipState {
            extra: defend_retreat::Extra::new(row, root),
            support: Support::default(),
            slots,
            behaviour: 0x22,
            sector: Some(row["sector"].as_i64().unwrap() as i16),
            side: row
                .get("side")
                .filter(|v| !v.is_null())
                .map(|v| v.as_i64().unwrap() as i16),
            position,
            velocity,
            radius: 0.5 * hex_f32(&hull, 424),
            scanner: hex_f32(&hull, 412),
            controls: Controls {
                axes: [0.0; 3],
                // ControlData.Neutral (ControlData.cs:32): full reverse.
                throttle: -1.0,
            },
            state_m: 0,
            last_update: 1000.0,
            fraction: 1.0,
            ammo: 0,
            dead: false,
            docked: row["station"].as_i64().unwrap_or(-1) >= 0,
            drone_clock: false,
            hull,
            turn_rates: [bits(&pose[15]), bits(&pose[16]), bits(&pose[17])],
        };
        ships.insert(id, state);
        order.push(id);
    }
    for row in root["warps"].as_array().unwrap_or(&Vec::new()) {
        warps.push(Warp {
            id: row["id"].as_i64().unwrap() as i16,
            sector: row["sector"].as_i64().unwrap() as i16,
            destination: row
                .get("destination")
                .filter(|v| !v.is_null())
                .map(|v| v.as_i64().unwrap() as i16),
            partner: row["partner"].as_i64().unwrap() as i16,
            position: row.get("position").filter(|v| !v.is_null()).map(vec),
            forward: Vector::ZERO,
            radius: row["radius"].as_f64().unwrap() as f32,
            mass_limit: bits(&row["mass"]),
        });
    }
    let mut tick = 0usize;
    for step in root["steps"].as_array().unwrap() {
        let mode = step["mode"].as_str().unwrap();
        let dump = !matches!(mode, "combat" | "cue" | "canland");
        apply(
            root,
            step,
            tick,
            &mut ships,
            &order,
            &warps,
            &mut credits,
            &mut out,
        );
        for state in ships.values_mut() {
            if !state.slots.running_away {
                state.extra.retreat.plan_changed();
            }
        }
        if dump {
            out.push_str(&format!("{tick}|rng|0\n"));
            for id in &order {
                if !watch.is_empty() && !watch.contains(id) {
                    continue;
                }
                let s = &ships[id];
                let cells: Vec<String> = vec![
                    opt(s.support.attack),
                    opt(s.support.attack_static),
                    opt(s.support.command_target),
                    opt(s.support.accepted_attack),
                    s.slots.commands[slots::ACCEPTED].id.to_string(),
                    slot_type(&s.slots.commands[slots::ACCEPTED]),
                    slot_id(&s.slots.commands[slots::ACCEPTED]),
                    s.slots.commands[slots::PLAN].id.to_string(),
                    // The dumped C# plan columns are PlanCommandId +
                    // PlanCommandTarget (the Model mirror). None of these ops
                    // writes PlanCommandTarget (the resupply station rides the
                    // station-typed PlanTarget), so the mirror stays empty.
                    "-1".to_string(),
                    "-1".to_string(),
                    goto(&s.support.goto),
                    goto(&s.support.interrupted_goto),
                    opt(s.support.repair),
                    opt(s.support.repair_station),
                    opt(s.support.pickup),
                    opt(s.support.defend),
                    opt(s.support.ammo_carrier),
                    i16::from(s.slots.getting_ammo).to_string(),
                    s.slots.check_cooldown.to_string(),
                    s.behaviour.to_string(),
                    f64_bits(s.slots.time_ran_away),
                    f32_bits(s.slots.fraction_last_order),
                    i16::from(s.slots.running_away).to_string(),
                    match s.slots.target_first_not_seen {
                        Some(t) => f64_bits(t),
                        None => "none".to_string(),
                    },
                    f32_bits(s.controls.axes[0]),
                    f32_bits(s.controls.axes[1]),
                    f32_bits(s.controls.axes[2]),
                    f32_bits(s.controls.throttle),
                    s.state_m.to_string(),
                ];
                out.push_str(&format!("{tick}|support|{id}|{}\n", cells.join("|")));
                if root["defendRetreat"].as_bool().unwrap_or(false) {
                    defend_retreat::dump(s, *id, tick, &mut out);
                }
            }
        }
        tick += 1;
    }
    out
}

fn opt(h: Option<u64>) -> String {
    match h {
        Some(h) => h.to_string(),
        None => "-1".to_string(),
    }
}
fn slot_type(c: &Command) -> String {
    match &c.target {
        Some(r) => r.kind.object_type().to_string(),
        None => "-1".to_string(),
    }
}
fn slot_id(c: &Command) -> String {
    match &c.target {
        Some(r) => r.wire_id.to_string(),
        None => "-1".to_string(),
    }
}
fn goto(g: &Option<Goto>) -> String {
    match g {
        Some(g) => format!(
            "{}|{}|{}|{}|{}",
            goto_kind(g.kind),
            g.cluster,
            f32_bits(g.position.0[0]),
            f32_bits(g.position.0[1]),
            f32_bits(g.position.0[2])
        ),
        None => "-1|-1|none".to_string(),
    }
}

fn ship(id: i16, ships: &mut HashMap<i16, ShipState>) -> &mut ShipState {
    ships.get_mut(&id).unwrap()
}

fn clear_plan_slot(slots: &mut Slots) {
    slots.replace_target(slots::PLAN, None, &mut ());
    slots.commands[slots::PLAN].id = slots::NONE;
}

fn seen_fact(v: &Value) -> Seen {
    Seen {
        handle: v["handle"].as_u64().unwrap(),
        kind: kind_of(v["kind"].as_str().unwrap()),
        present: v["present"].as_bool().unwrap(),
        side: v
            .get("side")
            .filter(|s| !s.is_null())
            .map(|s| s.as_i64().unwrap() as i16),
        side_known: v["side_known"].as_bool().unwrap(),
        flag: v["flag"].as_bool().unwrap(),
        signature: bits(&v["signature"]),
        signature_scale: bits(&v["signature_scale"]),
        radius: bits(&v["radius"]),
        position: vec(&v["position"]),
        sector: v
            .get("sector")
            .filter(|s| !s.is_null())
            .map(|s| s.as_i64().unwrap() as i16),
        dead: v["dead"].as_bool().unwrap(),
        docked: v["docked"].as_bool().unwrap(),
        damageable: v["damageable"].as_bool().unwrap(),
    }
}

#[allow(clippy::too_many_arguments)]
fn apply(
    root: &Value,
    step: &Value,
    tick: usize,
    ships: &mut HashMap<i16, ShipState>,
    order: &[i16],
    warps: &[Warp],
    credits: &mut HashMap<i16, Credit>,
    out: &mut String,
) {
    let mode = step["mode"].as_str().unwrap();
    let id = step["id"].as_i64().unwrap_or(-1) as i16;
    match mode {
        "set" => {
            let s = ship(id, ships);
            defend_retreat::set(s, step);
            if let Some(p) = step.get("position") {
                s.position = vec(p);
            }
            if let Some(v) = step.get("velocity") {
                s.velocity = vec(v);
            }
            if let Some(side) = step.get("side") {
                s.side = if side.is_null() {
                    None
                } else {
                    Some(side.as_i64().unwrap() as i16)
                };
            }
            if let Some(sector) = step.get("sector") {
                s.sector = Some(sector.as_i64().unwrap() as i16);
            }
            if let Some(station) = step.get("station") {
                s.docked = !station.is_null();
            }
            if let Some(fr) = step.get("fraction") {
                s.fraction = bits(fr);
                s.slots.fraction = s.fraction;
                s.dead = s.fraction <= 0.0;
                if s.fraction > s.slots.fraction_last_order {
                    s.slots.fraction_last_order = s.fraction;
                }
            }
            if let Some(am) = step.get("ammo") {
                s.ammo = am.as_i64().unwrap() as i16;
            }
            if let Some(dead) = step.get("dead") {
                s.dead = dead.as_bool().unwrap();
                s.fraction = if s.dead { 0.0 } else { 1.0 };
                s.slots.fraction = s.fraction;
                if s.fraction > s.slots.fraction_last_order {
                    s.slots.fraction_last_order = s.fraction;
                }
            }
            if let Some(b) = step.get("behaviour") {
                s.behaviour = b.as_i64().unwrap() as i32;
            }
            if let Some(cd) = step.get("cooldown") {
                s.slots.check_cooldown = cd.as_i64().unwrap() as i32;
            }
            if let Some(st) = step.get("seenTime") {
                s.slots.target_first_not_seen = if st.is_null() { None } else { Some(hex64(st)) };
            }
            if let Some(lu) = step.get("lastUpdate") {
                s.last_update = hex64(lu);
                s.slots.last_update = s.last_update;
            }
            if let Some(tra) = step.get("timeRanAway") {
                s.slots.time_ran_away = hex64(tra);
            }
            if let Some(flo) = step.get("fractionLastOrder") {
                s.slots.fraction_last_order = bits(flo);
            }
            if let Some(ga) = step.get("gettingAmmo") {
                s.slots.getting_ammo = ga.as_bool().unwrap();
            }
            if let Some(ra) = step.get("runningAway") {
                s.slots.running_away = ra.as_bool().unwrap();
            }
            if let Some(c) = step.get("controls") {
                s.controls.axes = [bits(&c[0]), bits(&c[1]), bits(&c[2])];
                s.controls.throttle = bits(&c[3]);
            }
            if let Some(sm) = step.get("stateM") {
                s.state_m = sm.as_i64().unwrap() as i32;
            }
            if let Some(g) = step.get("goto") {
                let next = if g.is_null() {
                    None
                } else {
                    Some(Goto {
                        kind: if g["kind"].as_i64().unwrap() == 0 {
                            GotoKind::Waypoint
                        } else {
                            GotoKind::Cluster
                        },
                        cluster: g["sector"].as_i64().unwrap() as i16,
                        position: vec(&g["position"]),
                    })
                };
                // SetGoto(order) mutual exclusion (Ship.cs:6315-6336): the rival
                // clear always runs; the setter's equality gate (Ship.cs:2200)
                // suppresses only the write and its DronePlanChanged.
                match next {
                    Some(goto) => {
                        s.support.attack_static = None;
                        // SetGoto clears AttackTarget through its property
                        // setter (Ship.cs:2340-2348): the CommandTarget mirror
                        // resets only when the attack slot actually changes.
                        // CommandTarget itself is never in the clear list.
                        if s.support.attack.is_some() {
                            s.support.command_target = None;
                        }
                        s.support.attack = None;
                        s.support.accepted_attack = None;
                        s.support.interrupted_goto = None;
                        s.support.defend = None;
                        s.support.repair = None;
                        s.support.repair_station = None;
                        clear_plan_slot(&mut s.slots);
                        let changed = s.support.goto != Some(goto);
                        s.support.goto = Some(goto);
                        if changed {
                            s.slots.plan_changed();
                        }
                    }
                    // SetGoto(null): the goto-only cancel path (Ship.cs:6338-6341).
                    None => {
                        let changed = s.support.goto.is_some();
                        s.support.goto = None;
                        if changed {
                            s.slots.plan_changed();
                        }
                    }
                }
            }
            if let Some(pickup) = step.get("pickup") {
                let target = if pickup.is_null() {
                    None
                } else {
                    Some(Reference {
                        handle: pickup.as_u64().unwrap(),
                        kind: Type::Ship,
                        wire_id: pickup.as_i64().unwrap() as i16,
                    })
                };
                resupply::set_pickup(&mut s.support, &mut s.slots, target);
            }
            if let Some(defend) = step.get("defend") {
                // The C# DefendTarget setter (Ship.cs:2373-2385): an identical
                // write is a no-op; a changed write forgets the accepted
                // attack, clears the repair pair and runs DronePlanChanged.
                let handle = if defend.is_null() {
                    None
                } else {
                    Some(defend.as_u64().unwrap())
                };
                let changed = s.support.defend != handle;
                if changed {
                    if handle.is_some() {
                        if s.slots.npc {
                            wingman::forget_accepted(&mut s.support, &mut s.slots);
                        }
                        s.support.repair = None;
                        s.support.repair_station = None;
                    }
                    s.support.defend = handle;
                    s.slots.plan_changed();
                }
            }
        }
        "defend" | "retreat" | "seed-job" => {
            defend_retreat::apply(root, step, tick, ships, order, warps, out);
        }
        "attack" => {
            let s = ship(id, ships);
            let target = reference(&step["target"]);
            wingman::set_attack_order(&mut s.support, &mut s.slots, target, &mut ());
        }
        "accepted" => {
            // SetCommand(c_cmdAccepted, target, cid) — the accepted slot write
            // the relaunch re-task reads (Ship.CommandSlots.cs).
            let s = ship(id, ships);
            let cid = step["cid"].as_i64().unwrap() as i16;
            let target = step.get("target").filter(|v| !v.is_null()).map(reference);
            s.slots
                .set(slots::ACCEPTED, Command { target, id: cid }, &mut ());
        }
        "mission" => {} // the per-mission resupply gate is a tape fact here
        "travel" => {
            let s = ship(id, ships);
            let own = s.own();
            let active = step.get("active").filter(|v| !v.is_null()).map(seen_fact);
            let accepted_ref = step.get("accepted").filter(|v| !v.is_null()).map(reference);
            let priority = step
                .get("priority")
                .filter(|v| !v.is_null())
                .map(|p| (p["handle"].as_u64().unwrap(), reference(&p["ref"])));
            let out_flags = wingman::travel_tick(
                &mut s.support,
                &mut s.slots,
                &mut s.behaviour,
                &mut (),
                &own,
                active.as_ref(),
                accepted_ref,
                step["reacquire"].as_bool().unwrap(),
                warps,
                priority,
                hex64(&step["now"]),
            );
            if let Some(chat) = out_flags.chat {
                emit_chat(out, tick, id, s.side, &chat);
            }
        }
        "repair-order" => {
            let s = ship(id, ships);
            let order_ref = if step.get("station").map(|v| v.is_null()).unwrap_or(true) {
                step.get("target")
                    .filter(|v| !v.is_null())
                    .map(|t| Order::Ship(reference(t)))
            } else {
                let station_id = step["station"].as_i64().unwrap() as i16;
                Some(Order::Station(Reference {
                    handle: station_id as u64,
                    kind: Type::Station,
                    wire_id: station_id,
                }))
            };
            repair::set_order(&mut s.support, &mut s.slots, order_ref, &mut ());
        }
        "repair-plot" => {
            let s = ship(id, ships);
            let weapon = step.get("weapon").filter(|v| !v.is_null()).map(|w| Weapon {
                power: bits(&w["power"]),
                speed: bits(&w["speed"]),
                lifespan: bits(&w["lifespan"]),
                ammo: w["ammo"].as_bool().unwrap(),
                speed_ammo: bits(&w["speed_ammo"]),
                absolute: w["absolute"].as_bool().unwrap(),
            });
            let target = step.get("target").filter(|v| !v.is_null()).map(|t| Target {
                station: t["station"].as_bool().unwrap(),
                dead: t["dead"].as_bool().unwrap(),
                docked: t["docked"].as_bool().unwrap(),
                sector: t
                    .get("sector")
                    .filter(|v| !v.is_null())
                    .map(|v| v.as_i64().unwrap() as i16),
                friendly: t["friendly"].as_bool().unwrap(),
                live: t["live"].as_bool().unwrap(),
                present: t["present"].as_bool().unwrap(),
                position: vec(&t["position"]),
                velocity: vec(&t["velocity"]),
                radius: bits(&t["radius"]),
                fraction: bits(&t["fraction"]),
            });
            let input = Input {
                controls: s.controls,
                state: s.state_m,
                dt: bits(&step["dt"]),
                dodged: step["dodged"].as_bool().unwrap(),
                mine_launcher: step["mine_launcher"].as_bool().unwrap(),
                mine_threat: step["mine_threat"].as_bool().unwrap(),
                dead: s.dead,
                own_docked: s.docked,
                parent: false,
            };
            let sector = step
                .get("own_sector")
                .filter(|v| !v.is_null())
                .map(|v| v.as_i64().unwrap() as i16)
                .or(s.sector);
            let mover = s.mover();
            let plot = repair::plot_repair(
                &mut s.support,
                &mut s.slots,
                &mut (),
                &mover,
                sector,
                s.behaviour,
                weapon,
                target,
                input,
            );
            s.controls = plot.controls;
            s.state_m = plot.state;
        }
        "resupply" => {
            let s = ship(id, ships);
            let f = &step["facts"];
            let facts = Facts {
                gate: f["gate"].as_bool().unwrap(),
                npc: f["npc"].as_bool().unwrap(),
                pilot: f["pilot"].as_u64().unwrap() as u8,
                dead: f["dead"].as_bool().unwrap(),
                docked: f["docked"].as_bool().unwrap(),
                parent: f["parent"].as_bool().unwrap(),
                land_on_carrier: f["land_on_carrier"].as_bool().unwrap(),
                own: f["own"].as_u64().unwrap(),
                position: vec(&f["position"]),
                stations: &f["stations"]
                    .as_array()
                    .unwrap()
                    .iter()
                    .map(|st| StationFact {
                        reference: Reference {
                            handle: st["id"].as_u64().unwrap(),
                            kind: Type::Station,
                            wire_id: st["id"].as_i64().unwrap() as i16,
                        },
                        friendly: st["friendly"].as_bool().unwrap(),
                        reload: st["reload"].as_bool().unwrap(),
                        position: vec(&st["position"]),
                    })
                    .collect::<Vec<_>>(),
                carriers: &f["carriers"]
                    .as_array()
                    .unwrap()
                    .iter()
                    .map(|c| CarrierFact {
                        handle: c["handle"].as_u64().unwrap(),
                        same_side: c["same_side"].as_bool().unwrap(),
                        dead: c["dead"].as_bool().unwrap(),
                        carrier: c["carrier"].as_bool().unwrap(),
                        position: vec(&c["position"]),
                    })
                    .collect::<Vec<_>>(),
                fallback: f
                    .get("fallback")
                    .filter(|v| !v.is_null())
                    .map(|v| Reference {
                        handle: v["id"].as_u64().unwrap(),
                        kind: Type::Station,
                        wire_id: v["id"].as_i64().unwrap() as i16,
                    }),
            };
            let started = resupply::try_start(&mut s.support, &mut s.slots, facts, &mut ());
            if !matches!(started, Started::None) {
                emit_chat(out, tick, id, s.side, &resupply::resupply_chat());
            }
        }
        "preplot" => {
            let s = ship(id, ships);
            // PreplotMoveCore's drone-clock init (Ship.TickOrder.cs:36-40).
            if !s.drone_clock {
                s.drone_clock = true;
                s.slots.time_ran_away = s.last_update;
            }
            let carrier = step
                .get("carrier")
                .filter(|v| !v.is_null())
                .map(|c| CarrierHealth {
                    dead: c["dead"].as_bool().unwrap(),
                    gone: c["gone"].as_bool().unwrap(),
                    side_changed: c["side_changed"].as_bool().unwrap(),
                });
            resupply::preplot_clear(
                &mut s.support,
                &mut s.slots,
                s.ammo as f32,
                step["parent"].as_bool().unwrap(),
                step["building"].as_bool().unwrap(),
                carrier,
                &mut (),
            );
        }
        "credit" => {
            let target = step["target"].as_i64().unwrap() as i16;
            let launcher = step["launcher"].as_i64().unwrap() as i16;
            let restored = bits(&step["restored"]);
            let threat = step["threat"].as_bool().unwrap();
            let credit = credits.entry(launcher).or_default();
            credit.award(restored, threat);
            out.push_str(&format!(
                "{tick}|credit|{target}|{}|{}\n",
                f32_bits(bits(&step["restored"])),
                f32_bits(credit.total)
            ));
        }
        "retask" => {
            let s = ship(step["lander"].as_i64().unwrap() as i16, ships);
            let carrier = reference(&step["carrier_ref"]);
            let accepted = step.get("accepted").filter(|v| !v.is_null()).map(reference);
            let retask = carrier::relaunch_retask(
                &mut s.support,
                &mut s.slots,
                carrier,
                accepted,
                step["accepted_id"].as_i64().unwrap() as i16,
                step["pilot"].as_u64().unwrap() as u8,
                step["autopilot"].as_bool().unwrap(),
                &mut (),
            );
            let _ = retask;
        }
        "combat" => {
            // The switch-branch cue: C# runs the real PlotWingmanCombat; the
            // Rust side re-states the plan-attack switch and the cue.
            let s = ship(id, ships);
            let reference = reference(&step["priority"]);
            wingman::plan_attack(&mut s.support, &mut s.slots, Some(reference));
            emit_chat(
                out,
                tick,
                id,
                s.side,
                &wingman::switching_chat(reference.handle),
            );
        }
        "cue" => {
            let sound = step["sound"].as_i64().unwrap() as i16;
            out.push_str(&format!(
                "{tick}|cue|{sound}|{}\n",
                chatter::resolve(sound).unwrap_or("none")
            ));
        }
        "canland" => {
            let lander = hex_u16(step["lander"].as_str().unwrap(), 494);
            let carrier = hex_u16(step["carrier"].as_str().unwrap(), 494);
            out.push_str(&format!(
                "{tick}|canland|{}\n",
                i16::from(carrier::can_land_on(lander, carrier))
            ));
        }
        other => panic!("unsupported mode {other}"),
    }
    let _ = order;
}

fn emit_chat(out: &mut String, tick: usize, id: i16, side: Option<i16>, chat: &chatter::Chat) {
    out.push_str(&format!(
        "{tick}|chat|{id}|{}|{}|{}\n",
        side.unwrap_or(-1),
        chat.sound,
        chat.line.text(chat.target)
    ));
}
