//! H58 proof driver: production policy/match modules, deterministic input facts.
#![forbid(unsafe_code)]
use allegiance_server::{
    data::research::{ResearchPlan, ResearchSettings},
    rules::{
        matchplay::{Match, Output, Player, Side, Station},
        showcase::*,
    },
    wire::{extensions::TimescaleUpdate, frame},
    world::Stage,
};
use serde_json::{Value, json};
#[path = "aux_oracle.rs"] // not aux.rs: AUX is a reserved file name on Windows (checkout fails)
mod aux;
use std::fmt::Write;
fn flag(v: &Value, key: &str, default: bool) -> bool {
    v[key].as_bool().unwrap_or(default)
}
fn num(v: &Value, key: &str, default: f64) -> f64 {
    v[key].as_f64().unwrap_or(default)
}
fn integer(v: &Value, key: &str, default: i64) -> i64 {
    v[key].as_i64().unwrap_or(default)
}
fn bits(v: &Value) -> f32 {
    f32::from_bits(u32::from_str_radix(v.as_str().unwrap(), 16).unwrap())
}
fn hex(bytes: &[u8]) -> String {
    let mut s = String::new();
    for b in bytes {
        write!(s, "{b:02x}").unwrap();
    }
    s
}
fn config(v: &Value) -> Config {
    let s = &v["showcase"];
    let l = &v["liveSettings"];
    Config {
        tech_mode: s["techMode"].as_str().unwrap_or("unlocked").into(),
        income_multiplier: num(s, "incomeMultiplier", 1.),
        research_time_scale: num(s, "researchTimeScale", 1.),
        finale_timeout_seconds: num(s, "finaleTimeoutSeconds", 300.),
        match_cap_seconds: num(s, "matchCapSeconds", 3600.),
        loop_plans: flag(s, "loopResearchPlans", false),
        station_kills_decide_deadline: flag(s, "stationKillsDecideDeadline", false),
        debug: flag(l, "debugMode", false),
        harness: Harness {
            enabled: flag(&l["testHarness"], "enabled", false),
            prefix: l["testHarness"]["characterNamePrefix"]
                .as_str()
                .unwrap_or("mcp-")
                .into(),
            secret: l["testHarness"]["secret"].as_str().map(str::to_owned),
            money: integer(&l["testHarness"], "money", 0) as i32,
            ignore_tech: flag(&l["testHarness"], "ignoreTechGate", true),
            ignore_tech_explicit: l["testHarness"].get("ignoreTechGate").is_some(),
        },
        unlock: Unlock {
            enabled: flag(&l["testUnlock"], "enabled", false),
            money: integer(&l["testUnlock"], "money", 0) as i32,
            all_tech: flag(&l["testUnlock"], "allTech", true),
            all_tech_explicit: l["testUnlock"].get("allTech").is_some(),
        },
        ..Config::default()
    }
}
fn plan_value(p: &ResearchPlan) -> Value {
    use base64::Engine;
    json!({"schemaVersion":p.schema_version,"core":p.core,"coreVersion":p.core_version,"civId":p.civ_id,"name":p.name,
        "steps":p.steps.as_ref().map(|steps| steps.iter().map(|s| s.as_ref().map(|s| json!({
            "action":s.action,"id":s.id,"name":s.name,"asteroidClass":s.asteroid_class,"waitSeconds":s.wait_seconds,
            "requiredTechs":s.required_techs.as_ref().map(|x|base64::engine::general_purpose::STANDARD.encode(x)),
            "expectedUnlocks":[]
        }))).collect::<Vec<_>>())})
}
fn briefing_value(b: Briefing<'_>) -> Value {
    json!({"epoch":b.epoch,"sideId":b.side,"plan":plan_value(b.plan),"settings":{
        "allowDevelopments":b.settings.allow_developments,"allowShipyardPath":b.settings.allow_shipyard_path,
        "allowExpansionPath":b.settings.allow_expansion_path,"allowTacticalPath":b.settings.allow_tactical_path,
        "allowSupremacyPath":b.settings.allow_supremacy_path,"initialMinersPerTeam":b.settings.initial_miners_per_team},
        "incomeMultiplier":b.income_multiplier,"techMode":b.tech_mode,"researchTimeScale":b.research_time_scale,
        "loop":b.loop_plans,"completedDevelopments":b.completed_developments().collect::<Vec<_>>()})
}
fn run(test: &Value) -> Vec<Value> {
    let mut c = config(test);
    c.resolve(&[("Public policy fixture", true)]).unwrap();
    let facts = &test["facts"];
    let sides: Vec<_> = facts["sides"]
        .as_array()
        .unwrap()
        .iter()
        .map(|v| {
            let mut side = Side::new(integer(v, "id", 0) as i16, v["name"].as_str().unwrap());
            side.civ = integer(v, "civ", 0) as i16;
            side.color = std::array::from_fn(|i| bits(&v["color"][i]));
            side.conquest = integer(v, "conquest", 0) as u8;
            side.territory = integer(v, "territory", 0) as u8;
            side.players = 1;
            side
        })
        .collect();
    let stations: Vec<_> = facts["stations"]
        .as_array()
        .unwrap()
        .iter()
        .map(|v| Station {
            instance: integer(v, "instance", 0) as u64,
            id: integer(v, "id", 0) as i16,
            side: integer(v, "side", 0) as i16,
            sector: 0,
            name: v["name"].as_str().unwrap().into(),
            sector_name: "Public".into(),
            flag: true,
            restart: true,
            dead: false,
            registered: true,
        })
        .collect();
    let players = (0..sides.len())
        .map(|i| Player::new(700 + i as u32, format!("Pilot {i}"), Some(i as i16)))
        .collect();
    let mut m = Match::new(
        sides,
        stations,
        1,
        players,
        facts["constants"]
            .as_array()
            .unwrap()
            .iter()
            .map(bits)
            .collect(),
    );
    m.stage = Stage::Started;
    m.goals.kills = 32767;
    m.goals.duration = num(test, "duration", 0.) as f32;
    let game = Game {
        player_created: flag(test, "playerCreated", false),
        lan: flag(test, "lan", false),
        skirmish: flag(test, "skirmish", false),
    };
    let mut s = Showcase::new("0123456789abcdef0123456789abcdef".into(), &c, game);
    s.apply(&c, &mut m);
    // P387's boot-only request feeds the existing H52 countdown path. The
    // production C# Boot observed these fields before fixture peers were seated.
    m.stage = Stage::NotStarted;
    if c.debug {
        m.start_countdown(
            0.,
            allegiance_server::rules::rotation::BRIEFING_COUNTDOWN_SECONDS as f32,
            &mut |_: Output<'_>| {},
        );
    }
    assert_eq!(
        match m.stage {
            Stage::NotStarted => 0,
            Stage::Starting => 1,
            Stage::Started => 2,
            Stage::Over => 3,
        },
        facts["bootStage"].as_i64().unwrap(),
        "debug boot stage drift"
    );
    assert_eq!(
        m.start_deadline,
        facts["bootStart"].as_f64(),
        "debug briefing deadline drift"
    );
    m.stage = Stage::Started;
    m.start_deadline = None;
    assert_eq!(
        m.goals.duration.to_bits(),
        bits(&facts["duration"]).to_bits(),
        "boot cap differs"
    );
    let mut o = Objectives::default();
    o.peers = (0..m.sides.len())
        .map(|i| Peer::new(700 + i as u32))
        .collect();
    o.geometry = facts["stations"]
        .as_array()
        .unwrap()
        .iter()
        .map(|v| Geometry {
            instance: integer(v, "instance", 0) as u64,
            cluster: integer(v, "cluster", 0) as i16,
            position: std::array::from_fn(|i| bits(&v["position"][i])),
        })
        .collect();
    let plans: Vec<_> = facts["plans"]
        .as_array()
        .unwrap()
        .iter()
        .map(|v| ResearchPlan::parse(&v.to_string(), "public input").unwrap())
        .collect();
    let settings = ResearchSettings {
        initial_miners_per_team: 0,
        ..ResearchSettings::default()
    };
    let mut developments: Vec<Vec<Development>> = facts["initialCompleted"]
        .as_array()
        .unwrap()
        .iter()
        .map(|v| {
            v.as_array()
                .unwrap()
                .iter()
                .map(|id| Development {
                    id: Some(id.as_i64().unwrap() as i16),
                    completed: true,
                })
                .collect()
        })
        .collect();
    let mut clock = Clock::new(0., num(test, "timeScale", 1.), true);
    let mut winner = -2i16;
    let mut reason = String::new();
    let mut registered = true;
    let mut rows = Vec::new();
    for (step, a) in test["steps"].as_array().unwrap().iter().enumerate() {
        let op = a["op"].as_str().unwrap();
        let mut packets = Vec::<Value>::new();
        match op {
            "pause" => {
                if clock.set_paused(flag(a, "value", false)).unwrap() {
                    let msg = TimescaleUpdate {
                        scale_x1000: ((clock.scale() as f32) * 1000.).round_ties_even() as u32,
                    };
                    let mut body = [0; 8];
                    msg.encode(&mut body).unwrap();
                    let mut packet = [0; 12];
                    frame::pack_into(&[&body], &mut packet).unwrap();
                    for p in &m.players {
                        packets.push(json!({"peer":p.connection,"hex":hex(&packet)}));
                    }
                }
            }
            "arm" => {
                if !clock.paused() {
                    let peer = integer(a, "peer", 0) as usize;
                    s.arm(
                        &c,
                        &m,
                        clock.now,
                        Request {
                            in_mission: peer < m.players.len(),
                            seated_side: m.players.get(peer).and_then(|p| p.side),
                            winner: integer(a, "winner", 0) as i16,
                            epoch: a["epoch"]
                                .as_str()
                                .unwrap_or("0123456789abcdef0123456789abcdef"),
                        },
                    );
                }
            }
            "tick" => {
                if let Some(now) = clock.advance(num(a, "dt", 1.))
                    && registered
                {
                    let mut sink = |event: Output<'_>| {
                        if let Output::Publish { connection, packet } = event {
                            packets.push(json!({"peer":connection,"hex":hex(packet)}));
                        }
                    };
                    s.advance_countdown(&mut m, now, &mut sink);
                    s.advance_finale(&mut m, now, true, &mut sink);
                    if m.stage == Stage::Over {
                        winner = m.winner.unwrap_or(-1);
                        reason = m.reason.clone();
                        registered = false;
                    } else {
                        o.advance(&m, s.finale(), now, |p, b| {
                            packets.push(json!({"peer":p,"hex":hex(b)}))
                        });
                    }
                }
            }
            "kill" => m.sides[integer(a, "side", 0) as usize].kills = integer(a, "kills", 0) as i16,
            "active" => m.sides[integer(a, "side", 0) as usize].active = flag(a, "value", false),
            "remove" => m.stations[integer(a, "station", 0) as usize].registered = false,
            "complete" => {
                let side = integer(a, "side", 0) as usize;
                developments[side].push(Development {
                    id: Some(facts["firstDevelopment"][side].as_i64().unwrap() as i16),
                    completed: flag(a, "value", true),
                });
            }
            "briefing" => {
                let side = integer(a, "side", 0) as usize;
                let b = c
                    .briefing(
                        &s.epoch,
                        side as i16,
                        Some(&plans[side]),
                        &settings,
                        &developments[side],
                    )
                    .unwrap();
                packets.push(json!({"peer":700+side,"briefing":briefing_value(b)}));
            }
            "lanEnd" => {
                let peers: Vec<_> = (0..m.players.len())
                    .map(|i| (700 + i as u32, 300 + i as i16))
                    .collect();
                end_lan(game.lan, false, &peers, |p, b| {
                    packets.push(json!({"peer":p,"hex":hex(b)}))
                });
            }
            "snapshot" => {}
            _ => panic!("unknown operation {op}"),
        }
        let briefings: Vec<_> = (0..m.sides.len())
            .map(|i| {
                briefing_value(
                    c.briefing(
                        &s.epoch,
                        i as i16,
                        Some(&plans[i]),
                        &settings,
                        &developments[i],
                    )
                    .unwrap(),
                )
            })
            .collect();
        let incomes: Vec<_> = (0..m.sides.len())
            .map(|i| {
                income(
                    bits(&facts["baseIncome"]),
                    bits(&facts["sides"][i]["bonus"]),
                    7 * m
                        .stations
                        .iter()
                        .filter(|s| s.registered && s.side == i as i16)
                        .count() as i64,
                    c.income_multiplier,
                )
            })
            .collect();
        rows.push(json!({"scenario":test["name"],"step":step,"op":op,"now":clock.now,"paused":clock.paused(),"scale":clock.scale(),
            "preset":s.preset,"stage":match m.stage {Stage::NotStarted=>0,Stage::Starting=>1,Stage::Started=>2,Stage::Over=>3},
            "deadline":s.finale().map(|f|f.deadline),"winner":winner,"reason":reason,"draws":[0,0],"cap":s.effective_cap(&c,&m),
            "endurance":lifepod_endurance(c.debug,test["liveSettings"]["lifepodEnduranceSeconds"].as_f64()),"income":incomes,"sides":m.sides.iter().map(|s|json!({"id":s.id,"kills":s.kills,"deaths":s.deaths,"active":s.active})).collect::<Vec<_>>(),"briefing":briefings,"objective":o.peers.iter().filter(|p|!p.notice().is_empty()).map(|p|json!({"peer":p.connection,"hex":hex(p.notice())})).collect::<Vec<_>>(),"packets":packets,"nextMatch":null}));
    }
    rows
}
fn main() {
    let args: Vec<_> = std::env::args().collect();
    let path = args.last().expect("showcase_oracle <input.json>");
    let root: Value = serde_json::from_slice(&std::fs::read(path).unwrap()).unwrap();
    if args.get(1).is_some_and(|s| s == "aux") {
        println!("{}", aux::run(&root));
        return;
    }
    let result: Vec<_> = root["cases"]
        .as_array()
        .unwrap()
        .iter()
        .flat_map(run)
        .collect();
    println!("{}", serde_json::to_string(&result).unwrap());
}
