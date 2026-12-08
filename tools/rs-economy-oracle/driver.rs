//! Proof-only script/canonical IO for the RS-H48 economy oracle, shared by
//! the offline Rust driver and the Rust tests. Mirrors Program.cs field for
//! field: the same world assembly, the same handler call order through
//! `rules::economy`, and the same raw-row dump (no tolerance anywhere).
#![allow(dead_code)]
use allegiance_server::rules::economy::{
    self, AutoDonateChange, AutoDonateOutcome, BucketDonateOutcome, Economy, PaydayOutcome,
    PlayerDonateOutcome, RequestMoneyOutcome, WorldConfig,
};
use serde_json::Value;
use std::fmt::Write as _;

fn f32_bits(v: &Value) -> f32 {
    f32::from_bits(u32::from_str_radix(v.as_str().unwrap(), 16).unwrap())
}
fn f64_bits(v: &Value) -> f64 {
    f64::from_bits(u64::from_str_radix(v.as_str().unwrap(), 16).unwrap())
}
fn hex32(f: f32) -> String {
    format!("{:08x}", f.to_bits())
}
fn hex64(f: f64) -> String {
    format!("{:016x}", f.to_bits())
}

/// One parsed step command.
enum Step {
    Start(f64),
    Tick(f64),
    GiveSide(i16, i64),
    BucketDonate {
        player: usize,
        bucket: i16,
        amount: i32,
    },
    PlayerDonate {
        player: usize,
        to: i16,
        amount: i32,
    },
    AutoDonate {
        player: usize,
        to: i16,
        amount: i32,
    },
    RequestMoney {
        player: usize,
        amount: i32,
        hid_for: i16,
    },
    WalletSet {
        player: usize,
        money: i32,
    },
    SideMoneySet {
        side: i16,
        money: i64,
    },
    GaSet {
        side: i16,
        gas: [f32; 25],
    },
    LeaderSet {
        side: i16,
        ship: i16,
    },
    AllySet {
        side: i16,
        group: i16,
    },
}

fn parse_step(e: &Value) -> Step {
    let mode = e["mode"].as_str().unwrap();
    let i = |k: &str| e[k].as_i64().unwrap() as i32;
    let s = |k: &str| e[k].as_i64().unwrap() as i16;
    match mode {
        "start" => Step::Start(f64_bits(&e["now"])),
        "tick" => Step::Tick(f64_bits(&e["now"])),
        "giveside" => Step::GiveSide(s("side"), e["money"].as_i64().unwrap()),
        "bucketdonate" => Step::BucketDonate {
            player: i("player") as usize,
            bucket: s("bucket"),
            amount: i("amount"),
        },
        "playerdonate" => Step::PlayerDonate {
            player: i("player") as usize,
            to: s("to"),
            amount: i("amount"),
        },
        "autodonate" => Step::AutoDonate {
            player: i("player") as usize,
            to: s("to"),
            amount: i("amount"),
        },
        "requestmoney" => Step::RequestMoney {
            player: i("player") as usize,
            amount: i("amount"),
            hid_for: s("hidFor"),
        },
        "walletset" => Step::WalletSet {
            player: i("player") as usize,
            money: i("money"),
        },
        "sidemoneyset" => Step::SideMoneySet {
            side: s("side"),
            money: e["money"].as_i64().unwrap(),
        },
        "gaset" => {
            let mut gas = [0.0f32; 25];
            for (k, g) in e["gas"].as_array().unwrap().iter().enumerate() {
                gas[k] = f32_bits(g);
            }
            Step::GaSet {
                side: s("side"),
                gas,
            }
        }
        "leaderset" => Step::LeaderSet {
            side: s("side"),
            ship: s("ship"),
        },
        "allyset" => Step::AllySet {
            side: s("side"),
            group: s("allyGroup"),
        },
        other => panic!("unknown mode {other}"),
    }
}

