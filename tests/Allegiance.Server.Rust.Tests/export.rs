//! RS-H61 — visibility exports and refresh behaviour.
//!
//! Each test drives `broadcast::export` against a scripted world with a
//! recording sink and reads the frames back out of the offered bytes, so the
//! rules are pinned by what reaches a recipient (the C# oracle's own view).

use allegiance_server::broadcast::export::{
    Asteroid, Config, ExportSweeper, Mine, ModelRef, Offers, Peer, Probe, Ship, Station, Warp,
    World,
};
use allegiance_server::broadcast::publisher::Category;
use allegiance_server::visibility::state::SideVisibility;
use allegiance_server::wire::export::{AsteroidRecord, StationRecord, WarpRecord};

#[derive(Default)]
struct Recorder {
    frames: Vec<(u32, Vec<u8>)>,
}

impl Offers for Recorder {
    fn offer(&mut self, peer: u32, bytes: &[u8], _category: Category) {
        self.frames.push((peer, bytes.to_vec()));
    }
}

struct Observed {
    fmid: u16,
    object_type: Option<i32>,
    bytes: Vec<u8>,
}

fn observe(frame: &[u8]) -> Vec<Observed> {
    let mut out = Vec::new();
    let mut pos = 0usize;
    while pos + 4 <= frame.len() {
        let cb = u16::from_le_bytes([frame[pos], frame[pos + 1]]) as usize;
        if cb < 4 || pos + cb > frame.len() {
            break;
        }
        let message = &frame[pos..pos + cb];
        let fmid = u16::from_le_bytes([message[2], message[3]]);
        let object_type = if fmid == 26 && message.len() >= 12 {
            Some(i32::from_le_bytes([
                message[8],
                message[9],
                message[10],
                message[11],
            ]))
        } else {
            None
        };
        out.push(Observed {
            fmid,
            object_type,
            bytes: message.to_vec(),
        });
        pos += cb;
    }
    out
}

fn name13(text: &str) -> [u8; 13] {
    let mut out = [0u8; 13];
    let bytes = text.as_bytes();
    let len = bytes.len().min(12);
    out[..len].copy_from_slice(&bytes[..len]);
    out
}

fn name(text: &str) -> [u8; 25] {
    let mut out = [0u8; 25];
    let bytes = text.as_bytes();
    let len = bytes.len().min(24);
    out[..len].copy_from_slice(&bytes[..len]);
    out
}

fn ship(id: i16, side: Option<i16>, sector: usize) -> Ship {
    let mut ship = Ship::new(id, side, sector, 2000 + id);
    ship.vis = SideVisibility::new(false);
    ship
}

fn peer(conn: u32, ship: usize, side: Option<i16>, sector: usize, label: &str) -> Peer {
    Peer {
        conn,
        ship,
        sector,
        side,
        name: name(label),
    }
}

fn world(peers: Vec<Peer>, ships: Vec<Ship>) -> World {
    let mut world = World {
        sides: [0, 1, 2, 3].to_vec(),
        peers,
        ships,
        stage_started: true,
        tick: 0,
        ..World::default()
    };
    for (index, ship) in world.ships.iter().enumerate() {
        if ship.sector == 0 {
            world.models.push(ModelRef::Ship(index));
        }
    }
    world
}

fn sweeper() -> ExportSweeper {
    ExportSweeper::new(Config::default())
}

fn run_ship_tick(sweeper: &mut ExportSweeper, world: &mut World, tick: i64) -> Recorder {
    world.tick = tick;
    let mut out = Recorder::default();
    sweeper.sweep_ship_exports(world, &mut out).unwrap();
    sweeper.sweep_mine_exports(world, &mut out).unwrap();
    sweeper.sweep_discovery_exports(world, &mut out).unwrap();
    sweeper.sweep_ship_statuses(world, &mut out).unwrap();
    out
}

