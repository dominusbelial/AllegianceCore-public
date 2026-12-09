//! Independent Rust driver: input facts only, production matchplay entrypoints.
use allegiance_server::rules::matchplay::StationEvent;
use allegiance_server::{
    rules::matchplay::{Goals, Match, Output, Player, Policy, Score, Side, Station},
    world::Stage,
};
use serde_json::Value;
use std::fmt::Write as _;

fn f(v: &Value) -> f32 {
    f32::from_bits(u32::from_str_radix(v.as_str().unwrap(), 16).unwrap())
}
fn d(v: &Value) -> f64 {
    f64::from_bits(u64::from_str_radix(v.as_str().unwrap(), 16).unwrap())
}
fn i(v: &Value) -> i16 {
    v.as_i64().unwrap() as i16
}
fn flag(v: &Value, default: bool) -> bool {
    v.as_bool().unwrap_or(default)
}
fn stage(v: i64) -> Stage {
    match v {
        0 => Stage::NotStarted,
        1 => Stage::Starting,
        2 => Stage::Started,
        _ => Stage::Over,
    }
}
fn stage_i(v: Stage) -> i32 {
    match v {
        Stage::NotStarted => 0,
        Stage::Starting => 1,
        Stage::Started => 2,
        Stage::Over => 3,
    }
}
fn hex(bytes: &[u8]) -> String {
    let mut s = String::with_capacity(bytes.len() * 2);
    for b in bytes {
        write!(s, "{b:02x}").unwrap();
    }
    s
}
fn set_score(score: &mut Score, v: &Value) {
    for (name, value) in v.as_object().unwrap() {
        match name.as_str() {
            "Kills" => score.kills = value.as_i64().unwrap() as i32,
            "Deaths" => score.deaths = value.as_i64().unwrap() as i32,
            "Ejections" => score.ejections = value.as_i64().unwrap() as i32,
            "Rescues" => score.rescues = value.as_i64().unwrap() as i32,
            "Assists" => score.assists = value.as_i64().unwrap() as i32,
            "WarpsSpotted" => score.warps = value.as_i64().unwrap() as i32,
            "AsteroidsSpotted" => score.asteroids = value.as_i64().unwrap() as i32,
            "TechsRecovered" => score.techs = value.as_i64().unwrap() as i32,
            "HighValueTargetsSpotted" => score.high_value = value.as_i64().unwrap() as i32,
            "Flags" => score.flags = value.as_i64().unwrap() as i32,
            "Artifacts" => score.artifacts = value.as_i64().unwrap() as i32,
            "MinerKills" => score.miner_kills = f(value),
            "BuilderKills" => score.builder_kills = f(value),
            "LayerKills" => score.layer_kills = f(value),
            "CarrierKills" => score.carrier_kills = f(value),
            "PlayerKills" => score.player_kills = f(value),
            "BaseKills" => score.base_kills = f(value),
            "BaseCaptures" => score.base_captures = f(value),
            "Repair" => score.repair = f(value),
            "TimePlayed" => score.time_played = f(value),
            "RankRatio" => score.rank_ratio = f(value),
            "Score" => score.value = f(value),
            "TimeCommanded" => score.time_commanded = f(value),
            "Win" => score.win = flag(value, false),
            "CommandCredit" => score.command_credit = flag(value, false),
            "CommandWin" => score.command_win = flag(value, false),
            "CommandLose" => score.command_lose = flag(value, false),
            _ => panic!("unknown score field {name}"),
        }
    }
}
pub fn build(tape: &Value) -> Match {
    let facts = &tape["facts"];
    let sides = facts["sides"]
        .as_array()
        .unwrap()
        .iter()
        .map(|s| {
            let mut side = Side::new(i(&s["id"]), s["name"].as_str().unwrap());
            side.civ = i(&s["civ"]);
            side.color = std::array::from_fn(|n| f(&s["color"][n]));
            side.conquest = s["conquest"].as_u64().unwrap() as u8;
            side.territory = s["territory"].as_u64().unwrap() as u8;
            side
        })
        .collect();
    let stations = facts["stations"]
        .as_array()
        .unwrap()
        .iter()
        .enumerate()
        .map(|(index, s)| Station {
            instance: index as u64,
            id: i(&s["id"]),
            side: i(&s["side"]),
            sector: s["sector"].as_u64().unwrap() as usize,
            name: s["name"].as_str().unwrap().to_owned(),
            sector_name: facts["sectors"][s["sector"].as_u64().unwrap() as usize]["name"]
                .as_str()
                .unwrap()
                .to_owned(),
            flag: flag(&s["flag"], false),
            restart: flag(&s["restart"], false),
            dead: false,
            registered: true,
        })
        .collect();
    let players = tape["players"]
        .as_array()
        .unwrap()
        .iter()
        .map(|p| {
            let mut player = Player::new(
                p["connection"].as_u64().unwrap() as u32,
                p["name"].as_str().unwrap(),
                p["side"].as_i64().map(|n| n as i16),
            );
            player.rank = p["rank"].as_i64().unwrap_or(0) as i16;
            player.in_scope = flag(&p["inScope"], true);
            player.connected = flag(&p["connected"], true);
            if !p["connectTime"].is_null() {
                player.connect_time = d(&p["connectTime"]);
            }
            if !p["repair"].is_null() {
                player.ship_repair = f(&p["repair"]);
            }
            if !p["career"].is_null() {
                player.career = f(&p["career"]);
            }
            if !p["score"].is_null() {
                set_score(&mut player.score, &p["score"]);
            }
            if !p["commandStart"].is_null() {
                player.score.commanding = true;
                player.score.command_start = d(&p["commandStart"]);
            }
            player
        })
        .collect();
    let fc = facts["constants"]
        .as_array()
        .unwrap()
        .iter()
        .map(f)
        .collect();
    let mut m = Match::new(
        sides,
        stations,
        facts["sectors"].as_array().unwrap().len(),
        players,
        fc,
    );
    // Boot's default AllowEmptyTeams (and fixture setup) are explicit policies.
    m.policy = Policy {
        allow_empty: true,
        start_allow_empty: true,
        ..Policy::default()
    };
    m.goals = Goals::default();
    let mut now = 0.0;
    if !tape["setup"].is_null() {
        apply(&mut m, &tape["setup"], &mut now);
    }
    m
}
fn apply(m: &mut Match, s: &Value, now: &mut f64) {
    if let Some(st) = s["stage"].as_i64() {
        m.stage = stage(st);
    }
    if !s["now"].is_null() {
        *now = d(&s["now"]);
    }
    if !s["countdownStart"].is_null() {
        m.countdown_start = d(&s["countdownStart"]);
    }
    if let Some(goals) = s["goals"].as_object() {
        for (name, v) in goals {
            match name.as_str() {
                "ConquestPercentage" => m.goals.conquest = i(v),
                "TerritoryPercentage" => m.goals.territory = i(v),
                "TeamKills" => m.goals.kills = i(v),
                "Flags" => m.goals.flags = i(v),
                "Artifacts" => m.goals.artifacts = i(v),
                "TeamMoney" => m.goals.money = f(v),
                "GameLengthSeconds" => m.goals.duration = f(v),
                _ => panic!("goal {name}"),
            }
        }
    }
    if let Some(policy) = s["policy"].as_object() {
        for (name, v) in policy {
            match name.as_str() {
                "training" => m.policy.training = flag(v, false),
                "allowEmpty" => m.policy.allow_empty = flag(v, false),
                "startAllowEmpty" => m.policy.start_allow_empty = flag(v, false),
                "showcase" => m.policy.showcase = flag(v, false),
                "debug" => m.policy.debug = flag(v, false),
                _ => panic!("policy {name}"),
            }
        }
    }
    if let Some(updates) = s["sides"].as_array() {
        for u in updates {
            let side = m.sides.iter_mut().find(|s| s.id == i(&u["id"])).unwrap();
            for (name, v) in u.as_object().unwrap() {
                match name.as_str() {
                    "id" => (),
                    "Active" => side.active = flag(v, false),
                    "AllyGroup" => side.ally = v.as_i64().map(|n| n as i16),
                    "ConquestPercent" => side.conquest = v.as_u64().unwrap() as u8,
                    "TerritoryCount" => side.territory = v.as_u64().unwrap() as u8,
                    "Kills" => side.kills = i(v),
                    "Deaths" => side.deaths = i(v),
                    "Ejections" => side.ejections = i(v),
                    "BaseKills" => side.base_kills = i(v),
                    "BaseCaptures" => side.base_captures = i(v),
                    "Flags" => side.flags = i(v),
                    "Artifacts" => side.artifacts = i(v),
                    "moneyCompleted" => side.money_completed = flag(v, false),
                    "moneyMs" => side.money_milliseconds = v.as_i64().unwrap(),
                    "stationKills" => side.station_kills = v.as_i64().unwrap() as i32,
                    _ => panic!("side {name}"),
                }
            }
        }
    }
    if let Some(updates) = s["stations"].as_array() {
        for u in updates {
            let st = m.stations.iter_mut().find(|s| s.id == i(&u["id"])).unwrap();
            if !u["side"].is_null() {
                st.side = i(&u["side"]);
            }
            if flag(&u["remove"], false) {
                st.registered = false;
            }
            if !u["dead"].is_null() {
                st.dead = flag(&u["dead"], false);
            }
        }
    }
    if let Some(replacement) = s.get("replaceStation") {
        let index = m
            .stations
            .iter()
            .position(|st| st.id == i(&replacement["id"]))
            .unwrap();
        m.stations[index].registered = false;
        let mut successor = m.stations[index].clone();
        successor.instance = m.stations.iter().map(|s| s.instance).max().unwrap() + 1;
        successor.registered = true;
        successor.dead = false;
        successor.side = i(&replacement["side"]);
        m.stations.push(successor);
    }
    if let Some(updates) = s["players"].as_array() {
        for u in updates {
            let p = &mut m.players[u["index"].as_u64().unwrap() as usize];
            if let Some(v) = u.get("side") {
                p.side = v.as_i64().map(|n| n as i16);
            }
            if !u["score"].is_null() {
                set_score(&mut p.score, &u["score"]);
            }
        }
    }
    for side in &mut m.sides {
        side.players = m
            .players
            .iter()
            .filter(|p| p.connected && p.in_scope && p.side == Some(side.id))
            .count();
    }
}
fn assert_sideout(m: &mut Match, s: &Value) {
    if let Some(facts) = s["sideoutFacts"].as_array() {
        for fact in facts {
            let id = i(&fact["id"]);
            let value = allegiance_server::rules::loss::SideOutFact {
                active: flag(&fact["active"], false),
                has_restart_base: flag(&fact["hasRestartBase"], false),
            };
            assert_eq!(
                m.should_deactivate(id),
                m.should_deactivate_from_fact(id, value),
                "H51 restart fact"
            );
            m.apply_side_out(id, value);
        }
    }
}