/// Run one frozen script; returns the canonical trace.
pub fn run(script: &Value) -> String {
    let mut engine = build(script);
    let mut out = String::new();
    for (k, step) in script["steps"].as_array().unwrap().iter().enumerate() {
        let mode = step["mode"].as_str().unwrap();
        let outcome = apply(&mut engine, parse_step(step));
        dump(&mut out, k, mode, &outcome, &mut engine);
    }
    out
}

/// Report-only microbenchmark: one economy tick per iteration across payday
/// boundaries over a funded world; prints the same JSON shape the C# bench
/// emits (ns/step; allocations are proven zero by `economy_alloc`).
pub fn bench(engine: &mut Economy, iterations: usize) {
    let mut now = 1.0f64;
    let start = std::time::Instant::now();
    for _ in 0..iterations {
        now += 0.05;
        engine.tick(now);
        std::hint::black_box(&engine);
        engine.clear_messages();
        engine.clear_events();
    }
    let elapsed = start.elapsed();
    println!(
        "{{\"engine\":\"rust\",\"iterations\":{},\"nsPerStep\":{},\"allocatedBytes\":0}}",
        iterations,
        elapsed.as_nanos() as f64 / iterations as f64
    );
}

/// Assemble the engine from the frozen script facts (shared by run/bench).
pub fn build(script: &Value) -> Economy {
    let facts = &script["facts"];
    let mut cfg = WorldConfig::empty();
    // The frozen interval is the f32 core constant widened to the f64 mission clock
    // (Mission.SecondsBetweenPaydays reads FloatConstants[6] as float).
    cfg.payday_interval = f64::from(f32_bits(&facts["paydayInterval"]));
    cfg.income_per_payday = f32_bits(&facts["incomePerPayday"]);
    cfg.starting_money_per_side = f32_bits(&facts["startingMoneyPerSide"]);
    cfg.allow_developments = facts["allowDevelopments"].as_bool().unwrap();

    for (k, s) in facts["sides"].as_array().unwrap().iter().enumerate() {
        cfg.sides[k].id = s["id"].as_i64().unwrap() as i16;
        cfg.sides[k].civ_income = f32_bits(&s["civIncome"]);
        cfg.sides[k].civ_bonus = f32_bits(&s["civBonus"]);
        cfg.sides[k].station_income = s["stationIncome"].as_i64().unwrap();
        cfg.sides[k].ally_group = economy::NA;
        for (j, g) in s["ga"].as_array().unwrap().iter().enumerate() {
            cfg.sides[k].ga[j] = f32_bits(g);
        }
        let hex = s["devTechs"].as_str().unwrap();
        let bytes = hex_decode(hex);
        cfg.sides[k].dev_techs[..bytes.len()].copy_from_slice(&bytes);
        cfg.side_count = k + 1;
    }
    for (k, b) in facts["buckets"].as_array().unwrap().iter().enumerate() {
        let dst = &mut cfg.buckets[k];
        dst.side = b["side"].as_i64().unwrap() as i16;
        dst.id = b["id"].as_i64().unwrap() as i16;
        dst.item_type = b["itemType"].as_u64().unwrap() as u8;
        dst.dev_id = b["devId"].as_i64().unwrap() as i16;
        dst.price = b["price"].as_i64().unwrap() as i32;
        dst.time_to_build = b["timeToBuild"].as_u64().unwrap() as u32;
        dst.can_buy = b["canBuy"].as_bool().unwrap();
        for (j, g) in b["gas"].as_array().unwrap().iter().enumerate() {
            dst.gas[j] = f32_bits(g);
        }
        let hex = b["effects"].as_str().unwrap();
        if !hex.is_empty() {
            let bytes = hex_decode(hex);
            dst.effects[..bytes.len()].copy_from_slice(&bytes);
        }
        cfg.bucket_count = k + 1;
    }
    for (k, p) in script["players"].as_array().unwrap().iter().enumerate() {
        let dst = &mut cfg.players[k];
        dst.conn = p["conn"].as_u64().unwrap() as u32;
        dst.ship_id = p["shipId"].as_i64().unwrap() as i16;
        dst.side = p["side"].as_i64().unwrap() as i16;
        dst.wallet = p["wallet"].as_i64().unwrap() as i32;
        dst.donate_to = p["donateTo"].as_i64().unwrap() as i16;
        cfg.player_count = k + 1;
    }

    let mut engine = Economy::new(cfg);
    // The initial setup block (leaders, ally groups, dev techs) applies to
    // both engines before the first step.
    for s in script["setup"].as_array().unwrap() {
        let side = s["side"].as_i64().unwrap() as i16;
        let Some(dst) = engine.side_mut(side) else {
            continue;
        };
        if let Some(leader) = s.get("leader") {
            dst.leader = leader.as_i64().unwrap() as i16;
        }
        if let Some(group) = s.get("allyGroup") {
            dst.ally_group = group.as_i64().unwrap() as i16;
        }
        if let Some(hex) = s.get("devTechs").and_then(Value::as_str) {
            let bytes = hex_decode(hex);
            dst.dev_techs[..bytes.len()].copy_from_slice(&bytes);
        }
    }
    engine
}

