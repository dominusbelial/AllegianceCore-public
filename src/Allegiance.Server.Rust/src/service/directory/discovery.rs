//! UDP "Find Server" responder — port of `DiscoveryResponder.cs:1-218` and its
//! shared JSON contract `DiscoveryProtocol.cs:32-162`.
//!
//! Native's LAN enumeration is DirectPlay `EnumSessions`
//! (`clintlib/clintlib.cpp:1561-1569`, `WinTrek/introscreen.cpp:905`); the
//! request/reply datagram, its magic/version gate, the rate limit and the
//! `hostLink`/`udpPort` extras are C# port policy (P731/P897). The reply is
//! sampled at reply time, echoes the request nonce verbatim, carries only public
//! facts, and is written into a caller-owned buffer so the steady-state reply
//! path performs zero allocation.

use super::json::{Scanner, write_field, write_i64, write_key, write_reencoded_string};
use std::io;
use std::net::{Ipv4Addr, SocketAddr, UdpSocket};

/// The magic every request carries (`DiscoveryProtocol.Magic`).
pub const MAGIC: &str = "allegiance-disc";
/// The protocol version (`DiscoveryProtocol.Version`).
pub const VERSION: i64 = 1;
/// `UdpClient`'s default receive buffer: one datagram is read whole up to this.
pub const MAX_DATAGRAM: usize = 65_536;

/// Route classification advertised in the reply (`NetworkLink`, lowercased).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum HostLink {
    Unknown,
    Wired,
    Wireless,
}

impl HostLink {
    pub fn as_str(self) -> &'static str {
        match self {
            HostLink::Unknown => "unknown",
            HostLink::Wired => "wired",
            HostLink::Wireless => "wireless",
        }
    }
}

/// Live server facts advertised in one reply. Sampled by the caller at reply
/// time, so players/max stay live exactly like the C# struct.
#[derive(Clone, Copy, Debug)]
pub struct Snapshot<'a> {
    pub name: &'a str,
    pub map: &'a str,
    pub players: i32,
    pub max_players: i32,
    pub version: &'a str,
    pub game_port: i32,
    pub udp_port: Option<i32>,
    pub host_link: HostLink,
}

/// One parsed request: the nonce's raw (escaped) span inside the datagram.
#[derive(Clone, Copy, Debug)]
pub struct Request<'a> {
    pub nonce: &'a [u8],
}

/// Parse a request datagram exactly as `DiscoveryProtocol.TryParseRequest`.
///
/// The model's `Magic`/`V` members carry defaults, so an object that omits them
/// is a well-formed request (C# deserializes into the initialised instance); a
/// member that is present must have the right type and value, and any type
/// mismatch, malformed JSON or trailing data is a silent drop.
pub fn parse_request(data: &[u8]) -> Option<Request<'_>> {
    if data.is_empty() || data.len() > MAX_DATAGRAM {
        return None;
    }
    std::str::from_utf8(data).ok()?;
    let mut scanner = Scanner::new(data);
    scanner.begin_object()?;
    let mut magic_ok = true;
    let mut version_ok = true;
    let mut nonce = &data[0..0];
    while let Some(member) = scanner.next_member()? {
        if member.is(data, "magic") {
            let span = scanner.expect_string()?;
            magic_ok = decoded_equals(&data[span.0..span.1], MAGIC);
        } else if member.is(data, "v") {
            version_ok = scanner.expect_i64()? == VERSION;
        } else if member.is(data, "nonce") {
            let span = scanner.expect_string()?;
            nonce = &data[span.0..span.1];
        } else {
            scanner.skip_value()?;
        }
        if !scanner.end_member()? {
            break;
        }
    }
    scanner.end_document()?;
    if !magic_ok || !version_ok {
        return None;
    }
    Some(Request { nonce })
}

