//! RS-H52B — restart and rotation rules: selection draws and receipts, the
//! P598 timer's steady state, the P884b retirement rule, the P765 migration
//! phases and the rotation-plane packets. No artwork corpus needed.
use allegiance_server::data::net_random::NetRandom;
use allegiance_server::rules::rotation::migrate::{
    Migration, MigrationInput, PeerSeat, countdown_packet,
};
use allegiance_server::rules::rotation::restart::{
    AutoRestartConfig, AutoRestartEvent, RestartSchedule, SideReady,
};
use allegiance_server::rules::rotation::retire::{Latches, Retirement};
use allegiance_server::rules::rotation::select::{
    AutoNextMatch, CivRotation, GoalEntry, GoalRotation, Goals, HomeSwap, MapEntry, MapGenFact,
    MapMode, MapRotation, Rotation, RotationConfig, SelectionError,
};
use std::alloc::{GlobalAlloc, Layout, System};
use std::sync::atomic::{AtomicU64, Ordering};

struct Counting;
static ALLOCS: AtomicU64 = AtomicU64::new(0);
// Per-thread counting, so tests running in parallel on other threads cannot
// pollute the steady-state reading.
thread_local! {
    static LOCAL: std::cell::Cell<u64> = const { std::cell::Cell::new(0) };
    static ON: std::cell::Cell<bool> = const { std::cell::Cell::new(false) };
}
unsafe impl GlobalAlloc for Counting {
    unsafe fn alloc(&self, layout: Layout) -> *mut u8 {
        if ON.with(|on| on.get()) {
            LOCAL.with(|cell| cell.set(cell.get() + 1));
        }
        ALLOCS.fetch_add(1, Ordering::Relaxed);
        unsafe { System.alloc(layout) }
    }
    unsafe fn dealloc(&self, ptr: *mut u8, layout: Layout) {
        unsafe { System.dealloc(ptr, layout) }
    }
}
fn local_allocations() -> u64 {
    LOCAL.with(|cell| cell.get())
}
#[global_allocator]
static ALLOC: Counting = Counting;

fn goals(conquest: i16) -> Goals {
    Goals {
        conquest_percentage: conquest,
        ..Goals::default()
    }
}

fn cfg(map_rotation: Option<MapRotation>, goal_rotation: Option<GoalRotation>) -> RotationConfig {
    RotationConfig {
        name: "test".into(),
        teams: 2,
        side_names: vec!["Alpha".into(), "Bravo".into()],
        civ_ids: vec![18, 4],
        legal_civs: (0..20).collect(),
        civ_seed: Some(5252),
        civ_rotation: CivRotation::Alternate,
        civ_rotation_text: "alternate".into(),
        home_swap: HomeSwap::Alternate,
        home_swap_text: "alternate".into(),
        map: Some("m2xspiderw.igc".into()),
        map_gen: None,
        map_rotation,
        goal_rotation,
        goals: goals(0),
        auto_restart: true,
        restart_countdown_seconds: Some(60.),
        auto_next_match: AutoNextMatch {
            enabled: true,
            intermission_seconds: 30.,
        },
        initial_miners_per_team: 1,
        debug_mode: false,
        match_cap_seconds: Some(3600.),
        showcase_preset: true,
        allow_empty_teams: false,
    }
}

fn cycle_rotation(seed: i32, entries: usize) -> MapRotation {
    MapRotation {
        mode: MapMode::Cycle,
        mode_text: "cycle".into(),
        seed: Some(seed),
        entries: (0..entries)
            .map(|i| MapEntry {
                map: Some(format!("map{i}.igc")),
                map_gen: None,
            })
            .collect(),
    }
}

fn goal_rotation(mode: MapMode, entries: usize) -> GoalRotation {
    GoalRotation {
        mode,
        mode_text: if mode == MapMode::Random {
            "random"
        } else {
            "cycle"
        }
        .into(),
        entries: (0..entries)
            .map(|i| GoalEntry {
                name: format!("goal{i}"),
                goals: goals((i as i16 + 1) * 10),
            })
            .collect(),
    }
}

