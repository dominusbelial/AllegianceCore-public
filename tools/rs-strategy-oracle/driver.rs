//! RS-H59 offline strategy driver. Mirrors `Program.cs` field for field: the
//! same seeded scenarios, the same profile/choice/plan rows and the same
//! receipt/telemetry lines, with no tolerance anywhere.
use allegiance_server::data::catalog::StaticCore;
use allegiance_server::data::research::ResearchSettings;
use allegiance_server::rules::strategy::{
    self, Hit, HitKind, Kind, PortfolioSettings, Profile, ProfileSettings, SideCoverage,
    SideRuntime, Strategy, WorldFacts,
};
use serde_json::{Value, json};

/// Development probe (not part of the differential).
pub fn selftest(core: &StaticCore) {
    let identity = strategy::core_identity(core);
    println!("identity {identity}");
    let profile = Profile::get(core, &identity, 18, ProfileSettings::default()).unwrap();
    println!("profile routes={}", profile.routes.len());
    let opponent = Profile::get(core, &identity, 4, ProfileSettings::default()).unwrap();
    let choice = strategy::choose(
        core,
        &profile,
        &[opponent],
        999,
        &PortfolioSettings::default(),
        &identity,
    )
    .unwrap();
    println!(
        "choice hash={} primary={:?} counter={:?}",
        choice.input_hash,
        choice
            .primary
            .as_ref()
            .map(|c| (c.route.target.0.name(), c.route.target.1)),
        choice
            .counter
            .as_ref()
            .map(|c| (c.route.target.0.name(), c.route.target.1))
    );
}

pub fn run(core: &StaticCore, tape: &Value) -> String {
    let identity = strategy::core_identity(core);
    let mut out = serde_json::Map::new();
    out.insert("world".into(), tape["facts"].clone());
    out.insert("scenarios".into(), scenarios(core, tape, &identity));
    out.insert("receipt".into(), receipts(core, tape, &identity));
    serde_json::Value::Object(out).to_string() + "\n"
}

