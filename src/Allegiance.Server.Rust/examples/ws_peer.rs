//! RS-H31 scripted/loopback driver for `net::ws_peer`.
//!
//! `run` replays an authored WebSocket frame script against the real upgrade
//! owner (`net::ws_upgrade`) plus the new framing/send-queue slice
//! (`net::ws_peer`) over real loopback sockets, and prints the canonical
//! observation dump that the independent C# oracle produces from production
//! Kestrel. `serve-logon` hosts one upgrade and answers the unchanged C# client's
//! real LOGONREQ through the Rust send queue. `bench` measures warmed per-message
//! queue cost. Test/IO proof only: no production backend.
//!
//! ```sh
//! cargo run --locked --example ws_peer -- run <script.json>
//! cargo run --locked --example ws_peer -- serve-logon
//! cargo run --locked --example ws_peer -- bench 100000
//! ```

use allegiance_server::net::ws_peer::{self, Peer, Reason, Settings, WriteOutcome};
use allegiance_server::net::ws_upgrade::{self, Event};
use allegiance_server::wire::messages_001_035::{LogonAck, LogonRequest};
use serde_json::{Map, Value, json};
use std::borrow::Cow;
use std::collections::BTreeMap;
use std::io::{self, Read, Write};
use std::net::{Shutdown, SocketAddr, TcpStream};
use std::time::{Duration, Instant};

const REQUEST: &str = "GET /game HTTP/1.1\r\nHost: 127.0.0.1\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n\
Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\nSec-WebSocket-Version: 13\r\n\
Origin: http://localhost\r\nSec-WebSocket-Protocol: allegiance-fed-v1\r\n\r\n";

fn now_ms() -> i64 {
    std::time::SystemTime::now()
        .duration_since(std::time::UNIX_EPOCH)
        .map(|d| d.as_millis() as i64)
        .unwrap_or(0)
}

/// A compact 64-bit FNV-1a witness for payload identity; the C# oracle uses the
/// same function so both sides compare identical digest text.
fn digest(bytes: &[u8]) -> String {
    let mut hash = 0xcbf2_9ce4_8422_2325u64;
    for byte in bytes {
        hash ^= *byte as u64;
        hash = hash.wrapping_mul(0x0000_0100_0000_01b3);
    }
    format!("{hash:016x}")
}

fn hex(bytes: &[u8]) -> String {
    bytes.iter().map(|b| format!("{b:02x}")).collect()
}

fn unhex(text: &str) -> Vec<u8> {
    let bytes = text.as_bytes();
    (0..bytes.len() / 2)
        .map(|i| {
            let high = (bytes[2 * i] as char).to_digit(16).expect("hex") as u8;
            let low = (bytes[2 * i + 1] as char).to_digit(16).expect("hex") as u8;
            (high << 4) | low
        })
        .collect()
}

/// Payload receipt: length, digest and (for short payloads) the literal bytes.
fn payload(prefix: &str, bytes: &[u8]) -> Value {
    let mut entry = Map::new();
    entry.insert("len".into(), json!(bytes.len()));
    entry.insert(format!("{prefix}Digest"), json!(digest(bytes)));
    if bytes.len() <= 64 {
        entry.insert(format!("{prefix}Hex"), json!(hex(bytes)));
    }
    Value::Object(entry)
}

fn settings_from(value: &Value) -> Settings {
    let mut settings = Settings::default();
    let number = |key: &str| value.get(key).and_then(Value::as_f64);
    if let Some(v) = number("inboundMessageCap") {
        settings.inbound_message_cap = v as usize;
    }
    if let Some(v) = number("serverInboundMaxFrame") {
        settings.server_inbound_max_frame = v as usize;
    }
    if let Some(v) = number("preLogonMaxMessageBytes") {
        settings.pre_logon_max_message_bytes = v as usize;
    }
    if let Some(v) = number("maxFragments") {
        settings.max_fragments = v as usize;
    }
    if let Some(v) = number("maxQueuedBytes") {
        settings.max_queued_bytes = v as i64;
    }
    if let Some(v) = number("maxQueuedEntries") {
        settings.max_queued_entries = v as usize;
    }
    if let Some(v) = number("idleTimeoutSeconds") {
        settings.idle_timeout_ms = (v * 1000.0) as i64;
    }
    if let Some(v) = number("fragmentProgressTimeoutSeconds") {
        settings.fragment_progress_timeout_ms = (v * 1000.0) as i64;
    }
    if let Some(v) = number("messageTimeoutSeconds") {
        settings.message_timeout_ms = (v * 1000.0) as i64;
    }
    if let Some(v) = number("authenticationTimeoutSeconds") {
        settings.authentication_timeout_ms = (v * 1000.0) as i64;
    }
    if let Some(v) = number("maxGuaranteedAgeSeconds") {
        settings.max_guaranteed_age_ms = (v * 1000.0) as i64;
    }
    if let Some(v) = number("sendTimeoutSeconds") {
        settings.send_timeout_ms = (v * 1000.0) as i64;
    }
    settings
}

