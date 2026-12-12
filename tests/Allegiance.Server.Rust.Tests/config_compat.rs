use allegiance_server::config::{
    Inputs, MANIFEST, canonical, parse_lenient, resolve, resolve_text,
};
use serde_json::{Value, json};
use std::{
    collections::BTreeMap,
    path::{Path, PathBuf},
};
fn root() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../..")
        .canonicalize()
        .unwrap()
}
fn fixtures() -> PathBuf {
    root().join("tests/Allegiance.Server.Rust.Tests/fixtures/config")
}
fn inputs(case: &Value, dir: &Path) -> Inputs {
    Inputs {
        working_directory: dir.to_path_buf(),
        cpus: case["cpus"].as_u64().unwrap_or(8) as usize,
        args: case["args"]
            .as_array()
            .unwrap()
            .iter()
            .map(|s| s.as_str().unwrap().into())
            .collect(),
        environment: case["env"]
            .as_object()
            .unwrap()
            .iter()
            .map(|(k, v)| (k.clone(), v.as_str().unwrap().into()))
            .collect::<BTreeMap<_, _>>(),
    }
}
fn difference(expected: &Value, actual: &Value) -> Vec<String> {
    let e = expected["settings"].as_object();
    let a = actual["settings"].as_object();
    if let (Some(e), Some(a)) = (e, a) {
        e.keys()
            .chain(a.keys())
            .filter(|k| e.get(*k) != a.get(*k))
            .cloned()
            .collect::<std::collections::BTreeSet<_>>()
            .into_iter()
            .collect()
    } else {
        vec!["error/outcome".into()]
    }
}
#[test]
fn every_csharp_fixture_is_byte_equal() {
    let cases: Value =
        serde_json::from_str(&std::fs::read_to_string(fixtures().join("cases.json")).unwrap())
            .unwrap();
    for case in cases.as_array().unwrap() {
        let name = case["name"].as_str().unwrap();
        let dir = fixtures().join(name);
        let result = resolve(&inputs(case, &dir));
        let (actual, code) = match result {
            Ok(c) => (c.dump(), 0),
            Err(e) => (e.dump(), e.exit_code),
        };
        let expected = std::fs::read_to_string(dir.join("expected.json")).unwrap();
        if actual != expected {
            let a: Value = serde_json::from_str(&actual).unwrap();
            let e: Value = serde_json::from_str(&expected).unwrap();
            let diff = difference(&e, &a);
            let details = diff
                .iter()
                .map(|k| {
                    format!(
                        "{k}: actual={} expected={}",
                        a["settings"][k], e["settings"][k]
                    )
                })
                .collect::<Vec<_>>()
                .join("\n");
            panic!(
                "fixture {name}: settings differ: {diff:?}\n{details}\n{}",
                if diff == ["error/outcome"] {
                    format!("actual={actual} expected={expected}")
                } else {
                    String::new()
                }
            );
        }
        assert_eq!(
            code,
            case["exitCode"].as_i64().unwrap() as i32,
            "{name} exit code"
        );
    }
}
#[test]
fn sensitivity_names_the_changed_setting() {
    let case = json!({"args":[],"env":{},"cpus":8});
    let config = resolve(&inputs(&case, &fixtures().join("absent"))).unwrap();
    let actual: Value = serde_json::from_str(&config.dump()).unwrap();
    let mut altered = actual.clone();
    altered["settings"]["port"]["value"] = json!(6074);
    assert_eq!(difference(&altered, &actual), ["port".to_owned()]);
}
#[test]
fn manifest_covers_every_ledger_row_and_refuses_runtime_modes() {
    let m: Value = serde_json::from_str(MANIFEST).unwrap();
    // The first three ledger columns are kind/owner/name identifiers; quoted
    // declarations and notes occur only in later columns.
    let ledger = include_str!("../../docs/plans/rust-server/ledger/config.csv");
    let ledger_ids = ledger
        .lines()
        .skip(1)
        .map(|line| {
            let mut fields = line.splitn(4, ',');
            fields.next().unwrap();
            format!("{}.{}", fields.next().unwrap(), fields.next().unwrap())
        })
        .collect::<Vec<_>>();
    let settings = m["settings"].as_array().unwrap();
    let manifest_ids = settings
        .iter()
        .map(|row| row["id"].as_str().unwrap().to_owned())
        .collect::<std::collections::BTreeSet<_>>();
    assert_eq!(m["ledgerRows"], ledger_ids.len());
    assert_eq!(settings.len(), ledger_ids.len());
    assert_eq!(manifest_ids.len(), settings.len(), "duplicate manifest ids");
    assert_eq!(manifest_ids, ledger_ids.into_iter().collect());
    let case = json!({"args":[],"env":{},"cpus":8});
    let config = resolve(&inputs(&case, &fixtures().join("absent"))).unwrap();
    let refused = config.refused_settings();
    assert!(!refused.contains(&"ServerConfig.Port".into()));
    assert!(!refused.contains(&"LiveSettingsConfig.TimeDilation".into()));
    assert!(!refused.contains(&"DiscoveryConfig.Enabled".into()));
    assert!(!refused.contains(&"CredentialGuessLimitsConfig.Enabled".into()));
}

