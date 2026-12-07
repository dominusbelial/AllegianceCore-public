//! RS-H30: the WebSocket upgrade half of `WebSocketServerTransport.cs:57-149`
//! (HTTP/1 request, path, exact Origin, subprotocol, accept key, forwarded
//! source, per-source rate leases, handshake deadline), `WebSocketConfig.cs:7-69`
//! and `WebSocketAdmission.cs:8-82`. Framing after the upgrade, the send queue,
//! TLS and message semantics are later sessions.
//!
//! Native reference: TCP admission notification `FedSrv/FedSrv.CPP:4536-4546`;
//! the DirectPlay-era clients never speak HTTP, so every HTTP/WS policy below is
//! explicitly a C# port policy (`Inc/messagecore.h` defines DPID only).
//!
//! Safe Rust only (`#![forbid(unsafe_code)]` at the crate root). No dependency:
//! SHA-1, Base64 and the RFC 1123 Date header are implemented here in a few
//! dozen lines each. Steady-state parsing, deciding and responding allocate
//! nothing: the request head borrows the caller's read buffer, headers live in a
//! fixed array, the response is a fixed 256-byte buffer and admission lookups
//! are hash lookups of existing entries (a first-seen source allocates once).
//!
//! Ordering is C#'s exactly: physical connection admission (accept), then per
//! request 429 (attempt quota), 404 (path/query/method), 403 (transport
//! privilege), 403 (Origin), 400 (upgrade/subprotocol), 408 (handshake
//! deadline), 429 (live/pending leases), 503 (uint32 id exhaustion), 101.

use crate::config::ResolvedConfig;
use crate::transport::tcp_read::source_budget_key;
use std::collections::HashMap;
use std::io::{self, Read, Write};
use std::net::{IpAddr, Shutdown, TcpListener, TcpStream};

/// `WebSocketConfig.Subprotocol` / `WebSocketServerTransport.Subprotocol`.
pub const SUBPROTOCOL: &str = "allegiance-fed-v1";
/// RFC 6455 accept-key GUID.
const ACCEPT_GUID: &[u8] = b"258EAFA5-E914-47DA-95CA-C5AB0DC85B11";
/// Kestrel `MaxRequestHeadersTotalSize` (`WebSocketServerTransport.cs:74`).
pub const MAX_HEAD_BYTES: usize = 16 * 1024;
/// Kestrel `MaxRequestHeaderCount` (`WebSocketServerTransport.cs:75`).
pub const MAX_HEADER_COUNT: usize = 32;
/// Kestrel default `MaxRequestLineSize`.
pub const MAX_REQUEST_LINE: usize = 8 * 1024;
/// Largest response head this module emits (101 with protocol and accept key).
const RESPONSE_CAPACITY: usize = 256;

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Settings {
    pub enabled: bool,
    pub path: String,
    pub allowed_origins: Vec<String>,
    pub known_proxies: Vec<IpAddr>,
    pub allow_loopback_development: bool,
    pub max_connections: usize,
    pub max_per_ip: usize,
    pub max_pending: usize,
    pub attempts_per_window: usize,
    pub attempts_per_ip_per_window: usize,
    pub max_tracked_sources: usize,
    pub handshake_window_ms: i64,
    pub handshake_timeout_ms: i64,
}
impl Default for Settings {
    fn default() -> Self {
        Self {
            enabled: false,
            path: "/game".into(),
            allowed_origins: Vec::new(),
            known_proxies: Vec::new(),
            allow_loopback_development: false,
            max_connections: 1024,
            max_per_ip: 64,
            max_pending: 256,
            attempts_per_window: 2048,
            attempts_per_ip_per_window: 128,
            max_tracked_sources: 4096,
            handshake_window_ms: 60_000,
            handshake_timeout_ms: 10_000,
        }
    }
}
impl Settings {
    /// Consume H17's resolved `webSocket.*` values (CLI/env/default precedence
    /// already applied). Missing leaves fall back to the C# defaults.
    pub fn from_config(config: &ResolvedConfig) -> Self {
        let value = |key: &str| config.effective.get(key);
        let number =
            |key: &str, fallback: f64| value(key).and_then(|v| v.as_f64()).unwrap_or(fallback);
        let integer = |key: &str, fallback: usize| number(key, fallback as f64).max(0.0) as usize;
        let strings = |key: &str| {
            let mut items = Vec::new();
            for index in 0.. {
                let Some(item) = value(&format!("{key}[{index}]")).and_then(|v| v.as_str()) else {
                    break;
                };
                items.push(item.to_owned());
            }
            items
        };
        Self {
            enabled: value("webSocket.enabled")
                .and_then(|v| v.as_bool())
                .unwrap_or(false),
            path: value("webSocket.path")
                .and_then(|v| v.as_str())
                .unwrap_or("/game")
                .to_owned(),
            allowed_origins: strings("webSocket.allowedOrigins"),
            known_proxies: strings("webSocket.knownProxies")
                .iter()
                .filter_map(|s| s.parse::<IpAddr>().ok())
                .collect(),
            allow_loopback_development: value("webSocket.allowLoopbackDevelopment")
                .and_then(|v| v.as_bool())
                .unwrap_or(false),
            max_connections: integer("webSocket.maxConnections", 1024),
            max_per_ip: integer("webSocket.maxConnectionsPerIp", 64),
            max_pending: integer("webSocket.maxPendingHandshakes", 256),
            attempts_per_window: integer("webSocket.handshakeAttemptsPerWindow", 2048),
            attempts_per_ip_per_window: integer("webSocket.handshakeAttemptsPerIpPerWindow", 128),
            max_tracked_sources: integer("webSocket.maxTrackedSources", 4096),
            handshake_window_ms: (number("webSocket.handshakeWindowSeconds", 60.0) * 1000.0) as i64,
            handshake_timeout_ms: (number("webSocket.handshakeTimeoutSeconds", 10.0) * 1000.0)
                as i64,
        }
    }
}

#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct Counters {
    pub attempts: usize,
    pub live: usize,
    pub pending: usize,
    pub sources: usize,
}

/// One admission layer (`WebSocketAdmission`). C# locks a shared table; the Rust
/// owner is single-threaded (the IO owner is one thread), so no lock is needed.
#[derive(Debug)]
pub struct Admission {
    window_ms: i64,
    max_per_ip: usize,
    max_connections: usize,
    max_pending: usize,
    attempts_per_window: usize,
    attempts_per_ip_per_window: usize,
    max_tracked_sources: usize,
    exemptions: Vec<IpAddr>,
    sources: HashMap<IpAddr, Source>,
    live: usize,
    pending: usize,
    attempts: usize,
    since: i64,
}
#[derive(Clone, Copy, Debug, Default)]
struct Source {
    live: usize,
    attempts: usize,
    since: i64,
}
/// A live/pending lease. `promote` keeps the live charge and releases pending;
/// `release` returns both. Mirrors `WebSocketAdmission.Lease`.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Lease {
    key: IpAddr,
    pending: bool,
    closed: bool,
}
impl Lease {
    pub fn key(&self) -> IpAddr {
        self.key
    }
    pub fn is_pending(&self) -> bool {
        self.pending && !self.closed
    }
}
impl Admission {
    /// `WebSocketAdmission.cs:8-18`. Only the physical layer receives exact
    /// configured proxy exemptions (never masked to /64) and they bypass only
    /// the per-IP quotas; every global and tracked-source budget still applies.
    pub fn new(settings: &Settings, exemptions: &[IpAddr]) -> Self {
        Self {
            window_ms: settings.handshake_window_ms,
            max_per_ip: settings.max_per_ip,
            max_connections: settings.max_connections,
            max_pending: settings.max_pending,
            attempts_per_window: settings.attempts_per_window,
            attempts_per_ip_per_window: settings.attempts_per_ip_per_window,
            max_tracked_sources: settings.max_tracked_sources,
            exemptions: exemptions.iter().copied().map(canonical).collect(),
            sources: HashMap::new(),
            live: 0,
            pending: 0,
            attempts: 0,
            since: 0,
        }
    }
    /// `WebSocketAdmission.cs:19-48`. The global window is checked first, then
    /// the source window, then the per-IP quota, then the global quota; a stale
    /// no-longer-live entry may be evicted at the tracked-source cap.
    pub fn try_attempt(&mut self, address: IpAddr, now: i64) -> bool {
        let exempt = self.exemptions.contains(&canonical(address));
        let key = source_budget_key(address);
        let window = self.window_ms;
        if now - self.since >= window {
            self.since = now;
            self.attempts = 0;
        }
        if let Some(source) = self.sources.get_mut(&key) {
            if now - source.since >= window {
                source.since = now;
                source.attempts = 0;
            }
            if !exempt && source.attempts >= self.attempts_per_ip_per_window {
                return false;
            }
        }
        if self.attempts >= self.attempts_per_window {
            return false;
        }
        if !self.sources.contains_key(&key) {
            if self.sources.len() >= self.max_tracked_sources {
                let stale: Vec<IpAddr> = self
                    .sources
                    .iter()
                    .filter(|(_, s)| s.live == 0 && now - s.since >= window)
                    .map(|(k, _)| *k)
                    .collect();
                for stale_key in stale {
                    self.sources.remove(&stale_key);
                }
            }
            if self.sources.len() >= self.max_tracked_sources {
                return false;
            }
            self.sources.insert(
                key,
                Source {
                    live: 0,
                    attempts: 0,
                    since: now,
                },
            );
        }
        self.attempts += 1;
        self.sources.get_mut(&key).expect("charged source").attempts += 1;
        true
    }
    /// `WebSocketAdmission.cs:49-60`: total → exact-IP → pending precedence, and
    /// a source must already exist from a charged attempt.
    pub fn try_enter(&mut self, address: IpAddr) -> Option<Lease> {
        let exempt = self.exemptions.contains(&canonical(address));
        let key = source_budget_key(address);
        let source = self.sources.get(&key)?;
        if self.live >= self.max_connections
            || (!exempt && source.live >= self.max_per_ip)
            || self.pending >= self.max_pending
        {
            return None;
        }
        let source = self.sources.get_mut(&key).expect("admitted source");
        source.live += 1;
        self.live += 1;
        self.pending += 1;
        Some(Lease {
            key,
            pending: true,
            closed: false,
        })
    }
    /// `Lease.Promoted` (`WebSocketAdmission.cs:68-71`).
    pub fn promote(&mut self, lease: &mut Lease) {
        if !lease.closed && lease.pending {
            lease.pending = false;
            self.pending = self.pending.saturating_sub(1);
        }
    }
    /// `Lease.Dispose` (`WebSocketAdmission.cs:72-80`): idempotent.
    pub fn release(&mut self, lease: Lease) {
        if lease.closed {
            return;
        }
        if let Some(source) = self.sources.get_mut(&lease.key) {
            source.live = source.live.saturating_sub(1);
        }
        self.live = self.live.saturating_sub(1);
        if lease.pending {
            self.pending = self.pending.saturating_sub(1);
        }
    }
    pub fn counters(&self) -> Counters {
        Counters {
            attempts: self.attempts,
            live: self.live,
            pending: self.pending,
            sources: self.sources.len(),
        }
    }
    /// Test/oracle observation: canonical key → (live, attempts).
    pub fn table(&self) -> HashMap<IpAddr, (usize, usize)> {
        self.sources
            .iter()
            .map(|(k, s)| (*k, (s.live, s.attempts)))
            .collect()
    }
    pub fn attempts_of(&self, address: IpAddr) -> usize {
        self.sources
            .get(&source_budget_key(address))
            .map(|s| s.attempts)
            .unwrap_or(0)
    }
    pub fn live_of(&self, address: IpAddr) -> usize {
        self.sources
            .get(&source_budget_key(address))
            .map(|s| s.live)
            .unwrap_or(0)
    }
}

