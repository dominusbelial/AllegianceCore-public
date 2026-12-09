//! RS-H64 proof driver — the Rust arm of the lobby side-effects differential.
//!
//! Runs one scripted scenario against the shared fake lobby
//! (`tools/rs-results-oracle/fake_lobby.py`) through the owned HTTP client
//! and the `service::results` plane, then writes the observable outcomes
//! (`driver.json`, plus any `plays-*.jsonl`) under `--out`. The C# arm
//! (`Program.cs`, reflection over the unchanged production components) runs
//! the same scenario against the same script; `check.py` compares the
//! ordered request records, the JSONL bytes and the retry outcomes.
//!
//! ```sh
//! cargo run --locked --example results_oracle -- \
//!     --scenario duplicate_claim --lobby http://127.0.0.1:PORT/ --out .scratch/rs-h64/rust
//! ```
//!
//! Negative controls (item 4): `--mutant no-backoff` skips the claim poll's
//! five-second backoff; `--mutant leak-private` leaks a private pilot field
//! into the career-results body. Production code never sets either.

use allegiance_server::service::directory::client as dir;
use allegiance_server::service::http_client::Limits;
use allegiance_server::service::results::effects::Effects;
use allegiance_server::service::results::playlog::{
    self, Config as PlayLogConfig, Entry, MatchEntry, PlayCiv, SessionEntry, Time, Writer,
};
use allegiance_server::service::results::report::{
    GameOverRecord, GoalSwitches, MatchReport, PlayerFact,
};
use serde_json::json;
use std::path::Path;

/// The shared synthetic facts (mirrored byte-for-byte by the C# arm).
fn civs() -> (PlayCiv, PlayCiv) {
    (
        PlayCiv {
            side: 0,
            id: 3,
            name: "Civ Alpha".into(),
        },
        PlayCiv {
            side: 1,
            id: 4,
            name: "Civ Bravo".into(),
        },
    )
}

/// 2026-12-09T18:00:00Z, pinned so both arms serialize identical instants.
const T0_MS: i64 = 1_796_839_200_000;
fn settings(url: &str) -> dir::Settings {
    dir::Settings {
        url: url.to_owned(),
        display_name: "RS-H64 Test Server".to_owned(),
        public_address: "server.invalid".to_owned(),
        heartbeat_interval_seconds: 25,
        // P761b privacy: the default is off; the driver still supplies a
        // roster to prove the payload drops it.
        publish_player_names: false,
        minimum_client_version: None,
        location: "Test lattice".to_owned(),
    }
}

fn payload() -> dir::Payload {
    dir::Payload {
        mission_name: "duel.alr".to_owned(),
        core_file: "alleg.igc".to_owned(),
        version: "0.64.0".to_owned(),
        port: 6073,
        players: Some(vec!["CmdrSmith".to_owned(), "mcp-1".to_owned()]),
        game: None,
        missions: None,
        udp_port: None,
        web_socket_url: None,
        accepts_guests: false,
        max_games: 99,
        identity_server_id: None,
        identity_server_secret: None,
    }
}

fn snapshot(effects: &Effects, at_ms: i64, snapshots: &mut Vec<serde_json::Value>) {
    let state = effects.state();
    snapshots.push(json!({
        "at_ms": at_ms,
        "id": state.directory.id,
        "token": state.directory.token,
        "published_players": state.directory.published_players,
    }));
}