#[test]
fn ship_identity_is_one_shot_per_recipient_and_refreshes_on_phase() {
    // Two enemies in one sector seen by side 0's single peer.
    let mut w = world(
        vec![
            peer(1, 0, Some(0), 0, "seed-1"),
            peer(2, 2, Some(1), 0, "seed-2"),
        ],
        vec![ship(10, Some(0), 0), ship(11, Some(1), 0)],
    );
    let mut s = sweeper();
    let first = run_ship_tick(&mut s, &mut w, 1);
    let identities = first
        .frames
        .iter()
        .filter(|(_, bytes)| observe(bytes).iter().any(|m| m.object_type == Some(0)))
        .count();
    assert_eq!(
        identities, 2,
        "one identity per recipient: ship 11 to side 0, ship 10 to side 1"
    );

    // Steady tick: nothing new.
    let second = run_ship_tick(&mut s, &mut w, 2);
    assert!(second.frames.is_empty(), "no per-tick identity spam");

    // The 600-tick self-heal re-sends only the (conn + ship id) phase slot.
    // conn 1 + ship 11 = 12; conn 1 + ship 10 = 11. Ship 589 + conn 1 = 590 is
    // the slot due at tick 10 — use the exact production period instead by
    // asking for the tick where the pair is due.
    let tick = 600 - 12; // (tick + (conn 1 + ship 11)) % 600 == 0
    let refreshed = run_ship_tick(&mut s, &mut w, tick);
    let export_ships: Vec<i16> = refreshed
        .frames
        .iter()
        .flat_map(|(_, bytes)| observe(bytes))
        .filter(|m| m.object_type == Some(0))
        .map(|m| i16::from_le_bytes([m.bytes[16 + 4], m.bytes[16 + 5]]))
        .collect();
    assert_eq!(
        export_ships,
        vec![10, 11],
        "only the (conn, ship) pairs due at this tick re-send"
    );
}

#[test]
fn cloak_hidden_enemy_has_no_identity_and_losing_sight_sends_the_hidden_copy() {
    let mut w = world(
        vec![
            peer(1, 0, Some(0), 0, "seed-1"),
            peer(2, 2, Some(1), 0, "seed-2"),
        ],
        vec![ship(10, Some(0), 0), ship(11, Some(1), 0)],
    );
    w.ships[1].cloaked = true;
    let mut s = sweeper();
    run_ship_tick(&mut s, &mut w, 1);
    // Not seen: the cloak-hidden enemy gets no identity (and no status).
    let unseen = run_ship_tick(&mut s, &mut w, 2);
    assert!(unseen.frames.iter().all(|(_, bytes)| {
        observe(bytes)
            .iter()
            .all(|m| m.object_type != Some(0) || m.bytes[20] != 11)
    }));

    // Seen: identity + spotted status.
    w.ships[1].vis.set_side_visibility(0, true);
    w.ships[1].vis.set_last_spotter(0, 0, 11);
    let seen = run_ship_tick(&mut s, &mut w, 3);
    let statuses: Vec<u8> = seen
        .frames
        .iter()
        .flat_map(|(_, bytes)| observe(bytes))
        .filter(|m| m.fmid == 90)
        .map(|m| m.bytes[16])
        .collect();
    assert_eq!(statuses, vec![3], "spotted copy: flying, unknown clear");

    // Lost sight: the hidden copy, last-known fieldset, Unknown set.
    w.ships[1].vis.set_side_visibility(0, false);
    let hidden = run_ship_tick(&mut s, &mut w, 4);
    let status = hidden
        .frames
        .iter()
        .flat_map(|(_, bytes)| observe(bytes))
        .find(|m| m.fmid == 90)
        .expect("hidden edge status");
    assert_eq!(status.bytes[16], 0x43, "hidden: flying | Unknown");
    assert_eq!(i16::from_le_bytes([status.bytes[10], status.bytes[11]]), 0);
}

#[test]
fn n_side_fan_out_sends_a_mine_to_each_seeing_side_and_never_the_owner() {
    // Four sides, two peers each; the mine (owner side 2) is seen by 0 and 1.
    let mut w = world(
        vec![
            peer(1, 0, Some(0), 0, "a"),
            peer(2, 2, Some(1), 0, "b"),
            peer(3, 4, Some(2), 0, "c"),
            peer(4, 6, Some(3), 0, "d"),
            peer(5, 1, Some(0), 0, "a2"),
        ],
        vec![
            ship(10, Some(0), 0),
            ship(12, Some(0), 0),
            ship(11, Some(1), 0),
            ship(13, Some(2), 0),
            ship(14, Some(3), 0),
        ],
    );
    let mut mine = Mine {
        id: 950,
        side: Some(2),
        sector: 0,
        position: [60.0, 0.0, 0.0],
        type_id: 56,
        fraction: 1.0,
        launcher: Some(13),
        vis: SideVisibility::new(false),
    };
    mine.vis.set_side_visibility(0, true);
    mine.vis.set_side_visibility(1, true);
    w.mines.push(mine);
    w.models.push(ModelRef::Mine(0));
    let mut s = sweeper();
    let out = run_ship_tick(&mut s, &mut w, 1);
    let mine_to: Vec<u32> = out
        .frames
        .iter()
        .filter(|(_, bytes)| observe(bytes).iter().any(|m| m.object_type == Some(3)))
        .map(|(conn, _)| *conn)
        .collect();
    assert_eq!(mine_to, vec![1, 5, 2], "side 0's two peers then side 1's");

    // Steady tick: the per-(peer, mine) latch fires once only.
    let again = run_ship_tick(&mut s, &mut w, 2);
    assert!(
        again
            .frames
            .iter()
            .all(|(_, bytes)| observe(bytes).iter().all(|m| m.object_type != Some(3)))
    );
}