#[test]
fn cycle_rotation_advances_and_consumes_one_seed_draw_every_match() {
    let mut rotation = Rotation::new(cfg(Some(cycle_rotation(424242, 2)), None));
    let mut stream = NetRandom::new(424242);
    for match_number in 1..=3 {
        let selection = rotation.advance_match().expect("selection");
        assert_eq!(selection.map_entry, Some((match_number - 1) % 2));
        assert_eq!(selection.rotation_match, match_number as i64);
        assert_eq!(selection.rotation_seed, 424242);
        // The seed draw happens on EVERY match, even for a cycle/file entry.
        // RS-F06: `MapRotationConfig.cs:120` draws with `Rng.Next(stream,
        // TapeSites.RotationSeedDraw)` — `Random.Next()`, one raw subtractive
        // sample, NOT `Next(Int32.MaxValue)` through a double.
        let expected = stream.next_i32();
        assert_eq!(selection.map_seed, Some(expected));
        assert!(
            selection
                .receipt
                .contains(&format!("rotation=cycle#{}", (match_number - 1) % 2))
        );
        assert!(selection.receipt.contains(&format!("mapSeed={expected}")));
        // The civ-seed stream: first match returns the configured seed, then
        // one draw per match.
        assert_eq!(selection.home_match, match_number as i32);
    }
}

/// RS-F06 — both successor-seed draws are `Random.Next()` (one raw subtractive
/// sample), not `Next(Int32.MaxValue)` which round-trips the sample through a
/// double: the civ-seed stream (`Server.Lifecycle.cs:1427-1439`,
/// `Rng.Next(stream, TapeSites.CivSeedDraw)`) and the rotation successor-seed
/// draw (`MapRotationConfig.cs:120`, `Rng.Next(stream,
/// TapeSites.RotationSeedDraw)`). The two functions agree on many samples but
/// diverge by one on some; find a seed whose second draw diverges and prove
/// the rotation emits the `Next()` value on both streams.
#[test]
fn seed_draws_are_next_not_next_int32_max() {
    // Find a seed whose second raw draw differs between the two functions.
    let seed = (1i32..)
        .find(|&seed| {
            let mut raw = NetRandom::new(seed);
            let mut scaled = NetRandom::new(seed);
            raw.next_i32();
            scaled.next_max(i32::MAX).unwrap();
            raw.next_i32() != scaled.next_max(i32::MAX).unwrap()
        })
        .expect("a diverging seed exists");

    // The `Next()` sequence and the `Next(Int32.MaxValue)` sequence of the
    // same stream, drawn in lockstep.
    let mut raw = NetRandom::new(seed);
    let draw1 = raw.next_i32();
    let draw2 = raw.next_i32();
    let mut scaled = NetRandom::new(seed);
    scaled.next_max(i32::MAX).unwrap();
    let scaled2 = scaled.next_max(i32::MAX).unwrap();
    assert_ne!(draw2, scaled2, "the test seed must expose the divergence");

    let mut config = cfg(Some(cycle_rotation(seed, 2)), None);
    config.civ_seed = Some(seed);
    let mut rotation = Rotation::new(config);

    // Match 1: the configured civ seed (no draw yet); rotation draw 1.
    let first = rotation.advance_match().expect("selection");
    assert_eq!(first.civ_seed, seed);
    assert_eq!(first.map_seed, Some(draw1));

    // Match 2: civ stream draw 1; successor-seed draw 2 — the diverging draw.
    let second = rotation.advance_match().expect("selection");
    assert_eq!(second.civ_seed, draw1);
    assert_eq!(
        second.map_seed,
        Some(draw2),
        "successor seed must be Next()"
    );
    assert_ne!(second.map_seed, Some(scaled2));

    // Match 3: civ stream draw 2 — the same divergence on the civ side.
    let third = rotation.advance_match().expect("selection");
    assert_eq!(third.civ_seed, draw2, "civ seed must be Next()");
    assert_ne!(third.civ_seed, scaled2);
}