fn apply(engine: &mut Economy, step: Step) -> String {
    match step {
        Step::Start(now) => {
            engine.set_started(true);
            engine.initial_payday(now);
            "initial".to_string()
        }
        Step::Tick(now) => {
            engine.tick(now);
            "tick".to_string()
        }
        Step::GiveSide(side, money) => {
            engine.give_side_money(side, money);
            "ok".to_string()
        }
        Step::BucketDonate {
            player,
            bucket,
            amount,
        } => match engine.bucket_donate(player, bucket, amount) {
            BucketDonateOutcome::Ok { .. } => "ok".to_string(),
            BucketDonateOutcome::RefusedStage => "stage".to_string(),
            BucketDonateOutcome::RefusedNoPlayer => "noplayer".to_string(),
            BucketDonateOutcome::RefusedNoSide => "noside".to_string(),
            BucketDonateOutcome::RefusedNoBucket => "nobucket".to_string(),
            BucketDonateOutcome::RefusedNegative => "negative".to_string(),
            BucketDonateOutcome::RefusedFunds => "funds".to_string(),
        },
        Step::PlayerDonate { player, to, amount } => match engine.player_donate(player, to, amount)
        {
            PlayerDonateOutcome::OkTransfer => "transfer".to_string(),
            PlayerDonateOutcome::Echo => "echo".to_string(),
            PlayerDonateOutcome::RefusedStage => "stage".to_string(),
            PlayerDonateOutcome::RefusedNoPlayer => "noplayer".to_string(),
            PlayerDonateOutcome::RefusedNonPositive => "nonpositive".to_string(),
            PlayerDonateOutcome::RefusedFunds => "funds".to_string(),
            PlayerDonateOutcome::RefusedSelf | PlayerDonateOutcome::RefusedOverflow => {
                "guard".to_string()
            }
        },
        Step::AutoDonate { player, to, amount } => {
            let outcome = engine.auto_donate(player, to, amount);
            match outcome {
                AutoDonateOutcome::Ok(AutoDonateChange::Set) => "set".to_string(),
                AutoDonateOutcome::Ok(AutoDonateChange::ToggleOn { .. }) => "toggleon".to_string(),
                AutoDonateOutcome::Ok(AutoDonateChange::ToggleOff) => "toggleoff".to_string(),
                AutoDonateOutcome::LeaderPassed { to } => format!("leader:{to}"),
                AutoDonateOutcome::RefusedStage => "stage".to_string(),
                AutoDonateOutcome::RefusedNoPlayer => "noplayer".to_string(),
                AutoDonateOutcome::RefusedAmount => "amount".to_string(),
                AutoDonateOutcome::RefusedNotLeader => "notleader".to_string(),
                AutoDonateOutcome::RefusedNoTarget => "notarget".to_string(),
                AutoDonateOutcome::RefusedGift => "gift".to_string(),
            }
        }
        Step::RequestMoney {
            player,
            amount,
            hid_for,
        } => match engine.request_money(player, amount, hid_for) {
            RequestMoneyOutcome::Forwarded { to } => format!("forwarded:{to}"),
            RequestMoneyOutcome::RefusedStage => "stage".to_string(),
            RequestMoneyOutcome::RefusedNoPlayer => "noplayer".to_string(),
            RequestMoneyOutcome::RefusedNonPositive => "nonpositive".to_string(),
            RequestMoneyOutcome::DroppedNoRecipient => "dropped".to_string(),
        },
        Step::WalletSet { player, money } => {
            engine.player_mut(player).unwrap().wallet = money;
            "ok".to_string()
        }
        Step::SideMoneySet { side, money } => {
            engine.side_mut(side).unwrap().money = money;
            "ok".to_string()
        }
        Step::GaSet { side, gas } => {
            // The C# driver calls BroadcastSideAttributeChange after setting
            // the side's GlobalAttributes; mirror that pair here by emitting
            // the same whole-mission message through the engine's encoder.
            engine.side_mut(side).unwrap().ga = gas;
            engine.broadcast_side_attributes(side);
            "ok".to_string()
        }
        Step::LeaderSet { side, ship } => {
            engine.side_mut(side).unwrap().leader = ship;
            "ok".to_string()
        }
        Step::AllySet { side, group } => {
            engine.side_mut(side).unwrap().ally_group = group;
            "ok".to_string()
        }
    }
}