fn upgrade_settings() -> ws_upgrade::Settings {
    ws_upgrade::Settings {
        enabled: true,
        path: "/game".into(),
        allowed_origins: vec!["http://localhost".into()],
        allow_loopback_development: true,
        attempts_per_window: 1_000_000,
        attempts_per_ip_per_window: 1_000_000,
        max_connections: 4096,
        max_per_ip: 4096,
        max_pending: 4096,
        ..ws_upgrade::Settings::default()
    }
}

/// One upgraded connection: the framing owner, its leases and per-step receipts.
struct Session {
    peer: Peer,
    upgraded: ws_upgrade::Upgraded,
    delivered: Vec<Vec<u8>>,
    previous: ws_peer::Counters,
    previous_disconnect: u64,
    /// The C# `BeforeWriteForTesting` gate: the writer takes the head frame and
    /// stops before any byte reaches the socket.
    holding: bool,
}

impl Session {
    /// One readiness/monitor turn, mirroring the C# read, writer and monitor tasks.
    fn pump(&mut self) {
        let mut delivered = Vec::new();
        let turn = self
            .peer
            .read_ready(now_ms, |message| delivered.push(message.to_vec()));
        if std::env::var("WS_PEER_TRACE").is_ok() {
            eprintln!("pump turn={turn:?} closed={}", self.peer.is_closed());
        }
        self.delivered.extend(delivered);
        if !self.holding {
            for _ in 0..64 {
                if self.peer.write_ready(now_ms()) != WriteOutcome::Sent {
                    break;
                }
            }
        }
        let now = now_ms();
        self.peer.monitor(now);
        self.peer.receive_timed_out(now);
    }
}

struct Driver {
    server: ws_upgrade::Server,
    sessions: BTreeMap<i64, Session>,
    clients: BTreeMap<i64, TcpStream>,
    rows: Vec<Value>,
    step: i64,
}

