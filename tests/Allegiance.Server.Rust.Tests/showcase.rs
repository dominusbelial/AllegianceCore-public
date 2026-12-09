#![forbid(unsafe_code)]
use allegiance_server::{
    rules::{
        matchplay::{Match, Side, Station},
        showcase::*,
    },
    world::Stage,
};
fn world() -> Match {
    let mut m = Match::new(
        (0..3)
            .map(|id| Side::new(id, format!("Side {id}")))
            .collect(),
        vec![],
        1,
        vec![],
        vec![1.; 30],
    );
    m.stage = Stage::Started;
    m
}
fn research() -> Config {
    Config {
        tech_mode: "research".into(),
        match_cap_seconds: 0.,
        finale_timeout_seconds: 2.,
        ..Config::default()
    }
}
fn req(epoch: &str) -> Request<'_> {
    Request {
        in_mission: true,
        seated_side: Some(0),
        winner: 0,
        epoch,
    }
}
#[test]
fn finale_authority_epoch_and_duplicate_requests() {
    let c = research();
    let mut m = world();
    let mut s = Showcase::new("abc".into(), &c, Game::default());
    s.apply(&c, &mut m);
    assert!(!s.arm(
        &c,
        &m,
        1.,
        Request {
            in_mission: false,
            ..req("abc")
        }
    ));
    assert!(!s.arm(
        &c,
        &m,
        1.,
        Request {
            seated_side: Some(1),
            ..req("abc")
        }
    ));
    assert!(!s.arm(&c, &m, 1., req("old")));
    m.sides[0].active = false;
    assert!(!s.arm(&c, &m, 1., req("abc")));
    m.sides[0].active = true;
    m.stage = Stage::Starting;
    assert!(!s.arm(&c, &m, 1., req("abc")));
    m.stage = Stage::Started;
    assert!(s.arm(&c, &m, 1., req("abc")));
    assert!(!s.arm(&c, &m, 50., req("abc")));
    assert_eq!(s.finale().unwrap().deadline, 3.);
    assert!(
        !s.advance_finale(
            &mut m,
            2.999,
            true,
            &mut |_: allegiance_server::rules::matchplay::Output<'_>| {}
        )
        .expired
    );
    m.sides[2].kills = 3;
    let d = s.advance_finale(
        &mut m,
        3.,
        true,
        &mut |_: allegiance_server::rules::matchplay::Output<'_>| {},
    );
    assert!(d.expired);
    assert_eq!(d.winner, Some(2));
    assert!(s.finale().is_none());
}
#[test]
fn coincident_cap_preserves_native_strict_boundary_and_clears_finale() {
    let c = Config {
        match_cap_seconds: 60.,
        finale_timeout_seconds: 300.,
        ..research()
    };
    let mut m = world();
    let mut s = Showcase::new("epoch".into(), &c, Game::default());
    s.apply(&c, &mut m);
    m.countdown_start = 5.;
    assert_eq!(s.effective_cap(&c, &m), 60.);
    assert!(s.arm(&c, &m, 10., req("epoch")));
    assert_eq!(s.finale().unwrap().deadline, 65.);
    assert!(
        !s.advance_countdown(
            &mut m,
            65.,
            &mut |_: allegiance_server::rules::matchplay::Output<'_>| {}
        )
        .expired
    );
    assert!(
        !s.advance_finale(
            &mut m,
            65.,
            true,
            &mut |_: allegiance_server::rules::matchplay::Output<'_>| {}
        )
        .expired
    );
    assert!(
        s.advance_countdown(
            &mut m,
            65.00001,
            &mut |_: allegiance_server::rules::matchplay::Output<'_>| {}
        )
        .expired
    );
    assert!(s.finale().is_none());
}
#[test]
fn authored_countdown_clamps_finale_with_cap_disabled_and_scope_is_explicit() {
    let c = research();
    let mut m = world();
    m.goals.duration = 1.;
    let mut s = Showcase::new("x".into(), &c, Game::default());
    s.apply(&c, &mut m);
    assert!(s.arm(&c, &m, 0., req("x")));
    assert_eq!(s.finale().unwrap().deadline, 1.);
    assert_eq!(s.effective_cap(&c, &m), 0.);
    for game in [
        Game {
            lan: true,
            ..Game::default()
        },
        Game {
            player_created: true,
            ..Game::default()
        },
    ] {
        let s = Showcase::new("x".into(), &c, game);
        assert!(!s.preset);
        assert_eq!(s.countdown_end(&m), None);
    }
    let mut c = c;
    c.goal_rotation = true;
    let mut s = Showcase::new("x".into(), &c, Game::default());
    assert!(!s.arm(&c, &m, 0., req("x")));
}
#[test]
fn pause_freezes_absolute_deadlines_and_restores_scale() {
    let mut clock = Clock::new(10., 0.5, true);
    assert_eq!(clock.advance(2.), Some(11.));
    assert_eq!(clock.set_paused(true), Ok(true));
    assert_eq!(clock.set_paused(true), Ok(false));
    for _ in 0..100 {
        assert_eq!(clock.advance(1.), None);
    }
    assert_eq!(clock.now, 11.);
    assert!(clock.admits(35));
    assert!(!clock.admits(994));
    assert_eq!(clock.set_paused(false), Ok(true));
    assert_eq!(clock.scale(), 0.5);
    assert_eq!(clock.advance(2.), Some(12.));
    assert_eq!(
        Clock::new(0., 1., false).set_paused(false),
        Err("Pause is single-player only")
    );
}
#[test]
fn presets_config_conflicts_and_grants_follow_csharp_order() {
    let mut c = research();
    assert!(c.resolve(&[("Game", true)]).is_ok());
    assert!(!c.unlock.all_tech);
    assert!(!c.harness.ignore_tech);
    c.unlock.enabled = true;
    c.harness.enabled = true;
    assert_eq!(
        c.resolve(&[]).unwrap_err(),
        "showcase.techMode=research conflicts with liveSettings.testUnlock.enabled=true (wallet/tech grant)"
    );
    let mut c = Config::default();
    c.harness.enabled = true;
    c.harness.money = 100;
    c.harness.secret = Some("fixture".into());
    assert_eq!(c.seat(7, Some("mcp-pilot"), true, false, false), (7, false));
    assert_eq!(
        c.seat(7, Some("mcp-pilot"), false, true, false),
        (100, true)
    );
    assert_eq!(c.seat(7, Some("MCP-pilot"), false, true, false), (7, false));
    c.unlock.enabled = true;
    c.unlock.money = 200;
    assert_eq!(
        c.seat(7, Some("mcp-pilot"), false, true, false),
        (200, true)
    );
    assert_eq!(c.seat(7, Some("mcp-pilot"), false, true, true), (7, true));
    let mut tech = [1; 50];
    c.unlock_tech(&mut tech, &[2; 50]);
    assert_eq!(tech, [3; 50]);
}
fn station(instance: u64, id: i16, side: i16) -> Station {
    Station {
        instance,
        id,
        side,
        sector: 0,
        name: "Long station éééééééééééééééé".into(),
        sector_name: "Public".into(),
        flag: true,
        restart: true,
        dead: false,
        registered: true,
    }
}
#[test]
fn objective_peak_loss_join_and_generation_are_not_global_latches() {
    let mut m = world();
    m.stations = vec![station(1, 10, 0), station(2, 11, 0), station(3, 12, 1)];
    let mut o = Objectives::default();
    o.peers.push(Peer::new(8));
    o.geometry = (1..=3)
        .map(|instance| Geometry {
            instance,
            cluster: 0,
            position: [1., 2., 3.],
        })
        .collect();
    let mut frames = Vec::new();
    o.advance(&m, None, 0., |p, b| frames.push((p, b.to_vec())));
    assert_eq!(frames.len(), 1);
    assert_eq!(frames[0].1.len(), 14);
    m.stations[1].registered = false;
    frames.clear();
    o.advance(&m, None, 1., |p, b| frames.push((p, b.to_vec())));
    assert_eq!(frames.len(), 1);
    assert_eq!(frames[0].1.len(), 64);
    frames.clear();
    o.peers.push(Peer::new(9));
    o.advance(&m, None, 2., |p, b| frames.push((p, b.to_vec())));
    assert_eq!(frames.len(), 1);
    assert_eq!(frames[0].0, 9);
    o.release(8);
    o.reset();
    frames.clear();
    o.advance(&m, None, 3., |p, b| frames.push((p, b.to_vec())));
    assert_eq!(frames.len(), 1);
    assert_eq!(frames[0].1.len(), 14);
}
#[test]
fn debug_and_skirmish_policy_keep_native_lives_and_development_defaults() {
    assert_eq!(lifepod_endurance(false, None), None);
    assert_eq!(lifepod_endurance(true, None), Some(1800.));
    assert_eq!(lifepod_endurance(true, Some(0.)), Some(0.));
    let p = Skirmish {
        team_size: 200,
        speed: Speed::Showcase,
        research_speed: 2.,
        research: false,
        lan: false,
        lives: 3,
    }
    .project();
    assert_eq!(p.config.income_multiplier, 5000.);
    assert_eq!(p.config.research_time_scale, 8.);
    assert_eq!(p.config.match_cap_seconds, 0.);
    assert!(p.config.unlock.enabled);
    assert!(!p.show_map);
    assert_eq!(p.lives, 3);
    assert_eq!(p.min_update_hz, 2.);
}
#[test]
fn income_cast_is_after_station_addition_and_before_double_acceleration() {
    assert_eq!(income(10., 0.25, 3, 1.5), 22);
    assert_eq!(income(10., 0.25, 3, 5000.), 75000);
}
#[test]
fn lan_end_is_scoped_ordered_and_repeats_until_real_shutdown() {
    let peers = [(12, 30), (11, 31)];
    let mut order = Vec::new();
    end_lan(false, false, &peers, |_, _| panic!());
    end_lan(true, true, &peers, |_, _| panic!());
    end_lan(true, false, &peers, |p, b| {
        order.push(p);
        assert_eq!(u16::from_le_bytes([b[2], b[3]]), 124);
        assert_eq!(i32::from_le_bytes(b[12..16].try_into().unwrap()), 3);
    });
    assert_eq!(order, [12, 11]);
}

