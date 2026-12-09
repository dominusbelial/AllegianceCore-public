#![forbid(unsafe_code)]
use allegiance_server::sim::{
    dock,
    jobs_econ::{building::Phase, layer::Expendable, *},
    motion::Vector,
    orders::{Objective, native, navigation},
};
#[path = "jobs_econ_support.rs"]
mod support;
use support::*;
#[test]
fn capacity_prevents_losing_rock_ore_and_full_miner_sells_once() {
    let (mut w, mut j, mut scratch) = fixture(1);
    j.job_mut(1).unwrap().ore = 89.75;
    j.mining_tick(&mut w, 0, 1001.0, 1.0, 0.0, &mut scratch, &mut ());
    assert_eq!(j.job(1).unwrap().ore, 90.0);
    assert_eq!(j.rock(700).unwrap().ore, 9999.75);
    struct Money(i64);
    impl Site for Money {
        fn credit(&mut self, _: i16, x: i64) {
            self.0 += x;
        }
    }
    let mut site = Money(0);
    assert!(j.dock_sale(&mut w, 1, 100, &mut site));
    assert_eq!(site.0, 7200);
    assert!(!j.dock_sale(&mut w, 1, 100, &mut site));
}
#[test]
fn enemy_ready_contender_blocks_everyone_but_traveler_does_not() {
    let (mut w, mut j, mut scratch) = fixture(2);
    w.ship_mut(2).unwrap().side = Some(1);
    j.mining_tick(&mut w, 0, 1001.0, 1.0, 0.0, &mut scratch, &mut ());
    assert_eq!(j.rock(700).unwrap().ore, 10000.0);
    w.ship_mut(2).unwrap().equipment.kinematics.velocity = Vector([1.0, 0.0, 0.0]);
    j.mining_tick(&mut w, 0, 1002.0, 1.0, 0.0, &mut scratch, &mut ());
    assert_eq!(j.job(1).unwrap().ore, 1.0);
}
#[test]
fn least_ore_and_registration_tie_redirect_only_own_side() {
    let (mut w, mut j, mut scratch) = fixture(3);
    j.job_mut(1).unwrap().ore = 5.0;
    j.sides[0].ally = Some(0);
    j.sides[1].ally = Some(0);
    w.ship_mut(3).unwrap().side = Some(1);
    j.mining_tick(&mut w, 0, 1001.0, 1.0, 0.0, &mut scratch, &mut ());
    assert_eq!(j.job(2).unwrap().ore, 1.0);
    assert_eq!(j.job(1).unwrap().plan, Some(100));
    assert_eq!(j.job(3).unwrap().mining_target, Some(700));
}
#[test]
fn depleted_partial_hold_routes_home_instead_of_mining_ghost_rock() {
    let (mut w, mut j, mut scratch) = fixture(1);
    j.rock_mut(700).unwrap().ore = 0.25;
    j.mining_tick(&mut w, 0, 1001.0, 1.0, 0.0, &mut scratch, &mut ());
    let m = j.job(1).unwrap();
    assert_eq!(m.ore, 0.25);
    assert_eq!(m.plan, Some(100));
    assert!(!m.is_mining);
    assert_eq!(m.mining, None);
}
#[test]
fn strict_proximity_and_speed_edges_include_player_boundary_only() {
    let (mut w, j, _) = fixture(1);
    w.ship_mut(1).unwrap().position = Vector([0.0, 0.0, 55.0]);
    assert!(!j.ready(&w, 1, 700));
    w.ship_mut(1).unwrap().pilot_type = 10;
    assert!(j.ready(&w, 1, 700));
    w.ship_mut(1).unwrap().equipment.kinematics.velocity = Vector([1.0, 0.0, 0.0]);
    assert!(!j.ready(&w, 1, 700));
}
#[test]
fn killed_full_miner_keeps_cargo_and_never_awards_money() {
    let (mut w, mut j, mut scratch) = fixture(1);
    j.job_mut(1).unwrap().ore = 90.0;
    w.ship_mut(1).unwrap().fraction = 0.0;
    j.preplot(&mut w, 1, 1001.0, &mut scratch, &mut ());
    j.mining_tick(&mut w, 0, 1001.0, 1.0, 0.0, &mut scratch, &mut ());
    assert_eq!(j.job(1).unwrap().ore, 90.0);
    assert_eq!(j.job(1).unwrap().plan, None);
}
#[test]
fn interrupted_build_releases_rock_and_second_builder_gets_full_duration() {
    let (mut w, mut j, mut scratch) = fixture(2);
    builder(&mut w, &mut j, 1);
    builder(&mut w, &mut j, 2);
    let first = j.start_build(&mut w, 1, 700, 1000.0, &mut ()).unwrap();
    assert!(j.start_build(&mut w, 2, 700, 1000.0, &mut ()).is_none());
    w.ship_mut(1).unwrap().fraction = 0.0;
    j.effects_tick(&mut w, 0, 1010.0, &mut scratch, &mut ());
    assert!(j.effects.iter().find(|e| e.id == first).unwrap().terminated);
    assert!(j.rock(700).unwrap().live);
    j.start_build(&mut w, 2, 700, 1011.0, &mut ()).unwrap();
    j.effects_tick(&mut w, 0, 1040.999, &mut scratch, &mut ());
    assert!(j.rock(700).unwrap().live);
    j.effects_tick(&mut w, 0, 1041.0, &mut scratch, &mut ());
    assert_eq!(j.rock(700).unwrap().replacement, Some(1000));
    assert!(!w.members(0).contains(&2));
    assert_eq!(w.stations.last().unwrap().shield, 0.0);
}
#[test]
fn asteroid_update_completes_before_mining_and_preserves_effect_until_fade_end() {
    let (mut w, mut j, mut scratch) = fixture(1);
    builder(&mut w, &mut j, 1);
    j.start_build(&mut w, 1, 700, 1000.0, &mut ());
    j.mining_tick(&mut w, 0, 1030.0, 0.0, 0.0, &mut scratch, &mut ());
    assert!(!j.rock(700).unwrap().live);
    assert!(j.effects[0].completed);
    assert!(!j.effects[0].terminated);
    j.effects_tick(&mut w, 0, 1040.0, &mut scratch, &mut ());
    assert!(j.effects[0].terminated);
}
#[test]
fn effect_samples_are_absolute_and_repeated_same_time_is_idempotent() {
    let (mut w, mut j, _) = fixture(1);
    builder(&mut w, &mut j, 1);
    j.start_build(&mut w, 1, 700, 1000.0, &mut ());
    j.effects[0].update(1015.0, 20.0);
    let first = j.effects[0].phase.radius.to_bits();
    j.effects[0].update(1015.0, 20.0);
    assert_eq!(first, j.effects[0].phase.radius.to_bits());
    assert_eq!(
        Phase::at(20.0, Vector::ZERO, Vector::ZERO, 20.0, 100.0).alpha,
        0.5
    );
    assert_eq!(
        Phase::at(30.0, Vector::ZERO, Vector::ZERO, 20.0, 100.0).alpha,
        1.0
    );
}
#[test]
fn builder_approach_uses_h45_enter_then_collision_starts_only_when_drilling() {
    let (mut w, mut j, _) = fixture(1);
    builder(&mut w, &mut j, 1);
    j.rock_mut(700).unwrap().axis = Vector([0.0, 0.0, 1.0]);
    let goal = j.goal(&w, 1).unwrap();
    assert_eq!(goal.objective, Objective::Enter);
    let mover = navigation::mover(w.ship(1).unwrap(), [1.0; 4]);
    let _ = native::execute(&mover, &goal, &[], &[], native::Options::default());
    assert!(!j.builder_contact(&mut w, 1, 700, 1000.0, &mut ()));
    j.job_mut(1).unwrap().drilling = true;
    assert!(j.builder_contact(&mut w, 1, 700, 1000.0, &mut ()));
}
#[test]
fn layers_park_without_deploying_and_native_completion_is_required() {
    let (mut w, mut j, mut scratch) = fixture(1);
    w.ship_mut(1).unwrap().pilot_type = LAYER;
    let m = j.job_mut(1).unwrap();
    m.mining_target = None;
    m.laid_type = Some(Expendable::Mine(77));
    m.native = true;
    j.preplot(&mut w, 1, 1000.0, &mut scratch, &mut ());
    assert_eq!(j.job(1).unwrap().layer_target, Some(700));
    assert!(!j.try_lay(&mut w, 1, 1000.0, &mut ()));
    j.arm_layer(&w, 1, 0, Vector::ZERO, Vector::ZERO, 30.0, Some(40.0));
    assert!(!j.try_lay(&mut w, 1, 1001.0, &mut ()));
    j.job_mut(1).unwrap().layer_finished = true;
    assert!(j.try_lay(&mut w, 1, 1001.0, &mut ()));
    assert!(j.job(1).unwrap().lay.is_none());
}
#[test]
fn callbacks_can_retire_a_later_miner_without_stale_ore_award() {
    let (mut w, mut j, mut scratch) = fixture(2);
    let mut rock = j.rocks[0].clone();
    rock.id = 701;
    rock.position = Vector([1000.0, 0.0, 0.0]);
    j.rocks.push(rock);
    j.job_mut(2).unwrap().mining_target = Some(701);
    w.ship_mut(2).unwrap().position = Vector([1000.0, 0.0, 40.0]);
    struct Kill;
    impl Site for Kill {
        fn event(&mut self, _: &mut Jobs, w: &mut dock::World, e: Event) {
            if matches!(e, Event::Mine { ship: 1, .. }) {
                w.retire(2);
            }
        }
    }
    j.mining_tick(&mut w, 0, 1001.0, 1.0, 0.0, &mut scratch, &mut Kill);
    assert_eq!(j.job(2).unwrap().ore, 0.0);
}
#[test]
fn ready_mining_controls_hold_position_and_drop_thrust_and_weapon_inputs() {
    let (mut w, j, _) = fixture(1);
    w.ship_mut(1).unwrap().equipment.state_m = 0x7fff;
    assert!(j.mining_controls(&mut w, 1, 1000.05, [1.0; 4]));
    let s = w.ship(1).unwrap();
    assert_eq!(s.equipment.inputs.controls.axes[2], 1.0);
    assert_eq!(s.equipment.inputs.controls.throttle, -1.0);
    assert_eq!(s.equipment.state_m, 0x2003);
}
#[test]
fn illegal_accepted_enemy_base_falls_back_to_ore_job_through_h45_legality() {
    let (mut w, mut j, mut scratch) = fixture(1);
    w.stations[0].side = 1;
    let m = j.job_mut(1).unwrap();
    m.mining_target = None;
    m.accepted = Some(100);
    m.accepted_command = 5;
    j.preplot(&mut w, 1, 1001.0, &mut scratch, &mut ());
    assert_eq!(j.job(1).unwrap().plan, None);
    assert_eq!(j.job(1).unwrap().mining_target, Some(700));
}
#[test]
fn wrong_build_mask_is_refused_and_explicit_build_ends_retreat() {
    let (mut w, mut j, _) = fixture(1);
    builder(&mut w, &mut j, 1);
    j.rocks[0].capabilities = 1;
    assert!(j.start_build(&mut w, 1, 700, 1000.0, &mut ()).is_none());
    assert!(j.rocks[0].effect.is_none());
    j.job_mut(1).unwrap().running = true;
    assert!(j.set_build(1, 700));
    assert!(!j.job(1).unwrap().running);
}
#[test]
fn current_miner_can_be_retired_during_ore_report_without_a_stale_lookup() {
    let (mut w, mut j, mut scratch) = fixture(1);
    j.job_mut(1).unwrap().rate = 4.0;
    struct Retire;
    impl Site for Retire {
        fn event(&mut self, _: &mut Jobs, w: &mut dock::World, e: Event) {
            if matches!(e, Event::OreReport { .. }) {
                w.retire(1);
            }
        }
    }
    j.mining_tick(&mut w, 0, 1001.0, 1.0, 0.0, &mut scratch, &mut Retire);
    assert_eq!(j.job(1).unwrap().ore, 4.0);
    assert!(w.ship(1).is_none());
}
#[test]
fn replacement_orientation_preserves_native_record_signed_zero_axes() {
    let (mut w, mut j, mut scratch) = fixture(1);
    builder(&mut w, &mut j, 1);
    j.start_build(&mut w, 1, 700, 1000.0, &mut ());
    j.effects_tick(&mut w, 0, 1030.0, &mut scratch, &mut ());
    let o = w.stations.last().unwrap().orientation;
    assert_eq!(o.backward().0[0].to_bits(), (-0.0f32).to_bits());
    assert_eq!(o.backward().0[1].to_bits(), (-0.0f32).to_bits());
    assert_eq!(o.forward(), Vector([0.0, 0.0, 1.0]));
}
#[test]
fn dock_sale_positive_gate_and_saturating_int64_conversion_match_dotnet_ten() {
    let (mut w, mut j, _) = fixture(1);
    struct Credit(i64, usize);
    impl Site for Credit {
        fn credit(&mut self, _: i16, x: i64) {
            self.0 = x;
            self.1 += 1;
        }
    }
    let mut host = Credit(0, 0);
    j.job_mut(1).unwrap().ore = 1e20;
    assert!(j.dock_sale(&mut w, 1, 100, &mut host));
    assert_eq!(host.0, i64::MAX);
    j.job_mut(1).unwrap().ore = f32::NAN;
    assert!(!j.dock_sale(&mut w, 1, 100, &mut host));
    assert!(j.job(1).unwrap().ore.is_nan());
    assert_eq!(host.1, 1);
}
#[test]
fn ore_sale_strategy_credit_payday_and_hold_clear_keep_native_order() {
    let (mut w, mut j, _) = fixture(1);
    j.job_mut(1).unwrap().ore = 7.0;
    struct Order(u8);
    impl Site for Order {
        fn event(&mut self, j: &mut Jobs, _: &mut dock::World, event: Event) {
            if let Event::Sale { ship, .. } = event {
                assert_eq!(self.0, 0);
                assert_eq!(j.job(ship).unwrap().ore, 7.0);
                self.0 = 1;
            }
        }
        fn credit(&mut self, _: i16, _: i64) {
            assert_eq!(self.0, 1);
            self.0 = 2;
        }
        fn payday(&mut self, j: &mut Jobs, _: &mut dock::World, _: i16, _: f32) {
            assert_eq!(self.0, 2);
            assert_eq!(j.job(1).unwrap().ore, 7.0);
            self.0 = 3;
        }
    }
    let mut order = Order(0);
    assert!(j.dock_sale(&mut w, 1, 100, &mut order));
    assert_eq!(order.0, 3);
    assert_eq!(j.job(1).unwrap().ore, 0.0);
}