/// Compare a JSON string's raw content with a literal, decoding escapes.
fn decoded_equals(raw: &[u8], literal: &str) -> bool {
    if !raw.contains(&b'\\') {
        return raw == literal.as_bytes();
    }
    let mut out = Vec::new();
    super::json::write_reencoded_string(&mut out, raw);
    out.len() == literal.len() + 2 && &out[1..out.len() - 1] == literal.as_bytes()
}

/// Write the reply datagram into `out`; returns the reply length.
///
/// Member order and spelling are the C# contract's PascalCase shape
/// (`DiscoveryProtocol.Reply`), including the omitted-null optional members.
pub fn encode_reply(
    out: &mut Vec<u8>,
    snapshot: &Snapshot<'_>,
    request: &Request<'_>,
    responder_port: i32,
    host_link: HostLink,
) -> usize {
    out.clear();
    out.push(b'{');
    write_field(out, "Magic", MAGIC);
    out.push(b',');
    write_key(out, "V");
    write_i64(out, VERSION);
    out.push(b',');
    write_key(out, "Nonce");
    write_reencoded_string(out, request.nonce);
    out.push(b',');
    write_field(out, "Name", snapshot.name);
    out.push(b',');
    write_field(out, "Map", snapshot.map);
    out.push(b',');
    write_key(out, "Players");
    write_i64(out, snapshot.players as i64);
    out.push(b',');
    write_key(out, "MaxPlayers");
    write_i64(out, snapshot.max_players as i64);
    out.push(b',');
    write_key(out, "GamePort");
    write_i64(out, snapshot.game_port as i64);
    out.push(b',');
    write_field(out, "Version", snapshot.version);
    out.push(b',');
    write_key(out, "ResponderPort");
    write_i64(out, responder_port as i64);
    if let Some(port) = snapshot
        .udp_port
        .filter(|port| *port > 0 && *port <= u16::MAX as i32)
    {
        out.push(b',');
        write_key(out, "UdpPort");
        write_i64(out, port as i64);
    }
    out.push(b',');
    write_field(out, "HostLink", host_link.as_str());
    out.push(b'}');
    out.len()
}

/// The per-wall-second request budget (`DiscoveryResponder.AllowRequest`).
#[derive(Clone, Debug)]
pub struct RateLimit {
    per_second: usize,
    window_start_ms: i64,
    in_window: usize,
}

impl RateLimit {
    pub fn new(now_ms: i64, per_second: usize) -> Self {
        Self {
            per_second,
            window_start_ms: now_ms,
            in_window: 0,
        }
    }

    /// Count one request; `false` means it was dropped by the current window.
    pub fn allow(&mut self, now_ms: i64) -> bool {
        if now_ms - self.window_start_ms >= 1000 {
            self.window_start_ms = now_ms;
            self.in_window = 0;
        }
        if self.in_window >= self.per_second {
            return false;
        }
        self.in_window += 1;
        true
    }

    pub fn in_window(&self) -> usize {
        self.in_window
    }

    /// Pin the window start (scripted-clock seam: the C# responder reads the
    /// wall clock only here, so a pinned start is exactly a clock advance).
    pub fn force_window(&mut self, now_ms: i64, elapsed_ms: i64, count: usize) {
        self.window_start_ms = now_ms - elapsed_ms;
        self.in_window = count;
    }
}

/// The responder's decision + accounting surface (no socket).
#[derive(Debug)]
pub struct Engine {
    pub rate: RateLimit,
    pub bound_port: i32,
    pub answered: u64,
    pub dropped: u64,
}

impl Engine {
    pub fn new(now_ms: i64, bound_port: i32, per_second: usize) -> Self {
        Self {
            rate: RateLimit::new(now_ms, per_second),
            bound_port,
            answered: 0,
            dropped: 0,
        }
    }

    /// Handle one datagram: parse → rate gate → sample → encode. Returns the
    /// reply length written into `out`, or `None` for a silent drop.
    pub fn handle(
        &mut self,
        now_ms: i64,
        data: &[u8],
        out: &mut Vec<u8>,
        snapshot: &Snapshot<'_>,
        host_link: HostLink,
    ) -> Option<usize> {
        let request = parse_request(data)?;
        if !self.rate.allow(now_ms) {
            self.dropped += 1;
            return None;
        }
        self.answered += 1;
        Some(encode_reply(
            out,
            snapshot,
            &request,
            self.bound_port,
            host_link,
        ))
    }
}