#[test]
fn validation_rejects_nonfinite_values_and_keeps_authored_shorter_float_caps() {
    for n in [f64::NAN, f64::INFINITY, f64::NEG_INFINITY] {
        assert!(
            Config {
                income_multiplier: n,
                ..Config::default()
            }
            .validate()
            .is_err()
        );
        assert!(
            Config {
                finale_timeout_seconds: n,
                ..Config::default()
            }
            .validate()
            .is_err()
        );
        assert!(
            Config {
                match_cap_seconds: n,
                ..Config::default()
            }
            .validate()
            .is_err()
        );
        assert!(
            Config {
                research_time_scale: n,
                ..Config::default()
            }
            .validate()
            .is_err()
        );
    }
    let c = Config {
        match_cap_seconds: 60.123456789,
        ..research()
    };
    let mut m = world();
    m.goals.duration = 12.5;
    let mut s = Showcase::new("x".into(), &c, Game::default());
    s.apply(&c, &mut m);
    assert_eq!(m.goals.duration, 12.5);
    m.goals.duration = 0.;
    s.apply(&c, &mut m);
    assert_eq!(m.goals.duration, 60.123456789_f64 as f32);
    assert_eq!(income(f32::NAN, 0., 0, 1.), i64::MIN);
}

#[test]
fn stale_finale_retirement_and_briefing_loop_are_world_scoped() {
    use allegiance_server::data::research::{ResearchPlan, ResearchSettings};
    let c = Config {
        loop_plans: true,
        ..research()
    };
    let mut m = world();
    let mut s = Showcase::new("x".into(), &c, Game::default());
    assert!(s.arm(&c, &m, 0., req("x")));
    s.advance_finale(
        &mut m,
        1.,
        false,
        &mut |_: allegiance_server::rules::matchplay::Output<'_>| {},
    );
    assert!(s.finale().is_none());
    let plan = ResearchPlan::default();
    let settings = ResearchSettings::default();
    let developments = [
        Development {
            id: Some(7),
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
            id: Some(9),
            completed: true,
        },
    ];
    assert!(c.briefing("x", 0, None, &settings, &developments).is_none());
    let view = c
        .briefing("x", 0, Some(&plan), &settings, &developments)
        .unwrap();
    assert!(view.loop_plans);
    assert_eq!(view.epoch, "x");
    assert_eq!(view.completed_developments().collect::<Vec<_>>(), [7, 9]);
}

#[test]
fn authored_long_side_names_do_not_impose_a_fixed_summary_packet_limit() {
    use allegiance_server::rules::matchplay::{Output, Player};
    let c = research();
    let mut m = world();
    m.sides[0].name = "Public ".repeat(300);
    m.players = vec![Player::new(1, "Pilot", Some(0))];
    // Rebuild the H52 buffers for this cold authored configuration as its owner does.
    m = Match::new(m.sides, m.stations, 1, m.players, vec![1.; 30]);
    m.stage = Stage::Started;
    let mut s = Showcase::new("x".into(), &c, Game::default());
    s.apply(&c, &mut m);
    assert!(s.arm(&c, &m, 0., req("x")));
    let mut frames = 0;
    let mut largest = 0;
    s.advance_finale(&mut m, 2., true, &mut |event: Output<'_>| {
        if let Output::Publish { packet, .. } = event {
            frames += 1;
            largest = largest.max(packet.len());
        }
    });
    assert_eq!(frames, 3);
    assert!(largest > 2048);
}
