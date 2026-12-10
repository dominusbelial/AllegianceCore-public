//! Dynamic producer boundaries, and the real H58 -> process -> H16 hand-off.
use allegiance_server::{
    config::Inputs,
    data::research::{ResearchPlan, ResearchSettings},
    rules::showcase::{Config, Development},
    server::{
        Bootstrap,
        briefing::{self, Mission},
    },
};
use serde_json::Value;
use std::{
    collections::BTreeMap,
    path::{Path, PathBuf},
};

fn fixture() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../tests/Allegiance.Server.Rust.Tests/fixtures/process/process.json")
}
#[test]
fn selected_research_fixture_supplies_facts_to_h58_without_compressed_input() {
    let path = fixture().with_file_name("research.json");
    let inputs = Inputs {
        working_directory: path.parent().unwrap().to_owned(),
        args: Vec::new(),
        environment: BTreeMap::new(),
        cpus: 1,
    };
    let boot = Bootstrap::fixture(&path, &inputs).unwrap();
    assert_eq!(boot.research_briefings.len(), 1);
    let (side, message) = &boot.research_briefings[0];
    assert_eq!(*side, 0);
    let decoded: Value = serde_json::from_slice(&briefing::decode(message).unwrap()).unwrap();
    assert_eq!(decoded["epoch"], "0000000000000000000000000000069c");
    assert_eq!(decoded["plan"]["name"], "Selected process plan <&> Café");
    assert_eq!(decoded["completedDevelopments"], serde_json::json!([]));
    assert_eq!(decoded["settings"]["initialMinersPerTeam"], 0);
}
#[test]
fn selected_research_facts_refuse_wrapped_or_duplicate_side_ids_before_listening() {
    let source = fixture().with_file_name("research.json");
    let parent = source.parent().unwrap();
    let mut root: Value = serde_json::from_slice(&std::fs::read(&source).unwrap()).unwrap();
    root["world"] = parent
        .join("world.json")
        .to_string_lossy()
        .to_string()
        .into();
    root["server"]["artPath"] = parent.join("art").to_string_lossy().to_string().into();
    let directory = std::env::temp_dir().join(format!("rs-h69c-research-{}", std::process::id()));
    std::fs::create_dir_all(&directory).unwrap();
    let path = directory.join("fixture.json");
    let inputs = Inputs {
        working_directory: directory.clone(),
        args: Vec::new(),
        environment: BTreeMap::new(),
        cpus: 1,
    };
    for (facts, reason) in [
        (serde_json::json!("wire script"), "must be an array"),
        (
            {
                let mut facts = root["researchBriefings"].clone();
                facts[0]["sideId"] = 65536.into();
                facts
            },
            "signed 16-bit",
        ),
        (
            serde_json::json!([
                root["researchBriefings"][0].clone(),
                root["researchBriefings"][0].clone()
            ]),
            "one selected plan",
        ),
    ] {
        root["researchBriefings"] = facts;
        std::fs::write(&path, serde_json::to_vec(&root).unwrap()).unwrap();
        let error = Bootstrap::fixture(&path, &inputs)
            .err()
            .expect("invalid selected-plan facts accepted");
        assert!(error.to_string().contains(reason), "{error}");
        // Restore the independent valid input between malformed variants.
        root["researchBriefings"] = serde_json::from_slice::<Value>(
            &std::fs::read(&source).unwrap(),
        )
        .unwrap()["researchBriefings"]
            .clone();
    }
    std::fs::remove_dir_all(directory).unwrap();
}
#[test]
fn mission_payload_is_rebuilt_from_current_civ_side_and_goal_facts() {
    let path = fixture();
    let inputs = Inputs {
        working_directory: path.parent().unwrap().to_owned(),
        args: Vec::new(),
        environment: BTreeMap::new(),
        cpus: 1,
    };
    let boot = Bootstrap::fixture(&path, &inputs).unwrap();
    let mut world = boot.join.world;
    world.briefing.clear(); // There is no compressed fixture to copy.
    world.sides[0].name = "Changed side <&> Café".into();
    briefing::populate(&mut world, boot.core.as_ref().unwrap()).unwrap();
    assert_eq!(
        world.briefing.len(),
        world.sides.len() * world.sectors.len()
    );
    for row in &world.briefing {
        let decoded: Value =
            serde_json::from_slice(&briefing::decode(&row.message).unwrap()).unwrap();
        assert_eq!(decoded["briefingText"], row.cluster);
        if row.side_id == 0 {
            assert_eq!(decoded["sideName"], "Changed side <&> Café");
        }
        assert_eq!(
            decoded["civList"].as_array().unwrap().len(),
            world.sides.len()
        );
        assert!(decoded["noWin"].as_bool().unwrap());
    }
}
#[test]
fn live_research_view_keeps_completion_order_and_source_generated_byte_array_semantics() {
    let plan = ResearchPlan::parse(
        r#"{"core":"synthetic","name":"Live","steps":[{"action":"wait","requiredTechs":null}]}"#,
        "synthetic",
    )
    .unwrap();
    let settings = ResearchSettings::default();
    let developments = [
        Development {
            id: Some(4),
            completed: true,
        },
        Development {
            id: None,
            completed: true,
        },
        Development {
            id: Some(8),
            completed: false,
        },
        Development {
            id: Some(2),
            completed: true,
        },
    ];
    let config = Config::default();
    assert!(
        config
            .briefing("epoch", 1, None, &settings, &developments)
            .is_none()
    );
    let view = config
        .briefing("epoch", 1, Some(&plan), &settings, &developments)
        .unwrap();
    let message = briefing::research(&view).unwrap();
    assert_eq!(&message[2..4], &992u16.to_le_bytes());
    let raw = briefing::decode(&message).unwrap();
    let json: Value = serde_json::from_slice(&raw).unwrap();
    assert_eq!(json["completedDevelopments"], serde_json::json!([4, 2]));
    assert_eq!(json["plan"]["steps"][0]["requiredTechs"], "");
}
#[test]
fn wire_limit_and_client_decoded_limit_are_separate_guards() {
    let mut random = 0x069c_0123_4567_89abu64;
    let noise = (0..100_000)
        .map(|_| {
            random ^= random << 13;
            random ^= random >> 7;
            random ^= random << 17;
            random as u8
        })
        .collect::<Vec<_>>();
    assert!(
        briefing::encode(996, &noise)
            .unwrap_err()
            .to_string()
            .contains("wire limit")
    );
    // C#'s encoder accepts this compressible input; its client then refuses
    // the decoded size. The Rust diagnostic must enforce that same client cap.
    let message = briefing::encode(996, &vec![b'a'; briefing::MAX_DECODED + 1]).unwrap();
    assert!(
        briefing::decode(&message)
            .unwrap_err()
            .to_string()
            .contains("client limit")
    );
    assert!(briefing::encode(999, b"{}").is_err());
}
#[test]
fn malformed_headers_truncated_brotli_and_nonfinite_numbers_are_refused() {
    let view = Mission::default();
    let message = view.encode().unwrap();
    let mut bad = message.clone();
    bad[0] ^= 1;
    assert!(briefing::decode(&bad).is_err());
    bad = message.clone();
    bad[2] = 0;
    assert!(briefing::decode(&bad).is_err());
    bad = message[..message.len() / 2].to_vec();
    let length = bad.len() as u16;
    bad[..2].copy_from_slice(&length.to_le_bytes());
    assert!(briefing::decode(&bad).is_err());
    for value in [f64::NAN, f64::INFINITY, f64::NEG_INFINITY] {
        assert!(
            Mission {
                countdown_seconds: value,
                ..Default::default()
            }
            .encode()
            .is_err()
        );
    }
}
