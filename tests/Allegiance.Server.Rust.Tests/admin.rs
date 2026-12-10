//! RS-H65 — the admin and process plane (`service::admin*`).
//!
//! Unit coverage for the stdin console, the admin-cheat gate, the spectator
//! override, the skills latch and the process drain. The byte-level truth
//! against the unchanged C# server lives in `tools/rs-admin-oracle/`.

use allegiance_server::service::admin::cheats::{
    admin_name_matches, consume_secret_prefix, looks_like_secret_prefixed_command,
};
use allegiance_server::service::admin::console::{Stdin, USAGE};
use allegiance_server::service::admin::drain::{DRAIN_BUDGET_MS, Step, Trigger};
use allegiance_server::service::admin::spectate::ViewCluster;
use allegiance_server::service::admin::{Admin, console, drain, skills};
use allegiance_server::service::admin::{
    AdminCheatsConfig, Effects, Mission, Peer, Sector, Side, World,
};
use allegiance_server::service::directory::client::{Client, Response, Transport, TransportError};

const T0: i64 = 1_796_839_200_000; // 2026-12-09T18:00:00Z

fn world() -> World<'static> {
    World {
        peers: &[],
        missions: &[],
        local_training: false,
    }
}

fn mission() -> Mission {
    Mission {
        name: "duel.alr".to_owned(),
        stage: "NotStarted".to_owned(),
        sides: vec![Side {
            id: 0,
            name: "Alpha".to_owned(),
        }],
        sectors: vec![
            Sector {
                id: 1,
                name: "home".to_owned(),
            },
            Sector {
                id: 7,
                name: "gate".to_owned(),
            },
        ],
        not_started: true,
    }
}

fn peer(id: u32, name: &str, ship: i16) -> Peer {
    Peer {
        id,
        name: name.to_owned(),
        ship_id: ship,
        side_id: 0,
        side_name: "Alpha".to_owned(),
        station_id: None,
        aboard: false,
        dead: false,
        mission: Some(0),
        sector_id: Some(1),
        sector_name: "home".to_owned(),
        pending: false,
        loopback: false,
        harness: false,
    }
}

fn cheats_cfg() -> AdminCheatsConfig {
    AdminCheatsConfig {
        enabled: true,
        allow_names: vec!["Admin".to_owned()],
        secret: Some("synthetic-secret".to_owned()),
    }
}

// ── console ────────────────────────────────────────────────────────────────

#[test]
fn console_unknown_and_malformed_never_echo_input() {
    let mut console = console::Console::new(T0, Default::default());
    // A credential pasted at the prompt must never be echoed back.
    console.request("pasted-credential 12345");
    let mut effects = Effects::default();
    console.process(&world(), &console::Status::default(), T0, &mut effects);
    assert_eq!(effects.console, vec![USAGE.to_owned()]);
}

#[test]
fn console_oversize_line_is_question_mark_and_queue_is_bounded() {
    let mut console = console::Console::new(T0, Default::default());
    let long = "a".repeat(1025);
    assert!(console.request(&long));
    // The queue rejects when full (64), immediately.
    for _ in 0..64 {
        console.request("help");
    }
    assert!(!console.request("help"));
    let mut effects = Effects::default();
    // 8 commands per pass; the first is the oversize "?" → usage, then help.
    console.process(&world(), &console::Status::default(), T0, &mut effects);
    assert_eq!(effects.console.len(), 8);
    assert!(effects.console.iter().all(|line| line == USAGE));
    // The queue holds the rest.
    let mut drained = 0;
    while console.request("help") {
        drained += 1;
        if drained > 1000 {
            panic!("queue never drained");
        }
    }
}

