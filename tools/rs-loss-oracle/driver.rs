//! Proof-only script/canonical IO for the RS-H51 combat-aftermath oracle,
//! shared by the offline Rust driver. Mirrors Program.cs field for field: the
//! same world assembly, the same handler call order through `rules::loss`, and
//! the same raw-row dump (no tolerance anywhere).
#![allow(dead_code)]
use allegiance_server::rules::loss::{
    self, DamageResult, Launcher, Loss, LossConfig, PeerFact, ShipFact, SideFact, StationFact,
};
use serde_json::Value;
use std::fmt::Write as _;

fn f32_bits(v: &Value) -> f32 {
    f32::from_bits(u32::from_str_radix(v.as_str().unwrap(), 16).unwrap())
}

fn f32_hex(f: f32) -> String {
    format!("{:08x}", f.to_bits())
}

fn f64_bits(v: &Value) -> f64 {
    f64::from_bits(u64::from_str_radix(v.as_str().unwrap(), 16).unwrap())
}

fn vec3(v: &Value) -> (f32, f32, f32) {
    (
        v[0].as_f64().unwrap() as f32,
        v[1].as_f64().unwrap() as f32,
        v[2].as_f64().unwrap() as f32,
    )
}

/// Run one frozen script; returns the canonical trace.
pub fn run(script: &Value) -> String {
    let mut engine = build(script);
    // RS-H51 performance note (item 5): with RS_LOSS_BENCH=1, time the
    // aftermath step loop (the real handler calls + trace serialization, world
    // build excluded) and the heap it touches, to stderr. The trace buffer is
    // pre-reserved so its (amortized) growth does not pollute the delta — the
    // receipt isolates the handler path. The golden trace is untouched.
    let bench = std::env::var("RS_LOSS_BENCH")
        .map(|v| v == "1")
        .unwrap_or(false);
    let mut out = if bench {
        String::with_capacity(64 << 20)
    } else {
        String::new()
    };
    if bench {
        // The trace dump is a proof artifact (it formats rows), not the loss
        // path: a fresh engine runs the same step sequence with the dump off,
        // so the counters isolate the handler calls (assembly is outside the
        // counted window, exactly like the RS-H51 receipt).
        let mut handlers = build(script);
        let (a0, b0) = crate::alloc_counts();
        let t0 = std::time::Instant::now();
        for step in script["steps"].as_array().unwrap() {
            let _ = apply(&mut handlers, step);
            handlers.clear_messages();
        }
        let (a1, b1) = crate::alloc_counts();
        eprintln!(
            "BENCH steps={} elapsed_ns={} alloc_count={} alloc_bytes={}",
            script["steps"].as_array().unwrap().len(),
            t0.elapsed().as_nanos(),
            a1.saturating_sub(a0),
            b1.saturating_sub(b0)
        );
    }
    run_steps(&mut engine, script, &mut out);
    out
}

fn run_steps(engine: &mut Loss, script: &Value, out: &mut String) {
    for (k, step) in script["steps"].as_array().unwrap().iter().enumerate() {
        let mode = step["mode"].as_str().unwrap();
        let outcome = apply(engine, step);
        dump(out, k, mode, outcome, engine);
    }
}

