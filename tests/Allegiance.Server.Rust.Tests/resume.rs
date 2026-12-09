//! RS-H57 — reconnect grace and voluntary side departure. The park gate, the
//! resume decision (token, name, account, epoch, wire-id reuse), the expiry's
//! native removal, LOGOFF's immediate retirement, and the departure packets in
//! C# order. No artwork corpus needed.
use allegiance_server::session::resume::engine::{
    LINK_DEAD, Outcome, Rejoin, ResumeSession, STAGE_NOT_STARTED, STAGE_STARTED,
};
use allegiance_server::session::resume::model::{
    Account, Config, Mission, SIDE_TEAM_LOBBY, Seat, Side,
};
use allegiance_server::session::resume::wire;

fn session(grace: bool, stage: i32) -> ResumeSession {
    let mut session = ResumeSession::new(Config {
        grace_enabled: grace,
        grace_seconds: 30.0,
        ..Config::default()
    });
    session.add_mission(
        Mission {
            cookie: 1,
            epoch: 0,
            stage,
            owner_side: None,
        },
        vec![
            Side {
                id: 0,
                leader: None,
                auto_accept: true,
                active: true,
            },
            Side {
                id: 1,
                leader: None,
                auto_accept: true,
                active: true,
            },
        ],
    );
    session
}

fn seat(session: &mut ResumeSession, peer: u32, ship: i16, name: &str, side: i16, token: u32) {
    session.accepted(peer, 0);
    session.seat(
        Seat {
            peer,
            ship,
            name: name.to_owned(),
            side,
            sector: 5,
            station: Some(9),
            hull: 13,
            token,
            ready: true,
            account: None,
            wallet: 0,
            value: 0,
            controls_neutral: true,
        },
        0,
    );
    session.plant_cache(peer, ship);
}

fn rejoin(peer: u32, name: &str, token: u32) -> Rejoin {
    Rejoin {
        peer,
        cookie: 1,
        name: name.to_owned(),
        token,
        claimed_account: None,
        time: 100,
    }
}

fn hex(messages: &[Vec<u8>]) -> String {
    let mut out = String::new();
    for message in messages {
        for byte in message {
            out.push_str(&format!("{byte:02x}"));
        }
    }
    out
}

#[test]
fn grace_off_retires_immediately() {
    let mut session = session(false, STAGE_STARTED);
    seat(&mut session, 11, 8098, "Pilot A", 0, 0x1234);
    let (packets, receipt) = session.disconnect(11, false, LINK_DEAD, 1000);
    assert_eq!(receipt.outcome, Outcome::Retired);
    assert_eq!(session.leases.len(), 0);
    assert_eq!(session.counters.parked, 0);
    // SHIP_DELETE(20) + QUIT_MISSION(124) to the other side's peer only if it
    // shares the mission; here nobody is left, so no packet rows.
    assert!(packets.is_empty());
}

#[test]
fn park_requires_a_token() {
    let mut session = session(true, STAGE_STARTED);
    seat(&mut session, 11, 8098, "Pilot A", 0, 0);
    let (_, receipt) = session.disconnect(11, false, LINK_DEAD, 1000);
    assert_eq!(receipt.outcome, Outcome::Retired);
    assert_eq!(session.leases.len(), 0);
}

#[test]
fn park_coasts_and_keeps_the_ship_and_frees_its_latches() {
    let mut session = session(true, STAGE_STARTED);
    seat(&mut session, 11, 8098, "Pilot A", 0, 0x1234);
    seat(&mut session, 12, 8099, "Pilot B", 1, 0x5678);
    let (packets, receipt) = session.disconnect(11, false, LINK_DEAD, 1000);
    assert_eq!(receipt.outcome, Outcome::Parked);
    assert!(packets.is_empty());
    assert_eq!(session.leases.len(), 1);
    let lease = &session.leases[0];
    assert_eq!(
        (lease.cookie, lease.epoch, lease.ship, lease.token),
        (1, 0, 8098, 0x1234)
    );
    assert_eq!(lease.expires_ms, 31000);
    assert!(lease.ready);
    // The parked ship is still in the world, coasting with neutral controls.
    let ship = &session.ships[&8098];
    assert!(ship.alive && ship.sector.is_some() && ship.controls_neutral);
    // `ReleasePeerWithReason` frees the departing ship's ship-keyed latches
    // BEFORE it parks (Server.Lifecycle.cs:2470-2536): no entry survives with
    // this peer as recipient or this ship as subject.
    assert!(
        session
            .caches
            .teammate_export
            .iter()
            .all(|(recipient, subject)| *recipient != 11 && *subject != 8098)
    );
    assert!(
        session
            .caches
            .player_info
            .iter()
            .all(|(recipient, subject)| *recipient != 11 && *subject != 8098)
    );
    assert!(!session.caches.detected.contains(&8098));
    assert!(!session.caches.loadout.contains(&8098));
    assert!(!session.caches.cross_status.iter().any(|(_, s)| *s == 8098));
    // The other ship's latches are untouched.
    assert_eq!(session.peers.iter().flatten().count(), 1);
    assert_eq!(session.counters.parked, 1);
}

