//! Real executable tests: EOF is command-stream completion, not cancellation;
//! SIGINT/SIGTERM perform the H65 drain. No in-process alternate server is used.
use allegiance_server::{
    server::credentials::Credentials,
    service::{
        admin::{Admin, AdminCheatsConfig, Peer, SecretSources, World},
        directory::client::HttpTransport,
    },
    session::logon::guard::Limits,
    wire::{frame, messages_001_035::LogonAck},
};
use std::{
    io::{BufRead, BufReader, Read, Write},
    net::{IpAddr, Ipv4Addr, TcpStream},
    path::{Path, PathBuf},
    process::{Child, Command, Stdio},
    sync::mpsc,
    thread,
    time::{Duration, Instant},
};

fn fixtures() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../tests/Allegiance.Server.Rust.Tests/fixtures/process")
}
struct Server {
    child: Child,
    lines: mpsc::Receiver<String>,
    port: u16,
}
impl Server {
    fn start(fixture: &str) -> Self {
        let mut child = Command::new(env!("CARGO_BIN_EXE_allegiance-server"))
            .args(["--process-fixture"])
            .arg(fixtures().join(fixture))
            .stdin(Stdio::null())
            .stdout(Stdio::piped())
            .stderr(Stdio::piped())
            .spawn()
            .unwrap();
        let stdout = child.stdout.take().unwrap();
        let (tx, rx) = mpsc::channel();
        thread::spawn(move || {
            for line in BufReader::new(stdout).lines() {
                if tx.send(line.unwrap()).is_err() {
                    break;
                }
            }
        });
        let line = rx
            .recv_timeout(Duration::from_secs(5))
            .expect("bounded readiness with /dev/null stdin");
        let port = line
            .strip_prefix("port=")
            .expect("TCP announcement")
            .parse()
            .unwrap();
        Self {
            child,
            lines: rx,
            port,
        }
    }
    fn stop(&mut self, signal: &str) -> String {
        assert!(
            Command::new("kill")
                .args([signal, &self.child.id().to_string()])
                .status()
                .unwrap()
                .success()
        );
        let start = Instant::now();
        let status = loop {
            if let Some(status) = self.child.try_wait().unwrap() {
                break status;
            }
            assert!(start.elapsed() < Duration::from_secs(8), "drain deadline");
            thread::sleep(Duration::from_millis(5));
        };
        assert!(status.success(), "clean signal exit: {status}");
        self.lines.try_iter().collect::<Vec<_>>().join("\n")
    }
}
impl Drop for Server {
    fn drop(&mut self) {
        if self.child.try_wait().ok().flatten().is_none() {
            let _ = self.child.kill();
            let _ = self.child.wait();
        }
    }
}
fn send(socket: &mut TcpStream, message: &[u8]) {
    let mut bytes = vec![0; frame::packed_len(&[message]).unwrap()];
    frame::pack_into(&[message], &mut bytes).unwrap();
    socket.write_all(&[2]).unwrap();
    socket
        .write_all(&(bytes.len() as u32).to_le_bytes())
        .unwrap();
    socket.write_all(&bytes).unwrap();
}
fn receive(socket: &mut TcpStream) -> Vec<Vec<u8>> {
    let mut header = [0u8; 5];
    socket.read_exact(&mut header).unwrap();
    assert_eq!(header[0], 2);
    let len = u32::from_le_bytes(header[1..].try_into().unwrap()) as usize;
    assert!(len < 65536);
    let mut bytes = vec![0; len];
    socket.read_exact(&mut bytes).unwrap();
    frame::Frame::unpack(&bytes)
        .unwrap()
        .messages()
        .map(<[u8]>::to_vec)
        .collect()
}
fn logon(socket: &mut TcpStream, name: &str, token: u32) {
    socket.write_all(&[1]).unwrap();
    socket
        .write_all(&(name.len() as u32).to_le_bytes())
        .unwrap();
    socket.write_all(name.as_bytes()).unwrap();
    // Independent literal native layout: Messages.h:36-51, MessageVersion.h:21.
    let mut msg = vec![0u8; 1128 + name.len() + 1 + if token == 0 { 0 } else { 8 }];
    let size = msg.len() as u16;
    msg[0..2].copy_from_slice(&size.to_le_bytes());
    msg[2..4].copy_from_slice(&1u16.to_le_bytes());
    msg[4..6].copy_from_slice(&1128u16.to_le_bytes());
    msg[6..8].copy_from_slice(&((name.len() + 1) as u16).to_le_bytes());
    msg[20..22].copy_from_slice(&216u16.to_le_bytes());
    msg[24..28].copy_from_slice(&100u32.to_le_bytes());
    msg[28..32].copy_from_slice(&u32::MAX.to_le_bytes());
    msg[32..36].copy_from_slice(&(-1i32).to_le_bytes());
    msg[1128..1128 + name.len()].copy_from_slice(name.as_bytes());
    if token != 0 {
        let start = msg.len() - 8;
        msg[start..start + 4].copy_from_slice(b"P883");
        msg[start + 4..].copy_from_slice(&token.to_le_bytes());
    }
    send(socket, &msg);
}
#[test]
fn dev_null_survives_logon_and_both_signals_drain() {
    for signal in ["-INT", "-TERM"] {
        let mut server = Server::start("logon.json");
        thread::sleep(Duration::from_millis(150));
        assert!(
            server.child.try_wait().unwrap().is_none(),
            "stdin EOF must not stop main"
        );
        let mut socket = TcpStream::connect(("127.0.0.1", server.port)).unwrap();
        socket
            .set_read_timeout(Some(Duration::from_secs(3)))
            .unwrap();
        logon(&mut socket, "Process Pilot", 0);
        let messages = receive(&mut socket);
        let ack = LogonAck::decode(&messages[0]).unwrap();
        assert!(ack.f_validated);
        let receipt = server.stop(signal);
        assert!(receipt.contains("[shutdown] clean:"), "{receipt}");
        println!("EOF_LIVE_LOGON_PASS signal={signal}; {receipt}");
    }
}
#[test]
fn same_seat_is_retained_across_real_tcp_socket_replacement() {
    let mut server = Server::start("process.json");
    let mut socket = TcpStream::connect(("127.0.0.1", server.port)).unwrap();
    socket
        .set_read_timeout(Some(Duration::from_secs(4)))
        .unwrap();
    logon(&mut socket, "Process Pilot", 0x69a00001);
    let messages = receive(&mut socket);
    let first = LogonAck::decode(&messages[0]).unwrap().ship_id;
    send(&mut socket, &[6, 0, 39, 0, 0, 0]);
    loop {
        if receive(&mut socket)
            .iter()
            .any(|m| m[2..4] == 128u16.to_le_bytes())
        {
            break;
        }
    }
    drop(socket);
    thread::sleep(Duration::from_millis(150));
    let mut socket = TcpStream::connect(("127.0.0.1", server.port)).unwrap();
    socket
        .set_read_timeout(Some(Duration::from_secs(4)))
        .unwrap();
    logon(&mut socket, "Process Pilot", 0x69a00001);
    let messages = receive(&mut socket);
    let ack = LogonAck::decode(&messages[0]).unwrap();
    assert!(ack.f_validated);
    assert_eq!(ack.ship_id, first);
    loop {
        if receive(&mut socket)
            .iter()
            .any(|m| m[2..4] == 128u16.to_le_bytes())
        {
            break;
        }
    }
    println!("MAIN_SAME_SEAT_PASS ship={first}; {}", server.stop("-TERM"));
}
#[test]
fn admin_address_lockout_precedes_the_h65_secret_gate() {
    let limits = Limits {
        max_failures_per_connection: 10,
        failures_per_window: 2,
        ..Default::default()
    };
    let mut credentials = Credentials::new(limits);
    let mut admin = Admin::<HttpTransport>::new(
        0,
        SecretSources::default(),
        AdminCheatsConfig {
            enabled: true,
            allow_names: vec!["Admin".into()],
            secret: Some("synthetic-only-secret".into()),
        },
        allegiance_server::service::admin::cheats::GuessLimits {
            enabled: false,
            max_failures_per_connection: 10,
        },
    );
    let first = Peer {
        id: 1,
        name: "Admin".into(),
        ..Default::default()
    };
    let second = Peer {
        id: 2,
        name: "Admin".into(),
        ..Default::default()
    };
    let peers = [first.clone(), second.clone()];
    let world = World {
        peers: &peers,
        ..Default::default()
    };
    credentials.joined(1, IpAddr::V4(Ipv4Addr::LOCALHOST));
    credentials.joined(2, IpAddr::V6(Ipv4Addr::LOCALHOST.to_ipv6_mapped()));
    for _ in 0..2 {
        let (_, effects) = credentials.chat(&mut admin, &first, &world, "wrong timescale 0.5", 1.);
        assert_eq!(effects.guess_failures, [1]);
    }
    let (consumed, effects) = credentials.chat(
        &mut admin,
        &second,
        &world,
        "synthetic-only-secret timescale 0.5",
        1.,
    );
    assert!(consumed);
    assert!(effects.guess_successes.is_empty());
    assert!(effects.timescale.is_none());
    println!("ADMIN_ADDRESS_GATE_PASS mapped IPv4/IPv6; blocked before H65 comparison");
}