#[test]
fn console_chat_ring_alerts_and_redaction() {
    let mut console = console::Console::new(
        T0,
        allegiance_server::service::admin::SecretSources {
            moderator_accounts: vec!["mod-secret".to_owned()],
            admin_secret: Some("hunter2-secret".to_owned()),
            harness_secret: None,
            bot_secret: None,
        },
    );
    // A CHAT_ADMIN target alerts even while the ring is off; ordinary chat is
    // dropped while disabled.
    let m = mission();
    let static_world_owned = Box::leak(vec![m].into_boxed_slice());
    let w = World {
        peers: &[],
        missions: static_world_owned,
        local_training: false,
    };
    let mut effects = Effects::default();
    console.observe_chat(
        Some(0),
        &w,
        Some("Admin"),
        allegiance_server::service::admin::CHAT_ADMIN,
        -1,
        "alert: hunter2-secret and mod-secret leaked",
        T0,
        &mut effects,
    );
    assert_eq!(effects.console.len(), 1);
    let line = &effects.console[0];
    assert!(line.starts_with("[admin-alert] "), "{line}");
    assert!(
        line.contains("message='alert: [redacted] and [redacted] leaked'"),
        "{line}"
    );
    assert!(
        line.contains("game='duel.alr' sender='Admin' target=2 recipient=-1"),
        "{line}"
    );
    // The ring stayed empty (chat off).
    console.request("chat 20");
    effects = Effects::default();
    console.process(&w, &console::Status::default(), T0 + 1500, &mut effects);
    assert!(
        effects
            .console
            .iter()
            .any(|l| l == "[console] chat history=0 retained=0 enabled=False")
    );
    // Enable: entries ring and print, oldest first.
    console.request("chat on");
    effects = Effects::default();
    console.process(&w, &console::Status::default(), T0, &mut effects);
    assert!(
        effects
            .console
            .iter()
            .any(|l| l == "[console] chat=on capacity=200")
    );
    console.observe_chat(
        Some(0),
        &w,
        None,
        allegiance_server::service::admin::CHAT_EVERYONE,
        -1,
        "hello",
        T0 + 1000,
        &mut effects,
    );
    assert!(
        effects
            .console
            .iter()
            .any(|l| l.starts_with("[admin-chat] "))
    );
    console.request("chat 1");
    effects = Effects::default();
    console.process(&w, &console::Status::default(), T0, &mut effects);
    let history: Vec<_> = effects
        .console
        .iter()
        .filter(|l| l.starts_with("[admin-chat]"))
        .collect();
    assert_eq!(history.len(), 1);
}

#[test]
fn console_players_and_status_text() {
    let missions = Box::leak(vec![mission()].into_boxed_slice());
    let peers: Vec<Peer> = vec![
        Peer {
            id: 100,
            name: "Cmdr Smith".to_owned(),
            ship_id: 5,
            side_id: 0,
            side_name: "Alpha".to_owned(),
            station_id: None,
            aboard: false,
            dead: false,
            mission: Some(0),
            sector_id: Some(1),
            sector_name: "home".to_owned(),
            pending: false,
            loopback: true,
            harness: false,
        },
        Peer {
            id: 101,
            name: "Pending Pat".to_owned(),
            ship_id: 6,
            side_id: -2,
            side_name: String::new(),
            station_id: None,
            aboard: false,
            dead: false,
            mission: Some(0),
            sector_id: None,
            sector_name: String::new(),
            pending: true,
            loopback: false,
            harness: false,
        },
    ];
    let peers: &'static [Peer] = Box::leak(peers.into_boxed_slice());
    let w = World {
        peers,
        missions,
        local_training: false,
    };
    let mut console = console::Console::new(T0, Default::default());
    console.request("players");
    console.request("status");
    let mut effects = Effects::default();
    console.process(
        &w,
        &console::Status {
            connections: 1,
            ticks: 42,
            overruns: 0,
            packets_out: 7,
            bytes_out: 99,
            timeouts: 0,
        },
        T0 + 2500,
        &mut effects,
    );
    assert_eq!(effects.console[0], "[console] players=2 (id=ship/user id)");
    assert_eq!(
        effects.console[1],
        "[player] id=5 peer=100 name='Cmdr Smith' game='duel.alr' team='Alpha' sector='home' state=flying"
    );
    assert_eq!(
        effects.console[2],
        "[player] id=6 peer=101 name='Pending Pat' game='duel.alr' team='lobby' sector='' state=side-select"
    );
    assert_eq!(
        effects.console[3],
        "[console] status connections=1 players=2 seated=1 missions=1 uptime=2.5s \
         ticks=42 overruns=0 packetsOut=7 bytesOut=99 timeouts=0"
    );
    assert_eq!(
        effects.console[4],
        "[console] game='duel.alr' stage=NotStarted"
    );
}