#[test]
fn one_held_seat_per_mission_name() {
    let mut session = session(true, STAGE_STARTED);
    seat(&mut session, 11, 8098, "Pilot A", 0, 0x1234);
    seat(&mut session, 12, 8099, "Pilot A", 1, 0x9999);
    assert_eq!(
        session.disconnect(11, false, LINK_DEAD, 1000).1.outcome,
        Outcome::Parked
    );
    // P966 — the second same-name drop is refused, not overwritten.
    assert_eq!(
        session.disconnect(12, false, LINK_DEAD, 1000).1.outcome,
        Outcome::Retired
    );
    assert_eq!(session.leases.len(), 1);
    assert_eq!(session.leases[0].ship, 8098);
}

#[test]
fn timely_rejoin_keeps_the_same_ship() {
    let mut session = session(true, STAGE_STARTED);
    seat(&mut session, 11, 8098, "Pilot A", 0, 0x1234);
    session.ships.get_mut(&8098).unwrap().account = Some(Account {
        account: "acct-a".to_owned(),
    });
    seat(&mut session, 12, 8099, "Pilot B", 1, 0x5678);
    session.disconnect(11, false, LINK_DEAD, 1000);
    session.accepted(21, 2000);
    let mut spec = rejoin(21, "pilot a", 0x1234);
    spec.claimed_account = Some(Account {
        account: "acct-b".to_owned(),
    });
    let (packets, receipt) = session.rejoin(&spec, 2000);
    assert_eq!(receipt.outcome, Outcome::Resumed);
    assert_eq!(receipt.ship, Some(8098));
    assert_eq!(session.leases.len(), 0);
    assert_eq!(session.counters.resumed, 1);
    // The acknowledged seat is the SAME wire id, and the parked verified
    // account carries over (the claimed account is ignored, P808a).
    let peer = session
        .peers
        .iter()
        .flatten()
        .find(|p| p.conn == 21)
        .expect("resumed seat");
    assert_eq!(peer.ship, 8098);
    assert_eq!(
        peer.account.as_ref().map(|a| a.account.as_str()),
        Some("acct-a")
    );
    assert!(peer.authenticated);
    assert!(session.pending.is_empty());
    // LOGONACK: "Welcome back Pilot A", time+1, the same ship, validated.
    assert_eq!(packets.len(), 1);
    assert_eq!(packets[0].recipient, 21);
    let ack = wire::logon_ack("pilot a", 100, 8098);
    assert_eq!(hex(&packets[0].messages), hex(&[ack]));
}

#[test]
fn wrong_token_refuses_only_the_claimant() {
    let mut session = session(true, STAGE_STARTED);
    seat(&mut session, 11, 8098, "Pilot A", 0, 0x1234);
    seat(&mut session, 12, 8099, "Pilot B", 1, 0x5678);
    session.disconnect(11, false, LINK_DEAD, 1000);
    let (packets, receipt) = session.rejoin(&rejoin(21, "Pilot A", 0xBEEF), 2000);
    assert_eq!(receipt.outcome, Outcome::Refused);
    assert!(packets.is_empty());
    assert_eq!(session.counters.refused, 1);
    // P966 — the parked entry is untouched and still resumable by its owner.
    assert_eq!(session.leases.len(), 1);
    assert_eq!(session.leases[0].ship, 8098);
    assert_eq!(
        session
            .rejoin(&rejoin(22, "Pilot A", 0x1234), 3000)
            .1
            .outcome,
        Outcome::Resumed
    );
}