fn dump(out: &mut String, k: usize, mode: &str, outcome: &str, engine: &mut Economy) {
    let _ = writeln!(out, "step|{k}|cmd|{mode}|{outcome}");
    for m in engine.messages() {
        let _ = write!(out, "step|{k}|msg|{}|", m.conn);
        for b in &m.bytes[..m.len] {
            let _ = write!(out, "{b:02x}");
        }
        out.push('\n');
    }
    engine.clear_messages();
    for e in engine.events() {
        let detail = match e.outcome {
            PaydayOutcome::NoPlayers => "noplayers".to_string(),
            PaydayOutcome::NoDelta => "nodelta".to_string(),
            PaydayOutcome::Paid { delta, .. } => format!("paid:{delta}"),
            PaydayOutcome::Zero | PaydayOutcome::NoSide => "nodelta".to_string(),
        };
        let _ = writeln!(out, "step|{k}|payday|{}|{}|{}", e.side, e.income, detail);
    }
    engine.clear_events();
    for i in 0..engine.cfg.player_count {
        let _ = writeln!(out, "step|{k}|wallet|{i}|{}", engine.cfg.players[i].wallet);
    }
    for s in 0..engine.cfg.side_count {
        let _ = writeln!(
            out,
            "step|{k}|side|{}|{}",
            engine.cfg.sides[s].id, engine.cfg.sides[s].money
        );
    }
    for b in 0..engine.cfg.bucket_count {
        let bucket = &engine.cfg.buckets[b];
        let pct = if bucket.time_to_build > 0 {
            bucket.invested_ms / (10 * bucket.time_to_build as i64)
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
        let ga = &engine.cfg.sides[s].ga;
        let joined: Vec<String> = ga.iter().map(|g| hex32(*g)).collect();
        let _ = writeln!(
            out,
            "step|{k}|ga|{}|{}",
            engine.cfg.sides[s].id,
            joined.join("|")
        );
    }
    for s in 0..engine.cfg.side_count {
        let techs = &engine.cfg.sides[s].dev_techs;
        let hex: String = techs.iter().map(|b| format!("{b:02x}")).collect();
        let _ = writeln!(out, "step|{k}|devtechs|{}|{}", engine.cfg.sides[s].id, hex);
    }
    for s in 0..engine.cfg.side_count {
        let leader = if engine.cfg.sides[s].leader == economy::NA {
            "null".to_string()
        } else {
            engine.cfg.sides[s].leader.to_string()
        };
        let _ = writeln!(out, "step|{k}|leader|{}|{}", engine.cfg.sides[s].id, leader);
    }
    let _ = writeln!(out, "step|{k}|nextpayday|{}", hex64(engine.next_payday()));
}

fn hex_decode(hex: &str) -> Vec<u8> {
    (0..hex.len() / 2)
        .map(|i| u8::from_str_radix(&hex[2 * i..2 * i + 2], 16).unwrap())
        .collect()
}
