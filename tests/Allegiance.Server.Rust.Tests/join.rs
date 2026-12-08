//! RS-H53 unit proof for `session::join` (owned test target).
//!
//! A synthetic world (one station per side, one hull, one bucket) exercises the
//! join plane's order and decisions: the logon→pending reservation, the
//! logon-order drain, explicit and NA side picks, the home-sector/station seat,
//! the full-mission refusal, leave/re-join old-player memory and the burst's
//! packet grouping. Byte equality against the unchanged C# server is the
//! oracle's job (`tools/rs-join-oracle/check.py`); these tests pin the rules.

use allegiance_server::session::join::engine::{Config, JoinSession, Mission};
use allegiance_server::session::join::world::World;
use allegiance_server::session::logon::admission::{self, Request};
use serde_json::{Value, json};

fn hex(bytes: Vec<u8>) -> String {
    bytes.iter().map(|byte| format!("{byte:02x}")).collect()
}

fn zeros(len: usize) -> String {
    hex(vec![0u8; len])
}

fn sides() -> Value {
    json!([
        {
            "id": 0, "civId": 1, "name": "Alpha",
            "rgba": [1060945085u32, 1059102881, 0, 1065353216],
            "buckets": [{"id": 1, "timeMs": 0, "money": 0}],
            "developmentTechs": zeros(50), "initialTechs": zeros(50),
        },
        {
            "id": 1, "civId": 3, "name": "Bravo",
            "rgba": [0u32, 1057655435, 1062853082, 1065353216],
            "buckets": [{"id": 1, "timeMs": 0, "money": 0}],
            "developmentTechs": zeros(50), "initialTechs": zeros(50),
        },
    ])
}

fn world_json() -> Value {
    json!({
        "seed": 1,
        "staticCore": "PCore001",
        "coreVersion": 1,
        "params": zeros(252),
        "clusterInfo": zeros(8),
        "rankInfo": zeros(8),
        "treasureSets": null,
        "gameState": zeros(8),
        "briefing": [],
        "hulls": [{"id": 13, "name": "Adv Scout", "freshUpdate": zeros(47)}],
        "npcs": [],
        "freshLoadout": {"hullId": 13, "hex": zeros(17)},
        "sides": sides(),
        "sectors": [
            {
                "id": 1, "name": "Home", "homeSector": true, "cluster": zeros(92),
                "warps": [], "asteroids": [],
                "stations": [{
                    "stationId": 5, "typeId": 26, "sideId": 0, "clusterId": 1,
                    "seen": [true, false, false, false, false, false],
                    "restart": true, "hex": zeros(88),
                }],
            },
            {
                "id": 2, "name": "Other", "homeSector": true, "cluster": zeros(92),
                "warps": [], "asteroids": [],
                "stations": [{
                    "stationId": 6, "typeId": 44, "sideId": 1, "clusterId": 2,
                    "seen": [false, true, false, false, false, false],
                    "restart": true, "hex": zeros(88),
                }],
            },
        ],
    })
}

fn config(stage: i32, max_players: i32) -> Config {
    let world = World::from_json(&world_json()).expect("fixture parses");
    let logon = admission::Config {
        reserved_ship_ids: vec![8096, 8097],
        ..Default::default()
    };
    Config {
        world: world.clone(),
        missions: vec![Mission {
            cookie: 1,
            over: false,
            password: String::new(),
            stage,
            sides: world.sides.clone(),
            squad_game: false,
            max_players_per_team: max_players,
            max_team_imbalance: 0x7ffe,
            lock_sides: false,
            require_invitation: false,
            allow_defections: false,
            invited: Vec::new(),
        }],
        maps: Vec::new(),
        logon,
        side_select_auto_seat_seconds: 0.0,
        quick_play_balance: false,
    }
}

fn request(peer: u32, name: &str) -> Request {
    Request {
        peer,
        character_name: Some(name.to_owned()),
        dw_cookie: u32::MAX,
        fedsrv_ver: admission::MSG_VER,
        crc_file_list: -1,
        time: 100,
        ..Request::default()
    }
}

fn logon(session: &mut JoinSession, peer: u32, name: &str) {
    session.peer_joined(peer, 0);
    let result = session.logon(0, &request(peer, name));
    assert!(result.validated, "logon must validate");
}

fn fids(packets: &[allegiance_server::session::join::Packet]) -> Vec<u16> {
    packets
        .iter()
        .flat_map(|packet| {
            packet
                .messages
                .iter()
                .map(|message| u16::from_le_bytes([message[2], message[3]]))
        })
        .collect()
}

#[test]
fn logon_reserves_the_first_free_ship_id_and_pends() {
    let mut session = JoinSession::new(config(2, 100));
    logon(&mut session, 11, "Pilot");
    let snapshot = session.snapshot();
    assert_eq!(snapshot.pending.len(), 1);
    let pending = &snapshot.pending[0];
    assert_eq!(pending.peer, 11);
    assert_eq!(pending.ship_id, 8098, "8096/8097 are the reserved NPC ids");
    assert_eq!(pending.join_seq, 0);
    assert_eq!(pending.requested_side, None);
    assert!(session.snapshot().seats.is_empty());
}

