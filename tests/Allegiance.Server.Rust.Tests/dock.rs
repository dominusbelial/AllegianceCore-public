#![forbid(unsafe_code)]
use allegiance_server::{
    data::{
        core_parts::{Hull, Part},
        cvh::{Bay, Plane},
        net_random::NetRandom,
    },
    sim::{
        dock::*,
        equipment,
        fire::SpreadRandom,
        motion::{Orientation, Vector},
    },
};
fn put(b: &mut [u8], o: usize, x: f32) {
    b[o..o + 4].copy_from_slice(&x.to_le_bytes());
}
fn hull(id: i16, cap: i16) -> Hull {
    let mut b = vec![0u8; 660];
    b[446..448].copy_from_slice(&id.to_le_bytes());
    b[494..496].copy_from_slice(&cap.to_le_bytes());
    b[450] = 4;
    b[451] = 2;
    put(&mut b, 364, 10.0);
    put(&mut b, 424, 10.0);
    Hull::decode(&b).unwrap()
}
fn ship(id: u64, cap: i16) -> Ship {
    let mut s = Ship::new(
        id,
        equipment::Ship::new(hull(id as i16, cap), equipment::Env::identity(0.5), 1000.0),
    );
    s.mission = Some(1);
    s.sector = Some(0);
    s.side = Some(0);
    s.peer = true;
    s
}
fn station() -> Station {
    Station {
        id: 100,
        mission: 1,
        sector: 0,
        side: 0,
        position: Vector::ZERO,
        orientation: Orientation::default(),
        radius: 100.0,
        capabilities: LAND | CAPITAL_LAND | RESTART,
        shield: 1.0,
        dead: false,
        resolved: true,
        launch_position: 0,
        last_launch: f64::NEG_INFINITY,
    }
}
fn weapon(s: &mut Ship, mount: u8) {
    let mut b = [0u8; 424];
    b[372..374].copy_from_slice(&(101i16 + mount as i16).to_le_bytes());
    b[376..378].copy_from_slice(&1i16.to_le_bytes());
    let p = Part::decode(&b).unwrap();
    s.equipment.mount_part(&p, 1, mount, 255);
}
struct Host {
    pod: Hull,
    events: Vec<Event>,
    expire_docks: bool,
}
impl Default for Host {
    fn default() -> Self {
        Self {
            pod: hull(33, LIFE_POD | FIGHTER),
            events: Vec::new(),
            expire_docks: false,
        }
    }
}
impl Site for Host {
    fn event(&mut self, _: &mut World, e: Event) {
        self.events.push(e);
    }
    fn lifepod(&self, _: Option<i16>) -> Option<&Hull> {
        Some(&self.pod)
    }
    fn expire(&mut self, w: &mut World, id: u64, _: f64) {
        if self.expire_docks {
            w.ship_mut(id).unwrap().set_station(Some(100), 1000.0);
        }
    }
}
fn world(ships: Vec<Ship>) -> World {
    let mut w = World::default();
    w.mission_time = 1000.0;
    w.stations.push(station());
    for s in ships {
        w.register(s);
    }
    w
}
#[test]
fn wrong_side_refusal_then_success_and_exact_launch_debounce() {
    let mut s = ship(1, FIGHTER);
    s.side = Some(1);
    let mut w = world(vec![s]);
    let mut h = Host::default();
    assert!(!w.dock_at(1, 100, 1000.0, &mut h));
    assert!(matches!(
        h.events.last(),
        Some(Event::Denied {
            reason: Denial::WrongSide,
            ..
        })
    ));
    let s = w.ship_mut(1).unwrap();
    s.side = Some(0);
    s.last_launch = 1000.0;
    assert!(!w.dock_at(1, 100, 1007.999, &mut h));
    assert!(w.dock_at(1, 100, 1008.0, &mut h));
    assert_eq!(w.ship(1).unwrap().last_dock, 1008.0);
}
#[test]
fn full_turrets_refuse_then_authenticated_observer_boards() {
    let mut c = ship(1, CARRIER);
    c.station = Some(100);
    weapon(&mut c, 2);
    let mut a = ship(2, FIGHTER);
    a.station = Some(100);
    let mut b = ship(3, FIGHTER);
    b.station = Some(100);
    let mut w = world(vec![c, a, b]);
    let mut h = Host::default();
    assert!(w.board(2, 1, 1000.0, &mut h));
    assert_eq!(w.ship(2).unwrap().turret, Some(2));
    assert!(!w.board(3, 1, 1000.0, &mut h));
    w.ship_mut(3).unwrap().admin = true;
    assert!(w.board(3, 1, 1000.0, &mut h));
    assert_eq!(w.ship(3).unwrap().turret, None);
    assert_eq!(w.ship(1).unwrap().children, [2, 3]);
}
#[test]
fn parent_docks_before_children_in_registration_order() {
    let mut c = ship(1, CARRIER);
    c.children.extend([3, 2]);
    let mut a = ship(2, FIGHTER);
    a.parent = Some(1);
    let mut b = ship(3, FIGHTER);
    b.parent = Some(1);
    let mut w = world(vec![c, a, b]);
    let mut h = Host::default();
    assert!(w.dock_at(1, 100, 1000.0, &mut h));
    let members: Vec<_> = h
        .events
        .iter()
        .filter_map(|e| {
            if let Event::Membership { ship, .. } = e {
                Some(*ship)
            } else {
                None
            }
        })
        .collect();
    assert_eq!(members, [1, 3, 2]);
    assert_eq!(w.ship(2).unwrap().last_dock, f64::NEG_INFINITY);
}
#[test]
fn same_tick_ties_follow_registration_not_wire_id() {
    let mut w = world(vec![ship(90, LIFE_POD), ship(50, RESCUE), ship(1, RESCUE)]);
    let mut h = Host::default();
    let mut scratch = Scratch::default();
    assert!(scratch.rescue_pairs(&mut w, 0, &mut h));
    assert_eq!(scratch.rescues, [(90, 50)]);
    scratch.rescue_pairs(&mut w, 0, &mut h);
    assert_eq!(scratch.rescues.len(), 1);
    scratch.drain(&mut w, 1000.0, &mut h);
    assert_eq!(w.ship(90).unwrap().station, Some(100));
    assert_eq!(w.ship(50).unwrap().station, None);
}
#[test]
fn one_rescuer_two_pods_proximity_latches_both_but_contacts_latch_pod_only() {
    let mut w = world(vec![ship(1, RESCUE), ship(2, LIFE_POD), ship(3, LIFE_POD)]);
    let mut h = Host::default();
    let mut s = Scratch::default();
    s.rescue_pairs(&mut w, 0, &mut h);
    assert_eq!(s.rescues, [(2, 1)]);
    w.ship_mut(3).unwrap().position = Vector([9000.0, 0.0, 0.0]);
    assert!(s.contact_rescue(&mut w, 1, 3, &mut h));
    assert_eq!(s.rescues, [(2, 1), (3, 1)]);
    assert!(s.contact_rescue(&mut w, 1, 3, &mut h));
    assert_eq!(s.rescues.len(), 2);
}
#[test]
fn oxygen_strict_boundary_fire_once_and_dock_cancels() {
    let mut p = ship(1, LIFE_POD);
    p.deadline = Some(1300.0);
    let mut w = world(vec![p]);
    let mut h = Host::default();
    assert!(!w.oxygen(1, 1300.0, &mut h));
    assert!(w.oxygen(1, 1300.0001, &mut h));
    assert_eq!(w.ship(1).unwrap().deadline, Some(f64::INFINITY));
    assert!(!w.oxygen(1, 1301.0, &mut h));
    let p = w.ship_mut(1).unwrap();
    p.set_station(Some(100), 1400.0);
    assert_eq!(p.deadline, None);
    p.set_station(None, 1400.0);
    assert_eq!(p.deadline, Some(1700.0));
    p.set_station(None, 1500.0);
    assert_eq!(p.deadline, Some(1700.0));
    h.expire_docks = true;
    assert!(w.oxygen(1, 1700.1, &mut h));
    assert_eq!(w.ship(1).unwrap().deadline, None);
}
#[test]
fn promote_transfers_siblings_then_demotes_pilot_and_keeps_own_turn_rates() {
    let mut c = ship(1, CARRIER);
    c.station = Some(100);
    weapon(&mut c, 2);
    weapon(&mut c, 3);
    let mut a = ship(2, FIGHTER);
    a.station = Some(100);
    let mut b = ship(3, FIGHTER);
    b.station = Some(100);
    let mut w = world(vec![c, a, b]);
    let mut h = Host::default();
    w.board(2, 1, 1000.0, &mut h);
    w.board(3, 1, 1000.0, &mut h);
    w.ship_mut(2).unwrap().equipment.kinematics.turn_rates = [1.0, 2.0, 3.0];
    h.events.clear();
    assert!(w.promote(2, false, &mut h));
    assert_eq!(w.ship(2).unwrap().children, [3, 1]);
    assert_eq!(w.ship(1).unwrap().parent, Some(2));
    assert_eq!(w.ship(1).unwrap().turret, Some(2));
    assert!(w.ship(1).unwrap().equipment.parts.is_empty());
    assert_eq!(
        w.ship(2).unwrap().equipment.kinematics.turn_rates,
        [1.0, 2.0, 3.0]
    );
    let passengers: Vec<_> = h
        .events
        .iter()
        .filter_map(|e| {
            if let Event::Passenger {
                parent,
                child,
                added,
            } = e
            {
                Some((*parent, *child, *added))
            } else {
                None
            }
        })
        .collect();
    assert_eq!(
        passengers,
        [(1, 2, false), (1, 3, false), (2, 3, true), (2, 1, true)]
    );
}
#[test]
fn leave_requires_docked_actual_parent_and_restores_pod() {
    let mut c = ship(1, CARRIER);
    c.children.push(2);
    let mut a = ship(2, FIGHTER);
    a.parent = Some(1);
    a.turret = Some(2);
    let mut w = world(vec![c, a]);
    let mut h = Host::default();
    assert!(!w.leave(2, 1, &mut h));
    w.ship_mut(1).unwrap().station = Some(100);
    assert!(w.leave(2, 1, &mut h));
    assert_eq!(w.ship(2).unwrap().parent, None);
    assert!(w.ship(2).unwrap().has(LIFE_POD));
    assert_eq!(w.ship(2).unwrap().deadline, Some(1300.0));
}
#[test]
fn ejection_draws_twice_and_retains_csharp_child_memberships() {
    struct R {
        rng: NetRandom,
        n: usize,
    }
    impl SpreadRandom for R {
        fn next_double(&mut self) -> f64 {
            self.n += 1;
            self.rng.next_double()
        }
    }
    let mut p = ship(1, CARRIER);
    p.children.push(2);
    let mut child = ship(2, FIGHTER);
    child.parent = Some(1);
    let mut w = world(vec![p, child]);
    let mut h = Host::default();
    let mut r = R {
        rng: NetRandom::new(430043),
        n: 0,
    };
    assert!(w.eject(
        1,
        Vector([1.0, 2.0, 3.0]),
        Some(Vector([10.0, 20.0, 30.0])),
        &mut r,
        &mut h
    ));
    assert_eq!(r.n, 2);
    assert_eq!(w.ship(1).unwrap().children, [2]);
    assert_eq!(w.ship(2).unwrap().parent, Some(1));
    assert_eq!(
        w.ship(1).unwrap().equipment.kinematics.turn_rates[2],
        2.0 * std::f32::consts::PI
    );
}
#[test]
fn station_rescue_is_else_of_landing_capability() {
    let mut w = world(vec![ship(1, LIFE_POD | FIGHTER)]);
    w.stations[0].capabilities |= STATION_RESCUE;
    let mut s = Scratch::default();
    let mut h = Host::default();
    s.station_rescue_pairs(&mut w, 0, &mut h);
    assert!(s.station_rescues.is_empty());
    w.stations[0].capabilities = STATION_RESCUE | RESTART;
    s.station_rescue_pairs(&mut w, 0, &mut h);
    assert_eq!(s.station_rescues, [(1, Some(100))]);
}
#[test]
fn approach_rotated_equal_error_ties_and_enter_roll() {
    use approach::*;
    let a = Approach {
        position: Vector([0.0, 0.0, 200.0]),
        velocity: Vector::ZERO,
        orientation: Orientation::default(),
        target: Vector::ZERO,
        distance_rest: 0.0,
        position_rest: Vector([0.0, 0.0, 200.0]),
        radius: 30.0,
        yaw_rate: 0.0,
        pitch_rate: 0.0,
        experimental: false,
        preference: -1,
    };
    let b = approach::Bay {
        center: Vector([0.0, 0.0, 20.0]),
        direction: Vector([0.0, 0.0, 1.0]),
    };
    let s = station(a, &[b, b], 2);
    assert_eq!(s.bay, 1);
    assert_eq!(s.mask, mask::ENTER | mask::NO_DODGE | mask::ROLL);
    assert_eq!(s.goal, Vector([0.0, 0.0, 20.0]));
}
#[test]
fn carrier_garage_uses_relative_velocity_and_all_planes() {
    let b = Bay {
        scale: 1.0,
        launches: vec![],
        lands: std::iter::once(0..1).collect(),
        planes: vec![Plane {
            position: [0.0; 3],
            direction: [0.0, 0.0, 1.0],
        }],
        capital_land_slots: 1,
    };
    assert!(!geometry::carrier_inside(
        &b,
        Vector::ZERO,
        Vector::ZERO,
        Orientation::default(),
        Vector::ZERO,
        Vector([0.0, 0.0, 10.0]),
        1.0,
        0.0
    ));
    assert!(geometry::carrier_inside(
        &b,
        Vector::ZERO,
        Vector::ZERO,
        Orientation::default(),
        Vector::ZERO,
        Vector([0.0, 0.0, 10.0]),
        1.0,
        0.1
    ));
}
#[test]
fn repeated_site_refusal_at_same_clock_never_tries_second_station() {
    struct Reject {
        seen: Vec<u64>,
    }
    impl Site for Reject {
        fn allowed_dock(&mut self, _: &mut World, _: u64, station: u64) -> bool {
            self.seen.push(station);
            false
        }
    }
    let mut w = world(vec![ship(1, FIGHTER)]);
    let mut second = station();
    second.id = 101;
    w.stations.push(second);
    let mut s = Scratch::default();
    let mut h = Reject { seen: Vec::new() };
    w.docks(0, 1000.0, &mut s, &mut h);
    w.docks(0, 1000.0, &mut s, &mut h);
    assert_eq!(h.seen, [100, 100]);
    assert_eq!(w.ship(1).unwrap().station, None);
}
#[test]
fn synchronous_rescue_refusal_changes_next_pair_before_it_is_read() {
    struct Mutate {
        attempts: usize,
    }
    impl Site for Mutate {
        fn rescue_allowed(&mut self, w: &mut World, _: u64, _: Option<u64>) -> bool {
            self.attempts += 1;
            w.ship_mut(3).unwrap().side = Some(1);
            false
        }
    }
    let mut w = world(vec![ship(1, LIFE_POD), ship(2, RESCUE), ship(3, RESCUE)]);
    let mut scratch = Scratch::default();
    let mut h = Mutate { attempts: 0 };
    scratch.rescue_pairs(&mut w, 0, &mut h);
    assert_eq!(h.attempts, 1);
    assert!(scratch.rescues.is_empty());
}
#[test]
fn recycled_slots_keep_new_registration_order_and_old_identity_invalid() {
    let mut w = world(vec![ship(90, LIFE_POD), ship(50, RESCUE)]);
    assert!(w.retire(90));
    w.register(ship(1, LIFE_POD));
    assert_eq!(w.members(0), [50, 1]);
    assert!(w.ship(90).is_none());
    assert_eq!(w.ships.len(), 2);
    let mut scratch = Scratch::default();
    let mut h = Host::default();
    scratch.rescue_pairs(&mut w, 0, &mut h);
    assert_eq!(scratch.rescues, [(1, 50)]);
}
#[test]
fn nested_snapshot_defers_reuse_until_the_outer_owner_releases_it() {
    let mut w = world(vec![ship(1, RESCUE), ship(2, LIFE_POD)]);
    let old = w.index(1).unwrap();
    w.with_snapshot(|w| {
        assert!(w.retire(1));
        w.with_snapshot(|w| w.register(ship(3, RESCUE)));
        assert_ne!(w.index(3), Some(old));
        assert_eq!(w.ships[old].id, 1);
    });
    let before = w.ships.len();
    w.register(ship(4, RESCUE));
    assert_eq!(w.index(4), Some(old));
    assert_eq!(w.ships.len(), before);
}

