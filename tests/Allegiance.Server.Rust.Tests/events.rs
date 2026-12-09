use allegiance_server::broadcast::events::*;
use allegiance_server::wire::{
    extensions::{CollisionEvent, GunfireBatch},
    frame,
};
#[derive(Default)]
struct Capture(Vec<(u32, i32, bool, Vec<u8>)>);
impl Offers for Capture {
    fn offer(&mut self, p: u32, b: &[u8], k: i32, g: bool) {
        self.0.push((p, k, g, b.to_vec()));
    }
}
fn id(frame: &(u32, i32, bool, Vec<u8>)) -> u16 {
    u16::from_le_bytes([frame.3[2], frame.3[3]])
}
fn world() -> World {
    let mut a = Ship::new(1, 1);
    a.view.pose.ammo = 1.;
    let mut b = Ship::new(2, 2);
    b.view.side = Some(1);
    World {
        ships: vec![a, b],
        peers: vec![
            Peer {
                id: 1,
                ship: 0,
                sector: 0,
                roster_sector: 0,
                admin: false,
            },
            Peer {
                id: 2,
                ship: 1,
                sector: 0,
                roster_sector: 0,
                admin: false,
            },
        ],
        missions: vec![0],
        sectors: vec![(0, 0)],
        ..World::default()
    }
}
fn shot() -> Shot {
    Shot {
        source: Source::Ship(0),
        mission: 0,
        sector: 0,
        type_id: 3,
        position: [0.; 3],
        forward: [0., 0., 1.],
        velocity: [0., 0., 100.],
        lifespan: 2.,
        type_lifespan: 2.,
    }
}
#[test]
fn cull_precedes_all_identity_status_and_pose_hydration() {
    let mut w = world();
    w.ships[1].view.pose.position = [30000., 0., 0.];
    let mut e = Events::new(Config {
        batch: true,
        cull: true,
    });
    let mut out = Capture::default();
    e.begin(&w, 1);
    e.shot(&w, shot(), 0., &mut out);
    e.complete_gunfire(&mut out);
    assert_eq!(
        out.0
            .iter()
            .filter(|f| f.0 == 1)
            .map(id)
            .collect::<Vec<_>>(),
        [26, 90, 78, 221]
    );
    assert!(out.0.iter().all(|f| f.0 != 2));
    assert_eq!(e.counters.culled, 1);
}
#[test]
fn draw_range_inclusive_edge_and_initial_not_remaining_lifespan() {
    let mut s = shot();
    s.type_lifespan = 0.;
    assert!(Events::draw_range_keeps([5900., 0., 0.], 1., &s));
    assert!(!Events::draw_range_keeps([5900.001, 0., 0.], 1., &s));
    s.type_lifespan = 2.;
    s.lifespan = 0.;
    assert!(Events::draw_range_keeps([6102., 0., 0.], 1., &s));
    assert!(!Events::draw_range_keeps([6102.001, 0., 0.], 1., &s));
}
#[test]
fn hidden_ship_never_hydrates_but_admin_and_owner_are_kept() {
    let mut w = world();
    w.ships[0].view.cloaked = true;
    w.ships[1].view.pose.position = [30000., 0., 0.];
    let mut e = Events::new(Config {
        batch: false,
        cull: true,
    });
    let mut out = Capture::default();
    e.begin(&w, 1);
    e.shot(&w, shot(), 0., &mut out);
    assert!(out.0.iter().all(|f| f.0 == 1));
    w.peers[1].admin = true;
    e.shot(&w, shot(), 0., &mut out);
    assert!(out.0.iter().any(|f| f.0 == 2 && id(f) == 12));
}
#[test]
fn refresh_boundary_is_half_second_and_recycled_id_needs_identity() {
    let mut w = world();
    let mut e = Events::new(Config {
        batch: false,
        cull: false,
    });
    let mut out = Capture::default();
    e.begin(&w, 1);
    e.shot(&w, shot(), 10., &mut out);
    out.0.clear();
    e.shot(&w, shot(), 10.499999, &mut out);
    assert_eq!(out.0.len(), 2);
    out.0.clear();
    e.shot(&w, shot(), 10.5, &mut out);
    assert_eq!(out.0.iter().map(id).collect::<Vec<_>>(), [78, 12, 78, 12]);
    w.ships[0].view.identity = 99;
    out.0.clear();
    e.shot(&w, shot(), 10.6, &mut out);
    assert_eq!(
        out.0
            .iter()
            .filter(|f| f.0 == 2)
            .map(id)
            .collect::<Vec<_>>(),
        [26, 90, 78, 12]
    );
}
#[test]
fn dead_launcher_hit_keeps_prior_pose_without_reviving_it() {
    let mut w = world();
    let mut e = Events::new(Config {
        batch: false,
        cull: false,
    });
    let mut out = Capture::default();
    e.begin(&w, 1);
    e.shot(&w, shot(), 0., &mut out);
    w.ships[0].view.pose.hull = 0.;
    w.ships[0].view.dead = true;
    out.0.clear();
    let h = Hit {
        source: Source::Ship(0),
        mission: 0,
        target: 2,
        sector: 0,
        source_id: 1,
        shield: false,
        radius: 10.,
        position: [0.; 3],
        normal: [0., 0., 1.],
    };
    e.hit(&w, h, 1., &mut out);
    assert_eq!(out.0.iter().map(id).collect::<Vec<_>>(), [213, 213]);
    e.prune(&w);
    out.0.clear();
    e.hit(&w, h, 2., &mut out);
    assert!(out.0.is_empty());
}
#[test]
fn batches_flush_before_mixed_lifecycle_packet_and_at_tick_end() {
    let w = world();
    let mut e = Events::new(Config::default());
    let mut out = Capture::default();
    e.begin(&w, 5);
    e.shot(&w, shot(), 0., &mut out);
    out.0.clear();
    let message = [12, 0, 20, 0, 1, 0, 0, 0, 0, 0, 0, 0];
    let mut packet = [0; 16];
    frame::pack_into(&[&message], &mut packet).unwrap();
    e.send(1, &packet, 0, true, &mut out);
    e.shot(&w, shot(), 0.1, &mut out);
    e.complete_gunfire(&mut out);
    assert_eq!(
        out.0
            .iter()
            .filter(|f| f.0 == 1)
            .map(id)
            .collect::<Vec<_>>(),
        [221, 20, 221]
    );
    assert!(out.0.iter().all(|f| f.1 == 0 && f.2));
}
#[test]
fn all_boundary_ids_and_invalid_packet_walk() {
    for id in [7u16, 37, 38, 95, 124, 125, 126, 105, 20, 77, 166, 183, 61] {
        let mut p = [0; 8];
        p[..2].copy_from_slice(&4u16.to_le_bytes());
        p[2..4].copy_from_slice(&id.to_le_bytes());
        assert!(Events::has_boundary(&p));
    }
    assert!(!Events::has_boundary(&[0; 12]));
    assert!(!Events::is_boundary(213));
}
#[test]
fn oversized_bursts_split_only_on_records_and_expand_in_order() {
    let w = world();
    let mut e = Events::new(Config::default());
    let mut out = Capture::default();
    e.begin(&w, 9);
    for _ in 0..2200 {
        e.shot(&w, shot(), 0., &mut out);
    }
    e.complete_gunfire(&mut out);
    for peer in [1, 2] {
        let frames: Vec<_> = out
            .0
            .iter()
            .filter(|f| f.0 == peer && id(f) == 221)
            .collect();
        assert_eq!(frames.len(), 2);
        let count: usize = frames
            .iter()
            .map(|f| {
                GunfireBatch::decode(&f.3[..f.3.len() - 4])
                    .unwrap()
                    .records()
                    .count()
            })
            .sum();
        assert_eq!(count, 2200);
    }
}
#[test]
fn periodic_cadence_dirty_side_and_owner_feedback_are_independent() {
    let mut w = world();
    w.stations.push(Station {
        id: 30,
        mission: 0,
        sector: 0,
        side: 0,
        seen: 3,
        hull: 0.5,
        shield: 0.25,
        dead: false,
    });
    let mut e = Events::new(Config::default());
    let mut out = Capture::default();
    e.begin(&w, 1);
    e.stations(&w, &mut out, |_, _, _, _| {});
    assert!(out.0.is_empty());
    e.dirty_side(1);
    e.stations(&w, &mut out, |_, peers, _, _| assert_eq!(peers, [2]));
    assert_eq!(out.0[0].0, 2);
    assert_eq!(out.0[0].1, 3);
    e.probes(&w, &mut out);
    out.0.clear();
    e.stations(&w, &mut out, |_, _, _, _| {});
    assert!(out.0.is_empty());
    e.mining(&w, &mut out);
    e.cloak(&w, &mut out);
    e.track(&w, &mut out);
    assert_eq!(
        out.0.iter().map(id).collect::<Vec<_>>(),
        [206, 206, 220, 220, 208, 208]
    );
}
#[test]
fn carrier_cloak_and_track_follow_parent_not_child() {
    let mut w = world();
    w.ships[1].view.parent = Some(0);
    w.ships[0].cloaking = 0.2;
    w.missiles.push(Missile {
        identity: 77,
        id: 7,
        mission: 0,
        sector: 0,
        launcher: Some(0),
        target: Some(0),
        target_type: 0,
        target_id: 1,
        type_id: 3,
        lock: 0.5,
        dud: false,
        position: [0.; 3],
        forward: [0., 0., 1.],
        velocity: [0.; 3],
        explosion_scale: 2.,
    });
    let mut e = Events::new(Config::default());
    let mut out = Capture::default();
    e.cloak(&w, &mut out);
    e.track(&w, &mut out);
    assert_eq!(out.0[0].3, out.0[1].3);
    assert_eq!(out.0[2].3[4..6], [1, 120]);
    assert_eq!(out.0[3].3[4..6], [1, 120]);
}
#[test]
fn collision_groups_include_remote_cross_side_members_in_first_encounter_order() {
    let mut w = world();
    let mut remote = Ship::new(3, 3);
    remote.view.side = Some(1);
    remote.view.sector = 1;
    w.ships.push(remote);
    w.peers.push(Peer {
        id: 3,
        ship: 2,
        sector: 1,
        roster_sector: 1,
        admin: false,
    });
    let mut e = Events::new(Config::default());
    let mut out = Capture::default();
    e.collision(
        &w,
        0,
        None,
        CollisionEvent {
            party1_id: 1,
            party2_id: -1,
            cluster_id: 0,
            jiggle1: 0.2,
            jiggle2: 0.4,
            position: [0.; 3],
        },
        |_, _| false,
        &mut out,
    );
    assert_eq!(out.0.iter().map(|f| f.0).collect::<Vec<_>>(), [1, 2, 3]);
    w.peers.remove(1);
    out.0.clear();
    e.collision(
        &w,
        0,
        None,
        CollisionEvent {
            party1_id: 1,
            party2_id: -1,
            cluster_id: 0,
            jiggle1: 0.2,
            jiggle2: 0.4,
            position: [0.; 3],
        },
        |_, _| false,
        &mut out,
    );
    assert_eq!(out.0.iter().map(|f| f.0).collect::<Vec<_>>(), [1]);
}
#[test]
fn native_schedule_snapshots_started_membership_and_seals_before_feedback() {
    for native in [false, true] {
        let mut s = Schedule::default();
        s.native = native;
        let mut before = Vec::new();
        s.before(&[(10, true), (11, false)], |step, _, _| before.push(step));
        assert_eq!(before.is_empty(), !native);
        assert_eq!(s.includes(10, Phase::After), !native);
        assert!(s.includes(11, Phase::After));
        assert!(s.includes(12, Phase::After));
        let mut after = Vec::new();
        s.after(|step, _, _| after.push(step));
        assert_eq!(after[0], Step::SealGunfire);
        assert!(
            after.iter().position(|s| *s == Step::Mining)
                > after.iter().position(|s| *s == Step::RankedPoses)
        );
        assert_eq!(after.last(), Some(&Step::SealSnapshot));
    }
}
#[test]
fn warning_priority_and_friendly_versus_enemy_asset_classification() {
    let mut s = Ship::new(1, 1);
    for (p, friend, enemy) in [(0, 2, 32), (5, 4, 64), (6, 4, 64), (9, 2048, 1024)] {
        s.pilot_type = p;
        assert_eq!(asset_mask(&s, true), friend);
        assert_eq!(asset_mask(&s, false), enemy);
    }
    assert_eq!(warning(8 | 128 | 8192 | 16384 | 16), 15);
    assert_eq!(warning(8 | 8192 | 16384 | 16), 14);
    assert_eq!(warning(8 | 16384 | 16), 13);
    assert_eq!(warning(16 | 1), 4);
    assert_eq!(warning(0), 0);
}

