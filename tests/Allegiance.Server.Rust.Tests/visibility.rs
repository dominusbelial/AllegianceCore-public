//! RS-H50 visibility rules: own-side, scanner range + signature + occlusion,
//! the predictable latch, the allied legs, the spotter record, the aleph-pair
//! reveal, the P324 cadence and the P1103 discovery-latch membership replay.
//! The bit-exact C#/Rust differential lives in tools/rs-visibility-oracle/check.py.
use allegiance_server::sim::motion::Vector;
use allegiance_server::visibility::{
    latch::DiscoveryLatch,
    math::{SightBody, detection_radius, in_detect_range, in_scanner_range, line_of_sight_exist},
    state::{NA_SPOTTER, SideVisibility},
    sweep::{Participant, Resolution, SideInfo, Sweep},
};
use std::collections::HashSet;

const SIDE0: i16 = 0;
const SIDE1: i16 = 1;
const SIDE2: i16 = 2;

fn sides(ids: &[i16]) -> Vec<SideInfo> {
    ids.iter()
        .map(|&id| SideInfo {
            id,
            ally_group: None,
            signature_resistance: 1.0,
        })
        .collect()
}

#[allow(clippy::too_many_arguments)]
fn participant(
    body: usize,
    side: Option<i16>,
    p: (f32, f32, f32),
    radius: f32,
    range: f32,
    signature: f32,
    ot: i16,
    oid: i16,
    is_scanner: bool,
) -> Participant {
    Participant {
        body,
        side,
        position: Vector([p.0, p.1, p.2]),
        radius,
        scanner_range: range,
        signature,
        ot,
        oid,
        is_scanner,
        carries_flag: false,
    }
}

fn body(_index: usize, predictable: bool) -> SideVisibility {
    SideVisibility::new(predictable)
}

#[test]
fn same_side_is_visible_without_a_scan() {
    // FedSrv.CPP:10890-10892 — own side always visible, no range involved.
    let part = [
        participant(
            0,
            Some(SIDE0),
            (0.0, 0.0, 0.0),
            150.0,
            3600.0,
            1.5,
            0,
            101,
            true,
        ),
        participant(
            1,
            Some(SIDE0),
            (50_000.0, 0.0, 0.0),
            150.0,
            3600.0,
            1.5,
            0,
            102,
            true,
        ),
    ];
    let mut states = [body(0, false), body(1, false)];
    Resolution::new().resolve(
        0,
        &part,
        &sides(&[SIDE0, SIDE1]),
        &[],
        false,
        &[],
        &mut states,
        &[],
        &[],
    );
    assert!(states[0].seen_by_side(SIDE0) && states[1].seen_by_side(SIDE0));
    assert!(!states[0].seen_by_side(SIDE1) && !states[1].seen_by_side(SIDE1));
}

#[test]
fn enemy_in_range_is_seen_and_leaves_when_out_of_range() {
    let mut parts = [
        participant(
            0,
            Some(SIDE0),
            (0.0, 0.0, 0.0),
            150.0,
            3600.0,
            1.5,
            0,
            201,
            true,
        ),
        participant(
            1,
            Some(SIDE1),
            (300.0, 0.0, 0.0),
            2.0,
            3600.0,
            0.5,
            0,
            202,
            true,
        ),
    ];
    let mut states = [body(0, false), body(1, false)];
    let mut r = Resolution::new();
    let s = sides(&[SIDE0, SIDE1]);
    r.resolve(0, &parts, &s, &[], false, &[], &mut states, &[], &[]);
    // faohshcar 150 + dreghpod 2 + 3600*0.5 = 1952 > 300.
    assert!(states[1].seen_by_side(SIDE0));
    assert!(states[1].get_current_eye(SIDE0));
    assert_eq!(states[1].last_spotter_for(SIDE0), (0, 201));
    assert!(states[1].seen_by_side(SIDE1), "own side");
    parts[1].position = Vector([50_000.0, 0.0, 0.0]);
    r.resolve(0, &parts, &s, &[], false, &[], &mut states, &[], &[]);
    assert!(
        !states[1].seen_by_side(SIDE0),
        "a ship flag clears (FedSrv.CPP:11126-11129)"
    );
    assert_eq!(states[1].last_spotter_for(SIDE0), NA_SPOTTER);
}