impl Driver {
    fn new() -> io::Result<Self> {
        let server =
            ws_upgrade::Server::bind(SocketAddr::from(([127, 0, 0, 1], 0)), upgrade_settings())?;
        Ok(Self {
            server,
            sessions: BTreeMap::new(),
            clients: BTreeMap::new(),
            rows: Vec::new(),
            step: 0,
        })
    }
    /// Serve the upgrade owner until `Upgraded` is observed (or the deadline).
    fn serve_upgrade(&mut self) -> Option<u64> {
        let deadline = Instant::now() + Duration::from_secs(5);
        let mut token = None;
        while Instant::now() < deadline && token.is_none() {
            self.server
                .accept_ready(now_ms, |event| {
                    if let Event::Upgraded { token: t, .. } = event {
                        token = Some(t);
                    }
                })
                .expect("accept");
            self.server.read_ready(now_ms, |event| {
                if let Event::Upgraded { token: t, .. } = event {
                    token = Some(t);
                }
            });
            if token.is_none() {
                std::thread::sleep(Duration::from_millis(2));
            }
        }
        token
    }
    fn receipts(&mut self) -> Value {
        let mut counters = ws_peer::Counters::default();
        let mut disconnects: BTreeMap<String, u64> = BTreeMap::new();
        let mut high_water = (0i64, 0usize);
        let (mut ordered, mut stream) = (0usize, 0usize);
        let mut bytes = 0i64;
        let mut entries = 0usize;
        let mut peers = 0i64;
        let (mut enqueued, mut written) = (0i64, 0i64);
        for session in self.sessions.values_mut() {
            let current = session.peer.counters();
            counters.sends += current.sends - session.previous.sends;
            counters.sent_bytes += current.sent_bytes - session.previous.sent_bytes;
            counters.drops += current.drops - session.previous.drops;
            counters.dropped_bytes += current.dropped_bytes - session.previous.dropped_bytes;
            for class in 0..4 {
                counters.coalesced[class] +=
                    current.coalesced[class] - session.previous.coalesced[class];
                counters.shed[class] += current.shed[class] - session.previous.shed[class];
            }
            session.previous = current;
            let water = session.peer.take_high_water();
            high_water.0 = high_water.0.max(water.0);
            high_water.1 = high_water.1.max(water.1);
            if let Some((name, count)) = session.peer.disconnect() {
                let delta = count - session.previous_disconnect;
                session.previous_disconnect = count;
                if delta > 0 {
                    *disconnects.entry(name.to_owned()).or_insert(0) += delta;
                }
            }
            enqueued += session.peer.total_enqueued();
            written += session.peer.total_written();
            if !session.peer.is_closed() {
                let sample = session.peer.sample(now_ms());
                ordered = ordered.max(sample.ordered);
                stream = stream.max(sample.stream);
                bytes += sample.bytes;
                entries = entries.max(session.peer.storage().1);
                peers += 1;
            }
        }
        let mut receipt = Map::new();
        receipt.insert("sends".into(), json!(counters.sends));
        receipt.insert("sentBytes".into(), json!(counters.sent_bytes));
        receipt.insert("drops".into(), json!(counters.drops));
        receipt.insert("droppedBytes".into(), json!(counters.dropped_bytes));
        receipt.insert("queueBytesHighWater".into(), json!(high_water.0));
        receipt.insert("queueEntriesHighWater".into(), json!(high_water.1));
        receipt.insert("ordered".into(), json!(ordered));
        receipt.insert("stream".into(), json!(stream));
        receipt.insert("queuedBytes".into(), json!(bytes));
        receipt.insert("queuedEntries".into(), json!(entries));
        receipt.insert("peers".into(), json!(peers));
        receipt.insert("enqueued".into(), json!(enqueued));
        receipt.insert("written".into(), json!(written));
        receipt.insert("coalesced".into(), json!(counters.coalesced.to_vec()));
        receipt.insert("shed".into(), json!(counters.shed.to_vec()));
        receipt.insert(
            "disconnects".into(),
            Value::Object(
                disconnects
                    .into_iter()
                    .map(|(name, count)| (name, json!(count)))
                    .collect(),
            ),
        );
        Value::Object(receipt)
    }
    fn run(&mut self, script: &Value) {
        let settings = settings_from(&script["settings"]);
        for action in script["actions"].as_array().cloned().unwrap_or_default() {
            let connection = action["connection"].as_i64().unwrap_or(0);
            let op = action["op"].as_str().unwrap_or("").to_owned();
            let body = if action.get("hex").is_some() {
                unhex(action["hex"].as_str().unwrap_or(""))
            } else {
                action["text"].as_str().unwrap_or("").as_bytes().to_vec()
            };
            let mut row = Map::new();
            row.insert("step".into(), json!(self.step));
            row.insert("connection".into(), json!(connection));
            row.insert("op".into(), json!(op.clone()));
            let mut outcome = String::new();
            let mut frames: Vec<Value> = Vec::new();
            let mut closed = false;
            match op.as_str() {
                "upgrade" => {
                    let address = self.server.local_addr().expect("addr");
                    let mut client = TcpStream::connect(address).expect("connect");
                    // The C# oracle's TcpClient uses NoDelay; keep the two sides'
                    // small authored writes segment-identical (Nagle off).
                    client.set_nodelay(true).ok();
                    client
                        .set_read_timeout(Some(Duration::from_millis(4000)))
                        .ok();
                    client.write_all(REQUEST.as_bytes()).expect("request");
                    // Service the upgrade first (the 101 head is written by the
                    // owner), then consume the head so later reads see frames only.
                    let token = self.serve_upgrade();
                    let mut head = Vec::new();
                    let mut buffer = [0u8; 512];
                    while !head.windows(4).any(|w| w == b"\r\n\r\n") {
                        match client.read(&mut buffer) {
                            Ok(0) => break,
                            Ok(count) => head.extend_from_slice(&buffer[..count]),
                            Err(_) => break,
                        }
                    }
                    let status = String::from_utf8_lossy(&head)
                        .lines()
                        .next()
                        .unwrap_or("")
                        .to_owned();
                    outcome = if token.is_some() && status.contains(" 101 ") {
                        "accepted".to_owned()
                    } else {
                        "refused".to_owned()
                    };
                    if let Some(token) = token {
                        let mut upgraded = self.server.detach(token).expect("detach");
                        let stream = upgraded.take_stream().expect("socket");
                        let peer = Peer::new(stream, settings.clone(), now_ms()).expect("peer");
                        self.sessions.insert(
                            connection,
                            Session {
                                peer,
                                upgraded,
                                delivered: Vec::new(),
                                previous: ws_peer::Counters::default(),
                                previous_disconnect: 0,
                                holding: false,
                            },
                        );
                    }
                    client
                        .set_read_timeout(Some(Duration::from_millis(200)))
                        .ok();
                    self.clients.insert(connection, client);
                }
                "authenticate" => {
                    if let Some(session) = self.sessions.get_mut(&connection) {
                        session.peer.mark_authenticated(now_ms());
                        session.pump();
                    }
                    outcome = "authenticated".to_owned();
                }
                "frame" => {
                    let chunk = action["chunk"].as_u64().unwrap_or(0) as usize;
                    if let Some(client) = self.clients.get_mut(&connection) {
                        if chunk == 0 || chunk >= body.len() {
                            outcome = match client.write_all(&body) {
                                Ok(()) => "sent".to_owned(),
                                Err(_) => "send-reset".to_owned(),
                            };
                        } else {
                            let mut offset = 0;
                            let mut reset = false;
                            while offset < body.len() {
                                let end = (offset + chunk).min(body.len());
                                if client.write_all(&body[offset..end]).is_err() {
                                    reset = true;
                                    break;
                                }
                                std::thread::sleep(Duration::from_millis(1));
                                offset = end;
                            }
                            outcome = if reset { "send-reset" } else { "sent" }.to_owned();
                        }
                    }
                    if let Some(session) = self.sessions.get_mut(&connection) {
                        session.pump();
                    }
                }
                "recv" => {
                    let timeout = action["timeoutMs"].as_u64().unwrap_or(150);
                    let mut all = Vec::new();
                    if let Some(client) = self.clients.get_mut(&connection) {
                        client
                            .set_read_timeout(Some(Duration::from_millis(timeout)))
                            .ok();
                        let mut buffer = [0u8; 4096];
                        loop {
                            match client.read(&mut buffer) {
                                Ok(0) => {
                                    closed = true;
                                    break;
                                }
                                Ok(count) => all.extend_from_slice(&buffer[..count]),
                                Err(error) if error.kind() == io::ErrorKind::WouldBlock => break,
                                Err(_) => {
                                    closed = true;
                                    break;
                                }
                            }
                        }
                    }
                    let mut at = 0;
                    while at + 2 <= all.len() {
                        let first = all[at];
                        let mut length = (all[at + 1] & 0x7F) as usize;
                        let mut header = 2;
                        if length == 126 && at + 4 <= all.len() {
                            length = u16::from_be_bytes([all[at + 2], all[at + 3]]) as usize;
                            header = 4;
                        } else if length == 127 && at + 10 <= all.len() {
                            let mut wide = [0u8; 8];
                            wide.copy_from_slice(&all[at + 2..at + 10]);
                            length = u64::from_be_bytes(wide) as usize;
                            header = 10;
                        }
                        if at + header + length > all.len() {
                            break;
                        }
                        let mut frame = Map::new();
                        frame.insert("opcode".into(), json!(first & 0x0F));
                        frame.insert("fin".into(), json!(first & 0x80 != 0));
                        if let Some(receipt) =
                            payload("payload", &all[at + header..at + header + length]).as_object()
                        {
                            for (key, value) in receipt {
                                frame.insert(key.clone(), value.clone());
                            }
                        }
                        frames.push(Value::Object(frame));
                        at += header + length;
                    }
                    if let Some(session) = self.sessions.get_mut(&connection) {
                        session.pump();
                    }
                    outcome = if !frames.is_empty() {
                        "read".to_owned()
                    } else if closed {
                        "closed".to_owned()
                    } else {
                        "empty".to_owned()
                    };
                }
                "queue" => {
                    let kind = action["kind"].as_str().unwrap_or("send");
                    let key = action["key"].as_i64().unwrap_or(0) as i32;
                    if let Some(session) = self.sessions.get_mut(&connection) {
                        let reason = match kind {
                            "coalesce" => session.peer.send_coalescing(&body, key, now_ms()),
                            "guaranteed" => {
                                session
                                    .peer
                                    .send_guaranteed_coalescing(&body, key, now_ms())
                            }
                            _ => session.peer.send(&body, now_ms()),
                        };
                        session.pump();
                        outcome = format!("queued:{}", reason.name());
                    }
                }
                "gate" => {
                    if let Some(session) = self.sessions.get_mut(&connection) {
                        session.holding = true;
                    }
                    outcome = "gated".to_owned();
                }
                "hold" => {
                    if let Some(session) = self.sessions.get_mut(&connection) {
                        let mut held = false;
                        for _ in 0..50 {
                            if session.peer.hold(now_ms()) {
                                held = true;
                                break;
                            }
                            std::thread::sleep(Duration::from_millis(2));
                        }
                        session.holding = true;
                        outcome = if held { "held" } else { "empty" }.to_owned();
                    }
                }
                "release" => {
                    if let Some(session) = self.sessions.get_mut(&connection) {
                        session.holding = false;
                        let mut last = WriteOutcome::Idle;
                        for _ in 0..64 {
                            last = session.peer.write_ready(now_ms());
                            if last != WriteOutcome::Sent {
                                break;
                            }
                        }
                        outcome = match last {
                            WriteOutcome::FlushClosed => "flushed".to_owned(),
                            WriteOutcome::Pending => "pending".to_owned(),
                            _ => "released".to_owned(),
                        };
                        session.pump();
                    }
                }
                "flush" => {
                    if let Some(session) = self.sessions.get_mut(&connection) {
                        session.peer.close_after_flush(now_ms());
                        let mut last = WriteOutcome::Idle;
                        for _ in 0..64 {
                            last = session.peer.write_ready(now_ms());
                            if last != WriteOutcome::Sent {
                                break;
                            }
                        }
                        outcome = if last == WriteOutcome::FlushClosed {
                            "flushed".to_owned()
                        } else {
                            "pending".to_owned()
                        };
                        session.pump();
                    }
                }
                "cancel" => {
                    if let Some(session) = self.sessions.get_mut(&connection) {
                        session.peer.close(Reason::ReadErrorOrEof, None);
                        session.pump();
                    }
                    outcome = "cancelled".to_owned();
                }
                "stall" => {
                    let delay = action["delayMs"].as_u64().unwrap_or(0);
                    let end = Instant::now() + Duration::from_millis(delay);
                    while Instant::now() < end {
                        if let Some(session) = self.sessions.get_mut(&connection) {
                            session.pump();
                        }
                        std::thread::sleep(Duration::from_millis(5));
                    }
                    outcome = "stalled".to_owned();
                }
                "close" => {
                    if let Some(client) = self.clients.remove(&connection) {
                        let _ = client.shutdown(Shutdown::Both);
                    }
                    if let Some(session) = self.sessions.get_mut(&connection) {
                        session.pump();
                        session.pump();
                        self.server.release_upgraded(&mut session.upgraded);
                    }
                    outcome = "closed".to_owned();
                }
                other => panic!("unknown op {other}"),
            }
            row.insert("outcome".into(), json!(outcome));
            row.insert("closed".into(), json!(closed));
            row.insert("frames".into(), Value::Array(frames));
            let delivered: Vec<Value> = self
                .sessions
                .get_mut(&connection)
                .map(|session| {
                    session
                        .delivered
                        .drain(..)
                        .map(|message| payload("message", &message))
                        .collect()
                })
                .unwrap_or_default();
            row.insert("delivered".into(), Value::Array(delivered));
            row.insert("receipts".into(), self.receipts());
            let sorted: BTreeMap<String, Value> = row.into_iter().collect();
            self.rows.push(Value::Object(sorted.into_iter().collect()));
            self.step += 1;
        }
    }
}