#[test]
fn own_and_teammate_status_interleave_with_h62_and_change_gate() {
    let mut w = world();
    w.ships[1].view.side = Some(0);
    let mut states = ShipStates::new(true);
    let mut poses = PoseStage::new(
        allegiance_server::broadcast::pose::Config {
            native: false,
            min_hz: 0.,
            sample_ages: false,
            ..Default::default()
        },
        2,
        2,
    )
    .unwrap();
    let mut out = Capture::default();
    states.scan(&w, |_| true);
    poses.capture(&w, 10, 0.5, 1000., |_| true).unwrap();
    states.project(&w, &poses, 10, |_| true, |_| true, |_| None, &mut out);
    assert_eq!(
        out.0
            .iter()
            .filter(|f| f.0 == 1)
            .map(id)
            .collect::<Vec<_>>(),
        [78, 90, 26, 90, 78]
    );
    out.0.clear();
    states.scan(&w, |_| true);
    poses.capture(&w, 11, 0.55, 1000., |_| true).unwrap();
    states.project(&w, &poses, 11, |_| true, |_| true, |_| None, &mut out);
    assert!(out.0.is_empty());
    w.ships[1].detected = true;
    w.ships[1].detected_changed = true;
    w.ships[1].loadout_version += 1;
    states.scan(&w, |_| true);
    poses.capture(&w, 12, 0.6, 1000., |_| true).unwrap();
    states.project(&w, &poses, 12, |_| true, |_| true, |_| None, &mut out);
    assert_eq!(
        out.0
            .iter()
            .filter(|f| f.0 == 1)
            .map(id)
            .collect::<Vec<_>>(),
        [90, 26]
    );
    assert_eq!(
        out.0.iter().find(|f| f.0 == 1 && id(f) == 90).unwrap().3[16],
        131
    );
}

