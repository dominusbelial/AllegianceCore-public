#[path = "../../tools/rs-process-oracle/live_world.rs"]
mod driver;
use std::path::{Path, PathBuf};
fn fixture() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../tests/Allegiance.Server.Rust.Tests/fixtures/process/live-world.json")
}
#[test]
fn graph_runs_motion_equipment_weapons_and_two_sector_cadence() {
    let trace = driver::trace(&fixture());
    assert_eq!(trace.as_array().unwrap().len(), 40);
    let last = &trace[39];
    assert_ne!(
        last["ships"][2]["position"],
        trace[0]["ships"][2]["position"]
    );
    assert!(
        trace
            .as_array()
            .unwrap()
            .iter()
            .any(|row| !row["shots"].as_array().unwrap().is_empty())
    );
}

#[test]
fn construction_consumes_builder_and_rock_registers_one_shared_station() {
    let (mut world, _) = driver::load(&fixture());
    let rock = world
        .state
        .static_views()
        .find(|s| s.kind == 5 && s.wire_id == 201)
        .unwrap();
    let actor = world.state.actor(900).unwrap().identity;
    let handle = world.state.actor(900).unwrap().handle;
    assert!(world.start_build(900, 201, 0, 0.0));
    assert!(!world.start_build(900, 201, 0, 0.0));
    for i in 1..=600 {
        world.update(f64::from(i) * 0.05).unwrap();
    }
    assert!(
        world.state.ships.ship(actor).is_none(),
        "constructor consumed by H46"
    );
    assert!(!world.state.jobs.rock(rock.identity).unwrap().live);
    let station = world
        .state
        .static_views()
        .find(|s| s.kind == 1 && s.wire_id == 9187)
        .unwrap();
    assert!(
        world.state.ships.station(station.identity).is_some(),
        "same H43 identity"
    );
    assert!(station.live);
    assert_eq!(station.fraction, rock.fraction);
    assert!(
        world.stages.model(handle).is_none(),
        "H36 membership retired synchronously"
    );
    assert_eq!(world.state.economy.side(0).unwrap().station_income, 6);
    assert!(world.state.actor(900).is_none());
    assert!(world.transit.flight(actor).is_none());
    assert_eq!(
        world.state.wire_for_identity(actor),
        Some(900),
        "old rounds retain source identity"
    );
    let fresh = world
        .insert_ship(
            900,
            0,
            Some(1),
            1,
            allegiance_server::sim::motion::Vector::ZERO,
            30.0,
            None,
        )
        .unwrap();
    assert_ne!(fresh, actor);
    world.update(30.05).unwrap();
    assert_eq!(world.state.actor(900).unwrap().identity, fresh);
}

#[test]
fn stationary_player_mines_live_rock_at_real_sector_phase() {
    let (mut world, _) = driver::load(&fixture());
    let id = world.state.actor(900).unwrap().identity;
    world.state.ship_mut(900).unwrap().position =
        allegiance_server::sim::motion::Vector([1040.0, 0.0, 0.0]);
    world.state.ship_mut(900).unwrap().equipment.state_m = 0;
    world.update(0.1).unwrap();
    assert_eq!(
        world.state.jobs.job(id).unwrap().ore.to_bits(),
        0.1f32.to_bits()
    );
    let rock = world
        .state
        .static_views()
        .find(|s| s.wire_id == 200 && s.kind == 5)
        .unwrap();
    assert_eq!(rock.ore.unwrap().to_bits(), 89.9f32.to_bits());
}