/// The unchanged C# client path: answer a real LOGONREQ through the Rust queue.
fn serve_logon() -> io::Result<()> {
    let mut server =
        ws_upgrade::Server::bind(SocketAddr::from(([127, 0, 0, 1], 0)), upgrade_settings())?;
    println!("{}", server.local_addr()?.port());
    io::stdout().flush()?;
    let deadline = Instant::now() + Duration::from_secs(10);
    let mut token = None;
    while Instant::now() < deadline && token.is_none() {
        server.accept_ready(now_ms, |event| {
            if let Event::Upgraded { token: t, .. } = event {
                token = Some(t);
            }
        })?;
        server.read_ready(now_ms, |event| {
            if let Event::Upgraded { token: t, .. } = event {
                token = Some(t);
            }
        });
        if token.is_none() {
            std::thread::sleep(Duration::from_millis(2));
        }
    }
    let Some(token) = token else {
        println!("{{}}");
        return Ok(());
    };
    let mut upgraded = server.detach(token).expect("detach");
    let mut peer = Peer::new(
        upgraded.take_stream().expect("socket"),
        Settings::default(),
        now_ms(),
    )?;
    let deadline = Instant::now() + Duration::from_secs(10);
    let mut request: Option<Vec<u8>> = None;
    while Instant::now() < deadline && request.is_none() {
        let mut delivered = Vec::new();
        peer.read_ready(now_ms, |message| delivered.push(message.to_vec()));
        for _ in 0..4 {
            if peer.write_ready(now_ms()) != WriteOutcome::Sent {
                break;
            }
        }
        request = delivered.into_iter().next();
        if peer.is_closed() {
            break;
        }
        std::thread::sleep(Duration::from_millis(2));
    }
    let Some(request) = request else {
        println!("{{}}");
        return Ok(());
    };
    // The Rust decoder checks the real LOGONREQ shape (fmid, cbmsg, identity).
    let decoded = LogonRequest::decode(&request).expect("LOGONREQ");
    let name = decoded
        .body
        .character_name
        .as_deref()
        .map(|bytes| {
            String::from_utf8_lossy(bytes)
                .trim_end_matches('\0')
                .to_owned()
        })
        .unwrap_or_default();
    let receipt = json!({
        "request": payload("request", &request),
        "decoded": {
            "fmid": LogonRequest::FMID,
            "characterName": name,
            "fedsrvVer": decoded.body.fedsrv_ver,
            "versionMatches": decoded.version_matches(),
            "crcFileList": decoded.body.crc_file_list,
        },
    });
    // The server's fixture reply, encoded by the Rust wire engine.
    let reply = LogonAck {
        time_server: 12_345_678,
        ship_id: 42,
        f_validated: true,
        f_retry: false,
        cookie: 7,
        char_name_or_failure_reason: Some(Cow::Borrowed(b"rs-h31-pilot")),
    };
    let mut bytes = vec![0u8; LogonAck::FIXED_SIZE + 16];
    let used = reply.encode(&mut bytes).expect("encode");
    bytes.truncate(used);
    peer.send(&bytes, now_ms());
    for _ in 0..16 {
        if peer.write_ready(now_ms()) != WriteOutcome::Sent {
            break;
        }
    }
    println!(
        "{}",
        serde_json::to_string(&json!({
            "receipt": receipt,
            "reply": payload("reply", &bytes),
            "replyHex": hex(&bytes),
        }))?
    );
    io::stdout().flush()?;
    let end = Instant::now() + Duration::from_secs(5);
    while Instant::now() < end && !peer.is_closed() {
        peer.read_ready(now_ms, |_| {});
        std::thread::sleep(Duration::from_millis(5));
    }
    server.release_upgraded(&mut upgraded);
    Ok(())
}

