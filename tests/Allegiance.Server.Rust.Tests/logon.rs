// RS-H34 unit tests: the credential-guess guard's counting/doubling/expiry
// rules, the pure policy gates, the ping reply throttle, and the LOGONREQ
// admission matrix (every refusal class the engine can send, the welcome burst
// order, the bounded re-ack, ship-id allocation, replacement, graceful leave
// and disconnect cleanup) on the injected clock.

use allegiance_server::service::identity::bind::{Config as BindConfig, IdentityConfig};
use allegiance_server::session::logon::admission::{
    self, Config, DPR_BAD_PASSWORD, DPR_NO_MISSION, DPR_SERVER_PAUSED, MapRecord, Mission,
    QSR_DUPLICATE_LOCAL_LOGON, QSR_LINK_DEAD, QSR_QUIT, Request, Session, Side,
};
use allegiance_server::session::logon::guard::{Guard, Limits};
use allegiance_server::session::logon::ping::PingThrottle;
use allegiance_server::session::logon::policy;
use allegiance_server::wire::frame::Frame;

fn fmid_of(packet: &[u8]) -> u16 {
    Frame::unpack(packet).unwrap().header(0).unwrap().fmid
}

fn fmids(frames: &[Vec<u8>]) -> Vec<u16> {
    frames.iter().map(|frame| fmid_of(frame)).collect()
}

fn ack_of(packet: &[u8]) -> allegiance_server::wire::messages_001_035::LogonAck<'_> {
    let frame = Frame::unpack(packet).unwrap();
    allegiance_server::wire::messages_001_035::LogonAck::decode(frame.messages().next().unwrap())
        .unwrap()
}

fn sides() -> Vec<Side> {
    vec![
        Side {
            id: 0,
            civ_id: 1,
            name: "Alpha".into(),
            color_bits: [0x3f00_0000, 0x3f00_0000, 0x3f00_0000, 0x3f80_0000],
        },
        Side {
            id: 1,
            civ_id: 3,
            name: "Bravo".into(),
            color_bits: [0x3f00_0000, 0x3f00_0000, 0x3f00_0000, 0x3f80_0000],
        },
    ]
}

fn config() -> Config {
    Config {
        missions: vec![Mission {
            cookie: 1001,
            over: false,
            password: String::new(),
            sides: sides(),
            squad_game: false,
        }],
        maps: vec![MapRecord {
            file_name: "XXV_simple.igc".into(),
            friendly_name: "Simple".into(),
            teams: 2,
        }],
        ..Config::default()
    }
}

fn request(name: &str) -> Request {
    Request {
        peer: 11,
        character_name: Some(name.into()),
        dw_cookie: u32::MAX,
        fedsrv_ver: admission::MSG_VER,
        crc_file_list: -1,
        time: 100,
        ..Request::default()
    }
}

// ── the guard ───────────────────────────────────────────────────────────────

#[test]
fn guard_closes_the_connection_on_the_configured_failure() {
    let mut guard = Guard::new(Limits::default());
    for expected_close in [false, false, true] {
        let failure = guard.record_failure(7, "10.0.0.7", 1.0);
        assert_eq!(failure.close_connection, expected_close);
    }
    assert!(guard.connection_exhausted(7));
    assert!(guard.is_locked_out(7, "10.0.0.7", 1.0));
    // Another connection from the same address is still inside the window.
    assert!(!guard.is_locked_out(8, "10.0.0.7", 1.0));
    // A correct credential clears the CONNECTION dimension, never the address.
    guard.record_success(7);
    assert!(!guard.connection_exhausted(7));
}

