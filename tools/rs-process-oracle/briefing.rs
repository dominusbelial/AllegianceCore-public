//! Cold differential driver: the real process producer and H58 plan view.
use allegiance_server::{
    data::research::{ResearchPlan, ResearchSettings},
    rules::showcase::{Config, Development},
    server::briefing::{self, Mission},
};
use serde_json::{Value, json};
use std::{fs, io};
fn s(v: &Value, name: &str) -> String {
    v[name].as_str().unwrap_or("").into()
}
fn b(v: &Value, name: &str) -> bool {
    v[name].as_bool().unwrap_or(false)
}
fn i(v: &Value, name: &str) -> i32 {
    v[name].as_i64().unwrap_or(0) as i32
}
fn f(v: &Value, name: &str, default: f64) -> f64 {
    v[name].as_f64().unwrap_or(default)
}
fn hex(bytes: &[u8]) -> String {
    bytes.iter().map(|v| format!("{v:02x}")).collect()
}
fn main() -> io::Result<()> {
    let source: Value =
        serde_json::from_slice(&fs::read(std::env::args().nth(1).expect("briefing input"))?)?;
    let mut rows = Vec::new();
    for input in source.as_array().expect("scenario array") {
        let v = &input["value"];
        let (payload, wire) = if input["kind"] == "mission" {
            let value = Mission {
                side_name: s(v, "sideName"),
                civ_name: s(v, "civName"),
                civ_icon_name: s(v, "civIconName"),
                briefing_text: s(v, "briefingText"),
                civ_list: v["civList"]
                    .as_array()
                    .into_iter()
                    .flatten()
                    .map(|s| s.as_str().unwrap().into())
                    .collect(),
                no_win: b(v, "noWin"),
                conquest: b(v, "conquest"),
                conquest_percent: i(v, "conquestPercent"),
                artifacts: b(v, "artifacts"),
                artifact_goal: i(v, "artifactGoal"),
                flags: b(v, "flags"),
                flags_goal: i(v, "flagsGoal"),
                deathmatch: b(v, "deathmatch"),
                kill_limit: i(v, "killLimit"),
                countdown_seconds: f(v, "countdownSeconds", 0.),
                prosperity: b(v, "prosperity"),
                prosperity_money: i(v, "prosperityMoney"),
            };
            (value.json()?, value.encode()?)
        } else {
            let config = Config {
                income_multiplier: f(v, "incomeMultiplier", 1.),
                tech_mode: v["techMode"].as_str().unwrap_or("unlocked").into(),
                research_time_scale: f(v, "researchTimeScale", 1.),
                loop_plans: b(v, "loop"),
                ..Default::default()
            };
            let plan = if v["plan"].is_null() {
                ResearchPlan::default()
            } else {
                ResearchPlan::parse(&v["plan"].to_string(), "synthetic").unwrap()
            };
            let settings = ResearchSettings {
                allow_developments: v["settings"]["allowDevelopments"].as_bool().unwrap_or(true),
                allow_shipyard_path: v["settings"]["allowShipyardPath"].as_bool().unwrap_or(true),
                allow_expansion_path: v["settings"]["allowExpansionPath"]
                    .as_bool()
                    .unwrap_or(true),
                allow_tactical_path: v["settings"]["allowTacticalPath"].as_bool().unwrap_or(true),
                allow_supremacy_path: v["settings"]["allowSupremacyPath"]
                    .as_bool()
                    .unwrap_or(true),
                initial_miners_per_team: v["settings"]["initialMinersPerTeam"].as_i64().unwrap_or(1)
                    as i32,
            };
            let developments = v["completedDevelopments"]
                .as_array()
                .into_iter()
                .flatten()
                .map(|id| Development {
                    id: Some(id.as_i64().unwrap() as i16),
                    completed: true,
                })
                .collect::<Vec<_>>();
            let epoch = s(v, "epoch");
            let view = config
                .briefing(
                    &epoch,
                    i(v, "sideId") as i16,
                    Some(&plan),
                    &settings,
                    &developments,
                )
                .unwrap();
            (briefing::research_json(&view)?, briefing::research(&view)?)
        };
        assert_eq!(briefing::decode(&wire)?, payload);
        rows.push(json!({"name":input["name"],"jsonHex":hex(&payload),"wireHex":hex(&wire)}));
    }
    println!("{}", serde_json::to_string_pretty(&rows)?);
    Ok(())
}
