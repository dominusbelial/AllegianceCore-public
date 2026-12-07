//! RS-H30 scripted/loopback driver for `net::ws_upgrade`.
//!
//! `run` replays an authored request script against the real upgrade owner over
//! real loopback sockets and prints the canonical observation dump (the same
//! dump the independent C# oracle produces from production Kestrel). `listen`
//! hosts one upgrade for the unchanged C# WebSocket client. `bench` measures the
//! per-upgrade loopback cost. Test/IO proof only: no production backend.
//!
//! ```sh
//! cargo run --locked --example ws_upgrade -- run <script.json>
//! cargo run --locked --example ws_upgrade -- listen
//! cargo run --locked --example ws_upgrade -- bench 1000 50
//! ```

use allegiance_server::net::ws_upgrade::{
    Admission, Decision, Event, MAX_HEAD_BYTES, Server, Settings, Status, accept_key, decide,
    parse_head,
};
use serde_json::{Value, json};
use std::collections::HashMap;
use std::io::{self, BufRead, Read, Write};
use std::net::{IpAddr, SocketAddr, TcpStream};
use std::time::{Duration, Instant};

const REQUEST: &str = "GET /game HTTP/1.1\r\nHost: 127.0.0.1\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n\
Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\nSec-WebSocket-Version: 13\r\n\
Origin: http://localhost\r\nSec-WebSocket-Protocol: allegiance-fed-v1\r\n\r\n";

struct Clock(Instant);
impl Clock {
    /// Unix milliseconds: differences drive deadlines and `now / 1000` is the
    /// real Unix second used for the HTTP Date header.
    fn ms(&self) -> i64 {
        let _ = self.0;
        std::time::SystemTime::now()
            .duration_since(std::time::UNIX_EPOCH)
            .map(|d| d.as_millis() as i64)
            .unwrap_or(0)
    }
}

fn settings_from(value: &Value) -> Settings {
    let get = |key: &str| &value[key];
    let strings = |key: &str| {
        value[key]
            .as_array()
            .map(|items| {
                items
                    .iter()
                    .filter_map(|item| item.as_str().map(str::to_owned))
                    .collect::<Vec<_>>()
            })
            .unwrap_or_default()
    };
    Settings {
        enabled: true,
        path: get("path").as_str().unwrap_or("/game").to_owned(),
        allowed_origins: strings("allowedOrigins"),
        known_proxies: strings("knownProxies")
            .iter()
            .filter_map(|s| s.parse::<IpAddr>().ok())
            .collect(),
        allow_loopback_development: get("allowLoopbackDevelopment").as_bool().unwrap_or(false),
        max_connections: get("maxConnections").as_u64().unwrap_or(1024) as usize,
        max_per_ip: get("maxPerIp").as_u64().unwrap_or(64) as usize,
        max_pending: get("maxPending").as_u64().unwrap_or(256) as usize,
        attempts_per_window: get("attemptsPerWindow").as_u64().unwrap_or(2048) as usize,
        attempts_per_ip_per_window: get("attemptsPerIpPerWindow").as_u64().unwrap_or(128) as usize,
        max_tracked_sources: get("maxTrackedSources").as_u64().unwrap_or(4096) as usize,
        handshake_window_ms: (get("handshakeWindowSeconds").as_f64().unwrap_or(60.0) * 1000.0)
            as i64,
        handshake_timeout_ms: (get("handshakeTimeoutSeconds").as_f64().unwrap_or(10.0) * 1000.0)
            as i64,
    }
}