#[test]
fn console_boot_emits_quit_mission_and_no_player_line() {
    let missions = Box::leak(vec![mission()].into_boxed_slice());
    let peers: &'static [Peer] = Box::leak(vec![peer(100, "Admin", 5)].into_boxed_slice());
    let w = World {
        peers,
        missions,
        local_training: false,
    };
    let mut console = console::Console::new(T0, Default::default());
    console.request("boot 5");
    console.request("boot 99");
    let mut effects = Effects::default();
    console.process(&w, &console::Status::default(), T0, &mut effects);
    assert_eq!(effects.booted, vec![100]);
    assert_eq!(
        effects.console,
        vec!["[console] boot id=5", "[console] no player id=99"]
    );
    // QUIT_MISSION(124): the reason is AdminBooted = 2 at fixed offset 12.
    let frame = &effects.frames[0];
    assert_eq!(frame.peer, 100);
    let bytes = &frame.bytes;
    assert_eq!(u16::from_le_bytes([bytes[2], bytes[3]]), 124);
    assert_eq!(
        i32::from_le_bytes([bytes[12], bytes[13], bytes[14], bytes[15]]),
        2
    );
}

#[test]
fn stdin_reader_drops_cr_flushes_eof_and_marks_oversize() {
    let mut stdin = Stdin::default();
    assert_eq!(stdin.feed(b'h'), None);
    assert_eq!(stdin.feed(b'i'), None);
    assert_eq!(stdin.feed(b'\r'), None);
    assert_eq!(stdin.feed(b'\n').as_deref(), Some("hi"));
    // EOF flushes the partial line; an oversize line arrives as "?".
    for b in b"tail" {
        assert_eq!(stdin.feed(*b), None);
    }
    assert_eq!(stdin.eof().as_deref(), Some("tail"));
    assert_eq!(stdin.eof(), None);
    let mut stdin = Stdin::default();
    for _ in 0..1025 {
        stdin.feed(b'x');
    }
    assert_eq!(stdin.feed(b'\n').as_deref(), Some("?"));
}

#[test]
fn override_tech_accepts_and_refuses() {
    let missions = Box::leak(vec![mission()].into_boxed_slice());
    let w = World {
        peers: &[],
        missions,
        local_training: false,
    };
    let mut console = console::Console::new(T0, Default::default());
    console.request("override-tech 0 0 12 on");
    console.request("override-tech 0 6 12 on"); // side cap (c_cSidesMax = 6)
    console.request("override-tech 0 0 400 on"); // bit cap (50 bytes * 8)
    console.request("override-tech 0 0 -1 on");
    console.request("override-tech 3 0 0 on"); // no such game
    console.request("override-tech 0 zero 0 on");
    let mut effects = Effects::default();
    console.process(&w, &console::Status::default(), T0, &mut effects);
    assert_eq!(
        effects.console[0],
        "[console] override-tech game=0 side=0 bit=12 on accepted"
    );
    assert_eq!(
        effects.console[1],
        "[console] override-tech game=0 side=6 bit=12 on refused"
    );
    assert_eq!(
        effects.console[2],
        "[console] override-tech game=0 side=0 bit=400 on refused"
    );
    assert_eq!(
        effects.console[3],
        "[console] override-tech game=0 side=0 bit=-1 on refused"
    );
    assert_eq!(effects.console[4], USAGE);
    assert_eq!(effects.console[5], USAGE);
    assert_eq!(
        console
            .tech_overrides()
            .get(&0)
            .and_then(|m| m.get(&(0, 12)))
            .copied(),
        Some(true)
    );
}

// ── cheats ─────────────────────────────────────────────────────────────────