/// `WebSocketAdmission.Canonical` (`:18`): IPv4-mapped IPv6 folds to IPv4.
fn canonical(address: IpAddr) -> IpAddr {
    match address {
        IpAddr::V6(v6) => v6.to_ipv4_mapped().map_or(address, IpAddr::V4),
        _ => address,
    }
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum ParseFailure {
    /// More bytes are required to finish the request head.
    Incomplete,
    /// Kestrel answers 400 Bad Request.
    BadRequest,
    /// Kestrel answers 414 URI Too Long.
    UriTooLong,
    /// Kestrel answers 431 Request Header Fields Too Large.
    HeadersTooLarge,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Header<'a> {
    pub name: &'a str,
    pub value: &'a str,
}

/// A parsed HTTP/1 request head that borrows the caller's buffer. Header slots
/// are fixed, so parsing a head allocates nothing.
#[derive(Clone, Copy, Debug)]
pub struct RequestHead<'a> {
    pub method: &'a str,
    pub target: &'a str,
    pub version: &'a str,
    headers: [Option<Header<'a>>; MAX_HEADER_COUNT],
    count: usize,
    /// Bytes of the complete head including its terminating empty line.
    pub head_len: usize,
}
impl<'a> RequestHead<'a> {
    pub fn header_count(&self) -> usize {
        self.count
    }
    pub fn headers(&self) -> impl Iterator<Item = Header<'a>> + '_ {
        self.headers[..self.count].iter().filter_map(|h| *h)
    }
    /// Values of every header whose name matches case-insensitively, in order.
    pub fn values<'b>(&'b self, name: &'b str) -> impl Iterator<Item = &'a str> + 'b {
        self.headers()
            .filter(move |h| h.name.eq_ignore_ascii_case(name))
            .map(|h| h.value)
    }
    pub fn value_count(&self, name: &str) -> usize {
        self.values(name).count()
    }
    pub fn first(&self, name: &str) -> Option<&'a str> {
        self.values(name).next()
    }
    /// Any comma-separated token of any value equal (ASCII case-insensitive).
    fn has_token(&self, name: &str, token: &str) -> bool {
        self.values(name)
            .flat_map(|v| v.split(','))
            .any(|t| t.trim().eq_ignore_ascii_case(token))
    }
    /// Any comma-separated token of any value exactly equal to `token`.
    fn has_exact_token(&self, name: &str, token: &str) -> bool {
        self.values(name)
            .flat_map(|v| v.split(','))
            .any(|t| t.trim() == token)
    }
}

fn ascii_token(byte: u8) -> bool {
    byte.is_ascii_alphanumeric()
        || matches!(
            byte,
            b'!' | b'#'
                | b'$'
                | b'%'
                | b'&'
                | b'\''
                | b'*'
                | b'+'
                | b'-'
                | b'.'
                | b'^'
                | b'_'
                | b'`'
                | b'|'
                | b'~'
        )
}

/// Locate the next line: returns (line end excluding CR, next line start).
fn next_line(bytes: &[u8], from: usize) -> Option<(usize, usize)> {
    let newline = bytes[from..].iter().position(|b| *b == b'\n')? + from;
    let end = if newline > from && bytes[newline - 1] == b'\r' {
        newline - 1
    } else {
        newline
    };
    Some((end, newline + 1))
}

/// Parse one complete HTTP/1 request head (Kestrel's HTTP/1 grammar as exercised
/// by the browser path): CRLF or bare LF line endings, `METHOD SP target SP
/// HTTP/1.0|1.1`, one `Host` for 1.1, no obs-fold, token header names, 32-header
/// and 16 KiB caps, 8 KiB request line, absolute-form only with a matching Host.
pub fn parse_head(bytes: &[u8]) -> Result<RequestHead<'_>, ParseFailure> {
    let mut headers = [None; MAX_HEADER_COUNT];
    let mut count = 0;
    let mut position = 0;
    let mut request_line: Option<(usize, usize)> = None;
    let head_len;
    loop {
        if position > MAX_HEAD_BYTES {
            return Err(ParseFailure::HeadersTooLarge);
        }
        let Some((end, next)) = next_line(bytes, position) else {
            if bytes.len() - position > MAX_HEAD_BYTES || position > MAX_HEAD_BYTES {
                return Err(ParseFailure::HeadersTooLarge);
            }
            if request_line.is_none() && bytes.len() > MAX_REQUEST_LINE {
                return Err(ParseFailure::UriTooLong);
            }
            return Err(ParseFailure::Incomplete);
        };
        if end - position > MAX_REQUEST_LINE && request_line.is_none() {
            return Err(ParseFailure::UriTooLong);
        }
        if next > MAX_HEAD_BYTES {
            return Err(ParseFailure::HeadersTooLarge);
        }
        if end == position {
            head_len = next;
            break;
        }
        if request_line.is_none() {
            request_line = Some((position, end));
        } else {
            if count >= MAX_HEADER_COUNT {
                return Err(ParseFailure::HeadersTooLarge);
            }
            let line = &bytes[position..end];
            let Some(colon) = line.iter().position(|b| *b == b':') else {
                return Err(ParseFailure::BadRequest);
            };
            if colon == 0 || line[0] == b' ' || line[0] == b'\t' {
                // Empty name or an obs-fold continuation line.
                return Err(ParseFailure::BadRequest);
            }
            let name = &line[..colon];
            if !name.iter().all(|b| ascii_token(*b)) {
                return Err(ParseFailure::BadRequest);
            }
            let mut start = colon + 1;
            let mut stop = line.len();
            while start < stop && (line[start] == b' ' || line[start] == b'\t') {
                start += 1;
            }
            while stop > start && (line[stop - 1] == b' ' || line[stop - 1] == b'\t') {
                stop -= 1;
            }
            let value = &line[start..stop];
            if value.iter().any(|b| *b < 0x20 && *b != b'\t' || *b == 0x7f) {
                return Err(ParseFailure::BadRequest);
            }
            headers[count] = Some(Header {
                name: std::str::from_utf8(name).map_err(|_| ParseFailure::BadRequest)?,
                value: std::str::from_utf8(value).map_err(|_| ParseFailure::BadRequest)?,
            });
            count += 1;
        }
        position = next;
    }
    let Some((line_start, line_end)) = request_line else {
        return Err(ParseFailure::BadRequest);
    };
    let line =
        std::str::from_utf8(&bytes[line_start..line_end]).map_err(|_| ParseFailure::BadRequest)?;
    let mut parts = line.split(' ');
    let (Some(method), Some(target), Some(version), None) =
        (parts.next(), parts.next(), parts.next(), parts.next())
    else {
        return Err(ParseFailure::BadRequest);
    };
    if method.is_empty() || !method.bytes().all(ascii_token) {
        return Err(ParseFailure::BadRequest);
    }
    if !matches!(version, "HTTP/1.0" | "HTTP/1.1") {
        return Err(ParseFailure::BadRequest);
    }
    if target.is_empty() {
        return Err(ParseFailure::BadRequest);
    }
    let head = RequestHead {
        method,
        target,
        version,
        headers,
        count,
        head_len,
    };
    let host_count = head.value_count("Host");
    if host_count > 1 || version == "HTTP/1.1" && host_count != 1 {
        return Err(ParseFailure::BadRequest);
    }
    if let Some(host) = head.first("Host") {
        if host.is_empty() {
            return Err(ParseFailure::BadRequest);
        }
        // Kestrel validates an absolute-form request target against Host during
        // parsing, so a mismatch is a 400 before any admission charge.
        if let Some((authority, path)) = split_absolute(head.target)
            && (authority.is_empty()
                || !authority.eq_ignore_ascii_case(host)
                || !path.starts_with('/'))
        {
            return Err(ParseFailure::BadRequest);
        }
    }
    Ok(head)
}