#[test]
fn h52_game_over_publication_precedes_rotation_and_the_h67_gate() {
    use allegiance_server::{
        broadcast::publisher::{Offer, Options, Publisher},
        config::Inputs,
        rules::matchplay::{Match, Player, Side},
        server::{
            Bootstrap,
            services::{Logging, MatchEnd, Updates},
        },
        world::Stage,
    };
    use std::sync::{Arc, Mutex};
    let inputs = Inputs {
        working_directory: fixtures(),
        args: Vec::new(),
        environment: Default::default(),
        cpus: 1,
    };
    let boot = Bootstrap::fixture(&fixtures().join("process.json"), &inputs).unwrap();
    let logging = Logging::start(false).unwrap();
    let updates = Updates::start(&boot.settings, logging.log.clone()).unwrap();
    let order = Arc::new(Mutex::new(Vec::new()));
    let events = order.clone();
    let publisher = Publisher::new(
        Box::new(move |offer: &Offer<'_>| {
            let fmid = frame::Frame::unpack(offer.bytes)
                .unwrap()
                .header(0)
                .unwrap()
                .fmid;
            events.lock().unwrap().push(if fmid == 62 {
                "GAME_OVER"
            } else {
                "unexpected frame"
            });
            Ok(())
        }),
        Options::default(),
    );
    let mut game = Match::new(
        vec![Side::new(0, "Gold"), Side::new(1, "Blue")],
        Vec::new(),
        2,
        vec![Player::new(1, "Pilot", Some(0))],
        vec![0.; 64],
    );
    game.stage = Stage::Started;
    let end = MatchEnd {
        publisher: &publisher,
        updates: &updates,
        tick: 1,
    };
    assert!(end.declare(&mut game, 1., None, "synthetic finish", || {
        assert_eq!(*order.lock().unwrap(), ["GAME_OVER"]);
        assert_eq!(
            updates.completed(),
            0,
            "H67 has not run before rotation hand-off"
        );
        order.lock().unwrap().push("rotation");
    }));
    let until = Instant::now() + Duration::from_secs(2);
    while updates.completed() == 0 {
        assert!(Instant::now() < until);
        thread::sleep(Duration::from_millis(1));
    }
    assert_eq!(updates.completed(), 1);
    assert!(
        !end.declare(&mut game, 2., None, "duplicate finish", || panic!(
            "duplicate rotation"
        ))
    );
    publisher.flush();
    assert_eq!(updates.completed(), 1);
    updates.finish();
    logging.finish();
    println!("H52_H67_PROCESS_HANDLER_PASS GAME_OVER -> rotation -> on_game_over once");
}

#[test]
fn requested_logoff_echo_is_published_before_the_socket_closes() {
    let mut server = Server::start("logon.json");
    let mut socket = TcpStream::connect(("127.0.0.1", server.port)).unwrap();
    socket
        .set_read_timeout(Some(Duration::from_secs(3)))
        .unwrap();
    logon(&mut socket, "Quit Pilot", 0);
    assert!(
        LogonAck::decode(&receive(&mut socket)[0])
            .unwrap()
            .f_validated
    );
    send(&mut socket, &[4, 0, 3, 0]);
    loop {
        if receive(&mut socket)
            .iter()
            .any(|m| m[2..4] == 3u16.to_le_bytes())
        {
            break;
        }
    }
    let mut byte = [0; 1];
    assert_eq!(socket.read(&mut byte).unwrap(), 0);
    let receipt = server.stop("-TERM");
    assert!(!receipt.contains("parked"));
    println!("LOGOFF_FLUSH_PASS echo before EOF; {receipt}");
}
