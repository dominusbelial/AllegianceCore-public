//! RS-H54 unit proof for `session::team` (owned test target).
//!
//! A synthetic world exercises the team plane's rules: the owner-only
//! MISSIONPARAMS gate, the legal 2→3 side growth with its roster/def
//! re-publication, the SET_TEAM_INFO rename truncation, alliance grouping,
//! leader succession and the squad set/boot. Byte equality against the
//! unchanged C# server is the oracle's job (`tools/rs-team-oracle/check.py`);
//! these tests pin the decisions.

use allegiance_server::session::join::engine::{Config, JoinSession, Mission};
use allegiance_server::session::join::world::World;
use allegiance_server::session::logon::admission::{self, Request};
use allegiance_server::session::team::{ParamsChange, SquadClaim, TeamSession};
use allegiance_server::wire::messages_113_166::MissionParams;
use serde_json::{Value, json};

fn hex(bytes: Vec<u8>) -> String {
    bytes.iter().map(|byte| format!("{byte:02x}")).collect()
}

fn zeros(len: usize) -> String {
    hex(vec![0u8; len])
}

/// The mission params block the fixture boots with (a normal two-side game).
fn params_block() -> Vec<u8> {
    let mut params = MissionParams::decode_params(&[0u8; 252]).expect("blank params decodes");
    params.body.n_teams = 2;
    params.body.n_min_players_per_team = 1;
    params.body.n_max_players_per_team = 4;
    params.body.n_total_max_players_per_game = 0x7fff;
    params.body.i_min_rank = -1;
    params.body.i_max_rank = 1000;
    params.body.i_max_imbalance = 1;
    params.body.conquest_percentage = 100;
    params.body.rg_civ_id[0..2].copy_from_slice(&1i16.to_le_bytes());
    params.body.rg_civ_id[2..4].copy_from_slice(&3i16.to_le_bytes());
    let mut frame = [0u8; 256];
    params.encode(&mut frame).expect("params encodes");
    frame[4..256].to_vec()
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
        "params": hex(params_block()),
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

fn config(squad_game: bool) -> Config {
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
            stage: 0,
            sides: world.sides.clone(),
            squad_game,
            max_players_per_team: 4,
            max_team_imbalance: 1,
            lock_sides: false,
            require_invitation: false,
            allow_defections: true,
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

fn seat(session: &mut JoinSession, peer: u32, side: i16) {
    session.peer_joined(peer, 0);
    let result = session.logon(0, &request(peer, &format!("Pilot{peer}")));
    assert!(result.validated, "logon must validate");
    session.position(peer, side);
    session.advance(0);
}

/// Seat peers then build the team plane over the join session.
fn alive(peers: &[(u32, i16)], squad_game: bool) -> TeamSession {
    let mut join = JoinSession::new(config(squad_game));
    for (peer, side) in peers {
        seat(&mut join, *peer, *side);
    }
    let mut team = TeamSession::new(join, vec![1, 2, 3, 4, 5], 4, true, false);
    team.ensure_adopted();
    team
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

fn grow() -> ParamsChange {
    ParamsChange {
        n_teams: Some(3),
        n_max_players_per_team: Some(3),
        conquest: Some(100),
        rg_civ: vec![(2, 2)],
        ..ParamsChange::default()
    }
}

#[test]
fn owner_growth_to_three_sides_republishes_roster_and_definition() {
    let mut team = alive(&[(11, 0), (12, 1)], false);
    let packets = team.mission_params(11, &grow());
    // SIDE_INACTIVE(68) + SIDE_ROSTER(211) + CHANGE_ALLIANCES(197) + MISSIONDEF(38)
    // to each of the two peers.
    assert_eq!(fids(&packets), vec![68, 68, 211, 211, 197, 197, 38, 38]);
    let snapshot = team.snapshot();
    assert_eq!(snapshot.sides.len(), 3, "the live mission grew a side");
    assert_eq!(snapshot.sides[2].id, 2);
    assert!(snapshot.sides[2].active);
    assert!(team.lobby_dirty() > 0, "SetLobbyIsDirty was marked");
    // The MISSIONDEF carries nTeams = 3 in its embedded params block (offset 222).
    let def = packets
        .iter()
        .find(|packet| fids(std::slice::from_ref(packet)) == [38])
        .expect("a MISSIONDEF packet");
    assert_eq!(
        i16::from_le_bytes([def.messages[0][222], def.messages[0][223]]),
        3
    );
}

#[test]
fn non_owner_mission_params_is_silent() {
    let mut team = alive(&[(11, 0), (12, 1)], false);
    let before = team.lobby_dirty();
    assert!(team.mission_params(12, &grow()).is_empty());
    assert_eq!(team.lobby_dirty(), before, "a refused edit changes nothing");
}

#[test]
fn team_info_rename_relays_the_capped_name() {
    let mut team = alive(&[(11, 0), (12, 1)], false);
    // The handler's TrapHackBoot caps the wire name at c_cbName-1 = 24; a longer
    // one is a boot (no relay), so the accepted name is 24 characters.
    let name = "0123456789abcdefghijklmn";
    let packets = team.team_info(11, -1, 0, name);
    assert_eq!(packets.len(), 2, "SET_TEAM_INFO to each mission peer");
    assert_eq!(fids(&packets), vec![15, 15]);
    let body = &packets[0].messages[0];
    assert_eq!(&body[10..34], name.as_bytes());
    assert_eq!(body[34], 0, "the 25-byte slot is NUL-terminated");
    assert!(
        team.team_info(11, -1, 0, "0123456789abcdefghijklmnopqrstuvwxyz")
            .is_empty()
    );
}

#[test]
fn alliance_needs_three_active_sides_and_is_broadcast() {
    let mut team = alive(&[(11, 0), (12, 1)], false);
    // Two active sides cannot hold an alliance: every group is cleared.
    let packets = team.change_alliance(11, 0, 1);
    assert_eq!(fids(&packets), vec![197, 197]);
    assert_eq!(&packets[0].messages[0][4..6], &[0xff, 0xff]);
    // With three sides the pair forms group 0.
    let _ = team.mission_params(11, &grow());
    let packets = team.change_alliance(11, 0, 1);
    assert_eq!(&packets[0].messages[0][4..6], &[0, 0]);
    assert_eq!(packets[0].messages[0][6], 0xff, "the third side stays solo");
}

#[test]
fn leader_exit_promotes_the_lowest_ship_and_migrates_the_owner() {
    let mut team = alive(&[(11, 0), (12, 1)], false);
    // 12 is side 1's leader; move it to side 0 so side 0 has a successor.
    team.auto_accept(11, false);
    team.position(12, 0);
    let ship12 = team.ship_id_of(12).unwrap();
    let packets = team.position_ack(11, ship12, 0, true);
    assert_eq!(fids(&packets), vec![125, 125, 191, 65]);
    let packets = team.leave(11);
    // Echo to the leaver, then SET_TEAM_LEADER + SET_MISSION_OWNER + QUIT_MISSION
    // to the survivor.
    assert_eq!(fids(&packets), vec![3, 121, 123, 124]);
    assert_eq!(packets[0].recipient, 11);
    assert_eq!(packets[1].recipient, 12);
    let snapshot = team.snapshot();
    assert_eq!(snapshot.sides[0].leader_ship_id, team.ship_id_of(12));
    assert_eq!(snapshot.mission_owner_side, Some(0));
}

#[test]
fn squad_set_boots_non_members_and_relays_the_new_squad() {
    let mut team = alive(&[(11, 0), (12, 0)], true);
    team.set_identity(
        11,
        vec![
            SquadClaim {
                id: "s1".into(),
                name: "Blue".into(),
                can_lead: true,
            },
            SquadClaim {
                id: "s2".into(),
                name: "Red".into(),
                can_lead: true,
            },
        ],
    );
    team.set_identity(
        12,
        vec![SquadClaim {
            id: "s1".into(),
            name: "Blue".into(),
            can_lead: false,
        }],
    );
    let s1 = allegiance_server::session::team::wire::squad_wire_id(Some("s1"));
    let s2 = allegiance_server::session::team::wire::squad_wire_id(Some("s2"));
    let packets = team.team_info(11, s1, 0, "");
    assert_eq!(fids(&packets), vec![15, 15]);
    // Re-pointing to s2 boots the non-member and then relays SET_TEAM_INFO.
    let packets = team.team_info(11, s2, 0, "");
    assert_eq!(fids(&packets), vec![126, 126, 15, 15]);
    let snapshot = team.snapshot();
    assert_eq!(snapshot.sides[0].squad_id.as_deref(), Some("s2"));
    assert_eq!(
        snapshot.seats.len(),
        2,
        "the booted member stays in the mission"
    );
    assert!(
        snapshot.seats.iter().any(|seat| seat.side_id == -2),
        "the non-member is parked in the team lobby"
    );
}