#[derive(Default)]
struct Row {
    step: i64,
    connection: i64,
    op: String,
    outcome: String,
    status: Option<u16>,
    status_line: String,
    headers: Vec<String>,
    date_present: bool,
    body_hex: String,
    peer_id: Option<u32>,
    peer_address: Option<String>,
    source_key: Option<String>,
    physical_key: Option<String>,
    physical_attempts: usize,
    physical_live: usize,
    physical_pending: usize,
    physical_sources: usize,
    source_attempts: usize,
    source_live: usize,
    source_pending: usize,
    source_sources: usize,
}
impl Row {
    fn to_json(&self) -> Value {
        json!({
            "step": self.step,
            "connection": self.connection,
            "op": self.op,
            "outcome": self.outcome,
            "status": self.status,
            "statusLine": self.status_line,
            "headers": self.headers,
            "datePresent": self.date_present,
            "bodyHex": self.body_hex,
            "peerId": self.peer_id,
            "peerAddress": self.peer_address,
            "sourceKey": self.source_key,
            "physicalKey": self.physical_key,
            "physical": {
                "attempts": self.physical_attempts,
                "live": self.physical_live,
                "pending": self.physical_pending,
                "sources": self.physical_sources,
            },
            "source": {
                "attempts": self.source_attempts,
                "live": self.source_live,
                "pending": self.source_pending,
                "sources": self.source_sources,
            },
        })
    }
}

fn hex(bytes: &[u8]) -> String {
    bytes.iter().map(|b| format!("{b:02x}")).collect()
}

/// Parse a response head the way the C# oracle does: status line, ordered
/// `Name: value` strings with the Date value normalized, and the body bytes.
fn parse_response(bytes: &[u8]) -> (String, Vec<String>, bool, Vec<u8>, usize) {
    let terminator = bytes
        .windows(4)
        .position(|w| w == b"\r\n\r\n")
        .map(|p| (p + 4, p));
    let Some((head_len, end)) = terminator else {
        return (String::new(), Vec::new(), false, bytes.to_vec(), 0);
    };
    let head = String::from_utf8_lossy(&bytes[..end]).into_owned();
    let mut lines = head.split("\r\n");
    let status = lines.next().unwrap_or("").to_owned();
    let mut headers = Vec::new();
    let mut date = false;
    for line in lines {
        match line.split_once(':') {
            Some(("Date", _value)) => {
                date = true;
                headers.push("Date: <date>".to_owned());
            }
            Some((name, value)) => headers.push(format!("{name}: {}", value.trim_start())),
            None => headers.push(line.to_owned()),
        }
    }
    (status, headers, date, bytes[head_len..].to_vec(), head_len)
}

fn status_code(line: &str) -> Option<u16> {
    line.get(9..12).and_then(|code| code.parse().ok())
}

/// A connected socket with nothing buffered and EOF pending reads as closed.
fn socket_closed(stream: &mut TcpStream) -> bool {
    let mut probe = [0u8; 1];
    stream.set_nonblocking(true).ok();
    let closed = match stream.peek(&mut probe) {
        Ok(0) => true,
        Ok(_) => false,
        Err(error) => error.kind() != std::io::ErrorKind::WouldBlock,
    };
    stream.set_nonblocking(false).ok();
    closed
}

fn charged(
    before: &HashMap<IpAddr, (usize, usize)>,
    after: &HashMap<IpAddr, (usize, usize)>,
) -> Option<String> {
    let mut entries: Vec<String> = after
        .iter()
        .filter(|(key, (live, attempts))| match before.get(*key) {
            Some((old_live, old_attempts)) => attempts > old_attempts || live > old_live,
            None => true,
        })
        .map(|(key, _)| key.to_string())
        .collect();
    entries.sort();
    match entries.len() {
        0 => None,
        1 => Some(entries.remove(0)),
        _ => Some(entries.join(",")),
    }
}

struct Driver {
    server: Server,
    clock: Clock,
    clients: HashMap<i64, TcpStream>,
    tokens: HashMap<i64, u64>,
    rows: Vec<Row>,
    step: i64,
    decisions: HashMap<u64, Decided>,
    /// Events observed during the most recent server turn.
    events: Vec<Observed>,
}
#[derive(Clone, Copy, Debug)]
struct Decided {
    id: Option<u32>,
    address: IpAddr,
    charged: Option<IpAddr>,
}
#[derive(Debug)]
enum Observed {
    Connected(u64),
    RefusedPhysical(u64),
    Decided(u64, Decided),
    Closed,
}