#[test]
fn random_map_never_repeats_the_previous_entry() {
    let mut grid = cycle_rotation(9001, 4);
    grid.mode = MapMode::Random;
    grid.mode_text = "random".into();
    let mut rotation = Rotation::new(cfg(Some(grid), None));
    let mut previous = None;
    for _ in 0..12 {
        let selection = rotation.advance_match().expect("selection");
        let index = selection.map_entry.expect("rotated map");
        assert_ne!(
            Some(index),
            previous,
            "random must exclude the previous index"
        );
        assert!(index < 4);
        previous = Some(index);
    }
}

#[test]
fn random_goal_uses_a_fresh_seeded_stream_and_reports_previous_index() {
    let mut rotation_goals = goal_rotation(MapMode::Random, 3);
    rotation_goals.mode_text = "random".into();
    let mut rotation = Rotation::new(cfg(None, Some(rotation_goals)));
    let mut previous = -1;
    for match_number in 1..=6 {
        let selection = rotation.advance_match().expect("selection");
        let index = selection.goal_index;
        assert_ne!(index, previous, "random goals exclude the previous entry");
        // The draw comes from a FRESH `Random(civSeed)` every assembly.
        let mut random = NetRandom::new(selection.civ_seed);
        let len = 3;
        let drawn = random.next_max(len - i32::from(previous >= 0)).unwrap();
        let expected = if previous >= 0 && drawn >= previous {
            drawn + 1
        } else {
            drawn
        };
        assert_eq!(index, expected);
        assert!(
            selection
                .goal_description
                .contains(&format!("goalMatch={match_number}"))
        );
        assert!(
            selection
                .goal_description
                .contains(&format!("previousGoalIndex={previous}"))
        );
        previous = index;
    }
}

#[test]
fn civ_alternate_shifts_one_side_per_match_and_home_swap_alternates() {
    let mut config = cfg(None, None);
    config.teams = 3;
    config.civ_ids = vec![18, 4, 5];
    config.civ_rotation_text = "alternate".into();
    config.civ_rotation = CivRotation::Alternate;
    config.home_swap_text = "off".into();
    config.home_swap = HomeSwap::Off;
    let mut rotation = Rotation::new(config);
    assert_eq!(rotation.advance_match().unwrap().civ_ids, vec![18, 4, 5]);
    assert_eq!(rotation.advance_match().unwrap().civ_ids, vec![4, 5, 18]);
    assert_eq!(rotation.advance_match().unwrap().civ_ids, vec![5, 18, 4]);
    assert!(
        rotation
            .advance_match()
            .unwrap()
            .civ_description
            .contains("civShift=0")
    );

    let mut config = cfg(None, None);
    config.home_swap = HomeSwap::Alternate;
    config.home_swap_text = "alternate".into();
    let mut rotation = Rotation::new(config);
    assert!(!rotation.advance_match().unwrap().swapped);
    assert!(rotation.advance_match().unwrap().swapped);
    assert!(!rotation.advance_match().unwrap().swapped);
}

#[test]
fn auto_restart_warns_at_the_briefing_window_then_starts_after_the_deadline() {
    let config = AutoRestartConfig {
        auto_restart: true,
        restart_countdown_seconds: None,
        auto_next_match: AutoNextMatch {
            enabled: false,
            intermission_seconds: 30.,
        },
        allow_empty_teams: false,
    };
    let mut schedule = RestartSchedule::new();
    let deadline = schedule.arm(&config, 100.).expect("armed");
    assert_eq!(deadline, 160.); // RestartCountdownSeconds ?? 60
    let mut sides = [
        SideReady {
            id: 0,
            ready: false,
        },
        SideReady {
            id: 1,
            ready: false,
        },
    ];
    // Inside the last briefing window and not all ready -> the warning.
    let (event, packets) = schedule.advance(&config, 140., true, &mut sides, &[11, 12]);
    assert!(matches!(event, AutoRestartEvent::Warn { .. }));
    assert!(packets.is_empty());
    // The deadline: force-ready, then the start countdown at the deadline.
    let (event, packets) = schedule.advance(&config, 161., true, &mut sides, &[11, 12]);
    assert!(matches!(
        event,
        AutoRestartEvent::Start {
            target_seconds: 160
        }
    ));
    assert!(sides.iter().all(|s| s.ready));
    assert_eq!(schedule.start_countdown_target(), Some(160.));
    // Two peers get MISSION_STAGE(Starting) and the countdown packet each.
    assert_eq!(packets.len(), 4);
    assert_eq!(
        packets
            .iter()
            .map(|p| u16::from_le_bytes([p.messages[0][2], p.messages[0][3]]))
            .collect::<Vec<_>>(),
        vec![37, 37, 35, 35]
    );
}