#[test]
fn discovery_packets_carry_their_object_spotted_and_building_effect() {
    let mut w = world(
        vec![peer(1, 0, Some(0), 0, "a"), peer(2, 1, Some(1), 0, "b")],
        vec![ship(10, Some(0), 0), ship(11, Some(1), 0)],
    );
    let mut warp = Warp {
        data: WarpRecord {
            warp_id: 700,
            destination_id: 1,
            radius: 100,
            texture_name: name13("tex"),
            icon_name: name13("ico"),
            name: name("w0"),
            position: [400.0, 0.0, 0.0],
            forward: [1.0, 0.0, 0.0],
            rotation: [0.0, 0.0, 0.0, 1.0],
            signature: 1.0,
            cluster_id: 0,
        },
        vis: SideVisibility::new(false),
    };
    warp.vis.set_side_visibility(1, true);
    warp.vis.set_last_spotter(1, 0, 11);
    w.warps.push(warp);

    let mut rock = Asteroid {
        data: AsteroidRecord {
            signature: 1.0,
            position: [20.0, 0.0, 0.0],
            up: [0.0, 1.0, 0.0],
            forward: [1.0, 0.0, 0.0],
            rotation: [0.0, 0.0, 0.0, 1.0],
            ore: 100.0,
            ore_max: 100.0,
            aabm_capabilities: 0x0A,
            asteroid_id: 600,
            hit_points: 100.0,
            radius: 10,
            model_name: name13("mdl"),
            texture_name: name13("tex"),
            icon_name: name13("ico"),
            cluster_id: 0,
            name: name("rock-a"),
            fraction: 255,
        },
        vis: SideVisibility::new(false),
        building_effect: Some(allegiance_server::broadcast::export::BuildingEffectView {
            time_start_ms: 1_002_000,
            radius_asteroid: 10.0,
            radius_station: 30.0,
            position_start: [0.0, 0.0, 0.0],
            position_stop: [20.0, 0.0, 0.0],
            cluster_id: 0,
            asteroid_id: 600,
            color: [0.19, 0.11, 0.57, 1.0],
        }),
    };
    rock.vis.set_side_visibility(1, true);
    rock.vis.set_last_spotter(1, 5, 600);
    w.asteroids.push(rock);

    let mut probe = Probe {
        id: 800,
        side: Some(0),
        sector: 0,
        position: [50.0, 0.0, 0.0],
        type_id: 55,
        launcher: Some(11),
        target: Some((0, 10)),
        vis: SideVisibility::new(false),
    };
    probe.vis.set_side_visibility(1, true);
    w.probes.push(probe);
    w.models.push(ModelRef::Probe(0));

    let mut s = sweeper();
    let out = run_ship_tick(&mut s, &mut w, 2);
    let peer2: Vec<Observed> = out
        .frames
        .iter()
        .filter(|(conn, _)| *conn == 2)
        .flat_map(|(_, bytes)| observe(bytes))
        .collect();
    // The ship identity runs first (the ship sweep), then the discovery sweep:
    // warp + its OBJECT_SPOTTED, probe, asteroid, building effect.
    let kinds: Vec<Option<i32>> = peer2.iter().map(|m| m.object_type).collect();
    assert_eq!(
        kinds,
        vec![Some(0), Some(7), None, Some(5), Some(11), None, Some(4)],
        "identity, warp, OBJECT_SPOTTED, asteroid, building effect, its OBJECT_SPOTTED, probe"
    );
    assert_eq!(peer2[1].fmid, 26);
    assert_eq!(
        peer2[2].fmid, 6,
        "the aleph carries OBJECT_SPOTTED right after it"
    );
    // The spotted message carries the side's last spotter.
    assert_eq!(
        i16::from_le_bytes([peer2[2].bytes[8], peer2[2].bytes[9]]),
        0
    );
    assert_eq!(
        i16::from_le_bytes([peer2[2].bytes[10], peer2[2].bytes[11]]),
        11
    );
    // The probe export carries its persisted target.
    let probe_message = &peer2[6].bytes;
    assert_eq!(
        i16::from_le_bytes([probe_message[40], probe_message[41]]),
        0
    );
    assert_eq!(
        i16::from_le_bytes([probe_message[42], probe_message[43]]),
        10
    );
}