#[test]
fn legacy_status_refresh_and_cluster_graph_have_independent_deadlines() {
    let w = world();
    let mut states = ShipStates::new(false);
    let mut poses = PoseStage::new(
        allegiance_server::broadcast::pose::Config {
            min_hz: 0.,
            sample_ages: false,
            ..Default::default()
        },
        2,
        2,
    )
    .unwrap();
    let cluster = [4, 0, 200, 0];
    let mut out = Capture::default();
    for t in [1, 40, 41, 200, 201] {
        out.0.clear();
        states.scan(&w, |_| true);
        poses
            .capture(&w, t, t as f64 / 20., 1000., |_| true)
            .unwrap();
        states.project(
            &w,
            &poses,
            t,
            |_| true,
            |_| true,
            |_| Some(&cluster),
            &mut out,
        );
        let ids: Vec<_> = out.0.iter().filter(|f| f.0 == 1).map(id).collect();
        assert_eq!(ids.contains(&90), matches!(t, 1 | 41 | 200));
        assert_eq!(ids.contains(&200), matches!(t, 1 | 201));
        for frame in &out.0 {
            assert!(frame::Frame::unpack(&frame.3).is_ok());
        }
    }
}

#[test]
fn launcher_transfer_never_rehomes_rounds_or_hits_into_the_new_sector() {
    let mut w = world();
    let mut e = Events::new(Config::default());
    let mut out = Capture::default();
    e.begin(&w, 1);
    let original = shot();
    w.ships[0].view.sector = 1;
    w.peers[0].sector = 1;
    w.peers[0].roster_sector = 1;
    e.shot(&w, original, 0., &mut out);
    e.hit(
        &w,
        Hit {
            source: Source::Ship(0),
            mission: 0,
            target: 2,
            sector: 0,
            source_id: 1,
            shield: false,
            radius: 10.,
            position: [0.; 3],
            normal: [0., 0., 1.],
        },
        0.,
        &mut out,
    );
    e.complete_gunfire(&mut out);
    assert!(out.0.is_empty());
}
#[test]
fn static_debris_uses_physical_sector_while_ship_fire_uses_the_viewed_sector() {
    let mut w = world();
    w.peers[0].sector = 1;
    let mut e = Events::new(Config {
        batch: false,
        cull: false,
    });
    let mut out = Capture::default();
    e.begin(&w, 1);
    e.hit(
        &w,
        Hit {
            source: Source::Static {
                mission: 0,
                sector: 0,
            },
            mission: 0,
            target: 50,
            sector: 0,
            source_id: -1,
            shield: false,
            radius: 10.,
            position: [0.; 3],
            normal: [0., 0., 1.],
        },
        0.,
        &mut out,
    );
    assert_eq!(out.0.iter().map(|f| f.0).collect::<Vec<_>>(), [1, 2]);
    out.0.clear();
    e.shot(&w, shot(), 0., &mut out);
    assert!(out.0.iter().all(|f| f.0 == 2));
}