/// Kestrel's absolute-form split: `scheme://authority/path` (HTTP/1.1 requires
/// the authority to equal `Host`). Returns the authority and the path+query.
fn split_absolute(target: &str) -> Option<(&str, &str)> {
    let rest = target
        .strip_prefix("http://")
        .or_else(|| target.strip_prefix("https://"))
        .or_else(|| target.strip_prefix("HTTP://"))
        .or_else(|| target.strip_prefix("HTTPS://"))?;
    Some(match rest.find('/') {
        Some(index) => (&rest[..index], &rest[index..]),
        None => (rest, "/"),
    })
}

/// Resolve the origin-form path and query flag. Absolute-form was already
/// validated against `Host` by [`parse_head`] (Kestrel rejects a mismatch there,
/// before the upgrade handler runs). Returns `(path_and_query, has_query)`.
pub fn request_path<'a>(head: &RequestHead<'a>) -> Result<(&'a str, bool), ParseFailure> {
    let mut target = head.target;
    if let Some((_, remainder)) = split_absolute(target) {
        target = remainder;
    }
    if !target.starts_with('/') {
        return Err(ParseFailure::BadRequest);
    }
    let (path, has_query) = match target.find('?') {
        Some(index) => (&target[..index], true),
        None => (target, false),
    };
    Ok((path, has_query))
}

/// Decode `%XX` escapes (invalid escapes stay literal, as Kestrel's PathString
/// keeps `/%zz`), '+' stays '+', then compare to the configured path. Fixed
/// buffer: the configured path is at most 128 bytes (`WebSocketConfig.cs:51`).
pub fn path_matches(path: &str, configured: &str) -> bool {
    let mut decoded = [0u8; 160];
    let mut length = 0;
    let bytes = path.as_bytes();
    let mut index = 0;
    while index < bytes.len() {
        let byte = bytes[index];
        if byte == b'%' && index + 2 < bytes.len() {
            let hex = |c: u8| -> Option<u8> {
                match c {
                    b'0'..=b'9' => Some(c - b'0'),
                    b'a'..=b'f' => Some(c - b'a' + 10),
                    b'A'..=b'F' => Some(c - b'A' + 10),
                    _ => None,
                }
            };
            if let (Some(high), Some(low)) = (hex(bytes[index + 1]), hex(bytes[index + 2])) {
                if length >= decoded.len() {
                    return false;
                }
                decoded[length] = high * 16 + low;
                length += 1;
                index += 3;
                continue;
            }
        }
        if length >= decoded.len() {
            return false;
        }
        decoded[length] = byte;
        length += 1;
        index += 1;
    }
    decoded[..length] == *configured.as_bytes()
}

/// `ForwardedHeadersMiddleware` with `XForwardedFor|XForwardedProto`,
/// `ForwardLimit = 1`, `RequireHeaderSymmetry = true`, cleared framework trust
/// (`WebSocketServerTransport.cs:94-102`): only a socket peer in `KnownProxies`
/// with exactly one `X-Forwarded-For` value that parses as a single address and
/// exactly one `X-Forwarded-Proto` value applies; the forwarded scheme is HTTPS
/// only when that value is `https`.
pub fn resolve_client(settings: &Settings, peer: IpAddr, head: &RequestHead<'_>) -> (IpAddr, bool) {
    if settings.known_proxies.is_empty() || !settings.known_proxies.contains(&peer) {
        return (peer, false);
    }
    let for_count = head.value_count("X-Forwarded-For");
    let proto_count = head.value_count("X-Forwarded-Proto");
    if for_count != 1 || proto_count != 1 {
        return (peer, false);
    }
    let forwarded = head.first("X-Forwarded-For").unwrap_or("").trim();
    let Ok(address) = forwarded.parse::<IpAddr>() else {
        return (peer, false);
    };
    let scheme = head.first("X-Forwarded-Proto").unwrap_or("").trim();
    (address, scheme.eq_ignore_ascii_case("https"))
}

/// `context.WebSockets.IsWebSocketRequest` plus the single requested protocol:
/// Connection has the `Upgrade` token, one `Upgrade: websocket`, a version token
/// `13`, exactly one valid 24-character Base64 `Sec-WebSocket-Key`, and exactly
/// one requested protocol equal to [`SUBPROTOCOL`].
pub fn is_websocket_request(head: &RequestHead<'_>) -> bool {
    if !head.has_token("Connection", "upgrade") {
        return false;
    }
    if head.value_count("Upgrade") != 1
        || !head
            .first("Upgrade")
            .is_some_and(|v| v.eq_ignore_ascii_case("websocket"))
    {
        return false;
    }
    if !head.has_exact_token("Sec-WebSocket-Version", "13") {
        return false;
    }
    if head.value_count("Sec-WebSocket-Key") != 1
        || !head.first("Sec-WebSocket-Key").is_some_and(valid_key)
    {
        return false;
    }
    head.value_count("Sec-WebSocket-Protocol") == 1
        && head.first("Sec-WebSocket-Protocol") == Some(SUBPROTOCOL)
}

fn valid_key(value: &str) -> bool {
    let bytes = value.as_bytes();
    if bytes.len() != 24 {
        return false;
    }
    let mut decoded = [0u8; 18];
    let Some(length) = base64_decode(bytes, &mut decoded) else {
        return false;
    };
    length == 16
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Status {
    SwitchingProtocols,
    BadRequest,
    Forbidden,
    NotFound,
    RequestTimeout,
    UriTooLong,
    TooManyRequests,
    HeadersTooLarge,
    ServiceUnavailable,
}
impl Status {
    pub fn code(self) -> u16 {
        match self {
            Status::SwitchingProtocols => 101,
            Status::BadRequest => 400,
            Status::Forbidden => 403,
            Status::NotFound => 404,
            Status::RequestTimeout => 408,
            Status::UriTooLong => 414,
            Status::TooManyRequests => 429,
            Status::HeadersTooLarge => 431,
            Status::ServiceUnavailable => 503,
        }
    }
    pub fn line(self) -> &'static str {
        match self {
            Status::SwitchingProtocols => "HTTP/1.1 101 Switching Protocols",
            Status::BadRequest => "HTTP/1.1 400 Bad Request",
            Status::Forbidden => "HTTP/1.1 403 Forbidden",
            Status::NotFound => "HTTP/1.1 404 Not Found",
            Status::RequestTimeout => "HTTP/1.1 408 Request Timeout",
            Status::UriTooLong => "HTTP/1.1 414 URI Too Long",
            Status::TooManyRequests => "HTTP/1.1 429 Too Many Requests",
            Status::HeadersTooLarge => "HTTP/1.1 431 Request Header Fields Too Large",
            Status::ServiceUnavailable => "HTTP/1.1 503 Service Unavailable",
        }
    }
}
impl ParseFailure {
    pub fn status(self) -> Option<Status> {
        match self {
            ParseFailure::Incomplete => None,
            ParseFailure::BadRequest => Some(Status::BadRequest),
            ParseFailure::UriTooLong => Some(Status::UriTooLong),
            ParseFailure::HeadersTooLarge => Some(Status::HeadersTooLarge),
        }
    }
}

