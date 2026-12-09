#![forbid(unsafe_code)]
//! Contract tests beyond the independent raw-bit C# differential.
use allegiance_server::{rules::matchplay::*, world::Stage};
fn game() -> Match {
    let mut m = Match::new(
        vec![
            Side::new(2, "Charlie"),
            Side::new(0, "Alpha"),
            Side::new(1, "Bravo"),
        ],
        vec![],
        13,
        vec![Player::new(1, "Pilot", Some(0))],
        vec![1.0; 30],
    );
    m.stage = Stage::Started;
    m
}
#[test]
fn deadline_restarts_ranking_with_all_sides_and_preserves_a_true_draw() {
    let mut m = game();
    m.goals.territory = 70;
    m.goals.duration = 10.0;
    m.sides[0].territory = 5;
    m.sides[1].territory = 5;
    m.sides[2].territory = 0;
    m.sides[2].kills = 9;
    assert!(!m.countdown(10.0, false).expired);
    assert_eq!(m.countdown(10.00000001, false).winner, Some(1));
    for s in &mut m.sides {
        s.kills = 0;
        s.deaths = 0;
    }
    assert_eq!(m.countdown(11.0, false).winner, None);
}
#[test]
fn ordinary_goal_ties_use_registration_order_and_flags_precede_kills() {
    let mut m = game();
    m.goals.flags = 1;
    m.goals.kills = 1;
    m.sides[0].flags = 1;
    m.sides[1].flags = 1;
    m.sides[2].kills = 1;
    assert_eq!(m.flags_kills().winner, Some(2));
    assert_eq!(m.flags_kills().criterion, Criterion::Flags);
}
#[test]
fn allied_override_keeps_last_active_and_includes_inactive_allies_in_reason() {
    let mut m = game();
    m.sides[0].active = false;
    for s in &mut m.sides {
        s.ally = Some(7);
    }
    assert_eq!(m.inactive(true).winner, Some(1));
    m.resolve_inactive(10.0, true, &mut |_: Output<'_>| {});
    assert_eq!(
        m.reason,
        "Bravo & Charlie & Alpha won by outlasting all other sides."
    );
}
#[test]
fn over_stops_predicates_commands_paydays_and_simulation() {
    let mut m = game();
    m.declare(1.0, None, "draw", &mut |_: Output<'_>| {});
    assert!(!m.sim_runs());
    assert!(!m.gameplay_commands_run());
    assert!(!m.payday_runs(100.0));
    assert!(!m.flags_kills().changed);
    assert!(!m.prosperity_artifacts().changed);
    assert!(!m.countdown(100.0, true).expired);
    assert!(!m.stations_decision(None).changed);
}
#[test]
fn duplicate_game_over_cannot_finalize_or_publish_twice() {
    let mut m = game();
    let mut updates = 0;
    let mut events = Vec::new();
    let mut sink = |e: Output<'_>| match e {
        Output::StageChanged(s) => events.push(format!("stage {s:?}")),
        Output::Publish { .. } => events.push("packet".into()),
        Output::UpdateCheckMayStart => {
            updates += 1;
            events.push("update".into());
        }
        _ => (),
    };
    assert!(m.declare(10.0, Some(0), "win", &mut sink));
    assert!(!m.declare(20.0, Some(1), "late", &mut sink));
    assert_eq!(updates, 1);
    assert_eq!(events, vec!["stage Over", "packet", "update"]);
    assert_eq!(m.players[0].score.time_played, 10.0);
}
#[test]
fn last_base_presentation_filters_dead_but_restart_loss_walk_does_not() {
    let mut m = game();
    m.stations.push(Station {
        instance: 1,
        id: 10,
        side: 0,
        sector: 0,
        name: "Base".into(),
        sector_name: "Home".into(),
        flag: true,
        restart: true,
        dead: true,
        registered: true,
    });
    assert_eq!(m.last_restart_bases().count(), 0);
    assert!(!m.should_deactivate(0));
    m.stations[0].registered = false;
    assert!(m.should_deactivate(0));
    m.policy.training = true;
    assert!(!m.should_deactivate(0));
}
#[test]
fn countdown_strict_expiry_anchors_to_target_and_hands_off_side_effects_in_order() {
    let mut m = game();
    m.stage = Stage::NotStarted;
    let mut events = Vec::new();
    let mut sink = |e: Output<'_>| {
        events.push(match e {
            Output::ApplyStartingTech => "tech",
            Output::StageChanged(_) => "stage",
            Output::LobbyDirty => "lobby",
            Output::Publish { .. } => "packet",
            Output::SeedStartingVisibility => "visibility",
            Output::StartingMoneyAndPayday { .. } => "payday",
            _ => "unexpected",
        });
    };
    assert!(m.start_countdown(1.0, 0.25, &mut sink));
    assert!(!m.advance_start(1.25, &mut sink));
    assert!(m.advance_start(1.3, &mut sink));
    assert_eq!(m.countdown_start, 1.25);
    assert_eq!(
        events,
        [
            "tech",
            "stage",
            "lobby",
            "packet",
            "packet",
            "stage",
            "lobby",
            "visibility",
            "payday",
            "packet",
            "packet"
        ]
    );
}
#[test]
fn side_only_result_never_changes_stage_or_permits_update() {
    let mut m = game();
    let mut count = 0;
    m.side_only_result(10.0, None, "eliminated", &[99], &mut |e: Output<'_>| {
        if let Output::Publish { connection, .. } = e {
            assert_eq!(connection, 99);
            count += 1;
        } else {
            panic!("unexpected lifecycle effect");
        }
    });
    assert_eq!(count, 1);
    assert_eq!(m.stage, Stage::Started);
    assert!(!m.scores_finalized);
}
#[test]
fn a_training_game_refuses_global_completion_and_a_pending_rotation_refuses_start() {
    let mut m = game();
    m.policy.training = true;
    assert!(!m.declare(1.0, None, "draw", &mut |_: Output<'_>| panic!("no output")));
    m.stage = Stage::NotStarted;
    m.policy.pending_rotation = true;
    assert!(!m.start_countdown(1.0, 0.0, &mut |_: Output<'_>| panic!("no output")));
}
#[test]
fn output_wires_to_real_h67_directory_feed_exactly_once_per_game_over() {
    use allegiance_server::service::update_stage::{
        dirfeed::DirectoryFeed,
        staging::CheckStatus,
        trigger::{GameOverGate, GateSkip, UpdateSettings},
    };
    let root = std::env::temp_dir().join(format!("rs-h52a-gate-{}", std::process::id()));
    let _ = std::fs::remove_dir_all(&root);
    std::fs::create_dir_all(root.join("feed")).unwrap();
    std::fs::create_dir_all(root.join("app")).unwrap();
    // Feed 0.0.0 equals an unknown installation, so a check succeeds without
    // manifest/signature downloads. H67 separately proves signed staging.
    std::fs::write(
        root.join("feed/latest.json"),
        r#"{"version":"0.0.0","manifest":"unused.json","signature":"unused"}"#,
    )
    .unwrap();
    let mut feed = DirectoryFeed::new(root.join("feed"));
    let settings = UpdateSettings {
        enabled: true,
        feed_url: "directory-feed".into(),
        public_key_pem: "unused on up-to-date version".into(),
    };
    let mut gate = GameOverGate::new();
    let mut log = Vec::new();
    gate.begin_match();
    assert_eq!(
        gate.on_game_over(&settings, &mut feed, &root.join("app"), &mut log),
        Err(GateSkip::MatchInProgress)
    );
    let mut m = game();
    let mut published = false;
    let mut checks = 0;
    let mut sink = |e: Output<'_>| match e {
        Output::Publish { .. } => published = true,
        Output::UpdateCheckMayStart => {
            assert!(published);
            gate.end_match();
            assert_eq!(
                gate.on_game_over(&settings, &mut feed, &root.join("app"), &mut log)
                    .unwrap()
                    .status,
                CheckStatus::UpToDate
            );
            checks += 1;
        }
        _ => (),
    };
    assert!(m.declare(10.0, Some(0), "conquest", &mut sink));
    assert!(!m.declare(11.0, None, "late", &mut sink));
    assert_eq!(checks, 1);
    assert_eq!(feed.request_count("latest.json"), 1);
    assert!(!root.join("app/autoupdate/staging").exists());
    std::fs::remove_dir_all(root).unwrap();
}

#[test]
fn countdown_reads_config_aet_separately_from_mutable_mission_aet() {
    let mut m = game();
    m.stage = Stage::NotStarted;
    m.players.clear();
    m.policy.allow_empty = true;
    m.policy.start_allow_empty = false;
    m.start_countdown(1.0, 0.0, &mut |_: Output<'_>| {});
    assert!(!m.advance_start(2.0, &mut |_: Output<'_>| {}));
    m.policy.allow_empty = false;
    m.policy.start_allow_empty = true;
    assert!(m.advance_start(2.0, &mut |_: Output<'_>| {}));
}

#[test]
fn excluding_a_retired_station_does_not_hide_a_recycled_wire_id() {
    let mut m = game();
    m.goals.conquest = 100;
    m.stations.push(Station {
        instance: 0x100000001,
        id: 10,
        side: 1,
        sector: 0,
        name: "old".into(),
        sector_name: "home".into(),
        flag: true,
        restart: true,
        dead: true,
        registered: false,
    });
    m.stations.push(Station {
        instance: 0x100000002,
        id: 10,
        side: 0,
        sector: 0,
        name: "new".into(),
        sector_name: "home".into(),
        flag: true,
        restart: true,
        dead: false,
        registered: true,
    });
    assert_eq!(m.stations_decision(Some(0x100000001)).winner, Some(0));
}