/// Warmed queue cost: coalescing replace, take and complete of one 512-byte frame.
fn bench(count: usize) -> io::Result<()> {
    let settings = Settings::default();
    let payload = vec![0x5Au8; 512];
    let mut queue = ws_peer::SendQueue::new(&settings);
    for index in 0..2_000 {
        queue.enqueue(&payload, 7, false, index as i64);
        if queue.take() {
            queue.complete();
        }
    }
    let mut samples = Vec::with_capacity(count);
    for index in 0..count {
        let start = Instant::now();
        queue.enqueue(&payload, 7, false, index as i64);
        if queue.take() {
            queue.complete();
        }
        samples.push(start.elapsed().as_nanos() as f64);
    }
    let mut sorted = samples.clone();
    sorted.sort_by(|a, b| a.partial_cmp(b).expect("finite"));
    let mean = samples.iter().sum::<f64>() / samples.len() as f64;
    let report = json!({
        "mode": "ws-peer-queue",
        "iterations": count,
        "medianNs": sorted[count / 2],
        "p99Ns": sorted[count * 99 / 100],
        "meanNs": mean,
        "region": "enqueue+coalesce replace / take / complete of one 512-byte frame; no sockets",
    });
    println!("{}", serde_json::to_string_pretty(&report)?);
    Ok(())
}