impl Driver {
    fn new(settings: Settings) -> std::io::Result<Self> {
        let server = Server::bind(SocketAddr::from(([127, 0, 0, 1], 0)), settings)?;
        Ok(Self {
            server,
            clock: Clock(Instant::now()),
            clients: HashMap::new(),
            tokens: HashMap::new(),
            rows: Vec::new(),
            step: 0,
            decisions: HashMap::new(),
            events: Vec::new(),
        })
    }
    fn turn(&mut self) {
        let clock = self.clock.ms();
        let mut events = Vec::new();
        let mut collect = |event: Event<'_>| match event {
            Event::Connected { token } => events.push(Observed::Connected(token)),
            Event::RefusedPhysical { token } => events.push(Observed::RefusedPhysical(token)),
            Event::Refused {
                token,
                address,
                charged,
                ..
            } => events.push(Observed::Decided(
                token,
                Decided {
                    id: None,
                    address,
                    charged,
                },
            )),
            Event::Upgraded {
                token,
                id,
                address,
                charged,
                ..
            } => events.push(Observed::Decided(
                token,
                Decided {
                    id: Some(id),
                    address,
                    charged,
                },
            )),
            Event::Closed { .. } => events.push(Observed::Closed),
        };
        let _ = self.server.accept_ready(|| clock, &mut collect);
        self.server.read_ready(|| clock, &mut collect);
        for event in events {
            if let Observed::Decided(token, decision) = event {
                self.decisions.insert(token, decision);
            }
            self.events.push(event);
        }
    }
    /// Counters settle instantly here (single-threaded owner); the small sleep
    /// mirrors the C# oracle's settle window without any policy effect.
    fn settle(&mut self) {
        self.turn();
        std::thread::sleep(Duration::from_millis(20));
        self.turn();
    }
    fn new_token(&mut self, connection: i64) -> Vec<Observed> {
        let taken = std::mem::take(&mut self.events);
        let token = taken.iter().rev().find_map(|event| match event {
            Observed::Connected(token) | Observed::RefusedPhysical(token) => Some(*token),
            _ => None,
        });
        if let Some(token) = token {
            self.tokens.insert(connection, token);
        }
        taken
    }
    fn run(&mut self, script: &Value) {
        let actions = script["actions"].as_array().cloned().unwrap_or_default();
        for action in actions {
            let connection = action["connection"].as_i64().unwrap_or(0);
            let op = action["op"].as_str().unwrap_or("");
            let mut row = Row {
                step: self.step,
                connection,
                op: op.to_owned(),
                outcome: String::new(),
                ..Row::default()
            };
            match op {
                "connect" => {
                    let before = self.server.physical_table();
                    let client = TcpStream::connect(self.server.local_addr().expect("bound"))
                        .expect("loopback connect");
                    client
                        .set_read_timeout(Some(Duration::from_millis(4000)))
                        .ok();
                    self.clients.insert(connection, client);
                    self.turn();
                    let observed = self.new_token(connection);
                    let refused = observed
                        .iter()
                        .any(|event| matches!(event, Observed::RefusedPhysical(_)));
                    row.outcome = if refused {
                        "refused-physical"
                    } else {
                        "accepted"
                    }
                    .to_owned();
                    row.physical_key = charged(&before, &self.server.physical_table());
                    if refused {
                        // Wait for the abort the way the C# oracle does.
                        let mut scratch = [0u8; 8];
                        let stream = self.clients.get_mut(&connection).expect("client");
                        let _ = stream.read(&mut scratch);
                    }
                }
                "send" => {
                    let text = action["text"].as_str().unwrap_or("");
                    let data = text.as_bytes();
                    let chunk = action["chunk"]
                        .as_u64()
                        .map_or(data.len().max(1), |c| c as usize);
                    let stream = self.clients.get_mut(&connection).expect("client");
                    let mut offset = 0;
                    while offset < data.len() {
                        let end = (offset + chunk).min(data.len());
                        if stream.write_all(&data[offset..end]).is_err() {
                            row.outcome = "send-reset".to_owned();
                            break;
                        }
                        if chunk < data.len() {
                            std::thread::sleep(Duration::from_millis(1));
                        }
                        offset = end;
                    }
                    if row.outcome.is_empty() {
                        row.outcome = "sent".to_owned();
                    }
                    self.turn();
                }
                "response" => {
                    let mut all = Vec::new();
                    let mut buffer = [0u8; 8192];
                    let mut eof = false;
                    {
                        let stream = self.clients.get_mut(&connection).expect("client");
                        loop {
                            match stream.read(&mut buffer) {
                                Ok(0) => {
                                    eof = true;
                                    break;
                                }
                                Ok(count) => {
                                    all.extend_from_slice(&buffer[..count]);
                                    if all.windows(4).any(|w| w == b"\r\n\r\n") {
                                        break;
                                    }
                                }
                                Err(_) => {
                                    eof = socket_closed(stream);
                                    break;
                                }
                            }
                        }
                    }
                    let (status_line, headers, date, body, head_len) = parse_response(&all);
                    row.status_line = status_line;
                    row.headers = headers;
                    row.date_present = date;
                    row.body_hex = hex(&body);
                    if head_len == 0 {
                        row.outcome = if eof && all.is_empty() {
                            "closed"
                        } else {
                            "pending"
                        }
                        .to_owned();
                    } else {
                        row.status = status_code(&row.status_line);
                        row.outcome = if row.status == Some(101) {
                            "accepted"
                        } else {
                            "refused"
                        }
                        .to_owned();
                    }
                    self.settle();
                    if let Some(token) = self.tokens.get(&connection).copied()
                        && let Some(decision) = self.decisions.get(&token)
                    {
                        row.source_key = decision.charged.map(|key| key.to_string());
                        row.peer_id = decision.id;
                        // C# records PeerAddress only once a peer exists.
                        row.peer_address = decision.id.map(|_| decision.address.to_string());
                    }
                }
                "stall" => {
                    let delay = action["delayMs"].as_u64().unwrap_or(0);
                    std::thread::sleep(Duration::from_millis(delay));
                    row.outcome = "stalled".to_owned();
                }
                "close" => {
                    if let Some(stream) = self.clients.remove(&connection) {
                        let _ = stream.shutdown(std::net::Shutdown::Both);
                    }
                    self.settle();
                    row.outcome = "closed".to_owned();
                }
                "set_next_id" => {
                    self.server
                        .set_next_id(action["value"].as_u64().unwrap_or(0));
                    row.outcome = "set".to_owned();
                }
                "shutdown" => {
                    self.server.shutdown(|_| {});
                    row.outcome = "shutdown".to_owned();
                    self.turn();
                }
                other => panic!("unknown op {other}"),
            }
            // A request may only be detected after the settle turn (e.g. a
            // refusal closes the socket); take the last stable counters.
            if op != "close" {
                self.settle();
            }
            let physical = self.server.physical_counters();
            let source = self.server.source_counters();
            row.physical_attempts = physical.attempts;
            row.physical_live = physical.live;
            row.physical_pending = physical.pending;
            row.physical_sources = physical.sources;
            row.source_attempts = source.attempts;
            row.source_live = source.live;
            row.source_pending = source.pending;
            row.source_sources = source.sources;
            self.rows.push(row);
            self.step += 1;
        }
    }
}