fn main() {
    let mut scenario = String::new();
    let mut lobby = String::new();
    let mut out = String::new();
    let mut mutant: Option<String> = None;
    let args: Vec<String> = std::env::args().skip(1).collect();
    let mut index = 0;
    while index < args.len() {
        let value = args
            .get(index + 1)
            .unwrap_or_else(|| panic!("{} needs a value", args[index]));
        match args[index].as_str() {
            "--scenario" => scenario = value.clone(),
            "--lobby" => lobby = value.clone(),
            "--out" => out = value.clone(),
            "--mutant" => mutant = Some(value.clone()),
            other => panic!("unknown argument {other}"),
        }
        index += 2;
    }
    let out_dir = Path::new(&out);
    std::fs::create_dir_all(out_dir).unwrap();
    let limits = Limits::default();
    let enrollment = matches!(scenario.as_str(), "completed_match" | "five_xx_and_slow")
        .then(|| ("srv-enroll".to_owned(), "enroll-secret".to_owned()));
    let mut effects = Effects::new(settings(&lobby), payload(), limits, enrollment).unwrap();
    if mutant.as_deref() == Some("no-backoff") {
        effects.skip_claim_backoff = true;
    }
    if mutant.as_deref() == Some("leak-private") {
        effects.leak_private_field = true;
    }

    let mut snapshots = Vec::new();
    let mut claimed_ids = Vec::new();
    let mut reports = 0u32;
    let mut callsigns = serde_json::Map::new();
    let mut disposed = false;

    match scenario.as_str() {
        "duplicate_claim" => {
            effects.set_can_host(Some(true));
            effects.pump(0);
            snapshot(&effects, 0, &mut snapshots);
            effects.pump(2_000);
            snapshot(&effects, 2_000, &mut snapshots);
            effects.pump(4_000);
            snapshot(&effects, 4_000, &mut snapshots);
            effects.pump(7_000);
            snapshot(&effects, 7_000, &mut snapshots);
            effects.complete_game("g-1", Some(42));
            effects.pump(9_000);
            snapshot(&effects, 9_000, &mut snapshots);
            effects.pump(13_000);
            snapshot(&effects, 13_000, &mut snapshots);
            effects.pump(18_000);
            snapshot(&effects, 18_000, &mut snapshots);
            while let Some(claimed) = effects.take_claimed() {
                claimed_ids.push(claimed.id);
            }
            disposed = effects.shutdown() == dir::Outcome::Deleted;
        }
        "full_server" => {
            effects.set_can_host(Some(false));
            effects.pump(0);
            snapshot(&effects, 0, &mut snapshots);
            effects.pump(5_000);
            snapshot(&effects, 5_000, &mut snapshots);
        }
        "completed_match" | "five_xx_and_slow" => {
            effects.set_can_host(Some(false));
            effects.pump(0);
            snapshot(&effects, 0, &mut snapshots);
            let mut report = completed_report();
            reports = 1;
            effects.report_results(&mut report);
        }
        "abandoned_match" => {
            effects.pump(0);
            snapshot(&effects, 0, &mut snapshots);
            let (civ0, civ1) = civs();
            let config = PlayLogConfig {
                enabled: true,
                path: out_dir.join("plays.jsonl").display().to_string(),
                bot_names: playlog::DEFAULT_BOT_NAMES
                    .iter()
                    .map(|n| (*n).to_owned())
                    .collect(),
                queue_capacity: 1024,
                max_file_bytes: 64 * 1024 * 1024,
            };
            let mut writer = Writer::new(&config).unwrap();
            assert!(writer.try_write(Entry::Session(SessionEntry {
                start: Time { millis: T0_MS },
                end: Time {
                    millis: T0_MS + 90_000
                },
                seconds: 90.0,
                callsign: "CmdrSmith".to_owned(),
                kind: "account".to_owned(),
                client: "desktop".to_owned(),
                match_id: "run-1-1".to_owned(),
                civs: vec![civ0.clone(), civ1.clone()],
                side_civ: Some(civ0.clone()),
                kills: 3,
                deaths: 1,
                ejects: 0,
                launched: true,
            })));
            // Bots write no session line — they are counted on the match row.
            assert!(writer.try_write(Entry::Match(MatchEntry {
                match_id: "run-1-1".to_owned(),
                start: Time { millis: T0_MS },
                end: Time {
                    millis: T0_MS + 120_000
                },
                civs: vec![civ0, civ1],
                map: "quaoar".to_owned(),
                humans: 1,
                bots: 1,
                winner: None,
            })));
            writer.close();
        }
        "outage_recovery" => {
            effects.pump(0);
            snapshot(&effects, 0, &mut snapshots);
            effects.pump(26_000);
            snapshot(&effects, 26_000, &mut snapshots);
        }
        other => panic!("unknown scenario {other}"),
    }

    if scenario == "five_xx_and_slow" {
        // The reserved-callsign cache (P808c): a slow first fetch times out
        // (fail open), the second refreshes within the 60 s window.
        effects.pump_callsigns(0);
        callsigns.insert(
            "snapshot_after_slow".to_owned(),
            json!(effects.callsign_count()),
        );
        effects.pump_callsigns(61_000);
        callsigns.insert("snapshot_count".to_owned(), json!(effects.callsign_count()));
        callsigns.insert(
            "contains_CmdrSmith".to_owned(),
            json!(effects.callsign_contains("CmdrSmith")),
        );
        callsigns.insert(
            "contains_Other".to_owned(),
            json!(effects.callsign_contains("Other")),
        );
    }

    let driver = json!({
        "scenario": scenario,
        "snapshots": snapshots,
        "claimed": claimed_ids,
        "reports": reports,
        "callsigns": callsigns,
        "disposed": disposed,
    });
    std::fs::write(
        out_dir.join("driver.json"),
        serde_json::to_string_pretty(&driver).unwrap(),
    )
    .unwrap();
    println!(
        "results_oracle: wrote {}",
        out_dir.join("driver.json").display()
    );
}