fn bits64(v: f64) -> String {
    format!("{:016x}", v.to_bits())
}
fn bits32(v: f32) -> String {
    format!("{:08x}", v.to_bits())
}
fn hex(bytes: &[u8]) -> String {
    bytes.iter().map(|b| format!("{b:02X}")).collect()
}
fn steps(list: &[(Kind, i16)]) -> Value {
    Value::Array(
        list.iter()
            .map(|(kind, id)| json!([kind.name(), id]))
            .collect(),
    )
}
fn settings_row(s: &ProfileSettings) -> Value {
    json!({
        "developments": s.developments, "shipyard": s.shipyard, "expansion": s.expansion,
        "tactical": s.tactical, "supremacy": s.supremacy, "miners": s.miners,
    })
}
fn profile_row(p: &Profile) -> Value {
    json!({
        "identity": p.core_identity,
        "version": p.core_version,
        "civ": p.civ,
        "name": p.name,
        "settings": settings_row(&p.settings),
        "startingStation": p.starting_station,
        "baseTechs": hex(&p.base_techs.0),
        "noDevTechs": hex(&p.no_development_techs.0),
        "startingTechs": hex(&p.starting_techs.0),
        "attributes": p.attributes.iter().map(|a| bits32(*a)).collect::<Vec<_>>(),
        "startingPurchases": p.starting_purchases.iter()
            .map(|u| json!([u.kind, u.id])).collect::<Vec<_>>(),
        "routes": p.routes.iter().map(|r| json!({
            "target": [r.target.0.name(), r.target.1],
            "funding": r.funding,
            "critical": bits64(r.critical_seconds),
            "serial": bits64(r.serial_seconds),
            "attributes": r.attributes.iter().map(|a| bits32(*a)).collect::<Vec<_>>(),
            "steps": steps(&r.steps),
        })).collect::<Vec<_>>(),
        "economy": {
            "paydayFactor": bits64(p.economy.payday_factor),
            "startingMoneyAddition": bits64(p.economy.starting_money_addition),
            "paydayInterval": bits64(p.economy.payday_interval),
            "basePayday": bits64(p.economy.base_payday),
            "oreCapacity": bits64(p.economy.ore_capacity),
            "oreValue": bits64(p.economy.ore_value),
            "miningRate": bits64(p.economy.mining_rate),
            "miningYield": bits64(p.economy.mining_yield),
            "miningCapacity": bits64(p.economy.mining_capacity),
            "developmentCost": bits64(p.economy.development_cost),
            "developmentTime": bits64(p.economy.development_time),
            "miners": p.economy.miners,
            "constructors": p.economy.constructors,
        },
    })
}
fn spike_row(s: &strategy::Spike) -> Value {
    json!({
        "duty": s.duty, "hull": s.hull, "station": s.station,
        "parts": s.parts.iter().map(|p| json!([p.id, p.mount, p.amount])).collect::<Vec<_>>(),
        "ships": s.ships, "crew": s.crew,
        "price": bits64(s.price), "travel": bits64(s.travel_seconds),
        "power": bits64(s.power), "cycle": bits64(s.ore_cycle_seconds),
    })
}
fn candidate_row(c: &strategy::Candidate) -> Value {
    json!({
        "id": c.id, "target": [c.route.target.0.name(), c.route.target.1],
        "score": bits64(c.score), "funding": c.route.funding,
        "critical": bits64(c.route.critical_seconds),
        "serial": bits64(c.route.serial_seconds),
        "steps": steps(&c.route.steps),
        "gains": [bits64(c.ship_gain), bits64(c.base_gain), bits64(c.economy_gain), bits64(c.support_gain)],
        "spikes": c.spikes.iter().map(spike_row).collect::<Vec<_>>(),
    })
}
fn choice_row(c: &strategy::Choice) -> Value {
    json!({
        "inputHash": c.input_hash,
        "draws": {
            "primary": c.draws.primary,
            "counter": c.draws.counter,
            "primaryClose": c.draws.primary_close,
            "counterClose": c.draws.counter_close,
        },
        "opponents": c.opponents,
        "assumptions": {
            "funding": bits64(c.assumptions.funding),
            "distance": bits64(c.assumptions.distance),
            "pilots": c.assumptions.pilots,
            "crewPerShip": c.assumptions.crew_per_ship,
            "window": bits64(c.assumptions.window),
            "researchTimeScale": bits64(c.assumptions.research_time_scale),
            "goals": c.assumptions.goals,
            "map": c.assumptions.map,
            "mapSeed": c.assumptions.map_seed,
        },
        "primary": c.primary.as_ref().map(candidate_row),
        "counter": c.counter.as_ref().map(candidate_row),
        "alternatives": c.alternatives.iter().map(candidate_row).collect::<Vec<_>>(),
        "counterAlternatives": c.counter_alternatives.iter().map(candidate_row).collect::<Vec<_>>(),
        "rejections": c.rejections,
    })
}
fn plan_row(p: &strategy::ExecutionPlan) -> Value {
    json!({
        "core": p.core, "coreVersion": p.core_version, "civ": p.civ_id, "name": p.name,
        "steps": p.steps.iter().map(|s| json!({
            "action": s.action.name(), "id": s.id, "name": s.name, "asteroid": s.asteroid_class,
        })).collect::<Vec<_>>(),
    })
}