fn listen() -> std::io::Result<()> {
    let settings = Settings {
        enabled: true,
        allowed_origins: vec!["http://localhost".to_owned()],
        allow_loopback_development: true,
        ..Settings::default()
    };
    let mut server = Server::bind(SocketAddr::from(([127, 0, 0, 1], 0)), settings)?;
    let address = server.local_addr()?;
    println!("{}", address.port());
    let _ = std::io::stdout().flush();
    let deadline = Instant::now() + Duration::from_secs(10);
    let mut token = None;
    while Instant::now() < deadline && token.is_none() {
        let clock = Instant::now();
        let mut upgraded = None;
        server.accept_ready(|| clock.elapsed().as_millis() as i64, |_| {})?;
        server.read_ready(
            || clock.elapsed().as_millis() as i64,
            |event| {
                if let Event::Upgraded {
                    token: accepted, ..
                } = event
                {
                    upgraded = Some(accepted);
                }
            },
        );
        token = upgraded;
        if token.is_none() {
            std::thread::sleep(Duration::from_millis(5));
        }
    }
    match token {
        Some(token) => {
            let head = server.request_head(token).unwrap_or(&[]);
            println!("request {}", hex(head));
            println!("status {}", Status::SwitchingProtocols.line());
            println!(
                "address {}",
                server
                    .address(token)
                    .map(|a| a.to_string())
                    .unwrap_or_default()
            );
        }
        None => {
            println!("request ");
            println!("status TIMEOUT");
        }
    }
    let _ = std::io::stdout().flush();
    let mut line = String::new();
    let _ = std::io::stdin().lock().read_line(&mut line);
    Ok(())
}