fn reference(case: &str) {
    let root = fixture().parent().unwrap().to_path_buf();
    let actual = driver::trace(&root.join(format!("{case}.json")));
    let file = Path::new(env!("CARGO_MANIFEST_DIR")).join(format!(
        "../../tools/rs-process-oracle/goldens/{case}.json.gz"
    ));
    let unpack = std::process::Command::new("gzip")
        .arg("-dc")
        .arg(file)
        .output()
        .expect("gzip required for public reference tapes");
    assert!(unpack.status.success(), "C# reference {case}");
    let expected: serde_json::Value = serde_json::from_slice(&unpack.stdout).unwrap();
    let actual = actual.as_array().unwrap();
    let expected = expected.as_array().unwrap();
    assert_eq!(actual.len(), expected.len(), "{case} snapshot count");
    for (tick, (a, e)) in actual.iter().zip(expected).enumerate() {
        for key in e.as_object().unwrap().keys() {
            assert!(
                a[key] == e[key],
                "{case} tick {tick} field {key} differs from independent C# reference"
            );
        }
    }
}
macro_rules! differential {
    ($($name:ident=>$case:literal),+$(,)?)=>{$(
        #[test] fn $name() { reference($case); }
    )+};
}
differential! {
    csharp_motion_fire_visibility => "live-world",
    csharp_player_mining => "live-mining",
    csharp_construction_completion_regeneration => "live-construction",
    csharp_legacy_miner_plan_timing => "live-miner",
    csharp_native_goto_ship_phases => "live-miner-native",
    csharp_cloak_shield_afterburner => "live-resources",
    csharp_chunk_duplicate_fractional_clocks => "live-clocks",
    csharp_contact_hp_damage_separation => "live-contacts",
    csharp_contested_mining => "live-contested",
    csharp_cross_sector_warp_rebase => "live-warp",
    csharp_research_completion_attributes => "live-research",
    csharp_dock_ore_sale => "live-dock",
    csharp_mining_contact_exclusion => "live-mining-contact",
    csharp_boundary_damage_bypasses_shield => "live-bounds",
    csharp_crowding_damage_shield_pool => "live-crowded",
    csharp_contact_and_proximity_rescue => "live-rescue",
    csharp_rescue_cross_sector_registration => "live-rescue-cross-sector",
    csharp_refused_rescue_falls_through => "live-rescue-refused",
    csharp_station_rescue_host_drain => "live-station-rescue",
    csharp_friendly_station_contact_preemption => "live-friendly-dock-contact",
    csharp_station_research_damage_attributes => "live-station-research",
    csharp_station_research_collision_pool => "live-station-research-contact",
    csharp_retired_launcher_recycled_wire_id => "live-recycled-launcher",
    csharp_new_station_initial_visibility => "live-construction-seen",
    csharp_active_part_signature_and_cloak_visibility => "live-signatures",
    csharp_projectile_expiry_before_late_ship_parts => "live-burnout-order",
    csharp_projectile_expiry_after_global_native_execute => "live-burnout-native",
    csharp_global_contact_order_across_late_ship_boundary => "live-global-contact-order",
    csharp_treasure_drift_and_expiry => "live-treasure-drift",
    csharp_treasure_powerup_offer_and_cash => "live-treasure-awards",
    csharp_contested_treasure_owner => "live-treasure-contested",
    csharp_flag_acceptance_and_pending_host_awards => "live-treasure-flags",
    csharp_treasure_references_across_chunks => "live-treasure-chunks",
    csharp_treasure_payday_regeneration => "live-treasure-regen",
    csharp_shared_projectile_and_treasure_wire_allocator => "live-treasure-fire-regen",
    csharp_treasure_wire_allocation_skips_live_ship => "live-treasure-wire-space",
    csharp_lethal_contact_global_retirement => "live-lethal-global-contact",
    csharp_lethal_projectile_expiry_retirement => "live-lethal-expiry",
    csharp_station_destruction_changes_payday => "live-lethal-station",
    csharp_rock_destruction_changes_membership => "live-lethal-rock",
    csharp_lethal_station_collision_null_credit => "live-lethal-station-contact",
    csharp_best_damage_kill_credit_and_offer_clear => "live-kill-credit",
    csharp_bounds_callback_preserves_offer_and_visibility => "live-lethal-bounds",
    csharp_friendly_contact_ship_credit_immunity => "live-friendly-contact-immunity",
    csharp_nanite_legacy_motion_damage_and_credit => "live-nanite-legacy",
    csharp_nanite_native_motion_damage_and_credit => "live-nanite-native",
    csharp_nanite_turning_and_clip => "live-nanite-turn",
    csharp_nanite_bomber_credit_bonus => "live-nanite-bomber",
    csharp_nanite_station_legacy => "live-nanite-station-legacy",
    csharp_nanite_station_native => "live-nanite-station-native",
    csharp_nanite_warp_legacy => "live-nanite-warp-legacy",
    csharp_nanite_warp_native_personal_scanner => "live-nanite-warp-native",
    csharp_nanite_rejects_hostile_target => "live-nanite-invalid-target",
    csharp_imported_map_sector_starts_active => "live-mine-exported-map",
    csharp_mine_native_phase_order => "live-mine-native",
    csharp_mine_inactive_sector_gating => "live-mine-inactive",
    csharp_mine_strict_expiry => "live-mine-expiry",
    csharp_mine_moving_dwell_and_sparks => "live-mine-moving",
    csharp_mine_worst_field_and_reverse_ship_cues => "live-mine-worst",
    csharp_mine_blast_strength_and_removal => "live-mine-blast",
    csharp_mine_expiry_before_blast_group => "live-mine-expiry-blast-order",
    csharp_mine_recycled_launcher_identity => "live-mine-recycled-launcher",
    csharp_dead_ship_part_loot_drop => "live-loot-kill",
    csharp_dead_ship_ammo_pack_loot_drop => "live-loot-ammo",
    csharp_dead_ship_fuel_pack_loot_drop => "live-loot-fuel",
    csharp_flag_secure_at_own_station => "live-flag-secure",
    csharp_flag_not_secured_at_foreign_station => "live-flag-secure-refused",
    csharp_peer_dock_restock_refills_pools => "live-dock-restock",
    csharp_board_refund_and_turret_seat => "live-board-refund",
    csharp_capture_base_counter => "live-capture",
    csharp_carrier_landing_restock_and_relaunch_pose => "live-carrier-relaunch",
    csharp_wingman_ammo_resupply_latch => "live-wingman-resupply",
    csharp_allied_wingman_repair => "live-repair-allied",
    csharp_allied_visibility_and_export_latch => "live-alliance-visibility",
    csharp_automatic_ripcord_request => "live-auto-ripcord",
}