#[test]
fn games_max_players_per_team_is_not_refused_by_the_loss_engine() {
    // RS-F10: H51's storage is sized from the mission (players per team ×
    // sides, the live actors + peers, the map's sectors), so the per-team cap
    // is no longer refused by the loss engine. The only retained limit is the
    // one the C# server itself enforces: the MISSIONDEF per-team byte
    // (`Server.MissionParams.cs:114`, `(byte)Math.Clamp(..., 0, 255)`) with
    // its 1..=200 validator (`MissionParamsMsg.cs:548-549`; native
    // `unsigned char nMaxPlayersPerTeam`, Igc/igc.h:1212,1452-1456), which
    // `server/process.rs` names as its startup gate.
    let case = json!({"args":[],"env":{},"cpus":8});
    for cap in [8, 50, 200] {
        let server = json!({
            "port": 0,
            "bindAddress": "127.0.0.1",
            "discovery": {"enabled": false},
            "games": [{
                "name": "scale", "map": "XXV_simple.igc", "teams": 2,
                "maxPlayersPerTeam": cap
            }]
        });
        let resolved = resolve_text(
            &inputs(&case, &fixtures().join("absent")),
            &server.to_string(),
            &[],
        )
        .unwrap();
        assert!(
            !resolved
                .refused_settings()
                .contains(&"ServerConfig.Games.MaxPlayersPerTeam".into()),
            "MaxPlayersPerTeam {cap} must not be refused by the loss engine"
        );
        // The consumer the citation names is the MISSIONDEF byte clamp.
        assert_eq!(resolved.values["games"][0]["maxPlayersPerTeam"], cap);
    }
}

#[test]
fn supported_status_is_driven_by_reviewed_consumer_data() {
    let manifest: Value = serde_json::from_str(MANIFEST).unwrap();
    let supported: Value =
        serde_json::from_str(include_str!("../../tools/rs-oracle/config/supported.json")).unwrap();
    for row in manifest["settings"].as_array().unwrap() {
        let id = row["id"].as_str().unwrap();
        assert_eq!(
            row["status"] == "supported",
            id.starts_with("Program.") || supported.get(id).is_some(),
            "unexpected runtime status: {id}"
        );
    }
}