#[test]
fn guard_backs_off_the_address_with_doubling_and_the_ceiling() {
    let limits = Limits {
        failures_per_window: 2,
        base_lockout_seconds: 15.0,
        max_lockout_seconds: 40.0,
        ..Limits::default()
    };
    let mut guard = Guard::new(limits);
    assert!(!guard.record_failure(1, "addr", 0.0).locked_out);
    let first = guard.record_failure(1, "addr", 0.0);
    assert!(first.locked_out);
    assert_eq!(first.lockout_seconds, 15.0);
    assert_eq!(guard.lockout_remaining("addr", 5.0), 10.0);
    // Inside the window: a second burst doubles, capped at the ceiling.
    assert!(!guard.record_failure(2, "addr", 16.0).locked_out);
    let second = guard.record_failure(2, "addr", 16.0);
    assert_eq!(second.lockout_seconds, 30.0); // 15 * 2
    assert!(!guard.record_failure(3, "addr", 47.0).locked_out);
    let third = guard.record_failure(3, "addr", 47.0);
    assert_eq!(third.lockout_seconds, 40.0); // 60 capped at 40
    // A whole clean window past the last failure/back-off restarts at the base.
    guard.record_failure(4, "addr", 47.0 + 40.0 + 61.0);
    let reset = guard.record_failure(4, "addr", 47.0 + 40.0 + 61.0);
    assert_eq!(reset.lockout_seconds, 15.0);
}

#[test]
fn guard_window_expiry_and_bounded_table() {
    let limits = Limits {
        window_seconds: 60.0,
        failures_per_window: 3,
        max_tracked_addresses: 2,
        ..Limits::default()
    };
    let mut guard = Guard::new(limits);
    guard.record_failure(1, "a", 0.0);
    guard.record_failure(1, "b", 0.0);
    // The window fell off: the address's count restarts instead of tripping.
    assert!(!guard.record_failure(1, "a", 61.0).locked_out);
    assert_eq!(guard.tracked_addresses(), 2);
    // The table is full and the new address forces an eviction.
    guard.record_failure(1, "c", 61.0);
    assert_eq!(guard.tracked_addresses(), 2);
    assert!(guard.evicted_addresses() >= 1);
    assert!(guard.address_state("a").is_none() || guard.address_state("b").is_none());
}

#[test]
fn guard_disabled_is_the_native_unthrottled_path() {
    let mut guard = Guard::new(Limits {
        enabled: false,
        ..Limits::default()
    });
    for _ in 0..10 {
        let failure = guard.record_failure(1, "addr", 0.0);
        assert!(!failure.close_connection && !failure.locked_out);
    }
    assert!(!guard.is_locked_out(1, "addr", 0.0));
    assert!(
        Limits {
            max_failures_per_connection: 0,
            ..Limits::default()
        }
        .validate()
        .is_err()
    );
}

// ── the pure policy gates ───────────────────────────────────────────────────

#[test]
fn name_policy_matches_the_csharp_predicate() {
    assert!(!policy::illegal_name("Pilot"));
    assert!(!policy::illegal_name(&"a".repeat(24)));
    assert!(policy::illegal_name(&"a".repeat(25)));
    assert!(policy::illegal_name("pi\u{7}lot"));
    assert!(policy::illegal_name("zero\u{200b}width"));
    assert!(!policy::illegal_name("é"));
}

#[test]
fn file_list_gate_and_refusal_texts() {
    use policy::{FILE_LIST_UNKNOWN, file_list_accepted, file_list_failure};
    assert!(file_list_accepted(0, false, Some(7)));
    assert!(!file_list_accepted(FILE_LIST_UNKNOWN, true, None));
    assert!(file_list_accepted(7, true, None));
    assert!(!file_list_accepted(8, true, Some(7)));
    assert!(file_list_failure(FILE_LIST_UNKNOWN).contains("did not report"));
    assert!(file_list_failure(8).contains("do not match"));
}

#[test]
fn client_version_gate_ordering() {
    use policy::{VersionGate, check_client_version};
    assert_eq!(check_client_version(None, None), VersionGate::Accepted);
    assert_eq!(
        check_client_version(Some("2.0.0"), Some("2.0.0")),
        VersionGate::Accepted
    );
    assert_eq!(
        check_client_version(Some("v2.0.1"), Some("2.0.0")),
        VersionGate::Accepted
    );
    assert_eq!(
        check_client_version(Some("1.9.9"), Some("2.0.0")),
        VersionGate::TooOld
    );
    assert_eq!(
        check_client_version(Some("2.0"), Some("2.0.0")),
        VersionGate::TooOld
    );
    assert_eq!(
        check_client_version(Some("  "), Some("2.0.0")),
        VersionGate::Missing
    );
    assert_eq!(
        check_client_version(None, Some("2.0.0")),
        VersionGate::Missing
    );
    // Unparsable versions never count as older (fail-safe, .NET TryParse).
    assert_eq!(
        check_client_version(Some("garbage"), Some("2.0.0")),
        VersionGate::Accepted
    );
}