/// The bound UDP socket loop: broadcast, unicast and (when joined) multicast
/// queries answered to the sender, exactly like the C# receive loop.
pub struct Server {
    socket: UdpSocket,
    engine: Engine,
    buffer: Box<[u8]>,
    out: Vec<u8>,
}

impl Server {
    /// Bind `0.0.0.0:port`; `port` 0 asks the OS for an ephemeral port.
    pub fn bind(port: u16, rate_per_second: usize, now_ms: i64) -> io::Result<Self> {
        let socket = UdpSocket::bind((Ipv4Addr::UNSPECIFIED, port))?;
        Ok(Self::from_socket(socket, rate_per_second, now_ms))
    }

    pub fn from_socket(socket: UdpSocket, rate_per_second: usize, now_ms: i64) -> Self {
        let bound_port = socket
            .local_addr()
            .map(|addr| addr.port() as i32)
            .unwrap_or(0);
        Self {
            socket,
            engine: Engine::new(now_ms, bound_port, rate_per_second),
            buffer: vec![0u8; MAX_DATAGRAM].into_boxed_slice(),
            out: Vec::with_capacity(512),
        }
    }

    /// Join the configured multicast group. Failure is non-fatal (some hosts and
    /// networks carry no multicast; broadcast and unicast still work).
    pub fn join_multicast(&self, group: &str) -> io::Result<()> {
        let address: Ipv4Addr = group.parse().map_err(|_| io::Error::other("bad group"))?;
        self.socket
            .join_multicast_v4(&address, &Ipv4Addr::UNSPECIFIED)
    }

    pub fn bound_port(&self) -> i32 {
        self.engine.bound_port
    }

    pub fn engine(&self) -> &Engine {
        &self.engine
    }

    pub fn socket(&self) -> &UdpSocket {
        &self.socket
    }

    /// Serve one datagram if one is ready (blocking up to the socket timeout).
    pub fn serve_once(&mut self, now_ms: i64, snapshot: &Snapshot<'_>) -> io::Result<bool> {
        let (length, remote) = self.socket.recv_from(&mut self.buffer)?;
        // Split the receive buffer from the send state: `respond` needs the
        // engine and the reply buffer mutably while reading the datagram.
        let mut data = Vec::with_capacity(length);
        data.extend_from_slice(&self.buffer[..length]);
        self.respond(now_ms, &data, remote, snapshot);
        Ok(true)
    }

    /// Handle one already-received datagram and send its reply to `remote`.
    pub fn respond(
        &mut self,
        now_ms: i64,
        data: &[u8],
        remote: SocketAddr,
        snapshot: &Snapshot<'_>,
    ) {
        // C# replaces the snapshot's link with the route classification of the
        // sender unless no endpoint is known. The adapter facts themselves are
        // OS input the C# detector keeps best-effort (Unknown when unavailable,
        // and always Unknown for loopback), which is the value supplied here.
        let link = classify(remote);
        let Some(length) = self
            .engine
            .handle(now_ms, data, &mut self.out, snapshot, link)
        else {
            return;
        };
        // A vanished receiver is ordinary on UDP: best-effort, no log.
        let _ = self.socket.send_to(&self.out[..length], remote);
    }
}

/// Route classification for a sender address: the C# detector answers Unknown
/// for loopback and whenever adapter facts are unavailable, so the port's
/// deterministic half is loopback => Unknown.
pub fn classify(_remote: SocketAddr) -> HostLink {
    // The C# detector answers Unknown for loopback and whenever adapter facts
    // are unavailable; without OS adapter input the port's only deterministic
    // answer is Unknown for every sender.
    HostLink::Unknown
}
