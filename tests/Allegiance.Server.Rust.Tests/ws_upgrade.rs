//! RS-H30 upgrade behavior over real loopback sockets: Kestrel-status refusals,
//! exact response bytes, leases, deadlines and forwarded sources. The module's
//! pure decisions are also unit-tested beside the implementation; this binary
//! exercises the socket owner end to end.
use allegiance_server::net::ws_upgrade::*;
use std::io::{Read, Write};
use std::net::{IpAddr, SocketAddr, TcpStream};
use std::time::Duration;

const KEY: &str = "dGhlIHNhbXBsZSBub25jZQ==";

fn request(extra: &str) -> String {
    format!(
        "GET /game HTTP/1.1\r\nHost: 127.0.0.1\r\nOrigin: http://localhost\r\nUpgrade: websocket\r\n\
Connection: Upgrade\r\nSec-WebSocket-Key: {KEY}\r\nSec-WebSocket-Version: 13\r\n\
Sec-WebSocket-Protocol: allegiance-fed-v1\r\n{extra}\r\n"
    )
}

fn settings() -> Settings {
    Settings {
        enabled: true,
        allowed_origins: vec!["http://localhost".into()],
        allow_loopback_development: true,
        handshake_timeout_ms: 400,
        ..Settings::default()
    }
}

fn now() -> i64 {
    std::time::SystemTime::now()
        .duration_since(std::time::UNIX_EPOCH)
        .map(|d| d.as_millis() as i64)
        .unwrap_or(0)
}

struct Harness {
    server: Server,
    address: SocketAddr,
}
impl Harness {
    fn new(settings: Settings) -> Self {
        let server = Server::bind(SocketAddr::from(([127, 0, 0, 1], 0)), settings).expect("bind");
        let address = server.local_addr().expect("address");
        Self { server, address }
    }
    fn connect(&mut self) -> TcpStream {
        let client = TcpStream::connect(self.address).expect("connect");
        client
            .set_read_timeout(Some(Duration::from_millis(2000)))
            .expect("timeout");
        self.turn();
        client
    }
    fn turn(&mut self) {
        let _ = self.server.accept_ready(now, |_| {});
        self.server.read_ready(now, |_| {});
    }
}

fn read_head(client: &mut TcpStream) -> Vec<u8> {
    let mut all = Vec::new();
    let mut buffer = [0u8; 1024];
    loop {
        match client.read(&mut buffer) {
            Ok(0) => break,
            Ok(count) => {
                all.extend_from_slice(&buffer[..count]);
                if all.windows(4).any(|window| window == b"\r\n\r\n") {
                    break;
                }
            }
            Err(_) => break,
        }
    }
    all
}

fn normalized(bytes: &[u8]) -> Vec<String> {
    let mut lines: Vec<String> = String::from_utf8_lossy(bytes)
        .split("\r\n")
        .map(|line| {
            if let Some(rest) = line.strip_prefix("Date: ") {
                assert_eq!(rest.len(), 29, "HTTP-date width");
                "Date: <date>".to_owned()
            } else {
                line.to_owned()
            }
        })
        .collect();
    while lines.last().is_some_and(String::is_empty) {
        lines.pop();
    }
    lines
}

#[test]
fn exact_101_and_refusal_heads_over_real_sockets() {
    let mut harness = Harness::new(settings());
    let mut client = harness.connect();
    client.write_all(request("").as_bytes()).expect("write");
    harness.turn();
    let head = read_head(&mut client);
    assert_eq!(
        normalized(&head),
        vec![
            "HTTP/1.1 101 Switching Protocols",
            "Connection: Upgrade",
            "Date: <date>",
            "Upgrade: websocket",
            "Sec-WebSocket-Accept: s3pPLMBiTxaQ9kYGzzhZRbK+xOo=",
            "Sec-WebSocket-Protocol: allegiance-fed-v1",
        ]
    );
    assert_eq!(harness.server.status(1), None);
    assert_eq!(harness.server.peer_id(1), Some(1));

    let mut refused = harness.connect();
    refused
        .write_all(request("").replace("GET /game", "GET /nope").as_bytes())
        .expect("write");
    harness.turn();
    let head = read_head(&mut refused);
    assert_eq!(
        normalized(&head),
        vec![
            "HTTP/1.1 404 Not Found",
            "Content-Length: 0",
            "Connection: close",
            "Date: <date>",
        ]
    );
    assert_eq!(harness.server.source_counters().live, 1);
}