/// Assemble the engine from the frozen script facts.
pub fn build(script: &Value) -> Loss {
    let facts = &script["facts"];
    let mut cfg = LossConfig::empty();

    for (k, s) in facts["sides"].as_array().unwrap().iter().enumerate() {
        let mut name = [0u8; 32];
        let bytes = s["name"].as_str().unwrap().as_bytes();
        name[..bytes.len()].copy_from_slice(bytes);
        cfg.sides[k] = SideFact {
            id: s["id"].as_i64().unwrap() as i16,
            name,
            name_len: bytes.len() as u8,
            lifepod_hull: s["lifepodHull"].as_i64().unwrap() as i16,
            ga_ship_max_armor: f32_bits(&s["gaShipMaxArmor"]),
            ga_station_max_armor: f32_bits(&s["gaStationMaxArmor"]),
            ga_station_max_shield: f32_bits(&s["gaStationMaxShield"]),
            ga_station_shield_regen: f32_bits(&s["gaStationShieldRegen"]),
        };
        cfg.side_count = k + 1;
    }

    for (k, h) in facts["hulls"].as_array().unwrap().iter().enumerate() {
        cfg.hulls[k] = loss::HullFact {
            id: h["id"].as_i64().unwrap() as i16,
            lifepod: h["lifepod"].as_bool().unwrap(),
            fighter: h["fighter"].as_bool().unwrap(),
            carrier: h["carrier"].as_bool().unwrap(),
            miner: h["miner"].as_bool().unwrap(),
            builder: h["builder"].as_bool().unwrap(),
            length: f32_bits(&h["length"]),
            defense_type: h["defenseType"].as_i64().unwrap() as u8,
            hit_points: f32_bits(&h["hitPoints"]),
        };
        cfg.hull_count = k + 1;
    }

    let mut station_slot = 0usize;
    // The stations: the frozen world, with the synthetic extras inserted
    // right after their template station so the engine's mission order
    // matches the C# runtime-list order (AttachStation appends to the
    // template's sector).
    let stations = facts["stations"].as_array().unwrap();
    let extras = script["extraStations"]
        .as_array()
        .cloned()
        .unwrap_or_default();
    let mut ordered: Vec<&Value> = Vec::new();
    for st in stations {
        ordered.push(st);
        for e in extras.iter().filter(|e| {
            e["template"].as_i64().unwrap() as i16 == st["stationId"].as_i64().unwrap() as i16
        }) {
            ordered.push(e);
        }
    }
    for st in ordered.into_iter() {
        let (id, side, cluster, name, x, y, z, caps_src): (
            i16,
            i16,
            i16,
            &str,
            f32,
            f32,
            f32,
            &Value,
        ) = if let Some(template_id) = st.get("template").and_then(Value::as_i64) {
            let template = stations
                .iter()
                .find(|t| t["stationId"].as_i64().unwrap() as i16 == template_id as i16)
                .unwrap();
            (
                st["stationId"].as_i64().unwrap() as i16,
                st["side"].as_i64().unwrap() as i16,
                st["cluster"].as_i64().unwrap() as i16,
                st["name"].as_str().unwrap(),
                st["x"].as_f64().unwrap() as f32,
                st["y"].as_f64().unwrap() as f32,
                st["z"].as_f64().unwrap() as f32,
                template,
            )
        } else {
            let pos = st["pos"].as_array().unwrap();
            (
                st["stationId"].as_i64().unwrap() as i16,
                st["side"].as_i64().unwrap() as i16,
                st["cluster"].as_i64().unwrap() as i16,
                st["name"].as_str().unwrap(),
                f32_bits(&pos[0]),
                f32_bits(&pos[1]),
                f32_bits(&pos[2]),
                st,
            )
        };
        cfg.stations[station_slot] = StationFact {
            id,
            side,
            type_id: caps_src["typeId"].as_i64().unwrap() as i16,
            cluster,
            name: name_bytes(name),
            name_len: name.len() as u8,
            x,
            y,
            z,
            restart: caps_src["restart"].as_bool().unwrap(),
            rescue: caps_src["rescue"].as_bool().unwrap(),
            flag: caps_src["flag"].as_bool().unwrap(),
            pedestal: caps_src["pedestal"].as_bool().unwrap(),
            type_max_armor: f32_bits(&caps_src["typeMaxArmor"]),
            type_max_shield: f32_bits(&caps_src["typeMaxShield"]),
            type_shield_regen: f32_bits(&caps_src["typeShieldRegen"]),
            defense_armor: caps_src["defenseArmor"].as_i64().unwrap() as u8,
            defense_shield: caps_src["defenseShield"].as_i64().unwrap() as u8,
            has_shield: f32_bits(&caps_src["typeMaxShield"]) != 0.0,
            armor0: if st.get("template").is_some() {
                1.0
            } else {
                f32_bits(&st["armor0"])
            },
            shield0: if st.get("template").is_some() {
                1.0
            } else {
                f32_bits(&st["shield0"])
            },
            // The AttachStation injection leaves Station.Mission null.
            has_mission: st.get("template").is_none(),
        };
        station_slot += 1;
        cfg.station_count = station_slot;
    }

    let first_sector = facts["firstSector"].as_i64().unwrap() as i16;
    for (k, p) in script["players"].as_array().unwrap().iter().enumerate() {
        let mut f = ship_fact(p);
        // A scripted ship may name its own cluster (the scale fixtures spread
        // ships over the map's sectors so the sector-order walks are covered).
        f.sector = p
            .get("sector")
            .and_then(Value::as_i64)
            .map(|id| id as i16)
            .unwrap_or(first_sector);
        f.owner = k as i16;
        cfg.ships[k] = f;
        cfg.ship_count = k + 1;
    }
    for n in script["npcs"].as_array().unwrap().iter() {
        let mut f = ship_fact(n);
        f.sector = n
            .get("sector")
            .and_then(Value::as_i64)
            .map(|id| id as i16)
            .unwrap_or(first_sector);
        cfg.ships[cfg.ship_count] = f;
        cfg.ship_count += 1;
    }
    for b in script["boardings"].as_array().cloned().unwrap_or_default() {
        let child = b["child"].as_i64().unwrap() as i16;
        let parent = b["parent"].as_i64().unwrap() as i16;
        if let Some(k) = (0..cfg.ship_count).find(|k| cfg.ships[*k].id == child) {
            cfg.ships[k].child = true;
            cfg.ships[k].parent = parent;
        }
    }
    for (k, p) in script["players"].as_array().unwrap().iter().enumerate() {
        cfg.peers[k] = PeerFact {
            conn: p["conn"].as_u64().unwrap() as u32,
            // The ship SLOT index (the C# _peerShips maps to the Ship model;
            // the engine indexes its fixed arrays by slot).
            ship: k as i16,
            side: p["side"].as_i64().unwrap() as i16,
            cookie: 0,
            deaths: 0,
        };
        cfg.peer_count = k + 1;
    }

    for (k, c) in facts["damageConstants"]
        .as_array()
        .unwrap()
        .iter()
        .enumerate()
    {
        cfg.damage_constants[k] = u32::from_str_radix(c.as_str().unwrap(), 16).unwrap();
    }
    for (k, sec) in facts["sectors"].as_array().unwrap().iter().enumerate() {
        cfg.sectors[k] = sec.as_i64().unwrap() as i16;
        cfg.sector_count = k + 1;
    }
    cfg.ammo_pack = facts["ammoPack"].as_bool().unwrap();
    cfg.fuel_pack = facts["fuelPack"].as_bool().unwrap();
    cfg.lives = facts["lives"].as_i64().unwrap() as i16;
    cfg.mission_seed = facts["missionSeed"].as_i64().unwrap() as i32;
    cfg.server_seed = facts["serverSeed"].as_i64().unwrap() as i32;
    cfg.rating_add = f32_bits(&facts["ratingAdd"]);
    cfg.rating_divide = f32_bits(&facts["ratingDivide"]);
    for k in 0..cfg.peer_count {
        cfg.combat_ratings[k] = 0;
    }

    Loss::new(cfg)
}

