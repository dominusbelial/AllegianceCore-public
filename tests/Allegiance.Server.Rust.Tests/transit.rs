#![forbid(unsafe_code)]
#[path = "transit_support.rs"]
mod support;
use allegiance_server::{
    data::net_random::NetRandom,
    sim::{dock::World, fire::SpreadRandom, motion::Vector, transit::*},
};
use support::*;
#[derive(Default)]
struct Host {
    events: Vec<Event>,
    queue: bool,
}
impl Site for Host {
    fn event(&mut self, _: &mut Transit, _: &mut World, e: Event) {
        self.events.push(e);
    }
    fn use_ripcord(&mut self, _: &mut Transit, _: &mut World, _: u64, _: Anchor) -> Use {
        if self.queue {
            Use::Queue
        } else {
            Use::Immediate
        }
    }
}
struct Rng {
    inner: NetRandom,
    single: usize,
    double: usize,
}
impl Rng {
    fn new() -> Self {
        Self {
            inner: NetRandom::new(440044),
            single: 0,
            double: 0,
        }
    }
}
impl SpreadRandom for Rng {
    fn next_double(&mut self) -> f64 {
        self.double += 1;
        self.inner.next_double()
    }
}
impl Random for Rng {
    fn next_single(&mut self) -> f32 {
        self.single += 1;
        self.inner.next_single()
    }
}
#[test]
fn native_exit_draw_counts_and_ordered_membership_clock_weapon_reset() {
    let (mut w, mut t) = world(2);
    let mut host = Host::default();
    let mut rng = Rng::new();
    let s = w.ship_mut(1).unwrap();
    s.equipment.kinematics.velocity = Vector([1.0, 2.0, -90.0]);
    s.equipment.state_m = 0x1c001;
    assert!(t.hit_warp(&mut w, 1, 10, &mut rng, &mut host));
    assert_eq!((rng.single, rng.double), (5, 0));
    let ship = w.ship(1).unwrap();
    let expected = ship.equipment.kinematics.orientation.backward() * -(8105.0f32.sqrt() + 15.0);
    assert_eq!(
        ship.equipment.kinematics.velocity.0.map(f32::to_bits),
        expected.0.map(f32::to_bits)
    );
    assert_eq!(w.sectors[0].1, [2]);
    assert_eq!(w.sectors[1].1, [1]);
    assert_eq!(w.ship(1).unwrap().equipment.last_update, 999.5);
    assert_eq!(w.ship(1).unwrap().equipment.state_m, 0x10001);
    assert!(matches!(
        host.events.as_slice(),
        [
            Event::ExitPlacement { .. },
            Event::Leave { sector: 0, .. },
            Event::Enter { sector: 1, .. },
            Event::Warped { .. },
            Event::ChangeCluster { .. }
        ]
    ));
    assert!(t.hit_warp(&mut w, 2, 10, &mut rng, &mut host));
    assert_eq!(rng.single, 7);
}
#[test]
fn player_rearm_requires_two_accepted_updates_and_exact_mission_clock() {
    let mut f = Flight::new(1);
    f.warp_state = WarpState::NoUpdate;
    f.accepted_update(99.0);
    assert_eq!(f.warp_state, WarpState::Waiting);
    assert_eq!(f.next_warp, 101.0);
    f.accepted_update(100.999);
    assert_eq!(f.warp_state, WarpState::Waiting);
    f.accepted_update(101.0);
    assert_eq!(f.warp_state, WarpState::Ready);
    f.npc = true;
    f.warp_state = WarpState::NoUpdate;
    f.accepted_update(200.0);
    assert_eq!(f.warp_state, WarpState::NoUpdate);
}
#[test]
fn reciprocal_pass_respects_no_update_and_never_duplicates_members() {
    let (mut w, mut t) = world(2);
    let mut site = Host::default();
    let mut rng = Rng::new();
    let mut scratch = Scratch::default();
    t.move_to(&mut w, 2, 1, &mut site);
    site.events.clear();
    t.aleph_pass(&mut w, 0, 1000.0, 0.0, &mut scratch, &mut rng, &mut site);
    t.aleph_pass(&mut w, 1, 1000.0, 0.0, &mut scratch, &mut rng, &mut site);
    assert_eq!(w.sectors[0].1, [2]);
    assert_eq!(w.sectors[1].1, [1]);
    assert_eq!(
        site.events
            .iter()
            .filter(|e| matches!(e, Event::Warped { .. }))
            .count(),
        2
    );
}
#[test]
fn guard_blocks_drift_allows_intent_and_releases_only_beyond_twice_radius() {
    let (mut w, mut t) = world(1);
    t.reentry_guard = true;
    let f = t.flight_mut(1).unwrap();
    f.arrival = 10;
    let mut site = Host::default();
    let mut rng = Rng::new();
    let mut scratch = Scratch::default();
    t.aleph_pass(&mut w, 0, 1000.0, 0.0, &mut scratch, &mut rng, &mut site);
    assert_eq!(t.flight(1).unwrap().guard_blocks, 1);
    assert_eq!(rng.single, 0);
    w.ship_mut(1).unwrap().position = Vector([70.0, 0.0, 0.0]);
    t.aleph_pass(&mut w, 0, 1000.0, 0.0, &mut scratch, &mut rng, &mut site);
    assert_eq!(t.flight(1).unwrap().arrival, 10);
    w.ship_mut(1).unwrap().position = Vector([70.001, 0.0, 0.0]);
    t.aleph_pass(&mut w, 0, 1000.0, 0.0, &mut scratch, &mut rng, &mut site);
    assert_eq!(t.flight(1).unwrap().arrival, -1);
    w.ship_mut(1).unwrap().position = Vector::ZERO;
    let f = t.flight_mut(1).unwrap();
    f.arrival = 10;
    f.intended = 10;
    t.aleph_pass(&mut w, 0, 1000.0, 0.0, &mut scratch, &mut rng, &mut site);
    assert_eq!(w.ship(1).unwrap().sector, Some(1));
}
#[test]
fn cached_route_miss_recovers_only_when_navigation_view_changes() {
    struct Sight(bool);
    impl Site for Sight {
        fn can_see_warp(&self, _: &World, _: u64, _: Warp) -> bool {
            self.0
        }
    }
    let (mut w, mut t) = world(1);
    t.seen_routing = true;
    let mut scratch = Scratch::default();
    let mut site = Sight(false);
    assert_eq!(t.approach(&mut w, 1, 1, 0, &mut scratch, &mut site), None);
    site.0 = true;
    assert_eq!(t.approach(&mut w, 1, 1, 0, &mut scratch, &mut site), None);
    assert_eq!(
        t.approach(&mut w, 1, 1, 1, &mut scratch, &mut site),
        Some(Vector::ZERO)
    );
    assert_eq!(t.approach(&mut w, 1, 99, 1, &mut scratch, &mut site), None);
}
#[test]
fn bfs_keeps_registration_ties_and_skips_dangling_edges() {
    let (w, mut t) = world(1);
    t.sectors.push((2, 1000.0));
    t.warps = vec![
        warp(50, 0, 0, None),
        warp(30, 0, 0, Some(1)),
        warp(20, 0, 0, Some(2)),
        warp(60, 1, 0, Some(2)),
    ];
    let mut scratch = Scratch::default();
    let site = Host::default();
    assert_eq!(t.route(&w, 1, 0, 2, &mut scratch, &site), Some(20));
    assert_eq!(t.route(&w, 1, 0, 0, &mut scratch, &site), None);
}
#[test]
fn cancelling_queued_zero_on_the_teleport_tick_draws_and_moves_nothing() {
    let (mut w, mut t) = world(1);
    w.stations.push(station());
    let mut site = Host {
        queue: true,
        ..Default::default()
    };
    let mut rng = Rng::new();
    let mut scratch = Scratch::default();
    assert!(t.request(&mut w, 1, Some(1), &mut site));
    t.countdown(&mut w, 0, 2.0, &mut scratch, &mut rng, &mut site);
    assert_eq!(t.pending_teleports, [(0, 1)]);
    assert_eq!(t.flight(1).unwrap().time_left, 0.0);
    t.request(&mut w, 1, None, &mut site);
    t.drain_teleports(&mut w, &mut rng, &mut site);
    assert_eq!((rng.single, rng.double), (0, 0));
    assert_eq!(w.ship(1).unwrap().sector, Some(0));
    assert!(t.pending_teleports.is_empty());
}
#[test]
fn energy_failure_is_consumed_and_cost_belongs_to_anchor() {
    let (mut w, mut t) = world(2);
    let mut site = Host::default();
    let mut rng = Rng::new();
    t.move_to(&mut w, 2, 1, &mut site);
    w.ship_mut(2).unwrap().equipment.energy = 29.0;
    assert!(t.request(&mut w, 1, Some(1), &mut site));
    assert!(!t.teleport(&mut w, 1, &mut rng, &mut site));
    assert!(t.flight(1).unwrap().ripcord.is_none());
    assert_eq!(rng.double, 0);
    assert_eq!(w.ship(2).unwrap().equipment.energy, 29.0);
    w.ship_mut(2).unwrap().equipment.energy = 30.0;
    t.request(&mut w, 1, Some(1), &mut site);
    assert!(t.teleport(&mut w, 1, &mut rng, &mut site));
    assert_eq!(w.ship(2).unwrap().equipment.energy, 0.0);
    assert_eq!(rng.double, 2);
}
#[test]
fn probe_horizon_is_float_add_then_double_and_continue_does_not_retest_it() {
    let (mut w, mut t) = world(1);
    t.probes.push(Probe {
        id: 99,
        sector: 1,
        side: Some(0),
        position: Vector::ZERO,
        radius: 2.0,
        deploy: 999.0,
        expire: 1003.0,
        delay: 1.0,
        live: true,
    });
    let mut site = Host::default();
    assert!(t.request(&mut w, 1, Some(1), &mut site));
    w.mission_time = 1002.0;
    let a = t.flight(1).unwrap().ripcord.unwrap();
    assert!(!t.probes[0].can_ripcord(w.mission_time, 2.0));
    assert!(t.anchor_legal(&w, 1, a, &site));
}
#[test]
fn snapshot_callback_cancels_next_participant_and_moves_anchor_synchronously() {
    struct Cancel;
    impl Site for Cancel {
        fn event(&mut self, t: &mut Transit, w: &mut World, e: Event) {
            if matches!(e, Event::Teleport { ship: 1, .. }) {
                t.clear_ripcord(w, 2);
            }
        }
    }
    let (mut w, mut t) = world(2);
    w.stations.push(station());
    let mut site = Cancel;
    let mut rng = Rng::new();
    let mut scratch = Scratch::default();
    t.request(&mut w, 1, Some(1), &mut site);
    t.request(&mut w, 2, Some(1), &mut site);
    t.countdown(&mut w, 0, 2.0, &mut scratch, &mut rng, &mut site);
    assert_eq!(w.ship(1).unwrap().sector, Some(1));
    assert_eq!(w.ship(2).unwrap().sector, Some(0));
    assert!(t.flight(2).unwrap().ripcord.is_none());
}
#[test]
fn recycled_wire_target_resolves_to_the_new_generation_without_reading_old_slot() {
    let (mut w, mut t) = world(2);
    let mut site = Host::default();
    t.move_to(&mut w, 2, 1, &mut site);
    t.request(&mut w, 1, Some(1), &mut site);
    let a = t.flight(1).unwrap().ripcord.unwrap();
    w.retire(2);
    t.retire(2);
    w.register(ship(0x10007, 0x40));
    t.register(Flight::new(0x10007));
    t.bind_identity(AnchorKind::Ship, 0x10007, 2);
    let rebound = t.resolve_anchor(&w, a).unwrap();
    assert_eq!(rebound.id, 0x10007);
    assert_eq!(rebound.wire_id, 2);
}
#[test]
fn selection_requires_real_alliance_but_continuation_accepts_override() {
    struct Alliances;
    impl Site for Alliances {
        fn friendly(&self, _: i16, _: i16) -> bool {
            true
        }
    }
    let (mut w, mut t) = world(2);
    let mut site = Alliances;
    t.allow_allied = true;
    t.move_to(&mut w, 2, 1, &mut site);
    w.ship_mut(2).unwrap().side = Some(1);
    assert!(t.find_anchor(&w, 1, 1, &site).is_none());
    let anchor = Anchor {
        kind: AnchorKind::Ship,
        id: 2,
        wire_id: 2,
        sector: 1,
    };
    assert!(t.anchor_legal(&w, 1, anchor, &site));
}
#[test]
fn queued_drains_follow_mission_order_even_when_detection_order_is_reversed() {
    let (mut w, mut t) = world(3);
    let mut site = Host {
        queue: true,
        ..Default::default()
    };
    let mut rng = Rng::new();
    let mut scratch = Scratch::default();
    w.stations.push(station());
    let mut local = station();
    local.id = 101;
    local.sector = 0;
    w.stations.push(local);
    t.move_to(&mut w, 2, 1, &mut site);
    t.request(&mut w, 1, Some(1), &mut site);
    t.request(&mut w, 2, Some(0), &mut site);
    t.countdown(&mut w, 1, 2.0, &mut scratch, &mut rng, &mut site);
    t.countdown(&mut w, 0, 2.0, &mut scratch, &mut rng, &mut site);
    site.events.clear();
    t.drain_teleports(&mut w, &mut rng, &mut site);
    let ships: Vec<_> = site
        .events
        .iter()
        .filter_map(|e| {
            if let Event::Teleport { ship, .. } = e {
                Some(*ship)
            } else {
                None
            }
        })
        .collect();
    assert_eq!(ships, [1, 2]);
}
#[test]
fn station_tier_picks_nearest_by_goal_and_by_ship_position() {
    let (mut w, mut t) = world(1);
    let mut far = station();
    far.id = 101;
    far.position = Vector([5000.0, 0.0, 0.0]);
    w.stations.push(far); // farther station is FIRST in mission order
    w.stations.push(station()); // nearer station (1000,0,0) is second
    let site = Host::default();
    // No goal: FindTarget measures from the ripping ship's own position (0,0,0).
    assert_eq!(t.find_anchor(&w, 1, 1, &site).unwrap().id, 100);
    // Goal at (4000,0,0): the station at 5000 is nearest to the goal.
    t.flight_mut(1).unwrap().goal = Some((1, Vector([4000.0, 0.0, 0.0])));
    assert_eq!(t.find_anchor(&w, 1, 1, &site).unwrap().id, 101);
    // A goal in another sector is not the goal of this search.
    t.flight_mut(1).unwrap().goal = Some((0, Vector([4000.0, 0.0, 0.0])));
    assert_eq!(t.find_anchor(&w, 1, 1, &site).unwrap().id, 100);
}
#[test]
fn ship_tier_picks_lowest_ripcord_debt_before_mission_order() {
    let (mut w, mut t) = world(3);
    let mut site = Host::default();
    t.move_to(&mut w, 2, 1, &mut site);
    t.move_to(&mut w, 3, 1, &mut site);
    // Ship 3 rips to ship 2, so ship 2 carries ship 3's RipcordCost (30.0,
    // Igc/shipIGC.h:1836-1849) while ship 3 carries none.
    t.flight_mut(3).unwrap().ripcord = Some(Anchor {
        kind: AnchorKind::Ship,
        id: 2,
        wire_id: 2,
        sector: 1,
    });
    assert_eq!(t.find_anchor(&w, 1, 1, &site).unwrap().id, 3);
}
#[test]
fn ship_tier_breaks_equal_debt_by_goal_distance_then_mission_order() {
    let (mut w, mut t) = world(3);
    let mut site = Host::default();
    t.move_to(&mut w, 2, 1, &mut site);
    t.move_to(&mut w, 3, 1, &mut site);
    w.ship_mut(2).unwrap().position = Vector([10.0, 0.0, 0.0]);
    w.ship_mut(3).unwrap().position = Vector([900.0, 0.0, 0.0]);
    // Equal debt and no goal: the first mission ship wins.
    assert_eq!(t.find_anchor(&w, 1, 1, &site).unwrap().id, 2);
    // Equal debt with a goal: squared distance to the goal decides.
    t.flight_mut(1).unwrap().goal = Some((1, Vector([900.0, 0.0, 0.0])));
    assert_eq!(t.find_anchor(&w, 1, 1, &site).unwrap().id, 3);
}
#[test]
fn ship_tier_uses_mission_ships_including_npcs_and_skips_the_source_ship() {
    let (mut w, mut t) = world(2);
    let mut site = Host::default();
    t.move_to(&mut w, 2, 1, &mut site);
    // Native fills `pairs` from the mission ship list (Igc/shipIGC.cpp:3724-3770),
    // so an NPC hull with the ripcord-target capability is a candidate; the port's
    // connection list is not.
    w.ship_mut(2).unwrap().peer = false;
    t.peers.retain(|&p| p != 2);
    assert_eq!(t.find_anchor(&w, 1, 1, &site).unwrap().id, 2);
    // GetSourceShip() excludes a turret/passenger's own parent (shipIGC.h:1481-1484).
    w.ship_mut(1).unwrap().parent = Some(2);
    assert!(t.find_anchor(&w, 1, 1, &site).is_none());
}