#[test]
fn name_matching_and_secret_prefix() {
    assert!(admin_name_matches("Admin", "admin"));
    assert!(admin_name_matches("mcp-*", "mcp-b12-3456"));
    assert!(!admin_name_matches("mcp-*", "xcv-mcp-b1"));
    assert!(!admin_name_matches("", "Admin"));
    assert!(!admin_name_matches("Admin", ""));

    assert_eq!(
        consume_secret_prefix(Some("sec"), "sec relocate 1 2 3 4 5"),
        Some("relocate 1 2 3 4 5")
    );
    assert_eq!(consume_secret_prefix(Some("sec"), "sec"), Some(""));
    assert_eq!(consume_secret_prefix(Some("sec"), "  sec  x "), Some("x"));
    assert_eq!(consume_secret_prefix(Some("sec"), "wrong relocate"), None);
    assert_eq!(consume_secret_prefix(None, "sec relocate"), None);

    assert!(looks_like_secret_prefixed_command("nope relocate 1"));
    assert!(looks_like_secret_prefixed_command("nope timescale 0.5"));
    assert!(looks_like_secret_prefixed_command("nope egress"));
    assert!(!looks_like_secret_prefixed_command("relocate now")); // first token, not a bearer
    assert!(!looks_like_secret_prefixed_command("nope fly away"));
}

#[test]
fn unauthorized_cheat_falls_through_and_guess_is_counted() {
    let missions = Box::leak(vec![mission()].into_boxed_slice());
    let peers: &'static [Peer] =
        Box::leak(vec![peer(100, "Admin", 5), peer(101, "Mallory", 6)].into_boxed_slice());
    let w = World {
        peers,
        missions,
        local_training: false,
    };
    let mut admin = Admin::<Never>::new(T0, Default::default(), cheats_cfg(), Default::default());
    // Unauthorized (no bearer, not loopback): the line is ordinary chat.
    let (outcome, effects) = admin.chat(&w.peer(100).unwrap().clone(), &w, "relocate 5 7 1 2 3");
    assert!(!outcome.consumed);
    assert!(effects.frames.is_empty());
    // An allow-listed name with a WRONG bearer in front of a cheat token is a
    // guess: counted, still not consumed below the cap.
    let (outcome, effects) = admin.chat(
        &w.peer(100).unwrap().clone(),
        &w,
        "wrong relocate 5 7 1 2 3",
    );
    assert!(outcome.guessed);
    assert!(!outcome.consumed);
    assert_eq!(effects.guess_failures, vec![100]);
    // A non-allow-listed peer is never even considered: no counting.
    let (outcome, _) = admin.chat(
        &w.peer(101).unwrap().clone(),
        &w,
        "wrong relocate 5 7 1 2 3",
    );
    assert!(!outcome.guessed && !outcome.consumed);
    // The correct bearer bootstraps authentication and consumes the line.
    let (outcome, effects) = admin.chat(
        &w.peer(100).unwrap().clone(),
        &w,
        "synthetic-secret relocate 5 7 10 20 30",
    );
    assert!(outcome.bootstrap && outcome.consumed);
    assert_eq!(effects.guess_successes, vec![100]);
    let relocation = effects.relocations.first().expect("relocation");
    assert_eq!(
        (
            relocation.sector_id,
            relocation.x,
            relocation.y,
            relocation.z
        ),
        (7, 10.0, 20.0, 30.0)
    );
    // The reply is an individual no-filter chat to the sender.
    assert!(!effects.frames.is_empty());
    // After authentication the secret need not be repeated.
    let (outcome, _) = admin.chat(&w.peer(100).unwrap().clone(), &w, "relocate 5 1 0 0 0");
    assert!(outcome.consumed);
}

