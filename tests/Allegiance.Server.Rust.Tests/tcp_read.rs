use allegiance_server::transport::tcp_read::*;
use std::io::{self, Read};

struct Chunks {
    bytes: Vec<u8>,
    offset: usize,
    chunk: usize,
    eof: bool,
}
impl Chunks {
    fn new(bytes: Vec<u8>, chunk: usize) -> Self {
        Self {
            bytes,
            offset: 0,
            chunk,
            eof: false,
        }
    }
}
impl Read for Chunks {
    fn read(&mut self, out: &mut [u8]) -> io::Result<usize> {
        let n = out
            .len()
            .min(self.chunk)
            .min(self.bytes.len() - self.offset);
        if n == 0 {
            return if self.eof {
                Ok(0)
            } else {
                Err(io::ErrorKind::WouldBlock.into())
            };
        }
        out[..n].copy_from_slice(&self.bytes[self.offset..self.offset + n]);
        self.offset += n;
        Ok(n)
    }
}
fn outer(kind: u8, bytes: &[u8]) -> Vec<u8> {
    let mut frame = vec![kind];
    frame.extend_from_slice(&(bytes.len() as u32).to_le_bytes());
    frame.extend_from_slice(bytes);
    frame
}
fn greeted(settings: Settings) -> Reader {
    let mut r = Reader::new(settings, 100);
    assert_eq!(
        r.read(&mut Chunks::new(outer(1, b"pilot"), 1), || 100),
        ReadOutcome::Complete
    );
    r.next_frame(100);
    r
}
#[test]
fn dribble_coalesced_frames_borrowed_frame_and_high_water_reuse() {
    let mut r = greeted(Settings::default());
    let packet = [4, 0, 35, 0];
    let mut body = packet.to_vec();
    body.extend_from_slice(&allegiance_server::wire::frame::crc(&packet).to_le_bytes());
    let mut data = outer(2, &body);
    data.extend(outer(2, &[255; 4]));
    let mut input = Chunks::new(data, 1);
    assert_eq!(r.read(&mut input, || 101), ReadOutcome::Complete);
    assert_eq!(r.body(), body);
    assert_eq!(r.frame().unwrap().header(0).unwrap().fmid, 35);
    let capacity = r.capacity();
    r.next_frame(101);
    assert_eq!(r.read(&mut input, || 102), ReadOutcome::Complete);
    assert_eq!(r.capacity(), capacity);
    assert!(r.frame().unwrap().is_empty());
}
#[test]
fn strict_deadline_first_byte_anchor_and_absolute_greet() {
    let settings = Settings {
        greet_ms: 10,
        idle_ms: 100,
        frame_ms: 20,
        ..Settings::default()
    };
    let mut r = Reader::new(settings, 100);
    assert_eq!(
        r.read(&mut Chunks::new(vec![1], 1), || 110),
        ReadOutcome::Pending
    );
    assert_eq!(
        r.read(&mut Chunks::new(vec![], 1), || 111),
        ReadOutcome::Closed(Closed {
            reason: CloseReason::GreetTimeout,
            cause: Cause::Fragment
        })
    );
    let mut r = greeted(settings);
    assert_eq!(
        r.read(&mut Chunks::new(vec![2], 1), || 200),
        ReadOutcome::Pending
    );
    // At the idle boundary the first byte is legal; frame bound is 220.
    assert_eq!(
        r.read(&mut Chunks::new(vec![], 1), || 220),
        ReadOutcome::Pending
    );
    assert_eq!(
        r.read(&mut Chunks::new(vec![], 1), || 221),
        ReadOutcome::Closed(Closed {
            reason: CloseReason::ReadErrorOrEof,
            cause: Cause::Fragment
        })
    );
    let mut r = greeted(settings);
    assert_eq!(
        r.read(&mut Chunks::new(vec![], 1), || 201),
        ReadOutcome::Closed(Closed {
            reason: CloseReason::ReadErrorOrEof,
            cause: Cause::Idle
        })
    );
}
#[test]
fn bounds_types_short_packets_and_peer_eof_match_csharp() {
    for len in [0, 1, 2, 3] {
        let mut r = greeted(Settings::default());
        assert_eq!(
            r.read(&mut Chunks::new(outer(2, &vec![0; len]), 1), || 101),
            ReadOutcome::Closed(Closed {
                reason: CloseReason::BadCrc,
                cause: Cause::ShortPacket
            })
        );
    }
    for greeting in [true, false] {
        let mut r = if greeting {
            Reader::new(Settings::default(), 100)
        } else {
            greeted(Settings::default())
        };
        let mut bytes = vec![if greeting { 1 } else { 2 }];
        bytes.extend(u32::MAX.to_le_bytes());
        let cap = r.capacity();
        assert_eq!(
            r.read(&mut Chunks::new(bytes, 1), || 101),
            ReadOutcome::Closed(Closed {
                reason: if greeting {
                    CloseReason::ProtocolError
                } else {
                    CloseReason::ReadErrorOrEof
                },
                cause: Cause::Length
            })
        );
        assert_eq!(cap, r.capacity());
        let mut r = if greeting {
            Reader::new(Settings::default(), 100)
        } else {
            greeted(Settings::default())
        };
        let mut input = Chunks::new(vec![1, 4, 0], 1);
        input.eof = true;
        assert_eq!(
            r.read(&mut input, || 101),
            ReadOutcome::Closed(Closed {
                reason: CloseReason::ReadErrorOrEof,
                cause: Cause::Eof
            })
        );
    }
    let mut r = greeted(Settings::default());
    assert_eq!(
        r.read(&mut Chunks::new(outer(7, &[0; 4]), 1), || 101),
        ReadOutcome::Closed(Closed {
            reason: CloseReason::ReadErrorOrEof,
            cause: Cause::Type
        })
    );
}
#[test]
fn capped_growth_requires_actual_bytes_and_exact_cap_is_accepted() {
    let settings = Settings {
        max_frame: 16384,
        ..Settings::default()
    };
    let mut r = greeted(settings);
    let mut bytes = vec![2];
    bytes.extend(16384u32.to_le_bytes());
    let mut input = Chunks::new(bytes, 4096);
    assert_eq!(r.read(&mut input, || 101), ReadOutcome::Pending);
    assert_eq!(r.capacity(), 4096);
    let mut input = Chunks::new(vec![0; 4096], 4096);
    assert_eq!(r.read(&mut input, || 101), ReadOutcome::Pending);
    assert_eq!(r.capacity(), 8192);
    let mut input = Chunks::new(vec![0; 12288], 4096);
    assert_eq!(r.read(&mut input, || 101), ReadOutcome::Complete);
    assert_eq!(r.body().len(), 16384);
    let cap = r.capacity();
    r.next_frame(101);
    assert_eq!(
        r.read(&mut Chunks::new(outer(2, &vec![0; 16384]), 4096), || 101),
        ReadOutcome::Complete
    );
    assert_eq!(cap, r.capacity());
}
#[test]
fn source_key_is_separate_from_tcp_exact_ip_accounting() {
    assert_eq!(
        source_budget_key("::ffff:127.0.0.1".parse().unwrap()),
        "127.0.0.1".parse::<std::net::IpAddr>().unwrap()
    );
    assert_eq!(
        source_budget_key("2001:db8:1234:5678:abcd::1".parse().unwrap()),
        "2001:db8:1234:5678::".parse::<std::net::IpAddr>().unwrap()
    );
}