#[test]
fn name_taken_refuses_and_keeps_the_lease() {
    let mut session = session(true, STAGE_STARTED);
    seat(&mut session, 11, 8098, "Pilot A", 0, 0x1234);
    seat(&mut session, 12, 8099, "Pilot B", 1, 0x5678);
    session.disconnect(11, false, LINK_DEAD, 1000);
    // A new player takes the freed name (port refusal-as-flag, LOB-0033).
    seat(&mut session, 13, 8100, "Pilot A", 0, 0x1111);
    let (_, receipt) = session.rejoin(&rejoin(21, "Pilot A", 0x1234), 2000);
    assert_eq!(receipt.outcome, Outcome::Refused);
    assert_eq!(session.counters.refused, 1);
    assert_eq!(session.leases.len(), 1);
}

#[test]
fn expiry_runs_the_native_removal() {
    let mut session = session(true, STAGE_STARTED);
    seat(&mut session, 11, 8098, "Pilot A", 0, 0x1234);
    seat(&mut session, 12, 8099, "Pilot B", 0, 0x5678);
    // The leader drops and is parked.
    session.disconnect(11, false, LINK_DEAD, 1000);
    let (packets, receipt) = session.advance(31000);
    assert_eq!(receipt.outcome, Outcome::Expired);
    assert_eq!(session.counters.expired, 1);
    assert_eq!(session.leases.len(), 0);
    assert!(!session.ships[&8098].alive);
    // SHIP_DELETE to the sector peer, then leader succession, then
    // QUIT_MISSION — the C# order.
    assert_eq!(packets.len(), 4);
    assert_eq!(packets[0].recipient, 12);
    assert_eq!(packets[0].messages, vec![wire::ship_delete(8098)]);
    assert_eq!(packets[1].messages, vec![wire::set_team_leader(0, 8099)]);
    assert_eq!(packets[2].messages, vec![wire::set_mission_owner(0, 8099)]);
    assert_eq!(
        packets[3].messages,
        vec![wire::quit_mission(8098, wire::QSR_LINKDEAD, "")]
    );
    let mission = session.mission().unwrap();
    assert_eq!(mission.owner_side, Some(0));
}

#[test]
fn idle_sweep_changes_nothing() {
    let mut session = session(true, STAGE_STARTED);
    seat(&mut session, 11, 8098, "Pilot A", 0, 0x1234);
    session.disconnect(11, false, LINK_DEAD, 1000);
    let (packets, receipt) = session.advance(2000);
    assert_eq!(receipt.outcome, Outcome::Idle);
    assert!(packets.is_empty());
    assert_eq!(session.leases.len(), 1);
}

#[test]
fn logoff_never_parks() {
    let mut session = session(true, STAGE_STARTED);
    seat(&mut session, 11, 8098, "Pilot A", 0, 0x1234);
    seat(&mut session, 12, 8099, "Pilot B", 0, 0x5678);
    let (_, receipt) = session.disconnect(11, true, wire::QSR_QUIT, 1000);
    assert_eq!(receipt.outcome, Outcome::Retired);
    assert_eq!(session.leases.len(), 0);
    assert_eq!(session.counters.parked, 0);
}

#[test]
fn rotation_drops_the_lease_and_a_reused_id_is_not_retired() {
    let mut session = session(true, STAGE_STARTED);
    seat(&mut session, 11, 8098, "Pilot A", 0, 0x1234);
    session.disconnect(11, false, LINK_DEAD, 1000);
    assert_eq!(session.leases.len(), 1);
    // The rotation retires the world; the lease goes with it (DropParkedShipsForMission).
    assert_eq!(session.rotate().outcome, Outcome::Dropped);
    assert_eq!(session.leases.len(), 0);
    assert_eq!(session.counters.expired, 1);
    assert!(!session.ships[&8098].alive);
    // The next match hands the same wire id to a fresh ship.
    session.seat(
        Seat {
            peer: 31,
            ship: 8098,
            name: "Pilot C".to_owned(),
            side: 0,
            sector: 7,
            station: Some(3),
            hull: 13,
            token: 0xAABB,
            ready: false,
            account: None,
            wallet: 0,
            value: 0,
            controls_neutral: true,
        },
        50000,
    );
    // A stale lease (the previous match) is imported back (the record the C#
    // rotation would have dropped); its expiry must never retire the new ship.
    session.import_stale();
    assert_eq!(session.leases.len(), 1);
    let (packets, receipt) = session.advance(200000);
    assert_eq!(receipt.outcome, Outcome::Expired);
    assert!(packets.is_empty());
    assert!(session.ships[&8098].alive);
    assert_eq!(
        session.leases.len(),
        0,
        "the stale lease expires like any other, but retires nothing"
    );
}

