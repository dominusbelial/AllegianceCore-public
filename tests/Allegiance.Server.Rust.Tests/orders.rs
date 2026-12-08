#![forbid(unsafe_code)]
use allegiance_server::sim::{
    dock::approach::{Bay, Turn, mask},
    motion::{Orientation, Vector, buttons},
    orders::{
        self,
        native::*,
        slots::{self, Command, PlayerQueue, Reference, Slots, Type},
    },
};
fn mover() -> Mover {
    Mover {
        position: Vector::ZERO,
        velocity: Vector::ZERO,
        orientation: Orientation::default(),
        radius: 5.0,
        turn: Turn {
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
fn target(distance: f32) -> Target {
    Target {
        key: 7,
        cluster: 1,
        position: Vector([0.0, 0.0, -distance]),
        radius: 10.0,
        ..Target::default()
    }
}
fn obstacle(position: Vector) -> Obstacle {
    Obstacle {
        key: 8,
        kind: Kind::Asteroid,
        position,
        velocity: Vector::ZERO,
        radius: 10.0,
        ignore: false,
    }
}
#[test]
fn native_masks_keep_strict_arrival_edges_and_ship_never_finishes() {
    let m = mover();
    let rest = Vector::ZERO;
    assert_eq!(
        get_goto_position(&m, &target(15.0), &[], 0.0, rest).mask,
        mask::PIVOT
    );
    assert_eq!(
        get_goto_position(&m, &target(20.0), &[], 0.0, rest).mask,
        mask::PIVOT | mask::FINISHED
    );
    assert!(execute(&m, &target(20.0), &[], &[], Options::default()).done);
    assert!(
        !execute(
            &m,
            &Target {
                kind: Kind::Ship,
                ..target(20.0)
            },
            &[],
            &[],
            Options::default()
        )
        .done
    );
}
#[test]
fn hidden_target_is_pending_without_dodge_and_boost_uses_original_target() {
    let mut m = mover();
    m.velocity = Vector([0.0, 0.0, -60.0]);
    let r = execute(
        &m,
        &Target {
            present: false,
            ..target(5000.0)
        },
        &[],
        &[obstacle(Vector([0.0, 0.0, -20.0]))],
        Options {
            want_boost: true,
            boost_target: Some(Vector([0.0, 0.0, -1999.0])),
            ..Options::default()
        },
    );
    assert!(!r.done);
    assert!(!r.want_boost);
    assert_eq!(r.buttons, 0);
    assert_eq!(r.controls.throttle, -1.0);
    let idle = execute(
        &m,
        &target(500.0),
        &[],
        &[],
        Options {
            active: false,
            ..Options::default()
        },
    );
    assert!(idle.done);
}
#[test]
fn dodge_preserves_facing_kills_throttle_and_skips_goal() {
    let mut m = mover();
    m.velocity = Vector([0.0, 0.0, -60.0]);
    let o = obstacle(Vector([0.0, 0.0, -50.0]));
    let r = execute(&m, &target(500.0), &[], &[o], Options::default());
    assert_eq!(r.controls.throttle, -1.0);
    assert_eq!(r.controls.axes, [0.0; 3]);
    assert_ne!(r.buttons & buttons::MOVE, 0);
    assert_eq!(dodge(&m, &[o], 8, false), None);
    assert_eq!(dodge(&m, &[o], -1, true), None);
}
#[test]
fn slow_mine_gate_and_fast_entry_do_not_stop_at_warp() {
    let mut m = mover();
    m.velocity = Vector([0.0, 0.0, -50.0]);
    let mine = Obstacle {
        kind: Kind::Mine,
        ..obstacle(Vector([0.0, 0.0, -40.0]))
    };
    assert_eq!(dodge(&m, &[mine], -1, false), None);
    m.velocity.0[2] = -51.0;
    assert!(dodge(&m, &[mine], -1, false).is_some());
    let r = execute(
        &m,
        &Target {
            kind: Kind::Warp,
            objective: Objective::Enter,
            ..target(20.0)
        },
        &[],
        &[],
        Options::default(),
    );
    assert_eq!(r.step.mask, mask::FAST);
    assert_eq!(r.controls.throttle, 1.0);
    assert!(!r.done);
}
#[test]
fn asteroid_charge_finishes_before_enter_controls_and_station_rolls() {
    let mut m = mover();
    m.position = Vector([0.0, 0.0, 25.0]);
    let t = Target {
        kind: Kind::Asteroid,
        objective: Objective::Enter,
        axis: Vector([0.0, 0.0, 1.0]),
        ..target(0.0)
    };
    let r = execute(&m, &t, &[], &[], Options::default());
    assert_eq!(r.step.mask, mask::ENTER | mask::NO_DODGE | mask::FINISHED);
    assert!(r.done);
    assert_eq!(r.controls.throttle, -1.0);
    let bay = Bay {
        center: Vector::ZERO,
        direction: Vector([0.0, 0.0, 1.0]),
    };
    let r = execute(
        &m,
        &Target {
            kind: Kind::Station,
            ..t
        },
        &[bay],
        &[],
        Options::default(),
    );
    assert_eq!(r.step.mask, mask::ENTER | mask::NO_DODGE | mask::ROLL);
    assert_eq!(r.controls.throttle, 1.0);
    assert_eq!(r.controls.axes[2], -1.0);
}
#[test]
fn waypoint_target_cluster_change_and_explicit_enter_completion() {
    let mut w = Waypoints::default();
    let t = Target {
        cluster: 3,
        ..target(500.0)
    };
    assert!(w.refresh(1, &t));
    w.set_warp(10);
    assert!(!w.refresh(1, &t));
    assert!(w.refresh(2, &t));
    assert_eq!(w.warp_id, -1);
    assert!(w.refresh(2, &Target { cluster: 2, ..t }));
    let t = Target {
        kind: Kind::Warp,
        objective: Objective::Enter,
        warp_destination: 4,
        ..t
    };
    assert!(w.refresh(2, &t));
    assert!(!w.refresh(4, &t));
    assert_eq!(w.mask, 0);
}
#[test]
fn native_route_sorts_initial_exits_only_coward_can_enter_final_hostile_sector() {
    let e = |from, to, warp_id, z| Edge {
        from,
        to,
        warp_id,
        position: Vector([0.0, 0.0, z]),
        visible: true,
    };
    let edges = [
        e(1, 2, 10, 90.0),
        e(1, 3, 20, 10.0),
        e(2, 4, 11, 0.0),
        e(3, 4, 21, 0.0),
    ];
    let clusters = [
        Cluster {
            id: 1,
            friendly: true,
        },
        Cluster {
            id: 2,
            friendly: true,
        },
        Cluster {
            id: 3,
            friendly: false,
        },
        Cluster {
            id: 4,
            friendly: false,
        },
    ];
    let mut s = PathScratch::default();
    assert_eq!(
        find_path(1, 4, Vector::ZERO, true, &edges, &clusters, &mut s),
        10
    );
    assert_eq!(
        find_path(1, 4, Vector::ZERO, false, &edges, &clusters, &mut s),
        20
    );
    assert_eq!(
        find_path(1, 3, Vector::ZERO, true, &edges, &clusters, &mut s),
        20
    );
}
#[test]
fn no_intercept_sentinel_keeps_finite_controls_when_path_length_overflows() {
    let m = mover();
    let t = Target {
        kind: Kind::Ship,
        objective: Objective::Enter,
        pickup: true,
        velocity: Vector([200.0, 300.0, -400.0]),
        ..target(500.0)
    };
    let r = execute(&m, &t, &[], &[], Options::default());
    assert!(r.step.goal.length_squared().is_infinite());
    assert!(r.controls.axes.iter().all(|x| x.is_finite()));
}
#[derive(Default)]
struct Site {
    events: Vec<(usize, i16)>,
    consumers: Vec<(i16, bool)>,
    resets: usize,
}
impl slots::Site for Site {
    fn changed(&mut self, _: &mut Slots, s: usize, c: Command) {
        self.events.push((s, c.id));
    }
    fn consumer(&mut self, _: &mut Slots, t: Reference, add: bool) {
        self.consumers.push((t.wire_id, add));
    }
    fn reset_plan(&mut self, _: &mut Slots, _: Command) {
        self.resets += 1;
    }
}
fn buoy(id: i16) -> Reference {
    Reference {
        handle: id as u64,
        kind: Type::Buoy,
        wire_id: id,
    }
}
#[test]
fn accepted_cascade_event_order_acquire_release_and_identical_plan_reset() {
    let mut s = Slots::default();
    s.training = true;
    s.npc = true;
    s.pilot = 2;
    s.autopilot = true;
    s.last_update = 10.0;
    let mut site = Site::default();
    let c = Command {
        target: Some(buoy(1)),
        id: slots::GOTO,
    };
    s.set(slots::ACCEPTED, c, &mut site);
    assert_eq!(
        site.events,
        [
            (slots::CURRENT, slots::GOTO),
            (slots::ACCEPTED, slots::GOTO)
        ]
    );
    assert_eq!(site.consumers, [(1, true); 3]);
    assert_eq!(site.resets, 1);
    s.getting_ammo = true;
    s.running_away = true;
    s.check_cooldown = 100;
    s.set(slots::ACCEPTED, c, &mut site);
    assert_eq!(site.resets, 2);
    assert_eq!(site.events.len(), 2);
    assert!(!s.getting_ammo && !s.running_away);
    assert_eq!(s.check_cooldown, 0);
    s.set(
        slots::PLAN,
        Command {
            target: Some(buoy(2)),
            id: slots::GOTO,
        },
        &mut site,
    );
    assert_eq!(&site.consumers[3..], [(2, true), (1, false)]);
}
#[test]
fn completion_keeps_unrelated_accepted_and_queued_commands() {
    let mut s = Slots::default();
    s.training = true;
    let mut site = ();
    s.set(
        slots::PLAN,
        Command {
            target: Some(buoy(1)),
            id: slots::GOTO,
        },
        &mut site,
    );
    s.set(
        slots::ACCEPTED,
        Command {
            target: Some(buoy(2)),
            id: slots::GOTO,
        },
        &mut site,
    );
    s.complete(1, &mut site);
    assert_eq!(s.commands[slots::PLAN].id, slots::NONE);
    assert_eq!(s.commands[slots::ACCEPTED].target, Some(buoy(2)));
}
#[test]
fn multiplayer_set_command_ignores_plan_queued_and_target_repick_preserves_lock() {
    let mut s = Slots::default();
    let mut site = Site::default();
    s.set(
        slots::PLAN,
        Command {
            target: Some(buoy(1)),
            id: 5,
        },
        &mut site,
    );
    assert_eq!(s.commands[3].id, -1);
    let c = Command {
        target: Some(buoy(1)),
        id: 5,
    };
    s.set(slots::CURRENT, c, &mut site);
    s.missile_lock = 0.7;
    s.set(slots::CURRENT, c, &mut site);
    assert_eq!(s.missile_lock, 0.7);
    assert_eq!(site.events.len(), 1);
}
#[test]
fn player_queue_echo_match_strict_timer_join_and_training_exemption() {
    let mut s = Slots::default();
    let mut q = PlayerQueue::default();
    assert!(q.queue(
        &mut s,
        Command {
            target: Some(buoy(1)),
            id: 5
        },
        (9, 1),
        100.0,
        true
    ));
    assert!(!q.respond(&mut s, 1, None));
    assert!(!q.expire(&mut s, 114.999));
    assert!(q.respond(&mut s, 5, None));
    assert_eq!(s.commands[1].id, 5);
    q.queue(
        &mut s,
        Command {
            target: Some(Reference {
                handle: 2,
                kind: Type::Ship,
                wire_id: 2,
            }),
            id: 7,
        },
        (0, 2),
        200.0,
        true,
    );
    q.respond(&mut s, 7, Some(4));
    assert_eq!(q.wing, 4);
    assert_eq!(s.commands[1].id, 5);
    q.queue(
        &mut s,
        Command {
            target: None,
            id: 1,
        },
        (-1, -1),
        300.0,
        true,
    );
    s.training = true;
    assert!(!q.expire(&mut s, 400.0));
    s.training = false;
    assert!(q.expire(&mut s, 315.0));
}
#[test]
fn typed_and_dispatch_legality_keep_original_csharp_distinctions() {
    let p = slots::Pilot {
        id: 1,
        mission: 1,
        pilot: 2,
        parent: false,
        building: false,
        drilling: false,
        capabilities: 2,
        builder_mask: None,
    };
    let t = slots::LegalTarget {
        id: 2,
        mission: 1,
        kind: Type::Warp,
        shape: slots::Shape::Model,
        friendly: false,
        pilot: 10,
        in_space: true,
        capabilities: 0,
        asteroid_mask: 0,
        can_mine: false,
    };
    assert!(slots::legal(p, slots::ATTACK, Some(t)));
    assert!(!slots::dispatch_legal(p, slots::ATTACK, Some(t)));
    assert!(!slots::legal(p, slots::DO_NOTHING, Some(t)));
    assert!(slots::legal(p, slots::DO_NOTHING, None));
    let t = slots::LegalTarget {
        kind: Type::Ship,
        shape: slots::Shape::Ship,
        capabilities: 4,
        ..t
    };
    assert!(slots::legal(p, slots::PICKUP, Some(t)));
    assert!(!slots::legal(
        slots::Pilot { parent: true, ..p },
        slots::PICKUP,
        Some(t)
    ));
}
#[test]
fn visibility_own_side_precedes_scanner_and_cloak_range_rear_penalty() {
    use orders::navigation::{Visibility, can_see, target_present};
    let m = mover();
    let v = Visibility {
        side: Some(0),
        owner: Some(1),
        side_seen: false,
        parent: false,
        sector: Some(1),
        target_sector: 1,
        position: Vector([0.0, 0.0, -100.0]),
        radius: 5.0,
        signature: 1.0,
        signature_scale: 1.0,
        scanner: 100.0,
        flag: false,
    };
    assert!(can_see(&m, v, &[]));
    assert!(!can_see(
        &m,
        Visibility {
            signature: 0.0,
            ..v
        },
        &[]
    ));
    assert!(can_see(
        &m,
        Visibility {
            owner: Some(0),
            parent: true,
            target_sector: 2,
            ..v
        },
        &[]
    ));
    assert!(!target_present(true, false, true));
    assert!(!target_present(false, true, true));
}
#[test]
fn player_queue_buoy_properties_hold_across_silent_acceptance() {
    let mut slots = Slots::default();
    slots.training = true;
    let mut queue = PlayerQueue::default();
    let mut site = Site::default();
    assert!(queue.queue_with_site(
        &mut slots,
        Command {
            target: Some(buoy(1)),
            id: 5
        },
        (9, 1),
        1000.0,
        true,
        &mut site
    ));
    assert!(queue.respond_with_site(&mut slots, 5, None, &mut site));
    assert_eq!(site.consumers, [(1, true), (1, true), (1, false)]);
    assert!(site.events.is_empty());
    assert_eq!(slots.commands[slots::CURRENT].id, -1);
    assert_eq!(slots.accepted_wire, (9, 1));
    assert_eq!(slots.queued_wire, (-1, -1));
}
#[test]
fn accepted_attack_chase_and_periodic_acquisition_keep_native_boundaries() {
    use allegiance_server::sim::transit::Warp;
    use orders::travel::{self, Chase};
    let warp = Warp {
        id: 11,
        sector: 1,
        destination: Some(0),
        partner: 10,
        position: Some(Vector::ZERO),
        forward: Vector([0.0, 0.0, -1.0]),
        radius: 30.0,
        mass_limit: -1.0,
    };
    assert_eq!(
        travel::warp_chase(
            Some(0),
            Some(1),
            Vector([0.0, 0.0, 799.0]),
            false,
            true,
            101.0,
            false,
            &[warp]
        ),
        Chase::Cluster(1)
    );
    for (distance, scanner) in [(800.0, 101.0), (799.0, 100.0), (799.0, f32::NAN)] {
        assert_eq!(
            travel::warp_chase(
                Some(0),
                Some(1),
                Vector([0.0, 0.0, distance]),
                false,
                true,
                scanner,
                false,
                &[warp]
            ),
            Chase::Release
        );
    }
    let mut slots = Slots::default();
    slots.npc = true;
    slots.last_update = 1000.0;
    let mut behaviour = 0x80;
    let priority = Reference {
        kind: Type::Ship,
        handle: 2,
        wire_id: 2,
    };
    let d = travel::goto_tick(
        &mut slots,
        &mut behaviour,
        true,
        None,
        Some(priority),
        1010.0,
    );
    assert_eq!(d.priority, Some(priority));
    assert!(d.accept_priority && !d.interrupt);
    assert_eq!(slots.check_cooldown, 100);
    assert_eq!(behaviour & 0x80, 0);
    let d = travel::goto_tick(
        &mut slots,
        &mut behaviour,
        true,
        Some(priority),
        None,
        1010.1,
    );
    assert!(d.reacquire.is_none());
    assert_eq!(slots.check_cooldown, 99);
}
#[test]
fn objective_capabilities_and_rear_scanner_rules_remain_distinct() {
    use orders::navigation::{builder_objective, goto_objective};
    assert_eq!(
        goto_objective(Kind::Ship, 0x10, 0x400, false),
        Objective::Enter
    );
    assert_eq!(
        goto_objective(Kind::Station, 0x80, 0x20, false),
        Objective::Goto
    );
    assert_eq!(
        goto_objective(Kind::Station, 0x80, 0x20, true),
        Objective::Enter
    );
    assert_eq!(
        builder_objective(6, Vector([0.0, 0.0, 0.5])),
        Objective::Goto
    );
    assert_eq!(
        builder_objective(6, Vector([0.0, 0.0, 0.5001])),
        Objective::Enter
    );
}
#[test]
fn unseen_combat_retains_controls_through_five_seconds_then_investigates() {
    use orders::combat::{self, Action, Combat};
    let mut slots = Slots::default();
    slots.last_update = 1000.0;
    let mut c = Combat::default();
    let target = combat::Target {
        id: 2,
        position: Vector([0.0, 0.0, -100.0]),
        velocity: Vector::ZERO,
        radius: 5.0,
        local: true,
        enemy: true,
        visible: false,
        accepted: true,
        investigate: true,
    };
    let input = combat::Input {
        target: Some(target),
        weapon: Some(combat::Weapon {
            speed: 100.0,
            lifespan: 3.0,
            ammo: false,
            speed_ammo: 1.0,
            absolute: false,
        }),
        missile: None,
        controls: orders::neutral(),
        before_plot: allegiance_server::sim::motion::Controls {
            axes: [0.1, 0.2, 0.3],
            throttle: 0.4,
        },
        state: 0,
        dt: 0.05,
        dodged: false,
        dodge_state: 0,
        defending: false,
        priority: None,
    };
    c.plot(&mover(), &mut slots, input);
    assert_eq!(slots.target_first_not_seen, Some(1000.0));
    slots.last_update = 1003.001;
    let r = c.plot(&mover(), &mut slots, input);
    assert_eq!(r.controls.throttle, 0.4);
    assert_eq!(r.action, Action::None);
    slots.last_update = 1005.0;
    assert_eq!(c.plot(&mover(), &mut slots, input).action, Action::None);
    slots.last_update = 1005.001;
    assert_eq!(
        c.plot(&mover(), &mut slots, input).action,
        Action::Investigate
    );
}
#[path = "transit_support.rs"]
mod transit_support;
#[test]
fn replacement_rearms_h44_cached_route_without_changing_other_transit_state() {
    use allegiance_server::sim::{
        dock::World,
        transit::{self, Event, Transit, WarpState},
    };
    use orders::navigation::{self, Completion, Input, Navigation};
    #[derive(Default)]
    struct Host(Vec<Option<Vector>>);
    impl transit::Site for Host {
        fn event(&mut self, _: &mut Transit, _: &mut World, event: Event) {
            if let Event::Approach { goal, .. } = event {
                self.0.push(goal);
            }
        }
    }
    impl navigation::Site for Host {}
    let (mut world, mut transit) = transit_support::world(1);
    let mut navigation = Navigation::default();
    let mut scratch = navigation::Scratch::default();
    let mut host = Host::default();
    let f = transit.flight_mut(1).unwrap();
    f.npc = true;
    f.warp_state = WarpState::Waiting;
    f.next_warp = 1017.0;
    f.arrival = 17;
    f.guard_blocks = 3;
    f.time_left = 2.0;
    f.ripcord_factor = 1.2;
    f.flag = true;
    f.command_probe = Some(9);
    f.goal = Some((1, Vector([1.0, 2.0, 3.0])));
    f.layer_sector = Some(0);
    let input = Input {
        native: false,
        npc: true,
        autopilot: true,
        ga: [1.0; 4],
        now: 1000.1,
        target: Some(Target {
            cluster: 1,
            ..target(500.0)
        }),
        completion: Completion::Waypoint,
        bays: &[],
        legacy_dock: None,
        obstacles: &[],
        ripcord_obstacles: &[],
        clusters: &[],
        view: 0,
        allow_ripcord: false,
    };
    navigation.plot(&mut world, 1, &mut transit, input, &mut scratch, &mut host);
    assert_eq!(host.0.last(), Some(&Some(Vector::ZERO)));
    transit.warps[0].position = Some(Vector([1000.0, 0.0, 0.0]));
    navigation.new_order();
    navigation.plot(&mut world, 1, &mut transit, input, &mut scratch, &mut host);
    assert_eq!(host.0.last(), Some(&Some(Vector([1000.0, 0.0, 0.0]))));
    let f = transit.flight(1).unwrap();
    assert!(f.npc && f.flag);
    assert_eq!(f.warp_state, WarpState::Waiting);
    assert_eq!((f.next_warp, f.arrival, f.guard_blocks), (1017.0, 17, 3));
    assert_eq!((f.time_left, f.ripcord_factor), (2.0, 1.2));
    assert_eq!((f.command_probe, f.layer_sector), (Some(9), Some(0)));
    assert_eq!(f.goal, Some((1, Vector([1.0, 2.0, 3.0]))));
    assert_eq!(transit.peers, [1]);
}