fn quantile(values: &[f64], q: f64) -> f64 {
    let mut sorted = values.to_vec();
    sorted.sort_by(|a, b| a.partial_cmp(b).expect("finite"));
    let index = ((sorted.len() as f64 * q).ceil() as usize)
        .saturating_sub(1)
        .min(sorted.len() - 1);
    sorted[index]
}

/// Warmed parse/decide region: the same request bytes, no sockets, no
/// allocation. Bracketed by the existing H23 preload markers so the external
/// Linux/glibc meter can prove zero requests.
fn decide_bench(iterations: usize) -> (f64, f64) {
    let settings = Settings {
        enabled: true,
        allowed_origins: vec!["http://localhost".to_owned()],
        allow_loopback_development: true,
        attempts_per_window: 100_000_000,
        attempts_per_ip_per_window: 100_000_000,
        max_connections: 200_000,
        max_per_ip: 200_000,
        ..Settings::default()
    };
    let bytes = REQUEST.as_bytes();
    let peer: IpAddr = "127.0.0.1".parse().expect("loopback");
    let mut sources = Admission::new(&settings, &[]);
    let mut next_id = 0u64;
    let run = |sources: &mut Admission, next_id: &mut u64| {
        let head = parse_head(bytes).expect("head");
        let outcome = decide(&settings, true, peer, true, &head, 1, 0, sources, next_id);
        let mut key = [0u8; 28];
        if let Decision::Accept { id } = outcome.decision {
            key = accept_key(head.first("Sec-WebSocket-Key").unwrap_or_default());
            std::hint::black_box(id);
        }
        if let Some(lease) = outcome.lease {
            sources.release(lease);
        }
        std::hint::black_box(key);
    };
    for _ in 0..2000 {
        run(&mut sources, &mut next_id);
    }
    let mut samples = Vec::with_capacity(iterations);
    io::stderr()
        .write_all(b"RS_H23_POPULATION_BEGIN\n")
        .expect("marker");
    for _ in 0..iterations {
        let start = Instant::now();
        run(&mut sources, &mut next_id);
        samples.push(start.elapsed().as_nanos() as f64);
    }
    io::stderr()
        .write_all(b"RS_H23_POPULATION_END\n")
        .expect("marker");
    let mean = samples.iter().sum::<f64>() / samples.len() as f64;
    let mut sorted = samples.clone();
    sorted.sort_by(|a, b| a.partial_cmp(b).expect("finite"));
    (sorted[iterations / 2], mean)
}

