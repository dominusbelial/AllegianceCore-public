//! Proof-only script/canonical IO for the RS-H49 production oracle, shared by
//! the offline Rust driver. Mirrors Program.cs field for field: the same world
//! assembly, the same handler call order through `rules::production`, and the
//! same raw-row dump (no tolerance anywhere).
#![allow(dead_code)]
use allegiance_server::rules::production::{self, Production, ProductionConfig, Slot};
use serde_json::Value;
use std::fmt::Write as _;

fn hex_decode(hex: &str) -> [u8; production::TECH_BYTES] {
    let mut out = [0u8; production::TECH_BYTES];
    for (i, chunk) in hex.as_bytes().chunks(2).enumerate() {
        let s = std::str::from_utf8(chunk).unwrap();
        out[i] = u8::from_str_radix(s, 16).unwrap();
    }
    out
}

fn hex32(f: f32) -> String {
    format!("{:08x}", f.to_bits())
}

fn f32_bits(v: &Value) -> f32 {
    f32::from_bits(u32::from_str_radix(v.as_str().unwrap(), 16).unwrap())
}

fn f64_bits(v: &Value) -> f64 {
    f64::from_bits(u64::from_str_radix(v.as_str().unwrap(), 16).unwrap())
}

/// Run one frozen script; returns the canonical trace.
pub fn run(script: &Value) -> String {
    let mut engine = build(script);
    let tracked: std::collections::HashSet<(i16, i16)> = script["trackedBuckets"]
        .as_array()
        .unwrap()
        .iter()
        .map(|t| (t[0].as_i64().unwrap() as i16, t[1].as_i64().unwrap() as i16))
        .collect();
    let mut out = String::new();
    let mut spawns_printed = 0usize;
    for (k, step) in script["steps"].as_array().unwrap().iter().enumerate() {
        let mode = step["mode"].as_str().unwrap();
        let outcome = apply(&mut engine, step);
        dump(
            &mut out,
            k,
            mode,
            &outcome,
            &mut engine,
            &mut spawns_printed,
            &tracked,
        );
    }
    out
}

/// The FIPS 180-4 SHA-256 (the same digest the C# driver's aggregate uses).
fn sha256(data: &[u8]) -> [u8; 32] {
    // Minimal, allocation-free SHA-256 — the oracle's dump-only helper.
    const K: [u32; 64] = [
        0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4,
        0xab1c5ed5, 0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe,
        0x9bdc06a7, 0xc19bf174, 0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f,
        0x4a7484aa, 0x5cb0a9dc, 0x76f988da, 0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7,
        0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967, 0x27b70a85, 0x2e1b2138, 0x4d2c6dfc,
        0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85, 0xa2bfe8a1, 0xa81a664b,
        0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070, 0x19a4c116,
        0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3,
        0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208, 0x90befffa, 0xa4506ceb, 0xbef9a3f7,
        0xc67178f2,
    ];
    let mut h = [
        0x6a09e667u32,
        0xbb67ae85,
        0x3c6ef372,
        0xa54ff53a,
        0x510e527f,
        0x9b05688c,
        0x1f83d9ab,
        0x5be0cd19,
    ];
    let mut msg = data.to_vec();
    let bit_len = (data.len() as u64) * 8;
    msg.push(0x80);
    while msg.len() % 64 != 56 {
        msg.push(0);
    }
    msg.extend_from_slice(&bit_len.to_be_bytes());
    for chunk in msg.chunks_exact(64) {
        let mut w = [0u32; 64];
        for i in 0..16 {
            w[i] = u32::from_be_bytes([
                chunk[4 * i],
                chunk[4 * i + 1],
                chunk[4 * i + 2],
                chunk[4 * i + 3],
            ]);
        }
        for i in 16..64 {
            let s0 = w[i - 15].rotate_right(7) ^ w[i - 15].rotate_right(18) ^ (w[i - 15] >> 3);
            let s1 = w[i - 2].rotate_right(17) ^ w[i - 2].rotate_right(19) ^ (w[i - 2] >> 10);
            w[i] = w[i - 16]
                .wrapping_add(s0)
                .wrapping_add(w[i - 7])
                .wrapping_add(s1);
        }
        let (mut a, mut b, mut c, mut d, mut e, mut f, mut g, mut hh) =
            (h[0], h[1], h[2], h[3], h[4], h[5], h[6], h[7]);
        for i in 0..64 {
            let s1 = e.rotate_right(6) ^ e.rotate_right(11) ^ e.rotate_right(25);
            let ch = (e & f) ^ (!e & g);
            let t1 = hh
                .wrapping_add(s1)
                .wrapping_add(ch)
                .wrapping_add(K[i])
                .wrapping_add(w[i]);
            let s0 = a.rotate_right(2) ^ a.rotate_right(13) ^ a.rotate_right(22);
            let maj = (a & b) ^ (a & c) ^ (b & c);
            let t2 = s0.wrapping_add(maj);
            hh = g;
            g = f;
            f = e;
            e = d.wrapping_add(t1);
            d = c;
            c = b;
            b = a;
            a = t1.wrapping_add(t2);
        }
        h[0] = h[0].wrapping_add(a);
        h[1] = h[1].wrapping_add(b);
        h[2] = h[2].wrapping_add(c);
        h[3] = h[3].wrapping_add(d);
        h[4] = h[4].wrapping_add(e);
        h[5] = h[5].wrapping_add(f);
        h[6] = h[6].wrapping_add(g);
        h[7] = h[7].wrapping_add(hh);
    }
    let mut out = [0u8; 32];
    for i in 0..8 {
        out[4 * i..4 * i + 4].copy_from_slice(&h[i].to_be_bytes());
    }
    out
}