#[test]
fn recycled_wire_id_does_not_resolve_old_stage_or_runtime_identity() {
    let (mut world, _) = driver::load(&fixture());
    let old = world.state.actor(900).unwrap();
    let (identity, handle) = (old.identity, old.handle);
    assert!(world.retire_ship(900));
    assert!(!world.retire_ship(900));
    let fresh = world
        .insert_ship(
            900,
            0,
            Some(0),
            0,
            allegiance_server::sim::motion::Vector::ZERO,
            0.0,
            None,
        )
        .unwrap();
    assert_ne!(fresh, identity);
    assert!(world.state.ships.ship(identity).is_none());
    assert!(world.stages.model(handle).is_none());
    assert!(world.state.jobs.job(identity).is_none());
    assert!(world.transit.flight(identity).is_none());
    world.update(0.1).unwrap();
    assert_eq!(world.state.actor(900).unwrap().identity, fresh);
}

#[test]
fn separate_incarnations_do_not_share_mutable_world_or_clock() {
    let (mut first, _) = driver::load(&fixture());
    let (second, _) = driver::load(&fixture());
    first.update(0.2).unwrap();
    first.state.ship_mut(900).unwrap().fraction = 0.25;
    assert_eq!(second.state.ship(900).unwrap().fraction, 1.0);
    assert_eq!(second.stages.last_update, 0.0);
    assert!(first.update(0.1).is_err());
    assert_eq!(second.stages.last_update, 0.0);
}