#[test]
fn station_identity_carries_the_stale_rock_retirement_once() {
    let mut w = world(
        vec![peer(1, 0, Some(0), 0, "a"), peer(2, 1, Some(1), 0, "b")],
        vec![ship(10, Some(0), 0), ship(11, Some(1), 0)],
    );
    let mut station = Station {
        data: StationRecord {
            position: [10.0, 0.0, 0.0],
            up: [0.0, 1.0, 0.0],
            forward: [1.0, 0.0, 0.0],
            rotation: [0.0, 0.0, 0.0, 1.0],
            cluster_id: 0,
            side_id: 0,
            station_id: 500,
            station_type_id: 77,
            bp_hull: 2,
            bp_shield: 3,
            name: name("st0"),
        },
        vis: SideVisibility::new(false),
        stale_rock_sides: vec![1],
        consumed_asteroid: Some(600),
    };
    station.vis.set_side_visibility(1, true);
    station.vis.set_last_spotter(1, 1, 500);
    w.stations.push(station);
    let mut s = sweeper();
    let mut out = Recorder::default();
    s.sweep_station_identities(&mut w, 1, &[2], &[0], &mut out)
        .unwrap();
    let fmids: Vec<u16> = observe(&out.frames[0].1).iter().map(|m| m.fmid).collect();
    assert_eq!(
        fmids,
        vec![86, 26, 6],
        "ASTEROID_DESTROYED, EXPORT, OBJECT_SPOTTED"
    );
    assert!(
        w.stations[0].stale_rock_sides.is_empty(),
        "retirement cleared"
    );
    // A later call sends nothing for that peer.
    let mut again = Recorder::default();
    s.sweep_station_identities(&mut w, 1, &[2], &[0], &mut again)
        .unwrap();
    assert!(again.frames.is_empty());
}

#[test]
fn join_dump_strips_the_unseen_enemy_and_announces_playerinfo() {
    let mut w = world(
        vec![
            peer(1, 0, Some(0), 0, "seed-1"),
            peer(2, 1, Some(0), 0, "seed-2"),
            peer(3, 3, Some(1), 0, "seed-3"),
            peer(4, 2, Some(0), 0, "seed-4"),
        ],
        vec![
            ship(10, Some(0), 0),
            ship(12, Some(0), 0),
            ship(13, Some(0), 0),
            ship(11, Some(1), 0),
        ],
    );
    w.ships[3].cloaked = true;
    w.tick = 2;
    let mut s = sweeper();
    let mut out = Recorder::default();
    s.announce_player_to_mission(&w, 2, 0, Default::default(), &mut out)
        .unwrap();
    let dumped = s.send_status_dump_to_joiner(&w, 4, 2, &mut out).unwrap();
    // Own side only: ships 10 and 12 (13 is the joiner). The cloak-hidden enemy
    // 11 must not appear anywhere.
    assert_eq!(dumped, 2, "own-side dump only");
    let statuses: Vec<i16> = out
        .frames
        .iter()
        .flat_map(|(_, bytes)| observe(bytes))
        .filter(|m| m.fmid == 90)
        .map(|m| i16::from_le_bytes([m.bytes[4], m.bytes[5]]))
        .collect();
    assert_eq!(statuses, vec![10, 12]);
    assert!(!statuses.contains(&11), "no field of an unseen enemy leaks");

    let player_infos = out
        .frames
        .iter()
        .flat_map(|(_, bytes)| observe(bytes))
        .filter(|m| m.fmid == 10)
        .count();
    assert_eq!(
        player_infos, 3,
        "PLAYERINFO to every other seated peer, once"
    );
}