#[test]
fn relocate_ownership_and_grounded_gates() {
    let missions = Box::leak(vec![mission()].into_boxed_slice());
    let mut bot = peer(200, "mcp-b1", 9);
    bot.harness = true;
    let mut dead = peer(201, "mcp-dead", 10);
    dead.harness = true;
    dead.dead = true;
    let mut docked = peer(202, "mcp-docked", 11);
    docked.harness = true;
    docked.station_id = Some(24465);
    let mut lobby = peer(203, "mcp-lobby", 12);
    lobby.harness = true;
    lobby.side_id = -2;
    let stranger = peer(204, "Stranger Sam", 13);
    let peers: &'static [Peer] = Box::leak(
        vec![peer(100, "Admin", 5), bot, dead, docked, lobby, stranger].into_boxed_slice(),
    );
    let w = World {
        peers,
        missions,
        local_training: false,
    };
    let mut admin = Admin::<Never>::new(T0, Default::default(), cheats_cfg(), Default::default());
    let sender = w.peer(100).unwrap().clone();
    // Authenticate the secret-bearing session first (P602 bootstrap).
    let (outcome, _) = admin.chat(&sender, &w, "synthetic-secret");
    assert!(outcome.bootstrap);
    // The bot: authorized via the harness grant.
    let (_, effects) = admin.chat(&sender, &w, "relocate 9 7 1 1 1");
    assert!(effects.relocations.len() == 1);
    // A stranger's ship: refused, still consumed.
    let (outcome, effects) = admin.chat(&sender, &w, "relocate 13 7 1 1 1");
    assert!(outcome.consumed && effects.relocations.is_empty());
    assert_eq!(
        outcome.replies[0],
        "relocate: ship 13 is not a ship you control or launched (not your own, and not an MCP-harness bot) — refused"
    );
    // Dead: refused.
    let (outcome, _) = admin.chat(&sender, &w, "relocate 10 7 1 1 1");
    assert_eq!(
        outcome.replies[0],
        "relocate: ship 10 is dead — cannot relocate, only a flying ship can be moved"
    );
    // Docked: allowed, dock cleared with the move.
    let (_, effects) = admin.chat(&sender, &w, "relocate 11 7 1 1 1");
    assert_eq!(effects.dock_cleared, vec![11]);
    assert_eq!(effects.relocations.len(), 1);
    // Team lobby: refused.
    let (outcome, _) = admin.chat(&sender, &w, "relocate 12 7 1 1 1");
    assert_eq!(
        outcome.replies[0],
        "relocate: ship 12 is in the team lobby (not on a side) — cannot relocate, only a flying ship can be moved"
    );
    // Missing sector / bad numbers / arity.
    let (outcome, _) = admin.chat(&sender, &w, "relocate 9 99 1 1 1");
    assert_eq!(outcome.replies[0], "relocate: no sector 99 in this mission");
    let (outcome, _) = admin.chat(&sender, &w, "relocate 9 7 x 1 1");
    assert_eq!(
        outcome.replies[0],
        "relocate: bad numbers — expected <shipId:int> <sectorId:int> <x> <y> <z> [fx fy fz]"
    );
    let (outcome, _) = admin.chat(&sender, &w, "relocate 9 7 1 1");
    assert_eq!(
        outcome.replies[0],
        "relocate: need <shipId> <sectorId> <x> <y> <z> [fx fy fz]"
    );
    let (outcome, _) = admin.chat(&sender, &w, "relocate 77 7 1 1 1");
    assert_eq!(outcome.replies[0], "relocate: no live peer ship 77");
}

#[test]
fn timescale_and_egress_cheats() {
    let missions = Box::leak(vec![mission()].into_boxed_slice());
    let peers: &'static [Peer] = Box::leak(vec![peer(100, "Admin", 5)].into_boxed_slice());
    let w = World {
        peers,
        missions,
        local_training: false,
    };
    let mut admin = Admin::<Never>::new(T0, Default::default(), cheats_cfg(), Default::default());
    let sender = w.peer(100).unwrap().clone();
    let (outcome, effects) = admin.chat(&sender, &w, "synthetic-secret timescale 0.5");
    assert!(outcome.consumed);
    assert_eq!(effects.timescale, Some(0.5));
    assert_eq!(
        outcome.replies[0],
        "sim.timeScale = 0.5 (world runs at 50 % speed); auto time dilation suspended (manual override)"
    );
    assert!(
        effects.console.contains(
            &"[timescale] MANUAL OVERRIDE -> sim.timeScale = 0.5 (auto time dilation suspended)"
                .to_owned()
        )
    );
    // Clamped to [0.1, 1.0].
    let (outcome, effects) = admin.chat(&sender, &w, "timescale 5");
    assert_eq!(effects.timescale, Some(1.0));
    assert_eq!(
        outcome.replies[0],
        "sim.timeScale = 1 (world runs at 100 % speed); auto time dilation suspended (manual override)"
    );
    let (outcome, _) = admin.chat(&sender, &w, "timescale 0.01");
    assert_eq!(
        outcome.replies[0],
        "sim.timeScale = 0.1 (world runs at 10 % speed); auto time dilation suspended (manual override)"
    );
    let (outcome, _) = admin.chat(&sender, &w, "timescale nope");
    assert_eq!(
        outcome.replies[0],
        "timescale: expected a number in [0.1,1] — got 'nope'"
    );
    // egress: consumed, console diagnostic.
    let (outcome, effects) = admin.chat(&sender, &w, "egress");
    assert!(outcome.consumed);
    assert!(effects
        .console
        .contains(&"[egress-by-type-table] no completed window; enable profiler and wait one report interval".to_owned()));
    // An unknown token from a privileged sender is ordinary chat.
    let (outcome, _) = admin.chat(&sender, &w, "gimme shields");
    assert!(!outcome.consumed);
}