/// The completed-match career report, built from the frozen game-over record.
fn completed_report() -> MatchReport {
    use allegiance_server::rules::matchplay::{Match, Player, Score, Side};
    let mut side_a = Side::new(0, "Alpha");
    side_a.kills = 5;
    side_a.deaths = 2;
    side_a.base_kills = 1;
    side_a.ejections = 1;
    side_a.conquest = 42;
    side_a.territory = 3;
    let mut side_b = Side::new(1, "Bravo");
    side_b.kills = 2;
    side_b.deaths = 5;
    side_b.conquest = 17;
    let mut record = Match::new(
        vec![side_a, side_b],
        vec![],
        3,
        vec![
            Player::new(1, "CmdrSmith", Some(0)),
            Player::new(2, "GuestPilot", Some(1)),
        ],
        vec![],
    );
    record.players[0].score = Score {
        kills: 3,
        deaths: 1,
        ejections: 1,
        rescues: 2,
        base_kills: 1.5,
        base_captures: 0.5,
        warps: 1,
        asteroids: 2,
        techs: 3,
        artifacts: 1,
        flags: 4,
        value: 123.5,
        time_played: 300.0,
        win: true,
        command_win: true,
        ..Score::default()
    };
    record.players[1].score = Score {
        kills: 0,
        deaths: 3,
        value: 40.25,
        time_played: 150.0,
        command_lose: true,
        ..Score::default()
    };
    // The configured goal values (C# `mission.ConquestWinThreshold` etc.).
    record.goals.conquest = 42;
    // The single game-over declaration (RS-H52A): stage Over, frozen scores.
    let mut sink = |_output: allegiance_server::rules::matchplay::Output<'_>| {};
    let declared = record.declare(
        600.0,
        Some(0),
        "Alpha has destroyed Bravo's Garrison in Quaoar.",
        &mut sink,
    );
    assert!(declared && record.stage == allegiance_server::world::Stage::Over);
    // The anti-abuse gate (Server.Lobby.cs:1490-1512): only the verified
    // account of a player who really played is reported; the guest's row is
    // the caller's exclusion, proven here by the single verified fact.
    let facts = GameOverRecord {
        match_id: "m000001-600",
        record: &record,
        squad_game: false,
        squad_ids: vec![None, None],
        civ_names: vec![Some("Civ Alpha".to_owned()), Some("Civ Bravo".to_owned())],
        goals: GoalSwitches {
            conquest: true,
            countdown: false,
            team_kills: false,
            prosperity: false,
            artifacts: false,
            flags: false,
        },
        game_name: Some("Duel One".to_owned()),
        game_id: Some("ctx-1".to_owned()),
        duration_seconds: 600.0,
        players: vec![PlayerFact {
            account_id: "acct-verified-1",
            side: 0,
            civ: 3,
            score: &record.players[0].score,
            combat_rating: 2.5,
        }],
    };
    MatchReport::from_game_over(&facts).expect("a verified row reports")
}