#[test]
fn resolved_cold_world_flags_reach_the_real_tick_graph() {
    use allegiance_server::{
        config::{Inputs, resolve_text},
        server::world,
        tick::{Event, Owner},
    };
    let root = fixture().parent().unwrap().to_path_buf();
    let inputs = Inputs {
        working_directory: root.clone(),
        args: vec![],
        environment: [("ALLEGIANCE_SIM_NATIVE_GOTOPLAN".into(), "off".into())].into(),
        cpus: 4,
    };
    let config = serde_json::json!({
        "artPath":"live","staticCore":"core.igc","port":0,"discovery":{"enabled":false},
        "sim":{"nativeShipPhases":true,"nativeGotoPlan":true,"crowdingPenalty":"off"},
        "games":[{"name":"public cold graph","map":"map.igc","teams":2,"civIds":[0,1],"sideNames":["Gold","Blue"],"initialMinersPerTeam":0,"allowFriendlyFire":true,"treasure":{"playerStartSet":2,"neutralStartSet":3,"playerRegenerateSet":4,"neutralRegenerateSet":5}}]
    });
    let resolved = resolve_text(&inputs, &config.to_string(), &[]).unwrap();
    let cold = world::ColdWorld::load(&resolved, &root).unwrap();
    let mut owner = Owner::new(20);
    let mut runtime = world::boot(&mut owner, &cold).unwrap();
    assert_eq!(runtime.len(), 1);
    // Independently advance the fixed H23 owner, then verify that the process
    // hands that stream to live combat instead of starting the seed again.
    use allegiance_server::data::{net_random::NetRandom, population, topology};
    let input = &cold[0];
    let mut expected = NetRandom::new(input.options.population.mission_seed);
    let seed = topology::select_seed(
        input.options.population.rotation_seed,
        input.options.population.seed,
        Some(&mut expected),
        || unreachable!(),
    );
    population::boot_with(
        &input.core,
        &input.map,
        &input.options,
        &mut NetRandom::new(seed),
        &mut expected,
    )
    .unwrap();
    let mut actual = runtime[0].live.state.random.clone();
    let mut reseeded = NetRandom::new(input.options.population.mission_seed);
    let expected_draws = std::array::from_fn::<_, 8, _>(|_| expected.next_i32());
    assert_ne!(
        expected_draws,
        std::array::from_fn::<_, 8, _>(|_| reseeded.next_i32())
    );
    assert_eq!(
        expected_draws,
        std::array::from_fn::<_, 8, _>(|_| actual.next_i32())
    );
    let live = &mut runtime[0].live;
    assert!(live.stages.native_ship_phases);
    assert_eq!(live.state.treasures.mission.params.player_start_set, 2);
    assert_eq!(live.state.treasures.mission.params.neutral_start_set, 3);
    assert_eq!(live.state.treasures.mission.params.player_regen_set, 4);
    assert_eq!(live.state.treasures.mission.params.neutral_regen_set, 5);
    assert!(
        !live.state.native_goto,
        "resolved environment overrides configured goto"
    );
    assert!(!live.state.crowding);
    live.insert_ship(
        900,
        0,
        Some(0),
        0,
        allegiance_server::sim::motion::Vector::ZERO,
        owner.now,
        None,
    )
    .unwrap();
    assert!(live.mount(900, 101, 0, 1));
    assert!(live.controls(
        900,
        allegiance_server::sim::motion::Controls {
            axes: [0.0; 3],
            throttle: 1.0
        },
        32768
    ));
    let initial_ammo = live.state.ship(900).unwrap().equipment.ammo;
    for _ in 0..20 {
        owner.step(&mut |owner, event| {
            if let Event::Mission(key) = event {
                runtime
                    .iter_mut()
                    .find(|w| w.key == key)
                    .unwrap()
                    .live
                    .update(owner.now)
                    .unwrap();
            }
            Ok(())
        });
    }
    let live = &runtime[0].live;
    assert_eq!(live.stages.last_update, owner.now);
    assert_ne!(
        live.state.ship(900).unwrap().position,
        allegiance_server::sim::motion::Vector::ZERO
    );
    assert!(live.state.ship(900).unwrap().equipment.ammo < initial_ammo);
}

#[test]
fn uncomposed_native_queue_names_the_config_path_during_cold_loading() {
    use allegiance_server::{
        config::{Inputs, resolve_text},
        server::world::ColdWorld,
    };
    let root = fixture().parent().unwrap().to_path_buf();
    let inputs = Inputs {
        working_directory: root.clone(),
        args: vec![],
        environment: Default::default(),
        cpus: 4,
    };
    let config = serde_json::json!({"artPath":"live","staticCore":"core.igc","sim":{"nativeCollisionQueue":true},"games":[{"map":"map.igc","teams":2,"civIds":[0,1],"sideNames":["Gold","Blue"],"initialMinersPerTeam":0}]});
    let resolved = resolve_text(&inputs, &config.to_string(), &[]).unwrap();
    match ColdWorld::load(&resolved, &root) {
        Ok(_) => panic!("uncomposed queue must refuse before listeners start"),
        Err(error) => assert!(error.0.contains("ServerConfig.Sim.NativeCollisionQueue")),
    }
}

#[test]
fn rescue_waits_for_its_real_host_phase_then_clears_docked_flight_input() {
    let path = fixture().parent().unwrap().join("live-rescue.json");
    let (mut world, _) = driver::load(&path);
    for wire in [900, 901] {
        world.controls(
            wire,
            allegiance_server::sim::motion::Controls {
                axes: [0.0; 3],
                throttle: -1.0,
            },
            8,
        );
    }
    let mut recognized = false;
    for i in 1..=20 {
        world.update(f64::from(i) * 0.05).unwrap();
        recognized = world.state.effects.iter().any(|e| {
            matches!(
                e,
                allegiance_server::server::live::Effect::Dock(
                    allegiance_server::sim::dock::Event::RescueAttempt { .. }
                )
            )
        });
        if recognized {
            break;
        }
    }
    assert!(
        recognized,
        "H43 contact/proximity callback must recognize the pair"
    );
    let now = world.stages.last_update;
    assert!(
        world.state.ship(900).unwrap().station.is_none(),
        "recognition is not host placement"
    );
    world.host_phase("rescues", now);
    let station = world.state.ship(900).unwrap().station.unwrap();
    assert_eq!(
        world
            .state
            .static_views()
            .find(|s| s.identity == station)
            .unwrap()
            .wire_id,
        100
    );
    let before = world.state.ship(900).unwrap().equipment.last_update;
    world.host_phase("rescues", now);
    assert_eq!(world.state.ship(900).unwrap().equipment.last_update, before);
    world.controls(
        900,
        allegiance_server::sim::motion::Controls {
            axes: [1.0; 3],
            throttle: 1.0,
        },
        32768,
    );
    world.update(now + 0.05).unwrap();
    let ship = world.state.ship(900).unwrap();
    assert_eq!(ship.equipment.state_m, 0);
    assert_eq!(ship.equipment.inputs.controls.axes, [0.0; 3]);
    assert_eq!(ship.equipment.inputs.controls.throttle, -1.0);
    assert_eq!(
        ship.equipment.kinematics.velocity,
        allegiance_server::sim::motion::Vector::ZERO
    );
}

