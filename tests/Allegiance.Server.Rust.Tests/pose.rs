use allegiance_server::broadcast::pose::*;
#[test]
fn age_boundaries_and_overflow() {
    let mut w = AgeWindow::default();
    for d in [999., 1000., 3000., 6000.] {
        for i in 0..25 {
            w.record(d * d, i as f64 / 10., false);
        }
    }
    for b in 0..4 {
        assert_eq!(
            w.band(b),
            AgeBand {
                count: 25,
                p50: 1.2,
                p95: 2.3,
                max: 2.4
            }
        );
    }
    assert_eq!(w.older1, 56);
    let mut retired = AgeWindow::default();
    retired.record(36_000_000., 15.123, true);
    w.merge(&retired);
    assert_eq!(w.band(3).p95, 2.4);
    assert_eq!(w.band(3).max, 15.123);
    assert_eq!(w.never, 1);
}
#[test]
fn config_validation_and_clamp() {
    assert_eq!(Config::default().promotion_epsilon, 200.);
    assert!(Config::default().native);
    let mut c = Config {
        min_hz: 100.,
        ..Config::default()
    };
    assert_eq!(c.validate(), Ok(()));
    assert_eq!(c.min_hz, 20.);
    c.min_hz = f64::NAN;
    assert!(c.validate().is_err());
}