// ── the ping throttle ───────────────────────────────────────────────────────

#[test]
fn ping_throttle_edges_and_deadline() {
    let mut ping = PingThrottle::new(1000);
    assert!(ping.should_answer(1, 500));
    assert_eq!(ping.next_reply_ms(1), Some(1500));
    assert!(!ping.should_answer(1, 1499));
    assert!(ping.should_answer(1, 1500)); // exactly at the interval answers
    assert!(ping.should_answer(2, 1500)); // a different peer is independent
    assert_eq!((ping.answered(), ping.throttled()), (3, 1));
    assert_eq!(ping.next_reply_ms(1), Some(2500));
}

// ── the admission matrix ────────────────────────────────────────────────────

#[test]
fn validated_standalone_logon_sends_the_welcome_burst_in_order() {
    let mut session = Session::new(config());
    session.peer_joined(11, 0);
    let outcome = session.logon(0, &request("Pilot"));
    assert!(outcome.ack.as_ref().unwrap().validated);
    assert_eq!(outcome.ack.as_ref().unwrap().reason, "Pilot");
    assert_eq!(outcome.ack.as_ref().unwrap().time_server, 101);
    assert_eq!(outcome.ack.as_ref().unwrap().ship_id, 8096);
    assert_eq!(outcome.ship_id, Some(8096));
    // LOGONACK, STATIC_MAPINFO, SIDE_ROSTER — the C# send order.
    assert_eq!(fmids(&outcome.frames), vec![2, 11, 211]);
    let ack = ack_of(&outcome.frames[0]);
    assert!(ack.f_validated && !ack.f_retry && ack.cookie == 0);
    // The pending hold, ship reservation and standalone id.
    let snapshot = session.snapshot(11, 0);
    assert_eq!(snapshot.pending.as_ref().unwrap().ship_id, 8096);
    assert_eq!(snapshot.pending.as_ref().unwrap().reack_deadline_ms, 1000);
    assert_eq!(snapshot.standalone_id, Some(1));
    assert_eq!(snapshot.pre_logon_deadline_ms, None); // retired by the logon
}

#[test]
fn wrong_client_version_is_the_nonnative_nack() {
    let mut session = Session::new(config());
    let mut bad = request("Pilot");
    bad.fedsrv_ver = admission::MSG_VER - 1;
    let outcome = session.logon(0, &bad);
    assert!(!outcome.ack.as_ref().unwrap().validated);
    assert_eq!(outcome.ack.as_ref().unwrap().reason, "wrong client version");
    assert_eq!(outcome.ship_id, None);
    assert_eq!(fmids(&outcome.frames), vec![2]);
    assert!(session.snapshot(11, 0).pending.is_none());
}

#[test]
fn illegal_name_is_dropped_without_a_reply() {
    let mut session = Session::new(config());
    let outcome = session.logon(0, &request(&"x".repeat(25)));
    assert!(outcome.frames.is_empty());
    assert!(outcome.ack.is_none());
    // A control character is refused the same way.
    assert!(session.logon(0, &request("bad\u{1}name")).frames.is_empty());
}

#[test]
fn duplicate_logon_from_a_pending_peer_reacks_then_suppresses() {
    let mut session = Session::new(config());
    session.logon(0, &request("Pilot"));
    // 500 ms later: inside the 1 s retry interval — no reply, no new id.
    let suppressed = session.logon(500, &request("Pilot"));
    assert!(suppressed.frames.is_empty());
    // 1 s after the first ack: the same LOGONACK and the roster, same ship id.
    let reack = session.logon(1000, &request("Pilot"));
    assert_eq!(fmids(&reack.frames), vec![2, 211]);
    assert_eq!(reack.ack.as_ref().unwrap().ship_id, 8096);
    assert_eq!(
        session.snapshot(11, 1000).pending.as_ref().unwrap().ship_id,
        8096
    );
}