/// Report-only per-message round trip at N peers: one masked 512-byte frame
/// written by the client, parsed/assembled/delivered, then one 512-byte reply
/// queued and written back. Same region the C# production transport measures.
fn bench_peers(messages: usize, peers: usize) -> io::Result<()> {
    let payload = vec![0x5Au8; 512];
    let mask = [0x12u8, 0x34, 0x56, 0x78];
    let mut frame = Vec::with_capacity(8 + payload.len());
    frame.push(0x82);
    frame.push(0x80 | 126);
    frame.extend_from_slice(&(payload.len() as u16).to_be_bytes());
    frame.extend_from_slice(&mask);
    for (index, byte) in payload.iter().enumerate() {
        frame.push(byte ^ mask[index & 3]);
    }
    let mut pairs = Vec::with_capacity(peers);
    for _ in 0..peers {
        let listener = std::net::TcpListener::bind(("127.0.0.1", 0))?;
        let client = TcpStream::connect(listener.local_addr()?)?;
        let (server, _) = listener.accept()?;
        client.set_nodelay(true).ok();
        client.set_read_timeout(Some(Duration::from_secs(5))).ok();
        pairs.push((Peer::new(server, Settings::default(), now_ms())?, client));
    }
    let mut reply = [0u8; 516];
    let mut samples = Vec::with_capacity(messages);
    for index in 0..messages {
        let slot = index % peers;
        let (peer, client) = &mut pairs[slot];
        let start = Instant::now();
        client.write_all(&frame)?;
        let deadline = Instant::now() + Duration::from_secs(5);
        while Instant::now() < deadline {
            if peer.read_ready(now_ms, |_| {}) == ws_peer::Turn::Message {
                break;
            }
            std::thread::yield_now();
        }
        peer.send(&payload, now_ms());
        while peer.write_ready(now_ms()) == WriteOutcome::Sent {}
        client.read_exact(&mut reply)?;
        samples.push(start.elapsed().as_nanos() as f64);
    }
    let mut sorted = samples.clone();
    sorted.sort_by(|a, b| a.partial_cmp(b).expect("finite"));
    let mean = samples.iter().sum::<f64>() / samples.len() as f64;
    let report = json!({
        "mode": "ws-peer-peers",
        "peers": peers,
        "messagesPerPeer": messages / peers,
        "messages": messages,
        "medianNs": sorted[messages / 2],
        "p99Ns": sorted[messages * 99 / 100],
        "meanNs": mean,
        "region": "one 512-byte masked frame in (parse/assemble/deliver) + one 512-byte reply out (queue/write) over loopback, round robin",
    });
    println!("{}", serde_json::to_string_pretty(&report)?);
    Ok(())
}