/// Fixed response buffer: the exact bytes Kestrel/ASP.NET writes, including the
/// header order (`Content-Length`, `Connection`, `Date` for refusals; and
/// `Connection: Upgrade`, `Date`, `Upgrade`, `Sec-WebSocket-Accept`,
/// `Sec-WebSocket-Protocol` for 101). `Date` is the only clock-dependent field.
#[derive(Clone, Copy)]
pub struct Response {
    bytes: [u8; RESPONSE_CAPACITY],
    len: usize,
}
impl Response {
    pub fn as_bytes(&self) -> &[u8] {
        &self.bytes[..self.len]
    }
    pub fn len(&self) -> usize {
        self.len
    }
    pub fn is_empty(&self) -> bool {
        self.len == 0
    }
    pub fn status_line(&self) -> &str {
        let end = self.bytes.iter().position(|b| *b == b'\r').unwrap_or(0);
        std::str::from_utf8(&self.bytes[..end]).unwrap_or("")
    }
    /// A refusal body: Kestrel writes `Content-Length: 0` and closes.
    pub fn refusal(status: Status, now_unix: i64) -> Self {
        let mut writer = Buffer::new();
        writer.push(status.line());
        writer.push("\r\nContent-Length: 0\r\nConnection: close\r\nDate: ");
        writer.push_date(now_unix);
        writer.push("\r\n\r\n");
        writer.finish()
    }
    /// The 101 handshake, with the server-selected protocol.
    pub fn accept(key: &str, now_unix: i64) -> Self {
        Self::accept_bytes(&accept_key(key), now_unix)
    }
    /// The 101 handshake from an already computed accept key.
    pub fn accept_bytes(accept: &[u8; 28], now_unix: i64) -> Self {
        let mut writer = Buffer::new();
        writer.push(Status::SwitchingProtocols.line());
        writer.push("\r\nConnection: Upgrade\r\nDate: ");
        writer.push_date(now_unix);
        writer.push("\r\nUpgrade: websocket\r\nSec-WebSocket-Accept: ");
        writer.push_bytes(accept);
        writer.push("\r\nSec-WebSocket-Protocol: ");
        writer.push(SUBPROTOCOL);
        writer.push("\r\n\r\n");
        writer.finish()
    }
}
struct Buffer {
    bytes: [u8; RESPONSE_CAPACITY],
    len: usize,
}
impl Buffer {
    fn new() -> Self {
        Self {
            bytes: [0; RESPONSE_CAPACITY],
            len: 0,
        }
    }
    fn push(&mut self, text: &str) {
        self.push_bytes(text.as_bytes());
    }
    fn push_bytes(&mut self, bytes: &[u8]) {
        let end = self.len + bytes.len();
        assert!(end <= RESPONSE_CAPACITY, "response head bound");
        self.bytes[self.len..end].copy_from_slice(bytes);
        self.len = end;
    }
    fn push_date(&mut self, now_unix: i64) {
        let mut text = [0u8; 29];
        let length = format_date(now_unix, &mut text);
        let end = self.len + length;
        assert!(end <= RESPONSE_CAPACITY, "date bound");
        self.bytes[self.len..end].copy_from_slice(&text[..length]);
        self.len = end;
    }
    fn finish(self) -> Response {
        Response {
            bytes: self.bytes,
            len: self.len,
        }
    }
}

/// RFC 1123 / HTTP-date in GMT: `Mon, 07 Dec 2026 00:19:52 GMT`. Kestrel writes
/// the same format from its UTC clock.
pub fn format_date(now_unix: i64, out: &mut [u8; 29]) -> usize {
    const DAYS: [&str; 7] = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];
    const MONTHS: [&str; 12] = [
        "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec",
    ];
    let seconds = now_unix.rem_euclid(86_400);
    let days = now_unix.div_euclid(86_400);
    let (year, month, day) = civil_from_days(days);
    let hour = seconds / 3600;
    let minute = seconds % 3600 / 60;
    let second = seconds % 60;
    let weekday = (days + 4).rem_euclid(7) as usize;
    out[..3].copy_from_slice(DAYS[weekday].as_bytes());
    out[3] = b',';
    out[4] = b' ';
    push_number(out, 5, day as i64, 2);
    out[7] = b' ';
    out[8..11].copy_from_slice(MONTHS[(month - 1) as usize].as_bytes());
    out[11] = b' ';
    push_number(out, 12, year, 4);
    out[16] = b' ';
    push_number(out, 17, hour, 2);
    out[19] = b':';
    push_number(out, 20, minute, 2);
    out[22] = b':';
    push_number(out, 23, second, 2);
    out[25] = b' ';
    out[26..29].copy_from_slice(b"GMT");
    29
}

/// Zero-padded decimal into `out[at..at+width]` (clamped at 0 above the width).
fn push_number(out: &mut [u8], at: usize, value: i64, width: usize) {
    let mut remaining = value.max(0);
    for slot in (0..width).rev() {
        out[at + slot] = b'0' + (remaining % 10) as u8;
        remaining /= 10;
    }
}

/// Howard Hinnant's civil-from-days (proleptic Gregorian).
fn civil_from_days(days: i64) -> (i64, u32, u32) {
    let z = days + 719_468;
    let era = if z >= 0 { z } else { z - 146_096 } / 146_097;
    let doe = (z - era * 146_097) as u64;
    let yoe = (doe - doe / 1460 + doe / 36_524 - doe / 146_096) / 365;
    let year_era = yoe as i64 + era * 400;
    let doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
    let mp = (5 * doy + 2) / 153;
    let day = (doy - (153 * mp + 2) / 5 + 1) as u32;
    let month = if mp < 10 { mp + 3 } else { mp - 9 } as u32;
    let year = if month <= 2 { year_era + 1 } else { year_era };
    (year, month, day)
}

/// RFC 6455 / RFC 3174 accept key: Base64(SHA-1(key ++ GUID)). The message is
/// at most 60 bytes for a validated 24-character key, padded to 128; the digest
/// is small, so everything stays on the stack.
pub fn accept_key(key: &str) -> [u8; 28] {
    let mut digest = [0u8; 20];
    sha1(key.as_bytes(), ACCEPT_GUID, &mut digest);
    let mut encoded = [0u8; 28];
    base64_encode(&digest, &mut encoded);
    encoded
}

fn sha1(first: &[u8], second: &[u8], out: &mut [u8; 20]) {
    assert!(
        first.len() + second.len() + 72 <= 192,
        "accept key message bound"
    );
    let mut message = [0u8; 192];
    let mut length = first.len() + second.len();
    message[..first.len()].copy_from_slice(first);
    message[first.len()..length].copy_from_slice(second);
    let bit_length = (length as u64) * 8;
    message[length] = 0x80;
    length += 1;
    while length % 64 != 56 {
        length += 1;
    }
    message[length..length + 8].copy_from_slice(&bit_length.to_be_bytes());
    length += 8;
    let mut h = [
        0x6745_2301u32,
        0xEFCD_AB89,
        0x98BA_DCFE,
        0x1032_5476,
        0xC3D2_E1F0,
    ];
    for chunk in message[..length].chunks_exact(64) {
        let mut w = [0u32; 80];
        for (index, word) in chunk.chunks_exact(4).enumerate() {
            w[index] = u32::from_be_bytes([word[0], word[1], word[2], word[3]]);
        }
        for index in 16..80 {
            w[index] = (w[index - 3] ^ w[index - 8] ^ w[index - 14] ^ w[index - 16]).rotate_left(1);
        }
        let (mut a, mut b, mut c, mut d, mut e) = (h[0], h[1], h[2], h[3], h[4]);
        for (index, word) in w.iter().enumerate() {
            let (f, k) = match index {
                0..=19 => ((b & c) | (!b & d), 0x5A82_7999),
                20..=39 => (b ^ c ^ d, 0x6ED9_EBA1),
                40..=59 => ((b & c) | (b & d) | (c & d), 0x8F1B_BCDC),
                _ => (b ^ c ^ d, 0xCA62_C1D6),
            };
            let temp = a
                .rotate_left(5)
                .wrapping_add(f)
                .wrapping_add(e)
                .wrapping_add(k)
                .wrapping_add(*word);
            e = d;
            d = c;
            c = b.rotate_left(30);
            b = a;
            a = temp;
        }
        h[0] = h[0].wrapping_add(a);
        h[1] = h[1].wrapping_add(b);
        h[2] = h[2].wrapping_add(c);
        h[3] = h[3].wrapping_add(d);
        h[4] = h[4].wrapping_add(e);
    }
    for (index, word) in h.iter().enumerate() {
        out[index * 4..index * 4 + 4].copy_from_slice(&word.to_be_bytes());
    }
}