#[test]
fn idle_tick_allocates_nothing() {
    let config = AutoRestartConfig {
        auto_restart: false,
        restart_countdown_seconds: None,
        auto_next_match: AutoNextMatch {
            enabled: true,
            intermission_seconds: 30.,
        },
        allow_empty_teams: true,
    };
    let mut schedule = RestartSchedule::new();
    let mut sides = [SideReady { id: 0, ready: true }];
    // Warm lazily-initialized state (TLS access, panic machinery) first.
    ON.with(|on| on.set(true));
    for _ in 0..4 {
        let _ = schedule.advance(&config, 0., true, &mut sides, &[]);
    }
    let before = local_allocations();
    for tick in 0..1000 {
        let (event, packets) = schedule.advance(&config, f64::from(tick), true, &mut sides, &[]);
        assert!(matches!(event, AutoRestartEvent::Idle));
        assert!(packets.is_empty());
    }
    let after = local_allocations();
    ON.with(|on| on.set(false));
    assert_eq!(
        after - before,
        0,
        "the unarmed per-tick path must not allocate"
    );
}

#[test]
fn retirement_drops_migrant_recipients_and_every_non_kept_subject() {
    let latches = Latches {
        teammate_export: vec![(11, 8098), (99, 8099), (13, 5)],
        player_info: vec![(11, 8098), (99, 5)],
        detected: vec![8098, 5, 8102],
        loadout: vec![8098, 5],
        cross_status: vec![(0, 8098), (0, 5)],
    };
    let rule = Retirement {
        keep: vec![8102],          // live in another mission
        retired: vec![8098, 8099], // the finished mission's ships
        migrant_conns: vec![11],
        latches: latches.clone(),
    };
    let kept = rule.apply();
    // Recipient dimension: the migrant's keys go; a non-migrant recipient keeps
    // a subject that is not a retired ship.
    assert_eq!(kept.teammate_export, vec![(13, 5)]);
    assert_eq!(kept.player_info, vec![(99, 5)]);
    // Subject dimension of the ship-keyed collections: only ids live elsewhere.
    assert_eq!(kept.detected, vec![8102]);
    assert!(kept.loadout.is_empty());
    assert!(kept.cross_status.is_empty());
}

fn seats(count: usize) -> Vec<PeerSeat> {
    (0..count)
        .map(|i| PeerSeat {
            conn: 11 + i as u32,
            ship_id: 9000 + i as i16,
            side_id: Some((i % 2) as i16),
            ready: None,
            request_name: None,
            name: format!("Pilot {i}"),
            mission: 0,
        })
        .collect()
}

fn migration_input(count: usize, batch: usize) -> MigrationInput {
    MigrationInput {
        seats: seats(count),
        old_mission: 0,
        old_sides: vec![(0, Some(9000)), (1, Some(9001))],
        old_owner_side: Some(1),
        fresh_sides: vec![
            allegiance_server::rules::rotation::migrate::FreshSide {
                id: 0,
                home_station: Some(1052),
            },
            allegiance_server::rules::rotation::migrate::FreshSide {
                id: 1,
                home_station: Some(1051),
            },
        ],
        next_ship_id: 8096,
        live_ids: vec![],
        initial_miners: 2,
        auto_next_match: true,
        timed_auto_seat: false,
        batch,
        countdown_target: Some(130.),
        now: 100.,
    }
}