#[test]
fn dribbled_request_is_decided_once_with_the_same_bytes() {
    let mut harness = Harness::new(settings());
    let mut client = harness.connect();
    let text = request("");
    for byte in text.as_bytes() {
        client.write_all(&[*byte]).expect("write");
        harness.turn();
    }
    let head = read_head(&mut client);
    assert!(String::from_utf8_lossy(&head).starts_with("HTTP/1.1 101"));
    assert_eq!(harness.server.physical_counters().pending, 0);
    assert_eq!(harness.server.source_counters().attempts, 1);
}

#[test]
fn physical_cap_refuses_without_bytes_attempt_or_lease() {
    let mut harness = Harness::new(Settings {
        max_connections: 1,
        ..settings()
    });
    let first = harness.connect();
    assert_eq!(harness.server.physical_counters().live, 1);
    let mut second = harness.connect();
    assert_eq!(harness.server.physical_counters().live, 1);
    assert_eq!(harness.server.physical_counters().attempts, 1);
    assert!(read_head(&mut second).is_empty());
    drop(first);
    harness.turn();
    assert_eq!(harness.server.physical_counters().live, 0);
}

#[test]
fn handshake_deadline_aborts_silent_and_partial_heads_without_bytes() {
    for partial in ["", "GET /game HTTP/1.1\r\nHost: 127"] {
        let mut harness = Harness::new(settings());
        let mut client = harness.connect();
        if !partial.is_empty() {
            client.write_all(partial.as_bytes()).expect("write");
            harness.turn();
        }
        assert_eq!(harness.server.physical_counters().pending, 1);
        std::thread::sleep(Duration::from_millis(600));
        harness.turn();
        assert_eq!(harness.server.physical_counters().live, 0);
        assert_eq!(harness.server.physical_counters().pending, 0);
        assert!(read_head(&mut client).is_empty());
        assert_eq!(harness.server.source_counters().attempts, 0);
    }
}

#[test]
fn origin_protocol_and_path_refusals_keep_kestrel_order() {
    let cases = [
        (request("").replace("Origin: http://localhost\r\n", ""), 403),
        (
            request("").replace("http://localhost", "HTTP://localhost"),
            403,
        ),
        (request("").replace("allegiance-fed-v1", "other"), 400),
        (
            request("").replace("Sec-WebSocket-Version: 13", "Sec-WebSocket-Version: 12"),
            400,
        ),
        (request("").replace("GET /game", "POST /game"), 404),
        (request("").replace("GET /game", "GET /game?x=1"), 404),
    ];
    let mut harness = Harness::new(settings());
    for (connection, (text, expected)) in cases.iter().enumerate() {
        let mut client = harness.connect();
        client.write_all(text.as_bytes()).expect("write");
        harness.turn();
        let head = read_head(&mut client);
        let status = String::from_utf8_lossy(&head)
            .split(' ')
            .nth(1)
            .and_then(|code| code.parse::<u16>().ok());
        assert_eq!(status, Some(*expected), "case {connection}");
    }
}