/// Assemble the engine from the frozen script facts (shared by run/bench).
pub fn build(script: &Value) -> Production {
    let facts = &script["facts"];
    let mut cfg = ProductionConfig::empty();

    // The frozen core tables.
    for (k, h) in facts["hulls"].as_array().unwrap().iter().enumerate() {
        let dst = &mut cfg.core.hulls[k];
        dst.id = h["id"].as_i64().unwrap() as i16;
        dst.price = h["price"].as_i64().unwrap() as i32;
        dst.group_id = h["groupId"].as_i64().unwrap() as i16;
        dst.lifepod = h["lifepod"].as_bool().unwrap();
        dst.ttbm_required = hex_decode(h["ttbmRequired"].as_str().unwrap());
        dst.successor = h["successor"].as_i64().unwrap() as i16;
        dst.max_ammo = h["maxAmmo"].as_i64().unwrap() as i32;
        dst.max_fuel = (f32_bits(&h["maxFuel"]) as i32).min(i16::MAX as i32);
        dst.capacity_magazine = h["capacityMagazine"].as_i64().unwrap() as i32;
        dst.capacity_dispenser = h["capacityDispenser"].as_i64().unwrap() as i32;
        dst.capacity_chaff = h["capacityChaffLauncher"].as_i64().unwrap() as i32;
        for (j, m) in h["hardpointMask"].as_array().unwrap().iter().enumerate() {
            dst.hardpoint_mask[j] = m.as_i64().unwrap() as i16;
        }
        dst.hardpoint_count = h["hardpointMask"].as_array().unwrap().len();
        for (j, m) in h["pmEquipment"].as_array().unwrap().iter().enumerate() {
            dst.pm_equipment[j] = m.as_i64().unwrap() as i16;
        }
        cfg.core.hull_count = k + 1;
    }
    for (k, p) in facts["parts"].as_array().unwrap().iter().enumerate() {
        let dst = &mut cfg.core.parts[k];
        dst.id = p["id"].as_i64().unwrap() as i16;
        dst.et = p["et"].as_i64().unwrap() as i16;
        dst.price = p["price"].as_i64().unwrap() as i32;
        dst.ttbm_required = hex_decode(p["ttbmRequired"].as_str().unwrap());
        dst.successor = p["successor"].as_i64().unwrap() as i16;
        dst.part_mask = p["partMask"].as_i64().unwrap() as i16;
        dst.is_pack = p["isPack"].as_bool().unwrap();
        dst.pack_ammo = p["packAmmo"].as_bool().unwrap();
        cfg.core.part_count = k + 1;
    }
    for (k, d) in facts["drones"].as_array().unwrap().iter().enumerate() {
        let dst = &mut cfg.core.drones[k];
        dst.id = d["id"].as_i64().unwrap() as i16;
        dst.pilot_type = d["pilotType"].as_i64().unwrap() as i16;
        dst.hull_id = d["hullId"].as_i64().unwrap() as i16;
        dst.etid_laid = d["etidLaid"].as_i64().unwrap() as i16;
        dst.ttbm_required = hex_decode(d["ttbmRequired"].as_str().unwrap());
        dst.mine_layer = d["mineLayer"].as_bool().unwrap();
        cfg.core.drone_count = k + 1;
    }
    for (k, t) in facts["stationTypes"].as_array().unwrap().iter().enumerate() {
        let dst = &mut cfg.core.stations[k];
        dst.id = t["id"].as_i64().unwrap() as i16;
        dst.ttbm_required = hex_decode(t["ttbmRequired"].as_str().unwrap());
        dst.ttbm_local = hex_decode(t["ttbmLocal"].as_str().unwrap());
        dst.successor = t["successor"].as_i64().unwrap() as i16;
        dst.construction_drone_type_id = t["constructionDroneTypeId"].as_i64().unwrap() as i16;
        dst.constructor_need_rock_sound = t["constructorNeedRockSound"].as_i64().unwrap() as i16;
        cfg.core.station_count = k + 1;
    }
    for (k, d) in facts["devs"].as_array().unwrap().iter().enumerate() {
        let dst = &mut cfg.core.devs[k];
        dst.id = d["id"].as_i64().unwrap() as i16;
        for (j, g) in d["gas"].as_array().unwrap().iter().enumerate() {
            dst.gas[j] = f32_bits(g);
        }
        dst.ttbm_effects = hex_decode(d["effects"].as_str().unwrap());
        dst.ttbm_required = hex_decode(d["required"].as_str().unwrap());
        cfg.core.dev_count = k + 1;
    }

    for (k, s) in facts["sides"].as_array().unwrap().iter().enumerate() {
        let dst = &mut cfg.sides[k];
        dst.id = s["id"].as_i64().unwrap() as i16;
        dst.money = s["money"].as_i64().unwrap();
        dst.active = s["active"].as_bool().unwrap();
        dst.research_plan = s["researchPlan"].as_bool().unwrap();
        for (j, g) in s["ga"].as_array().unwrap().iter().enumerate() {
            dst.ga[j] = f32_bits(g);
        }
        dst.dev_techs = hex_decode(s["devTechs"].as_str().unwrap());
        dst.building_techs = hex_decode(s["buildingTechs"].as_str().unwrap());
        cfg.side_count = k + 1;
    }
    for (k, b) in facts["buckets"].as_array().unwrap().iter().enumerate() {
        let dst = &mut cfg.buckets[k];
        dst.side = b["side"].as_i64().unwrap() as i16;
        dst.id = b["id"].as_i64().unwrap() as i16;
        dst.item_type = b["itemType"].as_u64().unwrap() as u8;
        dst.item_id = if b["itemType"].as_u64().unwrap() == 3 {
            b["devId"].as_i64().unwrap() as i16
        } else if b["itemType"].as_u64().unwrap() == 4 {
            b["droneId"].as_i64().unwrap() as i16
        } else {
            b["stationId"].as_i64().unwrap() as i16
        };
        dst.price = b["price"].as_i64().unwrap() as i32;
        dst.time_to_build = b["timeToBuild"].as_u64().unwrap() as u32;
        cfg.bucket_count = k + 1;
    }
    // The owned stations (the map's station runtimes, in sector order).
    for (k, st) in facts["stations"].as_array().unwrap().iter().enumerate() {
        cfg.owned_stations[k].side = st["side"].as_i64().unwrap() as i16;
        cfg.owned_stations[k].station_id = st["stationId"].as_i64().unwrap() as i16;
        cfg.owned_stations[k].station_type_id = st["typeId"].as_i64().unwrap() as i16;
        cfg.owned_station_count = k + 1;
    }
    cfg.next_ship_id = facts["nextShipId"].as_i64().unwrap() as i32;

    // The players: hull, dock, wallet, seed loadout.
    let stations = facts["stations"].as_array().unwrap();
    for (k, p) in script["players"].as_array().unwrap().iter().enumerate() {
        let dst = &mut cfg.players[k];
        dst.conn = p["conn"].as_u64().unwrap() as u32;
        dst.ship_id = p["shipId"].as_i64().unwrap() as i16;
        dst.side = p["side"].as_i64().unwrap() as i16;
        dst.wallet = p["wallet"].as_i64().unwrap() as i32;
        dst.refundable_hull_value = p["refundableHull"].as_i64().unwrap() as i32;
        dst.hull_id = p["hull"].as_i64().unwrap() as i16;
        if let Some(dock) = p.get("dockStation") {
            let id = dock.as_i64().unwrap() as i16;
            dst.dock_station_type = stations
                .iter()
                .find(|st| st["stationId"].as_i64().unwrap() as i16 == id)
                .map(|st| st["typeId"].as_i64().unwrap() as i16)
                .unwrap_or(production::NA);
        }
        for part in p["parts"].as_array().unwrap() {
            let slot = Slot {
                part_id: part["part"].as_i64().unwrap() as i16,
                amount: part["amount"].as_i64().unwrap() as i16,
                mount: part["mount"].as_u64().unwrap() as u8,
                fraction: part["fraction"].as_u64().unwrap() as u8,
            };
            let mount = slot.mount as i8;
            if mount >= 0 {
                dst.parts[dst.part_count] = slot;
                dst.part_count += 1;
            } else {
                dst.cargo[(-mount as usize) - 1] = Some(slot);
            }
        }
        cfg.player_count = k + 1;
    }

    let mut engine = Production::new(cfg);

    // The initial setup block (dev techs) applies before the first step.
    for s in script["setup"].as_array().unwrap() {
        let side = s["side"].as_i64().unwrap() as i16;
        if let Some(hex) = s.get("devTechs").and_then(Value::as_str) {
            engine.set_dev_techs(side, &hex_decode(hex));
        }
    }

    // The scripted extra drone/station-type buckets (empty on the real-catalog
    // tape; kept for the synthesis path the C# driver also supports).
    for b in script["extraBuckets"].as_array().unwrap() {
        let dst = &mut engine.cfg.buckets[engine.cfg.bucket_count];
        dst.side = b["side"].as_i64().unwrap() as i16;
        dst.id = b["id"].as_i64().unwrap() as i16;
        dst.item_type = b["itemType"].as_u64().unwrap() as u8;
        dst.item_id = b["itemId"].as_i64().unwrap() as i16;
        dst.price = b["price"].as_i64().unwrap() as i32;
        dst.time_to_build = b["timeToBuild"].as_u64().unwrap() as u32;
        engine.cfg.bucket_count += 1;
    }
    engine
}