#[test]
fn duplicate_name_in_the_mission_is_refused() {
    let mut session = Session::new(config());
    session.logon(0, &request("Pilot"));
    let mut second = request("pilot"); // case-insensitive, like C#
    second.peer = 12;
    let outcome = session.logon(0, &second);
    assert_eq!(
        outcome.ack.as_ref().unwrap().reason,
        "character name already in use in this mission"
    );
    assert_eq!(outcome.ship_id, None);
}

#[test]
fn always_refuse_duplicate_logons_and_reserved_callsigns() {
    let mut cfg = config();
    cfg.always_refuse_duplicate_logons = true;
    cfg.identity = BindConfig {
        identity: Some(IdentityConfig {
            issuer: "https://issuer.invalid".into(),
            public_key_file: "missing.pem".into(), // never read for a guest
            audience: "server-1".into(),
            allow_anonymous: true,
        }),
        enrollment_file: String::new(),
    };
    cfg.reserved_callsigns = vec!["pilot".into()];
    let mut session = Session::new(cfg);
    let outcome = session.logon(0, &request("Pilot"));
    assert_eq!(
        outcome.ack.as_ref().unwrap().reason,
        "that callsign is registered — sign in to use it"
    );
}

#[test]
fn file_and_version_gates_refuse_with_the_csharp_texts() {
    let mut cfg = config();
    cfg.require_file_list = true;
    cfg.expected_file_list_crc = Some(1234);
    cfg.minimum_client_version = Some("2.0.0".into());
    let mut session = Session::new(cfg);
    let mut bad_crc = request("Pilot");
    bad_crc.crc_file_list = 0;
    let outcome = session.logon(0, &bad_crc);
    assert!(
        outcome
            .ack
            .as_ref()
            .unwrap()
            .reason
            .contains("did not report")
    );
    let mut old = request("Pilot");
    old.crc_file_list = 1234;
    old.client_version = Some("1.0.0".into());
    let outcome = session.logon(0, &old);
    assert!(outcome.ack.as_ref().unwrap().reason.contains("older than"));
    // The client-version gate wins the failureReason priority.
    let mut both = request("Pilot");
    both.crc_file_list = 0;
    both.client_version = Some("1.0.0".into());
    let outcome = session.logon(0, &both);
    assert!(outcome.ack.as_ref().unwrap().reason.contains("older than"));
}

#[test]
fn mission_password_gate_emits_delpositionreq_and_counts_the_guess() {
    let mut cfg = config();
    cfg.missions[0].password = "pw".into();
    let mut session = Session::new(cfg);
    let mut wrong = request("Pilot");
    wrong.mission_password = Some("nope".into());
    let outcome = session.logon(0, &wrong);
    assert!(outcome.ack.as_ref().unwrap().validated);
    assert_eq!(fmids(&outcome.frames), vec![2, 11, 42]);
    let del = Frame::unpack(&outcome.frames[2]).unwrap();
    let refusal = allegiance_server::wire::messages_036_069::DelPositionReq::decode(
        del.messages().next().unwrap(),
    )
    .unwrap();
    assert_eq!(refusal.reason, DPR_BAD_PASSWORD);
    assert_eq!(refusal.side_id, -1);
    assert!(session.snapshot(11, 0).pending.is_none());
    assert_eq!(session.guard().connection_failures(11), 1);
    // The right password joins and clears the connection count.
    let mut right = request("Pilot");
    right.mission_password = Some("pw".into());
    let outcome = session.logon(0, &right);
    assert_eq!(fmids(&outcome.frames), vec![2, 11, 211]);
    assert_eq!(session.guard().connection_failures(11), 0);
}