#[test]
fn launch_service_restores_energy_without_repair_or_reload_capabilities() {
    let mut s = ship(1, FIGHTER);
    s.equipment.hull.max_energy = allegiance_server::data::core_parts::F32(120.0f32.to_bits());
    s.equipment.energy = 3.0;
    s.fraction = 0.25;
    s.station = Some(100);
    let mut w = world(vec![s]);
    let mut h = Host::default();
    let mut r = LaunchRandom(NetRandom::new(43));
    assert!(w.undock(1, None, 1001.0, 50.0, &mut r, &mut h));
    let s = w.ship(1).unwrap();
    assert_eq!(s.equipment.energy, 120.0);
    assert_eq!(s.fraction, 0.25);
    assert_eq!(s.station, None);
}

#[test]
fn launch_service_is_skipped_before_mission_start_but_launch_still_proceeds() {
    let mut s = ship(1, FIGHTER);
    s.equipment.hull.max_energy = allegiance_server::data::core_parts::F32(120.0f32.to_bits());
    s.equipment.energy = 3.0;
    s.station = Some(100);
    let mut w = world(vec![s]);
    w.started = false;
    let mut h = Host::default();
    let mut r = LaunchRandom(NetRandom::new(43));
    assert!(w.undock(1, None, 1001.0, 50.0, &mut r, &mut h));
    assert_eq!(w.ship(1).unwrap().equipment.energy, 3.0);
    assert_eq!(w.ship(1).unwrap().station, None);
}