fn main() {
    let args: Vec<String> = std::env::args().collect();
    let mut code = 0;
    match args.get(1).map(String::as_str) {
        Some("serve-logon") => {
            if serve_logon().is_err() {
                code = 1;
            }
        }
        Some("bench") => {
            let count = args.get(2).and_then(|v| v.parse().ok()).unwrap_or(100_000);
            if bench(count).is_err() {
                code = 1;
            }
        }
        Some("bench-peers") => {
            let messages = args.get(2).and_then(|v| v.parse().ok()).unwrap_or(4_000);
            let peers = args.get(3).and_then(|v| v.parse().ok()).unwrap_or(1);
            if let Err(error) = bench_peers(messages, peers) {
                eprintln!("{error:?}");
                code = 1;
            }
        }
        Some("run") => {
            let Some(path) = args.get(2) else {
                eprintln!("usage: ws_peer run <script.json>");
                std::process::exit(2);
            };
            let script: Value =
                serde_json::from_str(&std::fs::read_to_string(path).expect("script"))
                    .expect("script json");
            let mut driver = Driver::new().expect("bind");
            driver.run(&script);
            println!(
                "{}",
                serde_json::to_string_pretty(&Value::Array(driver.rows)).expect("dump")
            );
        }
        _ => {
            eprintln!("usage: ws_peer run|serve-logon|bench");
            code = 2;
        }
    }
    std::process::exit(code);
}