#[test]
fn cloak_shrinks_the_signature_and_hides_at_the_edge() {
    // Detection radius without cloak: 150 + 2 + 3600*0.5 = 1952.
    assert!((detection_radius(150.0, 3600.0, 2.0, 0.5) - 1952.0).abs() < 1e-3);
    // A cloaked ship keeps base 0.5 * Cloaking 0.01 = 0.005 -> radius 150+2+18 = 170.
    let scanner = SightBody::new(Vector([0.0; 3]), 150.0);
    let target = SightBody::new(Vector([300.0, 0.0, 0.0]), 2.0);
    assert!(in_detect_range(scanner, 3600.0, target, 0.5));
    assert!(!in_detect_range(scanner, 3600.0, target, 0.5 * 0.01));

    let parts = [
        participant(
            0,
            Some(SIDE0),
            (0.0, 0.0, 0.0),
            150.0,
            3600.0,
            1.5,
            0,
            301,
            true,
        ),
        participant(
            1,
            Some(SIDE1),
            (300.0, 0.0, 0.0),
            2.0,
            3600.0,
            0.5 * 0.01,
            0,
            302,
            true,
        ),
    ];
    let mut states = [body(0, false), body(1, false)];
    Resolution::new().resolve(
        0,
        &parts,
        &sides(&[SIDE0, SIDE1]),
        &[],
        false,
        &[],
        &mut states,
        &[],
        &[],
    );
    assert!(
        !states[1].seen_by_side(SIDE0),
        "cloaked ship at the edge is unseen"
    );
    // The same object without the cloak factor is seen.
    let mut open = [body(0, false), body(1, false)];
    let parts2 = [
        participant(
            0,
            Some(SIDE0),
            (0.0, 0.0, 0.0),
            150.0,
            3600.0,
            1.5,
            0,
            301,
            true,
        ),
        participant(
            1,
            Some(SIDE1),
            (300.0, 0.0, 0.0),
            2.0,
            3600.0,
            0.5,
            0,
            302,
            true,
        ),
    ];
    Resolution::new().resolve(
        0,
        &parts2,
        &sides(&[SIDE0, SIDE1]),
        &[],
        false,
        &[],
        &mut open,
        &[],
        &[],
    );
    assert!(open[1].seen_by_side(SIDE0));
}

#[test]
fn asteroid_occludes_and_reveals_when_removed() {
    // Igc/common.cpp:2324-2398 — a nearer rock covering the target blocks LOS.
    let eye = Vector([0.0; 3]);
    let target = SightBody::new(Vector([1000.0, 0.0, 0.0]), 2.0);
    let rock = SightBody::new(Vector([500.0, 0.0, 0.0]), 60.0);
    assert!(!line_of_sight_exist(eye, target, &[rock]));
    assert!(line_of_sight_exist(eye, target, &[]));
    // A rock off the ray does not occlude.
    let aside = SightBody::new(Vector([500.0, 800.0, 0.0]), 60.0);
    assert!(line_of_sight_exist(eye, target, &[aside]));

    let mut parts = [
        participant(
            0,
            Some(SIDE0),
            (0.0, 0.0, 0.0),
            150.0,
            3600.0,
            1.5,
            0,
            401,
            true,
        ),
        participant(
            1,
            Some(SIDE1),
            (1000.0, 0.0, 0.0),
            2.0,
            3600.0,
            0.5,
            0,
            402,
            true,
        ),
    ];
    let mut states = [body(0, false), body(1, false)];
    let s = sides(&[SIDE0, SIDE1]);
    let mut r = Resolution::new();
    r.resolve(0, &parts, &s, &[], false, &[rock], &mut states, &[], &[]);
    assert!(!states[1].seen_by_side(SIDE0), "occluded");
    parts[0].position = Vector([0.0, 100.0, 0.0]);
    r.resolve(0, &parts, &s, &[], false, &[rock], &mut states, &[], &[]);
    assert!(states[1].seen_by_side(SIDE0), "a clear ray reveals");
    assert!(in_scanner_range(
        SightBody::new(Vector([0.0; 3]), 150.0),
        3600.0,
        Some(0),
        target,
        0.5,
        Some(0),
        &[],
        false
    ));
}

#[test]
fn predictable_objects_latch_but_the_eye_decays() {
    // FedSrv.CPP:11124-11126 — static objects stay known; only the eye drops.
    let mut parts = [
        participant(
            0,
            Some(SIDE0),
            (0.0, 0.0, 0.0),
            150.0,
            3600.0,
            1.5,
            0,
            501,
            true,
        ),
        participant(1, None, (300.0, 0.0, 0.0), 50.0, 0.0, 1.0, 0, 502, false),
    ];
    let mut states = [body(0, false), body(1, true)];
    let s = sides(&[SIDE0, SIDE1]);
    let mut r = Resolution::new();
    r.resolve(0, &parts, &s, &[], false, &[], &mut states, &[], &[]);
    assert!(states[1].seen_by_side(SIDE0));
    parts[0].position = Vector([50_000.0, 0.0, 0.0]);
    r.resolve(0, &parts, &s, &[], false, &[], &mut states, &[], &[]);
    assert!(
        states[1].seen_by_side(SIDE0),
        "predictable latch keeps it visible"
    );
    assert!(!states[1].get_current_eye(SIDE0), "the eye decays");
}