#[test]
fn source_attempt_window_expires_inclusively() {
    // The physical layer is exempt for the trusted proxy, so the upgrade source
    // table's per-IP attempt quota is the observable one (P1052 F1).
    let mut harness = Harness::new(Settings {
        allowed_origins: vec!["https://lobby.invalid".into()],
        allow_loopback_development: false,
        known_proxies: vec![IpAddr::V4(std::net::Ipv4Addr::LOCALHOST)],
        attempts_per_ip_per_window: 1,
        handshake_window_ms: 300,
        ..settings()
    });
    let text = request("X-Forwarded-For: 198.51.100.7\r\nX-Forwarded-Proto: https\r\n")
        .replace("http://localhost", "https://lobby.invalid");
    let mut first = harness.connect();
    first.write_all(text.as_bytes()).expect("write");
    harness.turn();
    assert!(String::from_utf8_lossy(&read_head(&mut first)).starts_with("HTTP/1.1 101"));
    assert_eq!(harness.server.source_counters().attempts, 1);
    drop(first);
    harness.turn();
    let mut second = harness.connect();
    second.write_all(text.as_bytes()).expect("write");
    harness.turn();
    let head = read_head(&mut second);
    assert!(String::from_utf8_lossy(&head).starts_with("HTTP/1.1 429"));
    assert_eq!(harness.server.source_counters().attempts, 1);
    std::thread::sleep(Duration::from_millis(400));
    let mut third = harness.connect();
    third.write_all(text.as_bytes()).expect("write");
    harness.turn();
    let head = read_head(&mut third);
    assert!(
        String::from_utf8_lossy(&head).starts_with("HTTP/1.1 101"),
        "window reset admits again"
    );
    assert_eq!(harness.server.source_counters().attempts, 1);
}

#[test]
fn id_exhaustion_refuses_503_and_releases_the_source_lease() {
    let mut harness = Harness::new(settings());
    harness.server.set_next_id(u32::MAX as u64);
    let mut client = harness.connect();
    client.write_all(request("").as_bytes()).expect("write");
    harness.turn();
    let head = read_head(&mut client);
    assert!(String::from_utf8_lossy(&head).starts_with("HTTP/1.1 503"));
    assert_eq!(harness.server.source_counters().live, 0);
    assert_eq!(harness.server.source_counters().pending, 0);
    assert_eq!(harness.server.next_id(), u32::MAX as u64 + 1);
}

#[test]
fn trusted_proxy_forwarding_resolves_the_external_source() {
    let mut harness = Harness::new(Settings {
        allowed_origins: vec!["https://lobby.invalid".into()],
        allow_loopback_development: false,
        known_proxies: vec![IpAddr::V4(std::net::Ipv4Addr::LOCALHOST)],
        ..settings()
    });
    let text = request("X-Forwarded-For: 198.51.100.7\r\nX-Forwarded-Proto: https\r\n")
        .replace("http://localhost", "https://lobby.invalid");
    let mut client = harness.connect();
    client.write_all(text.as_bytes()).expect("write");
    harness.turn();
    let head = read_head(&mut client);
    assert!(String::from_utf8_lossy(&head).starts_with("HTTP/1.1 101"));
    assert_eq!(
        harness.server.address(1),
        Some("198.51.100.7".parse::<IpAddr>().unwrap())
    );
    assert_eq!(
        harness.server.charged(1),
        Some("198.51.100.7".parse::<IpAddr>().unwrap())
    );
    assert_eq!(
        harness.server.physical_counters().sources,
        1,
        "physical table keys the socket peer"
    );

    let mut refused = harness.connect();
    refused
        .write_all(text.replace("X-Forwarded-Proto: https\r\n", "").as_bytes())
        .expect("write");
    harness.turn();
    let head = read_head(&mut refused);
    assert!(String::from_utf8_lossy(&head).starts_with("HTTP/1.1 403"));
}

#[test]
fn response_and_accept_key_helpers_are_exact() {
    let refusal = Response::refusal(Status::TooManyRequests, 0);
    assert_eq!(
        refusal.as_bytes(),
        b"HTTP/1.1 429 Too Many Requests\r\nContent-Length: 0\r\nConnection: close\r\n\
Date: Thu, 01 Jan 1970 00:00:00 GMT\r\n\r\n"
    );
    assert_eq!(&accept_key(KEY), b"s3pPLMBiTxaQ9kYGzzhZRbK+xOo=");
    let mut out = [0u8; 29];
    assert_eq!(format_date(1_796_602_792, &mut out), 29);
    assert_eq!(&out, b"Mon, 07 Dec 2026 00:19:52 GMT");
}
