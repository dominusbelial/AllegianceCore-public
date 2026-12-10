//! RS-H59 — civ strategy and telemetry (owned target).
#![forbid(unsafe_code)]
use allegiance_server::{
    data::{catalog::StaticCore, research::ResearchSettings},
    rules::strategy::{
        self, PortfolioSettings, Profile, ProfileSettings, SideCoverage, SideRuntime, Strategy,
        WorldFacts,
    },
};
use std::path::Path;

fn core() -> Option<StaticCore> {
    let art = std::env::var("ALLEGIANCE_ARTWORK_PATH").ok()?;
    allegiance_server::rules::rotation::world::load_core(&Path::new(&art).join("PCore001.igc")).ok()
}

fn identity(core: &StaticCore) -> String {
    strategy::core_identity(core)
}

#[test]
fn core_identity_and_profiles_are_deterministic() {
    let Some(core) = core() else { return };
    let a = identity(&core);
    let b = identity(&core);
    assert_eq!(a, b);
    assert_eq!(a.len(), 64);
    assert!(
        a.bytes()
            .all(|c| c.is_ascii_hexdigit() && !c.is_ascii_lowercase())
    );
    let first = Profile::get(&core, &a, 18, ProfileSettings::default()).unwrap();
    let second = Profile::get(&core, &a, 18, ProfileSettings::default()).unwrap();
    assert!(first.routes.len() > 100);
    assert_eq!(first.routes.len(), second.routes.len());
    assert_eq!(first.starting_purchases, second.starting_purchases);
    assert_eq!(first.economy.payday_factor, second.economy.payday_factor);
    assert_eq!(first.attributes, second.attributes);
    // The canonical economic inputs are core parameters, not identity rules.
    assert!((first.economy.payday_factor - 1.25).abs() < 1e-6);
    assert!(!first.economy.miners.is_empty());
}

#[test]
fn seeded_choice_repeats_exactly_and_a_new_seed_can_change_preferences() {
    let Some(core) = core() else { return };
    let identity = identity(&core);
    let profile = Profile::get(&core, &identity, 18, ProfileSettings::default()).unwrap();
    let opponent = Profile::get(&core, &identity, 4, ProfileSettings::default()).unwrap();
    let first = strategy::choose(
        &core,
        &profile,
        std::slice::from_ref(&opponent),
        999,
        &PortfolioSettings::default(),
        &identity,
    )
    .unwrap();
    let repeat = strategy::choose(
        &core,
        &profile,
        std::slice::from_ref(&opponent),
        999,
        &PortfolioSettings::default(),
        &identity,
    )
    .unwrap();
    assert_eq!(first.input_hash, repeat.input_hash);
    assert_eq!(first.draws, repeat.draws);
    assert_eq!(
        first.primary.as_ref().map(|c| c.route.target),
        repeat.primary.as_ref().map(|c| c.route.target)
    );
    let other = strategy::choose(
        &core,
        &profile,
        &[opponent],
        1000,
        &PortfolioSettings::default(),
        &identity,
    )
    .unwrap();
    assert_ne!(first.input_hash, other.input_hash);
}

#[test]
fn execution_plan_is_a_valid_route_plus_legal_coverage_tail() {
    let Some(core) = core() else { return };
    let identity = identity(&core);
    let profile = Profile::get(&core, &identity, 18, ProfileSettings::default()).unwrap();
    let opponent = Profile::get(&core, &identity, 4, ProfileSettings::default()).unwrap();
    let choice = strategy::choose(
        &core,
        &profile,
        &[opponent],
        999,
        &PortfolioSettings::default(),
        &identity,
    )
    .unwrap();
    let tree = strategy::Tree::new(&core, 18, ResearchSettings::default()).unwrap();
    let plan = strategy::build_plan(&tree, &choice, "PCore001", 0.15).unwrap();
    strategy::validate_coverage_share(0.15).unwrap();
    assert!(plan.name.starts_with("civ-strategy/0.15/"));
    assert!(plan.name.ends_with(&choice.input_hash));
    assert!(!plan.steps.is_empty());
    assert!(
        plan.steps
            .iter()
            .any(|s| s.action == strategy::Kind::Develop)
    );
    assert!(
        plan.steps
            .iter()
            .any(|s| s.action == strategy::Kind::Station)
    );
    assert!(strategy::validate_plan(&tree, "PCore001", &plan).is_ok());
    let mut share = 0.0;
    let mut opening = 0;
    assert!(strategy::try_read(&plan, &mut share, &mut opening));
    assert!((share - 0.15).abs() < f64::EPSILON);
    assert!(opening >= 0 && opening as usize <= plan.steps.len());
    assert!(strategy::validate_coverage_share(0.30).is_err());
}

#[test]
fn disabled_research_builds_no_fictional_plan() {
    let Some(core) = core() else { return };
    let identity = identity(&core);
    let settings = ProfileSettings {
        developments: false,
        ..ProfileSettings::default()
    };
    let profile = Profile::get(&core, &identity, 4, settings).unwrap();
    let opponent = Profile::get(&core, &identity, 18, settings).unwrap();
    let choice = strategy::choose(
        &core,
        &profile,
        &[opponent],
        999,
        &PortfolioSettings::default(),
        &identity,
    )
    .unwrap();
    let tree = strategy::Tree::new(&core, 4, settings.research()).unwrap();
    let plan = strategy::build_plan(&tree, &choice, "PCore001", 0.15).unwrap();
    assert!(plan.steps.is_empty());
    assert!(profile.routes.is_empty());
}