#[test]
fn staged_ranked_poses_keep_the_h62_publication_category() {
    use allegiance_server::broadcast::publisher::{Category, Options, Publisher};
    use std::sync::{
        Arc,
        atomic::{AtomicUsize, Ordering},
    };
    let counts = Arc::new([AtomicUsize::new(0), AtomicUsize::new(0)]);
    let sink = Arc::clone(&counts);
    let publisher = Publisher::new(
        Box::new(move |o| {
            if o.delivery.key == 2 {
                sink[0].fetch_add(1, Ordering::SeqCst);
                if o.delivery.category != Category::HeavyShipUpdates || o.delivery.guaranteed {
                    sink[1].fetch_add(1, Ordering::SeqCst);
                }
            }
            Ok(())
        }),
        Options::default(),
    );
    let w = world();
    let mut poses =
        PoseStage::new(allegiance_server::broadcast::pose::Config::default(), 2, 2).unwrap();
    poses.capture(&w, 1, 0.05, 1000., |_| true).unwrap();
    let mut out = publisher.begin(1).unwrap();
    poses.ranked(&mut out);
    out.complete();
    publisher.flush();
    assert_eq!(counts[0].load(Ordering::SeqCst), 2);
    assert_eq!(counts[1].load(Ordering::SeqCst), 0);
    publisher.shutdown();
}