#[test]
fn no_mission_and_over_mission_paths() {
    let mut cfg = config();
    cfg.missions.clear();
    let mut session = Session::new(cfg);
    let outcome = session.logon(0, &request("Pilot"));
    // Validated but nothing to join: no ship, no roster; the join still
    // answers DPR_NoMission (`Server.MissionCookies.cs:35-50`).
    assert!(outcome.ack.as_ref().unwrap().validated);
    assert_eq!(outcome.ship_id, None);
    assert_eq!(fmids(&outcome.frames), vec![2, 11, 42]);
    let del = Frame::unpack(&outcome.frames[2]).unwrap();
    let refusal = allegiance_server::wire::messages_036_069::DelPositionReq::decode(
        del.messages().next().unwrap(),
    )
    .unwrap();
    assert_eq!(refusal.reason, DPR_NO_MISSION);
    assert!(session.snapshot(11, 0).pending.is_none());

    let mut cfg = config();
    cfg.missions[0].over = true;
    let mut session = Session::new(cfg);
    let outcome = session.logon(0, &request("Pilot"));
    assert_eq!(outcome.ship_id, None);
    // No reservation for an over mission; the join sends DPR_ServerPaused.
    assert_eq!(fmids(&outcome.frames), vec![2, 11, 42]);
    let del = Frame::unpack(&outcome.frames[2]).unwrap();
    let refusal = allegiance_server::wire::messages_036_069::DelPositionReq::decode(
        del.messages().next().unwrap(),
    )
    .unwrap();
    assert_eq!(refusal.reason, DPR_SERVER_PAUSED);
    assert_eq!(session.guard().connection_failures(11), 0); // not a guess
}

#[test]
fn anonymous_guest_is_accepted_and_denied_by_config() {
    let mut cfg = config();
    cfg.identity = BindConfig {
        identity: Some(IdentityConfig {
            issuer: "https://issuer.invalid".into(),
            public_key_file: "missing.pem".into(),
            audience: "server-1".into(),
            allow_anonymous: false,
        }),
        enrollment_file: String::new(),
    };
    let mut session = Session::new(cfg);
    let outcome = session.logon(0, &request("Guest"));
    assert!(!outcome.ack.as_ref().unwrap().validated);
    assert_eq!(
        outcome.ack.as_ref().unwrap().reason,
        "this server requires lobby sign-in"
    );

    let mut cfg = config();
    cfg.identity = BindConfig {
        identity: Some(IdentityConfig {
            issuer: "https://issuer.invalid".into(),
            public_key_file: "missing.pem".into(),
            audience: "server-1".into(),
            allow_anonymous: true,
        }),
        enrollment_file: String::new(),
    };
    let mut session = Session::new(cfg);
    let outcome = session.logon(0, &request("Guest"));
    assert!(outcome.ack.as_ref().unwrap().validated);
}

#[test]
fn replacement_requires_the_same_account_and_emits_quit_mission_first() {
    // A verified predecessor: the identity store is seeded directly (the token
    // path is RS-H33's differential); the REPLACEMENT rules under test are the
    // logon handler's.
    let mut session = Session::new(config());
    session.binder_mut().peers.insert(
        10,
        allegiance_server::service::identity::bind::PeerIdentity {
            claims: seeded_claims("acct-1"),
            character_name: "Pilot".into(),
        },
    );
    session.logon(0, &seeded_request(10, "Pilot"));
    session.seat(10, 1001, 0);

    let mut second = seeded_request(11, "Pilot");
    second.peer = 11;
    session.binder_mut().peers.insert(
        11,
        allegiance_server::service::identity::bind::PeerIdentity {
            claims: seeded_claims("acct-1"),
            character_name: "Pilot".into(),
        },
    );
    let outcome = session.logon(1000, &second);
    assert!(outcome.ack.as_ref().unwrap().validated);
    // The old ship's QUIT_MISSION precedes the new welcome burst.
    assert_eq!(fmids(&outcome.frames), vec![124, 2, 11, 211]);
    let quit = Frame::unpack(&outcome.frames[0]).unwrap();
    let message = allegiance_server::wire::messages_113_166::QuitMission::decode(
        quit.messages().next().unwrap(),
    )
    .unwrap();
    assert_eq!(message.ship_id, 8096);
    assert_eq!(message.reason, QSR_DUPLICATE_LOCAL_LOGON);
    assert!(session.snapshot(10, 1000).seated.is_none());

    // A DIFFERENT account is a plain duplicate-name refusal, no replacement.
    let mut session = Session::new(config());
    session.binder_mut().peers.insert(
        10,
        allegiance_server::service::identity::bind::PeerIdentity {
            claims: seeded_claims("acct-1"),
            character_name: "Pilot".into(),
        },
    );
    session.logon(0, &seeded_request(10, "Pilot"));
    session.seat(10, 1001, 0);
    session.binder_mut().peers.insert(
        11,
        allegiance_server::service::identity::bind::PeerIdentity {
            claims: seeded_claims("acct-2"),
            character_name: "Pilot".into(),
        },
    );
    let outcome = session.logon(1000, &seeded_request(11, "Pilot"));
    assert_eq!(
        outcome.ack.as_ref().unwrap().reason,
        "character name already in use in this mission"
    );
    assert!(session.snapshot(10, 1000).seated.is_some());
}