#[test]
fn a_side_losing_its_last_scanner_clears_ships_and_keeps_rocks() {
    let parts = [
        participant(
            0,
            Some(SIDE0),
            (0.0, 0.0, 0.0),
            150.0,
            3600.0,
            1.5,
            0,
            601,
            true,
        ),
        participant(
            1,
            Some(SIDE1),
            (300.0, 0.0, 0.0),
            2.0,
            3600.0,
            0.5,
            0,
            602,
            true,
        ),
        participant(2, None, (400.0, 0.0, 0.0), 50.0, 0.0, 1.0, 0, 603, false),
    ];
    let mut states = [body(0, false), body(1, false), body(2, true)];
    let s = sides(&[SIDE0, SIDE1]);
    let mut r = Resolution::new();
    r.resolve(0, &parts, &s, &[], false, &[], &mut states, &[], &[]);
    assert!(states[1].seen_by_side(SIDE0) && states[2].seen_by_side(SIDE0));
    // The sector's only side-0 scanner docks: it leaves the participant list and
    // the side universe (mission sides) still reconciles every target.
    let detached = [(0usize, SIDE0)];
    let remaining = &parts[1..];
    r.resolve(
        0,
        remaining,
        &s,
        &[],
        false,
        &[],
        &mut states,
        &detached,
        &[],
    );
    assert!(!states[1].seen_by_side(SIDE0), "the ship clears");
    assert!(states[2].seen_by_side(SIDE0), "the rock latches");
    assert!(!states[2].get_current_eye(SIDE0));
    // P851: a docked ship itself loses every non-own side's flag.
    assert!(!states[0].seen_by_side(SIDE1));
}

#[test]
fn allied_visibility_both_legs() {
    // P856 allied instance (FedSrv.CPP:10893-10895): an ally sees the model with no
    // scanner. Scan-sharing (:10989-11000): a contact one ally spotted is shared.
    let parts = [
        participant(
            0,
            Some(SIDE0),
            (0.0, 0.0, 0.0),
            150.0,
            3600.0,
            1.5,
            0,
            701,
            true,
        ),
        participant(
            1,
            Some(SIDE1),
            (300.0, 0.0, 0.0),
            2.0,
            3600.0,
            0.5,
            0,
            702,
            true,
        ),
        participant(
            2,
            Some(SIDE2),
            (50_000.0, 0.0, 0.0),
            150.0,
            3600.0,
            1.5,
            0,
            703,
            true,
        ),
    ];
    let mut s = sides(&[SIDE0, SIDE1, SIDE2]);
    // Sides 0 and 2 are allies by group; 0 and 1 are not.
    s[0].ally_group = Some(3);
    s[2].ally_group = Some(3);
    let mut states = [body(0, false), body(1, false), body(2, false)];
    let mut r = Resolution::new();
    r.resolve(0, &parts, &s, &[], false, &[], &mut states, &[], &[]);
    assert!(
        !states[2].seen_by_side(SIDE0),
        "no allied vision without the flag"
    );
    r.resolve(0, &parts, &s, &[], true, &[], &mut states, &[], &[]);
    assert!(
        states[0].seen_by_side(SIDE2),
        "allied instance leg: side 2 sees side 0's scanner"
    );
    assert_eq!(
        states[0].last_spotter_for(SIDE2),
        (0, 0),
        "the allied leg records default (0,0)"
    );
    // Scan-sharing: side 1's ship spotted by side 0 is shared with ally side 2.
    assert!(
        states[1].seen_by_side(SIDE2),
        "ally sees the shared contact"
    );
    assert_eq!(states[1].last_spotter_for(SIDE2), (0, 701));
    // AlliedSidePairs override reaches the same result with no groups.
    let plain = sides(&[SIDE0, SIDE1, SIDE2]);
    let mut states2 = [body(0, false), body(1, false), body(2, false)];
    r.resolve(
        0,
        &parts,
        &plain,
        &[(SIDE0, SIDE2)],
        true,
        &[],
        &mut states2,
        &[],
        &[],
    );
    assert!(states2[1].seen_by_side(SIDE2));
}