fn scenarios(core: &StaticCore, tape: &Value, identity: &str) -> Value {
    let mut rows = Vec::new();
    for scenario in tape["scenarios"].as_array().expect("scenarios") {
        let civ = scenario["civ"].as_i64().unwrap() as i16;
        let seed = scenario["seed"].as_i64().unwrap();
        let settings = ProfileSettings {
            developments: scenario["settings"]["developments"]
                .as_bool()
                .unwrap_or(true),
            shipyard: scenario["settings"]["shipyard"].as_bool().unwrap_or(true),
            expansion: scenario["settings"]["expansion"].as_bool().unwrap_or(true),
            tactical: scenario["settings"]["tactical"].as_bool().unwrap_or(true),
            supremacy: scenario["settings"]["supremacy"].as_bool().unwrap_or(true),
            miners: scenario["settings"]["miners"].as_i64().unwrap_or(1) as i32,
        };
        let mut row = serde_json::Map::new();
        row.insert("name".into(), scenario["name"].clone());
        let result =
            (|| -> Result<(Profile, strategy::Choice, strategy::ExecutionPlan, bool, f64, i32), String> {
                let profile = Profile::get(core, identity, civ, settings)?;
                let opponent_ids: Vec<i16> = scenario["opponents"]
                    .as_array()
                    .map(|a| a.iter().map(|v| v.as_i64().unwrap() as i16).collect())
                    .unwrap_or_else(|| {
                        let mut ids: Vec<i16> = core
                            .civilizations
                            .rows()
                            .iter()
                            .map(|c| c.civilization_id)
                            .filter(|id| *id != civ)
                            .collect();
                        ids.sort_unstable();
                        ids
                    });
                let mut opponents = Vec::new();
                for id in opponent_ids {
                    opponents.push(Profile::get(core, identity, id, settings)?);
                }
                let options = PortfolioSettings {
                    research_time_scale: scenario["researchTimeScale"].as_f64().unwrap_or(1.0),
                    goals: scenario["goals"].as_str().unwrap_or("default").to_string(),
                    ..PortfolioSettings::default()
                };
                let choice = strategy::choose(core, &profile, &opponents, seed, &options, identity)?;
                let tree = strategy::Tree::new(core, civ, settings.research())
                    .ok_or_else(|| format!("civilization {civ} absent from core"))?;
                let plan = strategy::build_plan(
                    &tree,
                    &choice,
                    "PCore001",
                    scenario["coverageShare"].as_f64().unwrap_or(0.15),
                )?;
                let mut share = 0.0;
                let mut opening = 0;
                let ok = strategy::try_read(&plan, &mut share, &mut opening);
                Ok((profile, choice, plan, ok, share, opening))
            })();
        match result {
            Ok((profile, choice, plan, ok, share, opening)) => {
                row.insert("profile".into(), profile_row(&profile));
                row.insert("choice".into(), choice_row(&choice));
                row.insert("plan".into(), plan_row(&plan));
                row.insert(
                    "read".into(),
                    json!({"ok": ok, "share": bits64(share), "opening": opening}),
                );
            }
            Err(message) => {
                row.insert(
                    "error".into(),
                    json!(format!("System.IO.InvalidDataException: {message}")),
                );
                row.insert("read".into(), json!({"ok": false}));
            }
        }
        rows.push(Value::Object(row));
    }
    Value::Array(rows)
}