#[test]
fn treasure_awards_wait_for_the_actual_host_phase() {
    let path = fixture()
        .parent()
        .unwrap()
        .join("live-treasure-awards.json");
    let (mut world, _) = driver::load(&path);
    world.update(0.05).unwrap();
    let ship = world.state.ship(900).unwrap();
    assert!(ship.equipment.ammo < ship.equipment.hull.max_ammo);
    assert_eq!(world.state.actor(900).unwrap().treasure.pending_offer, None);
    assert_eq!(world.state.economy.side(0).unwrap().money, 100);
    assert_eq!(
        world.state.treasures.mission.sectors[0]
            .treasures
            .iter()
            .filter(|t| t.alive)
            .count(),
        4
    );
    world.host_phase("treasurePickups", 0.05);
    let ship = world.state.ship(900).unwrap();
    assert_eq!(ship.equipment.ammo, ship.equipment.hull.max_ammo);
    assert_eq!(ship.fraction, 1.0);
    assert_eq!(
        world.state.actor(900).unwrap().treasure.pending_offer,
        Some((101, 1))
    );
    assert_eq!(world.state.economy.side(0).unwrap().money, 600);
    assert!(
        world.state.treasures.mission.sectors[0]
            .treasures
            .iter()
            .all(|t| !t.alive)
    );
    world.host_phase("treasurePickups", 0.05);
    assert_eq!(
        world.state.economy.side(0).unwrap().money,
        600,
        "same host phase does not award twice"
    );
}

#[test]
fn cold_population_treasures_keep_their_real_data_and_allocator_continuation() {
    use allegiance_server::{
        config::{Inputs, resolve_text},
        server::world,
        sim::treasure::TreasureData,
        tick::Owner,
    };
    let root = fixture().parent().unwrap().to_path_buf();
    let inputs = Inputs {
        working_directory: root.clone(),
        args: vec![],
        environment: Default::default(),
        cpus: 4,
    };
    let config = serde_json::json!({"artPath":"live","staticCore":"treasure.igc","port":0,"discovery":{"enabled":false},
        "games":[{"name":"cold loot","map":"map.igc","teams":2,"civIds":[0,1],"sideNames":["Gold","Blue"],"initialMinersPerTeam":0}]});
    let resolved = resolve_text(&inputs, &config.to_string(), &[]).unwrap();
    let cold = world::ColdWorld::load(&resolved, &root).unwrap();
    let mut owner = Owner::new(20);
    let mut runtime = world::boot(&mut owner, &cold).unwrap();
    let boot = &owner.world(runtime[0].key).unwrap().boot;
    let population = boot.population.as_ref().unwrap();
    assert!(!population.treasures.is_empty());
    assert_eq!(
        population.treasures.len(),
        runtime[0].live.state.treasures.mission.all.len()
    );
    for imported in &population.treasures {
        let actual = runtime[0].live.state.treasures.mission.sectors[imported.sector]
            .treasures
            .iter()
            .find(|t| t.data.object_id == imported.data.object_id)
            .unwrap();
        assert_eq!(actual.data.treasure_id, imported.data.treasure_id);
        assert_eq!(actual.data.code, imported.data.treasure_code.0);
        assert_eq!(actual.data.amount, imported.data.amount);
        assert_eq!(actual.position.0, imported.data.p0.map(|v| v.value()));
    }
    let next = runtime[0]
        .live
        .insert_treasure(
            TreasureData {
                p0: [0.0; 3],
                v0: [0.0; 3],
                lifespan: 10.0,
                time0: 0,
                object_id: 0,
                treasure_id: 500,
                cluster_id: 0,
                amount: 500,
                code: 4,
                create_now: true,
            },
            0.0,
        )
        .unwrap();
    assert_eq!(next, population.next_object_id as i16);
}