#[test]
fn target_side_signature_resistance_divides_detection() {
    // FedSrv.CPP/P476: higher c_gaSignature = a harder target. Base radius 150+2+1800
    // = 1952; at resistance 2.0 the margin halves: 150+2+900 = 1052 < 300? no: 1052 > 300
    // still seen. Use 1500 units: seen at 1.0, unseen at 2.0.
    let parts = [
        participant(
            0,
            Some(SIDE0),
            (0.0, 0.0, 0.0),
            150.0,
            3600.0,
            1.5,
            0,
            801,
            true,
        ),
        participant(
            1,
            Some(SIDE1),
            (1500.0, 0.0, 0.0),
            2.0,
            3600.0,
            0.5,
            0,
            802,
            true,
        ),
    ];
    let mut s = sides(&[SIDE0, SIDE1]);
    let mut states = [body(0, false), body(1, false)];
    let mut r = Resolution::new();
    r.resolve(0, &parts, &s, &[], false, &[], &mut states, &[], &[]);
    assert!(states[1].seen_by_side(SIDE0));
    s[1].signature_resistance = 2.0;
    let mut states = [body(0, false), body(1, false)];
    r.resolve(0, &parts, &s, &[], false, &[], &mut states, &[], &[]);
    assert!(
        !states[1].seen_by_side(SIDE0),
        "signature resistance halves the margin"
    );
}

#[test]
fn aleph_pair_reveal_and_discovery_revision() {
    // FedSrv.CPP:10786-10800 — a visible aleph reveals its partner; warps carry
    // the native discovery callback (RecordWarpDiscovery).
    let parts = [
        participant(
            0,
            Some(SIDE0),
            (0.0, 0.0, 0.0),
            150.0,
            3600.0,
            1.5,
            0,
            901,
            true,
        ),
        participant(1, None, (300.0, 0.0, 0.0), 15.0, 0.0, 1.0, 6, 1001, false),
        participant(
            2,
            None,
            (100_000.0, 0.0, 0.0),
            15.0,
            0.0,
            1.0,
            6,
            1002,
            false,
        ),
    ];
    let mut a = SideVisibility::new(true);
    a.discovery_hook = true;
    let mut b = SideVisibility::new(true);
    b.discovery_hook = true;
    let mut states = [body(0, false), a, b];
    let s = sides(&[SIDE0, SIDE1]);
    Resolution::new().resolve(
        0,
        &parts,
        &s,
        &[],
        false,
        &[],
        &mut states,
        &[],
        &[(1, Some(2))],
    );
    assert!(states[1].seen_by_side(SIDE0), "the near aleph is seen");
    assert!(states[2].seen_by_side(SIDE0), "the partner is revealed");
    assert_eq!(states[1].discovery_count(SIDE0), 1);
    assert_eq!(states[2].discovery_count(SIDE0), 1);
    // A second sweep raises no further discovery edge (latched).
    Resolution::new().resolve(
        0,
        &parts,
        &s,
        &[],
        false,
        &[],
        &mut states,
        &[],
        &[(1, Some(2))],
    );
    assert_eq!(states[1].discovery_count(SIDE0), 1);
    assert_eq!(states[2].discovery_count(SIDE0), 1);
}

#[test]
fn cadence_runs_on_every_tenth_pass() {
    // Igc/clusterIGC.h:22 / C# Sector.c_nPassesPerUpdate.
    let mut s = Sweep::default();
    let due: Vec<bool> = (0..21).map(|_| s.due()).collect();
    assert!(due[0] && !due[1] && !due[9] && due[10] && !due[19] && due[20]);
}