#[test]
fn a_small_migration_completes_in_one_rotation_call() {
    let mut migration = Migration::new(migration_input(2, 8));
    assert!(migration.completes_synchronously());
    let outcome = migration.drain_to_completion(64);
    assert!(migration.finished());
    // Initial miners consume 8096/8097 before the migrants.
    assert_eq!(
        outcome
            .prepared
            .iter()
            .map(|p| p.new_ship_id)
            .collect::<Vec<_>>(),
        vec![8098, 8099]
    );
    assert_eq!(outcome.next_ship_id, 8100);
    // The old owner side (1) is re-seated first, then side 0.
    assert_eq!(outcome.reseated, vec![12, 11]);
    assert_eq!(outcome.owner_side, Some(1));
    // The fresh sides' leaders follow the re-seat order.
    assert_eq!(outcome.side_ready, vec![false, false]);
    // The first packet of each migrated peer is the lobby-state packet: the
    // leaders (121) and the owner (123) in side order.
    let first = &outcome.packets[0];
    assert_eq!(first.recipient, 11);
    let fmids: Vec<u16> = first
        .messages
        .iter()
        .map(|m| u16::from_le_bytes([m[2], m[3]]))
        .collect();
    assert_eq!(fmids, vec![121, 121, 123]);
}

#[test]
fn a_large_migration_is_deferred_and_batched() {
    let mut migration = Migration::new(migration_input(10, 8));
    assert!(!migration.completes_synchronously());
    let first = migration.drain();
    assert_eq!(first.prepared.len(), 8, "one batch of prep per tick");
    assert!(first.packets.is_empty());
    let mut packets = Vec::new();
    for _ in 0..8 {
        if migration.finished() {
            break;
        }
        packets.extend(migration.drain().packets);
    }
    assert!(migration.finished());
    // Ten prepared peers, each with the lobby-state, stage and countdown packets.
    let per_peer = packets
        .iter()
        .filter(|p| {
            p.messages
                .iter()
                .any(|m| u16::from_le_bytes([m[2], m[3]]) == 37)
        })
        .count();
    assert_eq!(per_peer, 10);
    // CountdownPacket is PING(35) + SET_START_TIME(14).
    let countdown = countdown_packet(100., 130.);
    assert_eq!(
        countdown
            .iter()
            .map(|m| u16::from_le_bytes([m[2], m[3]]))
            .collect::<Vec<_>>(),
        vec![35, 14]
    );
    assert_eq!(&countdown[1][4..8], 130000u32.to_le_bytes());
}

#[test]
fn config_validation_reports_the_csharp_messages() {
    let mut config = cfg(Some(cycle_rotation(1, 1)), None);
    assert!(matches!(
        config.validate(),
        Err(SelectionError::Invalid(m)) if m == "showcase.mapRotation.entries requires at least two entries"
    ));
    config.map_rotation = None;
    config.home_swap_text = "sideways".into();
    assert!(matches!(
        config.validate(),
        Err(SelectionError::Invalid(m)) if m == "homeSwap must be off, on or alternate"
    ));
    config.home_swap_text = "off".into();
    let mut entries = cycle_rotation(1, 2).entries;
    entries[0].map_gen = Some(MapGenFact {
        kind: "NotATopology".into(),
        seed: None,
        map_size: None,
        player_sector_mineable_asteroids: None,
        player_sector_special_asteroids: None,
        player_sector_asteroids: None,
        player_sector_treasures: None,
        neutral_sector_mineable_asteroids: None,
        neutral_sector_special_asteroids: None,
        neutral_sector_asteroids: None,
        neutral_sector_treasures: None,
        he3_density: None,
        artifacts_game: None,
    });
    entries[0].map = None;
    config.map_rotation = Some(MapRotation {
        mode: MapMode::Cycle,
        mode_text: "cycle".into(),
        seed: Some(1),
        entries,
    });
    assert!(matches!(
        config.validate(),
        Err(SelectionError::Invalid(m)) if m == "showcase.mapRotation: unsupported mapGen.type 'NotATopology'"
    ));
}