#[test]
fn guess_cap_closes_and_consumes() {
    let missions = Box::leak(vec![mission()].into_boxed_slice());
    let peers: &'static [Peer] = Box::leak(vec![peer(100, "Admin", 5)].into_boxed_slice());
    let w = World {
        peers,
        missions,
        local_training: false,
    };
    let limits = allegiance_server::service::admin::cheats::GuessLimits {
        enabled: true,
        max_failures_per_connection: 2,
    };
    let mut admin = Admin::<Never>::new(T0, Default::default(), cheats_cfg(), limits);
    let sender = w.peer(100).unwrap().clone();
    let (o1, _) = admin.chat(&sender, &w, "bad relocate 5 1 0 0 0");
    assert!(!o1.closed && !o1.consumed);
    let (o2, effects) = admin.chat(&sender, &w, "bad relocate 5 1 0 0 0");
    assert!(o2.closed && o2.consumed);
    assert_eq!(effects.closes, vec![100]);
}

// ── spectate ───────────────────────────────────────────────────────────────

#[test]
fn spectator_gate_records_only_admins() {
    let missions = Box::leak(vec![mission()].into_boxed_slice());
    let mut admin_peer = peer(100, "Admin", 5);
    admin_peer.loopback = true;
    let mut player = peer(101, "Mallory", 6);
    player.loopback = false;
    let peers: &'static [Peer] = Box::leak(vec![admin_peer, player].into_boxed_slice());
    let w = World {
        peers,
        missions,
        local_training: false,
    };
    let mut admin = Admin::<Never>::new(T0, Default::default(), cheats_cfg(), Default::default());
    // A non-admin flying peer: ignored (native gate, no leak).
    assert_eq!(
        admin.view_cluster(101, 7, &w),
        ViewCluster::NotDockedIgnored
    );
    assert!(!admin.spectate.has_override(101));
    // The admin spectator (loopback, no secret presented yet — the secret IS
    // configured, so loopback alone is not enough; authenticate first).
    assert_eq!(
        admin.view_cluster(100, 7, &w),
        ViewCluster::NotDockedIgnored
    );
    let (outcome, _) = admin.chat(w.peer(100).unwrap(), &w, "synthetic-secret");
    assert!(outcome.bootstrap);
    assert_eq!(admin.view_cluster(100, 7, &w), ViewCluster::Recorded);
    assert!(admin.spectate.has_override(100));
    // A spoofed sector is refused; -1 clears.
    assert_eq!(
        admin.view_cluster(100, 99, &w),
        ViewCluster::NotDockedIgnored
    );
    assert_eq!(admin.view_cluster(100, -1, &w), ViewCluster::Cleared);
    assert!(!admin.spectate.has_override(100));
    // The broadcast decision: own sector without an override.
    assert_eq!(
        admin
            .spectate
            .broadcast_sector_for(100, Some(1), &w, None, Some(0)),
        Some(1)
    );
}

// ── skills ─────────────────────────────────────────────────────────────────