fn bench(count: usize, warmup: usize) -> std::io::Result<bool> {
    let settings = Settings {
        enabled: true,
        allowed_origins: vec!["http://localhost".to_owned()],
        allow_loopback_development: true,
        max_connections: 200_000,
        max_per_ip: 200_000,
        max_pending: 4096,
        attempts_per_window: 100_000_000,
        attempts_per_ip_per_window: 100_000_000,
        ..Settings::default()
    };
    let mut server = Server::bind(SocketAddr::from(([127, 0, 0, 1], 0)), settings)?;
    let address = server.local_addr()?;
    let one = |server: &mut Server| -> bool {
        let mut client = TcpStream::connect(address).expect("connect");
        client
            .set_read_timeout(Some(Duration::from_millis(5000)))
            .ok();
        client.write_all(REQUEST.as_bytes()).expect("write");
        let now = std::time::SystemTime::now()
            .duration_since(std::time::UNIX_EPOCH)
            .map(|d| d.as_millis() as i64)
            .unwrap_or(0);
        let _ = server.accept_ready(|| now, |_| {});
        server.read_ready(|| now, |_| {});
        let mut all = Vec::new();
        let mut buffer = [0u8; 1024];
        loop {
            match client.read(&mut buffer) {
                Ok(0) => break,
                Ok(n) => {
                    all.extend_from_slice(&buffer[..n]);
                    if all.windows(4).any(|w| w == b"\r\n\r\n") {
                        return parse_response(&all).0.contains(" 101 ");
                    }
                }
                Err(_) => break,
            }
        }
        false
    };
    let mut accepted = false;
    for _ in 0..warmup {
        accepted |= one(&mut server);
    }
    let mut samples = Vec::with_capacity(count);
    for _ in 0..count {
        let start = Instant::now();
        let ok = one(&mut server);
        samples.push(start.elapsed().as_nanos() as f64);
        accepted &= ok;
    }
    let mut sorted = samples.clone();
    sorted.sort_by(|a, b| a.partial_cmp(b).expect("finite"));
    let mean = samples.iter().sum::<f64>() / samples.len() as f64;
    let (decide_median, decide_mean) = decide_bench(count);
    let report = json!({
        "mode": "upgrade-loopback",
        "upgrades": count,
        "medianNs": sorted[count / 2],
        "p99Ns": quantile(&samples, 0.99),
        "meanNs": mean,
        "sawAccepted": accepted,
        "region": "TCP connect + request write + response head read",
        "decide": {
            "iterations": count,
            "medianNs": decide_median,
            "meanNs": decide_mean,
            "region": "parse_head + forwarded resolve + admission decide + accept key; no sockets",
        },
    });
    println!("{}", serde_json::to_string_pretty(&report).expect("json"));
    Ok(accepted)
}

fn main() {
    let args: Vec<String> = std::env::args().collect();
    let mut code = 0;
    match args.get(1).map(String::as_str) {
        Some("alloc-control") => {
            io::stderr()
                .write_all(b"RS_H23_POPULATION_BEGIN\n")
                .expect("marker");
            let mut bytes = Vec::with_capacity(4096);
            bytes.resize(4096, 1u8);
            std::hint::black_box(&bytes);
            io::stderr()
                .write_all(b"RS_H23_POPULATION_END\n")
                .expect("marker");
        }
        Some("listen") => {
            if listen().is_err() {
                code = 1;
            }
        }
        Some("bench") => {
            let count = args.get(2).and_then(|v| v.parse().ok()).unwrap_or(1000);
            let warmup = args.get(3).and_then(|v| v.parse().ok()).unwrap_or(50);
            match bench(count, warmup) {
                Ok(accepted) => code = i32::from(!accepted),
                Err(error) => {
                    eprintln!("bench failed: {error}");
                    code = 1;
                }
            }
        }
        Some("run") => {
            let Some(path) = args.get(2) else {
                eprintln!("usage: ws_upgrade run <script.json>");
                std::process::exit(2);
            };
            let script: Value =
                serde_json::from_str(&std::fs::read_to_string(path).expect("script"))
                    .expect("script json");
            let settings = settings_from(&script["settings"]);
            let mut driver = Driver::new(settings).expect("bind");
            driver.run(&script);
            let rows: Vec<Value> = driver.rows.iter().map(Row::to_json).collect();
            println!(
                "{}",
                serde_json::to_string_pretty(&Value::Array(rows)).expect("dump")
            );
        }
        _ => {
            eprintln!("usage: ws_upgrade run|listen|bench");
            code = 2;
        }
    }
    let _ = MAX_HEAD_BYTES;
    std::process::exit(code);
}