#[path = "support/tcp_scenario.rs"]
mod scenario;
#[test]
fn independent_csharp_loopback_timeline_goldens_match_every_event() {
    let root = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../tests/Allegiance.Server.Rust.Tests/fixtures/tcp-read");
    let mut scripts = std::fs::read_dir(&root)
        .unwrap()
        .map(|p| p.unwrap().path())
        .filter(|p| p.to_string_lossy().ends_with(".script.json"))
        .collect::<Vec<_>>();
    scripts.sort();
    assert!(scripts.len() == 20, "independent oracle corpus missing");
    for script in scripts {
        let input = serde_json::from_slice(&std::fs::read(&script).unwrap()).unwrap();
        let actual = format!(
            "{}\n",
            serde_json::to_string_pretty(&scenario::run(&input)).unwrap()
        );
        let golden = script.with_file_name(
            script
                .file_name()
                .unwrap()
                .to_str()
                .unwrap()
                .replace(".script.", ".golden."),
        );
        assert_eq!(
            std::fs::read_to_string(golden).unwrap(),
            actual,
            "{}",
            script.file_name().unwrap().to_string_lossy()
        );
    }
}

#[test]
fn h17_resolved_transport_settings_and_prelogon_separation() {
    use allegiance_server::config::{Inputs, resolve_text};
    let inputs = Inputs {
        working_directory: std::path::PathBuf::from("."),
        args: vec![],
        cpus: 4,
        environment: [
            ("ALLEGIANCE_TRANSPORT_MAX_PER_IP".into(), "19".into()),
            (
                "ALLEGIANCE_TRANSPORT_DATA_FRAME_TIMEOUT_SECONDS".into(),
                "7".into(),
            ),
        ]
        .into_iter()
        .collect(),
    };
    let config=resolve_text(&inputs,r#"{"transport":{"maxConnections":33,"maxConnectionsPerIp":9,"maxPendingHandshake":5,"maxFrameBytes":8192,"dataLinkIdleTimeoutSeconds":13,"preLogonTimeoutSeconds":0}}"#,&[]).unwrap();
    let s = Settings::from_config(&config);
    assert_eq!(
        (s.max_connections, s.max_per_ip, s.max_pending, s.max_frame),
        (33, 19, 5, 8192)
    );
    assert_eq!((s.greet_ms, s.frame_ms, s.idle_ms), (10000, 7000, 13000));
}

#[test]
fn non_power_of_two_growth_never_reserves_beyond_declared_length() {
    let mut r = greeted(Settings {
        max_frame: 5001,
        ..Settings::default()
    });
    assert_eq!(
        r.read(&mut Chunks::new(outer(2, &vec![0; 5001]), 4096), || 101),
        ReadOutcome::Complete
    );
    assert_eq!(r.capacity(), 5001);
}

#[test]
fn tcp_exact_source_retains_ipv6_scope_and_mapped_identity() {
    use std::net::{Ipv6Addr, SocketAddr, SocketAddrV6};
    let ip: Ipv6Addr = "2001:db8::1".parse().unwrap();
    let a = SocketAddr::V6(SocketAddrV6::new(ip, 100, 0, 3));
    let b = SocketAddr::V6(SocketAddrV6::new(ip, 200, 0, 3));
    let c = SocketAddr::V6(SocketAddrV6::new(ip, 100, 0, 4));
    assert_eq!(SourceIp::from(a), SourceIp::from(b));
    assert_ne!(SourceIp::from(a), SourceIp::from(c));
    assert_eq!(source_budget_key(a.ip()), source_budget_key(c.ip()));
    assert_ne!(
        SourceIp::from("127.0.0.1".parse::<std::net::IpAddr>().unwrap()),
        SourceIp::from("::ffff:127.0.0.1".parse::<std::net::IpAddr>().unwrap())
    );
}

#[test]
fn oracle_manifest_pins_independent_sources_scripts_and_goldens() {
    use allegiance_server::data::canonical::sha256;
    let root = std::path::Path::new(env!("CARGO_MANIFEST_DIR")).join("../..");
    let fixtures = root.join("tests/Allegiance.Server.Rust.Tests/fixtures/tcp-read");
    let manifest: serde_json::Value =
        serde_json::from_slice(&std::fs::read(fixtures.join("manifest.json")).unwrap()).unwrap();
    for (path, hash) in manifest["sources"].as_object().unwrap() {
        assert_eq!(
            sha256(&std::fs::read(root.join(path)).unwrap()),
            hash.as_str().unwrap(),
            "independent oracle source drift: {path}"
        );
    }
    for (name, hash) in manifest["fixtures"].as_object().unwrap() {
        let bytes = std::fs::read(fixtures.join(name)).unwrap();
        assert_eq!(
            sha256(&bytes),
            hash.as_str().unwrap(),
            "independent oracle fixture drift: {name}"
        );
        let mut control = bytes;
        control[0] ^= 1;
        assert_ne!(
            sha256(&control),
            hash.as_str().unwrap(),
            "SHA-256 sensitivity: {name}"
        );
    }
    assert_eq!(manifest["unchangedClient"]["packetBytes"], 1160);
    assert_eq!(
        manifest["negativeControls"][0]["field"],
        "timeline[1].outcome"
    );
    assert_eq!(
        manifest["negativeControls"][1]["field"],
        "timeline[5].established"
    );
}

#[test]
fn greeting_publication_precedes_packets_budget_and_shutdown_are_bounded() {
    use std::io::Write;
    use std::net::TcpStream;
    let mut host = Listener::bind("127.0.0.1:0".parse().unwrap(), Settings::default()).unwrap();
    let mut client = TcpStream::connect(host.local_addr().unwrap()).unwrap();
    let mut accepted = 0;
    host.accept_ready(
        || 100,
        |e| {
            if matches!(e, Event::Accepted { .. }) {
                accepted += 1
            }
        },
    )
    .unwrap();
    assert_eq!(accepted, 1);
    assert_eq!(host.counters().pending, 1);
    assert_eq!(host.next_deadline_ms(), Some(10100));
    let mut bytes = outer(1, b"pilot");
    bytes.extend(outer(2, &[255; 4]));
    client.write_all(&bytes).unwrap();
    let mut events = vec![];
    host.read_ready(
        || 100,
        1,
        |e| match e {
            Event::Joined { id, .. } => events.push(("joined", id)),
            Event::Packet { id, .. } => events.push(("packet", id)),
            _ => {}
        },
    );
    assert_eq!(events, vec![("joined", 1)]);
    assert_eq!(host.counters().established, 1);
    assert_eq!(host.counters().pending, 0);
    host.read_ready(
        || 100,
        1,
        |e| {
            if let Event::Packet { id, bytes, .. } = e {
                assert_eq!(bytes, &[255; 4]);
                events.push(("packet", id));
            }
        },
    );
    assert_eq!(events, vec![("joined", 1), ("packet", 1)]);
    let mut closes = 0;
    host.shutdown(|e| {
        if let Event::Closed { closed, .. } = e {
            assert_eq!(closed.reason, CloseReason::Shutdown);
            closes += 1;
        }
    });
    host.shutdown(|_| panic!("second shutdown callback"));
    assert_eq!(closes, 1);
    assert_eq!(host.counters(), Counters::default());
    assert_eq!(host.next_deadline_ms(), None);
    assert!(host.local_addr().is_err());
    host.accept_ready(|| 100, |_| panic!("accept after shutdown"))
        .unwrap();
    host.read_ready(|| 100, 1, |_| panic!("packet after shutdown"));
}
