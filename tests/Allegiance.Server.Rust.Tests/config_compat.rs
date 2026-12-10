use allegiance_server::config::{Inputs, MANIFEST, canonical, parse_lenient, resolve};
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
    assert_eq!(m["ledgerRows"], 353);
    assert_eq!(m["settings"].as_array().unwrap().len(), 353);
    let case = json!({"args":[],"env":{},"cpus":8});
    let config = resolve(&inputs(&case, &fixtures().join("absent"))).unwrap();
    let refused = config.refused_settings();
    assert!(refused.contains(&"ServerConfig.Port".into()));
    assert!(refused.contains(&"SimConfig.NativeGotoPlan".into()));
    assert!(refused.contains(&"DiscoveryConfig.Enabled".into()));
    assert!(refused.contains(&"CredentialGuessLimitsConfig.Enabled".into()));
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
        .current_dir(fixtures().join("env-boot"))
        .env_clear()
        .output()
        .unwrap();
    assert_eq!(started.status.code(), Some(1));
    let stderr = String::from_utf8(started.stderr).unwrap();
    assert!(stderr.contains("ServerConfig.Games"));
    assert!(
        stderr.contains(
            "refused at startup (RS-H69 process world/simulation adapters are incomplete"
        )
    );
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
