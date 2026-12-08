//! RS-H55 unit proof for `session::social` (owned test target).
//!
//! A synthetic world exercises the social plane's rules: chat audiences with
//! the no-echo/whisper filters, the per-peer chat budget, ballot creation /
//! casting / the deadline tie, readiness propagation into the start countdown,
//! the moderation boot gates and the accepted-command relay. Byte equality
//! against the unchanged C# server is the oracle's job
//! (`tools/rs-social-oracle/check.py`); these tests pin the decisions.

use allegiance_server::session::join::engine::{Config, JoinSession, Mission};
use allegiance_server::session::join::world::World;
use allegiance_server::session::logon::admission::{self, Request};
use allegiance_server::session::social::{Chat, Config as SocialConfig, SocialSession};
use allegiance_server::session::team::TeamSession;
use serde_json::{Value, json};

fn hex(bytes: Vec<u8>) -> String {
    bytes.iter().map(|byte| format!("{byte:02x}")).collect()
}

fn zeros(len: usize) -> String {
    hex(vec![0u8; len])
}

fn params_block() -> Vec<u8> {
    use allegiance_server::wire::messages_113_166::MissionParams;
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
            "buckets": [], "developmentTechs": zeros(50), "initialTechs": zeros(50),
        },
        {
            "id": 1, "civId": 3, "name": "Bravo",
            "rgba": [0u32, 1057655435, 1062853082, 1065353216],
            "buckets": [], "developmentTechs": zeros(50), "initialTechs": zeros(50),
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

fn session_with(social: SocialConfig) -> SocialSession {
    let world = World::from_json(&world_json()).expect("fixture parses");
    let config = Config {
        world: world.clone(),
        missions: vec![Mission {
            cookie: 1,
            over: false,
            password: String::new(),
            stage: 0,
            sides: world.sides.clone(),
            squad_game: false,
            max_players_per_team: 8,
            max_team_imbalance: 1,
            lock_sides: false,
            require_invitation: false,
            allow_defections: true,
            invited: Vec::new(),
        }],
        maps: Vec::new(),
        logon: admission::Config {
            reserved_ship_ids: vec![8096, 8097],
            ..Default::default()
        },
        side_select_auto_seat_seconds: 0.0,
        quick_play_balance: false,
    };
    let team = TeamSession::new(JoinSession::new(config), vec![1, 3], 8, true, false);
    SocialSession::new(team, social)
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

fn seat(session: &mut SocialSession, peers: &[(u32, i16, &str)]) {
    for (peer, side, name) in peers {
        let join = session.team_mut().join_mut();
        join.peer_joined(*peer, 0);
        let _ = join.logon(0, &request(*peer, name));
        join.position(*peer, *side);
    }
    let _ = session.team_mut().join_mut().advance(0);
    session.set_now(0.0);
    session.ensure_adopted();
}

fn fmids(packets: &[allegiance_server::session::join::Packet]) -> Vec<u16> {
    packets
        .iter()
        .map(|packet| u16::from_le_bytes([packet.messages[0][2], packet.messages[0][3]]))
        .collect()
}

fn recipients(packets: &[allegiance_server::session::join::Packet]) -> Vec<u32> {
    packets.iter().map(|packet| packet.recipient).collect()
}

fn chat(target: i32, recipient: i16, message: &str) -> Chat {
    Chat {
        target,
        recipient,
        message: message.to_owned(),
        ..Chat::default()
    }
}

const THREE: &[(u32, i16, &str)] = &[(11, 0, "Host"), (13, 1, "Rival"), (12, 0, "Mate")];

#[test]
fn chat_audiences_and_no_echo() {
    let mut session = session_with(SocialConfig::default());
    seat(&mut session, THREE);
    // Everyone reaches every mission peer in seat order, the sender included.
    let out = session.chat(11, &chat(0, -1, "hello"));
    assert_eq!(recipients(&out), vec![11, 13, 12]);
    assert_eq!(fmids(&out), vec![23, 23, 23]);
    // Team reaches the sender's own side only.
    let out = session.chat(11, &chat(5, -1, "team"));
    assert_eq!(recipients(&out), vec![11, 12]);
    // A same-side whisper reaches the target and never echoes the whisperer.
    let target = session
        .state()
        .seats
        .iter()
        .find(|seat| seat.peer == 11)
        .unwrap()
        .ship_id;
    let out = session.chat(12, &chat(6, target, "psst"));
    assert_eq!(recipients(&out), vec![11]);
    // Group/GroupNoEcho are Individual aliases; a cross-side whisper is filtered.
    let out = session.chat(12, &chat(13, target, "group"));
    assert_eq!(recipients(&out), vec![11]);
    let rival = session
        .state()
        .seats
        .iter()
        .find(|seat| seat.peer == 13)
        .unwrap()
        .ship_id;
    assert!(session.chat(11, &chat(6, rival, "cross")).is_empty());
    // An unimplemented target is dropped, never broadcast.
    assert!(session.chat(11, &chat(14, -1, "none")).is_empty());
    // The relay re-encodes with the sender's own ship id.
    let out = session.chat(11, &chat(5, -1, "trailing   "));
    let body = &out[0].messages[0];
    assert_eq!(i16::from_le_bytes([body[8], body[9]]), target);
}

#[test]
fn chat_budget_paid_unpaid_and_refill() {
    let mut session = session_with(SocialConfig {
        chat_budget_max: 20,
        chat_budget_cost: 20,
        chat_budget_refill: 5,
        ..SocialConfig::default()
    });
    seat(&mut session, THREE);
    // First paid chat: allowed, budget drops to 0.
    assert_eq!(session.chat(11, &chat(0, -1, "one")).len(), 3);
    assert_eq!(session.state().budgets, vec![(11, 0)]);
    // Second paid chat: denied (0 < 20), no packets, debt floored at -cost.
    assert!(session.chat(11, &chat(0, -1, "two")).is_empty());
    assert_eq!(session.state().budgets, vec![(11, -20)]);
    // GroupNoEcho is the native unpaid send: allowed only while budget >= 0,
    // and it changes nothing.
    assert!(session.chat(11, &chat(13, 12, "free")).is_empty());
    let _ = session.tick(1.0);
    assert_eq!(session.state().budgets, vec![(11, -15)]);
    let _ = session.tick(9.0);
    assert_eq!(session.state().budgets, vec![(11, -10)]);
    let _ = session.tick(17.0);
    assert_eq!(session.state().budgets, vec![(11, -5)]);
    let _ = session.tick(25.0);
    assert_eq!(session.state().budgets, vec![(11, 0)]);
    // Four refills restore the full cost and the next paid chat goes out.
    for now in [33.0, 41.0, 49.0, 57.0] {
        let _ = session.tick(now);
    }
    assert_eq!(session.state().budgets, vec![(11, 20)]);
    assert!(!session.chat(11, &chat(0, -1, "refilled")).is_empty());
}

#[test]
fn ballots_create_tie_and_deadline() {
    let mut session = session_with(SocialConfig::default());
    seat(&mut session, THREE);
    session.set_stage(2); // STAGE_STARTED (the ballot commands' gate)
    // Leader cannot mutiny: consumed silently.
    assert!(session.chat(11, &chat(5, -1, "#mutiny")).is_empty());
    // #resign creates ballot 0 on side 0 and announces it there.
    let out = session.chat(12, &chat(5, -1, "#resign"));
    assert_eq!(fmids(&out), vec![17, 17]);
    assert_eq!(recipients(&out), vec![11, 12]);
    let state = session.state();
    assert_eq!(state.ballots.len(), 1);
    assert_eq!(state.ballots[0].id, 0);
    assert_eq!(state.ballots[0].in_favor[0], 1); // the proposer's auto-yes
    assert_eq!(state.ballots[0].abstaining[0], 1);
    // The other voter opposes: 1 for / 1 against is a tie -> defeated as soon
    // as every vote is in.
    assert!(session.vote(11, 0, false).is_empty());
    let out = session.tick(30.0);
    assert_eq!(fmids(&out), vec![23, 23]); // verdict to side 0
    assert!(session.state().ballots.is_empty());
    // Strict expiry: a ballot with an abstainer stays pending at exactly the
    // deadline (`now > expiration`) and resolves one millisecond later.
    let out = session.chat(11, &chat(5, -1, "#draw"));
    assert_eq!(fmids(&out), vec![17, 17]);
    let _ = session.tick(60.0);
    assert_eq!(session.state().ballots.len(), 1);
    let out = session.tick(60.001);
    // Defeated/passed verdict + the offer announcement + the AcceptDraw BALLOT
    // to the real sides (side 0: two peers, side 1: one).
    assert_eq!(fmids(&out), vec![23, 23, 23, 23, 17, 17, 17]);
    assert_eq!(session.state().ballots.len(), 1); // the pending AcceptDraw
    assert_eq!(session.state().ballots[0].kind, 3);
}

#[test]
fn ready_propagates_to_the_start_countdown() {
    let mut session = session_with(SocialConfig::default());
    seat(&mut session, &[(11, 0, "Host"), (13, 1, "Rival")]);
    // One ready player readies side 0 (its only member): the whole-mission
    // relay then the aggregate TEAM_READY, both to the two peers.
    assert_eq!(fmids(&session.player_ready(11, true)), vec![45, 45, 46, 46]);
    // The second side's single player readies its side and every occupied side
    // is now ready -> the ready-up countdown begins (relay, TEAM_READY,
    // MISSION_STAGE, then the PING+SET_START_TIME countdown packet per peer).
    let out = session.player_ready(13, true);
    assert_eq!(fmids(&out), vec![45, 45, 46, 46, 37, 37, 35, 35]);
    assert_eq!(session.state().stage, 1); // STAGE_STARTING
    assert!(session.state().sides[1].ready);
}

#[test]
fn force_ready_is_leader_only() {
    let mut session = session_with(SocialConfig::default());
    seat(&mut session, &[(11, 0, "Host"), (12, 0, "Mate")]);
    // A teammate cannot force the side ready.
    assert!(session.force_team_ready(12, 0, true).is_empty());
    // A wrong side id is refused.
    assert!(session.force_team_ready(11, 1, true).is_empty());
    // The leader forces it: relay then the aggregate flip.
    let out = session.force_team_ready(11, 0, true);
    // Relay to both peers, TEAM_READY to both, then the ready-up countdown
    // (MISSION_STAGE + the PING-bearing countdown packet per peer).
    assert_eq!(fmids(&out), vec![47, 47, 46, 46, 37, 37, 35, 35]);
    assert!(session.state().sides[0].force_ready);
}

#[test]
fn moderation_boot_gates() {
    let mut session = session_with(SocialConfig::default());
    seat(&mut session, &[(11, 0, "Host"), (12, 0, "Mate")]);
    let mate = session
        .state()
        .seats
        .iter()
        .find(|seat| seat.peer == 12)
        .unwrap()
        .ship_id;
    // A non-leader's boot is refused (no packets).
    assert!(session.quit_mission(12, mate, 0, "").is_empty());
    // A leader's wrong reason is refused.
    assert!(session.quit_mission(11, mate, 8, "").is_empty());
    // An unknown ship is refused.
    assert!(session.quit_mission(11, 999, 0, "").is_empty());
    // The leader's boot: the leaver's notice, then the release relay.
    let out = session.quit_mission(11, mate, 0, "booted");
    assert_eq!(out[0].recipient, 12);
    // Leaver notice, the same-sector SHIP_DELETE(20) to the host, then the
    // release's whole-mission QUIT_MISSION(124).
    assert_eq!(fmids(&out), vec![124, 20, 124]);
    assert!(session.state().seats.iter().all(|seat| seat.peer != 12));
}

#[test]
fn moderation_ban_boots_a_lobby_player() {
    let mut session = session_with(SocialConfig::default());
    seat(&mut session, THREE);
    // A pending switch parks Mate in the team lobby (side -2).
    assert!(!session.auto_accept(13, false).is_empty());
    let _ = session.switch_side(12, 1);
    assert_eq!(
        session
            .state()
            .seats
            .iter()
            .find(|seat| seat.peer == 12)
            .unwrap()
            .side_id,
        -2
    );
    // A non-owner's #ban falls through to the chat relay.
    // Only the owner remains on side 0, so the relay reaches just them.
    assert_eq!(
        fmids(&session.chat(12, &chat(5, -1, "#ban Rival"))),
        vec![23]
    );
    // The owner's #ban boots the lobby player by name.
    let out = session.chat(11, &chat(5, -1, "#ban Mate"));
    assert_eq!(out[0].recipient, 12);
    assert!(fmids(&out).contains(&124));
    assert!(session.state().seats.iter().all(|seat| seat.peer != 12));
}

#[test]
fn accepted_command_relay_latches_then_relays() {
    let mut session = session_with(SocialConfig::default());
    seat(
        &mut session,
        &[(11, 0, "Host"), (12, 0, "Mate"), (13, 1, "Rival")],
    );
    let host = session
        .state()
        .seats
        .iter()
        .find(|seat| seat.peer == 11)
        .unwrap()
        .ship_id;
    session.set_accepted_command(host, 5, 1, 77);
    // The first observation only latches (native fires on a change).
    assert!(session.relay_sweep().is_empty());
    session.set_accepted_command(host, 3, 1, 77);
    let out = session.relay_sweep();
    // Side 0's other peer gets it; the commanded ship's own connection does not.
    assert_eq!(recipients(&out), vec![12]);
    assert_eq!(fmids(&out), vec![93]);
}