#[test]
fn p1103_membership_replay_matches_the_tuple_set() {
    // The shape of tests/Allegiance.Core.Tests/P1103DiscoveryLatchTests.cs: 196
    // peers crossing three word boundaries, slot reuse after leave, the migration
    // cohort, id reuse (kind 4 / short.MinValue), every surviving answer probed.
    fn check(
        latch: &DiscoveryLatch,
        reference: &HashSet<(u32, u8, i16)>,
        version: u64,
        cases: &mut u32,
    ) {
        assert_eq!(latch.count(), reference.len());
        assert_eq!(latch.removal_version(), version);
        *cases += 1;
    }
    fn see(
        latch: &mut DiscoveryLatch,
        reference: &mut HashSet<(u32, u8, i16)>,
        p: u32,
        k: u8,
        id: i16,
        cases: &mut u32,
    ) {
        assert_eq!(latch.add(p, k, id), reference.insert((p, k, id)));
        *cases += 1;
    }
    fn leave(
        latch: &mut DiscoveryLatch,
        reference: &mut HashSet<(u32, u8, i16)>,
        version: &mut u64,
        p: u32,
        cases: &mut u32,
    ) {
        reference.retain(|e| e.0 != p);
        // The C# counter advances only when the recipient actually held a slot.
        if latch.has_slot(p) {
            *version += 1;
        }
        latch.remove_peer(p);
        *cases += 1;
    }
    fn migrate(
        latch: &mut DiscoveryLatch,
        reference: &mut HashSet<(u32, u8, i16)>,
        version: &mut u64,
        leaving: &[u32],
        cases: &mut u32,
    ) {
        reference.retain(|e| !leaving.contains(&e.0));
        // `masks != null`: at least one leaving recipient held a slot.
        let bumps = !leaving.is_empty()
            && !latch.slots_empty()
            && leaving.iter().any(|&p| latch.has_slot(p));
        latch.remove_peers(leaving);
        latch.trim_excess_if_worthwhile();
        if bumps {
            *version += 1;
        }
        *cases += 1;
    }

    let mut latch = DiscoveryLatch::new();
    let mut reference: HashSet<(u32, u8, i16)> = HashSet::new();
    let mut version = 0u64;
    let mut cases = 0u32;
    let peers: Vec<u32> = (0..196).map(|i| u32::MAX - i * 65537).collect();
    for &p in &peers {
        see(&mut latch, &mut reference, p, 4, i16::MIN, &mut cases);
        see(&mut latch, &mut reference, p, 4, i16::MIN, &mut cases);
        see(&mut latch, &mut reference, p, 7, i16::MIN, &mut cases);
        check(&latch, &reference, version, &mut cases);
    }
    leave(
        &mut latch,
        &mut reference,
        &mut version,
        peers[64],
        &mut cases,
    );
    leave(
        &mut latch,
        &mut reference,
        &mut version,
        peers[64],
        &mut cases,
    );
    see(&mut latch, &mut reference, 0, 4, i16::MIN, &mut cases);
    see(
        &mut latch,
        &mut reference,
        peers[64],
        7,
        i16::MIN,
        &mut cases,
    );
    // The migration cohort (every third peer).
    let leaving: Vec<u32> = peers.iter().copied().step_by(3).collect();
    migrate(
        &mut latch,
        &mut reference,
        &mut version,
        &leaving,
        &mut cases,
    );
    // Deterministic 8000-op stream (the C# test's random block shape).
    let mut state = 1103u32;
    let mut next = || {
        state = state.wrapping_mul(1664525).wrapping_add(1013904223);
        state
    };
    for i in 0..8000 {
        let p = peers[(next() as usize) % peers.len()];
        if i % 31 == 0 {
            leave(&mut latch, &mut reference, &mut version, p, &mut cases);
        } else if i % 401 == 0 {
            let leaving: Vec<u32> = peers.iter().copied().filter(|_| next() % 7 == 0).collect();
            migrate(
                &mut latch,
                &mut reference,
                &mut version,
                &leaving,
                &mut cases,
            );
        } else {
            let k = (next() % 3) as u8;
            let id = ((next() % 11) as i32 - 5) as i16;
            see(&mut latch, &mut reference, p, k, id, &mut cases);
        }
        assert_eq!(latch.count(), reference.len(), "op {i} count");
        assert_eq!(latch.removal_version(), version, "op {i} version");
    }
    for &p in &peers {
        for k in 0..3u8 {
            for id in -5..=5i16 {
                see(&mut latch, &mut reference, p, k, id, &mut cases);
                check(&latch, &reference, version, &mut cases);
            }
        }
    }
    reference.clear();
    latch.clear();
    latch.trim_excess_if_worthwhile();
    version += 1;
    check(&latch, &reference, version, &mut cases);
    see(
        &mut latch,
        &mut reference,
        *peers.last().unwrap(),
        4,
        i16::MIN,
        &mut cases,
    );
    assert!(
        cases > 20_000,
        "the replay covers every P1103 case: {cases}"
    );
}

#[test]
fn destroyed_id_reused_does_not_re_announce() {
    // The C# latch keeps the bit across object destruction: a new object with the
    // same (kind, id) for the same recipient is not a new discovery.
    let mut latch = DiscoveryLatch::new();
    assert!(latch.add(7, 4, 1200));
    // Destroy + respawn the same kind/id for the same peer.
    assert!(
        !latch.add(7, 4, 1200),
        "id reuse in the same tick does not re-announce"
    );
    // A new peer still discovers it.
    assert!(latch.add(8, 4, 1200));
    // Only the leave clears it.
    latch.remove_peer(7);
    assert_eq!(latch.count(), 1);
    assert!(latch.add(7, 4, 1200));
}