#[test]
fn skills_latch_coalesces() {
    let mut skills = skills::Skills::default();
    assert!(!skills.take());
    skills.request();
    skills.request();
    assert!(skills.take());
    assert!(!skills.take());
    let missions = Box::leak(vec![mission()].into_boxed_slice());
    let w = World {
        peers: &[],
        missions,
        local_training: false,
    };
    let mut admin = Admin::<Never>::new(
        T0,
        Default::default(),
        Default::default(),
        Default::default(),
    );
    admin.console.request("skills");
    let effects = admin.process(&w, &console::Status::default(), T0);
    assert!(!effects.skills_requested);
    assert!(admin.skills_pass());
    assert!(!admin.skills_pass());
}

// ── drain ──────────────────────────────────────────────────────────────────

/// A scripted transport for the drain tests (records, answers 204).
#[derive(Default)]
struct Recorder {
    deleted: Vec<String>,
}

impl Transport for Recorder {
    fn post_json(&mut self, _path: &str, _body: &[u8]) -> Result<Response, TransportError> {
        Ok(Response {
            status: 200,
            body: br#"{"id":"srv-1","token":"tok-1"}"#.to_vec(),
        })
    }
    fn delete(&mut self, path: &str) -> Result<Response, TransportError> {
        self.deleted.push(path.to_owned());
        Ok(Response {
            status: 204,
            body: vec![],
        })
    }
}

fn registered_client() -> Client<Recorder> {
    let mut client = Client::new(
        allegiance_server::service::directory::client::Settings {
            url: "http://127.0.0.1:1/".to_owned(),
            ..Default::default()
        },
        Default::default(),
        Recorder::default(),
    );
    // One register cycle so the client holds an id/token pair and the drain's
    // DELETE has a path (the recorder answers 200 with the pair).
    client.tick(T0, false);
    client
}

#[test]
fn drain_order_receipt_and_exit_code() {
    let mut drain: drain::Drain<Recorder> = drain::Drain::default();
    drain.client = Some(registered_client());
    assert!(drain.request(Trigger::Sigterm, T0));
    // The first trigger wins; later signals change nothing.
    assert!(!drain.request(Trigger::Sigint, T0 + 1));
    assert_eq!(drain.trigger(), Some(Trigger::Sigterm));
    assert_eq!(drain.deadline_ms(), Some(T0 + DRAIN_BUDGET_MS));
    assert!(!drain.past_deadline(T0 + DRAIN_BUDGET_MS));
    assert!(drain.past_deadline(T0 + DRAIN_BUDGET_MS + 1));
    let mut effects = Effects::default();
    drain.run(&[100, 101], 42, 1, &mut effects);
    assert_eq!(
        drain.steps,
        vec![Step::Deregister, Step::PeerCleanup, Step::Receipt]
    );
    assert_eq!(
        drain.deregister,
        Some(allegiance_server::service::directory::client::Outcome::Deleted)
    );
    let deleted = drain
        .client
        .as_mut()
        .unwrap()
        .transport_mut()
        .deleted
        .clone();
    assert_eq!(deleted, vec!["/api/servers/srv-1?token=tok-1"]);
    assert_eq!(
        effects.console.last().unwrap(),
        "[shutdown] clean: 42 ticks, 1 overruns"
    );
    // Idempotent: a second run does nothing.
    let before = effects.console.len();
    drain.run(&[], 0, 0, &mut effects);
    assert_eq!(effects.console.len(), before);
    assert_eq!(drain::EXIT_CODE, 0);
}

#[test]
fn drain_without_a_lobby_makes_no_request() {
    let mut drain: drain::Drain<Recorder> = drain::Drain::default();
    assert!(drain.request(Trigger::StdinEof, T0));
    let mut effects = Effects::default();
    drain.run(&[], 0, 0, &mut effects);
    assert_eq!(drain.deregister, None);
    assert_eq!(
        effects.console.last().unwrap(),
        "[shutdown] clean: 0 ticks, 0 overruns"
    );
}

/// A transport placeholder for the lobby-less tests (never called: no lobby
/// is configured, so the drain's DELETE step is a no-op).
#[derive(Default)]
pub struct Never;
impl Transport for Never {
    fn post_json(&mut self, _: &str, _: &[u8]) -> Result<Response, TransportError> {
        unreachable!("no lobby configured")
    }
    fn delete(&mut self, _: &str) -> Result<Response, TransportError> {
        unreachable!("no lobby configured")
    }
}