fn name_bytes(s: &str) -> [u8; 32] {
    let mut n = [0u8; 32];
    n[..s.len()].copy_from_slice(s.as_bytes());
    n
}

fn ship_fact(p: &Value) -> ShipFact {
    // Every mounted part the script names: the mission-sized storage has no
    // fixed per-ship capacity (the wire's `nParts` byte is the only cap).
    let mut parts = Vec::new();
    for part in p["parts"].as_array().unwrap() {
        parts.push((
            part["part"].as_i64().unwrap() as i16,
            part["amount"].as_i64().unwrap() as i16,
        ));
    }
    ShipFact {
        id: p["shipId"].as_i64().unwrap() as i16,
        side: p["side"].as_i64().unwrap() as i16,
        hull: p["hull"].as_i64().unwrap() as i16,
        sector: 0, // patched below from facts.firstSector
        station: p
            .get("dockStation")
            .map(|d| d.as_i64().unwrap() as i16)
            .unwrap_or(loss::NA),
        x: p["x"].as_f64().unwrap() as f32,
        y: p["y"].as_f64().unwrap() as f32,
        z: p["z"].as_f64().unwrap() as f32,
        vx: p["vx"].as_f64().unwrap() as f32,
        vy: p["vy"].as_f64().unwrap() as f32,
        vz: p["vz"].as_f64().unwrap() as f32,
        owner: loss::NA,
        parts,
        ammo: p
            .get("ammo")
            .map(|a| a.as_i64().unwrap() as i16)
            .unwrap_or(0),
        fuel: p
            .get("fuel")
            .map(|a| a.as_f64().unwrap() as f32)
            .unwrap_or(0.0),
        child: false,
        parent: loss::NA,
        // Every taped ship is a defaulted `PilotTypePlayer` creation
        // (Ship.cs:1568) — the C# cascade's NPC-pilot test never fires here.
        pilot_npc: false,
    }
}