fn apply(engine: &mut Production, step: &Value) -> String {
    let mode = step["mode"].as_str().unwrap();
    match mode {
        "start" => {
            engine.set_started(true);
            "started".to_string()
        }
        "tick" => {
            let now = f64_bits(&step["now"]);
            for si in 0..engine.cfg.side_count {
                engine.tick_side(si, now);
            }
            "tick".to_string()
        }
        "bucketdonate" => {
            let player = step["player"].as_i64().unwrap() as usize;
            let bucket = step["bucket"].as_i64().unwrap() as i16;
            let amount = step["amount"].as_i64().unwrap() as i32;
            // The label mirrors the C# driver's public-gate prediction.
            let label = if !engine.started_flag() {
                "stage".to_string()
            } else {
                let side = engine.player(player).unwrap().side;
                let wallet = engine.player(player).unwrap().wallet;
                if engine.bucket(side, bucket).is_none() {
                    "nobucket".to_string()
                } else if amount < 0 {
                    "negative".to_string()
                } else if wallet < amount {
                    "funds".to_string()
                } else {
                    "ok".to_string()
                }
            };
            if label != "stage" {
                engine.bucket_donate(player, bucket, amount);
            }
            label
        }
        "buy" => {
            let player = step["player"].as_i64().unwrap() as usize;
            let hull = step["hull"].as_i64().unwrap() as i16;
            let launch = step.get("launch").and_then(Value::as_bool).unwrap_or(false);
            let parts: Vec<(i16, i16, u8)> = step["parts"]
                .as_array()
                .unwrap()
                .iter()
                .map(|p| {
                    (
                        p["part"].as_i64().unwrap() as i16,
                        p["amount"].as_i64().unwrap() as i16,
                        p["mount"].as_u64().unwrap() as u8,
                    )
                })
                .collect();
            let label = if engine.cfg.core.hull(hull).is_none() {
                "noack".to_string()
            } else {
                let ship = engine.player(player).unwrap();
                if ship.dock_station_type < 0
                    || parts.len() > production::MAX_LOADOUT_PARTS
                    || parts.iter().any(|(_, amount, _)| *amount < 0)
                    || engine.side_index(ship.side).is_none()
                {
                    "refuse".to_string()
                } else {
                    "ack".to_string()
                }
            };
            if label != "noack" {
                engine.buy_loadout(player, hull, launch, &parts);
            }
            label
        }
        "swap" => {
            let player = step["player"].as_i64().unwrap() as usize;
            let et = step["et"].as_i64().unwrap() as i16;
            let mount_old = step["mountOld"].as_i64().unwrap() as i8;
            let mount_new = step["mountNew"].as_i64().unwrap() as i8;
            // The label mirrors the C# driver's shallow gate prediction.
            let label = if !engine.started_flag() {
                "stage".to_string()
            } else if !(-1..=7).contains(&et)
                || mount_old >= 8
                || mount_new >= 8
                || ((mount_old > 0 || mount_new > 0) && et != production::ET_WEAPON)
                || ((mount_old >= 0 || mount_new >= 0) && et < 0)
            {
                "noop".to_string()
            } else {
                "swapped".to_string()
            };
            if label != "stage" {
                engine.swap_part(player, et, mount_old, mount_new);
            }
            label
        }
        "drop" => {
            let player = step["player"].as_i64().unwrap() as usize;
            let et = step["et"].as_i64().unwrap() as i16;
            let mount = step["mount"].as_i64().unwrap() as i8;
            let label = if !engine.started_flag() {
                "stage".to_string()
            } else if !(-1..=7).contains(&et)
                || !(-(production::CARGO_CAPACITY as i8)..8).contains(&mount)
                || (mount > 0 && et != production::ET_WEAPON)
                || (mount >= 0 && et < 0)
            {
                "badreq".to_string()
            } else if has_part_at(engine, player, et, mount) {
                "dropped".to_string()
            } else {
                "noop".to_string()
            };
            if label != "stage" {
                engine.drop_part(player, et, mount);
            }
            label
        }
        "walletset" => {
            let player = step["player"].as_i64().unwrap() as usize;
            engine.player_mut(player).unwrap().wallet = step["money"].as_i64().unwrap() as i32;
            "ok".to_string()
        }
        "sidemoneyset" => {
            let side = step["side"].as_i64().unwrap() as i16;
            let money = step["money"].as_i64().unwrap();
            if let Some(si) = engine.side_index(side) {
                engine.set_side_money(si, money);
            }
            "ok".to_string()
        }
        "devtechset" => {
            let side = step["side"].as_i64().unwrap() as i16;
            engine.set_dev_techs(side, &hex_decode(step["devTechs"].as_str().unwrap()));
            "ok".to_string()
        }
        other => panic!("unknown mode {other}"),
    }
}