#[test]
fn stale_epoch_rejoin_is_refused() {
    let mut session = session(true, STAGE_STARTED);
    seat(&mut session, 11, 8098, "Pilot A", 0, 0x1234);
    session.disconnect(11, false, LINK_DEAD, 1000);
    session.rotate();
    session.import_stale();
    let (packets, receipt) = session.rejoin(&rejoin(21, "Pilot A", 0x1234), 60000);
    assert_eq!(receipt.outcome, Outcome::StaleEpoch);
    assert!(packets.is_empty());
    assert_eq!(
        session.counters.refused, 0,
        "the C# epoch guard does not count a refusal"
    );
    assert_eq!(session.leases.len(), 1);
}

#[test]
fn departure_member_announces_quit_side_only() {
    let mut session = session(true, STAGE_STARTED);
    seat(&mut session, 11, 8098, "Pilot A", 0, 0x1234);
    seat(&mut session, 12, 8099, "Pilot B", 0, 0x5678);
    let (packets, receipt) = session.depart_side(12);
    assert_eq!(receipt.outcome, Outcome::Departed);
    assert_eq!(packets.len(), 2);
    assert_eq!(packets[0].recipient, 11);
    assert_eq!(
        packets[0].messages,
        vec![wire::quit_side(8099, wire::QSR_QUIT)]
    );
    assert_eq!(packets[1].recipient, 12);
    // The leaver is parked in the team lobby, off the station and the sector.
    let ship = &session.ships[&8099];
    assert_eq!(ship.side, Some(SIDE_TEAM_LOBBY));
    assert!(ship.station.is_none() && ship.sector.is_none());
}

#[test]
fn departure_leader_succeeds_then_quits_side() {
    let mut session = session(true, STAGE_STARTED);
    seat(&mut session, 11, 8098, "Pilot A", 0, 0x1234);
    seat(&mut session, 12, 8099, "Pilot B", 0, 0x5678);
    assert_eq!(session.sides[&0].leader, Some(8098));
    assert_eq!(session.mission().unwrap().owner_side, Some(0));
    let (packets, _) = session.depart_side(11);
    // A voluntary departure keeps the leaver in the mission: both peers hear
    // the succession and then QUIT_SIDE (the whole mission, leaver included).
    assert_eq!(packets.len(), 6);
    assert_eq!(packets[0].messages, vec![wire::set_team_leader(0, 8099)]);
    assert_eq!(packets[1].messages, vec![wire::set_team_leader(0, 8099)]);
    assert_eq!(packets[2].messages, vec![wire::set_mission_owner(0, 8099)]);
    assert_eq!(packets[3].messages, vec![wire::set_mission_owner(0, 8099)]);
    assert_eq!(
        packets[4].messages,
        vec![wire::quit_side(8098, wire::QSR_QUIT)]
    );
    assert_eq!(packets[5].recipient, 12);
    assert_eq!(session.sides[&0].leader, Some(8099));
    assert_eq!(session.mission().unwrap().owner_side, Some(0));
}

#[test]
fn departure_before_start_keeps_the_docked_ship() {
    let mut session = session(true, STAGE_NOT_STARTED);
    seat(&mut session, 11, 8098, "Pilot A", 0, 0x1234);
    let (_, receipt) = session.depart_side(11);
    assert_eq!(receipt.outcome, Outcome::Departed);
    // NotStarted: only `RetireTrainingCommands`, no Reset(false) — the ship
    // stays in its station and sector and just moves to the team lobby.
    let ship = &session.ships[&8098];
    assert_eq!(ship.side, Some(SIDE_TEAM_LOBBY));
    assert_eq!(ship.station, Some(9));
    assert_eq!(ship.sector, Some(5));
}

#[test]
fn departure_of_a_lobby_ship_is_a_no_op() {
    let mut session = session(true, STAGE_NOT_STARTED);
    seat(&mut session, 11, 8098, "Pilot A", 0, 0x1234);
    session.depart_side(11);
    let (packets, receipt) = session.depart_side(11);
    assert_eq!(receipt.outcome, Outcome::Ignored);
    assert!(packets.is_empty());
}
