//! RS-H65 real-process harness — the Rust arm of the live process proof.
//!
//! Starts the actual `service::admin` process lifecycle the way
//! `Server.RunAsync` does on the C# side: it registers with the directory,
//! reads the REAL stdin (console lines, one command per line, EOF flushes the
//! partial line), catches the REAL `SIGINT`/`SIGTERM`, and on either — or
//! stdin EOF (the RS-H65 port design) — runs the orderly drain: the
//! directory deregistration DELETE through the existing
//! `service::directory::client`/`service::http_client`, then peer cleanup,
//! then the final `[shutdown] clean: 0 ticks, 0 overruns` receipt, and exit
//! code 0 — the same order, console text and exit code as the C# process for
//! the same stdin script (`tools/rs-admin-oracle/live.py` proves it).
//!
//! ```sh
//! cargo run --locked --example admin_serve -- --lobby http://127.0.0.1:PORT/
//! ```
//!
//! The signal adapter below is the plan's "small reviewed OS adapter"
//! (RUST_SERVER_PLAN.md §5): the library stays `#![forbid(unsafe_code)]` —
//! this adapter lives only in the example harness, is three lines of FFI
//! around `signal(2)`, and the drain itself is pure injected-state code.

use allegiance_server::service::admin::console;
use allegiance_server::service::admin::drain::{EXIT_CODE, Trigger};
use allegiance_server::service::admin::{
    Admin, AdminCheatsConfig, Mission, Peer, SecretSources, Sector, Side, World,
};
use allegiance_server::service::directory::client::{Client, HttpTransport, Payload, Settings};
use std::io::{BufRead, Write};
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::mpsc::Receiver;
use std::time::{Duration, SystemTime, UNIX_EPOCH};

static SIGNAL: AtomicBool = AtomicBool::new(false);

// SAFETY (the only unsafe in this file): `signal(2)` with a handler that
// only stores into a static atomic — async-signal-safe, no allocation, no
// locks. glibc's `signal()` gives SysV semantics (no SA_RESTART), which is
// exactly what interrupts the stdin reader/wait loop below.
unsafe extern "C" {
    fn signal(signum: i32, handler: Option<unsafe extern "C" fn(i32)>) -> usize;
}

extern "C" fn on_signal(_signum: i32) {
    SIGNAL.store(true, Ordering::Relaxed);
}

fn now_ms() -> i64 {
    SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|d| d.as_millis() as i64)
        .unwrap_or(0)
}

fn main() {
    let args: Vec<String> = std::env::args().skip(1).collect();
    let lobby = args
        .windows(2)
        .find(|w| w[0] == "--lobby")
        .map(|w| w[1].clone())
        .expect("admin_serve --lobby <url>");
    let t0 = now_ms();

    // The fixture world (the same facts the oracle scenarios mirror).
    let missions = vec![Mission {
        name: "RS-H65 admin".to_owned(),
        stage: "NotStarted".to_owned(),
        not_started: true,
        sides: vec![
            Side {
                id: 0,
                name: "Alpha".to_owned(),
            },
            Side {
                id: 1,
                name: "Bravo".to_owned(),
            },
        ],
        sectors: vec![
            Sector {
                id: 1053,
                name: "Ceto".to_owned(),
            },
            Sector {
                id: 1061,
                name: "Quaoar".to_owned(),
            },
        ],
    }];
    let peers: Vec<Peer> = vec![
        Peer {
            id: 100,
            name: "Admin".to_owned(),
            ship_id: 8098,
            side_id: 0,
            side_name: "Alpha".to_owned(),
            station_id: Some(1051),
            mission: Some(0),
            sector_id: Some(1053),
            sector_name: "Ceto".to_owned(),
            ..Default::default()
        },
        Peer {
            id: 101,
            name: "Mallory".to_owned(),
            ship_id: 8099,
            side_id: 1,
            side_name: "Bravo".to_owned(),
            station_id: Some(1052),
            mission: Some(0),
            sector_id: Some(1061),
            sector_name: "Quaoar".to_owned(),
            ..Default::default()
        },
    ];

    let mut admin: Admin<HttpTransport> = Admin::new(
        t0,
        SecretSources::default(),
        AdminCheatsConfig {
            enabled: true,
            allow_names: vec!["Admin".to_owned()],
            secret: Some("synthetic-secret".to_owned()),
        },
        Default::default(),
    );
    let mut client = Client::new(
        Settings {
            url: lobby.clone(),
            display_name: "RS-H65 Test Server".to_owned(),
            public_address: "server.invalid".to_owned(),
            heartbeat_interval_seconds: 25,
            publish_player_names: false,
            minimum_client_version: None,
            location: "Test lattice".to_owned(),
        },
        Payload::default(),
        HttpTransport::new(&lobby, Duration::from_secs(5)).expect("lobby url"),
    );
    // One register cycle so the drain's DELETE has an id/token path.
    client.tick(now_ms(), false);
    for line in client.log.drain(..) {
        println!("{line}");
    }
    admin.set_directory(client);
    println!("[serve] ready");

    // The real signal registrations (Server.Lifecycle.cs:2926-2927).
    unsafe {
        signal(2, Some(on_signal)); // SIGINT
        signal(15, Some(on_signal)); // SIGTERM
    }

    // The stdin reader on its own thread (RunAsync's ReadConsoleInput task):
    // one command per line; EOF flushes the partial line, then signals EOF.
    let (tx, rx): (std::sync::mpsc::Sender<Line>, Receiver<Line>) = std::sync::mpsc::channel();
    std::thread::spawn(move || {
        let stdin = std::io::stdin();
        let mut reader = stdin.lock();
        let mut buf = String::new();
        loop {
            buf.clear();
            match reader.read_line(&mut buf) {
                Ok(0) => {
                    let _ = tx.send(Line::Eof);
                    return;
                }
                Ok(_) => {
                    let line = buf.trim_end_matches(['\r', '\n']).to_owned();
                    if tx.send(Line::Command(line)).is_err() {
                        return;
                    }
                }
                Err(_) => {
                    let _ = tx.send(Line::Eof);
                    return;
                }
            }
        }
    });

    let status = console::Status::default();
    let world = World {
        peers: &peers,
        missions: &missions,
        local_training: false,
    };
    // The run loop: RunAsync's Loop until a signal, then Shutdown.
    let mut draining = false;
    loop {
        if SIGNAL.load(Ordering::Relaxed) && !draining {
            draining = true;
            admin.drain.request(Trigger::Sigterm, now_ms());
        }
        match rx.recv_timeout(Duration::from_millis(2)) {
            Ok(Line::Command(line)) => {
                admin.console.request(&line);
                let effects = admin.process(&world, &status, now_ms());
                for text in effects.console {
                    println!("{text}");
                    let _ = std::io::stdout().flush();
                }
            }
            Ok(Line::Eof) => {
                // RS-H65 port design: stdin EOF starts the drain.
                if !draining {
                    draining = true;
                    admin.drain.request(Trigger::StdinEof, now_ms());
                }
            }
            Err(_) => {}
        }
        if draining {
            break;
        }
    }
    // The orderly drain: DELETE first, peer cleanup, then the receipt.
    let mut effects = allegiance_server::service::admin::Effects::default();
    admin.drain.run(
        &peers.iter().map(|p| p.id).collect::<Vec<u32>>(),
        0,
        0,
        &mut effects,
    );
    for line in admin.drain.log.iter() {
        println!("{line}");
    }
    for text in effects.console {
        println!("{text}");
    }
    let _ = std::io::stdout().flush();
    std::process::exit(EXIT_CODE);
}

enum Line {
    Command(String),
    Eof,
}