fn has_part_at(engine: &Production, player: usize, et: i16, mount: i8) -> bool {
    let ship = engine.player(player).unwrap();
    if mount < 0 {
        let slot = (-mount as usize) - 1;
        return match ship.cargo[slot] {
            Some(c) => {
                let cet = engine
                    .cfg
                    .core
                    .part(c.part_id)
                    .map(|p| p.et)
                    .unwrap_or(c.part_id);
                et < 0 || cet == et
            }
            None => false,
        };
    }
    (0..ship.part_count).any(|i| {
        let p = ship.parts[i];
        engine
            .cfg
            .core
            .part(p.part_id)
            .map(|t| t.et == et && p.mount == mount as u8)
            .unwrap_or(false)
    })
}

fn dump(
    out: &mut String,
    k: usize,
    mode: &str,
    outcome: &str,
    engine: &mut Production,
    spawns_printed: &mut usize,
    tracked: &std::collections::HashSet<(i16, i16)>,
) {
    let _ = writeln!(out, "step|{k}|cmd|{mode}|{outcome}");
    for m in engine.messages() {
        let _ = write!(out, "step|{k}|msg|{}|", m.conn);
        for b in &m.bytes[..m.len] {
            let _ = write!(out, "{b:02x}");
        }
        out.push('\n');
    }
    engine.clear_messages();
    for i in 0..engine.cfg.player_count {
        let _ = writeln!(
            out,
            "step|{k}|wallet|{i}|{}",
            engine.player(i).unwrap().wallet
        );
    }
    for s in 0..engine.cfg.side_count {
        let id = engine.cfg.sides[s].id;
        let _ = writeln!(out, "step|{k}|side|{id}|{}", engine.side_money(id).unwrap());
    }
    for s in 0..engine.cfg.side_count {
        let id = engine.cfg.sides[s].id;
        let ga = engine.side_ga(id).unwrap();
        let joined: Vec<String> = ga.iter().map(|g| hex32(*g)).collect();
        let _ = writeln!(out, "step|{k}|ga|{id}|{}", joined.join("|"));
    }
    for s in 0..engine.cfg.side_count {
        let id = engine.cfg.sides[s].id;
        let techs = engine.side_dev_techs(id).unwrap();
        let hex: String = techs.iter().map(|b| format!("{b:02x}")).collect();
        let _ = writeln!(out, "step|{k}|devtechs|{id}|{hex}");
    }
    // The tracked bucket rows, then one SHA-256 aggregate of the FULL per-side
    // bucket state (the same canonical rows, catalog order) — see the C# dump.
    for b in 0..engine.cfg.bucket_count {
        let bucket = &engine.cfg.buckets[b];
        if !tracked.contains(&(bucket.side, bucket.id)) {
            continue;
        }
        let pct = if bucket.time_to_build > 0 {
            (bucket.invested_ms / (10 * bucket.time_to_build as i64)) as i32
        } else {
            0
        };
        let _ = writeln!(
            out,
            "step|{k}|bucket|{}|{}|{}|{}|{}|{}",
            bucket.side,
            bucket.id,
            bucket.invested_money,
            bucket.invested_ms,
            u8::from(bucket.completed),
            pct
        );
    }
    for s in 0..engine.cfg.side_count {
        let side_id = engine.cfg.sides[s].id;
        let mut agg = String::new();
        for b in 0..engine.cfg.bucket_count {
            let bucket = &engine.cfg.buckets[b];
            if bucket.side != side_id {
                continue;
            }
            let pct = if bucket.time_to_build > 0 {
                (bucket.invested_ms / (10 * bucket.time_to_build as i64)) as i32
            } else {
                0
            };
            let _ = writeln!(
                agg,
                "{}|{}|{}|{}|{}",
                bucket.id,
                bucket.invested_money,
                bucket.invested_ms,
                u8::from(bucket.completed),
                pct
            );
        }
        let digest = sha256(agg.as_bytes());
        let hex: String = digest.iter().map(|b| format!("{b:02x}")).collect();
        let _ = writeln!(out, "step|{k}|bucketagg|{side_id}|{hex}");
    }
    for i in 0..engine.cfg.player_count {
        let ship = engine.player(i).unwrap();
        let mut parts: Vec<String> = Vec::new();
        for j in 0..ship.part_count {
            let p = &ship.parts[j];
            parts.push(format!(
                "{}:{}:{}:{}",
                p.part_id, p.amount, p.mount as i8, p.fraction
            ));
        }
        for (c, slot) in ship.cargo.iter().enumerate() {
            if let Some(p) = slot {
                parts.push(format!(
                    "{}:{}:{}:{}",
                    p.part_id,
                    p.amount,
                    -((c as i8) + 1),
                    p.fraction
                ));
            }
        }
        let _ = writeln!(
            out,
            "step|{k}|ship|{i}|{}|{}|{}",
            ship.hull_id,
            ship.refundable_hull_value,
            parts.join(",")
        );
    }
    let spawned = engine.spawned_ships();
    while *spawns_printed < spawned.len() {
        let s = spawned[*spawns_printed];
        let _ = writeln!(
            out,
            "step|{k}|spawn|{}|{}|{}|{}|{}|{}|{}",
            s.ship_id,
            s.side,
            s.drone_type_id,
            s.hull_id,
            s.pilot_type,
            s.builder_station_type_id,
            u8::from(s.waits_for_build_order)
        );
        *spawns_printed += 1;
    }
    for st in engine.owned_stations() {
        let _ = writeln!(
            out,
            "step|{k}|stationown|{}|{}|{}",
            st.side, st.station_id, st.station_type_id
        );
    }
    let _ = writeln!(out, "step|{k}|draws|0");
}

/// Report-only microbenchmark: the production tick over the funded world plus
/// a same-hull buy request per iteration; prints the same JSON shape the C#
/// bench emits.
pub fn bench(engine: &mut Production, iterations: usize) {
    let mut now = 1.0f64;
    let hull = engine.player(0).unwrap().hull_id;
    let start = std::time::Instant::now();
    for _ in 0..iterations {
        now += 0.05;
        for si in 0..engine.cfg.side_count {
            engine.tick_side(si, now);
        }
        engine.clear_messages();
        let _ = engine.buy_loadout(0, hull, false, &[]);
        engine.clear_messages();
        std::hint::black_box(&engine);
    }
    let elapsed = start.elapsed();
    println!(
        "{{\"engine\":\"rust\",\"iterations\":{},\"nsPerStep\":{},\"allocatedBytes\":0}}",
        iterations,
        elapsed.as_nanos() as f64 / iterations as f64
    );
}