#[test]
fn fresh_ship_reusing_an_id_is_re_exported_and_its_hidden_edge_fires() {
    let mut w = world(
        vec![
            peer(1, 0, Some(0), 0, "seed-1"),
            peer(2, 1, Some(1), 0, "seed-2"),
        ],
        vec![ship(10, Some(0), 0), ship(11, Some(1), 0)],
    );
    w.ships[1].vis.set_side_visibility(0, true);
    let mut s = sweeper();
    run_ship_tick(&mut s, &mut w, 1);
    assert_eq!(
        s.export_cache_len(),
        2,
        "both ships' identity packets are cached"
    );

    // Destroy: the identity latch and cache entry expire.
    w.ships[1].alive = false;
    w.models[1] = ModelRef::Dead;
    s.on_ship_removed(11);
    run_ship_tick(&mut s, &mut w, 2);
    assert_eq!(
        s.export_cache_len(),
        1,
        "the destroyed ship's stale export packet is pruned"
    );

    // A new ship reuses id 11; the fresh id's latches are dropped and its
    // visibility state is unseen, so the side gets the identity again and the
    // hidden edge (C# keeps the seen flag — parity).
    let mut fresh = ship(11, Some(1), 0);
    fresh.hull_id = 2999;
    let index = w.ships.len();
    w.ships.push(fresh);
    w.models.push(ModelRef::Ship(index));
    s.on_fresh_ship(11);
    let out = run_ship_tick(&mut s, &mut w, 3);
    let frames: Vec<Observed> = out
        .frames
        .iter()
        .flat_map(|(_, bytes)| observe(bytes))
        .collect();
    let identity = frames
        .iter()
        .find(|m| m.object_type == Some(0) && i16::from_le_bytes([m.bytes[20], m.bytes[21]]) == 11)
        .expect("fresh identity");
    assert_eq!(
        i16::from_le_bytes([identity.bytes[18], identity.bytes[19]]),
        2999,
        "the new hull, not the old holder's"
    );
    assert!(
        frames
            .iter()
            .any(|m| m.fmid == 90 && m.bytes[16] & 0x40 != 0),
        "hidden copy for the fresh unseen ship"
    );
}

#[test]
fn peer_removal_frees_only_that_recipient_and_a_rejoined_peer_is_caught_up() {
    let mut w = world(
        vec![peer(1, 0, Some(0), 0, "a"), peer(2, 2, Some(1), 0, "b")],
        vec![ship(10, Some(0), 0), ship(11, Some(1), 0)],
    );
    w.ships[1].vis.set_side_visibility(0, true);
    let mut s = sweeper();
    run_ship_tick(&mut s, &mut w, 1);
    assert_eq!(s.identity_latch_len(), 2);
    s.on_peer_removed(1);
    assert_eq!(
        s.identity_latch_len(),
        1,
        "only the recipient's latch is freed"
    );
    // Peer 1 reconnects on the same side: the identity is re-sent once.
    let out = run_ship_tick(&mut s, &mut w, 2);
    let ships: Vec<u32> = out
        .frames
        .iter()
        .filter(|(_, bytes)| observe(bytes).iter().any(|m| m.object_type == Some(0)))
        .map(|(conn, _)| *conn)
        .collect();
    assert_eq!(ships, vec![1]);
}

#[test]
fn status_catch_up_reaches_a_peer_that_joined_behind_the_side_copy() {
    let mut w = world(
        vec![peer(1, 0, Some(0), 0, "a"), peer(2, 2, Some(1), 0, "b")],
        vec![ship(10, Some(0), 0), ship(11, Some(1), 0)],
    );
    w.ships[1].vis.set_side_visibility(0, true);
    let mut s = sweeper();
    run_ship_tick(&mut s, &mut w, 1); // edge fires to peer 1

    // A peer joins side 0 mid-run without any dump (latch absent).
    w.peers.push(peer(3, 2, Some(0), 0, "late"));
    let mut found = None;
    for tick in 2..=200 {
        let out = run_ship_tick(&mut s, &mut w, tick);
        let catch_up: Vec<u32> = out
            .frames
            .iter()
            .filter(|(conn, bytes)| *conn == 3 && observe(bytes).iter().any(|m| m.fmid == 90))
            .map(|(conn, _)| *conn)
            .collect();
        if !catch_up.is_empty() {
            found = Some(tick);
            break;
        }
    }
    // The audience change (a new peer on the side) re-enters the full loop, and
    // the per-recipient latch repairs exactly the peer behind the side's copy.
    assert_eq!(found, Some(2), "the catch-up fires on the audience change");
}

#[test]
fn gate_off_is_the_pre_p991_path_and_emits_no_cross_side_status() {
    let mut w = world(
        vec![peer(1, 0, Some(0), 0, "a"), peer(2, 2, Some(1), 0, "b")],
        vec![ship(10, Some(0), 0), ship(11, Some(1), 0)],
    );
    w.ships[1].vis.set_side_visibility(0, true);
    let mut s = ExportSweeper::new(Config {
        status_change_gate: false,
        ..Config::default()
    });
    let out = run_ship_tick(&mut s, &mut w, 1);
    assert!(
        out.frames
            .iter()
            .all(|(_, bytes)| observe(bytes).iter().all(|m| m.fmid != 90))
    );
}