pub fn run(input: &Value) -> String {
    let mut out = String::new();
    for tape in input["cases"].as_array().unwrap() {
        let mut m = build(tape);
        let label = tape["name"].as_str().unwrap();
        let mut now = tape["setup"]["now"]
            .as_str()
            .map(|_| d(&tape["setup"]["now"]))
            .unwrap_or(0.0);
        let mut winner = -1;
        let mut reason = String::new();
        for (step, s) in tape["steps"].as_array().unwrap().iter().enumerate() {
            apply(&mut m, s, &mut now);
            assert_sideout(&mut m, s);
            m.policy.station_kills_deadline = flag(&s["stationCriterion"], false);
            let old: Vec<_> = m.sides.iter().map(|s| (s.conquest, s.territory)).collect();
            let st = m.stations_decision(None);
            for (side, (conquest, territory)) in m.sides.iter_mut().zip(old) {
                side.conquest = conquest;
                side.territory = territory;
            }
            let p = m.prosperity_artifacts();
            let f = m.flags_kills();
            let c = m.countdown(now, flag(&s["deadline"], false));
            writeln!(
                out,
                "{label}|{step}|predicates|{}|{}|{}|{}|{}|{}|{}|{}",
                st.winner.unwrap_or(-1),
                u8::from(st.changed),
                p.winner.unwrap_or(-1),
                f.winner.unwrap_or(-1),
                u8::from(c.expired),
                c.winner.unwrap_or(-1),
                c.criterion.name(),
                m.alliance_winner().unwrap_or(-1)
            )
            .unwrap();
            let mut packets = Vec::new();
            let mut sink = |e: Output<'_>| {
                if let Output::Publish { connection, packet } = e {
                    // Decode only to freeze the observed result, just as C#'s send seam.
                    if u16::from_le_bytes([packet[2], packet[3]]) == 62 {
                        let go = allegiance_server::wire::messages_036_069::GameOver::decode(
                            &packet[..u16::from_le_bytes([packet[0], packet[1]]) as usize],
                        )
                        .unwrap();
                        winner = go.side_winner;
                        // C# reason is Unicode before encoding; ordinary fixtures ASCII/Latin1.
                        reason = go
                            .gameover_message()
                            .iter()
                            .map(|b| char::from(*b))
                            .collect();
                    }
                    packets.push((connection, packet.to_vec()));
                }
            };
            let mode = s["mode"].as_str().unwrap();
            match mode {
                "stations" => {
                    let event = s.get("event");
                    let station = event.map(|e| {
                        m.stations
                            .iter()
                            .find(|st| st.id == i(&e["station"]))
                            .unwrap()
                            .clone()
                    });
                    let player = event.and_then(|e| e["player"].as_u64()).map(|n| n as usize);
                    let pilot = player.map(|i| m.players[i].name.clone());
                    let launcher_side = player.and_then(|i| m.players[i].side);
                    let context = event.map(|e| StationEvent {
                        station: station.as_ref().unwrap(),
                        launcher_side,
                        pilot_name: pilot.as_deref(),
                        launcher_ship: player.map(|i| 300 + i as i16),
                        captured: flag(&e["captured"], false),
                        built: flag(&e["built"], false),
                    });
                    let excluded = s["excluded"].as_i64().map(|id| {
                        m.stations
                            .iter()
                            .find(|st| st.id == id as i16)
                            .unwrap()
                            .instance
                    });
                    m.resolve_stations(now, excluded, context, &mut sink);
                }
                "prosperity" => {
                    m.resolve_prosperity_artifacts(now, &mut sink);
                }
                "flags" => {
                    m.resolve_flags_kills(now, &mut sink);
                }
                "countdown" => {
                    m.resolve_countdown(now, flag(&s["deadline"], false), &mut sink);
                }
                "inactive" => {
                    m.resolve_inactive(now, false, &mut sink);
                }
                "deactivated" => {
                    m.resolve_inactive(now, true, &mut sink);
                }
                "declare" => {
                    let id = i(&s["winner"]);
                    m.declare(
                        now,
                        (id != -1).then_some(id),
                        s["reason"].as_str().unwrap(),
                        &mut sink,
                    );
                }
                "sideonly" => {
                    let targets: Vec<_> = s["targets"]
                        .as_array()
                        .unwrap()
                        .iter()
                        .map(|v| v.as_u64().unwrap() as u32)
                        .collect();
                    let id = i(&s["winner"]);
                    m.side_only_result(
                        now,
                        (id != -1).then_some(id),
                        s["reason"].as_str().unwrap(),
                        &targets,
                        &mut sink,
                    );
                }
                "start" => {
                    m.start_countdown(
                        now,
                        f32::from_bits(
                            u32::from_str_radix(s["seconds"].as_str().unwrap(), 16).unwrap(),
                        ),
                        &mut sink,
                    );
                }
                "advance" => {
                    m.advance_start(now, &mut sink);
                }
                "populate" => m.initialize_goal_rankings(),
                "unlist" | "tick" => (),
                _ => panic!("mode {mode}"),
            }
            writeln!(
                out,
                "{label}|{step}|result|{}|{winner}|{}|{}|{:016x}|{}",
                stage_i(m.stage),
                hex(reason.as_bytes()),
                u8::from(m.scores_finalized),
                m.countdown_start.to_bits(),
                m.start_deadline
                    .map(|t| format!("{:016x}", t.to_bits()))
                    .unwrap_or_else(|| "-".to_owned())
            )
            .unwrap();
            for side in &m.sides {
                writeln!(
                    out,
                    "{label}|{step}|side|{}|{}|{}|{}|{}|{}|{}",
                    side.id,
                    u8::from(side.active),
                    side.conquest,
                    side.territory,
                    side.kills,
                    side.deaths,
                    u8::from(m.should_deactivate(side.id))
                )
                .unwrap();
            }
            writeln!(
                out,
                "{label}|{step}|lastbases|{}",
                m.last_restart_bases()
                    .map(|i| i.to_string())
                    .collect::<Vec<_>>()
                    .join(",")
            )
            .unwrap();
            for (i, p) in m.players.iter().enumerate() {
                let s = p.score;
                writeln!(
                    out,
                    "{label}|{step}|score|{i}|{:08x}|{:08x}|{:08x}|{}|{}|{}|{}|{:08x}",
                    s.value.to_bits(),
                    s.time_played.to_bits(),
                    s.rank_ratio.to_bits(),
                    u8::from(s.win),
                    u8::from(s.command_credit),
                    u8::from(s.command_win),
                    u8::from(s.command_lose),
                    s.time_commanded.to_bits()
                )
                .unwrap();
            }
            for (conn, packet) in packets {
                writeln!(out, "{label}|{step}|packet|{conn}|{}", hex(&packet)).unwrap();
            }
            let draws = s["upstreamDraws"]
                .as_array()
                .map(|v| v.iter().map(|n| n.as_u64().unwrap()).collect::<Vec<_>>())
                .unwrap_or_else(|| vec![0, 0, 0]);
            writeln!(
                out,
                "{label}|{step}|draws|{}|{}|{}",
                draws[0], draws[1], draws[2]
            )
            .unwrap();
        }
    }
    out
}

pub fn benchmark(input: &Value) {
    let mut m = build(&input["cases"][0]);
    let mut batch = || {
        std::hint::black_box(m.stations_decision(None));
        std::hint::black_box(m.prosperity_artifacts());
        std::hint::black_box(m.flags_kills());
        std::hint::black_box(m.countdown(61.0, false));
    };
    for _ in 0..10000 {
        batch();
    }
    let start = std::time::Instant::now();
    for _ in 0..200000 {
        batch();
    }
    println!(
        "{{\"batches\":200000,\"elapsedNs\":{}}}",
        start.elapsed().as_nanos()
    );
}