struct LaunchRandom(NetRandom);
impl SpreadRandom for LaunchRandom {
    fn next_double(&mut self) -> f64 {
        self.0.next_double()
    }
}

#[allow(dead_code)]
#[path = "../../tools/rs-dock-oracle/chain.rs"]
mod chain;
#[path = "../../tools/rs-dock-oracle/driver.rs"]
mod driver;
#[test]
fn original_csharp_goldens_match_every_ordered_event_and_raw_state_including_live_chain() {
    let directory = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../tests/Allegiance.Server.Rust.Tests/fixtures/dock");
    let mut cases: Vec<_> = std::fs::read_dir(&directory)
        .unwrap()
        .map(|p| p.unwrap().path())
        .filter(|p| p.to_str().unwrap().ends_with(".script.json.gz"))
        .collect();
    cases.sort();
    assert_eq!(cases.len(), 36, "full public corpus must be present");
    for script in cases {
        let unpack = |p: &std::path::Path| {
            let r = std::process::Command::new("gzip")
                .arg("-dc")
                .arg(p)
                .output()
                .unwrap();
            assert!(r.status.success());
            r.stdout
        };
        let input: serde_json::Value = serde_json::from_slice(&unpack(&script)).unwrap();
        let expected = unpack(
            &script.with_file_name(
                script
                    .file_name()
                    .unwrap()
                    .to_str()
                    .unwrap()
                    .replace(".script.json.gz", ".trace.gz"),
            ),
        );
        let actual = if input["chain"].as_bool().unwrap_or(false) {
            chain::run(&input)
        } else {
            driver::run(&input)
        };
        let expected = String::from_utf8(expected).unwrap();
        assert_eq!(
            actual.lines().count(),
            expected.lines().count(),
            "{} row count",
            script.display()
        );
        for (row, (a, e)) in actual.lines().zip(expected.lines()).enumerate() {
            assert_eq!(a, e, "{} row {row}", script.display());
        }
    }
}

#[test]
fn promoted_afterburner_is_realized_for_the_original_h40_tick() {
    let mut carrier = ship(1, CARRIER);
    carrier.station = Some(100);
    weapon(&mut carrier, 2);
    let mut bytes = [0u8; 416];
    bytes[372..374].copy_from_slice(&601i16.to_le_bytes());
    bytes[376..378].copy_from_slice(&7i16.to_le_bytes());
    put(&mut bytes, 396, 1.0);
    put(&mut bytes, 400, 100.0);
    put(&mut bytes, 404, 0.4);
    put(&mut bytes, 408, 0.5);
    carrier
        .equipment
        .mount_part(&Part::decode(&bytes).unwrap(), 1, 0, 80);
    let mut gunner = ship(2, FIGHTER);
    gunner.station = Some(100);
    let mut w = world(vec![carrier, gunner]);
    let mut h = Host::default();
    assert!(w.board(2, 1, 1000.0, &mut h));
    assert!(w.promote(2, false, &mut h));
    let eq = &mut w.ship_mut(2).unwrap().equipment;
    assert!(eq.afterburner.is_some());
    eq.tick(1000.1);
    assert!(!eq.afterburner.unwrap().active);
}