fn apply(engine: &mut Loss, step: &Value) -> &'static str {
    let mode = step["mode"].as_str().unwrap();
    match mode {
        "damage" => {
            let victim = engine
                .ship_index(step["ship"].as_i64().unwrap() as i16)
                .unwrap();
            let launcher = match step.get("by").and_then(Value::as_i64) {
                Some(id) if id >= 0 => Launcher::Ship(engine.ship_index(id as i16).unwrap()),
                _ => Launcher::None,
            };
            let result = engine.receive_damage(
                victim,
                launcher,
                step["type"].as_i64().unwrap() as u8,
                step["amount"].as_f64().unwrap() as f32,
                vec3(&step["p1"]),
                vec3(&step["p2"]),
            );
            match result {
                DamageResult::NoDamage => "nodamage",
                DamageResult::ShieldDamage => "shielddamage",
                DamageResult::HullDamage => "hulldamage",
                DamageResult::Killed => "killed",
            }
        }
        "destroy" => {
            let station = engine
                .station_index(step["station"].as_i64().unwrap() as i16)
                .unwrap();
            let launcher = match step.get("by").and_then(Value::as_i64) {
                Some(id) if id >= 0 => Launcher::Ship(engine.ship_index(id as i16).unwrap()),
                _ => Launcher::None,
            };
            let result = engine.station_receive_damage(
                station,
                launcher,
                step["type"].as_i64().unwrap() as u8,
                step["amount"].as_f64().unwrap() as f32,
            );
            match result {
                DamageResult::NoDamage => "nodamage",
                DamageResult::ShieldDamage => "shielddamage",
                DamageResult::HullDamage => "hulldamage",
                DamageResult::Killed => "killed",
            }
        }
        "bothdestroy" => {
            apply(engine, &step["a"]);
            apply(engine, &step["b"]);
            "both"
        }
        "capture" => {
            let station = engine
                .station_index(step["station"].as_i64().unwrap() as i16)
                .unwrap();
            let captor = engine
                .ship_index(step["by"].as_i64().unwrap() as i16)
                .unwrap();
            engine.capture_station(station, captor);
            "captured"
        }
        "rescue" => {
            let pod = engine
                .ship_index(step["pod"].as_i64().unwrap() as i16)
                .unwrap();
            let rescuer = engine
                .ship_index(step["by"].as_i64().unwrap() as i16)
                .unwrap();
            engine.perform_rescue(pod, rescuer);
            "ok"
        }
        "rescuestation" => {
            let pod = engine
                .ship_index(step["pod"].as_i64().unwrap() as i16)
                .unwrap();
            engine.perform_station_rescue(pod);
            "ok"
        }
        "depart" => {
            let side = engine
                .side_index(step["side"].as_i64().unwrap() as i16)
                .unwrap();
            engine.depart_side(side);
            "ok"
        }
        "tick" => "tick",
        // The unlist harness control (rotation suppression) has no engine
        // state — the engine models no mission rotation at all.
        "unlist" => "ok",
        "lives" => {
            engine.set_lives(step["lives"].as_i64().unwrap() as i16);
            "ok"
        }
        "deathset" => {
            engine.set_deaths(
                step["player"].as_i64().unwrap() as usize,
                step["deaths"].as_i64().unwrap() as i32,
            );
            "ok"
        }
        other => panic!("unknown mode {other}"),
    }
}