/// Base64 without padding knowledge; returns the decoded length, `None` for an
/// invalid alphabet/padding (the WS key check requires exactly 16 bytes).
fn base64_decode(input: &[u8], out: &mut [u8]) -> Option<usize> {
    if !input.len().is_multiple_of(4) {
        return None;
    }
    let value = |c: u8| -> Option<u32> {
        match c {
            b'A'..=b'Z' => Some((c - b'A') as u32),
            b'a'..=b'z' => Some((c - b'a') as u32 + 26),
            b'0'..=b'9' => Some((c - b'0') as u32 + 52),
            b'+' => Some(62),
            b'/' => Some(63),
            _ => None,
        }
    };
    let mut length = 0;
    let mut index = 0;
    while index < input.len() {
        let chunk = &input[index..index + 4];
        let mut values = [0u32; 4];
        let mut padding = 0;
        for (slot, byte) in chunk.iter().enumerate() {
            if *byte == b'=' {
                if slot < 2 || index + 4 != input.len() {
                    return None;
                }
                padding += 1;
                values[slot] = 0;
            } else {
                values[slot] = value(*byte)?;
            }
        }
        if padding == 1 && chunk[3] != b'=' || padding == 2 && chunk[2] != b'=' {
            return None;
        }
        let combined = (values[0] << 18) | (values[1] << 12) | (values[2] << 6) | values[3];
        let bytes = [
            ((combined >> 16) & 0xff) as u8,
            ((combined >> 8) & 0xff) as u8,
            (combined & 0xff) as u8,
        ];
        for byte in bytes.iter().take(3 - padding) {
            if length >= out.len() {
                return None;
            }
            out[length] = *byte;
            length += 1;
        }
        index += 4;
    }
    Some(length)
}

fn base64_encode(input: &[u8], out: &mut [u8]) -> usize {
    const ALPHABET: &[u8; 64] = b"ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
    let mut length = 0;
    for chunk in input.chunks(3) {
        let b0 = chunk[0] as u32;
        let b1 = *chunk.get(1).unwrap_or(&0) as u32;
        let b2 = *chunk.get(2).unwrap_or(&0) as u32;
        let combined = (b0 << 16) | (b1 << 8) | b2;
        out[length] = ALPHABET[(combined >> 18) as usize & 63];
        out[length + 1] = ALPHABET[(combined >> 12) as usize & 63];
        out[length + 2] = if chunk.len() > 1 {
            ALPHABET[(combined >> 6) as usize & 63]
        } else {
            b'='
        };
        out[length + 3] = if chunk.len() > 2 {
            ALPHABET[combined as usize & 63]
        } else {
            b'='
        };
        length += 4;
    }
    length
}

/// The outcome of a completed request head: the exact C# decision plus the state
/// it produced (resolved address, charged key, source lease, peer id).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Decision {
    /// HTTP refusal with the response already described by `Status`.
    Refuse(Status),
    /// 101 Switching Protocols with the minted peer id.
    Accept { id: u32 },
}
#[derive(Clone, Copy, Debug)]
pub struct RequestOutcome {
    pub decision: Decision,
    /// Post-forwarding client address (`context.Connection.RemoteIpAddress`).
    pub address: IpAddr,
    /// Canonical source key charged by this request, when a quota allowed it.
    pub charged: Option<IpAddr>,
    /// Source lease kept only for an accepted upgrade.
    pub lease: Option<Lease>,
}

/// `HandleRequest` (`WebSocketServerTransport.cs:121-149`) for one parsed head.
/// Side effects are limited to the source table and the wrapping id counter.
#[allow(clippy::too_many_arguments)]
pub fn decide(
    settings: &Settings,
    running: bool,
    physical_exempt_peer: IpAddr,
    local_loopback: bool,
    head: &RequestHead<'_>,
    now_ms: i64,
    accepted_ms: i64,
    sources: &mut Admission,
    next_id: &mut u64,
) -> RequestOutcome {
    let (address, is_https) = resolve_client(settings, physical_exempt_peer, head);
    let mut outcome = RequestOutcome {
        decision: Decision::Refuse(Status::TooManyRequests),
        address,
        charged: None,
        lease: None,
    };
    if !running || !sources.try_attempt(address, now_ms) {
        return outcome;
    }
    outcome.charged = Some(source_budget_key(address));
    let path_and_query = match request_path(head) {
        Ok(pair) => pair,
        Err(failure) => {
            outcome.decision = Decision::Refuse(failure.status().unwrap_or(Status::BadRequest));
            return outcome;
        }
    };
    let (path, has_query) = path_and_query;
    if !head.method.eq_ignore_ascii_case("GET") || has_query || !path_matches(path, &settings.path)
    {
        outcome.decision = Decision::Refuse(Status::NotFound);
        return outcome;
    }
    let plaintext_allowed = is_https
        || settings.allow_loopback_development
            && address.is_loopback()
            && settings.known_proxies.is_empty()
            && local_loopback;
    if !plaintext_allowed {
        outcome.decision = Decision::Refuse(Status::Forbidden);
        return outcome;
    }
    if head.value_count("Origin") != 1
        || !settings
            .allowed_origins
            .iter()
            .any(|origin| Some(origin.as_str()) == head.first("Origin"))
    {
        outcome.decision = Decision::Refuse(Status::Forbidden);
        return outcome;
    }
    if !is_websocket_request(head) {
        outcome.decision = Decision::Refuse(Status::BadRequest);
        return outcome;
    }
    if now_ms - accepted_ms >= settings.handshake_timeout_ms {
        outcome.decision = Decision::Refuse(Status::RequestTimeout);
        return outcome;
    }
    let Some(mut lease) = sources.try_enter(address) else {
        outcome.decision = Decision::Refuse(Status::TooManyRequests);
        return outcome;
    };
    let value = next_id.wrapping_add(1);
    *next_id = value;
    if value > u32::MAX as u64 {
        sources.release(lease);
        outcome.decision = Decision::Refuse(Status::ServiceUnavailable);
        return outcome;
    }
    sources.promote(&mut lease);
    outcome.decision = Decision::Accept { id: value as u32 };
    outcome.lease = Some(lease);
    outcome
}

/// Callbacks from the upgrade owner. A refusal's response bytes are already
/// written to the socket when the event fires.
pub enum Event<'a> {
    /// The physical connection was admitted (no request yet).
    Connected { token: u64 },
    /// The physical layer refused the connection; nothing is sent.
    RefusedPhysical { token: u64 },
    /// A request was refused with Kestrel's exact head bytes. The resolved
    /// address and the charged source key survive the connection's removal.
    Refused {
        token: u64,
        status: Status,
        address: IpAddr,
        charged: Option<IpAddr>,
        response: &'a [u8],
    },
    /// 101 Switching Protocols; the socket and leases stay with the peer.
    Upgraded {
        token: u64,
        id: u32,
        address: IpAddr,
        charged: Option<IpAddr>,
        response: &'a [u8],
    },
    /// The connection ended (peer close, EOF, or handshake deadline).
    Closed { token: u64, timed_out: bool },
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum Phase {
    Head,
    Upgraded,
    Refused,
    Closed,
}
struct Connection {
    token: u64,
    stream: TcpStream,
    peer: IpAddr,
    local_loopback: bool,
    accepted_ms: i64,
    deadline_ms: i64,
    physical: Option<Lease>,
    head: Vec<u8>,
    phase: Phase,
    lease: Option<Lease>,
    charged: Option<IpAddr>,
    address: Option<IpAddr>,
    id: Option<u32>,
    status: Option<Status>,
    response: Response,
}

/// RS-H31: one upgraded socket handed to the framing owner (`net::ws_peer`).
/// The connection leaves the upgrade table without releasing its physical/source
/// leases; the framing owner returns them through [`Server::release_upgraded`]
/// when the peer closes, so both charges live exactly as long as the socket.
pub struct Upgraded {
    stream: Option<TcpStream>,
    pub token: u64,
    pub id: u32,
    physical: Option<Lease>,
    source: Option<Lease>,
}
impl Upgraded {
    /// Take ownership of the socket (once; the framing owner adopts it).
    pub fn take_stream(&mut self) -> Option<TcpStream> {
        self.stream.take()
    }
}