#[test]
fn invalid_profiles_are_refused_with_the_c_sharp_message() {
    let Some(core) = core() else { return };
    let identity = identity(&core);
    let settings = ProfileSettings {
        miners: 200,
        ..ProfileSettings::default()
    };
    let error = Profile::get(&core, &identity, 18, settings).unwrap_err();
    assert_eq!(
        error,
        "initialMinersPerTeam must be between 0 and 127 (native char)"
    );
    let invalid = PortfolioSettings {
        funding: 0.0,
        ..PortfolioSettings::default()
    };
    let profile = Profile::get(&core, &identity, 18, ProfileSettings::default()).unwrap();
    let opponent = Profile::get(&core, &identity, 4, ProfileSettings::default()).unwrap();
    assert_eq!(
        strategy::choose(&core, &profile, &[opponent], 999, &invalid, &identity).unwrap_err(),
        "invalid public portfolio assumptions"
    );
}

#[test]
fn receipts_and_telemetry_are_attributed_with_bounded_windows() {
    let Some(core) = core() else { return };
    let identity = identity(&core);
    let world = WorldFacts {
        match_no: 7,
        cookie: 11,
        sides: vec![(0, 18, vec![1050]), (1, 4, vec![1051])],
    };
    let settings = ResearchSettings::default();
    let mut strategy = Strategy::new(true, "PCore001".into(), 0.15, 1.0);
    strategy
        .initialize(
            &core,
            &identity,
            &world,
            &settings,
            60.0,
            999,
            "m2xspiderw.igc",
            None,
            false,
            Some(1.0),
            "",
        )
        .unwrap();
    strategy.record_inventory(1, 0, 14, &[], 0.0);
    strategy.event(0, "part", 33, 14, 2.0, 0.0);
    strategy.record_damage(
        0,
        14,
        Some(0),
        strategy::Hit {
            kind: strategy::HitKind::Gun,
            weapon_kind: strategy::HitKind::None,
            source_id: 33,
        },
        2,
        100.5,
        40.25,
    );
    strategy.record_payday(0, 2500.0);
    strategy.record_ore(0, 12.5, 34.75);
    strategy.record_station(1, Some(0));
    let mut side0 = SideCoverage {
        side: 0,
        civ: 18,
        ..SideCoverage::default()
    };
    side0.skills[0] = 3; // Guns
    let runtime = vec![
        SideRuntime {
            coverage: side0,
            miners: 0,
            ore_aboard: 0.0,
        },
        SideRuntime {
            coverage: SideCoverage {
                side: 1,
                civ: 4,
                ..SideCoverage::default()
            },
            miners: 0,
            ore_aboard: 0.0,
        },
    ];
    let lines = strategy.flush(&core, &world, 60.0, false, true, &runtime);
    assert_eq!(lines.len(), 4, "two choices + window + coverage: {lines:?}");
    assert!(lines[0].starts_with("[civ-strategy] {\"kind\":\"choice\""));
    assert!(lines[1].starts_with("[civ-strategy] {\"kind\":\"choice\""));
    assert!(lines[2].starts_with("[civ-strategy] {\"kind\":\"window\""));
    assert!(lines[3].starts_with("[civ-coverage] {\"kind\":\"window\""));
    assert!(lines[2].contains("\"paydays\":1"), "{}", lines[2]);
    assert!(lines[2].contains("\"stationKills\":1"), "{}", lines[2]);
    assert!(lines[3].contains("\"stage\":\"hit\""), "{}", lines[3]);
    assert!(lines[3].contains("\"stage\":\"fired\""), "{}", lines[3]);
    assert!(lines[3].contains("\"mechanism\":\"Guns\""), "{}", lines[3]);
    assert!(strategy.sequence() == 1);
    // A second flush before the next minute still emits nothing new.
    assert!(
        strategy
            .flush(&core, &world, 90.0, false, true, &runtime)
            .is_empty()
    );
    // Research attribution is one line per completion, then a scoped summary.
    let research = strategy.research_done(&world, 0, 18, "Gigacorp", 222, "Weedcore 03", 20.125);
    assert_eq!(research.len(), 2);
    assert!(research[0].starts_with("[civ-strategy] {\"kind\":\"research\""));
    assert!(research[1].contains("at sim-t 20.125"));
    let summary = strategy.research_summary(&[(0, 18), (1, 4)], 7);
    assert_eq!(summary.len(), 2);
    assert!(summary[0].contains("side 0 civ 18: 1 developments, first at 20.125, last at 20.125"));
    assert!(summary[1].contains("0 developments, first at none, last at none"));
    let plan = strategy.plan(0).unwrap();
    assert!(
        plan.steps
            .iter()
            .any(|s| s.action == strategy::Kind::Develop)
    );
}

#[test]
fn disabled_strategy_owner_is_silent() {
    let Some(core) = core() else { return };
    let mut strategy = Strategy::new(false, "PCore001".into(), 0.15, 1.0);
    strategy.record_inventory(1, 0, 14, &[(33, 1)], 1.0);
    strategy.event(0, "hull", 14, 14, 1.0, 1.0);
    strategy.record_payday(0, 1.0);
    let world = WorldFacts {
        match_no: 1,
        cookie: 1,
        sides: vec![(0, 18, vec![])],
    };
    assert!(
        strategy
            .flush(&core, &world, 60.0, true, true, &[])
            .is_empty()
    );
    // The strategy receipt is gated; the per-completion attribution is not.
    let line = strategy.research_done(&world, 0, 18, "Gigacorp", 222, "Weedcore 03", 1.0);
    assert_eq!(line.len(), 1);
    assert!(line[0].starts_with("[research-done] side 0 civ 18"));
    assert!(strategy.plan(0).is_none());
}
