//! RS-H69N extension of the existing pristine-C# support-job differential.
use super::*;
use allegiance_server::{
    sim::{
        jobs_econ::{Job, LayGoal},
        jobs_support::{defend, retreat},
    },
    visibility::math::SightBody,
};

pub(super) struct Extra {
    pub retreat: retreat::State,
    pub job: Job,
    primary: Option<f32>,
    shield: Option<f32>,
    parent: bool,
    building: bool,
    flag: bool,
    name: String,
}
impl Extra {
    pub fn new(row: &Value, root: &Value) -> Self {
        let mut primary = None;
        let mut shield = None;
        for p in row["parts"].as_array().unwrap() {
            if p["mount"].as_u64() != Some(0) {
                continue;
            }
            let part = p["part"].as_str().unwrap();
            match hex_u16(part, 376) {
                1 => {
                    let projectile = hex_u16(part, 414);
                    primary = root["projectiles"]
                        .as_array()
                        .unwrap()
                        .iter()
                        .find(|r| hex_u16(r.as_str().unwrap(), 72) == projectile)
                        .map(|r| hex_f32(r.as_str().unwrap(), 52));
                }
                4 => shield = Some(0.0),
                _ => {}
            }
        }
        Self {
            retreat: retreat::State::default(),
            job: Job::new(row["id"].as_u64().unwrap()),
            primary,
            shield,
            parent: false,
            building: false,
            flag: !row["flag"].is_null(),
            name: row["name"].as_str().unwrap_or("").into(),
        }
    }
}
pub(super) fn set(s: &mut ShipState, c: &Value) {
    if let Some(v) = c.get("missileLock") {
        s.slots.missile_lock = bits(v);
    }
    if let Some(v) = c.get("shield") {
        s.extra.shield = s.extra.shield.map(|_| bits(v));
    }
    if let Some(v) = c.get("building") {
        s.extra.building = v.as_bool().unwrap();
    }
    if let Some(v) = c.get("parent") {
        s.extra.parent = !v.is_null();
    }
    if let Some(v) = c.get("flag") {
        s.extra.flag = !v.is_null();
    }
    if let Some(v) = c.get("pilot") {
        s.slots.pilot = v.as_u64().unwrap() as u8;
    }
}
fn handle(v: &Value) -> Option<u64> {
    v.as_u64()
}
fn goal(root: &Value, id: Option<u64>) -> Option<retreat::Goal> {
    root["orderRocks"]
        .as_array()?
        .iter()
        .find(|r| r["id"].as_u64() == id)
        .map(|r| retreat::Goal {
            sector: r["sector"].as_i64().unwrap() as i16,
            position: vec(&r["position"]),
        })
}
fn station_goal(root: &Value, id: u64) -> Option<retreat::Goal> {
    root["stations"]
        .as_array()?
        .iter()
        .find(|r| r["id"].as_u64() == Some(id))
        .map(|r| retreat::Goal {
            sector: r["sector"].as_i64().unwrap() as i16,
            position: vec(&r["position"]),
        })
}
fn friendly(a: Option<i16>, b: Option<i16>, root: &Value) -> bool {
    a.is_some() && b.is_some() && (a == b || root["allied"].as_bool().unwrap_or(false))
}
fn live(s: &ShipState) -> bool {
    !s.dead && !s.docked && !s.extra.parent
}
fn seen(id: i16, s: &ShipState, own: &Own) -> Seen {
    Seen {
        handle: id as u64,
        kind: Kind::Ship,
        present: s.sector == own.sector && !s.docked,
        side: s.side,
        side_known: false,
        flag: s.extra.flag,
        signature: hex_f32(&s.hull, 368),
        signature_scale: 1.0,
        radius: s.radius,
        position: s.position,
        sector: s.sector,
        dead: s.dead,
        docked: s.docked,
        damageable: true,
    }
}
#[allow(clippy::too_many_arguments)]
pub(super) fn apply(
    root: &Value,
    c: &Value,
    tick: usize,
    ships: &mut HashMap<i16, ShipState>,
    order: &[i16],
    warps: &[Warp],
    out: &mut String,
) {
    let id = c["id"].as_i64().unwrap() as i16;
    let mode = c["mode"].as_str().unwrap();
    if mode == "seed-job" {
        let s = ship(id, ships);
        if let Some(v) = c.get("attackTarget") {
            s.support.attack = handle(v);
        }
        if let Some(v) = c.get("commandTarget") {
            s.support.command_target = handle(v);
        }
        if let Some(v) = c.get("planStation") {
            s.slots.commands[slots::PLAN].target = handle(v).map(|id| Reference {
                handle: id,
                kind: Type::Station,
                wire_id: id as i16,
            });
        }
        if let Some(v) = c.get("acceptedStation") {
            s.extra.job.accepted = handle(v);
        }
        if let Some(v) = c.get("acceptedCid") {
            s.extra.job.accepted_command = v.as_i64().unwrap() as i16;
        }
        if let Some(v) = c.get("planCid") {
            s.slots.commands[slots::PLAN].id = v.as_i64().unwrap() as i16;
        }
        for (key, dest) in [
            ("mine", &mut s.extra.job.mining_target),
            ("mining", &mut s.extra.job.mining),
            ("build", &mut s.extra.job.builder_target),
            ("layer", &mut s.extra.job.layer_target),
        ] {
            if let Some(v) = c.get(key) {
                *dest = handle(v);
            }
        }
        if let Some(v) = c.get("isMining") {
            s.extra.job.is_mining = v.as_bool().unwrap();
        }
        if let Some(v) = c.get("lay") {
            s.extra.job.lay = (!v.is_null()).then(|| LayGoal {
                sector: v["sector"].as_i64().unwrap() as i16,
                position: vec(&v["position"]),
                reach: bits(&v["reach"]),
            });
        }
        return;
    }
    let own = ships[&id].own();
    if mode == "defend" {
        let charge = ships[&id].support.defend.map(|h| {
            let charge = &ships[&(h as i16)];
            defend::Charge {
                handle: h,
                sector: charge.sector,
                position: charge.position,
            }
        });
        let current = ships[&id].support.attack.map(|h| {
            let target = &ships[&(h as i16)];
            (seen(h as i16, target, &own), target.velocity)
        });
        let candidates: Vec<_> = order
            .iter()
            .filter(|&&other| other != id)
            .filter_map(|other| {
                let t = &ships[other];
                (t.sector == own.sector && live(t)).then(|| defend::Candidate {
                    seen: seen(*other, t, &own),
                    pilot: t.slots.pilot,
                    friendly: friendly(own.side, t.side, root),
                })
            })
            .collect();
        let rocks: Vec<_> = root["orderRocks"]
            .as_array()
            .unwrap()
            .iter()
            .filter(|r| r["sector"].as_i64().map(|v| v as i16) == own.sector)
            .map(|r| SightBody::new(vec(&r["position"]), r["radius"].as_f64().unwrap() as f32))
            .collect();
        let s = ship(id, ships);
        let chat = defend::tick(
            &mut s.support,
            &mut s.slots,
            &own,
            charge,
            current.as_ref().map(|(t, v)| (t, *v)),
            s.extra.primary.is_some_and(|p| p > 0.0),
            &candidates,
            &rocks,
        );
        if let Some(chat) = chat {
            let (threat, charge) = match chat {
                defend::Chat::Acquire { threat, charge, .. }
                | defend::Chat::Switch { threat, charge, .. } => (Some(threat), charge),
                defend::Chat::Return { charge } => (None, charge),
            };
            let threat_name = threat
                .map(|t| ships[&(t as i16)].extra.name.as_str())
                .unwrap_or("");
            let charge_name = &ships[&(charge as i16)].extra.name;
            out.push_str(&format!(
                "{tick}|chat|{id}|{}|{}|{}\n",
                own.side.unwrap_or(-1),
                chat.sound(),
                chat.text(threat_name, charge_name)
            ));
        }
        return;
    }
    let mut destinations = Vec::new();
    for st in root["stations"].as_array().unwrap() {
        destinations.push(retreat::Destination {
            reference: Reference {
                handle: st["id"].as_u64().unwrap(),
                kind: Type::Station,
                wire_id: st["id"].as_i64().unwrap() as i16,
            },
            goal: retreat::Goal {
                sector: st["sector"].as_i64().unwrap() as i16,
                position: vec(&st["position"]),
            },
            friendly: friendly(own.side, st["side"].as_i64().map(|v| v as i16), root),
            repair: hex_u16(st["type"].as_str().unwrap(), 452) & 0x40 != 0,
        });
    }
    for other in order.iter().filter(|&&other| other != id) {
        let t = &ships[other];
        if !live(t) {
            continue;
        }
        if let Some(sector) = t.sector {
            destinations.push(retreat::Destination {
                reference: Reference {
                    handle: *other as u64,
                    kind: Type::Ship,
                    wire_id: *other,
                },
                goal: retreat::Goal {
                    sector,
                    position: t.position,
                },
                friendly: friendly(own.side, t.side, root),
                repair: hex_u16(&t.hull, 494) & 0x40 != 0,
            });
        }
    }
    let s = &ships[&id];
    let destination = retreat::destination(
        own.sector,
        own.position,
        hex_u16(&s.hull, 494) & 0x10 != 0,
        &destinations,
        warps,
        &mut Vec::new(),
    );
    let local_repair = destinations
        .iter()
        .filter(|d| {
            d.reference.kind == Type::Station
                && d.friendly
                && d.repair
                && Some(d.goal.sector) == own.sector
        })
        .min_by(|a, b| {
            (a.goal.position - own.position)
                .length_squared()
                .total_cmp(&(b.goal.position - own.position).length_squared())
        })
        .map(|d| d.goal.position);
    let previous = s.extra.retreat.previous;
    let build = goal(
        root,
        s.extra
            .job
            .builder_target
            .or(previous.and_then(|p| p.build)),
    )
    .or_else(|| {
        s.extra
            .job
            .lay
            .or(previous.and_then(|p| p.lay))
            .map(|l| retreat::Goal {
                sector: l.sector,
                position: l.position,
            })
    });
    let old_miner_sector = previous.and_then(|p| {
        goal(root, p.mine)
            .map(|g| g.sector)
            .or_else(|| {
                p.plan
                    .target
                    .and_then(|st| station_goal(root, st.handle))
                    .map(|g| g.sector)
            })
            .or_else(|| p.goto.map(|g| g.cluster))
    });
    let f = retreat::Facts {
        parent: s.extra.parent,
        building: s.extra.building,
        docked: s.docked,
        dead: s.dead,
        ripcording: false,
        sector: own.sector,
        position: own.position,
        behaviour: s.behaviour,
        nanite_primary: s.extra.primary.is_some_and(|p| p < 0.0),
        accepted_station: s.extra.job.accepted.is_some()
            || s.slots.commands[slots::ACCEPTED]
                .target
                .is_some_and(|r| r.kind == Type::Station),
        shield: s.extra.shield,
        build,
        local_repair,
        destination,
        old_miner_sector,
    };
    let s = ship(id, ships);
    let result = retreat::tick(
        &mut s.extra.retreat,
        &mut s.support,
        &mut s.slots,
        &mut s.extra.job,
        f,
        hex64(&c["now"]),
        &mut (),
    );
    if let Some(chat) = result.chat {
        out.push_str(&format!(
            "{tick}|chat|{id}|{}|{}|{}\n",
            own.side.unwrap_or(-1),
            chat.sound(),
            chat.text()
        ));
    }
}
fn goto_text(g: Option<Goto>) -> String {
    g.map(|g| {
        format!(
            "{}@{}@{},{},{}",
            goto_kind(g.kind),
            g.cluster,
            f32_bits(g.position.0[0]),
            f32_bits(g.position.0[1]),
            f32_bits(g.position.0[2])
        )
    })
    .unwrap_or_else(|| "none".into())
}
fn lay_text(l: Option<LayGoal>) -> String {
    l.map(|l| {
        format!(
            "{}@{},{},{}@{}",
            l.sector,
            f32_bits(l.position.0[0]),
            f32_bits(l.position.0[1]),
            f32_bits(l.position.0[2]),
            f32_bits(l.reach)
        )
    })
    .unwrap_or_else(|| "none".into())
}
pub(super) fn dump(s: &ShipState, id: i16, tick: usize, out: &mut String) {
    let j = &s.extra.job;
    let state = &s.extra.retreat;
    let mut fields = vec![
        opt(s.slots.commands[slots::PLAN].target.map(|r| r.handle)),
        opt(j.mining_target),
        opt(j.mining),
        i16::from(j.is_mining).to_string(),
        opt(j.departing),
        opt(j.builder_target),
        opt(j.layer_target),
        lay_text(j.lay),
        opt(state.repair_ship),
        f32_bits(state.interval),
        i16::from(state.previous.is_some()).to_string(),
    ];
    if let Some(p) = state.previous {
        fields.extend([
            opt(p.plan.target.map(|r| r.handle)),
            p.plan.id.to_string(),
            opt(p.mine),
            opt(p.build),
            opt(p.layer),
            goto_text(p.goto),
            lay_text(p.lay),
            opt(p.attack),
            opt(p.defend),
            opt(p.pickup),
        ]);
    } else {
        fields.extend(vec!["none".to_string(); 10]);
    }
    fields.extend([
        opt(j.accepted),
        j.accepted_command.to_string(),
        f32_bits(s.slots.missile_lock),
    ]);
    out.push_str(&format!("{tick}|jobs|{id}|{}\n", fields.join("|")));
}
