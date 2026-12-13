#![forbid(unsafe_code)]
//! RS-H69N independent production-C# tapes plus owner boundary tests.
#[path = "../../tools/rs-jobs-support-oracle/support.rs"]
mod driver;
use allegiance_server::sim::{
    jobs_econ::Job,
    jobs_support::{Support, defend, retreat, wingman::Own},
    motion::Vector,
    orders::slots::{self, Reference, Slots, Type},
};
fn reference(case: &str) {
    let root = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../tests/Allegiance.Server.Rust.Tests/fixtures/jobs-support");
    let unpack = |suffix: &str| {
        let output = std::process::Command::new("gzip")
            .args(["-dc"])
            .arg(root.join(format!("{case}.{suffix}.gz")))
            .output()
            .unwrap();
        assert!(
            output.status.success(),
            "committed public C# reference {case}"
        );
        output.stdout
    };
    let script = serde_json::from_slice(&unpack("script.json")).unwrap();
    assert_eq!(
        driver::run(&script).as_bytes(),
        unpack("trace"),
        "C# tape {case}"
    );
}
macro_rules! differential {($($name:ident),+$(,)?) => {$(#[test] fn $name(){reference(&stringify!($name).replace('_',"-"));})+};}
differential! {
    defend_acquire, defend_unarmed, defend_nanite, defend_zero_power, defend_allied,
    defend_ranges, defend_runaway, defend_invalid, defend_visibility, retreat_wingman, retreat_nanite,
    retreat_station_exempt, retreat_typed_station_exempt, retreat_carrier_exempt, retreat_player_exempt, retreat_gates,
    retreat_saved_defend, retreat_saved_goto, retreat_saved_pickup, retreat_saved_interrupted,
    retreat_miner_restore, retreat_miner_redecide, retreat_builder, retreat_builder_remote,
    retreat_builder_no_repair, retreat_layer, retreat_shield, retreat_destination_ship,
    retreat_destination_tie, retreat_destination_near_station, retreat_destination_no_land,
    retreat_destination_bfs, retreat_destination_none,
}
fn reference_id(handle: u64, kind: Type) -> Reference {
    Reference {
        handle,
        kind,
        wire_id: handle as i16,
    }
}
#[test]
fn defend_absent_target_does_not_spend_cooldown_and_cross_sector_disengages() {
    let mut support = Support::default();
    let mut slots = Slots::default();
    slots.npc = true;
    slots.pilot = 2;
    slots.check_cooldown = 3;
    let own = Own {
        sector: Some(0),
        side: Some(0),
        position: Vector::ZERO,
        radius: 5.0,
        scanner: 10000.0,
    };
    assert!(defend::tick(&mut support, &mut slots, &own, None, None, true, &[], &[]).is_none());
    assert_eq!(slots.check_cooldown, 3);
    support.defend = Some(1);
    support.attack = Some(2);
    support.command_target = Some(2);
    slots.check_cooldown = 0;
    slots.missile_lock = 0.75;
    let charge = defend::Charge {
        handle: 1,
        sector: Some(1),
        position: Vector::ZERO,
    };
    assert!(
        defend::tick(
            &mut support,
            &mut slots,
            &own,
            Some(charge),
            None,
            true,
            &[],
            &[]
        )
        .is_none()
    );
    assert_eq!(
        (support.attack, support.command_target, slots.check_cooldown),
        (None, None, 200)
    );
    assert_eq!(slots.missile_lock, 0.0);
}
#[test]
fn retreat_ripcord_gate_allows_an_existing_retreat_and_cancels_on_new_plan() {
    let mut state = retreat::State::default();
    let mut s = Support::default();
    let mut slots = Slots::default();
    let mut job = Job::new(1);
    slots.npc = true;
    slots.pilot = 2;
    slots.fraction = 0.5;
    slots.time_ran_away = 1000.0;
    let mut f = retreat::Facts {
        parent: false,
        building: false,
        docked: false,
        dead: false,
        ripcording: true,
        sector: Some(0),
        position: Vector::ZERO,
        behaviour: 0x20,
        nanite_primary: false,
        accepted_station: false,
        shield: None,
        build: None,
        local_repair: None,
        destination: Some(retreat::Destination {
            reference: reference_id(100, Type::Station),
            goal: retreat::Goal {
                sector: 0,
                position: Vector::ZERO,
            },
            friendly: true,
            repair: true,
        }),
        old_miner_sector: None,
    };
    assert_eq!(
        retreat::tick(&mut state, &mut s, &mut slots, &mut job, f, 1031.0, &mut ()).action,
        retreat::Action::None
    );
    f.ripcording = false;
    assert_eq!(
        retreat::tick(&mut state, &mut s, &mut slots, &mut job, f, 1031.0, &mut ()).action,
        retreat::Action::Started
    );
    f.ripcording = true;
    slots.fraction = 0.6;
    assert_eq!(
        retreat::tick(&mut state, &mut s, &mut slots, &mut job, f, 1041.0, &mut ()).action,
        retreat::Action::Restored
    );
    f.ripcording = false;
    slots.fraction = 0.5;
    slots.fraction_last_order = 1.0;
    retreat::tick(&mut state, &mut s, &mut slots, &mut job, f, 1051.0, &mut ());
    assert!(state.previous.is_some());
    slots.plan_changed();
    state.plan_changed();
    assert!(state.previous.is_none());
    assert!(state.repair_ship.is_none());
    assert_eq!(state.interval, 10.0);
    assert!(!slots.running_away);
    assert_eq!(slots.commands[slots::PLAN].id, slots::GOTO);
}