#[test]
fn quick_play_balance_reaches_the_real_resolved_start_and_fixture_override() {
    use allegiance_server::{config::resolve_text, server::bootstrap::Bootstrap};
    let dir = std::env::temp_dir().join(format!("rs-f03-quick-play-{}", std::process::id()));
    std::fs::create_dir_all(&dir).unwrap();
    let input = inputs(&json!({"args":[],"env":{},"cpus":8}), &dir);
    let world = root().join("tests/Allegiance.Server.Rust.Tests/fixtures/process/empty-world.json");
    for enabled in [false, true] {
        let server = json!({
            "port":0,"bindAddress":"127.0.0.1","discovery":{"enabled":false},
            "quickPlayBalance":enabled
        });
        let resolved = resolve_text(&input, &server.to_string(), &[]).unwrap();
        assert_eq!(resolved.values["quickPlayBalance"], enabled);
        assert!(
            !resolved
                .refused_settings()
                .contains(&"ServerConfig.QuickPlayBalance".into())
        );
        let ordinary: Value =
            serde_json::from_slice(
                &std::fs::read(root().join(
                    "tests/Allegiance.Server.Rust.Tests/fixtures/process/configured-game.json",
                ))
                .unwrap(),
            )
            .unwrap();
        let mut ordinary = ordinary;
        ordinary["quickPlayBalance"] = json!(enabled);
        ordinary["artPath"] = json!(
            root()
                .join(ordinary["artPath"].as_str().unwrap())
                .to_string_lossy()
        );
        let ordinary_input = inputs(&json!({"args":[],"env":{},"cpus":8}), &root());
        let resolved = resolve_text(&ordinary_input, &ordinary.to_string(), &[]).unwrap();
        let boot = Bootstrap::resolved(resolved).unwrap();
        assert!(!boot.settings.fixture);
        assert_eq!(boot.join.quick_play_balance, enabled);
        assert_eq!(boot.join.missions[0].stage, 0);
        assert_eq!(boot.cold.len(), 1);
        assert!(boot.periodic_output);
        assert_eq!(
            boot.join.world.core_version,
            boot.core.as_ref().unwrap().version
        );
        let fixture = dir.join("fixture.json");
        // Existing bootstrap consumes the explicit fixture's config flag.
        // Its ServerConfig projection is a separate acceptance assertion above.
        std::fs::write(
            &fixture,
            json!({"server":server,"world":world,"config":{"quickPlayBalance":enabled}})
                .to_string(),
        )
        .unwrap();
        let boot = Bootstrap::fixture(&fixture, &input).unwrap();
        assert_eq!(boot.settings.values["quickPlayBalance"], enabled);
        assert_eq!(boot.join.quick_play_balance, enabled);
    }
    std::fs::remove_dir_all(dir).unwrap();
}
#[test]
fn leniency_keeps_quoted_comment_markers_and_escapes() {
    assert_eq!(
        parse_lenient(
            r#"{/*x*/"url":"https://example.invalid///*", "quote":"\"", "list":[1, // x
    ],}"#
        )
        .unwrap(),
        json!({"url":"https://example.invalid///*","quote":"\"","list":[1]})
    );
    for invalid in ["{/*", "{,}", "[1,,]", "{\"x\":NaN}", "{\"x\":1} garbage"] {
        assert!(parse_lenient(invalid).is_err(), "{invalid}");
    }
}
#[test]
fn canonical_sorts_and_normalizes_integral_values() {
    assert_eq!(
        canonical(&json!({"z":1.0,"a":{"z":false,"a":null}})),
        r#"{"a":{"a":null,"z":false},"z":1}"#
    );
}

#[test]
fn binary_prints_redacted_config_and_startup_names_unsupported_modes() {
    let binary = env!("CARGO_BIN_EXE_allegiance-server");
    let printed = std::process::Command::new(binary)
        .current_dir(fixtures().join("secrets"))
        .env_clear()
        .arg("--print-config")
        .output()
        .unwrap();
    assert!(printed.status.success());
    let stdout = String::from_utf8(printed.stdout).unwrap();
    assert!(!stdout.contains("synthetic-"));
    let dump: Value = serde_json::from_str(&stdout).unwrap();
    assert_eq!(dump["settings"]["moderatorAccounts"]["layer"], "file");
    assert_eq!(dump["settings"]["games[0].password"]["value"], "<redacted>");
    let started = std::process::Command::new(binary)
        .current_dir(root())
        .env_clear()
        .args([
            "--config",
            "tests/Allegiance.Server.Rust.Tests/fixtures/process/configured-refused.json",
        ])
        .output()
        .unwrap();
    assert_eq!(started.status.code(), Some(1));
    let stderr = String::from_utf8(started.stderr).unwrap();
    assert!(stderr.contains("ServerConfig.Journal"), "{stderr}");
    assert!(stderr.contains("refused at startup"), "{stderr}");
    assert!(!String::from_utf8(started.stdout).unwrap().contains("port="));
}

#[test]
fn changed_default_in_a_fixture_copy_is_reported_by_setting_name() {
    let dir = std::env::temp_dir().join(format!("rs-h17-sensitivity-{}", std::process::id()));
    std::fs::create_dir_all(&dir).unwrap();
    std::fs::copy(
        fixtures().join("absent/server.json"),
        dir.join("server.json"),
    )
    .unwrap();
    std::fs::copy(
        fixtures().join("absent/AllegianceCore.slnx"),
        dir.join("AllegianceCore.slnx"),
    )
    .unwrap();
    let mut expected: Value = serde_json::from_str(
        &std::fs::read_to_string(fixtures().join("absent/expected.json")).unwrap(),
    )
    .unwrap();
    expected["settings"]["port"]["value"] = json!(6074);
    std::fs::write(dir.join("expected.json"), canonical(&expected)).unwrap();
    let config = resolve(&inputs(&json!({"args":[],"env":{},"cpus":8}), &dir)).unwrap();
    let actual: Value = serde_json::from_str(&config.dump()).unwrap();
    let names = difference(&expected, &actual);
    eprintln!("sensitivity: altered fixture default differs at {names:?}");
    assert_eq!(names, ["port".to_owned()]);
    std::fs::remove_dir_all(dir).unwrap();
}