fn receipts(core: &StaticCore, tape: &Value, identity: &str) -> Value {
    let facts = &tape["facts"];
    let sides: Vec<(i16, i16, Vec<i16>)> = facts["sides"]
        .as_array()
        .unwrap()
        .iter()
        .map(|s| {
            (
                s["id"].as_i64().unwrap() as i16,
                s["civ"].as_i64().unwrap() as i16,
                s["homeSectors"]
                    .as_array()
                    .unwrap()
                    .iter()
                    .map(|v| v.as_i64().unwrap() as i16)
                    .collect(),
            )
        })
        .collect();
    let world = WorldFacts {
        match_no: facts["match"].as_i64().unwrap(),
        cookie: facts["cookie"].as_u64().unwrap() as u32,
        sides: sides.clone(),
    };
    let settings = ResearchSettings {
        allow_developments: facts["research"]["allowDevelopments"].as_bool().unwrap(),
        allow_shipyard_path: facts["research"]["allowShipyardPath"].as_bool().unwrap(),
        allow_expansion_path: facts["research"]["allowExpansionPath"].as_bool().unwrap(),
        allow_tactical_path: facts["research"]["allowTacticalPath"].as_bool().unwrap(),
        allow_supremacy_path: facts["research"]["allowSupremacyPath"].as_bool().unwrap(),
        initial_miners_per_team: facts["research"]["initialMinersPerTeam"].as_i64().unwrap() as i32,
    };
    let mut strategy = Strategy::new(
        true,
        facts["coreName"].as_str().unwrap().to_string(),
        facts["coverageShare"].as_f64().unwrap(),
        facts["researchTimeScale"].as_f64().unwrap(),
    );
    strategy
        .initialize(
            core,
            identity,
            &world,
            &settings,
            facts["nextFlush"].as_f64().unwrap(),
            facts["seed"].as_i64().unwrap() as i32,
            facts["map"].as_str().unwrap(),
            facts["mapSeed"].as_i64().map(|v| v as i32),
            facts["swapped"].as_bool().unwrap(),
            Some(facts["researchTimeScale"].as_f64().unwrap()),
            facts["goals"].as_str().unwrap(),
        )
        .expect("installed strategy");

    let mut ships: Vec<(u32, i16, i16)> = Vec::new();
    let mut coverage: Vec<SideCoverage> = sides
        .iter()
        .map(|(id, civ, _)| SideCoverage {
            side: *id,
            civ: *civ,
            ..SideCoverage::default()
        })
        .collect();
    let mut rows = Vec::new();
    let mut research = Vec::new();
    for (index, step) in tape["receipt"]["steps"]
        .as_array()
        .unwrap()
        .iter()
        .enumerate()
    {
        let op = step["op"].as_str().unwrap();
        let name = step["name"].as_str().unwrap_or(op);
        let mut lines: Vec<String> = Vec::new();
        match op {
            "ship" => ships.push((
                step["id"].as_u64().unwrap() as u32,
                step["side"].as_i64().unwrap() as i16,
                step["hull"].as_i64().unwrap() as i16,
            )),
            "skills" => {
                let side = step["side"].as_i64().unwrap() as i16;
                let skill = step["skill"].as_str().unwrap();
                let count = step["count"].as_i64().unwrap();
                let skill_index = strategy::SKILLS
                    .iter()
                    .position(|s| *s == skill)
                    .expect("known skill");
                let target = coverage.iter_mut().find(|c| c.side == side).unwrap();
                target.skills[skill_index] = count;
            }
            "inventory" => {
                let id = step["id"].as_u64().unwrap() as u32;
                let (_, side, hull) = *ships.iter().find(|s| s.0 == id).expect("ship");
                strategy.record_inventory(id, side, hull, &[], 0.0);
            }
            "event" => {
                let id = step["id"].as_u64().unwrap() as u32;
                let (_, side, hull) = *ships.iter().find(|s| s.0 == id).expect("ship");
                strategy.event(
                    side,
                    step["kind"].as_str().unwrap(),
                    step["key"].as_i64().unwrap() as i16,
                    hull,
                    step["amount"].as_f64().unwrap_or(1.0),
                    0.0,
                );
            }
            "damage" => {
                let id = step["id"].as_u64().unwrap() as u32;
                let (_, side, hull) = *ships.iter().find(|s| s.0 == id).expect("ship");
                strategy.record_damage(
                    side,
                    hull,
                    Some(side),
                    Hit {
                        kind: HitKind::Gun,
                        weapon_kind: HitKind::None,
                        source_id: 33,
                    },
                    2,
                    100.5,
                    40.25,
                );
            }
            "ore" => {
                let id = step["id"].as_u64().unwrap() as u32;
                let (_, side, _) = *ships.iter().find(|s| s.0 == id).expect("ship");
                strategy.record_ore(
                    side,
                    step["ore"].as_f64().unwrap(),
                    step["proceeds"].as_f64().unwrap(),
                );
            }
            "payday" => strategy.record_payday(
                step["side"].as_i64().unwrap() as i16,
                step["income"].as_f64().unwrap(),
            ),
            "station" => {
                let side = step["side"].as_i64().unwrap() as i16;
                let killer = step["ship"]
                    .as_u64()
                    .and_then(|id| ships.iter().find(|s| s.0 == id as u32).map(|s| s.1));
                strategy.record_station(side, killer);
            }
            "flush" => {
                let runtime: Vec<SideRuntime> = coverage
                    .iter()
                    .map(|c| SideRuntime {
                        coverage: *c,
                        miners: 0,
                        ore_aboard: 0.0,
                    })
                    .collect();
                lines.extend(strategy.flush(
                    core,
                    &world,
                    step["now"].as_f64().unwrap(),
                    step["final"].as_bool().unwrap_or(false),
                    true,
                    &runtime,
                ));
            }
            "research" => {
                let side = step["side"].as_i64().unwrap() as i16;
                let civ = sides.iter().find(|s| s.0 == side).unwrap().1;
                let tech = step["tech"].as_i64().unwrap() as i16;
                let development = core.developments.get(tech).expect("development");
                let civ_name = core.civilizations.get(civ).expect("civ").name.text();
                lines.extend(strategy.research_done(
                    &world,
                    side,
                    civ,
                    &civ_name,
                    tech,
                    &development.name.text(),
                    step["now"].as_f64().unwrap(),
                ));
            }
            "summary" => {
                let pairs: Vec<(i16, i16)> = sides.iter().map(|s| (s.0, s.1)).collect();
                lines.extend(
                    strategy
                        .research_summary(&pairs, step["match"].as_i64().unwrap_or(world.match_no)),
                );
            }
            other => panic!("unknown receipt op {other}"),
        }
        for line in lines {
            let row = json!({"op": index, "name": name, "line": line});
            if line.starts_with("[research-done]")
                || line.starts_with("[research] ")
                || line.starts_with("[civ-strategy] {\"kind\":\"research\"")
            {
                research.push(row);
            } else {
                rows.push(row);
            }
        }
    }
    json!({"rows": rows, "research": research})
}