fn dump(out: &mut String, k: usize, mode: &str, outcome: &str, engine: &mut Loss) {
    let _ = writeln!(out, "step|{k}|cmd|{mode}|{outcome}");
    for m in engine.messages().iter().flatten() {
        let _ = write!(out, "step|{k}|msg|{}|", m.conn);
        for b in &m.bytes[..m.len] {
            let _ = write!(out, "{b:02x}");
        }
        out.push('\n');
    }
    engine.clear_messages();
    for (i, peer) in engine.cfg.peers[..engine.cfg.peer_count].iter().enumerate() {
        let s = &engine.scores[i];
        let _ = writeln!(
            out,
            "step|{k}|score|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}|{}",
            peer.conn,
            s.kills,
            s.deaths,
            s.ejections,
            s.rescues,
            s.assists,
            f32_hex(s.player_kills),
            f32_hex(s.miner_kills),
            f32_hex(s.builder_kills),
            f32_hex(s.layer_kills),
            f32_hex(s.carrier_kills),
            f32_hex(s.base_kills),
            f32_hex(s.base_captures),
            f32_hex(s.combat_rating),
        );
    }
    for si in 0..engine.cfg.side_count {
        let id = engine.cfg.sides[si].id;
        let c = &engine.sides[si];
        let _ = writeln!(
            out,
            "step|{k}|side|{id}|{}|{}|{}|{}|{}|{}",
            c.kills,
            c.deaths,
            c.ejections,
            c.base_kills,
            c.base_captures,
            u8::from(c.active),
        );
    }
    for ship in 0..engine.cfg.ship_count {
        let s = &engine.ships[ship];
        let state = if s.dead {
            "dead"
        } else if s.station != loss::NA {
            "docked"
        } else if engine.cfg.hull(s.hull).is_some_and(|h| h.lifepod) {
            "ejected"
        } else {
            "flying"
        };
        let _ = writeln!(
            out,
            "step|{k}|ship|{}|{}|{}|{}|{}|{}|{}",
            s.id,
            s.hull,
            s.side,
            s.sector,
            s.station,
            state,
            f32_hex(s.fraction),
        );
    }
    for st in 0..engine.cfg.station_count {
        let s = &engine.stations[st];
        let _ = writeln!(
            out,
            "step|{k}|station|{}|{}|{}|{}|{}|{}",
            engine.cfg.stations[st].id,
            s.side,
            s.type_id,
            u8::from(s.alive),
            f32_hex(s.armor),
            f32_hex(s.shield),
        );
    }
    let _ = writeln!(
        out,
        "step|{k}|draws|{}|{}|{}",
        engine.mission_draws, engine.server_draws, engine.server_double_draws
    );
    let facts_rows = engine.side_out_facts();
    for (si, fact) in facts_rows.iter().enumerate().take(engine.cfg.side_count) {
        let _ = writeln!(
            out,
            "step|{k}|sideout|{}|{}|{}",
            engine.cfg.sides[si].id,
            u8::from(fact.active),
            u8::from(fact.has_restart_base),
        );
    }
}
