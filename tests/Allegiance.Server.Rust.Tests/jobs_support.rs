#![forbid(unsafe_code)]
//! RS-H46B support-job unit tests: the brief's differential cases at module
//! level (wingman attack then target lost, carrier launch/recover, resupply
//! round trip, ship/station repair with the doubled credit, chatter on each
//! cue, support drone classes). The C# oracle is authoritative; the raw-bit
//! cross-language differential lives in tools/rs-jobs-support-oracle.
//! None of these rules draws randomness — no tape in this slice consumes a
//! random number (Ship.NpcUpdates.cs, Ship.cs repair/resupply/pickup paths).
use allegiance_server::sim::{
    jobs_support::{
        Goto, GotoKind, Support,
        carrier::{self, Retask},
        chatter::{self, Line},
        repair::{self, Credit, Input, Order, Target, Weapon},
        resupply::{self, CarrierFact, CarrierHealth, Facts, Pod, Started, StationFact},
        wingman::{self, Kind, Own, Seen},
    },
    motion::{Orientation, Vector, buttons},
    orders::{
        native::Mover,
        slots::{self, Reference, Slots, Type},
    },
    transit::Warp,
};
use allegiance_server::visibility::math::SightBody;
fn ship_ref(handle: u64) -> Reference {
    Reference {
        handle,
        kind: Type::Ship,
        wire_id: handle as i16,
    }
}
fn station_ref(handle: u64) -> Reference {
    Reference {
        handle,
        kind: Type::Station,
        wire_id: handle as i16,
    }
}
fn probe_ref(handle: u64) -> Reference {
    Reference {
        handle,
        kind: Type::Probe,
        wire_id: handle as i16,
    }
}
fn npc_slots() -> Slots {
    let mut s = Slots::default();
    s.npc = true;
    s.pilot = wingman::PILOT_WINGMAN;
    s
}
fn mover() -> Mover {
    Mover {
        position: Vector::ZERO,
        velocity: Vector::ZERO,
        orientation: Orientation::default(),
        radius: 5.0,
        turn: allegiance_server::sim::dock::approach::Turn {
            mass: 100.0,
            max_speed: 100.0,
            max_yaw: 2.0,
            max_pitch: 2.0,
            torque_yaw: 100.0,
            torque_pitch: 100.0,
            rate_yaw: 0.0,
            rate_pitch: 0.0,
            thrust: 1000.0,
        },
        max_roll: 2.0,
        torque_roll: 100.0,
        rate_roll: 0.0,
        experimental: false,
    }
}
fn own() -> Own {
    Own {
        sector: Some(1),
        side: Some(0),
        position: Vector::ZERO,
        radius: 5.0,
        scanner: 10_000.0,
    }
}
fn seen(handle: u64, kind: Kind, sector: Option<i16>, position: Vector) -> Seen {
    Seen {
        handle,
        kind,
        present: true,
        side: Some(1),
        side_known: false,
        flag: false,
        signature: 1.0,
        signature_scale: 1.0,
        radius: 5.0,
        position,
        sector,
        dead: false,
        docked: false,
        damageable: true,
    }
}
fn warp(id: i16, sector: i16, destination: Option<i16>, position: Vector) -> Warp {
    Warp {
        id,
        sector,
        destination,
        partner: 0,
        position: Some(position),
        forward: Vector::ZERO,
        radius: 10.0,
        mass_limit: 0.0,
    }
}
// ── Item 1/2 case: wingman attack, then target lost ──────────────────────
#[test]
fn set_attack_order_clears_every_other_slot_and_remembers() {
    let mut s = Support::default();
    let mut slots = npc_slots();
    // Populate every rival slot first (Ship.NpcUpdates.cs:32-42 clears all).
    s.goto = Some(Goto {
        kind: GotoKind::Waypoint,
        cluster: 3,
        position: Vector([1.0, 2.0, 3.0]),
    });
    s.repair = Some(70);
    s.repair_station = Some(71);
    s.pickup = Some(72);
    s.defend = Some(73);
    slots.commands[slots::PLAN] = allegiance_server::sim::orders::Command {
        target: Some(station_ref(74)),
        id: slots::GOTO,
    };
    slots.commands[slots::ACCEPTED] = allegiance_server::sim::orders::Command {
        target: Some(ship_ref(75)),
        id: slots::ATTACK,
    };
    let target = ship_ref(100);
    wingman::set_attack_order(&mut s, &mut slots, target, &mut ());
    assert_eq!(s.goto, None);
    assert_eq!(s.repair, None);
    assert_eq!(s.repair_station, None);
    assert_eq!(s.pickup, None);
    assert_eq!(s.defend, None);
    assert_eq!(slots.commands[slots::PLAN].target, None);
    assert_eq!(slots.commands[slots::PLAN].id, slots::NONE);
    assert_eq!(slots.commands[slots::ACCEPTED].target, None);
    assert_eq!(slots.commands[slots::ACCEPTED].id, slots::NONE);
    // The accepted attack survives as memory; the plan attack rides the ship
    // slot and CommandTarget mirrors the model (Ship.NpcUpdates.cs:60-65).
    assert_eq!(s.accepted_attack, Some(100));
    assert_eq!(s.interrupted_goto, None);
    assert_eq!(s.attack, Some(100));
    assert_eq!(s.attack_static, None);
    assert_eq!(s.command_target, Some(100));
    // Probe and station targets ride the static slot instead.
    let mut s2 = Support::default();
    let mut slots2 = npc_slots();
    wingman::set_attack_order(&mut s2, &mut slots2, station_ref(200), &mut ());
    assert_eq!(s2.attack, None);
    assert_eq!(s2.attack_static, Some(200));
    assert_eq!(s2.accepted_attack, Some(200));
    assert!(wingman::accepts_attack_target(probe_ref(1).kind));
    assert!(!wingman::accepts_attack_target(Type::Asteroid));
}
#[test]
fn accepted_attack_lost_target_releases_and_warp_chase_follows() {
    // Target jumps away with no warp mouth pointing back: the accepted
    // attack is dropped and the plan attack cleared (Ship.NpcUpdates.cs:
    // 122-141 — the !follow branch).
    let mut s = Support::default();
    let mut slots = npc_slots();
    let target = ship_ref(100);
    wingman::set_attack_order(&mut s, &mut slots, target, &mut ());
    let lost = seen(100, Kind::Ship, Some(2), Vector([5000.0, 0.0, 0.0]));
    let out = wingman::travel_tick(
        &mut s,
        &mut slots,
        &mut 0x22,
        &mut (),
        &own(),
        Some(&lost),
        Some(target),
        false,
        &[],
        None,
        100.0,
    );
    assert!(!out.reacquired);
    assert_eq!(s.accepted_attack, None);
    assert_eq!(s.attack, None);
    assert_eq!(s.attack_static, None);
    // With a destination warp mouth within strict 800 units pointing back,
    // the accepted attack chases as a cluster goto and is retained.
    let mut s = Support::default();
    let mut slots = npc_slots();
    wingman::set_attack_order(&mut s, &mut slots, target, &mut ());
    let near = seen(100, Kind::Ship, Some(2), Vector([100.0, 0.0, 0.0]));
    let warps = [warp(9, 2, Some(1), Vector([150.0, 0.0, 0.0]))];
    let out = wingman::travel_tick(
        &mut s,
        &mut slots,
        &mut 0x22,
        &mut (),
        &own(),
        Some(&near),
        Some(target),
        false,
        &warps,
        None,
        100.0,
    );
    assert_eq!(
        s.goto,
        Some(Goto {
            kind: GotoKind::Cluster,
            cluster: 2,
            position: Vector::ZERO,
        })
    );
    assert_eq!(s.accepted_attack, Some(100)); // survives the cluster leg
    let _ = out;
}
#[test]
fn goto_reacquires_visible_enemy_and_priority_interrupts_with_chatter() {
    let mut s = Support::default();
    let mut slots = npc_slots();
    let target = ship_ref(100);
    wingman::set_attack_order(&mut s, &mut slots, target, &mut ());
    // A goto (e.g. from an interrupted investigation) reacquires the visible
    // accepted enemy and clears the goto (Ship.NpcUpdates.cs:159-164).
    s.goto = Some(Goto {
        kind: GotoKind::Waypoint,
        cluster: 1,
        position: Vector::ZERO,
    });
    slots.check_cooldown = 0;
    let out = wingman::travel_tick(
        &mut s,
        &mut slots,
        &mut 0x22,
        &mut (),
        &own(),
        None,
        Some(target),
        true,
        &[],
        None,
        100.0,
    );
    assert!(out.reacquired);
    assert_eq!(s.goto, None);
    assert_eq!(s.attack, Some(100));
    // Cooldown gates the scan: 100 ticks after the last one (line 182).
    assert_eq!(slots.check_cooldown, 100);
    let mut s = Support::default();
    let mut slots = npc_slots();
    slots.time_ran_away = 0.0;
    let mut behaviour = 0x22 | 0x40;
    s.goto = Some(Goto {
        kind: GotoKind::Waypoint,
        cluster: 1,
        position: Vector([9.0, 0.0, 0.0]),
    });
    slots.check_cooldown = 0;
    let priority = (200u64, ship_ref(200));
    let out = wingman::travel_tick(
        &mut s,
        &mut slots,
        &mut behaviour,
        &mut (),
        &own(),
        None,
        None,
        false,
        &[],
        Some(priority),
        10.0,
    );
    // The displaced goto is remembered, the priority is attacked and the
    // in-transit chatter names it (Ship.NpcUpdates.cs:166-181).
    assert!(out.interrupted);
    assert_eq!(
        s.interrupted_goto,
        Some(Goto {
            kind: GotoKind::Waypoint,
            cluster: 1,
            position: Vector([9.0, 0.0, 0.0]),
        })
    );
    assert_eq!(s.attack, Some(200));
    assert_eq!(
        out.chat,
        Some(chatter::Chat {
            sound: chatter::IN_TRANSIT,
            line: Line::Attacking,
            target: Some(200),
        })
    );
    // Release restores the displaced goto (Ship.NpcUpdates.cs:185-194).
    wingman::release(&mut s, &mut slots, 200);
    assert_eq!(s.interrupted_goto, None);
    assert_eq!(s.goto.unwrap().cluster, 1);
    // The 0x80 investigate bit accepts the priority and clears the memory.
    let mut s = Support::default();
    let mut slots = npc_slots();
    slots.time_ran_away = 0.0;
    let mut behaviour = 0x22 | 0x80;
    s.goto = Some(Goto {
        kind: GotoKind::Waypoint,
        cluster: 1,
        position: Vector::ZERO,
    });
    slots.check_cooldown = 0;
    let out = wingman::travel_tick(
        &mut s,
        &mut slots,
        &mut behaviour,
        &mut (),
        &own(),
        None,
        None,
        false,
        &[],
        Some(priority),
        10.0,
    );
    assert!(out.accepted_priority);
    assert_eq!(behaviour & 0x80, 0);
    assert_eq!(s.accepted_attack, Some(200));
    assert_eq!(s.interrupted_goto, None);
    // A replacement order forgets the accepted attack; players never do.
    let mut s = Support::default();
    let mut slots = npc_slots();
    s.accepted_attack = Some(100);
    s.attack = Some(100);
    s.attack_static = Some(101);
    s.interrupted_goto = Some(Goto {
        kind: GotoKind::Waypoint,
        cluster: 1,
        position: Vector::ZERO,
    });
    wingman::forget_accepted(&mut s, &mut slots);
    assert_eq!(s.accepted_attack, None);
    assert_eq!(s.attack, None);
    assert_eq!(s.attack_static, None);
    slots.npc = false;
    s.accepted_attack = Some(100);
    wingman::forget_accepted(&mut s, &mut slots);
    assert_eq!(s.accepted_attack, Some(100));
}
#[test]
fn wingman_visibility_is_side_knowledge_or_scanner_and_line_of_sight() {
    let o = own();
    // Side knowledge wins without range or LOS (shipIGC.h:380-389).
    let mut t = seen(100, Kind::Ship, Some(1), Vector([90_000.0, 0.0, 0.0]));
    t.side = Some(0); // own side
    assert!(wingman::can_see(&o, &t, &[]));
    t.side = Some(1); // opposing side, but side-seen (SeenBySide)
    t.side_known = true;
    assert!(wingman::can_see(&o, &t, &[]));
    // Not local: never seen, however known.
    let mut far = seen(100, Kind::Ship, Some(2), Vector([10.0, 0.0, 0.0]));
    far.present = false;
    assert!(!wingman::can_see(&o, &far, &[]));
    // Range first: outside the scanner and unsighted.
    let mut outside = seen(100, Kind::Ship, Some(1), Vector([90_000.0, 0.0, 0.0]));
    outside.side = None;
    assert!(!wingman::can_see(&o, &outside, &[]));
    // In range and unoccluded.
    let near = seen(100, Kind::Ship, Some(1), Vector([100.0, 0.0, 0.0]));
    assert!(wingman::can_see(&o, &near, &[]));
    // Occluded by a mineable rock between us and the target.
    let rock = [SightBody::new(Vector([50.0, 0.0, 0.0]), 40.0)];
    assert!(!wingman::can_see(&o, &near, &rock));
    // Flag ships bypass range and signature (Ship.NpcUpdates.cs:65-66).
    let mut flagged = seen(101, Kind::Ship, Some(1), Vector([90_000.0, 0.0, 0.0]));
    flagged.side = None;
    flagged.flag = true;
    assert!(wingman::can_see(&o, &flagged, &[]));
    // Enemy rule: known hostile side, damageable, living undocked ship.
    assert!(wingman::is_wingman_enemy(&o, &near, false));
    let mut dead = near;
    dead.dead = true;
    assert!(!wingman::is_wingman_enemy(&o, &dead, false));
    assert!(!wingman::is_wingman_enemy(&o, &near, true));
}
// ── Item 1/2 case: carrier launch and recover ────────────────────────────
#[test]
fn carrier_relaunch_retask_and_recovery_gate() {
    // Recovery gate: c_habmLandOnCarrier against c_habmCarrier only.
    assert!(carrier::can_land_on(
        carrier::HABM_LAND_ON_CARRIER,
        carrier::HABM_CARRIER
    ));
    assert!(!carrier::can_land_on(0, carrier::HABM_CARRIER));
    assert!(!carrier::can_land_on(carrier::HABM_LAND_ON_CARRIER, 0));
    let carrier = ship_ref(908);
    // Autopiloted lander whose accepted slot still goto's the carrier:
    // accepted becomes defend-on-carrier; the port's plan leg is the P166
    // DefendTarget for every autopiloted lander (Server.Docking.cs:1601-1604).
    let mut s = Support::default();
    let mut slots = npc_slots();
    let outcome = carrier::relaunch_retask(
        &mut s,
        &mut slots,
        carrier,
        Some(carrier),
        slots::GOTO,
        carrier::PILOT_PLAYER,
        true,
        &mut (),
    );
    assert_eq!(outcome, Retask::Defend);
    assert_eq!(slots.commands[slots::ACCEPTED].id, slots::DEFEND);
    assert_eq!(slots.commands[slots::ACCEPTED].target, Some(carrier));
    assert_eq!(s.goto, None); // the single native plan slot now holds the defend
    assert_eq!(s.defend, Some(carrier.handle));
    // A drone (accepted names something else): the plan clears to
    // (NULL, c_cidNone) through ClearRelaunchPlan; the accepted slot rides.
    let mut s = Support::default();
    let mut slots = npc_slots();
    slots.getting_ammo = true;
    s.ammo_carrier = Some(908);
    s.goto = Some(Goto {
        kind: GotoKind::Waypoint,
        cluster: 1,
        position: Vector::ZERO,
    });
    slots.commands[slots::PLAN] = allegiance_server::sim::orders::Command {
        target: Some(station_ref(500)),
        id: slots::GOTO,
    };
    slots.commands[slots::ACCEPTED] = allegiance_server::sim::orders::Command {
        target: Some(ship_ref(100)),
        id: slots::ATTACK,
    };
    let outcome = carrier::relaunch_retask(
        &mut s,
        &mut slots,
        carrier,
        Some(ship_ref(100)),
        slots::ATTACK,
        wingman::PILOT_WINGMAN,
        true,
        &mut (),
    );
    assert_eq!(outcome, Retask::ClearPlan);
    assert_eq!(slots.commands[slots::PLAN].target, None);
    assert_eq!(slots.commands[slots::PLAN].id, slots::NONE);
    assert_eq!(s.goto, None);
    assert!(!slots.getting_ammo); // the latch ends with the relaunch
    assert_eq!(s.ammo_carrier, None);
    assert_eq!(slots.commands[slots::ACCEPTED].id, slots::ATTACK); // untouched
    // Non-autopiloted: nothing changes.
    let mut s = Support::default();
    let mut slots = npc_slots();
    let outcome = carrier::relaunch_retask(
        &mut s,
        &mut slots,
        carrier,
        None,
        slots::NONE,
        wingman::PILOT_WINGMAN,
        false,
        &mut (),
    );
    assert_eq!(outcome, Retask::None);
}
// ── Item 1/2 case: resupply round trip ───────────────────────────────────
#[test]
fn resupply_round_trip_station_and_carrier_legs() {
    let stations = [StationFact {
        reference: station_ref(500),
        friendly: true,
        reload: true,
        position: Vector([300.0, 0.0, 0.0]),
    }];
    let f = Facts {
        gate: true,
        npc: true,
        pilot: wingman::PILOT_WINGMAN,
        dead: false,
        docked: false,
        parent: false,
        land_on_carrier: false,
        own: 100,
        position: Vector::ZERO,
        stations: &stations,
        carriers: &[],
        fallback: None,
    };
    let mut s = Support::default();
    let mut slots = npc_slots();
    let started = resupply::try_start(&mut s, &mut slots, f, &mut ());
    // Nearest friendly c_sabmReload station wins: plan goto + latch, and the
    // host broadcasts the salNoAmmo plea (clintlib.cpp:3711-3716).
    assert_eq!(started, Started::Station(station_ref(500)));
    assert!(slots.getting_ammo);
    assert_eq!(slots.commands[slots::PLAN].id, slots::GOTO);
    assert_eq!(slots.commands[slots::PLAN].target, Some(station_ref(500)));
    assert_eq!(s.ammo_carrier, None);
    // The accepted slot survives the trip (the guard suppresses the forget).
    assert_eq!(s.accepted_attack, None); // never set here; documented invariant
    // Round trip: ammo arrives → pre-plot clears latch and plan
    // (shipIGC.cpp:1717-1718).
    let cleared = resupply::preplot_clear(&mut s, &mut slots, 10.0, false, false, None, &mut ());
    assert!(cleared);
    assert!(!slots.getting_ammo);
    assert_eq!(slots.commands[slots::PLAN].target, None);
    assert_eq!(slots.commands[slots::PLAN].id, slots::NONE);
    // Carrier leg: a nearer same-side living c_habmCarrier beats the station
    // for a land-on-carrier hull; the plan keeps its goto write with no
    // target (Ship.cs:8620-8629, 8685-8694).
    let carriers = [CarrierFact {
        handle: 908,
        same_side: true,
        dead: false,
        carrier: true,
        position: Vector([100.0, 0.0, 0.0]),
    }];
    let mut f = f;
    f.land_on_carrier = true;
    f.carriers = &carriers;
    let mut s = Support::default();
    let mut slots = npc_slots();
    let started = resupply::try_start(&mut s, &mut slots, f, &mut ());
    assert_eq!(started, Started::Carrier(908));
    assert_eq!(s.ammo_carrier, Some(908));
    assert_eq!(slots.commands[slots::PLAN].target, None);
    assert_eq!(slots.commands[slots::PLAN].id, slots::GOTO);
    // A dead or side-changed carrier drops the latch silently; arrived ammo
    // still clears. Afterburner only at full throttle (shipIGC.cpp:2830-2833).
    let mut s = Support::default();
    let mut slots = npc_slots();
    slots.getting_ammo = true;
    s.ammo_carrier = Some(908);
    assert!(resupply::preplot_clear(
        &mut s,
        &mut slots,
        0.0,
        false,
        false,
        Some(CarrierHealth {
            dead: true,
            gone: false,
            side_changed: false,
        }),
        &mut (),
    ));
    assert!(!slots.getting_ammo);
    assert_eq!(s.ammo_carrier, None);
    assert_eq!(
        resupply::resupply_afterburner(true, 1.0, 0),
        buttons::AFTERBURNER
    );
    assert_eq!(resupply::resupply_afterburner(true, 0.5, 0), 0);
    assert_eq!(resupply::resupply_afterburner(false, 1.0, 0), 0);
    // Gates: every non-wingman/dead/docked/parented/gate-off rejection.
    for rejected in [
        Facts { gate: false, ..f },
        Facts { pilot: 0, ..f },
        Facts { dead: true, ..f },
        Facts { docked: true, ..f },
        Facts { parent: true, ..f },
    ] {
        let mut s = Support::default();
        let mut slots = npc_slots();
        assert_eq!(
            resupply::try_start(&mut s, &mut slots, rejected, &mut ()),
            Started::None
        );
        assert!(!slots.getting_ammo);
    }
    // No target anywhere: no plan, no chat, no latch (clintlib.cpp:3711).
    let mut s = Support::default();
    let mut slots = npc_slots();
    let empty = Facts {
        stations: &[],
        carriers: &[],
        ..f
    };
    assert_eq!(
        resupply::try_start(&mut s, &mut slots, empty, &mut ()),
        Started::None
    );
}
#[test]
fn pickup_chases_the_intercept_point_and_clears_on_invalid_pod() {
    let mut s = Support::default();
    let mut slots = npc_slots();
    resupply::set_pickup(&mut s, &mut slots, Some(ship_ref(300)));
    assert_eq!(s.pickup, Some(300));
    let pod = Pod {
        valid: true,
        position: Vector([0.0, 0.0, -100.0]),
        velocity: Vector([0.0, 0.0, -10.0]),
        ship_length: 10.0,
        pod_length: 6.0,
    };
    // common.cpp:1440-1445: intercept at max speed, plow through (P594).
    let goal = resupply::pickup_tick(&mut s, &mut slots, Vector::ZERO, 100.0, Some(pod))
        .expect("intercept goal");
    assert!(goal.position.0[2] < -100.0); // ahead of the pod
    assert_eq!(goal.arrival_radius, 4.0f32.max(1.0));
    assert_eq!(goal.brake_start, 420.0f32.max(goal.arrival_radius + 100.0));
    // Invalid pod → goal cleared, tick held (Ship.cs:6710-6717).
    let invalid = Pod {
        valid: false,
        ..pod
    };
    assert!(
        resupply::pickup_tick(&mut s, &mut slots, Vector::ZERO, 100.0, Some(invalid)).is_none()
    );
    assert_eq!(s.pickup, None);
    // Gone pod clears too.
    resupply::set_pickup(&mut s, &mut slots, Some(ship_ref(301)));
    assert!(resupply::pickup_tick(&mut s, &mut slots, Vector::ZERO, 100.0, None).is_none());
    assert_eq!(s.pickup, None);
    // No pickup order: inert.
    let mut s = Support::default();
    let mut slots = npc_slots();
    assert!(resupply::pickup_tick(&mut s, &mut slots, Vector::ZERO, 100.0, Some(pod)).is_none());
}
// ── Item 1/2 case: ship and station repair, doubled credit ───────────────
fn nanite() -> Weapon {
    Weapon {
        power: -10.0,
        speed: 1000.0,
        lifespan: 4.0,
        ammo: false,
        speed_ammo: 1.0,
        absolute: false,
    }
}
fn repair_input() -> Input {
    Input {
        controls: allegiance_server::sim::motion::Controls {
            axes: [0.0; 3],
            throttle: -1.0,
        },
        state: 0,
        dt: 0.1,
        dodged: false,
        mine_launcher: false,
        mine_threat: false,
        dead: false,
        own_docked: false,
        parent: false,
    }
}
fn ship_target(fraction: f32) -> Target {
    Target {
        station: false,
        dead: false,
        docked: false,
        sector: Some(1),
        friendly: true,
        live: false,
        present: false,
        position: Vector([0.0, 0.0, -50.0]),
        velocity: Vector::ZERO,
        radius: 5.0,
        fraction,
    }
}
fn station_target() -> Target {
    Target {
        station: true,
        friendly: true,
        live: true,
        present: true,
        position: Vector([0.0, 0.0, -50.0]),
        radius: 50.0,
        ..ship_target(1.0)
    }
}
#[test]
fn repair_order_write_clears_rivals_and_plot_gates() {
    let mut s = Support::default();
    let mut slots = npc_slots();
    s.attack = Some(100);
    s.accepted_attack = Some(100);
    s.goto = Some(Goto {
        kind: GotoKind::Waypoint,
        cluster: 1,
        position: Vector::ZERO,
    });
    s.pickup = Some(300);
    slots.commands[slots::PLAN] = allegiance_server::sim::orders::Command {
        target: Some(station_ref(500)),
        id: slots::GOTO,
    };
    repair::set_order(
        &mut s,
        &mut slots,
        Some(Order::Ship(ship_ref(101))),
        &mut (),
    );
    assert_eq!(s.repair, Some(101));
    assert_eq!(s.repair_station, None);
    assert!(s.has_repair_order());
    assert_eq!(s.attack, None);
    assert_eq!(s.accepted_attack, None);
    assert_eq!(s.goto, None);
    assert_eq!(s.pickup, None);
    assert_eq!(slots.commands[slots::PLAN].target, None);
    repair::set_order(
        &mut s,
        &mut slots,
        Some(Order::Station(station_ref(500))),
        &mut (),
    );
    assert_eq!(s.repair, None);
    assert_eq!(s.repair_station, Some(500));
    repair::set_order(&mut s, &mut slots, None, &mut ());
    assert!(!s.has_repair_order());
    // Plot gates: dead/docked/parented own ship, missing mount-0 gun and
    // non-negative power (a gun, not the nanite beam) all hold (Ship.cs:
    // 8229-8235).
    let mut s = Support::default();
    let mut slots = npc_slots();
    let mut input = repair_input();
    input.dead = true;
    let out = repair::plot_repair(
        &mut s,
        &mut slots,
        &mut (),
        &mover(),
        Some(1),
        0x22,
        Some(nanite()),
        Some(ship_target(0.5)),
        input,
    );
    assert!(!out.fire && out.state == 0);
    let mut gun = nanite();
    gun.power = 10.0;
    let out = repair::plot_repair(
        &mut s,
        &mut slots,
        &mut (),
        &mover(),
        Some(1),
        0x22,
        Some(gun),
        Some(ship_target(0.5)),
        repair_input(),
    );
    assert!(!out.fire);
}
#[test]
fn repair_plot_fires_aligned_and_clears_invalid_targets() {
    let mut s = Support::default();
    let mut slots = npc_slots();
    // Aligned, in range, damaged target → AllWeapons fires the nanite beam.
    let out = repair::plot_repair(
        &mut s,
        &mut slots,
        &mut (),
        &mover(),
        Some(1),
        0x22,
        Some(nanite()),
        Some(ship_target(0.5)),
        repair_input(),
    );
    assert!(out.fire);
    assert!(out.needs_repair);
    assert!(out.state & repair::ALL_WEAPONS != 0);
    // Healthy target: no fire bit (shipIGC.cpp:2669-2671).
    let out = repair::plot_repair(
        &mut s,
        &mut slots,
        &mut (),
        &mover(),
        Some(1),
        0x22,
        Some(nanite()),
        Some(ship_target(1.0)),
        repair_input(),
    );
    assert!(!out.fire && !out.needs_repair);
    // Stations always need repair (native tests full health only for ships).
    let out = repair::plot_repair(
        &mut s,
        &mut slots,
        &mut (),
        &mover(),
        Some(1),
        0x22,
        Some(nanite()),
        Some(station_target()),
        repair_input(),
    );
    assert!(out.fire && out.needs_repair);
    // Invalid ship target clears the order (Ship.cs:8238-8244).
    let mut dead = ship_target(0.5);
    dead.dead = true;
    let mut s = Support::default();
    let mut slots = npc_slots();
    repair::set_order(
        &mut s,
        &mut slots,
        Some(Order::Ship(ship_ref(101))),
        &mut (),
    );
    let out = repair::plot_repair(
        &mut s,
        &mut slots,
        &mut (),
        &mover(),
        Some(1),
        0x22,
        Some(nanite()),
        Some(dead),
        repair_input(),
    );
    assert!(out.cleared);
    assert!(!s.has_repair_order());
    // Unfriendly or non-live station clears too.
    let mut bad = station_target();
    bad.live = false;
    let out = repair::plot_repair(
        &mut s,
        &mut slots,
        &mut (),
        &mover(),
        Some(1),
        0x22,
        Some(nanite()),
        Some(bad),
        repair_input(),
    );
    assert!(out.cleared);
    // Mine-threat bit needs the behaviour bit, the launcher and the threat.
    let mut input = repair_input();
    input.mine_launcher = true;
    input.mine_threat = true;
    let out = repair::plot_repair(
        &mut s,
        &mut slots,
        &mut (),
        &mover(),
        Some(1),
        0x22 | 0x4,
        Some(nanite()),
        Some(ship_target(0.5)),
        input,
    );
    assert!(out.deploy_mine && out.state & 0x20000 != 0);
    let out = repair::plot_repair(
        &mut s,
        &mut slots,
        &mut (),
        &mover(),
        Some(1),
        0x22,
        Some(nanite()),
        Some(ship_target(0.5)),
        input,
    );
    assert!(!out.deploy_mine);
}
#[test]
fn nanite_repair_credit_doubles_only_for_threat_to_station_hulls() {
    // shipIGC.cpp:1257-1266: the credited fraction doubles when the TARGET
    // hull carries c_habmThreatToStation; the hull restoration never does.
    assert_eq!(
        repair::repair_credit(0.25, false).to_bits(),
        0.25f32.to_bits()
    );
    let doubled = repair::repair_credit(0.25, true);
    assert_eq!(doubled.to_bits(), 0.5f32.to_bits());
    let mut credit = Credit::default();
    credit.award(0.25, false); // nanning a fighter
    credit.award(0.25, true); // nanning a bomber/htt
    assert_eq!(credit.total.to_bits(), 0.75f32.to_bits());
    // AddRepair is the plain accumulation (shipIGC.h:1882-1884).
    credit.add(0.125);
    assert_eq!(credit.total.to_bits(), 0.875f32.to_bits());
}
// ── Item 2 case: chatter on each cue ─────────────────────────────────────
#[test]
fn chatter_catalog_resolves_every_cue_and_none_else() {
    // DroneChatterCue.cs — every family member resolves to its stem.
    assert_eq!(
        chatter::resolve(chatter::ENEMY_ON_SCOPE),
        Some("vo_miner_enemyonscope")
    );
    assert_eq!(
        chatter::resolve(chatter::TOO_MUCH_DAMAGE),
        Some("vo_miner_dontgetpaid")
    );
    assert_eq!(
        chatter::resolve(chatter::WHERE_TO),
        Some("vo_request_miner")
    );
    assert_eq!(
        chatter::resolve(chatter::COMING_HOME_EMPTY),
        Some("vo_sal_minerpartial")
    );
    assert_eq!(
        chatter::resolve(chatter::WHERE_TO_LAY_MINEFIELD),
        Some("vo_request_minefield")
    );
    assert_eq!(
        chatter::resolve(chatter::WHERE_TO_LAY_TOWER),
        Some("vo_request_tower")
    );
    assert_eq!(
        chatter::resolve(chatter::IN_TRANSIT),
        Some("vo_miner_intransit")
    );
    assert_eq!(
        chatter::resolve(chatter::TOO_CROWDED),
        Some("vo_request_miner")
    );
    assert_eq!(
        chatter::resolve(chatter::CONSTRUCTOR_RUNNING),
        Some("vo_cover_builder")
    );
    // Outside the family (including salNoAmmoSound, the shared catalog).
    assert_eq!(chatter::resolve(chatter::SAL_NO_AMMO), None);
    assert_eq!(chatter::resolve(0), None);
    assert_eq!(chatter::SAL_NO_AMMO, 1396);
    // The support-job lines carry the native text.
    assert_eq!(Line::Attacking.text(Some(42)), "Attacking 42");
    assert_eq!(Line::SwitchingTarget.text(Some(7)), "Switching target to 7");
    assert_eq!(
        Line::OutOfAmmo.text(None),
        "Out of ammo, I'm getting resupplies."
    );
    assert_eq!(
        wingman::switching_chat(7),
        chatter::Chat {
            sound: chatter::IN_TRANSIT,
            line: Line::SwitchingTarget,
            target: Some(7),
        }
    );
    assert_eq!(
        resupply::resupply_chat(),
        chatter::Chat {
            sound: chatter::SAL_NO_AMMO,
            line: Line::OutOfAmmo,
            target: None,
        }
    );
}
// ── Item 2 case: every support drone class ───────────────────────────────
#[test]
fn support_jobs_gate_on_their_drone_classes() {
    // Resupply is wingman-only (clintlib.cpp:3700: c_ptWingman branch).
    for (pilot, expected) in [
        (0u8, false), // miner
        (2, true),    // wingman
        (5, false),   // layer
        (6, false),   // builder
        (9, false),   // carrier
        (10, false),  // player
    ] {
        let mut s = Support::default();
        let mut slots = npc_slots();
        slots.pilot = pilot;
        let started = resupply::try_start(
            &mut s,
            &mut slots,
            Facts {
                gate: true,
                npc: true,
                pilot,
                dead: false,
                docked: false,
                parent: false,
                land_on_carrier: false,
                own: 100,
                position: Vector::ZERO,
                stations: &[],
                carriers: &[],
                fallback: Some(station_ref(500)),
            },
            &mut (),
        );
        assert_eq!(started != Started::None, expected, "pilot {pilot}");
    }
    // The repair order's legality pair (orders::slots::legal, REPAIR) keeps
    // wingmen and players on ships/stations only — carriers and miners are
    // not repair classes here.
    use allegiance_server::sim::orders::slots::{LegalTarget, Shape};
    let repair_pilot = |pilot: u8| {
        allegiance_server::sim::orders::slots::legal(
            allegiance_server::sim::orders::slots::Pilot {
                id: 1,
                mission: 1,
                pilot,
                parent: false,
                building: false,
                drilling: false,
                capabilities: 0,
                builder_mask: None,
            },
            slots::REPAIR,
            Some(LegalTarget {
                id: 2,
                mission: 1,
                kind: Type::Ship,
                shape: Shape::Ship,
                friendly: true,
                pilot: 2,
                in_space: true,
                capabilities: 0,
                asteroid_mask: 0,
                can_mine: false,
            }),
        )
    };
    assert!(repair_pilot(2));
    assert!(repair_pilot(10));
    assert!(!repair_pilot(0));
    assert!(!repair_pilot(9));
}