use allegiance_server::broadcast::publisher::{Offer, Options, Publisher};
use allegiance_server::session::flight::{Actor, FlightSession, TurretRelay};
use allegiance_server::sim::motion::{Controls, Orientation};
use allegiance_server::wire::{compact::HeavyShipsUpdate, frame::Frame};
use std::sync::{Arc, Mutex};
type Captured = Arc<Mutex<Vec<(u32, i32, Vec<u8>)>>>;
fn capture() -> (Arc<Publisher>, Captured) {
    let frames: Captured = Arc::new(Mutex::new(Vec::new()));
    let sink = frames.clone();
    let publisher = Publisher::new(
        Box::new(move |o: &Offer<'_>| {
            sink.lock()
                .unwrap()
                .push((o.delivery.peer, o.delivery.key, o.bytes.to_vec()));
            Ok(())
        }),
        Options::default(),
    );
    (publisher, frames)
}
fn tick(p: &mut PoseProjector, s: &[Ship], peers: &[Peer], pubs: &Publisher, t: u32) {
    let mut b = pubs.begin(t as i64).unwrap();
    p.project(s, peers, t, t as f64 / 20., 1000., &mut b)
        .unwrap();
    b.complete();
    pubs.flush();
}
#[test]
fn owner_ripcord_rides_motion_and_never_independently_triggers_a_send() {
    let (pubs, frames) = capture();
    let mut s = vec![Ship::new(10, 1)];
    s[0].mining = true;
    let peers = [Peer {
        id: 42,
        ship: 0,
        sector: 0,
        admin: false,
    }];
    let mut p = PoseProjector::new(Config::default(), 1, 1).unwrap();
    tick(&mut p, &s, &peers, &pubs, 0);
    assert_eq!(
        frames
            .lock()
            .unwrap()
            .iter()
            .filter(|f| f.1 == OWN_KEY)
            .count(),
        1
    );
    assert_eq!(
        &frames
            .lock()
            .unwrap()
            .iter()
            .find(|f| f.1 == OWN_KEY)
            .unwrap()
            .2[10..12],
        &[0, 0x40]
    );
    frames.lock().unwrap().clear();
    s[0].ripcord = true;
    tick(&mut p, &s, &peers, &pubs, 1);
    assert!(frames.lock().unwrap().iter().all(|f| f.1 != OWN_KEY));
    frames.lock().unwrap().clear();
    s[0].pose.position[0] = 2.;
    tick(&mut p, &s, &peers, &pubs, 2);
    assert_eq!(
        frames
            .lock()
            .unwrap()
            .iter()
            .find(|f| f.1 == OWN_KEY)
            .unwrap()
            .2[55],
        1
    );
    frames.lock().unwrap().clear();
    s[0].ripcord = false;
    tick(&mut p, &s, &peers, &pubs, 3);
    assert!(frames.lock().unwrap().iter().all(|f| f.1 != OWN_KEY));
    pubs.shutdown();
}
#[test]
fn invalid_build_leaves_latches_and_builder_untouched_and_same_builder_retries() {
    let (pubs, frames) = capture();
    let s = [Ship::new(10, 1)];
    let peer = Peer {
        id: 42,
        ship: 0,
        sector: 0,
        admin: false,
    };
    let mut p = PoseProjector::new(Config::default(), 1, 1).unwrap();
    let mut builder = pubs.begin(0).unwrap();
    assert!(
        p.project(
            &s,
            &[Peer { sector: -1, ..peer }],
            0,
            0.,
            1000.,
            &mut builder
        )
        .is_err()
    );
    assert!(!p.own_latch(42));
    assert!(frames.lock().unwrap().is_empty());
    p.project(&s, &[peer], 0, 0., 1000., &mut builder).unwrap();
    builder.complete();
    pubs.flush();
    assert!(p.own_latch(42));
    assert_eq!(frames.lock().unwrap().len(), 2);
    pubs.shutdown();
}
#[test]
fn h56_relay_is_taken_once_and_all_other_viewers_get_the_same_frozen_relay() {
    let (pubs, frames) = capture();
    let mut s = vec![Ship::new(10, 1), Ship::new(11, 2), Ship::new(12, 3)];
    s[1].parent = Some(0);
    s[1].turret = true;
    let peers: Vec<_> = (0..3)
        .map(|i| Peer {
            id: i as u32 + 1,
            ship: i,
            sector: 0,
            admin: false,
        })
        .collect();
    let mut flight = FlightSession::with_capacity(3);
    let mut gunner = Actor::new(2, 11, Some(2));
    gunner.turret_relay = Some(TurretRelay {
        time: 1_000_000,
        controls: Controls::default(),
        orientation: Orientation([[1., 0., 0.], [0., 1., 0.], [0., 0., 1.]]),
    });
    flight.register(gunner);
    let mut p = PoseProjector::new(Config::default(), 3, 3).unwrap();
    PoseProjector::take_relays(&mut s, &peers, &mut flight);
    assert!(flight.actor(2).unwrap().turret_relay.is_none());
    tick(&mut p, &s, &peers, &pubs, 0);
    for (peer, key, bytes) in frames.lock().unwrap().iter() {
        if *key != RANKED_KEY {
            continue;
        }
        let packet = Frame::unpack(bytes).unwrap();
        let message = packet.messages().next().unwrap();
        let heavy = HeavyShipsUpdate::decode(message).unwrap();
        assert_eq!(heavy.turrets().count(), usize::from(*peer != 2));
    }
    frames.lock().unwrap().clear();
    PoseProjector::take_relays(&mut s, &peers, &mut flight);
    tick(&mut p, &s, &peers, &pubs, 1);
    for (_, key, bytes) in frames.lock().unwrap().iter() {
        if *key != RANKED_KEY {
            continue;
        }
        let packet = Frame::unpack(bytes).unwrap();
        let message = packet.messages().next().unwrap();
        assert_eq!(
            HeavyShipsUpdate::decode(message).unwrap().turrets().count(),
            0
        );
    }
    pubs.shutdown();
}
#[test]
fn recycled_ship_identity_resets_age_and_peer_identity_resets_owner_latch() {
    let (pubs, frames) = capture();
    let mut s = vec![Ship::new(10, 1), Ship::new(11, 2)];
    let peers = [Peer {
        id: 42,
        ship: 0,
        sector: 0,
        admin: false,
    }];
    let mut p = PoseProjector::new(Config::default(), 2, 1).unwrap();
    tick(&mut p, &s, &peers, &pubs, 0);
    s[1] = Ship::new(11, 99);
    tick(&mut p, &s, &peers, &pubs, 100);
    assert_eq!(p.stamps(42).unwrap()[1].identity, 99);
    assert_eq!(p.stamps(42).unwrap()[1].last_pose, 5.);
    p.retire_peer(42);
    assert!(!p.own_latch(42));
    frames.lock().unwrap().clear();
    tick(&mut p, &s, &peers, &pubs, 101);
    assert!(frames.lock().unwrap().iter().any(|f| f.1 == OWN_KEY));
    pubs.shutdown();
}