#[test]
fn explicit_side_seats_in_the_home_sector_and_sends_the_ordered_burst() {
    let mut session = JoinSession::new(config(2, 100));
    logon(&mut session, 11, "Pilot");
    session.position(11, 1);
    let packets = session.advance(0);
    let ids = fids(&packets);
    // The logon burst order of CompleteJoinAndLaunch.
    assert_eq!(ids[0], 991, "timescale first");
    assert_eq!(
        &ids[1..3],
        &[38, 95],
        "MISSIONDEF + JOINED_MISSION ride one packet"
    );
    assert_eq!(ids[3], 38, "the side-creating MISSIONDEF");
    assert_eq!(ids[4], 197, "CHANGE_ALLIANCES");
    assert_eq!(ids[5], 26, "own-ship EXPORT");
    assert_eq!(ids[6], 10, "PLAYERINFO side carrier");
    assert_eq!(ids[7], 115, "SET_MONEY");
    assert_eq!(ids[8], 191, "CREATE_BUCKETS");
    assert_eq!(ids[9], 65, "BUCKET_STATUS #1");
    assert_eq!(*ids.last().expect("burst"), 128, "ENTER_GAME");
    // Seat state: side 1's home sector and its restart station.
    let snapshot = session.snapshot();
    let seat = &snapshot.seats[0];
    assert_eq!(seat.side_id, 1);
    assert_eq!(seat.sector_id, 2);
    assert_eq!(seat.station_id, 6);
    assert_eq!(seat.hull_id, 13, "the lowest Scout hull");
    assert_eq!(
        seat.position_bits,
        [720.0f32.to_bits(), 730.0f32.to_bits(), 920.0f32.to_bits()]
    );
    assert_eq!(snapshot.sides[1].leader_ship_id, Some(8098));
    assert_eq!(snapshot.mission_owner_side, Some(1));
    // MISSIONDEF+JOINED_MISSION share a packet.
    assert_eq!(packets[1].messages.len(), 2);
}

#[test]
fn auto_side_pick_takes_the_first_eligible_side() {
    let mut session = JoinSession::new(config(2, 100));
    logon(&mut session, 11, "Pilot");
    session.position(11, -1); // NA = auto
    session.advance(0);
    assert_eq!(session.snapshot().seats[0].side_id, 0);
    assert_eq!(session.snapshot().sides[0].leader_ship_id, Some(8098));
}

#[test]
fn a_full_side_refuses_the_seat_and_keeps_the_peer_pending() {
    let mut session = JoinSession::new(config(2, 1));
    logon(&mut session, 11, "Pilot");
    session.position(11, 0);
    session.advance(0);
    logon(&mut session, 12, "Wing");
    session.position(12, 0);
    let packets = session.advance(0);
    let ids = fids(&packets);
    assert_eq!(ids, vec![42], "DELPOSITIONREQ only");
    let message = &packets[0].messages[0];
    assert_eq!(
        i32::from_le_bytes([message[8], message[9], message[10], message[11]]),
        3,
        "DPR_TeamFull"
    );
    let snapshot = session.snapshot();
    assert_eq!(snapshot.seats.len(), 1);
    assert_eq!(snapshot.pending.len(), 1, "the refused peer stays pending");
    assert_eq!(snapshot.pending[0].peer, 12);
}

#[test]
fn the_drain_seats_in_logon_order_not_request_order() {
    let mut session = JoinSession::new(config(2, 100));
    logon(&mut session, 11, "First");
    logon(&mut session, 12, "Second");
    // The second peer requests first; the drain must still seat peer 11 first.
    session.position(12, 1);
    session.position(11, 0);
    let packets = session.advance(0);
    let snapshot = session.snapshot();
    assert_eq!(snapshot.seats[0].peer, 11);
    assert_eq!(snapshot.seats[1].peer, 12);
    assert_eq!(snapshot.seats[0].ship_id, 8098);
    assert_eq!(snapshot.seats[1].ship_id, 8099);
    // The first seat's roster refresh reaches the still-pending peer.
    assert_eq!(packets[0].recipient, 12);
    assert_eq!(packets[0].messages[0][2..4], [211, 0]);
}

#[test]
fn leave_then_rejoin_same_side_is_accepted() {
    let mut session = JoinSession::new(config(2, 100));
    logon(&mut session, 11, "Pilot");
    session.position(11, 0);
    session.advance(0);
    session.leave(11, true);
    assert!(session.snapshot().seats.is_empty());
    logon(&mut session, 12, "Pilot");
    session.position(12, 0);
    session.advance(0);
    assert_eq!(session.snapshot().seats[0].side_id, 0);
}

#[test]
fn leave_then_rejoin_another_side_is_refused_no_defections() {
    let mut session = JoinSession::new(config(2, 100));
    logon(&mut session, 11, "Pilot");
    session.position(11, 0);
    session.advance(0);
    session.leave(11, true);
    logon(&mut session, 12, "Pilot");
    session.position(12, 1);
    let packets = session.advance(0);
    assert_eq!(fids(&packets), vec![42]);
    let message = &packets[0].messages[0];
    assert_eq!(
        i32::from_le_bytes([message[8], message[9], message[10], message[11]]),
        10,
        "DPR_NoDefections"
    );
}

#[test]
fn an_over_mission_refuses_the_join_at_logon() {
    let mut session = JoinSession::new(config(3, 100));
    session.peer_joined(11, 0);
    let result = session.logon(0, &request(11, "Pilot"));
    assert!(result.validated, "the admission ack still validates");
    assert!(session.snapshot().pending.is_empty());
    assert!(session.advance(0).is_empty());
    let ids: Vec<u16> = result
        .packets
        .iter()
        .flat_map(|packet| {
            packet
                .messages
                .iter()
                .map(|message| u16::from_le_bytes([message[2], message[3]]))
        })
        .collect();
    assert!(
        ids.contains(&42),
        "DELPOSITIONREQ(ServerPaused) at the join"
    );
}