fn seeded_claims(sub: &str) -> allegiance_server::service::identity::token::JoinIdentity {
    allegiance_server::service::identity::token::JoinIdentity {
        iss: "https://issuer.invalid".into(),
        aud: "server-1".into(),
        sub: sub.into(),
        callsign: "Pilot".into(),
        iat: 0,
        exp: i64::MAX / 2000,
        jti: format!("jti-{sub}"),
        squads: None,
    }
}

fn seeded_request(peer: u32, name: &str) -> Request {
    Request {
        peer,
        character_name: Some(name.into()),
        dw_cookie: u32::MAX,
        fedsrv_ver: admission::MSG_VER,
        crc_file_list: -1,
        time: 100,
        ..Request::default()
    }
}

#[test]
fn ship_ids_skip_live_reservations() {
    let mut session = Session::new(config());
    session.logon(0, &request("Pilot"));
    session.seat(11, 1001, 0);
    let mut second = request("Wingman");
    second.peer = 12;
    let outcome = session.logon(1000, &second);
    assert_eq!(outcome.ship_id, Some(8097));
}

#[test]
fn graceful_leave_and_disconnect_clean_the_connection() {
    let mut session = Session::new(config());
    session.logon(0, &request("Pilot"));
    // Leave during welcome: the LOGOFF echo alone, then the pending hold dies.
    assert_eq!(fmids(&session.leave(11, true)), vec![3]);
    assert!(session.snapshot(11, 0).pending.is_none());
    assert_eq!(session.guard().connection_failures(11), 0);

    // A seated peer's departure announces QUIT_MISSION to the mission's
    // survivors (the leaver is already out of the mission).
    let mut session = Session::new(config());
    session.logon(0, &request("Pilot"));
    session.seat(11, 1001, 0);
    assert_eq!(fmids(&session.leave(11, true)), vec![3]); // echo + no survivors
    assert!(session.snapshot(11, 0).seated.is_none());

    let mut session = Session::new(config());
    session.logon(0, &request("Alpha"));
    session.seat(11, 1001, 0);
    let mut second = request("Bravo");
    second.peer = 12;
    session.logon(1000, &second);
    session.seat(12, 1001, 1);
    let frames = session.leave(11, false);
    assert_eq!(fmids(&frames), vec![124]);
    let quit = Frame::unpack(&frames[0]).unwrap();
    let message = allegiance_server::wire::messages_113_166::QuitMission::decode(
        quit.messages().next().unwrap(),
    )
    .unwrap();
    assert_eq!(message.ship_id, 8096);
    assert_eq!(message.reason, QSR_LINK_DEAD);
    assert_eq!(QSR_QUIT, 8);
}

#[test]
fn reack_uses_the_stored_request_and_sends_no_map_info() {
    let mut session = Session::new(config());
    session.logon(0, &request("Pilot"));
    let mut different = request("Pilot");
    different.time = 999;
    different.fedsrv_ver = admission::MSG_VER - 1;
    // Still the SAME ack: the pending record carries the original request.
    let outcome = session.logon(1000, &different);
    assert_eq!(fmids(&outcome.frames), vec![2, 211]);
    assert_eq!(outcome.ack.as_ref().unwrap().time_server, 101);
    assert!(outcome.ack.as_ref().unwrap().validated);
}