#[test]
fn retiring_a_peer_also_retires_that_subjects_mate_position_latches() {
    let (pubs, frames) = capture();
    let ships = [Ship::new(10, 1), Ship::new(11, 2)];
    let peers = [
        Peer {
            id: 42,
            ship: 0,
            sector: 0,
            admin: false,
        },
        Peer {
            id: 43,
            ship: 1,
            sector: 0,
            admin: false,
        },
    ];
    let mut p = PoseProjector::new(
        Config {
            native: false,
            ..Config::default()
        },
        2,
        2,
    )
    .unwrap();
    tick(&mut p, &ships, &peers, &pubs, 0);
    assert!(p.mate_latch(43, 0));
    p.retire_peer(42);
    assert!(!p.mate_latch(43, 0));
    frames.lock().unwrap().clear();
    tick(&mut p, &ships, &peers[1..], &pubs, 1);
    assert!(frames.lock().unwrap().iter().all(|f| f.1 != MATES_KEY));
    pubs.shutdown();
}

#[test]
fn conservative_population_reservation_does_not_exceed_the_publishers_largest_bucket() {
    let (pubs, frames) = capture();
    let ships: Vec<_> = (0..3500).map(|i| Ship::new(i, i as u64 + 1)).collect();
    let peers = [Peer {
        id: 42,
        ship: 0,
        sector: 0,
        admin: false,
    }];
    let mut p = PoseProjector::new(
        Config {
            min_hz: 0.,
            ..Config::default()
        },
        ships.len(),
        1,
    )
    .unwrap();
    tick(&mut p, &ships, &peers, &pubs, 0);
    let data = frames.lock().unwrap();
    let packet = &data.iter().find(|f| f.1 == RANKED_KEY).unwrap().2;
    assert!(Frame::unpack(packet).is_ok());
    drop(data);
    pubs.shutdown();
}

#[test]
fn zero_identity_and_full_width_connection_ids_keep_real_mate_and_age_latches() {
    let (pubs, _frames) = capture();
    let ships = [Ship::new(10, 0), Ship::new(11, 1)];
    let peers = [
        Peer {
            id: 0,
            ship: 0,
            sector: 0,
            admin: false,
        },
        Peer {
            id: u32::MAX,
            ship: 1,
            sector: 0,
            admin: false,
        },
    ];
    let mut p = PoseProjector::new(
        Config {
            native: false,
            sample_ages: true,
            ..Config::default()
        },
        2,
        2,
    )
    .unwrap();
    tick(&mut p, &ships, &peers, &pubs, 180);
    assert!(p.own_latch(0));
    assert!(p.mate_latch(u32::MAX, 0));
    let stamp = p.stamps(u32::MAX).unwrap()[0];
    assert_eq!((stamp.id, stamp.identity, stamp.last_pose), (10, 0, 9.));
    assert_eq!(p.ages(u32::MAX).unwrap().band(0).max, 0.);
    let windows = p.take_age_windows(u32::MAX).unwrap();
    assert_eq!(windows.0.band(0).count, 1);
    assert_eq!(p.ages(u32::MAX).unwrap().band(0).count, 0);
    assert!(p.stamps(u32::MAX).unwrap()[0].has_pose);
    p.retire_peer(0);
    assert!(!p.mate_latch(u32::MAX, 0));
    pubs.shutdown();
}

#[test]
fn native_pre_and_post_mission_phases_retain_each_others_owner_latches() {
    let (pubs, frames) = capture();
    let mut ships = [Ship::new(10, 1), Ship::new(11, 2)];
    ships[1].mission = 1;
    let peers = [
        Peer {
            id: 42,
            ship: 0,
            sector: 0,
            admin: false,
        },
        Peer {
            id: 43,
            ship: 1,
            sector: 0,
            admin: false,
        },
    ];
    let mut p = PoseProjector::new(Config::default(), 2, 2).unwrap();
    p.prepare(&ships, &peers).unwrap();
    for (tick, peer) in [(0, peers[0]), (0, peers[1]), (1, peers[0]), (1, peers[1])] {
        let mut builder = pubs.begin(tick as i64).unwrap();
        p.project_phase(
            &ships,
            &[peer],
            tick,
            tick as f64 / 20.,
            1000.,
            &mut builder,
        )
        .unwrap();
        builder.complete();
        pubs.flush();
        if peer.id == 43 {
            assert!(p.own_latch(42));
            assert!(p.own_latch(43));
        }
    }
    let data = frames.lock().unwrap();
    assert_eq!(data.iter().filter(|f| f.1 == OWN_KEY).count(), 2);
    drop(data);
    pubs.shutdown();
}