/// Upgrade owner: nonblocking std sockets, one IO owner thread, no async runtime
/// and no production listener entrypoint. The simulation tick must never call
/// these methods (RUST_SERVER_PLAN.md §5).
pub struct Server {
    listener: Option<TcpListener>,
    settings: Settings,
    physical: Admission,
    sources: Admission,
    connections: Vec<Connection>,
    next_token: u64,
    next_id: u64,
    running: bool,
}
impl Server {
    pub fn bind(address: std::net::SocketAddr, settings: Settings) -> io::Result<Self> {
        let listener = TcpListener::bind(address)?;
        listener.set_nonblocking(true)?;
        let physical = Admission::new(&settings, &settings.known_proxies);
        let sources = Admission::new(&settings, &[]);
        Ok(Self {
            listener: Some(listener),
            settings,
            physical,
            sources,
            connections: Vec::new(),
            next_token: 0,
            next_id: 0,
            running: true,
        })
    }
    pub fn local_addr(&self) -> io::Result<std::net::SocketAddr> {
        self.listener
            .as_ref()
            .ok_or_else(|| io::Error::new(io::ErrorKind::NotConnected, "listener stopped"))?
            .local_addr()
    }
    pub fn settings(&self) -> &Settings {
        &self.settings
    }
    /// `_nextId` is the oracle-control surface for the uint32 exhaustion branch.
    pub fn next_id(&self) -> u64 {
        self.next_id
    }
    pub fn set_next_id(&mut self, value: u64) {
        self.next_id = value;
    }
    pub fn physical_counters(&self) -> Counters {
        self.physical.counters()
    }
    pub fn source_counters(&self) -> Counters {
        self.sources.counters()
    }
    pub fn physical_table(&self) -> HashMap<IpAddr, (usize, usize)> {
        self.physical.table()
    }
    pub fn source_table(&self) -> HashMap<IpAddr, (usize, usize)> {
        self.sources.table()
    }
    pub fn is_running(&self) -> bool {
        self.running
    }
    /// Next handshake deadline for the IO/timer turn.
    pub fn next_deadline_ms(&self) -> Option<i64> {
        self.connections
            .iter()
            .filter(|c| c.phase == Phase::Head)
            .map(|c| c.deadline_ms)
            .min()
    }
    pub fn charged(&self, token: u64) -> Option<IpAddr> {
        self.connection(token).and_then(|c| c.charged)
    }
    pub fn address(&self, token: u64) -> Option<IpAddr> {
        self.connection(token).and_then(|c| c.address)
    }
    pub fn peer_address(&self, token: u64) -> Option<IpAddr> {
        self.connection(token).map(|c| c.peer)
    }
    pub fn peer_id(&self, token: u64) -> Option<u32> {
        self.connection(token).and_then(|c| c.id)
    }
    pub fn status(&self, token: u64) -> Option<Status> {
        self.connection(token).and_then(|c| c.status)
    }
    /// The raw request head bytes observed for a connection (oracle/tests).
    pub fn request_head(&self, token: u64) -> Option<&[u8]> {
        self.connection(token).map(|c| c.head.as_slice())
    }
    pub fn response(&self, token: u64) -> Option<&[u8]> {
        self.connection(token).map(|c| c.response.as_bytes())
    }
    pub fn is_open(&self, token: u64) -> bool {
        self.connection(token)
            .is_some_and(|c| matches!(c.phase, Phase::Head | Phase::Upgraded))
    }
    fn connection(&self, token: u64) -> Option<&Connection> {
        self.connections.iter().find(|c| c.token == token)
    }
    /// Nonblocking accept plus physical admission (`WebSocketServerTransport.cs:80-91`).
    /// Refusal aborts the socket without a byte, a peer id or a lease.
    pub fn accept_ready(
        &mut self,
        mut clock: impl FnMut() -> i64,
        mut emit: impl FnMut(Event<'_>),
    ) -> io::Result<()> {
        let Some(listener) = self.listener.as_ref() else {
            return Ok(());
        };
        loop {
            let (stream, peer) = match listener.accept() {
                Ok(pair) => pair,
                Err(error) if error.kind() == io::ErrorKind::WouldBlock => return Ok(()),
                Err(error) if error.kind() == io::ErrorKind::Interrupted => continue,
                Err(error) => return Err(error),
            };
            let now = clock();
            self.next_token += 1;
            let token = self.next_token;
            // Kestrel enforces `MaxConcurrentConnections = settings.MaxConnections`
            // (WebSocketServerTransport.cs:71) before the admission middleware, so
            // the connection cap is charged without an attempt.
            let admitted = if self.physical.counters().live >= self.settings.max_connections
                || !self.physical.try_attempt(peer.ip(), now)
            {
                None
            } else {
                self.physical.try_enter(peer.ip())
            };
            let Some(lease) = admitted else {
                let _ = stream.shutdown(Shutdown::Both);
                emit(Event::RefusedPhysical { token });
                continue;
            };
            stream.set_nodelay(true)?;
            stream.set_nonblocking(true)?;
            let local_loopback = stream.local_addr().is_ok_and(|a| a.ip().is_loopback());
            self.connections.push(Connection {
                token,
                stream,
                peer: peer.ip(),
                local_loopback,
                accepted_ms: now,
                deadline_ms: now + self.settings.handshake_timeout_ms,
                physical: Some(lease),
                head: Vec::with_capacity(512),
                phase: Phase::Head,
                lease: None,
                charged: None,
                address: None,
                id: None,
                status: None,
                response: Response::refusal(Status::BadRequest, 0),
            });
            emit(Event::Connected { token });
        }
    }
    /// Read/timer turn. Caller services readiness; one request per connection is
    /// processed because an accepted upgrade hands framing to a later session and
    /// a refusal closes. The handshake deadline is checked before any read,
    /// so a late head is aborted without bytes exactly as Kestrel's
    /// `RequestHeadersTimeout`; the 408 branch below stays reachable through
    /// `decide` when a caller services requests before its timer turn.
    pub fn read_ready(&mut self, mut clock: impl FnMut() -> i64, mut emit: impl FnMut(Event<'_>)) {
        let mut index = 0;
        while index < self.connections.len() {
            if self.service(index, &mut clock, &mut emit) {
                index += 1;
            }
        }
    }

    /// Service one connection in place; returns false when it was removed.
    fn service(
        &mut self,
        index: usize,
        clock: &mut impl FnMut() -> i64,
        emit: &mut impl FnMut(Event<'_>),
    ) -> bool {
        let now = clock();
        if self.connections[index].phase == Phase::Head
            && now - self.connections[index].accepted_ms >= self.settings.handshake_timeout_ms
        {
            let token = self.end(index, true);
            emit(Event::Closed {
                token,
                timed_out: true,
            });
            return false;
        }
        // An upgraded peer belongs to the framing owner (a later session), but
        // this slice still observes EOF so the leases are released exactly when
        // the socket closes. A few reads are serviced per turn only to detect it.
        if self.connections[index].phase == Phase::Upgraded {
            let mut scratch = [0u8; 4096];
            for _ in 0..4 {
                match self.connections[index].stream.read(&mut scratch) {
                    Ok(0) => {
                        let token = self.end(index, false);
                        emit(Event::Closed {
                            token,
                            timed_out: false,
                        });
                        return false;
                    }
                    Ok(_) => {}
                    Err(error) if error.kind() == io::ErrorKind::WouldBlock => return true,
                    Err(error) if error.kind() == io::ErrorKind::Interrupted => continue,
                    Err(_) => {
                        let token = self.end(index, false);
                        emit(Event::Closed {
                            token,
                            timed_out: false,
                        });
                        return false;
                    }
                }
            }
            return true;
        }
        loop {
            if self.connections[index].phase != Phase::Head {
                return true;
            }
            let mut scratch = [0u8; 4096];
            let read = match self.connections[index].stream.read(&mut scratch) {
                Ok(0) => {
                    let token = self.end(index, false);
                    emit(Event::Closed {
                        token,
                        timed_out: false,
                    });
                    return false;
                }
                Ok(count) => count,
                Err(error) if error.kind() == io::ErrorKind::WouldBlock => return true,
                Err(error) if error.kind() == io::ErrorKind::Interrupted => continue,
                Err(_) => {
                    let token = self.end(index, false);
                    emit(Event::Closed {
                        token,
                        timed_out: false,
                    });
                    return false;
                }
            };
            self.connections[index]
                .head
                .extend_from_slice(&scratch[..read]);
            if self.connections[index].head.len() > MAX_HEAD_BYTES {
                let status = Status::HeadersTooLarge;
                let peer = self.connections[index].peer;
                self.refuse(index, status, peer, None, clock() / 1000, emit);
                return false;
            }
            match parse_head(&self.connections[index].head) {
                Ok(head) => {
                    let token = self.connections[index].token;
                    let now = clock();
                    let outcome = {
                        let connection = &self.connections[index];
                        decide(
                            &self.settings,
                            self.running,
                            connection.peer,
                            connection.local_loopback,
                            &head,
                            now,
                            connection.accepted_ms,
                            &mut self.sources,
                            &mut self.next_id,
                        )
                    };
                    match outcome.decision {
                        Decision::Accept { id } => {
                            let key = head.first("Sec-WebSocket-Key").unwrap_or_default();
                            let response = Response::accept(key, clock() / 1000);
                            {
                                // `UpgradeAdmission.Complete()`: the physical
                                // lease is promoted before the peer is published,
                                // so its pending charge is released on success and
                                // its live charge is kept until close.
                                let mut lease = self.connections[index].physical.take();
                                if let Some(lease) = lease.as_mut() {
                                    self.physical.promote(lease);
                                }
                                let connection = &mut self.connections[index];
                                connection.physical = lease;
                                connection.phase = Phase::Upgraded;
                                connection.id = Some(id);
                                connection.address = Some(outcome.address);
                                connection.charged = outcome.charged;
                                connection.lease = outcome.lease;
                                connection.response = response;
                                let _ = connection.stream.write_all(response.as_bytes());
                            }
                            emit(Event::Upgraded {
                                token,
                                id,
                                address: outcome.address,
                                charged: outcome.charged,
                                response: response.as_bytes(),
                            });
                            return true;
                        }
                        Decision::Refuse(status) => {
                            self.refuse(
                                index,
                                status,
                                outcome.address,
                                outcome.charged,
                                clock() / 1000,
                                emit,
                            );
                            return false;
                        }
                    }
                }
                Err(ParseFailure::Incomplete) => {
                    // Keep draining bytes already available in this turn; the
                    // next read's WouldBlock ends the turn and the deadline pass
                    // owns the abort for a stalled head.
                    continue;
                }
                Err(failure) => {
                    let status = failure.status().unwrap_or(Status::BadRequest);
                    let peer = self.connections[index].peer;
                    self.refuse(index, status, peer, None, clock() / 1000, emit);
                    return false;
                }
            }
        }
    }

    /// Write one refusal head, close the connection and release both leases.
    fn refuse(
        &mut self,
        index: usize,
        status: Status,
        address: IpAddr,
        charged: Option<IpAddr>,
        now_unix: i64,
        emit: &mut impl FnMut(Event<'_>),
    ) {
        let token = self.connections[index].token;
        let response = Response::refusal(status, now_unix);
        {
            let connection = &mut self.connections[index];
            connection.phase = Phase::Refused;
            connection.status = Some(status);
            connection.address = Some(address);
            connection.charged = charged;
            connection.response = response;
            // Kestrel's `Connection: close` response is followed by the close;
            // a bounded write keeps a huge response impossible.
            let _ = connection.stream.write_all(response.as_bytes());
        }
        emit(Event::Refused {
            token,
            status,
            address,
            charged,
            response: response.as_bytes(),
        });
        let token = self.end(index, false);
        emit(Event::Closed {
            token,
            timed_out: false,
        });
    }

    /// RS-H31: hand one upgraded socket to the framing owner. The connection
    /// leaves this table with its leases intact; `service` no longer observes it.
    pub fn detach(&mut self, token: u64) -> Option<Upgraded> {
        let index = self.connections.iter().position(|c| c.token == token)?;
        if self.connections[index].phase != Phase::Upgraded {
            return None;
        }
        let mut connection = self.connections.remove(index);
        Some(Upgraded {
            stream: Some(connection.stream),
            token,
            id: connection.id.unwrap_or(0),
            physical: connection.physical.take(),
            source: connection.lease.take(),
        })
    }
    /// Release a detached peer's leases (idempotent, like `Lease`).
    pub fn release_upgraded(&mut self, upgraded: &mut Upgraded) {
        if let Some(lease) = upgraded.physical.take() {
            self.physical.release(lease);
        }
        if let Some(lease) = upgraded.source.take() {
            self.sources.release(lease);
        }
    }
    /// Close one peer at the caller's request (framing owner or shutdown).
    pub fn close(&mut self, token: u64, mut emit: impl FnMut(Event<'_>)) {
        let Some(index) = self.connections.iter().position(|c| c.token == token) else {
            return;
        };
        let token = self.end(index, false);
        emit(Event::Closed {
            token,
            timed_out: false,
        });
    }
    pub fn shutdown(&mut self, mut emit: impl FnMut(Event<'_>)) {
        self.running = false;
        self.listener = None;
        while !self.connections.is_empty() {
            let token = self.end(0, false);
            emit(Event::Closed {
                token,
                timed_out: false,
            });
        }
    }
    /// Remove a connection (index-stable order for the caller's token map).
    fn end(&mut self, index: usize, _timed_out: bool) -> u64 {
        let mut connection = self.connections.remove(index);
        if let Some(lease) = connection.physical.take() {
            self.physical.release(lease);
        }
        if let Some(lease) = connection.lease.take() {
            self.sources.release(lease);
        }
        connection.phase = Phase::Closed;
        let _ = connection.stream.shutdown(Shutdown::Both);
        connection.token
    }
}
impl Drop for Server {
    fn drop(&mut self) {
        self.shutdown(|_| {});
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::net::Ipv4Addr;

    fn settings() -> Settings {
        Settings {
            enabled: true,
            allowed_origins: vec!["http://localhost".into()],
            allow_loopback_development: true,
            ..Settings::default()
        }
    }

    const KEY: &str = "dGhlIHNhbXBsZSBub25jZQ==";
    fn request(extra: &str) -> String {
        format!(
            "GET /game HTTP/1.1\r\nHost: 127.0.0.1\r\nOrigin: http://localhost\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Key: {KEY}\r\nSec-WebSocket-Version: 13\r\nSec-WebSocket-Protocol: allegiance-fed-v1\r\n{extra}\r\n"
        )
    }
    fn loopback() -> IpAddr {
        IpAddr::V4(Ipv4Addr::LOCALHOST)
    }
    fn attempt(settings: &Settings, local: bool, text: &str) -> RequestOutcome {
        let bytes = text.as_bytes();
        let head = parse_head(bytes).expect("valid head");
        let mut sources = Admission::new(settings, &[]);
        let mut next_id = 0;
        decide(
            settings,
            true,
            loopback(),
            local,
            &head,
            1_000,
            0,
            &mut sources,
            &mut next_id,
        )
    }

    #[test]
    fn accept_key_matches_rfc6455_sample() {
        assert_eq!(
            &accept_key("dGhlIHNhbXBsZSBub25jZQ=="),
            b"s3pPLMBiTxaQ9kYGzzhZRbK+xOo="
        );
    }
    #[test]
    fn accept_key_lengths_are_stable() {
        assert_eq!(
            &accept_key("x3JJHMbDL1EzLkh9GBhXDw=="),
            b"HSmrc0sMlYUkAGmm5OPpG2HaGWk="
        );
        assert_eq!(accept_key(&"A".repeat(24)).len(), 28);
    }
    #[test]
    fn date_format_matches_http_date() {
        let mut out = [0u8; 29];
        let length = format_date(1_796_602_792, &mut out);
        assert_eq!(&out[..length], b"Mon, 07 Dec 2026 00:19:52 GMT");
        let length = format_date(0, &mut out);
        assert_eq!(&out[..length], b"Thu, 01 Jan 1970 00:00:00 GMT");
    }
    #[test]
    fn response_templates_are_exact() {
        let refusal = Response::refusal(Status::NotFound, 0);
        assert_eq!(
            refusal.as_bytes(),
            b"HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\nDate: Thu, 01 Jan 1970 00:00:00 GMT\r\n\r\n"
        );
        let accept = Response::accept(KEY, 0);
        assert_eq!(
            accept.as_bytes(),
            b"HTTP/1.1 101 Switching Protocols\r\nConnection: Upgrade\r\nDate: Thu, 01 Jan 1970 00:00:00 GMT\r\nUpgrade: websocket\r\nSec-WebSocket-Accept: s3pPLMBiTxaQ9kYGzzhZRbK+xOo=\r\nSec-WebSocket-Protocol: allegiance-fed-v1\r\n\r\n"
        );
        assert!(refusal.len() < RESPONSE_CAPACITY && accept.len() < RESPONSE_CAPACITY);
    }
    #[test]
    fn parser_accepts_crlf_lf_and_http_10() {
        assert!(parse_head(request("").as_bytes()).is_ok());
        let lf = request("").replace("\r\n", "\n");
        assert!(parse_head(lf.as_bytes()).is_ok());
        let legacy = request("")
            .replace("HTTP/1.1", "HTTP/1.0")
            .replace("Host: 127.0.0.1\r\n", "");
        assert!(parse_head(legacy.as_bytes()).is_ok());
    }
    #[test]
    fn parser_refuses_kestrel_boundaries() {
        assert_eq!(
            parse_head(b"garbage\r\n\r\n").err(),
            Some(ParseFailure::BadRequest)
        );
        assert_eq!(
            parse_head(b"GET  /game HTTP/1.1\r\nHost: h\r\n\r\n").err(),
            Some(ParseFailure::BadRequest)
        );
        assert_eq!(
            parse_head(b"GET /game HTTP/1.1\r\nHost: h\r\n more\r\n\r\n").err(),
            Some(ParseFailure::BadRequest)
        );
        assert_eq!(
            parse_head(b"GET /game HTTP/1.1\r\nHost: h\r\nX A: v\r\n\r\n").err(),
            Some(ParseFailure::BadRequest)
        );
        assert_eq!(
            parse_head(b"GET /game HTTP/1.1\r\n\r\n").err(),
            Some(ParseFailure::BadRequest)
        );
        assert_eq!(
            parse_head(b"GET /game HTTP/1.1\r\nHost: h\r\nHost: g\r\n\r\n").err(),
            Some(ParseFailure::BadRequest)
        );
        let many: String = (0..33).map(|i| format!("X-{i}: v\r\n")).collect();
        assert_eq!(
            parse_head(format!("GET /game HTTP/1.1\r\nHost: h\r\n{many}\r\n").as_bytes()).err(),
            Some(ParseFailure::HeadersTooLarge)
        );
        let long = format!("GET /game/{} HTTP/1.1\r\nHost: h\r\n\r\n", "a".repeat(9000));
        assert_eq!(
            parse_head(long.as_bytes()).err(),
            Some(ParseFailure::UriTooLong)
        );
        let big = format!(
            "GET /game HTTP/1.1\r\nHost: h\r\nX: {}\r\n\r\n",
            "a".repeat(17000)
        );
        assert_eq!(
            parse_head(big.as_bytes()).err(),
            Some(ParseFailure::HeadersTooLarge)
        );
        assert_eq!(
            parse_head(b"GET /game HTTP/1.1\r\nHost: h\r\nX: v\r\n").err(),
            Some(ParseFailure::Incomplete)
        );
    }
    #[test]
    fn parser_handles_absolute_form_and_percent_paths() {
        let text = request("").replace("GET /game", "GET http://127.0.0.1/game");
        let head = parse_head(text.as_bytes()).expect("absolute form");
        assert_eq!(request_path(&head), Ok(("/game", false)));
        // Kestrel rejects a mismatched absolute-form authority while parsing.
        let mismatch = text.replace("Host: 127.0.0.1", "Host: 127.0.0.1:9");
        assert_eq!(
            parse_head(mismatch.as_bytes()).err(),
            Some(ParseFailure::BadRequest)
        );
        assert!(path_matches("/%67ame", "/game"));
        assert!(!path_matches("/game/", "/game"));
        assert!(!path_matches("/%zz", "/game"));
        assert!(path_matches("/ga%6De", "/game"));
    }
    #[test]
    fn decision_order_matches_csharp() {
        let settings = settings();
        assert_eq!(
            attempt(&settings, true, &request("")).decision,
            Decision::Accept { id: 1 }
        );
        assert_eq!(
            attempt(&settings, true, &request("").replacen("/game", "/nope", 1)).decision,
            Decision::Refuse(Status::NotFound)
        );
        assert_eq!(
            attempt(&settings, true, &request("").replacen("/game", "/game?", 1)).decision,
            Decision::Refuse(Status::NotFound)
        );
        assert_eq!(
            attempt(
                &settings,
                true,
                &request("").replace("GET /game", "POST /game")
            )
            .decision,
            Decision::Refuse(Status::NotFound)
        );
        assert_eq!(
            attempt(
                &settings,
                true,
                &request("").replace("Origin: http://localhost\r\n", "")
            )
            .decision,
            Decision::Refuse(Status::Forbidden)
        );
        assert_eq!(
            attempt(
                &settings,
                true,
                &request("").replace(
                    "Sec-WebSocket-Protocol: allegiance-fed-v1",
                    "Sec-WebSocket-Protocol: other"
                )
            )
            .decision,
            Decision::Refuse(Status::BadRequest)
        );
        assert_eq!(
            attempt(&settings, false, &request("")).decision,
            Decision::Refuse(Status::Forbidden)
        );
    }
    #[test]
    fn forwarded_rules_follow_one_trusted_hop() {
        let mut settings = settings();
        settings.allowed_origins = vec!["https://lobby.invalid".into()];
        settings.allow_loopback_development = false;
        settings.known_proxies = vec![loopback()];
        let text = request("X-Forwarded-For: 198.51.100.7\r\nX-Forwarded-Proto: https\r\n")
            .replace("Origin: http://localhost", "Origin: https://lobby.invalid");
        let outcome = attempt(&settings, true, &text);
        assert_eq!(outcome.decision, Decision::Accept { id: 1 });
        assert_eq!(outcome.address, "198.51.100.7".parse::<IpAddr>().unwrap());
        assert_eq!(
            outcome.charged,
            Some("198.51.100.7".parse::<IpAddr>().unwrap())
        );
        let no_proto = text.replace("X-Forwarded-Proto: https\r\n", "");
        assert_eq!(
            attempt(&settings, true, &no_proto).decision,
            Decision::Refuse(Status::Forbidden)
        );
        let list = text.replace("198.51.100.7", "198.51.100.7, 203.0.113.9");
        assert_eq!(
            attempt(&settings, true, &list).decision,
            Decision::Refuse(Status::Forbidden)
        );
        let invalid = text.replace("198.51.100.7", "not-an-ip");
        assert_eq!(
            attempt(&settings, true, &invalid).decision,
            Decision::Refuse(Status::Forbidden)
        );
        let v6 = text.replace("198.51.100.7", "2001:db8::7");
        let outcome = attempt(&settings, true, &v6);
        assert_eq!(outcome.decision, Decision::Accept { id: 1 });
        assert_eq!(
            outcome.charged,
            Some("2001:db8::".parse::<IpAddr>().unwrap())
        );
    }
    #[test]
    fn attempt_and_lease_expiry_are_exact() {
        let mut settings = settings();
        settings.attempts_per_ip_per_window = 1;
        settings.handshake_window_ms = 300;
        let mut sources = Admission::new(&settings, &[]);
        assert!(sources.try_attempt(loopback(), 1_000));
        assert!(!sources.try_attempt(loopback(), 1_299));
        // The window comparison is inclusive, so exactly 300 ms later the
        // source window resets and the attempt is admitted again.
        assert!(sources.try_attempt(loopback(), 1_300));
        assert!(!sources.try_attempt(loopback(), 1_300));
        let mut lease = sources.try_enter(loopback()).expect("lease");
        assert_eq!(
            sources.counters(),
            Counters {
                attempts: 1,
                live: 1,
                pending: 1,
                sources: 1
            }
        );
        sources.promote(&mut lease);
        assert_eq!(
            sources.counters(),
            Counters {
                attempts: 1,
                live: 1,
                pending: 0,
                sources: 1
            }
        );
        sources.release(lease);
        sources.release(lease);
        assert_eq!(
            sources.counters(),
            Counters {
                attempts: 1,
                live: 0,
                pending: 0,
                sources: 1
            }
        );
    }
    #[test]
    fn id_exhaustion_fails_closed_and_releases_the_lease() {
        let settings = settings();
        let mut sources = Admission::new(&settings, &[]);
        let mut next_id = u32::MAX as u64;
        let bytes = request("");
        let head = parse_head(bytes.as_bytes()).unwrap();
        let outcome = decide(
            &settings,
            true,
            loopback(),
            true,
            &head,
            1,
            0,
            &mut sources,
            &mut next_id,
        );
        assert_eq!(
            outcome.decision,
            Decision::Refuse(Status::ServiceUnavailable)
        );
        assert_eq!(next_id, u32::MAX as u64 + 1);
        assert_eq!(sources.counters().live, 0);
        assert_eq!(sources.counters().pending, 0);
    }
    #[test]
    fn handshake_deadline_is_inclusive() {
        let settings = settings();
        let mut sources = Admission::new(&settings, &[]);
        let mut next_id = 0;
        let bytes = request("");
        let head = parse_head(bytes.as_bytes()).unwrap();
        let before = decide(
            &settings,
            true,
            loopback(),
            true,
            &head,
            9_999,
            0,
            &mut sources,
            &mut next_id,
        );
        assert!(matches!(before.decision, Decision::Accept { .. }));
        let mut sources = Admission::new(&settings, &[]);
        let at = decide(
            &settings,
            true,
            loopback(),
            true,
            &head,
            10_000,
            0,
            &mut sources,
            &mut next_id,
        );
        assert_eq!(at.decision, Decision::Refuse(Status::RequestTimeout));
        assert_eq!(sources.counters().attempts, 1);
    }
    #[test]
    fn tracked_source_cap_evicts_only_stale_entries() {
        let mut settings = settings();
        settings.max_tracked_sources = 1;
        settings.handshake_window_ms = 100;
        let mut sources = Admission::new(&settings, &[]);
        let a: IpAddr = "198.51.100.1".parse().unwrap();
        let b: IpAddr = "198.51.100.2".parse().unwrap();
        assert!(sources.try_attempt(a, 1_000));
        assert!(!sources.try_attempt(b, 1_050));
        assert!(sources.try_attempt(b, 1_100));
        assert_eq!(sources.counters().sources, 1);
    }
    #[test]
    fn exempt_physical_layer_bypasses_only_per_ip() {
        let mut settings = settings();
        settings.max_per_ip = 1;
        settings.max_pending = 1;
        let mut physical = Admission::new(&settings, &[loopback()]);
        assert!(physical.try_attempt(loopback(), 0));
        let mut first = physical.try_enter(loopback()).expect("first");
        physical.promote(&mut first);
        assert!(physical.try_attempt(loopback(), 1));
        assert!(
            physical.try_enter(loopback()).is_some(),
            "exemption bypasses per-IP"
        );
        let mut plain = Admission::new(&settings, &[]);
        plain.try_attempt(loopback(), 0);
        let mut plain_first = plain.try_enter(loopback()).expect("plain first");
        plain.promote(&mut plain_first);
        assert!(plain.try_attempt(loopback(), 1));
        assert!(plain.try_enter(loopback()).is_none(), "per-IP cap applies");
        physical.release(first);
        plain.release(plain_first);
    }
}
